#pragma once

#include <wincodec.h>
#include <objbase.h>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <vector>

#include "../Core/BridgeCommon.hpp"

// ============================================================================
//  STAGE DEPTH LIVE GPU TEXTURE LOADER (Channel 7 — HS_STAGE_TEX)
//  Decodes PNG / JPG / BMP via built-in Windows WIC (zero external deps),
//  uploads to an immutable GPU texture (R8G8B8A8_UNORM), and binds it to
//  ReShade semantic "HS_STAGE_TEX" for instant 1-click backdrop hot-swapping
//  without reloading ReShade effects!
// ============================================================================

static std::mutex      g_sdTexMutex;
static effect_runtime *g_sdTexRuntime = nullptr;
static device         *g_sdTexDevice  = nullptr;
static resource        g_sdTexRes     = { 0 };
static resource_view   g_sdTexSrv     = { 0 };
static uint32_t        g_sdTexWidth   = 0;
static uint32_t        g_sdTexHeight  = 0;
static uint32_t        g_sdLoadedSeq  = 0;
static bool            g_sdTexDirty   = false;
static bool            g_sdTexBound   = false;

static void DestroyStageTextureLocked()
{
    if (g_sdTexRuntime != nullptr && g_sdTexBound)
    {
        g_sdTexRuntime->update_texture_bindings("HS_STAGE_TEX", { 0 }, { 0 });
        g_sdTexBound = false;
    }
    if (g_sdTexDevice != nullptr)
    {
        if (g_sdTexSrv.handle != 0)
        {
            g_sdTexDevice->destroy_resource_view(g_sdTexSrv);
            g_sdTexSrv = { 0 };
        }
        if (g_sdTexRes.handle != 0)
        {
            g_sdTexDevice->destroy_resource(g_sdTexRes);
            g_sdTexRes = { 0 };
        }
    }
    g_sdTexWidth  = 0;
    g_sdTexHeight = 0;
}

static bool DecodeImageFileWicRgba8(const wchar_t *path, uint32_t &outW, uint32_t &outH, std::vector<uint8_t> &outPixels)
{
    outW = 0;
    outH = 0;
    outPixels.clear();
    if (path == nullptr || path[0] == L'\0')
        return false;

    const HRESULT hrCo = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    const bool didCoInit = SUCCEEDED(hrCo);

    IWICImagingFactory     *factory   = nullptr;
    IWICBitmapDecoder      *decoder   = nullptr;
    IWICBitmapFrameDecode  *frame     = nullptr;
    IWICFormatConverter    *converter = nullptr;
    bool ok = false;

    do
    {
        if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory))) || factory == nullptr)
            break;

        if (FAILED(factory->CreateDecoderFromFilename(path, nullptr, GENERIC_READ, WICDecodeMetadataCacheOnLoad, &decoder)) || decoder == nullptr)
            break;

        if (FAILED(decoder->GetFrame(0, &frame)) || frame == nullptr)
            break;

        UINT w = 0, h = 0;
        if (FAILED(frame->GetSize(&w, &h)) || w < 2 || h < 2 || w > 8192 || h > 8192)
            break;

        if (FAILED(factory->CreateFormatConverter(&converter)) || converter == nullptr)
            break;

        if (FAILED(converter->Initialize(frame, GUID_WICPixelFormat32bppRGBA, WICBitmapDitherTypeNone, nullptr, 0.0, WICBitmapPaletteTypeCustom)))
            break;

        const size_t stride = static_cast<size_t>(w) * 4u;
        const size_t totalBytes = stride * static_cast<size_t>(h);
        outPixels.resize(totalBytes);

        if (FAILED(converter->CopyPixels(nullptr, static_cast<UINT>(stride), static_cast<UINT>(totalBytes), outPixels.data())))
        {
            outPixels.clear();
            break;
        }

        outW = static_cast<uint32_t>(w);
        outH = static_cast<uint32_t>(h);
        ok = true;
    } while (false);

    if (converter != nullptr) converter->Release();
    if (frame != nullptr)     frame->Release();
    if (decoder != nullptr)   decoder->Release();
    if (factory != nullptr)   factory->Release();
    if (didCoInit)            CoUninitialize();

    return ok;
}

static void SyncStageTextureForChannel7(effect_runtime *runtime, uint32_t reqSeq, const wchar_t *imagePathW, bool stageActive, bool wantImageMode)
{
    if (runtime == nullptr)
        return;

    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    device *dev = runtime->get_device();
    if (dev == nullptr)
        return;

    if (g_sdTexDevice != nullptr && g_sdTexDevice != dev)
    {
        DestroyStageTextureLocked();
        g_sdLoadedSeq = 0;
    }
    g_sdTexRuntime = runtime;
    g_sdTexDevice  = dev;

    if (!stageActive || !wantImageMode)
    {
        if (g_sdTexBound)
        {
            runtime->update_texture_bindings("HS_STAGE_TEX", { 0 }, { 0 });
            g_sdTexBound = false;
        }
        return;
    }

    if (reqSeq != g_sdLoadedSeq)
    {
        g_sdLoadedSeq = reqSeq;
        DestroyStageTextureLocked();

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
                        g_sdTexRes    = newRes;
                        g_sdTexSrv    = newSrv;
                        g_sdTexWidth  = w;
                        g_sdTexHeight = h;
                        g_sdTexDirty  = true;
                    }
                    else
                    {
                        dev->destroy_resource(newRes);
                    }
                }
            }
        }
    }

    if (g_sdTexSrv.handle != 0 && (g_sdTexDirty || !g_sdTexBound))
    {
        runtime->update_texture_bindings("HS_STAGE_TEX", g_sdTexSrv, g_sdTexSrv);
        g_sdTexBound = true;
        g_sdTexDirty = false;
    }
}

static inline void MarkStageTextureBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    // Keep g_sdTexBound intact so single-effect reloads never skip unbind before destroy_resource_view().
    g_sdTexDirty = true;
}

static inline void OnStageTextureDestroyRuntimeOrSwapchain(effect_runtime *runtime, device *dev)
{
    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    if ((runtime != nullptr && runtime == g_sdTexRuntime) ||
        (dev != nullptr && dev == g_sdTexDevice))
    {
        DestroyStageTextureLocked();
        g_sdTexRuntime = nullptr;
        g_sdTexDevice  = nullptr;
        g_sdLoadedSeq  = 0;
    }
}

static inline void UnbindStageTextureOnRenderThread(effect_runtime *runtime)
{
    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    if (runtime != nullptr && g_sdTexBound)
        runtime->update_texture_bindings("HS_STAGE_TEX", { 0 }, { 0 });
    g_sdTexBound   = false;
    g_sdTexRuntime = nullptr;
}

static inline void ShutdownStageTextureLoader()
{
    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    // Never destroy SRV while ReShade still holds a live HS_STAGE_TEX binding.
    g_sdTexRuntime = nullptr;
    if (!g_sdTexBound)
        DestroyStageTextureLocked();
    g_sdTexDevice  = nullptr;
    g_sdLoadedSeq  = 0;
}

static inline bool HasStageGpuTexture(uint32_t &outW, uint32_t &outH, uint32_t &outLoadedSeq)
{
    std::lock_guard<std::mutex> lock(g_sdTexMutex);
    outW = g_sdTexWidth;
    outH = g_sdTexHeight;
    outLoadedSeq = g_sdLoadedSeq;
    return g_sdTexSrv.handle != 0 && g_sdTexWidth > 0 && g_sdTexHeight > 0;
}
