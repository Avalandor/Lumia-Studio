#pragma once

// ============================================================================
//  UNIFORM RESOLUTION (Scoped explicitly to Lumia_*.fx to prevent collisions)
// ============================================================================
static effect_uniform_variable FindEffectUniform(effect_runtime *runtime, const char *effectName, const char *varName)
{
    effect_uniform_variable v = runtime->find_uniform_variable(effectName, varName);
    if (v.handle == 0)
        v = runtime->find_uniform_variable(nullptr, varName);
    return v;
}

static void ResolveStudioUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_StudioLight.fx";
    constexpr const char *FX      = nullptr;

    g_u.technique = runtime->find_technique(FX_NAME, "Lumia_StudioLight");
    if (g_u.technique.handle == 0)
        g_u.technique = runtime->find_technique(FX, "Lumia_StudioLight");
    if (g_u.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_u.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Lumia_StudioLight") != nullptr)
                g_u.technique = tech;
        });
    }

    g_u.active           = FindEffectUniform(runtime, FX_NAME, "HSB_Active");
    g_u.fov              = FindEffectUniform(runtime, FX_NAME, "HSB_FOV");
    g_u.depthScale       = FindEffectUniform(runtime, FX_NAME, "HSB_DepthScale");
    g_u.sceneDimming     = FindEffectUniform(runtime, FX_NAME, "HSB_SceneDimming");
    g_u.backdropDimming  = FindEffectUniform(runtime, FX_NAME, "HSB_BackdropDimming");
    g_u.backdropStart    = FindEffectUniform(runtime, FX_NAME, "HSB_BackdropStart");
    g_u.backdropRange    = FindEffectUniform(runtime, FX_NAME, "HSB_BackdropRange");
    g_u.anchorDepth      = FindEffectUniform(runtime, FX_NAME, "HSB_AnchorDepth");
    g_u.stateHash        = FindEffectUniform(runtime, FX_NAME, "HSB_StateHash");
    g_u.showGizmos       = FindEffectUniform(runtime, FX_NAME, "HSB_ShowGizmos");
    g_u.masterExposureEV = FindEffectUniform(runtime, FX_NAME, "HSB_MasterExposureEV");
    g_u.selectedLightIdx = FindEffectUniform(runtime, FX_NAME, "HSB_SelectedLight");
    g_u.lightCount       = FindEffectUniform(runtime, FX_NAME, "HSB_LightCount");

    g_u.mat0             = FindEffectUniform(runtime, FX_NAME, "HSB_Mat0");
    g_u.mat1             = FindEffectUniform(runtime, FX_NAME, "HSB_Mat1");
    g_u.mat2             = FindEffectUniform(runtime, FX_NAME, "HSB_Mat2");
    g_u.shadInt          = FindEffectUniform(runtime, FX_NAME, "HSB_ShadInt");
    g_u.shad0            = FindEffectUniform(runtime, FX_NAME, "HSB_Shad0");
    g_u.shad1            = FindEffectUniform(runtime, FX_NAME, "HSB_Shad1");

    g_u.arrPosInt        = FindEffectUniform(runtime, FX_NAME, "HSB_PosInt");
    g_u.arrTgtSize       = FindEffectUniform(runtime, FX_NAME, "HSB_TgtSize");
    g_u.arrColKelv       = FindEffectUniform(runtime, FX_NAME, "HSB_ColKelv");
    g_u.arrParams        = FindEffectUniform(runtime, FX_NAME, "HSB_Params");
    g_u.arrShadCfg       = FindEffectUniform(runtime, FX_NAME, "HSB_ShadCfg");
    g_u.arrFlags         = FindEffectUniform(runtime, FX_NAME, "HSB_Flags");
    const uint64_t prevIesHandle = g_u.arrIesLut.handle;
    g_u.arrIesLut        = FindEffectUniform(runtime, FX_NAME, "HSB_IesLUT");
    g_u.hasGBuffer       = FindEffectUniform(runtime, FX_NAME, "HSB_HasGBuffer");
    g_u.camRight         = FindEffectUniform(runtime, FX_NAME, "HSB_CamRight");
    g_u.camUp            = FindEffectUniform(runtime, FX_NAME, "HSB_CamUp");
    g_u.camFwd           = FindEffectUniform(runtime, FX_NAME, "HSB_CamFwd");
    g_u.featureMask      = FindEffectUniform(runtime, FX_NAME, "HSB_FeatureMask");
    g_u.shadowBlurMaskA  = FindEffectUniform(runtime, FX_NAME, "HSB_ShadowBlurMaskA");
    g_u.shadowBlurMaskB  = FindEffectUniform(runtime, FX_NAME, "HSB_ShadowBlurMaskB");

    if (!g_u.resolved || g_u.arrIesLut.handle != prevIesHandle)
        g_iesLastSeq = 0; // Force fresh IES LUT upload only after reload / handle change
    g_u.resolved = true;
}

static void ResolveColorUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_ColorStudio.fx";
    constexpr const char *FX      = nullptr;

    g_cu.technique = runtime->find_technique(FX_NAME, "Lumia_ColorStudio");
    if (g_cu.technique.handle == 0)
        g_cu.technique = runtime->find_technique(FX, "Lumia_ColorStudio");
    if (g_cu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_cu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Lumia_ColorStudio") != nullptr)
                g_cu.technique = tech;
        });
    }

    g_cu.active         = FindEffectUniform(runtime, FX_NAME, "HCB_Active");
    g_cu.masterStrength = FindEffectUniform(runtime, FX_NAME, "HCB_MasterStrength");
    g_cu.modesInt       = FindEffectUniform(runtime, FX_NAME, "HCB_ModesInt");
    g_cu.diagFloat      = FindEffectUniform(runtime, FX_NAME, "HCB_DiagFloat");

    g_cu.camMat0        = FindEffectUniform(runtime, FX_NAME, "HCB_CamMat0");
    g_cu.camMat1        = FindEffectUniform(runtime, FX_NAME, "HCB_CamMat1");
    g_cu.camMat2        = FindEffectUniform(runtime, FX_NAME, "HCB_CamMat2");
    g_cu.camTone        = FindEffectUniform(runtime, FX_NAME, "HCB_CamTone");
    g_cu.camBW          = FindEffectUniform(runtime, FX_NAME, "HCB_CamBW");
    g_cu.camOptics      = FindEffectUniform(runtime, FX_NAME, "HCB_CamOptics");
    g_cu.camHal0        = FindEffectUniform(runtime, FX_NAME, "HCB_CamHal0");
    g_cu.camHal1        = FindEffectUniform(runtime, FX_NAME, "HCB_CamHal1");
    g_cu.camTint        = FindEffectUniform(runtime, FX_NAME, "HCB_CamTint");
    g_cu.camCalib       = FindEffectUniform(runtime, FX_NAME, "HCB_CamCalib");

    g_cu.prim0          = FindEffectUniform(runtime, FX_NAME, "HCB_Prim0");
    g_cu.prim1          = FindEffectUniform(runtime, FX_NAME, "HCB_Prim1");
    g_cu.prim2          = FindEffectUniform(runtime, FX_NAME, "HCB_Prim2");

    g_cu.wheelLift      = FindEffectUniform(runtime, FX_NAME, "HCB_WheelLift");
    g_cu.wheelGamma     = FindEffectUniform(runtime, FX_NAME, "HCB_WheelGamma");
    g_cu.wheelGain      = FindEffectUniform(runtime, FX_NAME, "HCB_WheelGain");

    g_cu.finishInt      = FindEffectUniform(runtime, FX_NAME, "HCB_FinishInt");
    g_cu.finish0        = FindEffectUniform(runtime, FX_NAME, "HCB_Finish0");
    g_cu.finish1        = FindEffectUniform(runtime, FX_NAME, "HCB_Finish1");
    g_cu.userHSL        = FindEffectUniform(runtime, FX_NAME, "HCB_UserHSL");
    const uint64_t prevCurveHandle = g_cu.curveLUT.handle;
    g_cu.curveLUT       = FindEffectUniform(runtime, FX_NAME, "HCB_CurveLUT");
    g_cu.hasHdrScene    = FindEffectUniform(runtime, FX_NAME, "HCB_HasHdrScene");
    g_cu.hdrInspector   = FindEffectUniform(runtime, FX_NAME, "HCB_HdrInspector");
    g_cu.hasGBuffer     = FindEffectUniform(runtime, FX_NAME, "HCB_HasGBuffer");
    g_cu.skin0          = FindEffectUniform(runtime, FX_NAME, "HCB_Skin0");
    g_cu.skinDebug      = FindEffectUniform(runtime, FX_NAME, "HCB_SkinDebug");
    g_cu.mask0          = FindEffectUniform(runtime, FX_NAME, "HCB_Mask0");
    g_cu.mask1          = FindEffectUniform(runtime, FX_NAME, "HCB_Mask1");
    g_cu.bloom0         = FindEffectUniform(runtime, FX_NAME, "HCB_Bloom0");
    g_cu.bloom1         = FindEffectUniform(runtime, FX_NAME, "HCB_Bloom1");
    g_cu.bloom2         = FindEffectUniform(runtime, FX_NAME, "HCB_Bloom2");
    g_cu.bloom3         = FindEffectUniform(runtime, FX_NAME, "HCB_Bloom3");
    g_cu.ca0            = FindEffectUniform(runtime, FX_NAME, "HCB_CA0");
    g_cu.grain0         = FindEffectUniform(runtime, FX_NAME, "HCB_Grain0");
    g_cu.optFinish0     = FindEffectUniform(runtime, FX_NAME, "HCB_OptFinish0");
    g_cu.optFinish1     = FindEffectUniform(runtime, FX_NAME, "HCB_OptFinish1");
    g_cu.leak0          = FindEffectUniform(runtime, FX_NAME, "HCB_Leak0");
    g_cu.baseLut        = FindEffectUniform(runtime, FX_NAME, "HCB_BaseLut");

    if (!g_cu.resolved || g_cu.curveLUT.handle != prevCurveHandle)
        g_cCurveDirty = true;
    g_cu.resolved = true;
}

static void ResolveOpticsUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_OpticsDOF.fx";
    constexpr const char *FX      = nullptr;

    g_ou.technique = runtime->find_technique(FX_NAME, "Lumia_OpticsDOF");
    if (g_ou.technique.handle == 0)
        g_ou.technique = runtime->find_technique(FX, "Lumia_OpticsDOF");
    if (g_ou.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ou.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Lumia_OpticsDOF") != nullptr)
                g_ou.technique = tech;
        });
    }

    g_ou.active      = FindEffectUniform(runtime, FX_NAME, "HDB_Active");
    g_ou.lens0       = FindEffectUniform(runtime, FX_NAME, "HDB_Lens0");
    g_ou.lens1       = FindEffectUniform(runtime, FX_NAME, "HDB_Lens1");
    g_ou.focus0      = FindEffectUniform(runtime, FX_NAME, "HDB_Focus0");
    g_ou.focusInt    = FindEffectUniform(runtime, FX_NAME, "HDB_FocusInt");
    g_ou.bokeh0      = FindEffectUniform(runtime, FX_NAME, "HDB_Bokeh0");
    g_ou.bokeh1      = FindEffectUniform(runtime, FX_NAME, "HDB_Bokeh1");
    g_ou.bokehInt    = FindEffectUniform(runtime, FX_NAME, "HDB_BokehInt");
    g_ou.portrait0   = FindEffectUniform(runtime, FX_NAME, "HDB_Portrait0");
    g_ou.longExp0    = FindEffectUniform(runtime, FX_NAME, "HDB_LongExp0");
    g_ou.hasHdrScene = FindEffectUniform(runtime, FX_NAME, "HDB_HasHdrScene");

    g_ou.resolved = true;
}

static void ResolveSsgiUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_SSGI_Studio.fx";
    constexpr const char *FX      = nullptr;

    g_gu.technique = runtime->find_technique(FX_NAME, "Lumia_SSGI_Studio");
    if (g_gu.technique.handle == 0)
        g_gu.technique = runtime->find_technique(FX, "Lumia_SSGI_Studio");
    if (g_gu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_gu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Lumia_SSGI_Studio") != nullptr)
                g_gu.technique = tech;
        });
    }

    g_gu.active     = FindEffectUniform(runtime, FX_NAME, "HSG_Active");
    g_gu.gi0        = FindEffectUniform(runtime, FX_NAME, "HSG_GI0");
    g_gu.gi1        = FindEffectUniform(runtime, FX_NAME, "HSG_GI1");
    g_gu.ray0       = FindEffectUniform(runtime, FX_NAME, "HSG_Ray0");
    g_gu.ray1       = FindEffectUniform(runtime, FX_NAME, "HSG_Ray1");
    g_gu.denoise0   = FindEffectUniform(runtime, FX_NAME, "HSG_Denoise0");
    g_gu.fade0      = FindEffectUniform(runtime, FX_NAME, "HSG_Fade0");
    g_gu.modesInt   = FindEffectUniform(runtime, FX_NAME, "HSG_ModesInt");
    g_gu.hasGBuffer = FindEffectUniform(runtime, FX_NAME, "HSG_HasGBuffer");
    g_gu.camRight   = FindEffectUniform(runtime, FX_NAME, "HSG_CamRight");
    g_gu.camUp      = FindEffectUniform(runtime, FX_NAME, "HSG_CamUp");
    g_gu.camFwd     = FindEffectUniform(runtime, FX_NAME, "HSG_CamFwd");

    g_gu.resolved = true;
}

static void ResolveGodRaysUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_GodRays.fx";
    constexpr const char *FX      = nullptr;

    g_ru.technique = runtime->find_technique(FX_NAME, "Lumia_GodRays");
    if (g_ru.technique.handle == 0)
        g_ru.technique = runtime->find_technique(FX, "Lumia_GodRays");

    if (g_ru.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ru.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strcmp(name, "Lumia_GodRays") == 0 || std::strstr(name, "Lumia_GodRays") != nullptr)
                g_ru.technique = tech;
        });
    }

    g_ru.active   = FindEffectUniform(runtime, FX_NAME, "HGR_Active");
    g_ru.source0  = FindEffectUniform(runtime, FX_NAME, "HGR_Source0");
    g_ru.ray0     = FindEffectUniform(runtime, FX_NAME, "HGR_Ray0");
    g_ru.color0   = FindEffectUniform(runtime, FX_NAME, "HGR_Color0");
    g_ru.thresh0  = FindEffectUniform(runtime, FX_NAME, "HGR_Thresh0");
    g_ru.depth0   = FindEffectUniform(runtime, FX_NAME, "HGR_Depth0");
    g_ru.flagsInt = FindEffectUniform(runtime, FX_NAME, "HGR_FlagsInt");
    g_ru.mist0    = FindEffectUniform(runtime, FX_NAME, "HGR_Mist0");
    g_ru.mist1    = FindEffectUniform(runtime, FX_NAME, "HGR_Mist1");

    g_ru.resolved = true;
}

static void ResolveVertPrevUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_VerticalPreview.fx";
    constexpr const char *FX      = nullptr;

    g_vu.technique = runtime->find_technique(FX_NAME, "Lumia_VerticalPreview");
    if (g_vu.technique.handle == 0)
        g_vu.technique = runtime->find_technique(FX, "Lumia_VerticalPreview");

    g_vu.active   = FindEffectUniform(runtime, FX_NAME, "HVP_Active");
    g_vu.params0  = FindEffectUniform(runtime, FX_NAME, "HVP_Params0");
    g_vu.params1  = FindEffectUniform(runtime, FX_NAME, "HVP_Params1");
    g_vu.modesInt = FindEffectUniform(runtime, FX_NAME, "HVP_ModesInt");

    g_vu.resolved = true;
}

static void ResolveStageDepthUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_StageDepth.fx";
    constexpr const char *FX      = nullptr;

    g_sdu.technique = runtime->find_technique(FX_NAME, "Lumia_StageDepth");
    if (g_sdu.technique.handle == 0)
        g_sdu.technique = runtime->find_technique(FX, "Lumia_StageDepth");

    g_sdu.active     = FindEffectUniform(runtime, FX_NAME, "HSD_Active");
    g_sdu.depth0     = FindEffectUniform(runtime, FX_NAME, "HSD_Depth0");
    g_sdu.transform0 = FindEffectUniform(runtime, FX_NAME, "HSD_Transform0");
    g_sdu.color0     = FindEffectUniform(runtime, FX_NAME, "HSD_Color0");
    g_sdu.color1     = FindEffectUniform(runtime, FX_NAME, "HSD_Color1");
    g_sdu.wrap0      = FindEffectUniform(runtime, FX_NAME, "HSD_Wrap0");
    g_sdu.modesInt   = FindEffectUniform(runtime, FX_NAME, "HSD_ModesInt");

    g_sdu.resolved = true;
}

static void ResolveParticlesUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Lumia_Particles.fx";
    constexpr const char *FX      = nullptr;

    g_pu.technique = runtime->find_technique(FX_NAME, "Lumia_Particles");
    if (g_pu.technique.handle == 0)
        g_pu.technique = runtime->find_technique(FX, "Lumia_Particles");

    g_pu.active   = FindEffectUniform(runtime, FX_NAME, "HPB_Active");
    g_pu.params0  = FindEffectUniform(runtime, FX_NAME, "HPB_Params0");
    g_pu.params1  = FindEffectUniform(runtime, FX_NAME, "HPB_Params1");
    g_pu.depth0   = FindEffectUniform(runtime, FX_NAME, "HPB_Depth0");
    g_pu.color0   = FindEffectUniform(runtime, FX_NAME, "HPB_Color0");
    g_pu.optics0  = FindEffectUniform(runtime, FX_NAME, "HPB_Optics0");
    g_pu.modesInt = FindEffectUniform(runtime, FX_NAME, "HPB_ModesInt");

    g_pu.resolved = true;
}

static effect_runtime *g_lastRuntime = nullptr;

static void ResetUniformCachesForRuntime(effect_runtime *runtime)
{
    g_u = {};
    g_cu = {};
    g_ou = {};
    g_gu = {};
    g_ru = {};
    g_vu = {};
    g_sdu = {};
    g_pu = {};
    g_cCurveDirty = true;
    g_iesLastSeq = 0;
    g_lastRuntime = runtime;
}

static void OnReloadedEffects(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    ResetUniformCachesForRuntime(runtime);
    ResolveStudioUniforms(runtime);
    ResolveColorUniforms(runtime);
    ResolveOpticsUniforms(runtime);
    ResolveSsgiUniforms(runtime);
    ResolveGodRaysUniforms(runtime);
    ResolveVertPrevUniforms(runtime);
    ResolveStageDepthUniforms(runtime);
    ResolveParticlesUniforms(runtime);
    g_reloadCompletedCount.fetch_add(1u, std::memory_order_acq_rel);
}

// ============================================================================
//  UNIFORM SETTERS
// ============================================================================
static void SetFloat1(effect_runtime *rt, effect_uniform_variable v, float x)
{
    if (v.handle != 0) rt->set_uniform_value_float(v, &x, 1);
}

static void SetFloat4(effect_runtime *rt, effect_uniform_variable v, float x, float y, float z, float w)
{
    if (v.handle != 0)
    {
        const float vals[4] = { x, y, z, w };
        rt->set_uniform_value_float(v, vals, 4);
    }
}

static void SetInt1(effect_runtime *rt, effect_uniform_variable v, int32_t x)
{
    if (v.handle != 0) rt->set_uniform_value_int(v, &x, 1);
}

static void SetInt4(effect_runtime *rt, effect_uniform_variable v, int32_t x, int32_t y, int32_t z, int32_t w)
{
    if (v.handle != 0)
    {
        const int32_t vals[4] = { x, y, z, w };
        rt->set_uniform_value_int(v, vals, 4);
    }
}

static HSBridgeDataV4 g_lastStudioSnap = {};
static bool           g_hasLastStudioSnap = false;
static HCBridgeDataV1 g_lastColorSnap = {};
static bool           g_hasLastColorSnap = false;
static HOBridgeDataV1 g_lastOpticsSnap = {};
static bool           g_hasLastOpticsSnap = false;
static HGBridgeDataV1 g_lastSsgiSnap = {};
static bool           g_hasLastSsgiSnap = false;
static HGRBridgeDataV1 g_lastGodRaysSnap = {};
static bool            g_hasLastGodRaysSnap = false;

static void SetFloat4Sanitized(effect_runtime *rt, effect_uniform_variable v, const float vals[4], float lo, float hi, float fb = 0.0f)
{
    if (v.handle != 0)
    {
        const float clean[4] = {
            SafeFloat(vals[0], lo, hi, fb),
            SafeFloat(vals[1], lo, hi, fb),
            SafeFloat(vals[2], lo, hi, fb),
            SafeFloat(vals[3], lo, hi, fb),
        };
        rt->set_uniform_value_float(v, clean, 4);
    }
}

// ============================================================================
//  PER-FRAME CHANNEL UPDATES (MODULAR DOMAIN HEADERS)
// ============================================================================
#include "UniformUpdatesLighting.hpp"
#include "UniformUpdatesColorOptics.hpp"
#include "UniformUpdatesStage.hpp"
