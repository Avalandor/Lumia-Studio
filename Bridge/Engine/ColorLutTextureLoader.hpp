#pragma once

#include <cstdint>
#include <cstring>
#include <mutex>
#include <vector>
#include <windows.h>

#include <reshade.hpp>

using namespace reshade::api;

// ============================================================================
//  COLOR LAB 3D LUT LIVE GPU TEXTURE LOADER (Channel 2 Companion — HS_COLORLAB_LUT)
//  Reads a 32x32x32 (1024x32 RGBA8) baked 3D LUT directly from PID-scoped MMF
//  Local\LumiaColorLutIPC_v1_<PID> and binds it to ReShade semantic
//  HS_COLORLAB_LUT via update_texture_bindings() for instant <1ms hot-swapping
//  with ZERO stutter, ZERO shader recompile, and ZERO VRAM when inactive!
// ============================================================================

constexpr uint32_t HS_COLOR_LUT_MAGIC   = 0x48434C55u; // 'HCLU'
constexpr uint32_t HS_COLOR_LUT_VERSION = 1u;
constexpr uint32_t HS_COLOR_LUT_WIDTH   = 1024u;
constexpr uint32_t HS_COLOR_LUT_HEIGHT  = 32u;
constexpr uint32_t HS_COLOR_LUT_BYTES   = HS_COLOR_LUT_WIDTH * HS_COLOR_LUT_HEIGHT * 4u; // 131,072 bytes

#pragma pack(push, 4)
struct HSColorLutIpcV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t active;
    uint8_t  pixels[HS_COLOR_LUT_BYTES];
};
#pragma pack(pop)
static_assert(sizeof(HSColorLutIpcV1) == 131088, "HSColorLutIpcV1 ABI size mismatch");

static HANDLE           g_lutShmHandle  = nullptr;
static void            *g_lutShmView    = nullptr;
static std::mutex       g_lutTexMutex;
static effect_runtime  *g_lutTexRuntime = nullptr;
static device          *g_lutTexDevice  = nullptr;
static resource         g_lutTexRes       = { 0 };
static resource_view    g_lutTexSrv       = { 0 };
static uint32_t         g_lutLoadedTexKey = 0;
static float            g_lutStrength     = 0.0f;
static bool             g_lutTexDirty     = false;
static bool             g_lutTexBound     = false;
static bool             g_lutLastActive   = false;

static void TryOpenColorLutIpcMemory()
{
    if (g_lutShmView != nullptr)
        return;

    wchar_t mapName[128] = {};
    swprintf_s(mapName, L"Local\\LumiaColorLutIPC_v1_%lu", GetCurrentProcessId());
    g_lutShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_lutShmHandle == nullptr)
        return;

    g_lutShmView = MapViewOfFile(g_lutShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSColorLutIpcV1));
    if (g_lutShmView == nullptr)
    {
        CloseHandle(g_lutShmHandle);
        g_lutShmHandle = nullptr;
    }
}

static void CloseColorLutIpcMemory()
{
    if (g_lutShmView != nullptr)
    {
        UnmapViewOfFile(g_lutShmView);
        g_lutShmView = nullptr;
    }
    if (g_lutShmHandle != nullptr)
    {
        CloseHandle(g_lutShmHandle);
        g_lutShmHandle = nullptr;
    }
}

static void DestroyColorLutTextureLocked()
{
    if (g_lutTexRuntime != nullptr && g_lutTexBound)
    {
        g_lutTexRuntime->update_texture_bindings("HS_COLORLAB_LUT", { 0 }, { 0 });
        g_lutTexBound = false;
    }
    if (g_lutTexDevice != nullptr)
    {
        if (g_lutTexSrv.handle != 0)
        {
            g_lutTexDevice->destroy_resource_view(g_lutTexSrv);
            g_lutTexSrv = { 0 };
        }
        if (g_lutTexRes.handle != 0)
        {
            g_lutTexDevice->destroy_resource(g_lutTexRes);
            g_lutTexRes = { 0 };
        }
    }
}

static bool TryReadColorLutSeqlockHeader(uint32_t &outSeq, uint32_t &outActive)
{
    if (g_lutShmView == nullptr)
        return false;

    const volatile auto *hdr = reinterpret_cast<const volatile HSColorLutIpcV1 *>(g_lutShmView);
    const uint32_t s1 = hdr->sequence;
    if ((s1 & 1u) != 0u)
        return false;
    MemoryBarrier();
    const uint32_t magic  = hdr->magic;
    const uint32_t ver    = hdr->version;
    const uint32_t active = hdr->active;
    MemoryBarrier();
    const uint32_t s2 = hdr->sequence;
    if (s1 != s2 || magic != HS_COLOR_LUT_MAGIC || ver != HS_COLOR_LUT_VERSION)
        return false;

    outSeq    = s1;
    outActive = active;
    return true;
}

static bool TryReadColorLutPixels(uint32_t expectedSeq, std::vector<uint8_t> &outPixels)
{
    if (g_lutShmView == nullptr)
        return false;

    outPixels.resize(HS_COLOR_LUT_BYTES);
    const volatile auto *hdr = reinterpret_cast<const volatile HSColorLutIpcV1 *>(g_lutShmView);
    const auto *src = reinterpret_cast<const HSColorLutIpcV1 *>(g_lutShmView);

    for (int attempt = 0; attempt < 3; ++attempt)
    {
        const uint32_t s1 = hdr->sequence;
        if ((s1 & 1u) != 0u)
            return false;
        MemoryBarrier();
        if (hdr->magic != HS_COLOR_LUT_MAGIC || hdr->version != HS_COLOR_LUT_VERSION || hdr->active == 0u)
            return false;
        std::memcpy(outPixels.data(), src->pixels, HS_COLOR_LUT_BYTES);
        MemoryBarrier();
        const uint32_t s2 = hdr->sequence;
        if (s1 == s2 && (expectedSeq == 0u || s1 == expectedSeq))
            return true;
    }
    return false;
}

static void SyncColorLutTextureForChannel2(effect_runtime *runtime, uint32_t frameTick, bool colorActive)
{
    if (runtime == nullptr)
        return;

    if (g_lutShmView == nullptr && (frameTick % 30u) == 10u)
        TryOpenColorLutIpcMemory();

    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    device *dev = runtime->get_device();
    if (dev == nullptr)
        return;

    if (g_lutTexDevice != nullptr && g_lutTexDevice != dev)
    {
        DestroyColorLutTextureLocked();
        g_lutLoadedTexKey = 0;
        g_lutStrength     = 0.0f;
        g_lutLastActive   = false;
    }
    g_lutTexRuntime = runtime;
    g_lutTexDevice  = dev;

    uint32_t shmSeq = 0;
    uint32_t shmActive = 0;
    const bool hasHeader = TryReadColorLutSeqlockHeader(shmSeq, shmActive);

    if (!colorActive || !hasHeader || shmActive == 0u)
    {
        if (g_lutTexBound)
        {
            runtime->update_texture_bindings("HS_COLORLAB_LUT", { 0 }, { 0 });
            g_lutTexBound = false;
        }
        if (hasHeader && shmActive == 0u && g_lutTexRes.handle != 0)
        {
            // Release 128 KB GPU texture immediately when no Base LUT is active (0 KB idle VRAM)
            DestroyColorLutTextureLocked();
            g_lutLoadedTexKey = 0;
        }
        g_lutStrength   = 0.0f;
        g_lutLastActive = false;
        return;
    }

    // Decode packed Active word (bit 31 sentinel: bits 1..10 = strength 0..1000, bits 11..30 = 20-bit texRev).
    // Backward-compatible with legacy Active == 1u (strength 1.0, keyed by shmSeq).
    float decodedStrength = 1.0f;
    uint32_t texKey = shmSeq;
    if ((shmActive & 0x80000000u) != 0u)
    {
        const uint32_t strengthQ = (shmActive >> 1) & 0x3FFu;
        decodedStrength = static_cast<float>((std::min)(strengthQ, 1000u)) * 0.001f;
        texKey = (shmActive >> 11) & 0xFFFFFu;
    }
    g_lutStrength = decodedStrength;

    if (texKey != g_lutLoadedTexKey || g_lutTexSrv.handle == 0)
    {
        std::vector<uint8_t> pixels;
        if (TryReadColorLutPixels(shmSeq, pixels))
        {
            DestroyColorLutTextureLocked();

            resource_desc desc(
                HS_COLOR_LUT_WIDTH, HS_COLOR_LUT_HEIGHT, 1, 1,
                format::r8g8b8a8_unorm, 1,
                memory_heap::gpu_only,
                resource_usage::shader_resource);
            subresource_data initData = {};
            initData.data        = pixels.data();
            initData.row_pitch   = HS_COLOR_LUT_WIDTH * 4u;
            initData.slice_pitch = HS_COLOR_LUT_BYTES;

            resource newRes = { 0 };
            if (dev->create_resource(desc, &initData, resource_usage::shader_resource, &newRes))
            {
                resource_view newSrv = { 0 };
                if (dev->create_resource_view(newRes, resource_usage::shader_resource, resource_view_desc(format::r8g8b8a8_unorm), &newSrv))
                {
                    g_lutTexRes       = newRes;
                    g_lutTexSrv       = newSrv;
                    g_lutLoadedTexKey = texKey;
                    g_lutTexDirty     = true;
                }
                else
                {
                    dev->destroy_resource(newRes);
                }
            }
        }
    }

    if (g_lutTexSrv.handle != 0 && (g_lutTexDirty || !g_lutTexBound))
    {
        runtime->update_texture_bindings("HS_COLORLAB_LUT", g_lutTexSrv, g_lutTexSrv);
        g_lutTexBound = true;
        g_lutTexDirty = false;
    }
    g_lutLastActive = (g_lutTexSrv.handle != 0 && g_lutTexBound);
}

static inline void MarkColorLutBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    // Keep g_lutTexBound intact so single-effect reloads never skip unbind before destroy_resource_view().
    g_lutTexDirty = true;
}

static inline void OnColorLutDestroyRuntimeOrSwapchain(effect_runtime *runtime, device *dev)
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    if ((runtime != nullptr && runtime == g_lutTexRuntime) ||
        (dev != nullptr && dev == g_lutTexDevice))
    {
        DestroyColorLutTextureLocked();
        g_lutTexRuntime   = nullptr;
        g_lutTexDevice    = nullptr;
        g_lutLoadedTexKey = 0;
        g_lutStrength     = 0.0f;
        g_lutLastActive   = false;
    }
}

static inline void UnbindColorLutOnRenderThread(effect_runtime *runtime)
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    if (runtime != nullptr && g_lutTexBound)
        runtime->update_texture_bindings("HS_COLORLAB_LUT", { 0 }, { 0 });
    g_lutTexBound   = false;
    g_lutTexRuntime = nullptr;
    g_lutStrength   = 0.0f;
    g_lutLastActive = false;
}

static inline void ShutdownColorLutLoader()
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    g_lutTexRuntime = nullptr;
    if (!g_lutTexBound)
        DestroyColorLutTextureLocked();
    g_lutTexDevice    = nullptr;
    g_lutLoadedTexKey = 0;
    g_lutStrength     = 0.0f;
    g_lutLastActive   = false;
    CloseColorLutIpcMemory();
}

static inline bool HasColorLutGpuTexture()
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    return g_lutTexSrv.handle != 0 && g_lutTexBound && g_lutLastActive;
}

static inline float GetColorLutGpuStrength()
{
    std::lock_guard<std::mutex> lock(g_lutTexMutex);
    return (g_lutTexSrv.handle != 0 && g_lutTexBound && g_lutLastActive) ? g_lutStrength : 0.0f;
}
