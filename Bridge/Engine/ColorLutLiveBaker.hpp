#pragma once

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <vector>
#include <windows.h>

#include <reshade.hpp>
#include "../Core/BridgeCommon.hpp"

using namespace reshade::api;

// ============================================================================
//  COLOR LAB — 1-FRAME EXACT GPU LIVE-BAKE CAPTURE (Composer -> Lumia Look)
//  Injects a Neutral 32^3 3D LUT tile (256x128 = 8x4 grid of 32x32 slices)
//  into the VIEWPORT CENTER during reshade_begin_effects (avoiding radial
//  vignettes and letterbox borders), lets ReShade's active color shaders
//  process it natively on the GPU for 1 frame, then reads back the exact
//  result and restores the center backbuffer region in reshade_finish_effects.
//  0 KB idle VRAM — temporary textures exist strictly during the 1-frame bake!
// ============================================================================

static constexpr uint32_t HSLB_IPC_MAGIC        = 0x484C4231u; // 'HLB1'
static constexpr uint32_t HSLB_IPC_VERSION      = 1u;
static constexpr uint32_t HSLB_TILE_W           = 256u;        // 8 slices * 32
static constexpr uint32_t HSLB_TILE_H           = 128u;        // 4 slices * 32
static constexpr uint32_t HSLB_STRIP_W          = 1024u;       // 32 * 32
static constexpr uint32_t HSLB_STRIP_H          = 32u;
static constexpr uint32_t HSLB_RGB8_BYTES       = HSLB_STRIP_W * HSLB_STRIP_H * 3u; // 98,304 bytes
static constexpr const wchar_t *HSLB_IPC_PREFIX = L"Local\\LumiaColorLutBakeIPC_v1";

enum HSColorLutBakeStatusCode : uint32_t
{
    HSLB_STATUS_IDLE               = 0u,
    HSLB_STATUS_OK                 = 1u,
    HSLB_STATUS_BUSY               = 2u,
    HSLB_STATUS_VIEWPORT_TOO_SMALL = 3u,
    HSLB_STATUS_UNSUPPORTED_FORMAT = 4u,
    HSLB_STATUS_COPY_FAILED        = 5u,
    HSLB_STATUS_READBACK_FAILED    = 6u,
};

#pragma pack(push, 4)
struct HSColorLutBakeIpcV1
{
    // Request Block (written by C#; requestSeq written last with release barrier)
    uint32_t magic;                      // offset 0   ('HLB1')
    uint32_t version;                    // offset 4   (1)
    uint32_t requestSeq;                 // offset 8   (monotonic > 0 triggers 1-frame bake)
    uint32_t flags;                      // offset 12  (reserved = 0)

    // Response Block (written by Bridge; completedSeq written last with release barrier)
    uint32_t completedSeq;               // offset 16
    uint32_t statusCode;                 // offset 20  (HSColorLutBakeStatusCode)
    uint32_t srcFormat;                  // offset 24  (reshade::api::format)
    uint32_t tileX;                      // offset 28  (viewport center X)
    uint32_t tileY;                      // offset 32  (viewport center Y)
    uint32_t reserved;                   // offset 36
    char     statusText[128];            // offset 40..167
    uint8_t  rgb8Strip[HSLB_RGB8_BYTES]; // offset 168..98471 (1024x32 RGB8 strip)
};
#pragma pack(pop)

static_assert(sizeof(HSColorLutBakeIpcV1) == 98472, "HSColorLutBakeIpcV1 ABI size mismatch");

// ============================================================================
//  STATE & FORMAT HELPERS
// ============================================================================
static HANDLE                g_lutBakeShmHandle   = nullptr;
static HSColorLutBakeIpcV1  *g_lutBakeShmView     = nullptr;
static uint32_t              g_lutBakeLastReqSeq  = 0u;
static bool                  g_lutBakeHasInitSeq  = false;

static std::mutex            g_lutBakeMutex;
static bool                  g_lutBakeInFlight    = false;
static uint32_t              g_lutBakeActiveSeq   = 0u;
static uint32_t              g_lutBakeTileX       = 0u;
static uint32_t              g_lutBakeTileY       = 0u;
static format                g_lutBakeFormat      = format::unknown;
static effect_runtime       *g_lutBakeRuntime     = nullptr;
static device               *g_lutBakeDevice      = nullptr;
static resource              g_lutBakeBackBuf     = { 0 };
static resource              g_lutBakeNeutralTex  = { 0 };
static resource              g_lutBakeBackupTex   = { 0 };

enum class LutBakeFmtKind : uint32_t
{
    Unsupported = 0,
    Rgba8       = 1,
    Bgra8       = 2,
    R10G10B10A2 = 3,
    Rgba16F     = 4,
};

static inline LutBakeFmtKind ClassifyLutBakeFormat(format fmt, uint32_t &outBpp)
{
    switch (fmt)
    {
        case format::r8g8b8a8_unorm:
        case format::r8g8b8a8_unorm_srgb:
        case format::r8g8b8a8_typeless:
        case format::r8g8b8x8_unorm:
        case format::r8g8b8x8_unorm_srgb:
            outBpp = 4u;
            return LutBakeFmtKind::Rgba8;

        case format::b8g8r8a8_unorm:
        case format::b8g8r8a8_unorm_srgb:
        case format::b8g8r8a8_typeless:
        case format::b8g8r8x8_unorm:
        case format::b8g8r8x8_unorm_srgb:
        case format::b8g8r8x8_typeless:
            outBpp = 4u;
            return LutBakeFmtKind::Bgra8;

        case format::r10g10b10a2_unorm:
        case format::r10g10b10a2_typeless:
            outBpp = 4u;
            return LutBakeFmtKind::R10G10B10A2;

        case format::r16g16b16a16_float:
            outBpp = 8u;
            return LutBakeFmtKind::Rgba16F;

        default:
            outBpp = 0u;
            return LutBakeFmtKind::Unsupported;
    }
}

static inline float LutBakeSrgbToLinear(float s)
{
    s = (std::max)(0.0f, (std::min)(1.0f, s));
    return (s <= 0.04045f) ? (s / 12.92f) : std::pow((s + 0.055f) / 1.055f, 2.4f);
}

static inline float LutBakeLinearToSrgb(float l)
{
    l = (std::max)(0.0f, (std::min)(1.0f, l));
    return (l <= 0.0031308f) ? (l * 12.92f) : (1.055f * std::pow(l, 1.0f / 2.4f) - 0.055f);
}

static inline uint16_t LutBakeFloatToHalf(float v)
{
    uint32_t bits = 0u;
    std::memcpy(&bits, &v, sizeof(bits));
    const uint32_t sign = (bits >> 16) & 0x8000u;
    const int32_t  exp  = static_cast<int32_t>((bits >> 23) & 0xFFu) - 127;
    const uint32_t mant = bits & 0x007FFFFFu;

    if (exp <= -15)
        return static_cast<uint16_t>(sign);
    if (exp >= 16)
        return static_cast<uint16_t>(sign | 0x7BFFu);
    return static_cast<uint16_t>(sign | (static_cast<uint32_t>(exp + 15) << 10) | (mant >> 13));
}

static inline float LutBakeHalfToFloat(uint16_t h)
{
    const uint32_t sign = (static_cast<uint32_t>(h) & 0x8000u) << 16;
    const uint32_t exp  = (h >> 10) & 0x1Fu;
    const uint32_t mant = h & 0x03FFu;

    uint32_t bits = 0u;
    if (exp == 0u)
    {
        if (mant == 0u)
            return 0.0f;
        float f = std::ldexp(static_cast<float>(mant), -24);
        return (sign != 0u) ? -f : f;
    }
    if (exp == 31u)
        return 0.0f;
    bits = sign | ((exp + 112u) << 23) | (mant << 13);
    float out = 0.0f;
    std::memcpy(&out, &bits, sizeof(out));
    return std::isfinite(out) ? out : 0.0f;
}

static bool TryOpenColorLutBakeIpc()
{
    if (g_lutBakeShmView != nullptr)
        return true;

    wchar_t mapName[96] = {};
    if (!MakePidMapName(mapName, HSLB_IPC_PREFIX))
        return false;

    g_lutBakeShmHandle = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, mapName);
    if (g_lutBakeShmHandle == nullptr)
        return false;

    void *ptr = MapViewOfFile(g_lutBakeShmHandle, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(HSColorLutBakeIpcV1));
    if (ptr == nullptr)
    {
        CloseHandle(g_lutBakeShmHandle);
        g_lutBakeShmHandle = nullptr;
        return false;
    }
    g_lutBakeShmView = static_cast<HSColorLutBakeIpcV1 *>(ptr);
    return true;
}

static void CloseColorLutBakeIpc()
{
    if (g_lutBakeShmView != nullptr)
    {
        UnmapViewOfFile(g_lutBakeShmView);
        g_lutBakeShmView = nullptr;
    }
    if (g_lutBakeShmHandle != nullptr)
    {
        CloseHandle(g_lutBakeShmHandle);
        g_lutBakeShmHandle = nullptr;
    }
    g_lutBakeLastReqSeq = 0u;
    g_lutBakeHasInitSeq = false;
}

static void PublishColorLutBakeResult(
    uint32_t seq,
    uint32_t statusCode,
    format srcFmt,
    uint32_t tileX,
    uint32_t tileY,
    const char *msg)
{
    if (g_lutBakeShmView == nullptr)
        return;

    g_lutBakeShmView->statusCode = statusCode;
    g_lutBakeShmView->srcFormat  = static_cast<uint32_t>(srcFmt);
    g_lutBakeShmView->tileX      = tileX;
    g_lutBakeShmView->tileY      = tileY;
    std::memset(g_lutBakeShmView->statusText, 0, sizeof(g_lutBakeShmView->statusText));
    if (msg != nullptr)
    {
        const size_t n = (std::min)(std::strlen(msg), sizeof(g_lutBakeShmView->statusText) - 1u);
        std::memcpy(g_lutBakeShmView->statusText, msg, n);
    }

    std::atomic_thread_fence(std::memory_order_release);
    g_lutBakeShmView->completedSeq = seq;
}

static void DestroyColorLutBakeTempResourcesLocked()
{
    if (g_lutBakeDevice != nullptr)
    {
        if (g_lutBakeNeutralTex.handle != 0)
        {
            g_lutBakeDevice->destroy_resource(g_lutBakeNeutralTex);
            g_lutBakeNeutralTex = { 0 };
        }
        if (g_lutBakeBackupTex.handle != 0)
        {
            g_lutBakeDevice->destroy_resource(g_lutBakeBackupTex);
            g_lutBakeBackupTex = { 0 };
        }
    }
    g_lutBakeBackBuf  = { 0 };
    g_lutBakeRuntime  = nullptr;
    g_lutBakeDevice   = nullptr;
    g_lutBakeInFlight = false;
}

static void BuildNeutralLutTileBytes(LutBakeFmtKind kind, uint32_t bpp, std::vector<uint8_t> &outBuf)
{
    outBuf.assign(static_cast<size_t>(HSLB_TILE_W) * static_cast<size_t>(HSLB_TILE_H) * static_cast<size_t>(bpp), 0u);
    const size_t rowPitch = static_cast<size_t>(HSLB_TILE_W) * static_cast<size_t>(bpp);

    for (uint32_t b = 0u; b < 32u; ++b)
    {
        const uint32_t sliceCol = b & 7u;
        const uint32_t sliceRow = b >> 3u;
        const float bf = static_cast<float>(b) / 31.0f;
        const uint8_t b8 = static_cast<uint8_t>(std::lround(bf * 255.0f));

        for (uint32_t g = 0u; g < 32u; ++g)
        {
            const uint32_t ty = sliceRow * 32u + g;
            const float gf = static_cast<float>(g) / 31.0f;
            const uint8_t g8 = static_cast<uint8_t>(std::lround(gf * 255.0f));
            uint8_t *rowPtr = outBuf.data() + static_cast<size_t>(ty) * rowPitch;

            for (uint32_t r = 0u; r < 32u; ++r)
            {
                const uint32_t tx = sliceCol * 32u + r;
                const float rf = static_cast<float>(r) / 31.0f;
                const uint8_t r8 = static_cast<uint8_t>(std::lround(rf * 255.0f));
                uint8_t *px = rowPtr + static_cast<size_t>(tx) * static_cast<size_t>(bpp);

                if (kind == LutBakeFmtKind::Rgba8)
                {
                    px[0] = r8; px[1] = g8; px[2] = b8; px[3] = 255u;
                }
                else if (kind == LutBakeFmtKind::Bgra8)
                {
                    px[0] = b8; px[1] = g8; px[2] = r8; px[3] = 255u;
                }
                else if (kind == LutBakeFmtKind::R10G10B10A2)
                {
                    const uint32_t r10 = static_cast<uint32_t>(std::lround(rf * 1023.0f)) & 0x3FFu;
                    const uint32_t g10 = static_cast<uint32_t>(std::lround(gf * 1023.0f)) & 0x3FFu;
                    const uint32_t b10 = static_cast<uint32_t>(std::lround(bf * 1023.0f)) & 0x3FFu;
                    const uint32_t packed = r10 | (g10 << 10) | (b10 << 20) | (3u << 30);
                    std::memcpy(px, &packed, 4u);
                }
                else if (kind == LutBakeFmtKind::Rgba16F)
                {
                    uint16_t h4[4] = {
                        LutBakeFloatToHalf(LutBakeSrgbToLinear(rf)),
                        LutBakeFloatToHalf(LutBakeSrgbToLinear(gf)),
                        LutBakeFloatToHalf(LutBakeSrgbToLinear(bf)),
                        0x3C00u // 1.0
                    };
                    std::memcpy(px, h4, 8u);
                }
            }
        }
    }
}

// ============================================================================
//  PHASE 1: INJECT NEUTRAL 256x128 TILE AT VIEWPORT CENTER (reshade_begin_effects)
// ============================================================================
static void TryBeginColorLutLiveBake(
    effect_runtime *runtime,
    command_list *cmdList,
    resource_view rtv,
    resource_view rtvSrgb,
    uint32_t frameTick)
{
    if (runtime == nullptr || cmdList == nullptr)
        return;

    if (g_lutBakeShmView == nullptr)
    {
        if ((frameTick % 30u) != 18u || !TryOpenColorLutBakeIpc())
            return;
    }

    if (g_lutBakeShmView->magic != HSLB_IPC_MAGIC || g_lutBakeShmView->version != HSLB_IPC_VERSION)
        return;

    const uint32_t reqSeq = static_cast<uint32_t>(
        ReadAcquire(reinterpret_cast<const volatile LONG *>(&g_lutBakeShmView->requestSeq)));

    if (!g_lutBakeHasInitSeq)
    {
        g_lutBakeHasInitSeq = true;
        g_lutBakeLastReqSeq = reqSeq;
        return;
    }

    if (reqSeq == 0u || reqSeq == g_lutBakeLastReqSeq)
        return;

    g_lutBakeLastReqSeq = reqSeq;

    std::lock_guard<std::mutex> lock(g_lutBakeMutex);
    if (g_lutBakeInFlight)
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_BUSY, format::unknown, 0u, 0u,
            "Another GPU 3D LUT bake is already in progress.");
        return;
    }

    device *dev = runtime->get_device();
    if (dev == nullptr)
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_COPY_FAILED, format::unknown, 0u, 0u,
            "GPU device unavailable.");
        return;
    }

    resource bbRes = { 0 };
    if (rtv.handle != 0)
        bbRes = dev->get_resource_from_view(rtv);
    if (bbRes.handle == 0 && rtvSrgb.handle != 0)
        bbRes = dev->get_resource_from_view(rtvSrgb);
    if (bbRes.handle == 0)
        bbRes = runtime->get_current_back_buffer();

    if (bbRes.handle == 0)
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_COPY_FAILED, format::unknown, 0u, 0u,
            "Could not resolve swapchain backbuffer resource.");
        return;
    }

    const resource_desc bbDesc = dev->get_resource_desc(bbRes);
    if (bbDesc.type != resource_type::texture_2d || bbDesc.texture.samples > 1u ||
        bbDesc.texture.width < HSLB_TILE_W || bbDesc.texture.height < HSLB_TILE_H)
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_VIEWPORT_TOO_SMALL, bbDesc.texture.format, 0u, 0u,
            "Viewport too small or MSAA backbuffer (minimum 256x128 required).");
        return;
    }

    uint32_t bpp = 0u;
    const LutBakeFmtKind fmtKind = ClassifyLutBakeFormat(bbDesc.texture.format, bpp);
    if (fmtKind == LutBakeFmtKind::Unsupported || bpp == 0u)
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_UNSUPPORTED_FORMAT, bbDesc.texture.format, 0u, 0u,
            "Unsupported backbuffer pixel format for GPU LUT bake.");
        return;
    }

    // Center the 256x128 tile in the viewport to avoid radial vignettes and border/letterbox edges
    const uint32_t tileX = (bbDesc.texture.width  - HSLB_TILE_W) / 2u;
    const uint32_t tileY = (bbDesc.texture.height - HSLB_TILE_H) / 2u;

    std::vector<uint8_t> neutralBytes;
    BuildNeutralLutTileBytes(fmtKind, bpp, neutralBytes);

    resource_desc tileDesc = {};
    tileDesc.type                    = resource_type::texture_2d;
    tileDesc.texture.width           = HSLB_TILE_W;
    tileDesc.texture.height          = HSLB_TILE_H;
    tileDesc.texture.depth_or_layers = 1u;
    tileDesc.texture.levels          = 1u;
    tileDesc.texture.format          = bbDesc.texture.format;
    tileDesc.texture.samples         = 1u;
    tileDesc.heap                    = memory_heap::gpu_only;
    tileDesc.usage                   = resource_usage::copy_source;

    subresource_data initData = {};
    initData.data        = neutralBytes.data();
    initData.row_pitch   = HSLB_TILE_W * bpp;
    initData.slice_pitch = HSLB_TILE_W * HSLB_TILE_H * bpp;

    resource neutralTex = { 0 };
    if (!dev->create_resource(tileDesc, &initData, resource_usage::copy_source, &neutralTex))
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_COPY_FAILED, bbDesc.texture.format, tileX, tileY,
            "Failed to create neutral 256x128 LUT upload texture.");
        return;
    }

    resource_desc backupDesc = tileDesc;
    backupDesc.usage = resource_usage::copy_dest | resource_usage::copy_source;
    resource backupTex = { 0 };
    if (!dev->create_resource(backupDesc, nullptr, resource_usage::copy_dest, &backupTex))
    {
        dev->destroy_resource(neutralTex);
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_COPY_FAILED, bbDesc.texture.format, tileX, tileY,
            "Failed to create 256x128 backbuffer backup texture.");
        return;
    }

    const subresource_box bbBox = {
        static_cast<int32_t>(tileX), static_cast<int32_t>(tileY), 0,
        static_cast<int32_t>(tileX + HSLB_TILE_W), static_cast<int32_t>(tileY + HSLB_TILE_H), 1
    };
    const subresource_box tileBox = { 0, 0, 0, static_cast<int32_t>(HSLB_TILE_W), static_cast<int32_t>(HSLB_TILE_H), 1 };

    // 1. Backup viewport center region so we can seamlessly restore it before Present
    cmdList->barrier(bbRes, resource_usage::render_target, resource_usage::copy_source);
    cmdList->copy_texture_region(bbRes, 0u, &bbBox, backupTex, 0u, &tileBox);
    cmdList->barrier(backupTex, resource_usage::copy_dest, resource_usage::copy_source);

    // 2. Inject Neutral 32^3 LUT tile into viewport center right before ReShade renders active color shaders
    cmdList->barrier(bbRes, resource_usage::copy_source, resource_usage::copy_dest);
    cmdList->copy_texture_region(neutralTex, 0u, &tileBox, bbRes, 0u, &bbBox);
    cmdList->barrier(bbRes, resource_usage::copy_dest, resource_usage::render_target);

    g_lutBakeInFlight   = true;
    g_lutBakeActiveSeq  = reqSeq;
    g_lutBakeTileX      = tileX;
    g_lutBakeTileY      = tileY;
    g_lutBakeFormat     = bbDesc.texture.format;
    g_lutBakeRuntime    = runtime;
    g_lutBakeDevice     = dev;
    g_lutBakeBackBuf    = bbRes;
    g_lutBakeNeutralTex = neutralTex;
    g_lutBakeBackupTex  = backupTex;
}

// ============================================================================
//  PHASE 2: READBACK PROCESSED 256x128 TILE & RESTORE BACKBUFFER (reshade_finish_effects)
// ============================================================================
static void FinishColorLutLiveBake(
    effect_runtime *runtime,
    command_list *cmdList,
    resource_view rtv,
    resource_view rtvSrgb)
{
    std::lock_guard<std::mutex> lock(g_lutBakeMutex);
    if (!g_lutBakeInFlight || runtime == nullptr || runtime != g_lutBakeRuntime)
        return;

    const uint32_t reqSeq = g_lutBakeActiveSeq;
    const uint32_t tileX  = g_lutBakeTileX;
    const uint32_t tileY  = g_lutBakeTileY;
    const format   bbFmt  = g_lutBakeFormat;
    device        *dev    = g_lutBakeDevice;
    command_queue *queue  = runtime->get_command_queue();

    if (dev == nullptr || queue == nullptr || cmdList == nullptr || g_lutBakeShmView == nullptr)
    {
        DestroyColorLutBakeTempResourcesLocked();
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_READBACK_FAILED, bbFmt, tileX, tileY,
            "Device or command queue unavailable during GPU LUT readback.");
        return;
    }

    resource bbRes = g_lutBakeBackBuf;
    if (bbRes.handle == 0 && rtv.handle != 0)
        bbRes = dev->get_resource_from_view(rtv);
    if (bbRes.handle == 0 && rtvSrgb.handle != 0)
        bbRes = dev->get_resource_from_view(rtvSrgb);

    uint32_t bpp = 0u;
    const LutBakeFmtKind fmtKind = ClassifyLutBakeFormat(bbFmt, bpp);

    resource_desc stDesc = {};
    stDesc.type                    = resource_type::texture_2d;
    stDesc.texture.width           = HSLB_TILE_W;
    stDesc.texture.height          = HSLB_TILE_H;
    stDesc.texture.depth_or_layers = 1u;
    stDesc.texture.levels          = 1u;
    stDesc.texture.format          = bbFmt;
    stDesc.texture.samples         = 1u;
    stDesc.heap                    = memory_heap::gpu_to_cpu;
    stDesc.usage                   = resource_usage::copy_dest;

    resource staging = { 0 };
    if (bbRes.handle == 0 || fmtKind == LutBakeFmtKind::Unsupported ||
        !dev->create_resource(stDesc, nullptr, resource_usage::copy_dest, &staging))
    {
        DestroyColorLutBakeTempResourcesLocked();
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_READBACK_FAILED, bbFmt, tileX, tileY,
            "Failed to allocate 256x128 GPU readback staging texture.");
        return;
    }

    const subresource_box bbBox = {
        static_cast<int32_t>(tileX), static_cast<int32_t>(tileY), 0,
        static_cast<int32_t>(tileX + HSLB_TILE_W), static_cast<int32_t>(tileY + HSLB_TILE_H), 1
    };
    const subresource_box tileBox = { 0, 0, 0, static_cast<int32_t>(HSLB_TILE_W), static_cast<int32_t>(HSLB_TILE_H), 1 };

    // 1. Copy processed 256x128 LUT tile from post-effects backbuffer to CPU-readable staging
    cmdList->barrier(bbRes, resource_usage::render_target, resource_usage::copy_source);
    cmdList->copy_texture_region(bbRes, 0u, &bbBox, staging, 0u, &tileBox);

    // 2. Restore original center backbuffer pixels immediately so the 1-frame capture is virtually invisible
    if (g_lutBakeBackupTex.handle != 0)
    {
        cmdList->barrier(bbRes, resource_usage::copy_source, resource_usage::copy_dest);
        cmdList->copy_texture_region(g_lutBakeBackupTex, 0u, &tileBox, bbRes, 0u, &bbBox);
        cmdList->barrier(bbRes, resource_usage::copy_dest, resource_usage::render_target);
    }
    else
    {
        cmdList->barrier(bbRes, resource_usage::copy_source, resource_usage::render_target);
    }

    queue->flush_immediate_command_list();
    queue->wait_idle();

    subresource_data mapped = {};
    const bool mappedOk = dev->map_texture_region(staging, 0u, nullptr, map_access::read_only, &mapped);
    bool unpackedOk = false;

    if (mappedOk && mapped.data != nullptr)
    {
        const uint32_t tightPitch = HSLB_TILE_W * bpp;
        const uint32_t srcPitch   = (mapped.row_pitch >= tightPitch) ? mapped.row_pitch : tightPitch;
        const auto *srcBase       = static_cast<const uint8_t *>(mapped.data);
        uint8_t *dstStrip         = g_lutBakeShmView->rgb8Strip;

        // Unpack 8x4 tile grid (256x128) directly into standard 1024x32 RGB8 strip
        for (uint32_t b = 0u; b < 32u; ++b)
        {
            const uint32_t sliceCol = b & 7u;
            const uint32_t sliceRow = b >> 3u;
            for (uint32_t g = 0u; g < 32u; ++g)
            {
                const uint32_t sy = sliceRow * 32u + g;
                const uint8_t *srcRow = srcBase + static_cast<size_t>(sy) * static_cast<size_t>(srcPitch);
                const size_t dstRowOff = static_cast<size_t>(g) * static_cast<size_t>(HSLB_STRIP_W);

                for (uint32_t r = 0u; r < 32u; ++r)
                {
                    const uint32_t sx = sliceCol * 32u + r;
                    const uint8_t *px = srcRow + static_cast<size_t>(sx) * static_cast<size_t>(bpp);
                    uint8_t outR = 0u, outG = 0u, outB = 0u;

                    if (fmtKind == LutBakeFmtKind::Rgba8)
                    {
                        outR = px[0]; outG = px[1]; outB = px[2];
                    }
                    else if (fmtKind == LutBakeFmtKind::Bgra8)
                    {
                        outR = px[2]; outG = px[1]; outB = px[0];
                    }
                    else if (fmtKind == LutBakeFmtKind::R10G10B10A2)
                    {
                        uint32_t v = 0u;
                        std::memcpy(&v, px, 4u);
                        outR = static_cast<uint8_t>(std::lround(static_cast<float>(v & 0x3FFu) * (255.0f / 1023.0f)));
                        outG = static_cast<uint8_t>(std::lround(static_cast<float>((v >> 10) & 0x3FFu) * (255.0f / 1023.0f)));
                        outB = static_cast<uint8_t>(std::lround(static_cast<float>((v >> 20) & 0x3FFu) * (255.0f / 1023.0f)));
                    }
                    else if (fmtKind == LutBakeFmtKind::Rgba16F)
                    {
                        uint16_t h4[4] = {};
                        std::memcpy(h4, px, 8u);
                        outR = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[0])) * 255.0f));
                        outG = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[1])) * 255.0f));
                        outB = static_cast<uint8_t>(std::lround(LutBakeLinearToSrgb(LutBakeHalfToFloat(h4[2])) * 255.0f));
                    }

                    const size_t dstIdx = (dstRowOff + static_cast<size_t>(b * 32u + r)) * 3u;
                    dstStrip[dstIdx + 0u] = outR;
                    dstStrip[dstIdx + 1u] = outG;
                    dstStrip[dstIdx + 2u] = outB;
                }
            }
        }
        unpackedOk = true;
    }

    if (mappedOk)
        dev->unmap_texture_region(staging, 0u);
    dev->destroy_resource(staging);
    DestroyColorLutBakeTempResourcesLocked();

    if (unpackedOk)
    {
        char msg[128] = {};
        std::snprintf(msg, sizeof(msg), "GPU-baked 32^3 3D LUT (256x128 center @ %u,%u)", tileX, tileY);
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_OK, bbFmt, tileX, tileY, msg);
    }
    else
    {
        PublishColorLutBakeResult(reqSeq, HSLB_STATUS_READBACK_FAILED, bbFmt, tileX, tileY,
            "Failed to map 256x128 GPU readback staging texture.");
    }
}

static inline void OnColorLutBakeDestroyRuntimeOrSwapchain(effect_runtime *runtime, device *dev)
{
    std::lock_guard<std::mutex> lock(g_lutBakeMutex);
    if ((runtime != nullptr && runtime == g_lutBakeRuntime) ||
        (dev != nullptr && dev == g_lutBakeDevice))
    {
        const uint32_t seq = g_lutBakeActiveSeq;
        const bool wasInFlight = g_lutBakeInFlight;
        DestroyColorLutBakeTempResourcesLocked();
        if (wasInFlight)
            PublishColorLutBakeResult(seq, HSLB_STATUS_READBACK_FAILED, format::unknown, 0u, 0u,
                "Swapchain destroyed during GPU LUT bake.");
    }
}

static inline void ShutdownColorLutLiveBaker()
{
    std::lock_guard<std::mutex> lock(g_lutBakeMutex);
    DestroyColorLutBakeTempResourcesLocked();
    CloseColorLutBakeIpc();
}
