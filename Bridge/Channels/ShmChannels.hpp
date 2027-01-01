#pragma once

// ============================================================================
//  GLOBAL STATE — CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static HANDLE g_shmHandle = nullptr;
static const HSBridgeDataV4 *g_shmView = nullptr;
static uint32_t g_lastSeq = 0;
static uint32_t g_staleFrames = 999;

static HANDLE g_statusHandle = nullptr;
static HSBridgeStatusV1 *g_statusView = nullptr;
static uint32_t g_statusHeartbeat = 0;
static uint32_t g_lastEnableReqSeq = 0;
static bool     g_hasInitEnableReq = false;

struct StudioUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active = { 0 };
    effect_uniform_variable fov = { 0 };
    effect_uniform_variable depthScale = { 0 };
    effect_uniform_variable sceneDimming = { 0 };
    effect_uniform_variable backdropDimming = { 0 };
    effect_uniform_variable backdropStart = { 0 };
    effect_uniform_variable backdropRange = { 0 };
    effect_uniform_variable anchorDepth = { 0 };
    effect_uniform_variable stateHash = { 0 };
    effect_uniform_variable showGizmos = { 0 };
    effect_uniform_variable masterExposureEV = { 0 };
    effect_uniform_variable selectedLightIdx = { 0 };
    effect_uniform_variable lightCount = { 0 };

    effect_uniform_variable mat0 = { 0 };
    effect_uniform_variable mat1 = { 0 };
    effect_uniform_variable mat2 = { 0 };
    effect_uniform_variable shadInt = { 0 };
    effect_uniform_variable shad0 = { 0 };
    effect_uniform_variable shad1 = { 0 };

    effect_uniform_variable arrPosInt = { 0 };
    effect_uniform_variable arrTgtSize = { 0 };
    effect_uniform_variable arrColKelv = { 0 };
    effect_uniform_variable arrParams = { 0 };
    effect_uniform_variable arrShadCfg = { 0 };
    effect_uniform_variable arrFlags = { 0 };
    effect_uniform_variable arrIesLut = { 0 };
    effect_uniform_variable hasGBuffer = { 0 };    // Engine v2.0 Phase 3: 1 when HS_GBUF_RT0..2 are bound
    effect_uniform_variable camRight = { 0 };      // Engine v2.0 Phase 3B: World->View camera basis X
    effect_uniform_variable camUp = { 0 };         // Engine v2.0 Phase 3B: World->View camera basis Y
    effect_uniform_variable camFwd = { 0 };        // Engine v2.0 Phase 3B: World->View camera basis Z
    effect_uniform_variable featureMask = { 0 };     // Bitmask: 1=Shadow, 2=Neon, 4=Volumetric
    effect_uniform_variable shadowBlurMaskA = { 0 }; // Precomputed per-slot shadow blur weights 0..3
    effect_uniform_variable shadowBlurMaskB = { 0 }; // Precomputed per-slot shadow blur weights 4..7

    bool resolved = false;
};

static StudioUniforms g_u;
static HANDLE g_iesShmHandle = nullptr;
static const HSIesDataV1 *g_iesShmView = nullptr;
static uint32_t g_iesLastSeq = 0;

// ============================================================================
//  GLOBAL STATE — CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static HANDLE g_cShmHandle = nullptr;
static const HCBridgeDataV1 *g_cShmView = nullptr;
static uint32_t g_cLastSeq = 0;
static uint32_t g_cStaleFrames = 999;
static uint32_t g_cLastCurveSeq = 0xFFFFFFFFu;
static bool     g_cCurveDirty = true;

static HANDLE g_cStatusHandle = nullptr;
static HCBridgeStatusV1 *g_cStatusView = nullptr;
static uint32_t g_cStatusHeartbeat = 0;
static uint32_t g_cLastEnableReqSeq = 0;
static bool     g_cHasInitEnableReq = false;

struct ColorUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active = { 0 };
    effect_uniform_variable masterStrength = { 0 };
    effect_uniform_variable modesInt = { 0 };     // (splitMode, showClipping, curveMode, masterBlendMode)
    effect_uniform_variable diagFloat = { 0 };    // (splitPos, clipShadow, clipHighlight, enableDither)

    effect_uniform_variable camMat0 = { 0 };
    effect_uniform_variable camMat1 = { 0 };
    effect_uniform_variable camMat2 = { 0 };
    effect_uniform_variable camTone = { 0 };
    effect_uniform_variable camBW = { 0 };
    effect_uniform_variable camOptics = { 0 };
    effect_uniform_variable camHal0 = { 0 };
    effect_uniform_variable camHal1 = { 0 };
    effect_uniform_variable camTint = { 0 };
    effect_uniform_variable camCalib = { 0 };

    effect_uniform_variable prim0 = { 0 };
    effect_uniform_variable prim1 = { 0 };
    effect_uniform_variable prim2 = { 0 };

    effect_uniform_variable wheelLift = { 0 };
    effect_uniform_variable wheelGamma = { 0 };
    effect_uniform_variable wheelGain = { 0 };

    effect_uniform_variable finishInt = { 0 };    // (enableUserHSL, tonemapMode, 0, 0)
    effect_uniform_variable finish0 = { 0 };      // (tonemapBlend, softLightOpacity, 0, 0)
    effect_uniform_variable finish1 = { 0 };      // (shadowProtect, highlightProtect, chromaControl, 0)
    effect_uniform_variable userHSL = { 0 };
    effect_uniform_variable curveLUT = { 0 };
    effect_uniform_variable hasHdrScene = { 0 };   // Engine v2.0 Phase 4: 1 when HS_HDR_SCENE is bound
    effect_uniform_variable hdrInspector = { 0 };  // Engine v2.0 Phase 4: 0=Off, 1=HDR Heatmap, 2=Raw Linear HDR
    effect_uniform_variable hasGBuffer = { 0 };    // Engine v2.0 Phase 3A: 1 when HS_GBUF_RT1/RT2 are bound
    effect_uniform_variable skin0 = { 0 };         // Portrait Skin Retouch: (smooth, texPreserve, warmth, antiShine)
    effect_uniform_variable skinDebug = { 0 };     // Portrait Skin Retouch: 1 = Live Skin Mask Overlay
    effect_uniform_variable mask0 = { 0 };         // Object/Subject Masking: (mode, depthM, zoneM, featherM)
    effect_uniform_variable mask1 = { 0 };         // Object/Subject Masking: (bgSat, bgExpEV, showOverlay, farM)
    effect_uniform_variable bloom0 = { 0 };        // Solaris Bloom: (intensity, threshold, exposure, radius)
    effect_uniform_variable bloom1 = { 0 };        // Solaris Bloom: (saturation, softKnee, blendMode, showBloomOnly)
    effect_uniform_variable bloom2 = { 0 };        // Solaris Bloom: (tintR, tintG, tintB, hdrBoost)
    effect_uniform_variable bloom3 = { 0 };        // Optical PSF:   (convCore, starStrength, starBlades, chromaDispersion)
    effect_uniform_variable ca0        = { 0 };    // Spectral CA:   (strength, mode, edgeFalloff, fringeSat)
    effect_uniform_variable grain0     = { 0 };    // Film Grain:    (amount, size, colorChroma, highlightProtect + 10*anim)
    effect_uniform_variable optFinish0 = { 0 };    // Optical Finish:(proMistStr, proMistSpread, streakStr, streakLen)
    effect_uniform_variable optFinish1 = { 0 };    // Optical Finish:(streakThresh, streakTintR, streakTintG, streakTintB)
    effect_uniform_variable leak0      = { 0 };    // Light Leaks:   (intensity, style, angleDeg, spread)
    effect_uniform_variable baseLut    = { 0 };    // Base 3D LUT:   (hasGpuLut, strength)

    bool resolved = false;
};

static ColorUniforms g_cu;

// ============================================================================
//  GLOBAL STATE — CHANNEL 3 (OPTICS DOF)
// ============================================================================
static HANDLE g_oShmHandle = nullptr;
static const HOBridgeDataV1 *g_oShmView = nullptr;
static uint32_t g_oLastSeq = 0;
static uint32_t g_oStaleFrames = 999;

static HANDLE g_oStatusHandle = nullptr;
static HOBridgeStatusV1 *g_oStatusView = nullptr;
static uint32_t g_oStatusHeartbeat = 0;
static uint32_t g_oLastEnableReqSeq = 0;
static bool     g_oHasInitEnableReq = false;

struct OpticsUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable lens0    = { 0 };
    effect_uniform_variable lens1    = { 0 };
    effect_uniform_variable focus0   = { 0 };
    effect_uniform_variable focusInt = { 0 };
    effect_uniform_variable bokeh0   = { 0 };
    effect_uniform_variable bokeh1   = { 0 };
    effect_uniform_variable bokehInt = { 0 };
    effect_uniform_variable portrait0 = { 0 };     // (subjectZoneM [0=Off], bgFalloffM, blurForeground, applyToStack)
    effect_uniform_variable longExp0  = { 0 };     // (param [LP thresh / Trail length], includeDof [0/1], 0, 0)
    effect_uniform_variable hasHdrScene = { 0 };   // Engine v2.0 Phase 4: 1 when HS_HDR_SCENE is bound
    bool resolved = false;
};

static OpticsUniforms g_ou;

// ============================================================================
//  GLOBAL STATE — CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static HANDLE g_gShmHandle = nullptr;
static const HGBridgeDataV1 *g_gShmView = nullptr;
static uint32_t g_gLastSeq = 0;
static uint32_t g_gStaleFrames = 999;

static HANDLE g_gStatusHandle = nullptr;
static HGBridgeStatusV1 *g_gStatusView = nullptr;
static uint32_t g_gStatusHeartbeat = 0;
static uint32_t g_gLastEnableReqSeq = 0;
static bool     g_gHasInitEnableReq = false;

struct SsgiUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable gi0      = { 0 };
    effect_uniform_variable gi1      = { 0 };
    effect_uniform_variable ray0     = { 0 };
    effect_uniform_variable ray1     = { 0 };
    effect_uniform_variable denoise0 = { 0 };
    effect_uniform_variable fade0    = { 0 };
    effect_uniform_variable modesInt = { 0 };
    effect_uniform_variable hasGBuffer = { 0 };
    effect_uniform_variable camRight   = { 0 };
    effect_uniform_variable camUp      = { 0 };
    effect_uniform_variable camFwd     = { 0 };
    bool resolved = false;
};

static SsgiUniforms g_gu;

// ============================================================================
//  GLOBAL STATE — CHANNEL 5 (GODRAYS)
// ============================================================================
static HANDLE g_rShmHandle = nullptr;
static const HGRBridgeDataV1 *g_rShmView = nullptr;
static uint32_t g_rLastSeq = 0;
static uint32_t g_rStaleFrames = 999;

static HANDLE g_rStatusHandle = nullptr;
static HGRBridgeStatusV1 *g_rStatusView = nullptr;
static uint32_t g_rStatusHeartbeat = 0;
static uint32_t g_rLastEnableReqSeq = 0;
static bool     g_rHasInitEnableReq = false;
static uint32_t g_lastReloadReqSeq  = 0;
static bool     g_hasInitReloadReq  = false;
static std::atomic<uint32_t> g_reloadCompletedCount{ 0 };

struct GodRaysUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable source0  = { 0 };
    effect_uniform_variable ray0     = { 0 };
    effect_uniform_variable color0   = { 0 };
    effect_uniform_variable thresh0  = { 0 };
    effect_uniform_variable depth0   = { 0 };
    effect_uniform_variable flagsInt = { 0 };
    effect_uniform_variable mist0    = { 0 };
    effect_uniform_variable mist1    = { 0 };
    bool resolved = false;
};

static GodRaysUniforms g_ru;

// ============================================================================
//  GLOBAL STATE — CHANNEL 6 (VERTICAL PREVIEWER)
// ============================================================================
static HANDLE g_vShmHandle = nullptr;
static const HVPBridgeDataV1 *g_vShmView = nullptr;
static uint32_t g_vLastSeq = 0;
static uint32_t g_vStaleFrames = 999;

static HANDLE g_vStatusHandle = nullptr;
static HVPBridgeStatusV1 *g_vStatusView = nullptr;
static uint32_t g_vStatusHeartbeat = 0;
static uint32_t g_vLastEnableReqSeq = 0;
static bool     g_vHasInitEnableReq = false;

struct VerticalPreviewUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable params0  = { 0 };
    effect_uniform_variable params1  = { 0 };
    effect_uniform_variable modesInt = { 0 };
    bool resolved = false;
};

static VerticalPreviewUniforms g_vu;
static HVPBridgeDataV1 g_lastVertPrevSnap = {};
static bool            g_hasLastVertPrevSnap = false;

// ============================================================================
//  GLOBAL STATE — CHANNEL 7 (STAGE DEPTH)
// ============================================================================
static HANDLE g_sdShmHandle = nullptr;
static const HSDBridgeDataV1 *g_sdShmView = nullptr;
static uint32_t g_sdLastSeq = 0;
static uint32_t g_sdStaleFrames = 999;

static HANDLE g_sdStatusHandle = nullptr;
static HSDBridgeStatusV1 *g_sdStatusView = nullptr;
static uint32_t g_sdStatusHeartbeat = 0;
static uint32_t g_sdLastEnableReqSeq = 0;
static bool     g_sdHasInitEnableReq = false;

struct StageDepthUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active     = { 0 };
    effect_uniform_variable depth0     = { 0 };
    effect_uniform_variable transform0 = { 0 };
    effect_uniform_variable color0     = { 0 };
    effect_uniform_variable color1     = { 0 };
    effect_uniform_variable wrap0      = { 0 };
    effect_uniform_variable modesInt   = { 0 };
    bool resolved = false;
};

static StageDepthUniforms g_sdu;
static HSDBridgeDataV1 g_lastStageDepthSnap = {};
static bool            g_hasLastStageDepthSnap = false;

// ============================================================================
//  GLOBAL STATE — CHANNEL 9 (3D PARTICLES)
// ============================================================================
static HANDLE g_pShmHandle = nullptr;
static const HPBBridgeDataV1 *g_pShmView = nullptr;
static uint32_t g_pLastSeq = 0;
static uint32_t g_pStaleFrames = 999;

static HANDLE g_pStatusHandle = nullptr;
static HPBBridgeStatusV1 *g_pStatusView = nullptr;
static uint32_t g_pStatusHeartbeat = 0;
static uint32_t g_pLastEnableReqSeq = 0;
static bool     g_pHasInitEnableReq = false;

struct ParticlesUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable params0  = { 0 };
    effect_uniform_variable params1  = { 0 };
    effect_uniform_variable depth0   = { 0 };
    effect_uniform_variable color0   = { 0 };
    effect_uniform_variable optics0  = { 0 };
    effect_uniform_variable modesInt = { 0 };
    bool resolved = false;
};

static ParticlesUniforms g_pu;
static HPBBridgeDataV1 g_lastParticlesSnap = {};
static bool            g_hasLastParticlesSnap = false;

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static bool TryOpenSharedMemory()
{
    if (g_shmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HS_IPC_PREFIX);
    g_shmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_shmHandle == nullptr)
        return false;

    g_shmView = static_cast<const HSBridgeDataV4 *>(
        MapViewOfFile(g_shmHandle, FILE_MAP_READ, 0, 0, sizeof(HSBridgeDataV4)));

    if (g_shmView == nullptr)
    {
        CloseHandle(g_shmHandle);
        g_shmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge v1.2.0: Connected to Channel 1 (LumiaStudio IPC v6).");
    return true;
}

static void CloseSharedMemory()
{
    if (g_shmView != nullptr) { UnmapViewOfFile(g_shmView); g_shmView = nullptr; }
    if (g_shmHandle != nullptr) { CloseHandle(g_shmHandle); g_shmHandle = nullptr; }
}

static bool TryOpenStatusMemory()
{
    if (g_statusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HS_STATUS_PREFIX);
    g_statusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HSBridgeStatusV1), mapName);
    if (g_statusHandle == nullptr)
        return false;

    g_statusView = static_cast<HSBridgeStatusV1 *>(
        MapViewOfFile(g_statusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HSBridgeStatusV1)));

    if (g_statusView == nullptr)
    {
        CloseHandle(g_statusHandle);
        g_statusHandle = nullptr;
        return false;
    }

    std::memset(g_statusView, 0, sizeof(HSBridgeStatusV1));
    return true;
}

static void CloseStatusMemory()
{
    if (g_statusView != nullptr)
    {
        std::memset(g_statusView, 0, sizeof(HSBridgeStatusV1));
        UnmapViewOfFile(g_statusView);
        g_statusView = nullptr;
    }
    if (g_statusHandle != nullptr) { CloseHandle(g_statusHandle); g_statusHandle = nullptr; }
}

static bool TryOpenIesSharedMemory()
{
    if (g_iesShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HI_IPC_PREFIX);
    g_iesShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_iesShmHandle == nullptr)
        return false;

    g_iesShmView = reinterpret_cast<const HSIesDataV1 *>(
        MapViewOfFile(g_iesShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSIesDataV1)));

    if (g_iesShmView == nullptr)
    {
        CloseHandle(g_iesShmHandle);
        g_iesShmHandle = nullptr;
        return false;
    }
    return true;
}

static void CloseIesSharedMemory()
{
    if (g_iesShmView != nullptr) { UnmapViewOfFile(g_iesShmView); g_iesShmView = nullptr; }
    if (g_iesShmHandle != nullptr) { CloseHandle(g_iesShmHandle); g_iesShmHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static bool TryOpenColorSharedMemory()
{
    if (g_cShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HC_IPC_PREFIX);
    g_cShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_cShmHandle == nullptr)
        return false;

    g_cShmView = static_cast<const HCBridgeDataV1 *>(
        MapViewOfFile(g_cShmHandle, FILE_MAP_READ, 0, 0, sizeof(HCBridgeDataV1)));

    if (g_cShmView == nullptr)
    {
        CloseHandle(g_cShmHandle);
        g_cShmHandle = nullptr;
        return false;
    }

    g_cCurveDirty = true;
    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge: Connected to Channel 2 (LumiaColor IPC v6).");
    return true;
}

static void CloseColorSharedMemory()
{
    if (g_cShmView != nullptr) { UnmapViewOfFile(g_cShmView); g_cShmView = nullptr; }
    if (g_cShmHandle != nullptr) { CloseHandle(g_cShmHandle); g_cShmHandle = nullptr; }
}

static bool TryOpenColorStatusMemory()
{
    if (g_cStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HC_STATUS_PREFIX);
    g_cStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HCBridgeStatusV1), mapName);
    if (g_cStatusHandle == nullptr)
        return false;

    g_cStatusView = static_cast<HCBridgeStatusV1 *>(
        MapViewOfFile(g_cStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HCBridgeStatusV1)));

    if (g_cStatusView == nullptr)
    {
        CloseHandle(g_cStatusHandle);
        g_cStatusHandle = nullptr;
        return false;
    }

    std::memset(g_cStatusView, 0, sizeof(HCBridgeStatusV1));
    return true;
}

static void CloseColorStatusMemory()
{
    if (g_cStatusView != nullptr)
    {
        std::memset(g_cStatusView, 0, sizeof(HCBridgeStatusV1));
        UnmapViewOfFile(g_cStatusView);
        g_cStatusView = nullptr;
    }
    if (g_cStatusHandle != nullptr) { CloseHandle(g_cStatusHandle); g_cStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 3 (OPTICS DOF)
// ============================================================================
static bool TryOpenOpticsSharedMemory()
{
    if (g_oShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HO_IPC_PREFIX);
    g_oShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_oShmHandle == nullptr)
        return false;

    g_oShmView = static_cast<const HOBridgeDataV1 *>(
        MapViewOfFile(g_oShmHandle, FILE_MAP_READ, 0, 0, sizeof(HOBridgeDataV1)));

    if (g_oShmView == nullptr)
    {
        CloseHandle(g_oShmHandle);
        g_oShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge v1.2.0: Connected to Channel 3 (LumiaOptics DoF IPC v2).");
    return true;
}

static void CloseOpticsSharedMemory()
{
    if (g_oShmView != nullptr) { UnmapViewOfFile(g_oShmView); g_oShmView = nullptr; }
    if (g_oShmHandle != nullptr) { CloseHandle(g_oShmHandle); g_oShmHandle = nullptr; }
}

static bool TryOpenOpticsStatusMemory()
{
    if (g_oStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HO_STATUS_PREFIX);
    g_oStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HOBridgeStatusV1), mapName);
    if (g_oStatusHandle == nullptr)
        return false;

    g_oStatusView = static_cast<HOBridgeStatusV1 *>(
        MapViewOfFile(g_oStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HOBridgeStatusV1)));

    if (g_oStatusView == nullptr)
    {
        CloseHandle(g_oStatusHandle);
        g_oStatusHandle = nullptr;
        return false;
    }

    std::memset(g_oStatusView, 0, sizeof(HOBridgeStatusV1));
    return true;
}

static void CloseOpticsStatusMemory()
{
    if (g_oStatusView != nullptr)
    {
        std::memset(g_oStatusView, 0, sizeof(HOBridgeStatusV1));
        UnmapViewOfFile(g_oStatusView);
        g_oStatusView = nullptr;
    }
    if (g_oStatusHandle != nullptr) { CloseHandle(g_oStatusHandle); g_oStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static bool TryOpenSsgiSharedMemory()
{
    if (g_gShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HG_IPC_PREFIX);
    g_gShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_gShmHandle == nullptr)
        return false;

    g_gShmView = static_cast<const HGBridgeDataV1 *>(
        MapViewOfFile(g_gShmHandle, FILE_MAP_READ, 0, 0, sizeof(HGBridgeDataV1)));

    if (g_gShmView == nullptr)
    {
        CloseHandle(g_gShmHandle);
        g_gShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge v1.2.0: Connected to Channel 4 (LumiaSSGI IPC v2).");
    return true;
}

static void CloseSsgiSharedMemory()
{
    if (g_gShmView != nullptr) { UnmapViewOfFile(g_gShmView); g_gShmView = nullptr; }
    if (g_gShmHandle != nullptr) { CloseHandle(g_gShmHandle); g_gShmHandle = nullptr; }
}

static bool TryOpenSsgiStatusMemory()
{
    if (g_gStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HG_STATUS_PREFIX);
    g_gStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HGBridgeStatusV1), mapName);
    if (g_gStatusHandle == nullptr)
        return false;

    g_gStatusView = static_cast<HGBridgeStatusV1 *>(
        MapViewOfFile(g_gStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HGBridgeStatusV1)));

    if (g_gStatusView == nullptr)
    {
        CloseHandle(g_gStatusHandle);
        g_gStatusHandle = nullptr;
        return false;
    }

    std::memset(g_gStatusView, 0, sizeof(HGBridgeStatusV1));
    return true;
}

static void CloseSsgiStatusMemory()
{
    if (g_gStatusView != nullptr)
    {
        std::memset(g_gStatusView, 0, sizeof(HGBridgeStatusV1));
        UnmapViewOfFile(g_gStatusView);
        g_gStatusView = nullptr;
    }
    if (g_gStatusHandle != nullptr) { CloseHandle(g_gStatusHandle); g_gStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 5 (GODRAYS)
// ============================================================================
static bool TryOpenGodRaysSharedMemory()
{
    if (g_rShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HGR_IPC_PREFIX);
    g_rShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_rShmHandle == nullptr)
        return false;

    g_rShmView = static_cast<const HGRBridgeDataV1 *>(
        MapViewOfFile(g_rShmHandle, FILE_MAP_READ, 0, 0, sizeof(HGRBridgeDataV1)));

    if (g_rShmView == nullptr)
    {
        CloseHandle(g_rShmHandle);
        g_rShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge: Connected to Channel 5 (LumiaGodRays & Mist IPC v2).");
    return true;
}

static void CloseGodRaysSharedMemory()
{
    if (g_rShmView != nullptr) { UnmapViewOfFile(g_rShmView); g_rShmView = nullptr; }
    if (g_rShmHandle != nullptr) { CloseHandle(g_rShmHandle); g_rShmHandle = nullptr; }
}

static bool TryOpenGodRaysStatusMemory()
{
    if (g_rStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HGR_STATUS_PREFIX);
    g_rStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HGRBridgeStatusV1), mapName);
    if (g_rStatusHandle == nullptr)
        return false;

    g_rStatusView = static_cast<HGRBridgeStatusV1 *>(
        MapViewOfFile(g_rStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HGRBridgeStatusV1)));

    if (g_rStatusView == nullptr)
    {
        CloseHandle(g_rStatusHandle);
        g_rStatusHandle = nullptr;
        return false;
    }

    std::memset(g_rStatusView, 0, sizeof(HGRBridgeStatusV1));
    return true;
}

static void CloseGodRaysStatusMemory()
{
    if (g_rStatusView != nullptr)
    {
        std::memset(g_rStatusView, 0, sizeof(HGRBridgeStatusV1));
        UnmapViewOfFile(g_rStatusView);
        g_rStatusView = nullptr;
    }
    if (g_rStatusHandle != nullptr) { CloseHandle(g_rStatusHandle); g_rStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 6 (VERTICAL PREVIEWER)
// ============================================================================
static bool TryOpenVertPrevSharedMemory()
{
    if (g_vShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HVP_IPC_PREFIX);
    g_vShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_vShmHandle == nullptr)
        return false;

    g_vShmView = static_cast<const HVPBridgeDataV1 *>(
        MapViewOfFile(g_vShmHandle, FILE_MAP_READ, 0, 0, sizeof(HVPBridgeDataV1)));

    if (g_vShmView == nullptr)
    {
        CloseHandle(g_vShmHandle);
        g_vShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge v1.3.3: Connected to Channel 6 (LumiaVertPrev IPC v1).");
    return true;
}

static void CloseVertPrevSharedMemory()
{
    if (g_vShmView != nullptr) { UnmapViewOfFile(g_vShmView); g_vShmView = nullptr; }
    if (g_vShmHandle != nullptr) { CloseHandle(g_vShmHandle); g_vShmHandle = nullptr; }
}

static bool TryOpenVertPrevStatusMemory()
{
    if (g_vStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HVP_STATUS_PREFIX);
    g_vStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HVPBridgeStatusV1), mapName);
    if (g_vStatusHandle == nullptr)
        return false;

    g_vStatusView = static_cast<HVPBridgeStatusV1 *>(
        MapViewOfFile(g_vStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HVPBridgeStatusV1)));

    if (g_vStatusView == nullptr)
    {
        CloseHandle(g_vStatusHandle);
        g_vStatusHandle = nullptr;
        return false;
    }

    std::memset(g_vStatusView, 0, sizeof(HVPBridgeStatusV1));
    return true;
}

static void CloseVertPrevStatusMemory()
{
    if (g_vStatusView != nullptr)
    {
        std::memset(g_vStatusView, 0, sizeof(HVPBridgeStatusV1));
        UnmapViewOfFile(g_vStatusView);
        g_vStatusView = nullptr;
    }
    if (g_vStatusHandle != nullptr) { CloseHandle(g_vStatusHandle); g_vStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 7 (STAGE DEPTH)
// ============================================================================
static bool TryOpenStageDepthSharedMemory()
{
    if (g_sdShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HSD_IPC_PREFIX);
    g_sdShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_sdShmHandle == nullptr)
        return false;

    g_sdShmView = static_cast<const HSDBridgeDataV1 *>(
        MapViewOfFile(g_sdShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSDBridgeDataV1)));

    if (g_sdShmView == nullptr)
    {
        CloseHandle(g_sdShmHandle);
        g_sdShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge: Connected to Channel 7 (LumiaStageDepth IPC v2).");
    return true;
}

static void CloseStageDepthSharedMemory()
{
    if (g_sdShmView != nullptr) { UnmapViewOfFile(g_sdShmView); g_sdShmView = nullptr; }
    if (g_sdShmHandle != nullptr) { CloseHandle(g_sdShmHandle); g_sdShmHandle = nullptr; }
}

static bool TryOpenStageDepthStatusMemory()
{
    if (g_sdStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HSD_STATUS_PREFIX);
    g_sdStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HSDBridgeStatusV1), mapName);
    if (g_sdStatusHandle == nullptr)
        return false;

    g_sdStatusView = static_cast<HSDBridgeStatusV1 *>(
        MapViewOfFile(g_sdStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HSDBridgeStatusV1)));

    if (g_sdStatusView == nullptr)
    {
        CloseHandle(g_sdStatusHandle);
        g_sdStatusHandle = nullptr;
        return false;
    }

    std::memset(g_sdStatusView, 0, sizeof(HSDBridgeStatusV1));
    return true;
}

static void CloseStageDepthStatusMemory()
{
    if (g_sdStatusView != nullptr)
    {
        std::memset(g_sdStatusView, 0, sizeof(HSDBridgeStatusV1));
        UnmapViewOfFile(g_sdStatusView);
        g_sdStatusView = nullptr;
    }
    if (g_sdStatusHandle != nullptr) { CloseHandle(g_sdStatusHandle); g_sdStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 9 (3D PARTICLES)
// ============================================================================
static bool TryOpenParticlesSharedMemory()
{
    if (g_pShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HPB_IPC_PREFIX);
    g_pShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_pShmHandle == nullptr)
        return false;

    g_pShmView = static_cast<const HPBBridgeDataV1 *>(
        MapViewOfFile(g_pShmHandle, FILE_MAP_READ, 0, 0, sizeof(HPBBridgeDataV1)));

    if (g_pShmView == nullptr)
    {
        CloseHandle(g_pShmHandle);
        g_pShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "LumiaUnifiedBridge: Connected to Channel 9 (LumiaParticles IPC v1).");
    return true;
}

static void CloseParticlesSharedMemory()
{
    if (g_pShmView != nullptr) { UnmapViewOfFile(g_pShmView); g_pShmView = nullptr; }
    if (g_pShmHandle != nullptr) { CloseHandle(g_pShmHandle); g_pShmHandle = nullptr; }
}

static bool TryOpenParticlesStatusMemory()
{
    if (g_pStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HPB_STATUS_PREFIX);
    g_pStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HPBBridgeStatusV1), mapName);
    if (g_pStatusHandle == nullptr)
        return false;

    g_pStatusView = static_cast<HPBBridgeStatusV1 *>(
        MapViewOfFile(g_pStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HPBBridgeStatusV1)));

    if (g_pStatusView == nullptr)
    {
        CloseHandle(g_pStatusHandle);
        g_pStatusHandle = nullptr;
        return false;
    }

    std::memset(g_pStatusView, 0, sizeof(HPBBridgeStatusV1));
    return true;
}

static void CloseParticlesStatusMemory()
{
    if (g_pStatusView != nullptr)
    {
        std::memset(g_pStatusView, 0, sizeof(HPBBridgeStatusV1));
        UnmapViewOfFile(g_pStatusView);
        g_pStatusView = nullptr;
    }
    if (g_pStatusHandle != nullptr) { CloseHandle(g_pStatusHandle); g_pStatusHandle = nullptr; }
}

