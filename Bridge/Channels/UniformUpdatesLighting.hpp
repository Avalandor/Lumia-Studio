#pragma once

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static void UpdateStudioChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_u.resolved || (g_u.active.handle == 0 && (frameTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);

    if (g_u.active.handle == 0)
        return;

    if (g_shmView == nullptr)
    {
        if ((frameTick % 30u) == 1u)
            TryOpenSharedMemory();

        if (g_shmView == nullptr)
        {
            SetInt1(runtime, g_u.active, 0);
            return;
        }
    }

    HSBridgeDataV4 snap;
    if (TryReadSeqlock(g_shmView, snap))
    {
        g_lastStudioSnap = snap;
        g_hasLastStudioSnap = true;
    }
    else if (g_hasLastStudioSnap)
    {
        snap = g_lastStudioSnap;
    }
    else
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.magic != HS_IPC_MAGIC || snap.version != HS_IPC_VERSION)
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.sequence != g_lastSeq)
    {
        g_lastSeq = snap.sequence;
        g_staleFrames = 0;
    }
    else if (g_staleFrames < 1000)
    {
        ++g_staleFrames;
    }

    const int32_t bridgeState = (g_staleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_u.active, bridgeState);

    if (bridgeState != 1)
        return;

    SetFloat1(runtime, g_u.fov,              SafeFloat(snap.fovDegrees, 10.0f, 150.0f, 45.0f));
    SetFloat1(runtime, g_u.depthScale,       SafeFloat(snap.depthScale, 0.001f, 50.0f, 0.1f));
    SetFloat1(runtime, g_u.sceneDimming,     SafeFloat(snap.sceneDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropDimming,  SafeFloat(snap.backdropDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropStart,    SafeFloat(snap.backdropStart, 0.0f, 50.0f, 1.5f));
    SetFloat1(runtime, g_u.backdropRange,    SafeFloat(snap.backdropRange, 0.05f, 50.0f, 4.0f));
    SetFloat1(runtime, g_u.anchorDepth,      SafeFloat(snap.anchorDepth, 0.05f, 500.0f, 3.0f));
    SetFloat1(runtime, g_u.stateHash,        SafeFloatFinite(snap.stateHash, 0.0f));
    SetFloat1(runtime, g_u.showGizmos,       SafeFloat(snap.showShaderGizmos, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.masterExposureEV, SafeFloat(snap.masterExposureEV, -5.0f, 5.0f, 0.0f));
    SetInt1  (runtime, g_u.selectedLightIdx, SafeInt(snap.selectedLightIdx, -1, HS_MAX_LIGHTS - 1));
    const int32_t clampedCount = SafeInt(snap.lightCount, 0, HS_MAX_LIGHTS);
    SetInt1  (runtime, g_u.lightCount,       clampedCount);

    SetFloat4(runtime, g_u.mat0,
        SafeFloat(snap.specularStrength, 0.0f, 4.0f, 0.45f),
        SafeFloat(snap.surfaceRoughness, 0.05f, 1.0f, 0.48f),
        SafeFloat(snap.wrapDiffuse, 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.backlightOcclusion, 0.0f, 1.0f, 0.80f));
    SetFloat4(runtime, g_u.mat1,
        SafeFloat(snap.skinSSSStrength, 0.0f, 2.0f, 0.28f),
        SafeFloat(snap.skinSSSColor[0], 0.0f, 1.0f, 0.95f),
        SafeFloat(snap.skinSSSColor[1], 0.0f, 1.0f, 0.32f),
        SafeFloat(snap.skinSSSColor[2], 0.0f, 1.0f, 0.16f));
    // Auto-freeze animated studio light patterns (e.g. Disco Ball) while Stacked Optical DoF is stacking or holding
    static ULONGLONG g_lastStudioAnimTickMs = 0;
    static float     g_studioAnimTimeSec    = 1.0f;
    const ULONGLONG  nowTickMs = GetTickCount64();
    const bool opticsStackFrozen = g_hasLastOpticsSnap && g_lastOpticsSnap.active == 1u
        && (static_cast<uint32_t>(g_lastOpticsSnap.bokehInt[3]) & 3u) != 0u;
    if (g_lastStudioAnimTickMs != 0 && !opticsStackFrozen)
    {
        const float dtSec = static_cast<float>(nowTickMs - g_lastStudioAnimTickMs) * 0.001f;
        if (dtSec > 0.0f && dtSec < 0.25f)
            g_studioAnimTimeSec += dtSec;
        if (g_studioAnimTimeSec > 100000.0f)
            g_studioAnimTimeSec -= 100000.0f;
    }
    g_lastStudioAnimTickMs = nowTickMs;

    SetFloat4(runtime, g_u.mat2,
        SafeFloat(snap.highlightRolloff, 0.0f, 2.0f, 0.65f),
        SafeFloat(snap.normalSmoothRadius, 0.0f, 5.0f, 1.40f),
        SafeFloat(snap.normalEdgePreserve, 0.1f, 16.0f, 2.00f),
        g_studioAnimTimeSec);
    SetInt4  (runtime, g_u.shadInt,
        SafeInt(snap.enableProgressiveShadows, 0, 1),
        SafeInt(snap.maxAccumFrames, 1, 64),
        SafeInt(snap.shadowSteps, 4, 48),
        SafeInt(snap.debugView, 0, 16));
    const float penumbraScale = SafeFloat(snap.penumbraScale, 0.0f, 4.0f, 1.0f);
    SetFloat4(runtime, g_u.shad0,
        penumbraScale,
        SafeFloat(snap.shadowMaxDistance, 0.05f, 20.0f, 1.6f),
        SafeFloat(snap.shadowThickness, 0.005f, 2.0f, 0.16f),
        SafeFloat(snap.shadowBias, 0.0f, 0.5f, 0.022f));
    SetFloat4(runtime, g_u.shad1,
        SafeFloat(snap.shadowStrength, 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.shadowBlurRadius, 0.0f, 6.0f, 1.5f),
        SafeFloat(snap.skyCutoff, 0.5f, 1.0f, 0.985f),
        SafeFloat(snap.splitPosition, 0.0f, 1.0f, 0.5f));

    int32_t featureMask = 0;
    float   blurMask[8] = { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f };
    bool    blurSeen[8] = { false, false, false, false, false, false, false, false };

    for (int i = 0; i < clampedCount; ++i)
    {
        const HSBridgeLightV4 &L = snap.lights[i];

        const float   posInt[4]  = {
            SafeFloatFinite(L.viewPos[0]), SafeFloatFinite(L.viewPos[1]), SafeFloatFinite(L.viewPos[2]),
            SafeFloat(L.intensity, 0.0f, 25.0f, 0.0f)
        };
        const float   tgtSize[4] = {
            SafeFloatFinite(L.viewTarget[0]), SafeFloatFinite(L.viewTarget[1]), SafeFloatFinite(L.viewTarget[2]),
            SafeFloat(L.size, 0.005f, 20.0f, 1.0f)
        };
        const float   colKelv[4] = {
            SafeFloat(L.color[0], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[1], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[2], 0.0f, 4.0f, 1.0f),
            SafeFloat(L.kelvin, 1000.0f, 20000.0f, 5200.0f)
        };
        const float   params[4]  = {
            SafeFloat(L.range, 0.1f, 100.0f, 12.0f),
            SafeFloat(L.spotAngle, -180.0f, 180.0f, 35.0f),
            SafeFloat(L.spotSoftness, 0.0f, 10.0f, 0.45f),
            SafeFloat(L.visibleGlow, 0.0f, 10.0f, 0.0f)
        };
        const float   shadCfg[4] = {
            SafeFloat(L.shadowStrength, 0.0f, 1.0f, 0.95f),
            SafeFloat(L.shadowSoftness, 0.0f, 4.0f, 1.0f),
            SafeFloat(L.wrapSoftness, 0.0f, 1.0f, 0.5f),
            SafeFloatFinite(L.extraParam, 0.0f)
        };
        const int32_t flags[4]   = {
            SafeInt(L.enabled, 0, 1),
            SafeInt(L.type, 0, 10),
            SafeInt(L.gobo, 0, 15),
            SafeInt(L.castShadow, -1, 7)
        };

        if (flags[0] != 0)
        {
            const int32_t type = flags[1];
            const int32_t slot = flags[3];
            if (posInt[3] > 0.001f && slot >= 0 && slot < 8)
                featureMask |= 1;
            if (type >= 4 && type != 8 && params[3] > 0.005f)
                featureMask |= 2;
            if (posInt[3] > 0.001f && (type == 0 || type == 1 || type == 2 || type == 8 || type == 10) && shadCfg[3] > 0.001f)
                featureMask |= 4;
            if (slot >= 0 && slot < 8 && !blurSeen[slot])
            {
                blurSeen[slot] = true;
                const float sz = (tgtSize[3] > 0.05f) ? tgtSize[3] : 0.05f;
                const float soft = (shadCfg[1] < 0.0f) ? 0.0f : ((shadCfg[1] > 2.0f) ? 2.0f : shadCfg[1]);
                const bool isArea = (type >= 4 && type <= 7);
                const float typeMult = (type == 0 || isArea) ? 1.0f : ((type == 1 || type == 8) ? 0.65f : 0.55f);
                const float effSz = (isArea && sz < 0.45f) ? 0.45f : sz;
                const float effPenumbra = effSz * soft * typeMult * penumbraScale;
                const float t = (effPenumbra - 0.06f) / 0.49f;
                const float tc = (t < 0.0f) ? 0.0f : ((t > 1.0f) ? 1.0f : t);
                blurMask[slot] = tc * tc * (3.0f - 2.0f * tc);
            }
        }

        if (g_u.arrPosInt.handle  != 0) runtime->set_uniform_value_float(g_u.arrPosInt,  posInt,  4, static_cast<size_t>(i));
        if (g_u.arrTgtSize.handle != 0) runtime->set_uniform_value_float(g_u.arrTgtSize, tgtSize, 4, static_cast<size_t>(i));
        if (g_u.arrColKelv.handle != 0) runtime->set_uniform_value_float(g_u.arrColKelv, colKelv, 4, static_cast<size_t>(i));
        if (g_u.arrParams.handle  != 0) runtime->set_uniform_value_float(g_u.arrParams,  params,  4, static_cast<size_t>(i));
        if (g_u.arrShadCfg.handle != 0) runtime->set_uniform_value_float(g_u.arrShadCfg, shadCfg, 4, static_cast<size_t>(i));
        if (g_u.arrFlags.handle   != 0) runtime->set_uniform_value_int  (g_u.arrFlags,   flags,   4, static_cast<size_t>(i));
    }

    SetInt1  (runtime, g_u.featureMask, featureMask);
    SetFloat4(runtime, g_u.shadowBlurMaskA, blurMask[0], blurMask[1], blurMask[2], blurMask[3]);
    SetFloat4(runtime, g_u.shadowBlurMaskB, blurMask[4], blurMask[5], blurMask[6], blurMask[7]);

    // Companion IES Photometric LUT upload (only uploads when sequence changes!)
    if (g_u.arrIesLut.handle != 0)
    {
        if (g_iesShmView == nullptr && (frameTick % 30u) == 5u)
            TryOpenIesSharedMemory();

        if (g_iesShmView != nullptr)
        {
            HSIesDataV1 iesSnap;
            if (TryReadSeqlock(g_iesShmView, iesSnap) &&
                iesSnap.magic == HI_IPC_MAGIC && iesSnap.version == HI_IPC_VERSION && iesSnap.sequence != g_iesLastSeq)
            {
                g_iesLastSeq = iesSnap.sequence;
                // Upload 4 slots x 8 float4 = 32 float4 vectors (clamped finite [0..1])
                for (int s = 0; s < HI_MAX_SLOTS; ++s)
                {
                    for (int q = 0; q < 8; ++q)
                    {
                        const float quad[4] = {
                            SafeFloat(iesSnap.lut[s][q * 4 + 0], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 1], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 2], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 3], 0.0f, 1.0f, 0.0f),
                        };
                        const size_t idx = static_cast<size_t>(s * 8 + q);
                        runtime->set_uniform_value_float(g_u.arrIesLut, quad, 4, idx);
                    }
                }
            }
        }
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static void UpdateSsgiChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_gu.resolved || (g_gu.active.handle == 0 && (frameTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);

    if (g_gu.active.handle == 0)
        return;

    if (g_gShmView == nullptr)
    {
        if ((frameTick % 30u) == 26u)
            TryOpenSsgiSharedMemory();

        if (g_gShmView == nullptr)
        {
            SetInt1(runtime, g_gu.active, 0);
            return;
        }
    }

    HGBridgeDataV1 snap;
    if (TryReadSeqlock(g_gShmView, snap))
    {
        g_lastSsgiSnap = snap;
        g_hasLastSsgiSnap = true;
    }
    else if (g_hasLastSsgiSnap)
    {
        snap = g_lastSsgiSnap;
    }
    else
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.magic != HG_IPC_MAGIC || snap.version != HG_IPC_VERSION)
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.sequence != g_gLastSeq)
    {
        g_gLastSeq = snap.sequence;
        g_gStaleFrames = 0;
    }
    else if (g_gStaleFrames < 1000)
    {
        ++g_gStaleFrames;
    }

    const int32_t ssgiState = (g_gStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_gu.active, ssgiState);

    if (ssgiState != 1)
        return;

    SetFloat4(runtime, g_gu.gi0,
        SafeFloat(snap.gi0[0], 0.0f, 6.0f, 1.35f),
        SafeFloat(snap.gi0[1], 0.0f, 3.0f, 1.15f),
        SafeFloat(snap.gi0[2], 0.0f, 3.0f, 0.30f),
        SafeFloat(snap.gi0[3], 0.0f, 5.0f, 0.85f));
    SetFloat4(runtime, g_gu.gi1,
        SafeFloat(snap.gi1[0], 0.25f, 16.0f, 3.0f),
        SafeFloat(snap.gi1[1], 0.0f, 4.0f, 0.85f),
        SafeFloat(snap.gi1[2], 0.25f, 4.0f, 1.2f),
        SafeFloat(snap.gi1[3], 0.0f, 1.0f, 0.75f));
    SetFloat4(runtime, g_gu.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 25.0f, 4.5f),
        SafeFloat(snap.ray0[1], 0.05f, 10.0f, 0.75f),
        SafeFloat(snap.ray0[2], 0.02f, 0.60f, 0.24f),
        SafeFloat(snap.ray0[3], 0.01f, 2.0f, 0.45f));
    SetFloat4(runtime, g_gu.ray1,
        SafeFloat(snap.ray1[0], 0.0f, 0.5f, 0.035f),
        SafeFloat(snap.ray1[1], 10.0f, 140.0f, 60.0f),
        SafeFloat(snap.ray1[2], 0.0f, 1.0f, 0.0f),
        SafeFloat(snap.ray1[3], 0.0f, 1.0f, 0.5f));
    SetFloat4(runtime, g_gu.denoise0,
        SafeFloat(snap.denoise0[0], 0.0f, 0.98f, 0.90f),
        SafeFloat(snap.denoise0[1], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.denoise0[2], 0.0f, 5.0f, 1.75f),
        SafeFloat(snap.denoise0[3], 0.5f, 120.0f, 35.0f));
    SetFloat4(runtime, g_gu.fade0,
        SafeFloat(snap.fade0[0], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.fade0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.fade0[2], 0.02f, 1.0f, 0.96f),
        SafeFloat(snap.fade0[3], 0.001f, 50.0f, 0.1f));
    SetInt4  (runtime, g_gu.modesInt,
        SafeInt(snap.modesInt[0], 1, 8),
        SafeInt(snap.modesInt[1], 2, 16),
        SafeInt(snap.modesInt[2], 0, 1),
        SafeInt(snap.modesInt[3], 0, 8));
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 5 (GODRAYS)
// ============================================================================
static void UpdateGodRaysChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ru.resolved || (g_ru.active.handle == 0 && (frameTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);

    if (g_ru.active.handle == 0)
        return;

    if (g_rShmView == nullptr)
    {
        if ((frameTick % 30u) == 28u)
            TryOpenGodRaysSharedMemory();

        if (g_rShmView == nullptr)
        {
            SetInt1(runtime, g_ru.active, 0);
            return;
        }
    }

    HGRBridgeDataV1 snap;
    if (TryReadSeqlock(g_rShmView, snap))
    {
        g_lastGodRaysSnap = snap;
        g_hasLastGodRaysSnap = true;
    }
    else if (g_hasLastGodRaysSnap)
    {
        snap = g_lastGodRaysSnap;
    }
    else
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.magic != HGR_IPC_MAGIC || snap.version != HGR_IPC_VERSION)
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.sequence != g_rLastSeq)
    {
        g_rLastSeq = snap.sequence;
        g_rStaleFrames = 0;
    }
    else if (g_rStaleFrames < 1000)
    {
        ++g_rStaleFrames;
    }

    // When stale, drop back to 0 (Standalone UI mode); when live, respect 0/1/2 (0=Standalone, 1=Active, 2=Standby/OFF)
    const int32_t godRaysState = (g_rStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_ru.active, godRaysState);

    if (godRaysState != 1)
        return;

    SetFloat4(runtime, g_ru.source0,
        SafeFloat(snap.source0[0], -1.5f, 1.5f, 0.5f),
        SafeFloat(snap.source0[1], -1.5f, 1.5f, 0.15f),
        SafeFloat(snap.source0[2], 0.05f, 2.0f, 0.85f),
        SafeFloat(snap.source0[3], 0.0f, 3.0f, 0.6f));
    SetFloat4(runtime, g_ru.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 1.5f, 0.9f),
        SafeFloat(snap.ray0[1], 0.85f, 1.0f, 0.965f),
        SafeFloat(snap.ray0[2], 0.0f, 1.0f, 0.25f),
        SafeFloat(snap.ray0[3], 0.0f, 5.0f, 1.2f));
    SetFloat4(runtime, g_ru.color0,
        SafeFloat(snap.color0[0], 0.0f, 1.0f, 1.0f),
        SafeFloat(snap.color0[1], 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.color0[2], 0.0f, 1.0f, 0.75f),
        SafeFloat(snap.color0[3], 0.0f, 1.0f, 0.25f));
    SetFloat4(runtime, g_ru.thresh0,
        SafeFloat(snap.thresh0[0], 0.0f, 1.0f, 0.7f),
        SafeFloat(snap.thresh0[1], 0.01f, 0.5f, 0.2f),
        SafeFloat(snap.thresh0[2], 0.5f, 1.0f, 0.98f),
        SafeFloat(snap.thresh0[3], 0.001f, 0.1f, 0.015f));
    SetFloat4(runtime, g_ru.depth0,
        SafeFloat(snap.depth0[0], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.depth0[1], 0.01f, 1.0f, 0.25f),
        SafeFloat(snap.depth0[2], 0.0f, 100.0f, 40.0f),
        SafeFloat(snap.depth0[3], 0.0f, 1.0f, 0.0f));
    SetInt4(runtime, g_ru.flagsInt,
        SafeInt(snap.flagsInt[0], 16, 128),
        SafeInt(snap.flagsInt[1], 0, 2),
        SafeInt(snap.flagsInt[2], 0, 63),
        SafeInt(snap.flagsInt[3], 0, 1000));
    SetFloat4(runtime, g_ru.mist0,
        SafeFloat(snap.mist0[0], 0.0f, 1.0f, 0.0f),
        SafeFloat(snap.mist0[1], 0.0f, 60.0f, 4.0f),
        SafeFloat(snap.mist0[2], 1.0f, 160.0f, 28.0f),
        SafeFloat(snap.mist0[3], 0.0f, 1.0f, 0.35f));
    SetFloat4(runtime, g_ru.mist1,
        SafeFloat(snap.mist1[0], 0.0f, 1.0f, 0.76f),
        SafeFloat(snap.mist1[1], 0.0f, 1.0f, 0.84f),
        SafeFloat(snap.mist1[2], 0.0f, 1.0f, 0.94f),
        SafeFloat(snap.mist1[3], 0.0f, 1.0f, 0.45f));
}
