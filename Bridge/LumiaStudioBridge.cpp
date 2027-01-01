// ============================================================================
//  LumiaStudioBridge.cpp  (Unified 10-Channel Bridge + Engine v2.0)
//  ReShade 6.0+ (API v10+) Add-on Bridge for Lumia Studio:
//    - Channel 1:  LumiaStudio  (GPose 20-Light Studio Lighting IPC v6 + IES LUT)
//    - Channel 2:  LumiaColor   (Camera ISP & Color Grading Studio IPC v3)
//    - Channel 3:  LumiaOptics  (Camera Optics & 3D Target-AF DoF IPC v2)
//    - Channel 4:  LumiaSSGI    (Live-FOV & Motion-Aware SSGI/AO IPC v2)
//    - Channel 5:  LumiaGodRays (3D-Tracked Screen-Space GodRays IPC v1)
//    - Channel 6:  LumiaVertPrev(Live 90 deg Upright Vertical Previewer IPC v1)
//    - Channel 7:  LumiaStage   (Depth-Keyed Virtual Stage Backdrop IPC v1)
//    - Channel 8:  LumiaEngineV2(Native Pre-UI, G-Buffer, HDR & Pass Logger)
//    - Channel 9:  LumiaParticles(Depth-Occluded 3D Studio Particles IPC v1)
//    - Channel 10: LumiaComposer + 10B Parameter Inspector (ABI v2 Ring Buffers)
// ============================================================================

#include "Core/BridgeCommon.hpp"
#include "Engine/StageTextureLoader.hpp"
#include "Engine/ParticleTextureLoader.hpp"
#include "Engine/ColorLutTextureLoader.hpp"
#include "Engine/ColorLutLiveBaker.hpp"
#include "Engine/LiveHistogramCapture.hpp"
#include "Channels/IpcStructs.hpp"
#include "Channels/ShmChannels.hpp"
#include "Channels/UniformUpdates.hpp"
#include "Channels/PresentStatus.hpp"
#include "Channels/ComposerChannel.hpp"
#include "Channels/ComposerParamChannel.hpp"
#include "Engine/EngineV2Types.hpp"
#include "Engine/PreUiInjector.hpp"
#include "Engine/GBufferCapture.hpp"
#include "Engine/HdrCapture.hpp"
#include "Engine/HdrExrExporter.hpp"
#include "Engine/FramePassLogger.hpp"

// Dirty-check cache for per-frame Engine v2.0 shader uniforms (Camera Basis & G-Buffer/HDR flags)
struct EngineV2UniformCache
{
    bool    valid      = false;
    int32_t hasGb      = -1;
    int32_t hasGbTex   = -1;
    int32_t hasHdr     = -1;
    int32_t hdrInsp    = -1;
    float   camR[4]    = {};
    float   camU[4]    = {};
    float   camF[4]    = {};
};
static EngineV2UniformCache g_e2UniformCache = {};
static std::atomic<DWORD>   g_presentThreadId{ 0 };
static HANDLE               g_singleInstanceMutex = nullptr;

// Per-PID existence-only named mutex (bInitialOwner = FALSE):
// - Blocks same-thread AND cross-thread duplicate bridge instances in the same FFXIV PID.
// - CloseHandle() works cleanly from any thread without ReleaseMutex ownership issues,
//   keeping Dalamud dev hot-reloads working seamlessly.
static bool AcquireBridgeSingleInstanceLock()
{
    if (g_singleInstanceMutex != nullptr)
        return true;

    wchar_t mutexName[96] = {};
    if (!MakePidMapName(mutexName, L"Local\\LumiaStudioBridgeActive"))
        return false;

    HANDLE h = CreateMutexW(nullptr, FALSE, mutexName);
    if (h == nullptr)
        return false;

    if (GetLastError() == ERROR_ALREADY_EXISTS)
    {
        CloseHandle(h);
        return false;
    }

    g_singleInstanceMutex = h;
    return true;
}

static void ReleaseBridgeSingleInstanceLock()
{
    if (g_singleInstanceMutex != nullptr)
    {
        CloseHandle(g_singleInstanceMutex);
        g_singleInstanceMutex = nullptr;
    }
}

static void InvalidateEngineV2UniformCache()
{
    g_e2UniformCache.valid = false;
}

static void HandleRuntimeSwitch(effect_runtime *runtime)
{
    RequestPreUiReloadCooldown(12);
    ResetUniformCachesForRuntime(runtime);
    InvalidateEngineV2UniformCache();
    MarkGBufferBindingsDirtyForReload();
    MarkHdrBindingsDirtyForReload();
    MarkStageTextureBindingsDirtyForReload();
    MarkParticleTextureBindingsDirtyForReload();
    MarkColorLutBindingsDirtyForReload();
}

// Safely resets Engine v2.0 shader uniforms & detaches ReShade SRVs on the render thread
// before ShutdownBridgeInternal unregisters events and frees GPU resources.
static void PerformRenderThreadTeardown(effect_runtime *runtime)
{
    if (g_renderTeardownDone.load(std::memory_order_acquire))
        return;

    if (runtime != nullptr)
    {
        const int32_t zero = 0;
        if (g_u.hasGBuffer.handle    != 0) runtime->set_uniform_value_int(g_u.hasGBuffer,    &zero, 1);
        if (g_gu.hasGBuffer.handle   != 0) runtime->set_uniform_value_int(g_gu.hasGBuffer,   &zero, 1);
        if (g_cu.hasHdrScene.handle  != 0) runtime->set_uniform_value_int(g_cu.hasHdrScene,  &zero, 1);
        if (g_cu.hdrInspector.handle != 0) runtime->set_uniform_value_int(g_cu.hdrInspector, &zero, 1);
        if (g_cu.hasGBuffer.handle   != 0) runtime->set_uniform_value_int(g_cu.hasGBuffer,   &zero, 1);
        if (g_ou.hasHdrScene.handle  != 0) runtime->set_uniform_value_int(g_ou.hasHdrScene,  &zero, 1);

        UnbindGBufferOnRenderThread(runtime);
        UnbindHdrOnRenderThread(runtime);
        UnbindStageTextureOnRenderThread(runtime);
        UnbindParticleTextureOnRenderThread(runtime);
        UnbindColorLutOnRenderThread(runtime);
    }

    SyncEngineV2OnDemandHooks(false, false);
    InvalidateEngineV2UniformCache();
    g_renderTeardownDone.store(true, std::memory_order_release);
}

// ============================================================================
//  RESHADE RUNTIME CALLBACKS
// ============================================================================
static void OnBridgeReloadedEffects(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered) return;

    // Pause Pre-UI injection briefly after any ReShade reload (manual overlay or Lumia Composer)
    RequestPreUiReloadCooldown(12);
    OnReloadedEffects(runtime);
    OnPreUiReloadedEffects(runtime);
    OnComposerReloadedEffects(runtime);
    OnComposerParamReloadedEffects(runtime);
    InvalidateEngineV2UniformCache();
    MarkGBufferBindingsDirtyForReload();
    MarkHdrBindingsDirtyForReload();
    MarkStageTextureBindingsDirtyForReload();
    MarkParticleTextureBindingsDirtyForReload();
    MarkColorLutBindingsDirtyForReload();
}

static void OnBridgeSetCurrentPresetPath(effect_runtime *runtime, const char *)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;
    // Pause Pre-UI injection during manual ReShade overlay or Composer preset switches
    RequestPreUiReloadCooldown(15);
    OnComposerPresetChanged(runtime);
}

static bool OnBridgeSetTechniqueState(effect_runtime *runtime, effect_technique, bool)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return false;
    OnComposerOverlayMutated();
    return false;
}

static bool OnBridgeReorderTechniques(effect_runtime *runtime, size_t, effect_technique *)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return false;
    OnComposerOverlayMutated();
    return false;
}

static void OnBridgeDestroyEffectRuntime(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered) return;

    OnGBufferDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnHdrDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnStageTextureDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnParticleTextureDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnColorLutDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnColorLutBakeDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnLiveHistogramDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnPreUiDestroyEffectRuntime(runtime);
    InvalidateEngineV2UniformCache();
}

static void OnBridgeDestroySwapchain(swapchain *swp)
{
    CallbackGuard guard;
    if (!guard.entered) return;

    OnGBufferDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnHdrDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnStageTextureDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnParticleTextureDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnColorLutDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnColorLutBakeDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnLiveHistogramDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnPreUiDestroySwapchain(swp);
}

static inline bool Vec4NearlyEqual(const float a[4], const float b[4])
{
    return (std::fabs(a[0] - b[0]) <= 1e-5f) &&
           (std::fabs(a[1] - b[1]) <= 1e-5f) &&
           (std::fabs(a[2] - b[2]) <= 1e-5f) &&
           (std::fabs(a[3] - b[3]) <= 1e-5f);
}

static void OnBeginEffects(effect_runtime *runtime, command_list *cmdList, resource_view rtv, resource_view rtvSrgb)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    if (g_shuttingDown.load(std::memory_order_acquire))
        return;

    if (runtime != g_lastRuntime)
        HandleRuntimeSwitch(runtime);

    static uint32_t frameTick = 0;
    ++frameTick;

    SyncPendingUiBindOnBeginEffects(runtime);
    SyncGBufferBindingsOnBeginEffects(runtime);
    SyncHdrBindingsOnBeginEffects(runtime);

    // Read latest live World->View Camera Basis from Channel 8 with zero frame lag
    float camR[4] = { 1.0f, 0.0f, 0.0f, 0.0f };
    float camU[4] = { 0.0f, 1.0f, 0.0f, 0.0f };
    float camF[4] = { 0.0f, 0.0f, 1.0f, 0.0f };
    bool  hasCamBasis = false;
    if (g_e2CfgView != nullptr)
    {
        HSEngineV2ConfigV1 e2cfg = {};
        if (TryReadSeqlock(g_e2CfgView, e2cfg) &&
            e2cfg.magic == HSE2_CFG_MAGIC && e2cfg.version == HSE2_CFG_VERSION &&
            e2cfg.camRight[3] > 0.5f)
        {
            for (int i = 0; i < 3; ++i)
            {
                camR[i] = SafeFloat(e2cfg.camRight[i], -1.0f, 1.0f, 0.0f);
                camU[i] = SafeFloat(e2cfg.camUp[i],    -1.0f, 1.0f, 0.0f);
                camF[i] = SafeFloat(e2cfg.camFwd[i],   -1.0f, 1.0f, 0.0f);
            }
            const float lenSqR = camR[0] * camR[0] + camR[1] * camR[1] + camR[2] * camR[2];
            const float lenSqU = camU[0] * camU[0] + camU[1] * camU[1] + camU[2] * camU[2];
            const float lenSqF = camF[0] * camF[0] + camF[1] * camF[1] + camF[2] * camF[2];
            if (lenSqR > 0.5f && lenSqU > 0.5f && lenSqF > 0.5f)
            {
                camR[3] = 1.0f;
                hasCamBasis = true;
            }
            else
            {
                camR[0] = 1.0f; camR[1] = 0.0f; camR[2] = 0.0f; camR[3] = 0.0f;
                camU[0] = 0.0f; camU[1] = 1.0f; camU[2] = 0.0f; camU[3] = 0.0f;
                camF[0] = 0.0f; camF[1] = 0.0f; camF[2] = 1.0f; camF[3] = 0.0f;
            }
        }
    }

    const int32_t hasGbTex = IsGBufferAvailableForShaders() ? 1 : 0;
    const int32_t hasGb    = (hasGbTex != 0 && hasCamBasis) ? 1 : 0;
    const int32_t hasHdr   = IsHdrSceneAvailableForShaders() ? 1 : 0;
    const int32_t hdrInsp  = GetHdrInspectorModeForShaders();

    const bool gbDirty    = !g_e2UniformCache.valid || (g_e2UniformCache.hasGb    != hasGb);
    const bool gbTexDirty = !g_e2UniformCache.valid || (g_e2UniformCache.hasGbTex != hasGbTex);
    const bool hdrDirty   = !g_e2UniformCache.valid || (g_e2UniformCache.hasHdr   != hasHdr);
    const bool inspDirty  = !g_e2UniformCache.valid || (g_e2UniformCache.hdrInsp  != hdrInsp);
    const bool camDirty   = !g_e2UniformCache.valid ||
                            !Vec4NearlyEqual(g_e2UniformCache.camR, camR) ||
                            !Vec4NearlyEqual(g_e2UniformCache.camU, camU) ||
                            !Vec4NearlyEqual(g_e2UniformCache.camF, camF);

    UpdateStudioChannel(runtime, frameTick);
    if (gbDirty  && g_u.hasGBuffer.handle != 0) runtime->set_uniform_value_int(g_u.hasGBuffer, &hasGb, 1);
    if (camDirty && g_u.camRight.handle   != 0) runtime->set_uniform_value_float(g_u.camRight, camR, 4);
    if (camDirty && g_u.camUp.handle      != 0) runtime->set_uniform_value_float(g_u.camUp,    camU, 4);
    if (camDirty && g_u.camFwd.handle     != 0) runtime->set_uniform_value_float(g_u.camFwd,   camF, 4);

    UpdateColorChannel(runtime, frameTick);
    if (hdrDirty   && g_cu.hasHdrScene.handle  != 0) runtime->set_uniform_value_int(g_cu.hasHdrScene,  &hasHdr,   1);
    if (inspDirty  && g_cu.hdrInspector.handle != 0) runtime->set_uniform_value_int(g_cu.hdrInspector, &hdrInsp,  1);
    if (gbTexDirty && g_cu.hasGBuffer.handle   != 0) runtime->set_uniform_value_int(g_cu.hasGBuffer,   &hasGbTex, 1);

    UpdateOpticsChannel(runtime, frameTick);
    if (hdrDirty && g_ou.hasHdrScene.handle != 0) runtime->set_uniform_value_int(g_ou.hasHdrScene, &hasHdr, 1);

    UpdateSsgiChannel(runtime, frameTick);
    if (gbDirty  && g_gu.hasGBuffer.handle != 0) runtime->set_uniform_value_int(g_gu.hasGBuffer, &hasGb, 1);
    if (camDirty && g_gu.camRight.handle   != 0) runtime->set_uniform_value_float(g_gu.camRight, camR, 4);
    if (camDirty && g_gu.camUp.handle      != 0) runtime->set_uniform_value_float(g_gu.camUp,    camU, 4);
    if (camDirty && g_gu.camFwd.handle     != 0) runtime->set_uniform_value_float(g_gu.camFwd,   camF, 4);

    g_e2UniformCache.valid    = true;
    g_e2UniformCache.hasGb    = hasGb;
    g_e2UniformCache.hasGbTex = hasGbTex;
    g_e2UniformCache.hasHdr   = hasHdr;
    g_e2UniformCache.hdrInsp  = hdrInsp;
    std::memcpy(g_e2UniformCache.camR, camR, sizeof(camR));
    std::memcpy(g_e2UniformCache.camU, camU, sizeof(camU));
    std::memcpy(g_e2UniformCache.camF, camF, sizeof(camF));

    UpdateGodRaysChannel(runtime, frameTick);
    UpdateVertPrevChannel(runtime, frameTick);
    UpdateStageDepthChannel(runtime, frameTick);
    UpdateParticlesChannel(runtime, frameTick);

    // Optional 1-frame GPU Live-Bake capture (0% overhead when idle)
    TryBeginColorLutLiveBake(runtime, cmdList, rtv, rtvSrgb, frameTick);
}

static void OnFinishEffects(effect_runtime *runtime, command_list *cmdList, resource_view rtv, resource_view rtvSrgb)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;
    if (g_shuttingDown.load(std::memory_order_acquire)) return;

    static uint32_t finishTick = 0;
    ++finishTick;

    FinishColorLutLiveBake(runtime, cmdList, rtv, rtvSrgb);
    CaptureLiveHistogramOnFinishEffects(runtime, cmdList, rtv, rtvSrgb, finishTick);
}

static void OnPresent(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    g_presentThreadId.store(GetCurrentThreadId(), std::memory_order_release);

    if (g_shuttingDown.load(std::memory_order_acquire))
        return;

    if (runtime != g_lastRuntime)
        HandleRuntimeSwitch(runtime);

    static uint32_t presentTick = 0;
    ++presentTick;

    UpdateChannelsPresentStatus(runtime, presentTick);
    UpdateComposerOnPresent(runtime, presentTick);
    UpdateComposerParamsOnPresent(runtime, presentTick);
    UpdateEngineV2OnPresent(runtime, presentTick);
}

// ============================================================================
//  SAFE EXTERNAL & RESHADE-NATIVE LIFECYCLE (OUTSIDE WINDOWS LOADER LOCK)
// ============================================================================
static int32_t InitBridgeInternal(HMODULE addonMod, HMODULE reshadeMod)
{
    if (addonMod == nullptr)
        addonMod = g_hModule;
    if (g_abandoned.load(std::memory_order_seq_cst))
        return 4; // Previous shutdown could not drain stalled render callback; refuse duplicate registration
    if (g_initialized.exchange(true, std::memory_order_seq_cst))
        return 3; // Already initialized

    if (!AcquireBridgeSingleInstanceLock())
    {
        g_initialized.store(false, std::memory_order_seq_cst);
        return 5; // Another LumiaStudioBridge instance is already active in this PID
    }

    if (reshadeMod == nullptr)
    {
        bool foundAnyReshade = false;
        HMODULE modules[1024];
        DWORD num = 0;
        if (K32EnumProcessModules(GetCurrentProcess(), modules, sizeof(modules), &num))
        {
            if (num > sizeof(modules))
                num = sizeof(modules);
            const DWORD count = num / sizeof(HMODULE);
            for (DWORD i = 0; i < count; ++i)
            {
                if (GetProcAddress(modules[i], "ReShadeRegisterAddon") != nullptr &&
                    GetProcAddress(modules[i], "ReShadeUnregisterAddon") != nullptr)
                {
                    reshadeMod = modules[i];
                    foundAnyReshade = true;
                    break;
                }
                if (GetProcAddress(modules[i], "ReShadeGetBasePath") != nullptr ||
                    GetProcAddress(modules[i], "ReShadeLogMessage") != nullptr)
                {
                    foundAnyReshade = true;
                }
            }
        }
        if (reshadeMod == nullptr)
        {
            ReleaseBridgeSingleInstanceLock();
            g_initialized.store(false, std::memory_order_seq_cst);
            return foundAnyReshade ? 2 : 1; // 2 = ReShade without add-on support, 1 = No ReShade
        }
    }

    if (!reshade::register_addon(addonMod, reshadeMod))
    {
        ReleaseBridgeSingleInstanceLock();
        g_initialized.store(false, std::memory_order_seq_cst);
        return 2; // Add-on support disabled or ReShade API version older than required
    }

    TryOpenStatusMemory();
    TryOpenSharedMemory();
    TryOpenIesSharedMemory();
    TryOpenColorStatusMemory();
    TryOpenColorSharedMemory();
    TryOpenOpticsStatusMemory();
    TryOpenOpticsSharedMemory();
    TryOpenSsgiStatusMemory();
    TryOpenSsgiSharedMemory();
    TryOpenGodRaysStatusMemory();
    TryOpenGodRaysSharedMemory();
    TryOpenVertPrevStatusMemory();
    TryOpenVertPrevSharedMemory();
    TryOpenStageDepthStatusMemory();
    TryOpenStageDepthSharedMemory();
    TryOpenParticlesStatusMemory();
    TryOpenParticlesSharedMemory();
    TryOpenEngineV2StatusMemory();
    TryOpenEngineV2ConfigMemory();
    TryOpenHdrExrIpcMemory();
    TryOpenColorLutIpcMemory();

    g_shuttingDown.store(false, std::memory_order_seq_cst);
    g_renderTeardownDone.store(false, std::memory_order_seq_cst);
    g_presentThreadId.store(0, std::memory_order_seq_cst);
    g_puiReloadCooldownFrames.store(0, std::memory_order_release);
    InvalidateEngineV2UniformCache();
    g_active.store(true, std::memory_order_seq_cst);

    reshade::register_event<reshade::addon_event::reshade_reloaded_effects>(OnBridgeReloadedEffects);
    reshade::register_event<reshade::addon_event::reshade_set_current_preset_path>(OnBridgeSetCurrentPresetPath);
    reshade::register_event<reshade::addon_event::reshade_set_technique_state>(OnBridgeSetTechniqueState);
    reshade::register_event<reshade::addon_event::reshade_reorder_techniques>(OnBridgeReorderTechniques);
    reshade::register_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::register_event<reshade::addon_event::reshade_finish_effects>(OnFinishEffects);
    reshade::register_event<reshade::addon_event::reshade_present>(OnPresent);

    // Engine v2.0 lifecycle hooks (heavy draw/bind/pipeline hooks are registered strictly on-demand)
    reshade::register_event<reshade::addon_event::init_effect_runtime>(OnPreUiInitEffectRuntime);
    reshade::register_event<reshade::addon_event::destroy_effect_runtime>(OnBridgeDestroyEffectRuntime);
    reshade::register_event<reshade::addon_event::destroy_swapchain>(OnBridgeDestroySwapchain);
    return 0; // OK
}

static void ShutdownBridgeInternal()
{
    if (!g_initialized.load(std::memory_order_seq_cst))
        return;
    if (g_shuttingDown.exchange(true, std::memory_order_seq_cst))
        return; // Already shutting down

    // 1. Immediately disable Engine v2.0 features, block new callback entries (seq_cst Dekker barrier),
    //    and detach all ReShade events BEFORE touching effect_runtime* so RenderThread cannot race us.
    g_hdrEnabled.store(false, std::memory_order_release);
    g_gbEnabled.store(false, std::memory_order_release);
    g_puiEnabled.store(false, std::memory_order_release);
    g_e2CaptureState.store(0, std::memory_order_release);
    RequestPreUiReloadCooldown(30);

    g_active.store(false, std::memory_order_seq_cst);

    SyncEngineV2OnDemandHooks(false, false);
    reshade::unregister_event<reshade::addon_event::destroy_swapchain>(OnBridgeDestroySwapchain);
    reshade::unregister_event<reshade::addon_event::destroy_effect_runtime>(OnBridgeDestroyEffectRuntime);
    reshade::unregister_event<reshade::addon_event::init_effect_runtime>(OnPreUiInitEffectRuntime);
    reshade::unregister_event<reshade::addon_event::reshade_present>(OnPresent);
    reshade::unregister_event<reshade::addon_event::reshade_finish_effects>(OnFinishEffects);
    reshade::unregister_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::unregister_event<reshade::addon_event::reshade_reorder_techniques>(OnBridgeReorderTechniques);
    reshade::unregister_event<reshade::addon_event::reshade_set_technique_state>(OnBridgeSetTechniqueState);
    reshade::unregister_event<reshade::addon_event::reshade_set_current_preset_path>(OnBridgeSetCurrentPresetPath);
    reshade::unregister_event<reshade::addon_event::reshade_reloaded_effects>(OnBridgeReloadedEffects);

    // 2. Bounded drain (max 100 ms) of any in-flight RenderThread / Present callbacks.
    //    Never wait unbounded here: in FFXIV, Main Thread (PostTick) and RenderThread synchronize per-frame.
    for (int i = 0; i < 100 && g_inCallback.load(std::memory_order_seq_cst) > 0; ++i)
        Sleep(1);

    const bool drained = (g_inCallback.load(std::memory_order_seq_cst) == 0);
    if (!drained)
    {
        // A render-thread callback is stalled (e.g. heavy shader compile / GPU hang).
        // Mark abandoned, keep g_initialized=true and keep the single-instance lock held so
        // no new instance collides with the still-active callback / live SRVs / mapped SHM.
        g_abandoned.store(true, std::memory_order_seq_cst);
        return;
    }

    // 3. Zero callbacks are in flight now. If we are on the Present/Main thread (normal Dalamud
    //    Plugin.Dispose() path), safely unbind all ReShade SRVs and zero Engine v2 uniforms before
    //    destroying GPU resources. Off-thread callers skip effect_runtime* access and keep bound SRVs alive.
    const DWORD presentTid = g_presentThreadId.load(std::memory_order_acquire);
    if (g_lastRuntime != nullptr && presentTid != 0 && presentTid == GetCurrentThreadId())
    {
        PerformRenderThreadTeardown(g_lastRuntime);
    }

    // 4. Destroy GPU views/textures (guarded by !bound flags if teardown was skipped) & unregister addon
    ShutdownHdrExrExporter();
    ShutdownColorLutLiveBaker();
    ShutdownLiveHistogramCapture();
    ShutdownColorLutLoader();
    ShutdownParticleTextureLoader();
    ShutdownStageTextureLoader();
    ShutdownHdrCapture();
    ShutdownGBufferCapture();
    ShutdownPreUiInjector();
    ResetEngineV2State();
    InvalidateEngineV2UniformCache();
    ResetUniformCachesForRuntime(nullptr);

    reshade::unregister_addon(g_hModule);

    g_hasLastStudioSnap = false;
    g_hasLastColorSnap = false;
    g_hasLastOpticsSnap = false;
    g_hasLastSsgiSnap = false;
    g_hasLastGodRaysSnap = false;
    g_hasLastVertPrevSnap = false;
    g_hasLastStageDepthSnap = false;
    g_hasLastParticlesSnap = false;
    g_hasInitEnableReq = false;
    g_cHasInitEnableReq = false;
    g_oHasInitEnableReq = false;
    g_gHasInitEnableReq = false;
    g_rHasInitEnableReq = false;
    g_vHasInitEnableReq = false;
    g_sdHasInitEnableReq = false;
    g_pHasInitEnableReq = false;
    g_hasInitReloadReq = false;

    CloseSharedMemory();
    CloseIesSharedMemory();
    CloseStatusMemory();
    CloseColorSharedMemory();
    CloseColorStatusMemory();
    CloseOpticsSharedMemory();
    CloseOpticsStatusMemory();
    CloseSsgiSharedMemory();
    CloseSsgiStatusMemory();
    CloseGodRaysSharedMemory();
    CloseGodRaysStatusMemory();
    CloseVertPrevSharedMemory();
    CloseVertPrevStatusMemory();
    CloseStageDepthSharedMemory();
    CloseStageDepthStatusMemory();
    CloseParticlesSharedMemory();
    CloseParticlesStatusMemory();
    CloseEngineV2ConfigMemory();
    CloseEngineV2StatusMemory();
    CloseComposerSharedMemory();
    CloseComposerParamSharedMemory();

    g_presentThreadId.store(0, std::memory_order_seq_cst);
    g_shuttingDown.store(false, std::memory_order_seq_cst);
    g_initialized.store(false, std::memory_order_seq_cst);
    ReleaseBridgeSingleInstanceLock();
}

// Explicit exports used by Lumia Studio Dalamud plugin (safe outside Loader Lock)
extern "C" __declspec(dllexport) int32_t HSBridge_Init()
{
    return InitBridgeInternal(g_hModule, nullptr);
}

extern "C" __declspec(dllexport) void HSBridge_Shutdown()
{
    ShutdownBridgeInternal();
}

extern "C" __declspec(dllexport) uint32_t HSBridge_GetVersion()
{
    return HS_BRIDGE_VERSION;
}

extern "C" __declspec(dllexport) uint32_t HSBridge_GetReShadeBasePath(char *outBuf, uint32_t bufSize)
{
    if (outBuf == nullptr || bufSize == 0u)
        return 0u;
    outBuf[0] = '\0';
    if (reshade::internal::get_reshade_module_handle() == nullptr)
        return 0u;

    // Query required buffer length first so truncated paths are never silently returned
    size_t reqLen = 0u;
    reshade::get_reshade_base_path(nullptr, &reqLen);
    if (reqLen == 0u || reqLen > static_cast<size_t>(bufSize))
        return 0u;

    size_t len = static_cast<size_t>(bufSize);
    reshade::get_reshade_base_path(outBuf, &len);
    outBuf[bufSize - 1u] = '\0';
    return static_cast<uint32_t>(std::strlen(outBuf));
}

// ReShade 6 native non-DllMain entrypoints (for backward-compatible manual game\ installs)
extern "C" __declspec(dllexport) BOOL AddonInit(HMODULE addon_module, HMODULE reshade_module)
{
    g_hModule = addon_module;
    return InitBridgeInternal(addon_module, reshade_module) == 0 ? TRUE : FALSE;
}

extern "C" __declspec(dllexport) void AddonUninit(HMODULE, HMODULE)
{
    ShutdownBridgeInternal();
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD fdwReason, LPVOID)
{
    switch (fdwReason)
    {
    case DLL_PROCESS_ATTACH:
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
        break;

    case DLL_PROCESS_DETACH:
        // Never call Sleep() or ReShade APIs inside DllMain (Windows Loader Lock deadlock hazard).
        // Full teardown runs outside Loader Lock via HSBridge_Shutdown() or AddonUninit().
        g_shuttingDown.store(true, std::memory_order_release);
        g_hdrEnabled.store(false, std::memory_order_release);
        g_gbEnabled.store(false, std::memory_order_release);
        g_puiEnabled.store(false, std::memory_order_release);
        g_e2CaptureState.store(0, std::memory_order_release);
        g_active.store(false, std::memory_order_seq_cst);
        ReleaseBridgeSingleInstanceLock();
        break;
    }
    return TRUE;
}
