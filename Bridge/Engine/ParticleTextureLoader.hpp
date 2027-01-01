#pragma once

#include <cstdint>
#include <mutex>
#include <vector>

#include "StageTextureLoader.hpp"

// ============================================================================
//  PARTICLE SPRITE LIVE GPU TEXTURE LOADER (Channel 9 — HS_PARTICLE_TEX)
//  Reuses built-in Windows WIC decoder from StageTextureLoader.hpp to bind
//  transparent PNG particle sprites directly to ReShade semantic HS_PARTICLE_TEX
//  for instant 1-click sprite hot-swapping without reloading ReShade!
// ============================================================================

static std::mutex      g_ptTexMutex;
static effect_runtime *g_ptTexRuntime = nullptr;
static device         *g_ptTexDevice  = nullptr;
static resource        g_ptTexRes     = { 0 };
static resource_view   g_ptTexSrv     = { 0 };
static uint32_t        g_ptTexWidth   = 0;
static uint32_t        g_ptTexHeight  = 0;
static uint32_t        g_ptLoadedSeq  = 0;
static bool            g_ptTexDirty   = false;
static bool            g_ptTexBound   = false;

static void DestroyParticleTextureLocked()
{
    if (g_ptTexRuntime != nullptr && g_ptTexBound)
    {
        g_ptTexRuntime->update_texture_bindings("HS_PARTICLE_TEX", { 0 }, { 0 });
        g_ptTexBound = false;
    }
    if (g_ptTexDevice != nullptr)
    {
        if (g_ptTexSrv.handle != 0)
        {
            g_ptTexDevice->destroy_resource_view(g_ptTexSrv);
            g_ptTexSrv = { 0 };
        }
        if (g_ptTexRes.handle != 0)
        {
            g_ptTexDevice->destroy_resource(g_ptTexRes);
            g_ptTexRes = { 0 };
        }
    }
    g_ptTexWidth  = 0;
    g_ptTexHeight = 0;
}

static void SyncParticleTextureForChannel9(effect_runtime *runtime, uint32_t reqSeq, const wchar_t *imagePathW, bool particlesActive, bool wantPngMode)
{
    if (runtime == nullptr)
        return;

    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    device *dev = runtime->get_device();
    if (dev == nullptr)
        return;

    if (g_ptTexDevice != nullptr && g_ptTexDevice != dev)
    {
        DestroyParticleTextureLocked();
        g_ptLoadedSeq = 0;
    }
    g_ptTexRuntime = runtime;
    g_ptTexDevice  = dev;

    if (!particlesActive || !wantPngMode)
    {
        if (g_ptTexBound)
        {
            runtime->update_texture_bindings("HS_PARTICLE_TEX", { 0 }, { 0 });
            g_ptTexBound = false;
        }
        return;
    }

    if (reqSeq != g_ptLoadedSeq)
    {
        g_ptLoadedSeq = reqSeq;
        DestroyParticleTextureLocked();

        if (imagePathW != nullptr && imagePathW[0] != L'\0')
        {
            uint32_t w = 0, h = 0;
            std::vector<uint8_t> pixels;
            if (DecodeImageFileWicRgba8(imagePathW, w, h, pixels))
            {
                resource_desc desc(w, h, 1, 1, format::r8g8b8a8_unorm, 1, memory_heap::gpu_only, resource_usage::shader_resource);
                subresource_data initData = {};
                initData.data        = pixels.data();
                initData.row_pitch   = w * 4u;
                initData.slice_pitch = w * h * 4u;

                resource newRes = { 0 };
                if (dev->create_resource(desc, &initData, resource_usage::shader_resource, &newRes))
                {
                    resource_view newSrv = { 0 };
                    if (dev->create_resource_view(newRes, resource_usage::shader_resource, resource_view_desc(format::r8g8b8a8_unorm), &newSrv))
                    {
                        g_ptTexRes    = newRes;
                        g_ptTexSrv    = newSrv;
                        g_ptTexWidth  = w;
                        g_ptTexHeight = h;
                        g_ptTexDirty  = true;
                    }
                    else
                    {
                        dev->destroy_resource(newRes);
                    }
                }
            }
        }
    }

    if (g_ptTexSrv.handle != 0 && (g_ptTexDirty || !g_ptTexBound))
    {
        runtime->update_texture_bindings("HS_PARTICLE_TEX", g_ptTexSrv, g_ptTexSrv);
        g_ptTexBound = true;
        g_ptTexDirty = false;
    }
}

static inline void MarkParticleTextureBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    // Keep g_ptTexBound intact so single-effect reloads never skip unbind before destroy_resource_view().
    g_ptTexDirty = true;
}

static inline void OnParticleTextureDestroyRuntimeOrSwapchain(effect_runtime *runtime, device *dev)
{
    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    if ((runtime != nullptr && runtime == g_ptTexRuntime) ||
        (dev != nullptr && dev == g_ptTexDevice))
    {
        DestroyParticleTextureLocked();
        g_ptTexRuntime = nullptr;
        g_ptTexDevice  = nullptr;
        g_ptLoadedSeq  = 0;
    }
}

static inline void UnbindParticleTextureOnRenderThread(effect_runtime *runtime)
{
    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    if (runtime != nullptr && g_ptTexBound)
        runtime->update_texture_bindings("HS_PARTICLE_TEX", { 0 }, { 0 });
    g_ptTexBound   = false;
    g_ptTexRuntime = nullptr;
}

static inline void ShutdownParticleTextureLoader()
{
    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    // Never destroy SRV while ReShade still holds a live HS_PARTICLE_TEX binding.
    g_ptTexRuntime = nullptr;
    if (!g_ptTexBound)
        DestroyParticleTextureLocked();
    g_ptTexDevice  = nullptr;
    g_ptLoadedSeq  = 0;
}

static inline bool HasParticleGpuTexture()
{
    std::lock_guard<std::mutex> lock(g_ptTexMutex);
    return g_ptTexSrv.handle != 0 && g_ptTexWidth > 0 && g_ptTexHeight > 0;
}
