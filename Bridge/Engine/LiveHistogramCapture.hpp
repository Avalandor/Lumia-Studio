#pragma once

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <windows.h>

#include <reshade.hpp>
#include "../Core/BridgeCommon.hpp"
#include "ColorLutLiveBaker.hpp"

using namespace reshade::api;

// ============================================================================
//  FLOATING LIVE HISTOGRAM CAPTURE (Zero-Stall 20 Hz Hardware Mipmap Ring)
//  - Zero overhead & 0 KB VRAM when Enabled == 0 (immediately frees GPU textures)
//  - Hardware downsample via cmdList->generate_mipmaps() to <= 160x90 (works up to 8K)
//  - Triple-buffered gpu_to_cpu staging ring (reads slot written >= 2 ticks / ~100ms ago)
//    -> NEVER calls wait_idle(), ZERO GPU pipeline stall at 60-144 FPS!
// ============================================================================

static constexpr uint32_t HSLH_IPC_MAGIC        = 0x4C484953u; // 'LHIS'
static constexpr uint32_t HSLH_IPC_VERSION      = 1u;
static constexpr uint32_t HSLH_RING_SLOTS       = 3u;
static constexpr uint64_t HSLH_INTERVAL_MS      = 50ULL;       // 20 Hz cap
static constexpr const wchar_t *HSLH_IPC_PREFIX = L"Local\\LumiaLiveHistogramIPC_v1";

#pragma pack(push, 4)
struct HSLiveHistogramIpcV1
{
    uint32_t magic;              // offset 0   ('LHIS')
    uint32_t version;            // offset 4   (1)
    uint32_t enabled;            // offset 8   (written by C#: 0 = Off, 1 = Active)
    uint32_t frameRev;           // offset 12  (incremented by C++ with release barrier)

    uint32_t totalSamples;       // offset 16  (e.g. 8040 or 14400)
    float    shadowClipPct;      // offset 20  (% pixels with Luma <= 2)
    float    highlightClipPct;   // offset 24  (% pixels with Luma >= 253)
    uint32_t flags;              // offset 28  (bit 0 = HDR/scRGB input, bit 1 = mipmap active)

    uint32_t binR[256];          // offset 32..1055
    uint32_t binG[256];          // offset 1056..2079
    uint32_t binB[256];          // offset 2080..3103
    uint32_t binLuma[256];       // offset 3104..4127
};
#pragma pack(pop)

static_assert(sizeof(HSLiveHistogramIpcV1) == 4128, "HSLiveHistogramIpcV1 ABI size mismatch");

// ============================================================================
//  STATE
// ============================================================================
static HANDLE                 g_histShmHandle   = nullptr;
static HSLiveHistogramIpcV1  *g_histShmView     = nullptr;

static std::mutex             g_histMutex;
static effect_runtime        *g_histRuntime     = nullptr;
static device                *g_histDevice      = nullptr;
static resource               g_histMipTex      = { 0 };
static resource_view          g_histMipSrv      = { 0 };
static resource               g_histStaging[HSLH_RING_SLOTS] = { { 0 }, { 0 }, { 0 } };
static bool                   g_histSlotReady[HSLH_RING_SLOTS] = { false, false, false };
static uint32_t               g_histRingTick    = 0u;
static uint32_t               g_histFrameRev    = 0u;
static uint32_t               g_histSrcW        = 0u;
static uint32_t               g_histSrcH        = 0u;
static uint32_t               g_histMipW        = 0u;
static uint32_t               g_histMipH        = 0u;
static uint32_t               g_histTargetMip   = 0u;
static format                 g_histSrcFmt      = format::unknown;
static LutBakeFmtKind         g_histFmtKind     = LutBakeFmtKind::Unsupported;
static uint32_t               g_histBpp         = 0u;
static uint64_t               g_histLastCapMs   = 0ULL;

static bool TryOpenLiveHistogramIpc()
{
    if (g_histShmView != nullptr)
        return true;

    wchar_t mapName[96] = {};
    if (!MakePidMapName(mapName, HSLH_IPC_PREFIX))
        return false;

    g_histShmHandle = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, mapName);
    if (g_histShmHandle == nullptr)
        return false;

    void *ptr = MapViewOfFile(g_histShmHandle, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(HSLiveHistogramIpcV1));
    if (ptr == nullptr)
    {
        CloseHandle(g_histShmHandle);
        g_histShmHandle = nullptr;
        return false;
    }

    g_histShmView = static_cast<HSLiveHistogramIpcV1 *>(ptr);
    return true;
}

static void CloseLiveHistogramIpc()
{
    if (g_histShmView != nullptr)
    {
        UnmapViewOfFile(g_histShmView);
        g_histShmView = nullptr;
    }
    if (g_histShmHandle != nullptr)
    {
        CloseHandle(g_histShmHandle);
        g_histShmHandle = nullptr;
    }
}

static void DestroyLiveHistogramGpuLocked()
{
    if (g_histDevice != nullptr)
    {
        if (g_histMipSrv.handle != 0)
        {
            g_histDevice->destroy_resource_view(g_histMipSrv);
            g_histMipSrv = { 0 };
        }
        if (g_histMipTex.handle != 0)
        {
            g_histDevice->destroy_resource(g_histMipTex);
            g_histMipTex = { 0 };
        }
        for (uint32_t i = 0u; i < HSLH_RING_SLOTS; ++i)
        {
            if (g_histStaging[i].handle != 0)
            {
                g_histDevice->destroy_resource(g_histStaging[i]);
                g_histStaging[i] = { 0 };
            }
            g_histSlotReady[i] = false;
        }
    }
    g_histRingTick  = 0u;
    g_histSrcW      = 0u;
    g_histSrcH      = 0u;
    g_histMipW      = 0u;
    g_histMipH      = 0u;
    g_histTargetMip = 0u;
    g_histSrcFmt    = format::unknown;
    g_histFmtKind   = LutBakeFmtKind::Unsupported;
    g_histBpp       = 0u;
}

static inline format ResolveHistTypedMipViewFormat(format fmt)
{
    switch (fmt)
    {
        case format::r8g8b8a8_typeless:
        case format::r8g8b8a8_unorm_srgb:
        case format::r8g8b8a8_unorm:
            return format::r8g8b8a8_unorm;
        case format::b8g8r8a8_typeless:
        case format::b8g8r8a8_unorm_srgb:
        case format::b8g8r8a8_unorm:
            return format::b8g8r8a8_unorm;
        case format::b8g8r8x8_typeless:
        case format::b8g8r8x8_unorm_srgb:
        case format::b8g8r8x8_unorm:
            return format::b8g8r8x8_unorm;
        case format::r10g10b10a2_typeless:
        case format::r10g10b10a2_unorm:
            return format::r10g10b10a2_unorm;
        case format::r16g16b16a16_float:
            return format::r16g16b16a16_float;
        default:
            return fmt;
    }
}

static bool EnsureLiveHistogramResourcesLocked(
    effect_runtime *runtime,
    device *dev,
    uint32_t bbW,
    uint32_t bbH,
    format bbFmt,
    LutBakeFmtKind fmtKind,
    uint32_t bpp)
{
    if (g_histDevice == dev &&
        g_histMipTex.handle != 0 &&
        g_histMipSrv.handle != 0 &&
        g_histSrcW == bbW &&
        g_histSrcH == bbH &&
        g_histSrcFmt == bbFmt)
    {
        g_histRuntime = runtime;
        return true;
    }

    DestroyLiveHistogramGpuLocked();
    g_histRuntime = runtime;
    g_histDevice  = dev;

    // Choose mip level so downsampled resolution is <= 160x90 (scales cleanly from 720p up to 8K!)
    uint32_t targetMip = 0u;
    uint32_t mw = bbW;
    uint32_t mh = bbH;
    while (targetMip < 7u && (mw > 160u || mh > 90u) && (mw > 32u && mh > 32u))
    {
        ++targetMip;
        mw = (std::max)(1u, bbW >> targetMip);
        mh = (std::max)(1u, bbH >> targetMip);
    }

    const format typedViewFmt = ResolveHistTypedMipViewFormat(bbFmt);

    resource_desc mipDesc = {};
    mipDesc.type                    = resource_type::texture_2d;
    mipDesc.texture.width           = bbW;
    mipDesc.texture.height          = bbH;
    mipDesc.texture.depth_or_layers = 1u;
    mipDesc.texture.levels          = static_cast<uint16_t>(targetMip + 1u);
    mipDesc.texture.format          = bbFmt;
    mipDesc.texture.samples         = 1u;
    mipDesc.heap                    = memory_heap::gpu_only;
    mipDesc.usage                   = resource_usage::shader_resource | resource_usage::render_target |
                                      resource_usage::copy_dest | resource_usage::copy_source;
    mipDesc.flags                   = resource_flags::generate_mipmaps;

    if (!dev->create_resource(mipDesc, nullptr, resource_usage::shader_resource, &g_histMipTex))
    {
        DestroyLiveHistogramGpuLocked();
        return false;
    }

    const resource_view_desc srvDesc(typedViewFmt, 0u, targetMip + 1u, 0u, 1u);
    if (!dev->create_resource_view(g_histMipTex, resource_usage::shader_resource, srvDesc, &g_histMipSrv))
    {
        DestroyLiveHistogramGpuLocked();
        return false;
    }

    resource_desc stDesc = {};
    stDesc.type                    = resource_type::texture_2d;
    stDesc.texture.width           = mw;
    stDesc.texture.height          = mh;
    stDesc.texture.depth_or_layers = 1u;
    stDesc.texture.levels          = 1u;
    stDesc.texture.format          = bbFmt;
    stDesc.texture.samples         = 1u;
    stDesc.heap                    = memory_heap::gpu_to_cpu;
    stDesc.usage                   = resource_usage::copy_dest;

    for (uint32_t i = 0u; i < HSLH_RING_SLOTS; ++i)
    {
        if (!dev->create_resource(stDesc, nullptr, resource_usage::copy_dest, &g_histStaging[i]))
        {
            DestroyLiveHistogramGpuLocked();
            return false;
        }
        g_histSlotReady[i] = false;
    }

    g_histSrcW      = bbW;
    g_histSrcH      = bbH;
    g_histMipW      = mw;
    g_histMipH      = mh;
    g_histTargetMip = targetMip;
    g_histSrcFmt    = bbFmt;
    g_histFmtKind   = fmtKind;
    g_histBpp       = bpp;
    g_histRingTick  = 0u;
    return true;
}

static void ComputeAndPublishHistogramFromStagingLocked(uint32_t slotIdx)
{
    if (g_histDevice == nullptr || g_histShmView == nullptr || g_histStaging[slotIdx].handle == 0)
        return;

    subresource_data mapped = {};
    if (!g_histDevice->map_texture_region(g_histStaging[slotIdx], 0u, nullptr, map_access::read_only, &mapped))
        return;

    if (mapped.data == nullptr)
    {
        g_histDevice->unmap_texture_region(g_histStaging[slotIdx], 0u);
        return;
    }

    uint32_t binR[256] = {};
    uint32_t binG[256] = {};
    uint32_t binB[256] = {};
    uint32_t binY[256] = {};

    const uint32_t w = g_histMipW;
    const uint32_t h = g_histMipH;
    const uint32_t bpp = g_histBpp;
    const uint32_t tightPitch = w * bpp;
    const uint32_t srcPitch   = (mapped.row_pitch >= tightPitch) ? mapped.row_pitch : tightPitch;
    const auto *srcBase       = static_cast<const uint8_t *>(mapped.data);

    uint32_t shadowClip = 0u;
    uint32_t hiClip     = 0u;

    for (uint32_t y = 0u; y < h; ++y)
    {
        const uint8_t *row = srcBase + static_cast<size_t>(y) * static_cast<size_t>(srcPitch);
        for (uint32_t x = 0u; x < w; ++x)
        {
            const uint8_t *px = row + static_cast<size_t>(x) * static_cast<size_t>(bpp);
            uint8_t r8 = 0u, g8 = 0u, b8 = 0u;

            if (g_histFmtKind == LutBakeFmtKind::Rgba8)
            {
                r8 = px[0]; g8 = px[1]; b8 = px[2];
            }
            else if (g_histFmtKind == LutBakeFmtKind::Bgra8)
            {
                r8 = px[2]; g8 = px[1]; b8 = px[0];
            }
            else if (g_histFmtKind == LutBakeFmtKind::R10G10B10A2)
            {
                uint32_t v = 0u;
                std::memcpy(&v, px, 4u);
                r8 = static_cast<uint8_t>((v & 0x3FFu) >> 2);
                g8 = static_cast<uint8_t>(((v >> 10) & 0x3FFu) >> 2);
                b8 = static_cast<uint8_t>(((v >> 20) & 0x3FFu) >> 2);
            }
            else if (g_histFmtKind == LutBakeFmtKind::Rgba16F)
            {
                uint16_t h4[4] = {};
                std::memcpy(h4, px, 8u);
                r8 = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[0])) * 255.0f));
                g8 = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[1])) * 255.0f));
                b8 = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[2])) * 255.0f));
            }

            // Rec.709 Luma (integer fixed-point: 54/256=0.2109, 183/256=0.7148, 19/256=0.0742)
            const uint32_t luma = (54u * static_cast<uint32_t>(r8) +
                                  183u * static_cast<uint32_t>(g8) +
                                   19u * static_cast<uint32_t>(b8) + 128u) >> 8;
            const uint8_t y8 = static_cast<uint8_t>((std::min)(luma, 255u));

            ++binR[r8];
            ++binG[g8];
            ++binB[b8];
            ++binY[y8];

            if (y8 <= 2u)   ++shadowClip;
            if (y8 >= 253u) ++hiClip;
        }
    }

    g_histDevice->unmap_texture_region(g_histStaging[slotIdx], 0u);

    const uint32_t total = w * h;
    const float invPct = (total > 0u) ? (100.0f / static_cast<float>(total)) : 0.0f;

    std::memcpy(g_histShmView->binR,    binR, sizeof(binR));
    std::memcpy(g_histShmView->binG,    binG, sizeof(binG));
    std::memcpy(g_histShmView->binB,    binB, sizeof(binB));
    std::memcpy(g_histShmView->binLuma, binY, sizeof(binY));
    g_histShmView->totalSamples     = total;
    g_histShmView->shadowClipPct    = static_cast<float>(shadowClip) * invPct;
    g_histShmView->highlightClipPct = static_cast<float>(hiClip) * invPct;
    g_histShmView->flags            = ((g_histFmtKind == LutBakeFmtKind::Rgba16F) ? 1u : 0u) | 2u;

    std::atomic_thread_fence(std::memory_order_release);
    ++g_histFrameRev;
    if (g_histFrameRev == 0u) g_histFrameRev = 1u;
    g_histShmView->frameRev = g_histFrameRev;
}

static void CaptureLiveHistogramOnFinishEffects(
    effect_runtime *runtime,
    command_list *cmdList,
    resource_view rtv,
    resource_view rtvSrgb,
    uint32_t frameTick)
{
    if (runtime == nullptr || cmdList == nullptr)
        return;

    if (g_histShmView == nullptr)
    {
        if ((frameTick % 30u) != 24u || !TryOpenLiveHistogramIpc())
            return;
    }

    if (g_histShmView->magic != HSLH_IPC_MAGIC || g_histShmView->version != HSLH_IPC_VERSION)
        return;

    const uint32_t enabled = static_cast<uint32_t>(
        ReadAcquire(reinterpret_cast<const volatile LONG *>(&g_histShmView->enabled)));

    if (enabled == 0u)
    {
        // Fast zero-overhead path when closed; immediately free GPU resources if still allocated
        if (g_histMipTex.handle != 0)
        {
            std::lock_guard<std::mutex> lock(g_histMutex);
            DestroyLiveHistogramGpuLocked();
        }
        return;
    }

    // Throttle to ~20 Hz (50ms) — smooth visual updates with negligible GPU work
    const uint64_t nowMs = GetTickCount64();
    if (nowMs - g_histLastCapMs < HSLH_INTERVAL_MS)
        return;

    std::lock_guard<std::mutex> lock(g_histMutex);
    device *dev = runtime->get_device();
    if (dev == nullptr)
        return;

    resource bbRes = { 0 };
    if (rtv.handle != 0)
        bbRes = dev->get_resource_from_view(rtv);
    if (bbRes.handle == 0 && rtvSrgb.handle != 0)
        bbRes = dev->get_resource_from_view(rtvSrgb);
    if (bbRes.handle == 0)
        bbRes = runtime->get_current_back_buffer();
    if (bbRes.handle == 0)
        return;

    const resource_desc bbDesc = dev->get_resource_desc(bbRes);
    if (bbDesc.type != resource_type::texture_2d || bbDesc.texture.samples > 1u ||
        bbDesc.texture.width < 32u || bbDesc.texture.height < 32u)
        return;

    uint32_t bpp = 0u;
    const LutBakeFmtKind fmtKind = ClassifyLutBakeFormat(bbDesc.texture.format, bpp);
    if (fmtKind == LutBakeFmtKind::Unsupported || bpp == 0u)
        return;

    if (!EnsureLiveHistogramResourcesLocked(
            runtime, dev,
            bbDesc.texture.width, bbDesc.texture.height,
            bbDesc.texture.format, fmtKind, bpp))
        return;

    g_histLastCapMs = nowMs;

    const uint32_t writeSlot = g_histRingTick % HSLH_RING_SLOTS;
    const uint32_t readSlot  = (g_histRingTick + 1u) % HSLH_RING_SLOTS;

    // 1. Readback the oldest staging slot (written >= 2 ticks / ~100ms ago -> 0 pipeline stall!)
    if (g_histSlotReady[readSlot])
        ComputeAndPublishHistogramFromStagingLocked(readSlot);

    // 2. Copy current post-effects backbuffer -> mip 0, hardware GenerateMips -> tiny staging slot
    cmdList->barrier(bbRes, resource_usage::render_target, resource_usage::copy_source);
    cmdList->barrier(g_histMipTex, resource_usage::shader_resource, resource_usage::copy_dest);
    cmdList->copy_texture_region(bbRes, 0u, nullptr, g_histMipTex, 0u, nullptr);
    cmdList->barrier(bbRes, resource_usage::copy_source, resource_usage::render_target);

    cmdList->barrier(g_histMipTex, resource_usage::copy_dest, resource_usage::shader_resource);
    cmdList->generate_mipmaps(g_histMipSrv);

    cmdList->barrier(g_histMipTex, resource_usage::shader_resource, resource_usage::copy_source);
    cmdList->copy_texture_region(g_histMipTex, g_histTargetMip, nullptr, g_histStaging[writeSlot], 0u, nullptr);
    cmdList->barrier(g_histMipTex, resource_usage::copy_source, resource_usage::shader_resource);

    g_histSlotReady[writeSlot] = true;
    ++g_histRingTick;
}

static inline void OnLiveHistogramDestroyRuntimeOrSwapchain(effect_runtime *runtime, device *dev)
{
    std::lock_guard<std::mutex> lock(g_histMutex);
    if ((runtime != nullptr && runtime == g_histRuntime) ||
        (dev != nullptr && dev == g_histDevice))
    {
        DestroyLiveHistogramGpuLocked();
        g_histRuntime = nullptr;
        g_histDevice  = nullptr;
    }
}

static inline void ShutdownLiveHistogramCapture()
{
    std::lock_guard<std::mutex> lock(g_histMutex);
    DestroyLiveHistogramGpuLocked();
    g_histRuntime = nullptr;
    g_histDevice  = nullptr;
    CloseLiveHistogramIpc();
}
