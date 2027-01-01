#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <deque>
#include <type_traits>
#include <vector>

#include <reshade.hpp>
#include "BridgeVersion.hpp"

using namespace reshade::api;

extern "C" __declspec(dllexport) const char *NAME = "Lumia Studio Bridge v" LUMIA_VERSION_STR;
extern "C" __declspec(dllexport) const char *DESCRIPTION =
    "v" LUMIA_VERSION_STR " - Unified 9-Channel ReShade Bridge for Lumia Studio by Avalandor (20 Studio Lights + ColorStudio + OpticsDOF Optical Stack & Portrait Auto-Blur + Live-FOV SSGI + 3D GodRays + Vertical Previewer + Stage Depth + 3D Particles + Engine v2.0 Native Pre-UI, PBR G-Buffer & Deferred Pre-Tonemap HDR).";

// Safe lifecycle state (outside Windows Loader Lock + seq_cst Dekker callback drain)
static HMODULE           g_hModule = nullptr;
static std::atomic<bool> g_active{ false };
static std::atomic<int>  g_inCallback{ 0 };
static std::atomic<bool> g_initialized{ false };
static std::atomic<bool> g_abandoned{ false };
static std::atomic<bool> g_shuttingDown{ false };
static std::atomic<bool> g_renderTeardownDone{ false };

struct CallbackGuard
{
    bool entered;
    CallbackGuard()
    {
        g_inCallback.fetch_add(1, std::memory_order_seq_cst);
        entered = g_active.load(std::memory_order_seq_cst);
        if (!entered)
            g_inCallback.fetch_sub(1, std::memory_order_seq_cst);
    }
    ~CallbackGuard()
    {
        if (entered)
            g_inCallback.fetch_sub(1, std::memory_order_seq_cst);
    }
    CallbackGuard(const CallbackGuard &) = delete;
    CallbackGuard &operator=(const CallbackGuard &) = delete;
};

// ============================================================================
//  IPC v1.2.0 HELPERS: PID-SCOPED NAMES, LOCK-FREE SEQLOCK & GPU CLAMPING
// ============================================================================
static bool MakePidMapName(wchar_t (&out)[96], const wchar_t *prefix)
{
    out[0] = L'\0';
    if (prefix == nullptr || prefix[0] == L'\0')
        return false;
    static const unsigned long s_pid = static_cast<unsigned long>(GetCurrentProcessId());
    const int written = std::swprintf(out, 96, L"%ls_%lu", prefix, s_pid);
    if (written < 0 || written >= 96)
    {
        out[0] = L'\0';
        return false;
    }
    return true;
}

template <typename T>
static bool TryReadSeqlock(const T *src, T &out)
{
    static_assert(std::is_trivially_copyable_v<T>, "TryReadSeqlock requires trivially copyable payload");
    if (src == nullptr)
        return false;

    const volatile LONG *seqPtr = reinterpret_cast<const volatile LONG *>(&src->sequence);
    for (int attempt = 0; attempt < 4; ++attempt)
    {
        const uint32_t seq1 = static_cast<uint32_t>(ReadAcquire(seqPtr));
        if ((seq1 & 1u) != 0u)
        {
            YieldProcessor();
            continue;
        }
        std::memcpy(&out, src, sizeof(T));
        std::atomic_thread_fence(std::memory_order_acquire);
        const uint32_t seq2 = static_cast<uint32_t>(ReadAcquire(seqPtr));
        if (seq1 == seq2)
            return true;
        YieldProcessor();
    }
    return false;
}

static inline float SafeFloat(float v, float lo, float hi, float fallback)
{
    if (!std::isfinite(v))
        return fallback;
    return (v < lo) ? lo : ((v > hi) ? hi : v);
}

static inline float SafeFloatFinite(float v, float fallback = 0.0f)
{
    return std::isfinite(v) ? v : fallback;
}

static inline int32_t SafeInt(int32_t v, int32_t lo, int32_t hi)
{
    return (v < lo) ? lo : ((v > hi) ? hi : v);
}

// Lock-free Pre-UI reload/preset-switch cooldown (prevents RenderThread from calling
// rt->render_effects() while Main Thread is reloading/rebuilding ReShade effects & SRVs).
static std::atomic<int32_t> g_puiReloadCooldownFrames{ 0 };

static inline void RequestPreUiReloadCooldown(int32_t frames = 15)
{
    int32_t cur = g_puiReloadCooldownFrames.load(std::memory_order_relaxed);
    while (cur < frames)
    {
        if (g_puiReloadCooldownFrames.compare_exchange_weak(
                cur, frames, std::memory_order_release, std::memory_order_relaxed))
            break;
    }
}

// Triggers a clean ReShade effect reload without leaving a persistent LUMIA_RELOAD
// preprocessor definition in user presets or permanently mutating the shader cache hash.
static void TriggerCleanFullEffectReload(effect_runtime *runtime)
{
    if (runtime == nullptr)
        return;
    RequestPreUiReloadCooldown(18);
    char curVal[16] = {};
    size_t curSize = sizeof(curVal);
    const bool hasVal = runtime->get_preprocessor_definition("LUMIA_RELOAD", curVal, &curSize);
    if (!hasVal)
        runtime->set_preprocessor_definition("LUMIA_RELOAD", "1");
    runtime->set_preprocessor_definition("LUMIA_RELOAD", nullptr);
}

static void TriggerCleanScopedEffectReload(effect_runtime *runtime, const char *effectFile)
{
    if (runtime == nullptr || effectFile == nullptr || effectFile[0] == '\0')
        return;
    RequestPreUiReloadCooldown(15);
    char curVal[16] = {};
    size_t curSize = sizeof(curVal);
    const bool hasVal = runtime->get_preprocessor_definition_for_effect(effectFile, "LUMIA_RELOAD", curVal, &curSize);
    if (!hasVal)
        runtime->set_preprocessor_definition_for_effect(effectFile, "LUMIA_RELOAD", "1");
    runtime->set_preprocessor_definition_for_effect(effectFile, "LUMIA_RELOAD", nullptr);
}

