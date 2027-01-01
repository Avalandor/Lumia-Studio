#pragma once

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"
#include "PreUiInjector.hpp"

// ============================================================================
//  ENGINE v2.0 - PHASE 4: NATIVE PRE-TONEMAP LINEAR HDR CAPTURE (HS_HDR_SCENE)
//  Captures FFXIV's full/scene-resolution linear floating-point HDR render
//  target (R16G16B16A16_FLOAT / R11G11B10_FLOAT) BEFORE FFXIV's SDR tonemapper
//  clips highlights > 1.0, and binds it to ReShade semantic HS_HDR_SCENE.
//
//  Safety Guarantees:
//    - On-demand draw hooks + lock-free idle fast-path & 0 bytes VRAM when disabled.
//    - Persistent g_hdrSeenRgba16f eliminates per-frame R11G11B10F <-> RGBA16F churn.
//    - Uses centralized RefreshPreUiBackbuffers() (zero cross-module RTV invalidation bug).
//    - Render-thread-only SRV detachment (never calls effect_runtime* from shutdown thread).
// ============================================================================

struct HdrCopySlot
{
    resource      tex    = { 0 };
    resource_view srv    = { 0 };
    uint32_t      width  = 0;
    uint32_t      height = 0;
    uint16_t      levels = 0;
    format        fmt    = format::unknown;
    format        srvFmt = format::unknown;
};

static std::atomic<bool>     g_hdrEnabled{ false };
static std::atomic<bool>     g_hdrIncludeNoDsv{ false };
static std::atomic<int32_t>  g_hdrInspectorMode{ 0 }; // 0=Off, 1=HDR Heatmap, 2=Raw HDR Preview
static std::atomic<bool>     g_hdrBindingsLive{ false };
static std::atomic<bool>     g_hdrHasResource{ false };
static std::atomic<bool>     g_hdrStartupCleared{ false };
static std::atomic<uint32_t> g_hdrSwpWidth{ 0 };
static std::atomic<uint32_t> g_hdrSwpHeight{ 0 };
static std::mutex            g_hdrResMutex;
static effect_runtime       *g_hdrRuntime       = nullptr;
static device               *g_hdrDevice        = nullptr;
static HdrCopySlot           g_hdrSlot          = {};
static bool                  g_hdrBindingsDirty = false;

// Persistent across frames to eliminate R11G11B10F <-> RGBA16F texture reallocation churn;
// reset only on destroy/resize, shutdown, disable, or consecutive misses.
static bool                  g_hdrSeenRgba16f   = false;

// Per-frame render-thread state (reset at end of OnPresent & on destroy/resize)
static bool                  g_hdrSeen3dScene      = false;
static bool                  g_hdrInSwapchainPass  = false;
static bool                  g_hdrReachedSwapchain = false;
static bool                  g_hdrInCandidatePass  = false;
static uint32_t              g_hdrCurrentDraws     = 0;
static resource              g_hdrCurrentRes       = { 0 };
static format                g_hdrCurrentFmt       = format::unknown;
static resource              g_hdrPendingRes       = { 0 };
static format                g_hdrPendingFmt       = format::unknown;
static bool                  g_hdrPendingDirty     = false;
static uint32_t              g_hdrSceneWidth       = 0;
static uint32_t              g_hdrSceneHeight      = 0;
static bool                  g_hdrCapturedThisFrame = false;
static uint32_t              g_hdrConsecutiveMisses = 0;
static uint32_t              g_hdrReportedState     = HSE2_STATE_STANDBY_V1;

static inline bool IsHdrColorFloatFormat(format fmt)
{
    switch (fmt)
    {
    case format::r16g16b16a16_float:
    case format::r11g11b10_float:
    case format::r32g32b32_float:
    case format::r32g32b32a32_float:
        return true;
    default:
        return false;
    }
}

static void UnbindHdrFromRuntimeLocked(effect_runtime *rt)
{
    if (rt != nullptr)
        rt->update_texture_bindings("HS_HDR_SCENE", { 0 }, { 0 });
    g_hdrBindingsLive.store(false, std::memory_order_release);
}

static void DestroyHdrResourcesLocked()
{
    if (g_hdrDevice != nullptr)
    {
        if (g_hdrSlot.srv.handle != 0)
            g_hdrDevice->destroy_resource_view(g_hdrSlot.srv);
        if (g_hdrSlot.tex.handle != 0)
            g_hdrDevice->destroy_resource(g_hdrSlot.tex);
    }
    std::memset(&g_hdrSlot, 0, sizeof(g_hdrSlot));
    g_hdrBindingsLive.store(false, std::memory_order_release);
    g_hdrHasResource.store(false, std::memory_order_release);
}

static void ResetHdrPerFrameState()
{
    g_hdrSeen3dScene       = false;
    g_hdrInSwapchainPass   = false;
    g_hdrReachedSwapchain  = false;
    g_hdrInCandidatePass   = false;
    g_hdrCurrentDraws      = 0;
    g_hdrCurrentRes        = { 0 };
    g_hdrCurrentFmt        = format::unknown;
    g_hdrPendingRes        = { 0 };
    g_hdrPendingFmt        = format::unknown;
    g_hdrPendingDirty      = false;
    g_hdrSceneWidth        = 0;
    g_hdrSceneHeight       = 0;
    g_hdrCapturedThisFrame = false;
}

static void UnbindHdrOnRenderThread(effect_runtime *runtime)
{
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    if (runtime != nullptr && g_hdrBindingsLive.load(std::memory_order_acquire))
        UnbindHdrFromRuntimeLocked(runtime);
    g_hdrRuntime = nullptr;
}

static void ShutdownHdrCapture()
{
    g_hdrEnabled.store(false, std::memory_order_release);
    g_hdrInspectorMode.store(0, std::memory_order_release);
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    // Never touch effect_runtime* from a non-render shutdown thread, and NEVER destroy the SRV
    // while ReShade still holds a live binding (prevents dangling-SRV Access Violation on Present).
    g_hdrRuntime = nullptr;
    if (!g_hdrBindingsLive.load(std::memory_order_acquire))
        DestroyHdrResourcesLocked();
    g_hdrDevice            = nullptr;
    g_hdrBindingsDirty     = false;
    g_hdrStartupCleared.store(false, std::memory_order_release);
    g_hdrSeenRgba16f       = false;
    g_hdrConsecutiveMisses = 0;
    g_hdrReportedState     = HSE2_STATE_STANDBY_V1;
    ResetHdrPerFrameState();
}

static void OnHdrDestroyRuntimeOrSwapchain(effect_runtime *rt, device *dev)
{
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    const bool matchRt  = (rt != nullptr && rt == g_hdrRuntime);
    const bool matchDev = (dev == nullptr && rt == nullptr) ||
                          (dev != nullptr && g_hdrDevice != nullptr && dev == g_hdrDevice);
    if (matchRt || matchDev)
    {
        if (g_hdrRuntime != nullptr && !matchRt)
            UnbindHdrFromRuntimeLocked(g_hdrRuntime);
        DestroyHdrResourcesLocked();
        ResetHdrPerFrameState();
        g_hdrSeenRgba16f = false;
        if (matchRt || (rt == nullptr && matchDev))
            g_hdrRuntime = nullptr;
        if (dev == nullptr || dev == g_hdrDevice)
            g_hdrDevice = nullptr;
        g_hdrBindingsDirty = true;
    }
}

static bool EnsureHdrCopySlotLocked(device *dev, resource srcRes, format effFmt)
{
    if (dev == nullptr || srcRes.handle == 0)
        return false;

    if (g_hdrDevice != dev)
    {
        DestroyHdrResourcesLocked();
        g_hdrDevice = dev;
    }

    const resource_desc srcDesc = dev->get_resource_desc(srcRes);
    if ((srcDesc.type != resource_type::texture_2d && srcDesc.type != resource_type::surface) ||
        srcDesc.texture.width < 16u || srcDesc.texture.height < 16u ||
        srcDesc.texture.samples > 1u || srcDesc.texture.depth_or_layers != 1u)
    {
        return false;
    }

    const uint16_t reqLevels = (srcDesc.texture.levels > 0u) ? srcDesc.texture.levels : 1u;
    const format   srvFmt    = (effFmt != format::unknown) ? effFmt : format_to_default_typed(srcDesc.texture.format, 0);

    const bool matches =
        (g_hdrSlot.tex.handle != 0) &&
        (g_hdrSlot.srv.handle != 0) &&
        (g_hdrSlot.width  == srcDesc.texture.width) &&
        (g_hdrSlot.height == srcDesc.texture.height) &&
        (g_hdrSlot.levels == reqLevels) &&
        (g_hdrSlot.fmt    == srcDesc.texture.format) &&
        (g_hdrSlot.srvFmt == srvFmt);

    if (matches)
        return true;

    // CRITICAL 4K/8K Hotsampling Safety: Unbind old SRV from ReShade BEFORE destroying it
    if (g_hdrBindingsLive.load(std::memory_order_acquire) && g_hdrRuntime != nullptr)
        UnbindHdrFromRuntimeLocked(g_hdrRuntime);
    if (g_hdrSlot.srv.handle != 0) { dev->destroy_resource_view(g_hdrSlot.srv); g_hdrSlot.srv = { 0 }; }
    if (g_hdrSlot.tex.handle != 0) { dev->destroy_resource(g_hdrSlot.tex);      g_hdrSlot.tex = { 0 }; }
    g_hdrSlot.width = 0; g_hdrSlot.height = 0; g_hdrSlot.levels = 0;
    g_hdrSlot.fmt = format::unknown; g_hdrSlot.srvFmt = format::unknown;
    g_hdrHasResource.store(false, std::memory_order_release);
    g_hdrBindingsDirty = true;

    resource_desc dstDesc = {};
    dstDesc.type                    = resource_type::texture_2d;
    dstDesc.texture.width           = srcDesc.texture.width;
    dstDesc.texture.height          = srcDesc.texture.height;
    dstDesc.texture.depth_or_layers = 1;
    dstDesc.texture.levels          = reqLevels;
    dstDesc.texture.format          = srcDesc.texture.format;
    dstDesc.texture.samples         = 1;
    dstDesc.heap                    = memory_heap::gpu_only;
    dstDesc.usage                   = resource_usage::copy_dest | resource_usage::shader_resource;
    dstDesc.flags                   = resource_flags::none;

    resource newTex = { 0 };
    if (!dev->create_resource(dstDesc, nullptr, resource_usage::shader_resource, &newTex))
        return false;

    resource_view newSrv = { 0 };
    if (!dev->create_resource_view(
            newTex, resource_usage::shader_resource, resource_view_desc(srvFmt), &newSrv))
    {
        dev->destroy_resource(newTex);
        return false;
    }

    g_hdrSlot.tex    = newTex;
    g_hdrSlot.srv    = newSrv;
    g_hdrSlot.width  = srcDesc.texture.width;
    g_hdrSlot.height = srcDesc.texture.height;
    g_hdrSlot.levels = reqLevels;
    g_hdrSlot.fmt    = srcDesc.texture.format;
    g_hdrSlot.srvFmt = srvFmt;
    g_hdrHasResource.store(true, std::memory_order_release);
    g_hdrBindingsDirty = true;
    return true;
}

static void NotifyHdrDraw()
{
    if (!g_hdrEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_hdrReachedSwapchain)
        return;

    if (g_hdrInSwapchainPass)
    {
        g_hdrReachedSwapchain = true;
        return;
    }

    if (g_hdrInCandidatePass)
        ++g_hdrCurrentDraws;
}

static void FlushPendingHdrCopy(command_list *cmd_list, device *dev)
{
    if (!g_hdrPendingDirty || g_hdrPendingRes.handle == 0 || cmd_list == nullptr || dev == nullptr)
        return;

    if (g_shuttingDown.load(std::memory_order_acquire) ||
        g_puiReloadCooldownFrames.load(std::memory_order_acquire) > 0)
    {
        g_hdrPendingDirty = false;
        return;
    }

    std::unique_lock<std::mutex> lock(g_hdrResMutex, std::try_to_lock);
    if (lock.owns_lock() && EnsureHdrCopySlotLocked(dev, g_hdrPendingRes, g_hdrPendingFmt))
    {
        cmd_list->copy_resource(g_hdrPendingRes, g_hdrSlot.tex);
        g_hdrCapturedThisFrame = true;
    }
    g_hdrPendingDirty = false;
}

static void ProcessHdrBindRenderTargets(
    command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
{
    if (!g_hdrEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_hdrReachedSwapchain)
        return;
    if (cmd_list == nullptr)
        return;

    device *dev = cmd_list->get_device();
    if (dev == nullptr)
        return;

    const bool includeNoDsv = g_hdrIncludeNoDsv.load(std::memory_order_relaxed);

    resource newR0 = { 0 };
    if (count >= 1u && rtvs != nullptr && rtvs[0].handle != 0)
        newR0 = dev->get_resource_from_view(rtvs[0]);

    // 1. If we were inside a qualifying HDR color RT pass, check if FFXIV is switching away
    if (g_hdrInCandidatePass)
    {
        const bool samePass = (count == 1u && newR0.handle != 0 && newR0.handle == g_hdrCurrentRes.handle &&
                               (includeNoDsv || dsv.handle != 0));
        if (samePass)
            return;

        if (g_hdrCurrentDraws >= 1u && g_hdrCurrentRes.handle != 0)
        {
            g_hdrPendingRes   = g_hdrCurrentRes;
            g_hdrPendingFmt   = g_hdrCurrentFmt;
            g_hdrPendingDirty = true;
        }

        g_hdrInCandidatePass = false;
        g_hdrCurrentDraws    = 0;
        g_hdrCurrentRes      = { 0 };
        g_hdrCurrentFmt      = format::unknown;
    }

    g_hdrInSwapchainPass = false;

    // 2. Deferred Flush Trigger A (Mode 0 Pre-Bloom)
    if (!includeNoDsv && g_hdrPendingDirty && dsv.handle == 0 && newR0.handle != 0 && newR0.handle == g_hdrPendingRes.handle)
    {
        FlushPendingHdrCopy(cmd_list, dev);
    }

    if (count == 0u || rtvs == nullptr)
        return;

    const uint32_t swpW = g_hdrSwpWidth.load(std::memory_order_relaxed);
    const uint32_t swpH = g_hdrSwpHeight.load(std::memory_order_relaxed);

    // 3. Track G-Buffer / 3D scene start & detect real SwapChain blit stop boundary
    if (count >= 3u && dsv.handle != 0)
    {
        if (newR0.handle != 0)
        {
            const resource_desc mrtDesc = dev->get_resource_desc(newR0);
            const uint32_t minMrtW = (swpW > 640u) ? (swpW / 2u) : 320u;
            const uint32_t minMrtH = (swpH > 360u) ? (swpH / 2u) : 180u;
            if ((mrtDesc.type == resource_type::texture_2d || mrtDesc.type == resource_type::surface) &&
                mrtDesc.texture.width >= minMrtW && mrtDesc.texture.height >= minMrtH)
            {
                g_hdrSeen3dScene = true;
            }
        }
        return;
    }

    if (newR0.handle == 0)
        return;

    if (g_hdrSeen3dScene && count == 1u && dsv.handle == 0 && IsPreUiKnownBackbuffer(newR0.handle))
    {
        if (g_hdrPendingDirty)
            FlushPendingHdrCopy(cmd_list, dev);
        g_hdrInSwapchainPass = true;
        return;
    }

    // 4. Check if newly bound single-RT pass is a qualifying linear HDR scene color buffer
    if (count != 1u)
        return;

    const resource_desc rdesc = dev->get_resource_desc(newR0);
    if ((rdesc.type != resource_type::texture_2d && rdesc.type != resource_type::surface) ||
        rdesc.texture.samples > 1u)
    {
        return;
    }

    const resource_view_desc vdesc = dev->get_resource_view_desc(rtvs[0]);
    const format effFmt = (vdesc.format != format::unknown) ? vdesc.format : rdesc.texture.format;
    if (!IsHdrColorFloatFormat(effFmt))
        return;

    const bool isRgba16f = (effFmt == format::r16g16b16a16_float || effFmt == format::r32g32b32a32_float);
    if (isRgba16f)
        g_hdrSeenRgba16f = true;
    else if (g_hdrSeenRgba16f)
        return;

    const uint32_t w = rdesc.texture.width;
    const uint32_t h = rdesc.texture.height;
    const uint32_t minSceneW = (swpW > 640u) ? (swpW / 2u) : 320u;
    const uint32_t minSceneH = (swpH > 360u) ? (swpH / 2u) : 180u;

    if (w < minSceneW || h < minSceneH)
        return;

    if (swpW >= 640u && swpH >= 360u)
    {
        const float rtAspect  = static_cast<float>(w) / static_cast<float>(h);
        const float swpAspect = static_cast<float>(swpW) / static_cast<float>(swpH);
        if (rtAspect < (swpAspect * 0.85f) || rtAspect > (swpAspect * 1.15f))
            return;
    }

    if (dsv.handle != 0)
    {
        if (w < g_hdrSceneWidth || h < g_hdrSceneHeight)
            return;

        g_hdrSeen3dScene     = true;
        g_hdrSceneWidth      = w;
        g_hdrSceneHeight     = h;
        g_hdrInCandidatePass = true;
        g_hdrCurrentDraws    = 0;
        g_hdrCurrentRes      = newR0;
        g_hdrCurrentFmt      = effFmt;
        return;
    }

    if (includeNoDsv && g_hdrSeen3dScene)
    {
        const bool matchesScene =
            (g_hdrSceneWidth > 0u && w == g_hdrSceneWidth && h == g_hdrSceneHeight) ||
            (g_hdrSceneWidth == 0u && swpW > 0u && w >= (swpW * 3u) / 4u && h >= (swpH * 3u) / 4u);

        if (matchesScene)
        {
            g_hdrInCandidatePass = true;
            g_hdrCurrentDraws    = 0;
            g_hdrCurrentRes      = newR0;
            g_hdrCurrentFmt      = effFmt;
        }
    }
}

static bool IsHdrSceneAvailableForShaders()
{
    // Strict current-frame check prevents 1-frame stale HDR flash on loading screens / cuts
    return g_hdrEnabled.load(std::memory_order_relaxed) &&
           g_hdrCapturedThisFrame &&
           g_hdrBindingsLive.load(std::memory_order_acquire);
}

static int32_t GetHdrInspectorModeForShaders()
{
    return IsHdrSceneAvailableForShaders() ? g_hdrInspectorMode.load(std::memory_order_relaxed) : 0;
}

static void SyncHdrBindingsOnBeginEffects(effect_runtime *runtime)
{
    if (runtime == nullptr)
        return;

    const bool enabled = g_hdrEnabled.load(std::memory_order_relaxed);
    // Lock-free idle fast-path when disabled and already clean
    if (!enabled &&
        !g_hdrBindingsLive.load(std::memory_order_acquire) &&
        !g_hdrHasResource.load(std::memory_order_acquire) &&
        g_hdrStartupCleared.load(std::memory_order_acquire))
    {
        return;
    }

    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    g_hdrRuntime = runtime;

    if (!enabled)
    {
        if (g_hdrBindingsLive.load(std::memory_order_acquire) || !g_hdrStartupCleared.load(std::memory_order_acquire))
        {
            UnbindHdrFromRuntimeLocked(runtime);
            g_hdrStartupCleared.store(true, std::memory_order_release);
        }
        if (g_hdrSlot.tex.handle != 0 || g_hdrSlot.srv.handle != 0)
            DestroyHdrResourcesLocked();
        g_hdrBindingsDirty = false;
        return;
    }

    const bool ready = (g_hdrSlot.srv.handle != 0);
    if (!ready)
    {
        if (g_hdrBindingsLive.load(std::memory_order_acquire) || !g_hdrStartupCleared.load(std::memory_order_acquire))
        {
            UnbindHdrFromRuntimeLocked(runtime);
            g_hdrStartupCleared.store(true, std::memory_order_release);
        }
        return;
    }

    if (g_hdrBindingsDirty || !g_hdrBindingsLive.load(std::memory_order_acquire))
    {
        runtime->update_texture_bindings("HS_HDR_SCENE", g_hdrSlot.srv, g_hdrSlot.srv);
        g_hdrBindingsLive.store(true, std::memory_order_release);
        g_hdrBindingsDirty = false;
        g_hdrStartupCleared.store(true, std::memory_order_release);
    }
}

static void MarkHdrBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    g_hdrBindingsDirty = true;
}

static uint32_t FinalizeHdrOnPresent(
    effect_runtime *runtime,
    bool wantHdr,
    bool includeNoDsv,
    int32_t inspectorMode,
    uint32_t swpWidth,
    uint32_t swpHeight)
{
    g_hdrIncludeNoDsv.store(includeNoDsv, std::memory_order_relaxed);
    g_hdrInspectorMode.store(wantHdr ? inspectorMode : 0, std::memory_order_relaxed);
    g_hdrSwpWidth.store(swpWidth, std::memory_order_relaxed);
    g_hdrSwpHeight.store(swpHeight, std::memory_order_relaxed);

    if (!wantHdr)
    {
        // Lock-free idle fast-path when already disabled and clean
        if (!g_hdrEnabled.load(std::memory_order_relaxed) &&
            !g_hdrBindingsLive.load(std::memory_order_acquire) &&
            !g_hdrHasResource.load(std::memory_order_acquire))
        {
            g_hdrReportedState = HSE2_STATE_STANDBY_V1;
            return g_hdrReportedState;
        }

        g_hdrEnabled.store(false, std::memory_order_release);
        g_hdrSeenRgba16f       = false;
        g_hdrConsecutiveMisses = 0;
        g_hdrReportedState     = HSE2_STATE_STANDBY_V1;
        ResetHdrPerFrameState();

        std::lock_guard<std::mutex> lock(g_hdrResMutex);
        if (runtime != nullptr)
            g_hdrRuntime = runtime;
        if (g_hdrBindingsLive.load(std::memory_order_acquire) && runtime != nullptr)
            UnbindHdrFromRuntimeLocked(runtime);
        if (g_hdrSlot.tex.handle != 0 || g_hdrSlot.srv.handle != 0)
            DestroyHdrResourcesLocked();

        return g_hdrReportedState;
    }

    if (runtime != nullptr)
    {
        {
            std::lock_guard<std::mutex> lock(g_hdrResMutex);
            g_hdrRuntime = runtime;
        }
        // Use centralized Pre-UI backbuffer refresher so cached RTVs are always invalidated on resize
        RefreshPreUiBackbuffers(runtime);
    }

    if (g_hdrCapturedThisFrame)
    {
        g_hdrConsecutiveMisses = 0;
        g_hdrReportedState     = HSE2_STATE_ACTIVE;
    }
    else
    {
        if (g_hdrConsecutiveMisses < 120u)
            ++g_hdrConsecutiveMisses;
        // If HDR misses persistently (e.g. engine changed format), allow re-detecting R11G11B10F fallback
        if (g_hdrConsecutiveMisses >= 10u)
            g_hdrSeenRgba16f = false;
        g_hdrReportedState = (g_hdrConsecutiveMisses >= 60u) ? HSE2_STATE_FALLBACK_V1 : HSE2_STATE_WAITING;
    }

    ResetHdrPerFrameState();
    g_hdrEnabled.store(true, std::memory_order_release);
    return g_hdrReportedState;
}
