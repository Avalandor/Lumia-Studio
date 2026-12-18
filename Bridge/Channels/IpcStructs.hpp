#pragma once

// ============================================================================
//  CHANNEL 1 — LUMIA STUDIO LIGHT (IPC v6 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HS_IPC_MAGIC      = 0x48534C36u; // 'HSL6'
static constexpr uint32_t HS_IPC_VERSION    = 6u;
static constexpr int      HS_MAX_LIGHTS     = 20;
static constexpr const wchar_t *HS_IPC_PREFIX = L"Local\\LumiaStudioIPC_v6";

static constexpr uint32_t HS_STATUS_MAGIC   = 0x48535332u; // 'HSS2'
static constexpr uint32_t HS_STATUS_VERSION = 2u;
static constexpr const wchar_t *HS_STATUS_PREFIX = L"Local\\LumiaStudioStatus_v2";

// Companion IES Photometric LUT Channel (4 simultaneous 32-sample polar curves = 32 float4)
static constexpr uint32_t HI_IPC_MAGIC      = 0x48494532u; // 'HIE2'
static constexpr uint32_t HI_IPC_VERSION    = 2u;
static constexpr int      HI_MAX_SLOTS      = 4;
static constexpr int      HI_SAMPLES        = 32;
static constexpr const wchar_t *HI_IPC_PREFIX = L"Local\\LumiaIesIPC_v2";

// ============================================================================
//  CHANNEL 2 — LUMIA COLOR STUDIO (IPC v6 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HC_IPC_MAGIC       = 0x48434C36u; // 'HCL6'
static constexpr uint32_t HC_IPC_VERSION     = 6u;
static constexpr int      HC_CALIB_BANDS     = 6;
static constexpr int      HC_CURVE_SAMPLES   = 65;
static constexpr const wchar_t *HC_IPC_PREFIX  = L"Local\\LumiaColorIPC_v6";

static constexpr uint32_t HC_STATUS_MAGIC    = 0x48435332u; // 'HCS2'
static constexpr uint32_t HC_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HC_STATUS_PREFIX = L"Local\\LumiaColorStatus_v2";

// ============================================================================
//  CHANNEL 3 — LUMIA OPTICS DOF (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HO_IPC_MAGIC       = 0x484F4432u; // 'HOD2'
static constexpr uint32_t HO_IPC_VERSION     = 2u;
static constexpr const wchar_t *HO_IPC_PREFIX  = L"Local\\LumiaOpticsIPC_v2";

static constexpr uint32_t HO_STATUS_MAGIC    = 0x484F5332u; // 'HOS2'
static constexpr uint32_t HO_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HO_STATUS_PREFIX = L"Local\\LumiaOpticsStatus_v2";

// ============================================================================
//  CHANNEL 4 — LUMIA SSGI STUDIO (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HG_IPC_MAGIC       = 0x48534732u; // 'HSG2'
static constexpr uint32_t HG_IPC_VERSION     = 2u;
static constexpr const wchar_t *HG_IPC_PREFIX  = L"Local\\LumiaSsgiIPC_v2";

static constexpr uint32_t HG_STATUS_MAGIC    = 0x48475332u; // 'HGS2'
static constexpr uint32_t HG_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HG_STATUS_PREFIX = L"Local\\LumiaSsgiStatus_v2";

// ============================================================================
//  CHANNEL 5 — LUMIA GODRAYS & ATMOSPHERIC MIST (IPC v2 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HGR_IPC_MAGIC       = 0x48475232u; // 'HGR2'
static constexpr uint32_t HGR_IPC_VERSION     = 2u;
static constexpr const wchar_t *HGR_IPC_PREFIX    = L"Local\\LumiaGodRaysIPC_v2";

static constexpr uint32_t HGR_STATUS_MAGIC    = 0x48525331u; // 'HRS1'
static constexpr uint32_t HGR_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HGR_STATUS_PREFIX = L"Local\\LumiaGodRaysStatus_v1";

// ============================================================================
//  CHANNEL 6 — LUMIA VERTICAL PREVIEWER (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HVP_IPC_MAGIC       = 0x48565031u; // 'HVP1'
static constexpr uint32_t HVP_IPC_VERSION     = 1u;
static constexpr const wchar_t *HVP_IPC_PREFIX    = L"Local\\LumiaVertPrevIPC_v1";

static constexpr uint32_t HVP_STATUS_MAGIC    = 0x48565331u; // 'HVS1'
static constexpr uint32_t HVP_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HVP_STATUS_PREFIX = L"Local\\LumiaVertPrevStatus_v1";

// ============================================================================
//  CHANNEL 7 — LUMIA STAGE DEPTH (IPC v2 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HSD_IPC_MAGIC       = 0x48534432u; // 'HSD2'
static constexpr uint32_t HSD_IPC_VERSION     = 2u;
static constexpr const wchar_t *HSD_IPC_PREFIX    = L"Local\\LumiaStageDepthIPC_v2";

static constexpr uint32_t HSD_STATUS_MAGIC    = 0x48535331u; // 'HSS1'
static constexpr uint32_t HSD_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HSD_STATUS_PREFIX = L"Local\\LumiaStageDepthStatus_v1";

// ============================================================================
//  CHANNEL 9 — LUMIA 3D PARTICLES (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HPB_IPC_MAGIC       = 0x48504231u; // 'HPB1'
static constexpr uint32_t HPB_IPC_VERSION     = 1u;
static constexpr const wchar_t *HPB_IPC_PREFIX    = L"Local\\LumiaParticlesIPC_v1";

static constexpr uint32_t HPB_STATUS_MAGIC    = 0x48505331u; // 'HPS1'
static constexpr uint32_t HPB_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HPB_STATUS_PREFIX = L"Local\\LumiaParticlesStatus_v1";

#pragma pack(push, 4)

// --- Channel 1 Structs (100% Unchanged for Backward Compatibility) ---
struct HSBridgeLightV4
{
    int32_t enabled;
    int32_t type;          // 0=Softbox, 1=Spotlight, 2=Point, 3=Directional
    int32_t gobo;          // 0=None, 1=Blinds, 2=Slats, 3=Ring
    int32_t castShadow;

    float viewPos[3];
    float intensity;

    float viewTarget[3];
    float size;

    float color[3];
    float kelvin;

    float range;
    float spotAngle;
    float spotSoftness;
    float visibleGlow;     // Visible 3D neon emission intensity (0 = invisible studio light)

    float shadowStrength;
    float shadowSoftness;
    float wrapSoftness;
    float extraParam;      // Ring tube thickness OR Spline cylindrical bend roll angle (radians)
};

struct HSBridgeDataV4
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t active;           // 0 = Inactive/Passthrough, 1 = Active (GPose), 2 = Standby Passthrough

    float fovDegrees;
    float depthScale;
    float sceneDimming;
    float backdropDimming;

    float backdropStart;
    float backdropRange;
    float anchorDepth;
    float stateHash;

    float showShaderGizmos;
    float masterExposureEV;
    int32_t selectedLightIdx;
    int32_t lightCount;

    float specularStrength;
    float surfaceRoughness;
    float wrapDiffuse;
    float backlightOcclusion;

    float skinSSSStrength;
    float skinSSSColor[3];

    float highlightRolloff;
    float normalSmoothRadius;
    float normalEdgePreserve;
    uint32_t requestEnableSeq;

    int32_t enableProgressiveShadows;
    int32_t maxAccumFrames;
    int32_t shadowSteps;
    int32_t debugView;

    float penumbraScale;
    float shadowMaxDistance;
    float shadowThickness;
    float shadowBias;

    float shadowStrength;
    float shadowBlurRadius;
    float skyCutoff;
    float splitPosition;

    HSBridgeLightV4 lights[HS_MAX_LIGHTS];
};

static_assert(sizeof(HSBridgeLightV4) == 96, "HSBridgeLightV4 size mismatch");
static_assert(sizeof(HSBridgeDataV4) == 160 + HS_MAX_LIGHTS * 96, "HSBridgeDataV4 size mismatch");

struct HSBridgeStatusV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

struct HSIesDataV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t activeMask;
    float    lut[HI_MAX_SLOTS][HI_SAMPLES]; // 4 slots x 32 polar samples (0..180 deg)
};

static_assert(sizeof(HSIesDataV1) == 16 + 4 * 32 * 4, "HSIesDataV1 size mismatch");

// --- Channel 2 Structs (LumiaColor IPC v1) ---
struct HCBridgeDataV1
{
    // Header & Control (32 bytes)
    uint32_t magic;             // 'HCL1'
    uint32_t version;           // 1
    uint32_t sequence;          // Heartbeat incremented each frame
    uint32_t active;            // 0 = Disabled/Passthrough, 1 = Active Grading

    uint32_t curveSequence;     // Increments only when CurveLUT changes
    uint32_t requestEnableSeq;  // 1-click Enable ReShade + Lumia_ColorStudio
    float    masterStrength;    // 0..1
    float    _pad0;

    // Diagnostics & Mode Flags (32 bytes)
    int32_t  splitMode;         // 0=Off, 1=Vertical, 2=Horizontal, 3=Diagonal
    int32_t  showClipping;      // 0/1
    int32_t  curveMode;         // 0=Master Only, 1=RGB Only, 2=Master+RGB
    int32_t  masterBlendMode;   // 0=Normal RGB, 1=sRGB Luma, 2=Oklab Perceptual L

    float    splitPos;          // 0..1
    float    clipShadow;        // e.g. 0.005
    float    clipHighlight;     // e.g. 0.005
    int32_t  enableDither;      // 0/1

    // Stage 1 — Data-Driven Universal Camera ISP Engine (240 bytes)
    float    camMat0[4];        // r0, r1, r2, profileStrength
    float    camMat1[4];        // g0, g1, g2, skinProtect
    float    camMat2[4];        // b0, b1, b2, colorDensity (Helmholtz-Kohlrausch)
    float    camTone[4];        // kneeStart, rollOffStrength, highlightDesat, shadowToe
    float    camBW[4];          // bwStrength, bwMixR, bwMixG, bwMixB
    float    camOptics[4];      // microContrast, vignetteStrength, vignetteRadius, halationStrength
    float    camHal0[4];        // halationThreshold, halationRadius, halationTintR, halationTintG
    float    camHal1[4];        // shadowTintR, shadowTintG, shadowTintB, halationTintB
    float    camTint[4];        // highlightTintR, highlightTintG, highlightTintB, camSatScale
    float    camCalib[HC_CALIB_BANDS][4]; // 6 bands: (hueShift, satScale, density/luma, 0)

    // Stage 2 — Primary Grading & Clarity (48 bytes)
    float    prim0[4];          // temp, tint, exposure, contrast
    float    prim1[4];          // contrastPivot, highlights, shadows, whites
    float    prim2[4];          // blacks, clarity, clarityRadius, clarityEdgeProtect

    // Stage 3 & 4 — 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light (176 bytes)
    float    wheelLift[4];      // r, g, b, wheelsStrength
    float    wheelGamma[4];     // r, g, b, vibrance
    float    wheelGain[4];      // r, g, b, saturation

    int32_t  enableUserHSL;     // 0/1
    int32_t  tonemapMode;       // 0=None, 1=AgX, 2=ACES, 3=Neutral, 4=SoftPrint
    float    tonemapBlend;      // 0..1
    float    softLightOpacity;  // 0..1

    float    softLightCfg[4];   // shadowProtect, highlightProtect, chromaControl, 0
    float    userHSL[HC_CALIB_BANDS][4]; // 6 bands: (hue, sat, lum, 0)

    // Stage 5 — Baked Freehand Spline Curve LUT (1,040 bytes)
    float    curveLUT[HC_CURVE_SAMPLES][4]; // (R, G, B, Master)

    // Stage 6 — Solaris-Class 6-Mip HDR Bloom & Spectral Chromatic Aberration (64 bytes)
    float    bloom0[4];         // intensity, threshold, exposure, radius
    float    bloom1[4];         // saturation, softKnee, blendMode (0=FilmicHDR,1=DreamyScreen), showBloomOnly
    float    bloom2[4];         // tintR, tintG, tintB, hdrBoost
    float    ca0[4];            // strength (-1..1), mode (0=RadialPrism,1=Anamorphic,2=ClassicRGB), edgeFalloff, fringeSat

    // Stage 7 — Organic Film Grain (16 bytes)
    float    grain0[4];         // amount (0..1), size (0.5..3), colorChroma (0..1), highlightProtect (+10 if 24fps animated)

    // Stage 8 — Cinematic Optical Finish: Black Pro-Mist & Anamorphic Streak (32 bytes)
    float    optFinish0[4];     // proMistStrength, proMistSpread, streakStrength, streakLength
    float    optFinish1[4];     // streakThreshold, streakTintR, streakTintG, streakTintB

    // Stage 9 — Procedural Analog Light Leaks & Crystal Prism (16 bytes)
    float    leak0[4];          // intensity, style (0..3), angleDeg (0..360), spread (0.15..1)
};

static_assert(sizeof(HCBridgeDataV1) == 1696, "HCBridgeDataV1 size mismatch");

struct HCBridgeStatusV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;    // 0 = Global Off, 1 = On
    uint32_t bridgeVersion;     // 10400 (v1.4.0)
    uint32_t hasUniforms;       // 0 = HCB_Active not found, 1 = found
    uint32_t pad;
};

// --- Channel 3 Structs (LumiaOptics DoF IPC v1) ---
struct HOBridgeDataV1
{
    uint32_t magic;             // 'HOD1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Passthrough, 1 = Active DoF
    uint32_t requestEnableSeq;  // 1-Click Enable Lumia_OpticsDOF
    uint32_t _pad0;

    float    lens0[4];          // focalLength, fNumber, sensorWidth, farMeters
    float    lens1[4];          // blurScale, maxBlur, focusDistance, focusSpeed
    float    focus0[4];         // focusPointX, focusPointY, autoFocusRadius, 0
    int32_t  focusInt[4];       // autoFocus, autoFocusMode, debugMode, samples
    float    bokeh0[4];         // bladeRotDeg, bladeCurvature, anamorphicRatio, highlightBoost
    float    bokeh1[4];         // highlightThreshold, edgeBright, catEye, chromAb
    int32_t  bokehInt[4];       // blades, useJitter, enablePostFilter, 0
};

struct HOBridgeStatusV1
{
    uint32_t magic;             // 'HOS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 4 Structs (Live-FOV & Motion-Aware SSGI Studio) ---
struct HGBridgeDataV1
{
    uint32_t magic;             // 'HSG1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Passthrough, 1 = Active
    uint32_t requestEnableSeq;
    uint32_t pad0;

    float    gi0[4];            // giIntensity, giSaturation, skyBounceIntensity, emissiveBoost
    float    gi1[4];            // highlightClamp, aoIntensity, aoPower, multiBounceAOStrength
    float    ray0[4];           // rayRadius, aoRadius, maxScreenRadius, thickness
    float    ray1[4];           // normalBias, liveFovDeg, cameraMotionDelta, splitPosition
    float    denoise0[4];       // temporalStrength, antiGhosting, denoiseRadius, edgeSharpness
    float    fade0[4];          // highlightProtection, fadeOutStart, fadeOutEnd, 0
    int32_t  modesInt[4];       // sliceCount, stepsPerDirection, enableTemporal, debugView
};

struct HGBridgeStatusV1
{
    uint32_t magic;             // 'HGS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 5 Structs (Lumia GodRays & Atmospheric Mist IPC v2) ---
struct HGRBridgeDataV1
{
    uint32_t magic;             // 'HGR2'
    uint32_t version;           // 2
    uint32_t sequence;
    uint32_t active;            // 0 = Standalone, 1 = Bridge Active, 2 = Bridge Standby/OFF
    uint32_t requestEnableSeq;  // 1-Click Enable Lumia_GodRays
    uint32_t requestReloadSeq;  // 1-Click Reload ReShade/GShade Effects (v1.3.1+)

    float    source0[4];        // lightPosX, lightPosY, sourceRadius, falloff
    float    ray0[4];           // density, decay, weight, intensity
    float    color0[4];         // rayTintR, rayTintG, rayTintB, coreGradient
    float    thresh0[4];        // threshold, softness, skyDepth, depthSoftness
    float    depth0[4];         // fgOcclusion, occlusionRange, bilateralSharpness, lightDepth
    int32_t  flagsInt[4];       // samples, debugView, flagsBitmask, sunScatter_1000
    float    mist0[4];          // density, startMeters, rangeMeters, heightFade
    float    mist1[4];          // tintR, tintG, tintB, skyProtect
};

struct HGRBridgeStatusV1
{
    uint32_t magic;             // 'HRS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t reloadCompletedCount; // Increments inside OnReloadedEffects (v1.3.1+)
};

// --- Channel 6 Structs (Lumia Vertical Previewer IPC v1) ---
struct HVPBridgeDataV1
{
    uint32_t magic;             // 'HVP1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Off/Passthrough, 1 = Active
    uint32_t requestEnableSeq;  // 1-Click Auto-Enable Lumia_VerticalPreview
    uint32_t pad0;

    float    params0[4];        // targetAspect, offsetX, sideDimOpacity, borderOpacity
    float    params1[4];        // guideOpacity, previewScale, 0, 0
    int32_t  modesInt[4];       // rotMode (0=Crop,1=+90CW,2=-90CCW), guideMode, guideScope, 0
};

struct HVPBridgeStatusV1
{
    uint32_t magic;             // 'HVS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 7 Structs (Lumia Stage Depth IPC v2) ---
struct HSDBridgeDataV1
{
    uint32_t magic;             // 'HSD2'
    uint32_t version;           // 2
    uint32_t sequence;
    uint32_t active;            // 0 = Off/Passthrough, 1 = Active
    uint32_t requestEnableSeq;  // 1-Click Auto-Enable Lumia_StageDepth
    uint32_t imageSeq;          // Increments whenever imagePathW changes

    float    depth0[4];         // depthPlane, feather, opacity, exposure
    float    transform0[4];     // scale, offsetX, offsetY, rotRad
    float    color0[4];         // solidR, solidG, solidB, gradientStrength
    float    color1[4];         // reserved, blurRadius, vignette, reserved
    float    wrap0[4];          // lightWrapStrength, lightWrapRadius, bokehHighlight, showWrapPreview
    int32_t  modesInt[4];       // backdropMode, fitMode, blendMode, flags (bit0=invert, bit1=debugMask)
    wchar_t  imagePathW[260];   // Null-terminated UTF-16 path to PNG/JPG/BMP
};

struct HSDBridgeStatusV1
{
    uint32_t magic;             // 'HSS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t texWidth;
    uint32_t texHeight;
    uint32_t loadedImageSeq;
};

// --- Channel 9 Structs (Lumia 3D Particles IPC v1) ---
struct HPBBridgeDataV1
{
    uint32_t magic;             // 'HPB1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Off/Passthrough, 1 = Active
    uint32_t requestEnableSeq;  // 1-Click Auto-Enable Lumia_Particles
    uint32_t imageSeq;          // Increments whenever imagePathW changes

    float    params0[4];        // density, size, speed, windX
    float    params1[4];        // opacity, glow, timeSec, seedOffset
    float    depth0[4];         // depthNear, depthFar, depthSoftness, fgBokeh
    float    color0[4];         // tintR, tintG, tintB, colorVariation
    float    optics0[4];        // focusDepth [0..1], dofCocScale [0..3], bgBokeh [0..1], reserved
    int32_t  modesInt[4];       // particleType (0..5), flags (bit0=Additive, bit1=DepthOcclude, bit2=UsePngSprite, bit3=SyncDof), rotMode (0,1,2), 0
    wchar_t  imagePathW[260];   // Null-terminated UTF-16 path to transparent PNG sprite
};

struct HPBBridgeStatusV1
{
    uint32_t magic;             // 'HPS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

#pragma pack(pop)

static_assert(sizeof(HSBridgeStatusV1) == 32, "HSBridgeStatusV1 size mismatch");
static_assert(sizeof(HCBridgeStatusV1) == 32, "HCBridgeStatusV1 size mismatch");
static_assert(sizeof(HVPBridgeDataV1) == 72, "HVPBridgeDataV1 size mismatch");
static_assert(sizeof(HVPBridgeStatusV1) == 32, "HVPBridgeStatusV1 size mismatch");

static_assert(sizeof(HSDBridgeDataV1) == 640, "HSDBridgeDataV1 size mismatch");
static_assert(sizeof(HSDBridgeStatusV1) == 40, "HSDBridgeStatusV1 size mismatch");
static_assert(sizeof(HPBBridgeDataV1) == 640, "HPBBridgeDataV1 size mismatch");
static_assert(sizeof(HPBBridgeStatusV1) == 32, "HPBBridgeStatusV1 size mismatch");

static_assert(sizeof(HOBridgeDataV1) == 136, "HOBridgeDataV1 size mismatch");
static_assert(sizeof(HOBridgeStatusV1) == 32, "HOBridgeStatusV1 size mismatch");
static_assert(sizeof(HGBridgeDataV1) == 136, "HGBridgeDataV1 size mismatch");
static_assert(sizeof(HGBridgeStatusV1) == 32, "HGBridgeStatusV1 size mismatch");
static_assert(sizeof(HGRBridgeDataV1) == 152, "HGRBridgeDataV1 size mismatch");
static_assert(sizeof(HGRBridgeStatusV1) == 32, "HGRBridgeStatusV1 size mismatch");

