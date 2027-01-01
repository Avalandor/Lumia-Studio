#pragma once

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static void UpdateColorChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_cu.resolved || (g_cu.active.handle == 0 && (frameTick % 60u) == 15u))
        ResolveColorUniforms(runtime);

    if (g_cu.active.handle == 0)
        return;

    if (g_cShmView == nullptr)
    {
        if ((frameTick % 30u) == 15u)
            TryOpenColorSharedMemory();

        if (g_cShmView == nullptr)
        {
            SetInt1(runtime, g_cu.active, 0);
            return;
        }
    }

    HCBridgeDataV1 snap;
    if (TryReadSeqlock(g_cShmView, snap))
    {
        g_lastColorSnap = snap;
        g_hasLastColorSnap = true;
    }
    else if (g_hasLastColorSnap)
    {
        snap = g_lastColorSnap;
    }
    else
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.magic != HC_IPC_MAGIC || snap.version != HC_IPC_VERSION)
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.sequence != g_cLastSeq)
    {
        g_cLastSeq = snap.sequence;
        g_cStaleFrames = 0;
    }
    else if (g_cStaleFrames < 1000)
    {
        ++g_cStaleFrames;
    }

    // 0 = Offline or Disabled (zero-cost passthrough), 1 = Active Grading
    const int32_t colorState = (g_cStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_cu.active, colorState);

    // Sync optional 1024x32 Base 3D LUT texture (0 KB VRAM when inactive)
    SyncColorLutTextureForChannel2(runtime, frameTick, colorState == 1);
    const float baseLutStr   = (colorState == 1) ? GetColorLutGpuStrength() : 0.0f;
    const float baseLutReady = (colorState == 1 && baseLutStr > 0.001f && HasColorLutGpuTexture()) ? 1.0f : 0.0f;
    SetFloat4(runtime, g_cu.baseLut, baseLutReady, baseLutStr, 0.0f, 0.0f);

    if (colorState != 1)
        return;

    SetFloat1(runtime, g_cu.masterStrength, SafeFloat(snap.masterStrength, 0.0f, 1.0f, 1.0f));
    SetInt4  (runtime, g_cu.modesInt,
        SafeInt(snap.splitMode, 0, 3),
        SafeInt(snap.showClipping, 0, 1),
        SafeInt(snap.curveMode, 0, 2),
        SafeInt(snap.masterBlendMode, 0, 2));
    // Zero-ABI-break bit-packing inside snap.enableDither:
    // bit 0 = enableDither, bits 1..7 = skinSmooth (0..100), bits 8..14 = skinTexPreserve (0..100),
    // bits 15..21 = skinWarmth (0..100), bits 22..28 = skinAntiShine (0..100),
    // bit 29 = skinDebugMask, bit 30 = sentinel flag (1 = explicit skin payload)
    const uint32_t ditherAndSkin = static_cast<uint32_t>(snap.enableDither);
    const float    enableDitherF = ((ditherAndSkin & 1u) != 0u) ? 1.0f : 0.0f;
    const bool     hasSkinPack   = (ditherAndSkin & (1u << 30)) != 0u;
    const float    skinSmooth    = hasSkinPack ? (static_cast<float>((std::min)((ditherAndSkin >> 1)  & 0x7Fu, 100u)) * 0.01f) : 0.0f;
    const float    skinTexPres   = hasSkinPack ? (static_cast<float>((std::min)((ditherAndSkin >> 8)  & 0x7Fu, 100u)) * 0.01f) : 0.55f;
    const float    skinWarmth    = hasSkinPack ? (static_cast<float>((std::min)((ditherAndSkin >> 15) & 0x7Fu, 100u)) * 0.01f) : 0.0f;
    const float    skinAntiShine = hasSkinPack ? (static_cast<float>((std::min)((ditherAndSkin >> 22) & 0x7Fu, 100u)) * 0.01f) : 0.0f;
    const int32_t  skinDebug     = (hasSkinPack && ((ditherAndSkin & (1u << 29)) != 0u)) ? 1 : 0;

    SetFloat4(runtime, g_cu.diagFloat,
        SafeFloat(snap.splitPos, 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.clipShadow, 0.0f, 0.5f, 0.005f),
        SafeFloat(snap.clipHighlight, 0.0f, 0.5f, 0.005f),
        enableDitherF);
    SetFloat4(runtime, g_cu.skin0, skinSmooth, skinTexPres, skinWarmth, skinAntiShine);
    SetInt1  (runtime, g_cu.skinDebug, skinDebug);

    // Stage 1: Universal Camera ISP
    SetFloat4Sanitized(runtime, g_cu.camMat0,   snap.camMat0,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat1,   snap.camMat1,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat2,   snap.camMat2,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTone,   snap.camTone,    -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camBW,     snap.camBW,      -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camOptics, snap.camOptics,  -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal0,   snap.camHal0,     0.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal1,   snap.camHal1,    -2.0f,  2.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTint,   snap.camTint,    -2.0f,  4.0f, 0.0f);

    if (g_cu.camCalib.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.camCalib[i][0], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][1], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][2], -2.0f, 2.0f, 0.0f),
                0.0f,
            };
            runtime->set_uniform_value_float(g_cu.camCalib, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 2: Primary Grading & Clarity
    SetFloat4Sanitized(runtime, g_cu.prim0, snap.prim0, -6.0f, 6.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.prim1, snap.prim1, -4.0f, 4.0f, 0.0f);
    SetFloat4(runtime, g_cu.prim2,
        SafeFloat(snap.prim2[0], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[1], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[2],  0.2f, 6.0f, 1.75f),
        SafeFloat(snap.prim2[3],  0.0f, 1.0f, 0.65f));

    // Stage 3 & 4: Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
    SetFloat4(runtime, g_cu.wheelLift,
        SafeFloat(snap.wheelLift[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[3], 0.0f, 2.0f, 0.35f));
    SetFloat4(runtime, g_cu.wheelGamma,
        SafeFloat(snap.wheelGamma[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[3], -2.0f, 2.0f, 0.0f));
    SetFloat4(runtime, g_cu.wheelGain,
        SafeFloat(snap.wheelGain[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[3], -2.0f, 2.0f, 0.0f));

    // Stage 10: Edge-Aware Anti-Aliasing & CAS Micro-Sharpening (zero-ABI-break packed in camCalib[0..4][3])
    const int32_t aaMode       = SafeInt(static_cast<int32_t>(std::lround(SafeFloat(snap.camCalib[0][3], 0.0f, 2.0f, 0.0f))), 0, 2);
    const float   aaStrength   = SafeFloat(snap.camCalib[1][3], 0.0f, 1.0f, 0.85f);
    const float   aaThreshold  = SafeFloat(snap.camCalib[2][3], 0.02f, 0.25f, 0.06f);
    const float   aaSharpness  = SafeFloat(snap.camCalib[3][3], 0.0f, 1.0f, 0.25f);
    const int32_t aaDebugEdges = (SafeFloat(snap.camCalib[4][3], 0.0f, 1.0f, 0.0f) >= 0.5f) ? 1 : 0;

    SetInt4  (runtime, g_cu.finishInt, SafeInt(snap.enableUserHSL, 0, 1), SafeInt(snap.tonemapMode, 0, 4), aaMode, aaDebugEdges);
    SetFloat4(runtime, g_cu.finish0,   SafeFloat(snap.tonemapBlend, 0.0f, 1.0f, 1.0f), SafeFloat(snap.softLightOpacity, 0.0f, 1.0f, 0.0f), aaStrength, aaSharpness);
    SetFloat4(runtime, g_cu.finish1,
        SafeFloat(snap.softLightCfg[0], 0.0f, 2.0f, 0.0f),
        SafeFloat(snap.softLightCfg[1], 0.0f, 2.0f, 0.0f),
        SafeFloat(snap.softLightCfg[2], 0.0f, 2.0f, 1.0f),
        aaThreshold);

    // Object / Subject Masking (zero-ABI-break packed in pad0, softLightCfg[3], and userHSL[0..4][3])
    const float rawMaskFlags = SafeFloat(snap._pad0, 0.0f, 30.0f, 0.0f);
    const float maskOverlay  = (rawMaskFlags >= 9.5f) ? 1.0f : 0.0f;
    const float maskMode     = (maskOverlay > 0.5f) ? (rawMaskFlags - 10.0f) : rawMaskFlags;
    const float maskDepthM   = SafeFloat(snap.softLightCfg[3], 0.1f, 500.0f, 3.0f);
    const float maskZoneM    = SafeFloat(snap.userHSL[0][3], 0.15f, 20.0f, 1.20f);
    const float maskFeatherM = SafeFloat(snap.userHSL[1][3], 0.02f, 6.0f, 0.35f);
    const float maskBgSat    = SafeFloat(snap.userHSL[2][3], -1.0f, 0.5f, 0.0f);
    const float maskBgExpEV  = SafeFloat(snap.userHSL[3][3], -3.0f, 1.5f, 0.0f);
    const float maskFarM     = SafeFloat(snap.userHSL[4][3], 10.0f, 1000.0f, 120.0f);
    SetFloat4(runtime, g_cu.mask0, SafeFloat(maskMode, 0.0f, 2.0f, 0.0f), maskDepthM, maskZoneM, maskFeatherM);
    SetFloat4(runtime, g_cu.mask1, maskBgSat, maskBgExpEV, maskOverlay, maskFarM);

    // Stage 6: Solaris-Class 6-Mip HDR Bloom, Optical Convolution PSF & Spectral Chromatic Aberration
    SetFloat4(runtime, g_cu.bloom0,
        SafeFloat(snap.bloom0[0],  0.0f, 2.5f, 0.0f),
        SafeFloat(snap.bloom0[1],  0.0f, 1.5f, 0.35f),
        SafeFloat(snap.bloom0[2], -2.0f, 3.0f, 0.0f),
        SafeFloat(snap.bloom0[3],  0.1f, 2.0f, 1.0f));
    SetFloat4(runtime, g_cu.bloom1,
        SafeFloat(snap.bloom1[0], 0.0f, 2.0f, 1.15f),
        SafeFloat(snap.bloom1[1], 0.0f, 1.0f, 0.65f),
        SafeFloat(snap.bloom1[2], 0.0f, 3.0f, 0.0f),
        SafeFloat(snap.bloom1[3], 0.0f, 1.0f, 0.0f));
    SetFloat4(runtime, g_cu.bloom2,
        SafeFloat(snap.bloom2[0], 0.0f, 2.0f, 1.0f),
        SafeFloat(snap.bloom2[1], 0.0f, 2.0f, 1.0f),
        SafeFloat(snap.bloom2[2], 0.0f, 2.0f, 1.0f),
        SafeFloat(snap.bloom2[3], 0.0f, 2.0f, 1.0f));
    // Optical Convolution PSF zero-ABI-break unpack from camCalib[5][3] (24-bit exact int in float32):
    // bits 0..6 = convCore (0..100), bits 7..13 = starStrength (0..100), bits 14..15 = starBlades (0..3),
    // bits 16..22 = chromaDisp (0..100), bit 23 = sentinel flag (1 = explicit values, 0 = legacy default)
    const float rawPsfPack = SafeFloat(snap.camCalib[5][3], 0.0f, 16777215.0f, 0.0f);
    const uint32_t psfBits = static_cast<uint32_t>(std::llround(static_cast<double>(rawPsfPack)));
    const bool hasPsfPack  = (psfBits & (1u << 23)) != 0u;
    const float bloomConvCore   = hasPsfPack ? (static_cast<float>((std::min)(psfBits & 0x7Fu, 100u)) * 0.01f) : 0.55f;
    const float bloomStarStr    = hasPsfPack ? (static_cast<float>((std::min)((psfBits >> 7) & 0x7Fu, 100u)) * 0.01f) : 0.0f;
    const float bloomStarBlades = hasPsfPack ? static_cast<float>((psfBits >> 14) & 0x3u) : 0.0f;
    const float bloomChromaDisp = hasPsfPack ? (static_cast<float>((std::min)((psfBits >> 16) & 0x7Fu, 100u)) * 0.01f) : 0.25f;
    SetFloat4(runtime, g_cu.bloom3, bloomConvCore, bloomStarStr, bloomStarBlades, bloomChromaDisp);
    SetFloat4(runtime, g_cu.ca0,
        SafeFloat(snap.ca0[0], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.ca0[1],  0.0f, 2.0f, 0.0f),
        SafeFloat(snap.ca0[2],  0.0f, 1.0f, 0.35f),
        SafeFloat(snap.ca0[3],  0.5f, 2.0f, 1.0f));

    // Stage 7: Organic Film Grain
    SetFloat4(runtime, g_cu.grain0,
        SafeFloat(snap.grain0[0], 0.0f,  1.0f, 0.0f),
        SafeFloat(snap.grain0[1], 0.5f,  3.0f, 1.35f),
        SafeFloat(snap.grain0[2], 0.0f,  1.0f, 0.30f),
        SafeFloat(snap.grain0[3], 0.0f, 12.0f, 0.65f));

    // Stage 8: Cinematic Optical Finish (Black Pro-Mist & Anamorphic Lens Streak)
    SetFloat4(runtime, g_cu.optFinish0,
        SafeFloat(snap.optFinish0[0], 0.0f,  1.0f, 0.0f),
        SafeFloat(snap.optFinish0[1], 0.25f, 2.0f, 1.0f),
        SafeFloat(snap.optFinish0[2], 0.0f,  1.5f, 0.0f),
        SafeFloat(snap.optFinish0[3], 0.20f, 2.0f, 1.0f));
    SetFloat4(runtime, g_cu.optFinish1,
        SafeFloat(snap.optFinish1[0], 0.35f, 1.25f, 0.78f),
        SafeFloat(snap.optFinish1[1], 0.0f,  2.0f,  0.38f),
        SafeFloat(snap.optFinish1[2], 0.0f,  2.0f,  0.70f),
        SafeFloat(snap.optFinish1[3], 0.0f,  2.0f,  1.00f));

    // Stage 9: Procedural Analog Light Leaks & Crystal Prism
    SetFloat4(runtime, g_cu.leak0,
        SafeFloat(snap.leak0[0], 0.0f,   1.0f,   0.0f),
        SafeFloat(snap.leak0[1], 0.0f,   3.0f,   0.0f),
        SafeFloat(snap.leak0[2], 0.0f, 360.0f,   0.0f),
        SafeFloat(snap.leak0[3], 0.15f,  1.0f,   0.55f));

    if (g_cu.userHSL.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.userHSL[i][0], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][1], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][2], -1.0f, 1.0f, 0.0f),
                (i == 5) ? SafeFloat(snap.userHSL[5][3], -180.0f, 180.0f, 0.0f) : 0.0f,
            };
            runtime->set_uniform_value_float(g_cu.userHSL, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 5: 65-Step Spline Curve LUT (uploaded lazily only when curveSequence changes or after reload)
    if (g_cu.curveLUT.handle != 0 && (g_cCurveDirty || snap.curveSequence != g_cLastCurveSeq))
    {
        for (int i = 0; i < HC_CURVE_SAMPLES; ++i)
        {
            const float fallback = static_cast<float>(i) / 64.0f;
            const float lutEntry[4] = {
                SafeFloat(snap.curveLUT[i][0], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][1], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][2], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][3], 0.0f, 1.0f, fallback),
            };
            runtime->set_uniform_value_float(g_cu.curveLUT, lutEntry, 4, static_cast<size_t>(i));
        }
        g_cLastCurveSeq = snap.curveSequence;
        g_cCurveDirty = false;
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 3 (OPTICS DOF)
// ============================================================================
static void UpdateOpticsChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ou.resolved || (g_ou.active.handle == 0 && (frameTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);

    if (g_ou.active.handle == 0)
        return;

    if (g_oShmView == nullptr)
    {
        if ((frameTick % 30u) == 21u)
            TryOpenOpticsSharedMemory();

        if (g_oShmView == nullptr)
        {
            SetInt1(runtime, g_ou.active, 0);
            return;
        }
    }

    HOBridgeDataV1 snap;
    if (TryReadSeqlock(g_oShmView, snap))
    {
        g_lastOpticsSnap = snap;
        g_hasLastOpticsSnap = true;
    }
    else if (g_hasLastOpticsSnap)
    {
        snap = g_lastOpticsSnap;
    }
    else
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.magic != HO_IPC_MAGIC || snap.version != HO_IPC_VERSION)
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.sequence != g_oLastSeq)
    {
        g_oLastSeq = snap.sequence;
        g_oStaleFrames = 0;
    }
    else if (g_oStaleFrames < 1000)
    {
        ++g_oStaleFrames;
    }

    const int32_t dofState = (g_oStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_ou.active, dofState);

    if (dofState != 1)
        return;

    SetFloat4(runtime, g_ou.lens0,
        SafeFloat(snap.lens0[0], 8.0f, 300.0f, 50.0f),
        SafeFloat(snap.lens0[1], 0.5f, 32.0f, 2.0f),
        SafeFloat(snap.lens0[2], 8.0f, 80.0f, 36.0f),
        SafeFloat(snap.lens0[3], 1.0f, 1000.0f, 120.0f));
    SetFloat4(runtime, g_ou.lens1,
        SafeFloat(snap.lens1[0], 0.0f, 4.0f, 0.48f),
        SafeFloat(snap.lens1[1], 0.0f, 96.0f, 36.0f),
        SafeFloat(snap.lens1[2], 0.05f, 500.0f, 3.0f),
        SafeFloat(snap.lens1[3], 0.1f, 60.0f, 7.0f));
    // Portrait Auto-Blur (zero-ABI-break packed in focus0[3] + _pad0)
    const float subjZoneM    = SafeFloat(snap.focus0[3], 0.0f, 10.0f, 0.0f);
    const uint32_t pFlags    = snap._pad0;
    const uint32_t fallMm    = pFlags & 0x7FFFu;
    const float bgFalloffM   = (fallMm >= 50u && fallMm <= 10000u) ? (static_cast<float>(fallMm) * 0.001f) : 0.65f;
    const float leRejectMoon = ((pFlags & (1u << 15)) != 0u) ? 1.0f : 0.0f;
    const float blurFg       = ((pFlags & (1u << 16)) != 0u) ? 1.0f : 0.0f;
    const float applyStack   = ((pFlags & (1u << 17)) != 0u) ? 1.0f : 0.0f;
    const uint32_t pStrQ     = (pFlags >> 18) & 0xFFu;
    const float portraitStr  = (pStrQ == 0u)
        ? 1.0f
        : (static_cast<float>((std::min)(pStrQ - 1u, 200u)) * 0.005f);
    // GPose Long Exposure (zero-ABI-break packed in _pad0 bits 15 & 26..31)
    const uint32_t leParamQ  = (pFlags >> 26) & 0x1Fu;
    const float leParam      = static_cast<float>(leParamQ) / 31.0f;
    const float leIncludeDof = ((pFlags & (1u << 31)) != 0u) ? 1.0f : 0.0f;

    SetFloat4(runtime, g_ou.focus0,
        SafeFloat(snap.focus0[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.focus0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.focus0[2], 0.001f, 0.25f, 0.01f),
        portraitStr);
    SetInt4  (runtime, g_ou.focusInt,
        SafeInt(snap.focusInt[0], 0, 1),
        SafeInt(snap.focusInt[1], 0, 2),
        SafeInt(snap.focusInt[2], 0, 4),
        SafeInt(snap.focusInt[3], 16, 192));
    SetFloat4(runtime, g_ou.bokeh0,
        SafeFloat(snap.bokeh0[0], -360.0f, 360.0f, 0.0f),
        SafeFloat(snap.bokeh0[1], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.bokeh0[2], 0.4f, 3.0f, 1.0f),
        SafeFloat(snap.bokeh0[3], 0.0f, 30.0f, 7.5f));
    SetFloat4(runtime, g_ou.bokeh1,
        SafeFloat(snap.bokeh1[0], 0.01f, 1.0f, 0.55f),
        SafeFloat(snap.bokeh1[1], 0.0f, 1.0f, 0.14f),
        SafeFloat(snap.bokeh1[2], 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.bokeh1[3], 0.0f, 1.0f, 0.08f));
    SetInt4  (runtime, g_ou.bokehInt,
        SafeInt(snap.bokehInt[0], 0, 12),
        SafeInt(snap.bokehInt[1], 0, 1),
        SafeInt(snap.bokehInt[2], 0, 1),
        snap.bokehInt[3]);

    SetFloat4(runtime, g_ou.portrait0, subjZoneM, bgFalloffM, blurFg, applyStack);
    SetFloat4(runtime, g_ou.longExp0,  leParam, leIncludeDof, leRejectMoon, 0.0f);
}
