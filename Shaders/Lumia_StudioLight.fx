// ============================================================================
//  Lumia_StudioLight.fx  (v1.3.3)
//  @version 1.3.3
//  Pure Plugin-Driven 20-Light Studio Lighting, Contact-Hardening Shadows,
//  and V-Ray Style Tube / Ring / 3D Curved Spline / Spiral / Sphere Lights
//  + Visible 3D Neon & Volumetric Beams for FFXIV GPose
//  100% Controlled by Lumia Studio Dalamud Plugin (/lumia)
//
//  Notes:
//    - Zero ReShade UI sliders! All Lights, Material/Skin SSS, Shadows,
//      Darkroom, Debug Views, and Presets are configured in-game via /lumia.
//    - Outside GPose (or when plugin is paused/offline), all intermediate passes
//      immediately discard and Composite passes through with ~0% GPU overhead.
//    - Optional compile-time preprocessor for shadow buffer resolution:
//      LUMIA_STUDIO_SHADOW_SCALE: 0 = Full Res, 1 = Half Res (Default), 2 = Quarter Res
// ============================================================================

#include "ReShade.fxh"

#ifndef LUMIA_STUDIO_SHADOW_SCALE
    // 0 = Full Res (Ultra GPose Screenshot), 1 = Half Res (Balanced - Default), 2 = Quarter Res (Fast Setup)
    #define LUMIA_STUDIO_SHADOW_SCALE 1
#endif

#if LUMIA_STUDIO_SHADOW_SCALE == 0
    #define HSL_SHAD_W BUFFER_WIDTH
    #define HSL_SHAD_H BUFFER_HEIGHT
#elif LUMIA_STUDIO_SHADOW_SCALE == 2
    #define HSL_SHAD_W (BUFFER_WIDTH  / 4)
    #define HSL_SHAD_H (BUFFER_HEIGHT / 4)
#else
    #define HSL_SHAD_W (BUFFER_WIDTH  / 2)
    #define HSL_SHAD_H (BUFFER_HEIGHT / 2)
#endif

#ifndef RESHADE_DEPTH_LINEARIZATION_FAR_PLANE
    #define RESHADE_DEPTH_LINEARIZATION_FAR_PLANE 1000.0
#endif

#define HSL_PI         3.14159265359
#define HSL_MAX_STEPS  48
#define HSL_MAX_LIGHTS 20
#define HSL_ASPECT     (float(BUFFER_WIDTH) / float(BUFFER_HEIGHT))

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (100% Driven by LumiaStudioBridge v1.2.0)
// ============================================================================
uniform int    HSB_Active           < hidden = true; > = 0; // 1 = Active GPose, 0/2 = Passthrough
uniform float  HSB_FOV              < hidden = true; > = 55.0;
uniform float  HSB_DepthScale       < hidden = true; > = 0.1;
uniform float  HSB_SceneDimming     < hidden = true; > = 0.45;
uniform float  HSB_BackdropDimming  < hidden = true; > = 0.25;
uniform float  HSB_BackdropStart    < hidden = true; > = 1.5;
uniform float  HSB_BackdropRange    < hidden = true; > = 4.0;
uniform float  HSB_AnchorDepth      < hidden = true; > = 3.5;
uniform float  HSB_StateHash        < hidden = true; > = 0.0;
uniform float  HSB_ShowGizmos       < hidden = true; > = 0.0;
uniform float  HSB_MasterExposureEV < hidden = true; > = 0.0;
uniform int    HSB_SelectedLight    < hidden = true; > = 0;
uniform int    HSB_LightCount       < hidden = true; > = 0;

// Packed Material, Shadow Engine & Debug uniforms
uniform float4 HSB_Mat0    < hidden = true; > = float4(0.45, 0.48, 0.22, 0.80);  // Specular, Roughness, WrapDiffuse, BacklightOcc
uniform float4 HSB_Mat1    < hidden = true; > = float4(0.28, 0.95, 0.32, 0.16);  // SkinSSSStrength, SkinSSSColor.rgb
uniform float4 HSB_Mat2    < hidden = true; > = float4(0.65, 1.40, 2.00, 0.00);  // HighlightRolloff, NormalSmoothRadius, NormalEdgePreserve, AnimTimeSec (frozen during Stacked DoF)
uniform int4   HSB_ShadInt < hidden = true; > = int4(1, 32, 18, 0);              // EnableProg, MaxAccumFrames, ShadowSteps, DebugView
uniform float4 HSB_Shad0   < hidden = true; > = float4(1.00, 1.60, 0.16, 0.022); // PenumbraScale, MaxDist, Thickness, Bias
uniform float4 HSB_Shad1   < hidden = true; > = float4(0.92, 1.50, 0.985, 0.50); // ShadowStrength, BlurRadius, SkyCutoff, SplitPos

// Packed 8-Light Uniform Arrays (uploaded via set_uniform_value_* with array_index 0..7)
uniform float4 HSB_PosInt[HSL_MAX_LIGHTS]  < hidden = true; >; // xyz = viewPos, w = intensity
uniform float4 HSB_TgtSize[HSL_MAX_LIGHTS] < hidden = true; >; // xyz = viewTarget, w = emitterSize
uniform float4 HSB_ColKelv[HSL_MAX_LIGHTS] < hidden = true; >; // rgb = gelTint, w = kelvin
uniform float4 HSB_Params[HSL_MAX_LIGHTS]  < hidden = true; >; // x = range, y = spotAngle, z = spotSoftness
uniform float4 HSB_ShadCfg[HSL_MAX_LIGHTS] < hidden = true; >; // x = shadowStrength, y = shadowSoftness, z = wrapSoftness
uniform int4   HSB_Flags[HSL_MAX_LIGHTS]   < hidden = true; >; // x = enabled, y = type, z = gobo/slot, w = castShadow
uniform float4 HSB_IesLUT[32]              < hidden = true; >; // 4 IES slots x 8 float4 (32 polar samples each, 0..180 deg)
uniform float  HSB_Timer                   < source = "timer"; >;
uniform int    HSB_HasGBuffer              < hidden = true; > = 0;                             // Engine v2.0 Phase 3: 1 = HS_GBUF_RT0..2 bound
uniform float4 HSB_CamRight                < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);    // World->View Camera Right.xyz, w = valid
uniform float4 HSB_CamUp                   < hidden = true; > = float4(0.0, 1.0, 0.0, 0.0);    // World->View Camera Up.xyz
uniform float4 HSB_CamFwd                  < hidden = true; > = float4(0.0, 0.0, 1.0, 0.0);    // World->View Camera Forward.xyz
// Optional Bridge-computed feature & shadow blur masks (backward-compatible defaults for older bridges)
uniform int    HSB_FeatureMask             < hidden = true; > = 7;                               // bit 0=Shadow, 1=Neon, 2=Volumetric
uniform float4 HSB_ShadowBlurMaskA         < hidden = true; > = float4(-1.0, -1.0, -1.0, -1.0); // <0 = fallback to shader ComputeLightBlurMasks()
uniform float4 HSB_ShadowBlurMaskB         < hidden = true; > = float4(-1.0, -1.0, -1.0, -1.0);

namespace LumiaStudioLight
{
    uniform uint FrameCount < source = "framecount"; >;

    // Engine v2.0 Phase 3A: Optional FFXIV G-Buffer semantic textures (bound by LumiaStudioBridge v1.6.2+)
    texture TexHSGBuf0 : HS_GBUF_RT0;
    texture TexHSGBuf1 : HS_GBUF_RT1;
    texture TexHSGBuf2 : HS_GBUF_RT2;

    sampler sHSGBuf0 { Texture = TexHSGBuf0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf1 { Texture = TexHSGBuf1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf2 { Texture = TexHSGBuf2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    // ========================================================================
    //  TEXTURES & SAMPLERS (Dual RGBA16F for 8 Independent Progressive Shadows)
    // ========================================================================
    texture TexNormalRaw { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    texture TexNormalH   { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    texture TexNormalV   { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };

    sampler sNormalRaw   { Texture = TexNormalRaw; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sNormalRawPt { Texture = TexNormalRaw; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sNormalH     { Texture = TexNormalH;   AddressU = CLAMP; AddressV = CLAMP; };
    sampler sNormalV     { Texture = TexNormalV;   AddressU = CLAMP; AddressV = CLAMP; };

    // A = Lights 0..3 (RGBA), B = Lights 4..7 (RGBA)
    texture TexShadowRawA     { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowRawB     { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowAccumA   { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowAccumB   { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHistA    { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHistB    { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowMetaCur  { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA32F; };
    texture TexShadowMetaHist { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA32F; };
    texture TexShadowHA       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHB       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowVA       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowVB       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };

    sampler sShadowRawA     { Texture = TexShadowRawA;     AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowRawB     { Texture = TexShadowRawB;     AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowAccumA   { Texture = TexShadowAccumA;   AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowAccumB   { Texture = TexShadowAccumB;   AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHistA    { Texture = TexShadowHistA;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHistB    { Texture = TexShadowHistB;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowMetaCur  { Texture = TexShadowMetaCur;  AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowMetaHist { Texture = TexShadowMetaHist; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHA       { Texture = TexShadowHA;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHB       { Texture = TexShadowHB;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowVA       { Texture = TexShadowVA;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowVB       { Texture = TexShadowVB;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    // ========================================================================
    //  UNPACKED BRIDGE PARAMETER ACCESSORS
    // ========================================================================
    float  GetFOV()              { return clamp(HSB_FOV, 10.0, 140.0); }
    float  GetDepthScale()       { return max(HSB_DepthScale, 0.005); }

    float  GetSpecularStrength()   { return HSB_Mat0.x; }
    float  GetSurfaceRoughness()   { return HSB_Mat0.y; }
    float  GetWrapDiffuse()        { return HSB_Mat0.z; }
    float  GetBacklightOcclusion() { return HSB_Mat0.w; }
    float  GetSkinSSSStrength()    { return HSB_Mat1.x; }
    float3 GetSkinSSSColor()       { return HSB_Mat1.yzw; }
    float  GetHighlightRolloff()   { return HSB_Mat2.x; }
    float  GetNormalSmoothRadius() { return HSB_Mat2.y; }
    float  GetNormalEdgePreserve() { return HSB_Mat2.z; }
    float  GetStudioAnimTime()     { return (HSB_Mat2.w > 0.001) ? HSB_Mat2.w : (HSB_Timer * 0.001); }

    bool   GetEnableProgShadows()  { return (HSB_ShadInt.x != 0); }
    int    GetMaxAccumFrames()     { return clamp(HSB_ShadInt.y, 1, 64); }
    int    GetShadowSteps()        { return clamp(HSB_ShadInt.z, 4, HSL_MAX_STEPS); }
    int    GetDebugView()          { return HSB_ShadInt.w; }
    float  GetPenumbraScale()      { return HSB_Shad0.x; }
    float  GetShadowMaxDistance()  { return HSB_Shad0.y; }
    float  GetShadowThickness()    { return HSB_Shad0.z; }
    float  GetShadowBias()         { return HSB_Shad0.w; }
    float  GetShadowStrength()     { return HSB_Shad1.x; }
    float  GetShadowBlurRadius()   { return HSB_Shad1.y; }
    float  GetSkyCutoff()          { return HSB_Shad1.z; }
    float  GetSplitPosition()      { return HSB_Shad1.w; }

    struct ResolvedLight
    {
        bool   enabled;
        int    type;           // 0=Softbox, 1=Spot, 2=Point, 3=Sun, 4=Tube, 5=Ring, 6=Spline, 7=Plane, 8=IES, 9=Spiral, 10=Sphere Neon Orb
        int    gobo;           // Spot Gobo / Spline Shape / Plane Two-Sided / IES Slot (0..3)
        int    shadowSlot;     // -1 = No Shadow, 0..7 = Dynamic Shadow Channel
        float3 viewPos;
        float3 viewTarget;
        float3 colorTint;
        float  kelvin;
        float  intensity;
        float  size;
        float  range;
        float  spotAngle;      // Spot cone angle / Spline along-chord / Plane roll
        float  spotSoftness;   // Spot cone softness / Spline bend radius
        float  visibleGlow;    // Visible 3D neon emission intensity (0 = invisible studio light)
        float  shadowStrength;
        float  shadowSoftness;
        float  wrapSoftness;
        float  extraParam;     // Ring tube thickness / Spline bend roll angle / Plane height
    };

    ResolvedLight ResolveLight(int idx)
    {
        ResolvedLight r;
        int4   fl = HSB_Flags[idx];
        float4 pi = HSB_PosInt[idx];
        float4 ts = HSB_TgtSize[idx];
        float4 ck = HSB_ColKelv[idx];
        float4 pr = HSB_Params[idx];
        float4 sc = HSB_ShadCfg[idx];

        r.enabled        = (fl.x != 0);
        r.type           = fl.y;
        r.gobo           = fl.z;
        r.shadowSlot     = fl.w;
        r.viewPos        = pi.xyz;
        r.intensity      = pi.w;
        r.viewTarget     = ts.xyz;
        r.size           = ts.w;
        r.colorTint      = ck.rgb;
        r.kelvin         = ck.w;
        r.range          = pr.x;
        r.spotAngle      = pr.y;
        r.spotSoftness   = pr.z;
        r.visibleGlow    = max(pr.w, 0.0);
        r.shadowStrength = saturate(sc.x);
        r.shadowSoftness = clamp(sc.y, 0.0, 2.0);
        r.wrapSoftness   = saturate(sc.z);
        r.extraParam     = sc.w;
        return r;
    }

    // ========================================================================
    //  COLOR, KELVIN & MATH HELPERS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    float3 SRGBToLinear(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c / 12.92, pow((c + 0.055) / 1.055, 2.4), step(0.04045, c));
    }

    float3 LinearToSRGB(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c * 12.92, 1.055 * pow(max(c, 1e-6), 1.0 / 2.4) - 0.055, step(0.0031308, c));
    }

    float Pow4(float x)
    {
        float x2 = x * x;
        return x2 * x2;
    }

    float Pow5(float x)
    {
        float x2 = x * x;
        return x2 * x2 * x;
    }

    float3 KelvinToRGB(float kelvin)
    {
        float temp = clamp(kelvin, 1500.0, 12000.0) * 0.01;
        float r, g, b;

        if (temp <= 66.0)
        {
            r = 1.0;
            g = saturate(0.390081578769 * log(max(temp, 1.0)) - 0.631841443788);
        }
        else
        {
            r = saturate(1.29293618606 * pow(max(temp - 60.0, 0.01), -0.1332047592));
            g = saturate(1.12989086089 * pow(max(temp - 60.0, 0.01), -0.0755148492));
        }

        if (temp >= 66.0)
            b = 1.0;
        else if (temp <= 19.0)
            b = 0.0;
        else
            b = saturate(0.54320678911 * log(max(temp - 10.0, 1.0)) - 1.19625408914);

        float3 col = float3(r, g, b);
        return col / max(Luma(col), 0.35);
    }

    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    float3 GetViewPosFast(float2 uv, float linearDepth, float tanHalfFov)
    {
        float z = max(linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale(), 0.01);
        float2 ndc = uv * 2.0 - 1.0;
        float2 xy = float2(ndc.x * HSL_ASPECT, -ndc.y) * tanHalfFov * z;
        return float3(xy, z);
    }

    float3 GetViewPos(float2 uv, float linearDepth)
    {
        return GetViewPosFast(uv, linearDepth, tan(radians(GetFOV()) * 0.5));
    }

    float2 ViewPosToUVFast(float3 viewPos, float tanHalfFov)
    {
        float z = max(viewPos.z, 0.001);
        float invTZ = rcp(tanHalfFov * z);
        float2 ndc;
        ndc.x =  viewPos.x * (invTZ / HSL_ASPECT);
        ndc.y = -viewPos.y * invTZ;
        return ndc * 0.5 + 0.5;
    }

    float2 ViewPosToUV(float3 viewPos)
    {
        return ViewPosToUVFast(viewPos, tan(radians(GetFOV()) * 0.5));
    }

    float3 GetCameraRayDir(float2 uv)
    {
        float tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float2 ndc = uv * 2.0 - 1.0;
        return normalize(float3(ndc.x * HSL_ASPECT * tanHalfFov, -ndc.y * tanHalfFov, 1.0));
    }

    // ========================================================================
    //  TUBE / RING / 3D CURVED SPLINE GEOMETRY HELPERS (V-RAY STYLE)
    // ========================================================================
    void BuildChordBasis(float3 dir, out float3 u, out float3 v)
    {
        float3 refUp = (abs(dir.y) < 0.95) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
        u = normalize(cross(refUp, dir));
        v = cross(dir, u);
    }

    float3 ReconstructSplineMid(ResolvedLight Lgt)
    {
        float3 p0 = Lgt.viewPos;
        float3 p2 = Lgt.viewTarget;
        float3 chord = p2 - p0;
        float cLen = length(chord);
        float3 dir = (cLen > 1e-4) ? (chord / cLen) : float3(1.0, 0.0, 0.0);
        float3 u, v;
        BuildChordBasis(dir, u, v);
        float along = Lgt.spotAngle;
        float bendR = Lgt.spotSoftness;
        float bendA = Lgt.extraParam;
        return 0.5 * (p0 + p2) + dir * along + (u * cos(bendA) + v * sin(bendA)) * bendR;
    }

    float3 EvalSplinePoint(float3 p0, float3 p1, float3 p2, int shapeMode, float t)
    {
        if (shapeMode == 1)
        {
            // S-Curve Wave (symmetric inflected cubic Bezier)
            float3 mid = 0.5 * (p0 + p2);
            float3 bendVec = p1 - mid;
            float3 c1 = lerp(p0, p2, 0.25) + bendVec * 1.15;
            float3 c2 = lerp(p0, p2, 0.75) - bendVec * 1.15;
            float omt = 1.0 - t;
            float omt2 = omt * omt;
            float t2 = t * t;
            return (omt2 * omt) * p0 + (3.0 * omt2 * t) * c1 + (3.0 * omt * t2) * c2 + (t2 * t) * p2;
        }
        if (shapeMode == 2)
        {
            // Closed 3D Halo Loop / Oval
            float3 ctr = 0.5 * (p0 + p2);
            float3 majorAx = 0.5 * (p2 - p0);
            float3 minorAx = p1 - ctr;
            float ang = t * (2.0 * HSL_PI);
            return ctr + majorAx * cos(ang) + minorAx * sin(ang);
        }
        // Default 0: Smooth Arch (Quadratic Bezier P0 -> P1 -> P2)
        float omt = 1.0 - t;
        return (omt * omt) * p0 + (2.0 * omt * t) * p1 + (t * t) * p2;
    }

    float3 ClosestPointOnSeg(float3 p, float3 segA, float3 segB)
    {
        float3 ab = segB - segA;
        float denom = dot(ab, ab);
        float t = (denom > 1e-6) ? saturate(dot(p - segA, ab) / denom) : 0.0;
        return segA + ab * t;
    }

    float3 ClosestPointOnSegToRay(
        float3 rayOrig, float3 rayDir, float3 segA, float3 segB, out float tRay, out float distSq)
    {
        float3 v  = segB - segA;
        float3 w0 = rayOrig - segA;
        float  b  = dot(rayDir, v);
        float  c  = dot(v, v);
        float  d  = dot(rayDir, w0);
        float  e  = dot(v, w0);
        float  denom = c - b * b;

        float s = (denom > 1e-6) ? saturate((e - b * d) / denom) : saturate(e / max(c, 1e-6));
        tRay = max(b * s - d, 0.0);
        s = saturate((b * tRay + e) / max(c, 1e-6));
        tRay = max(b * s - d, 0.0);

        float3 segPt = segA + v * s;
        float3 rayPt = rayOrig + rayDir * tRay;
        float3 delta = rayPt - segPt;
        distSq = dot(delta, delta);
        return segPt;
    }

    float3 ClosestPointOnRing(float3 p, float3 center, float3 ringN, float radius)
    {
        float3 rel = p - center;
        float3 inPlane = rel - ringN * dot(rel, ringN);
        float len = length(inPlane);
        if (len < 1e-4)
        {
            float3 u, v;
            BuildChordBasis(ringN, u, v);
            return center + u * radius;
        }
        return center + (inPlane / len) * radius;
    }

    // Exact 2D closest point on normalized first-quadrant ellipse (k*cos(t), sin(t)), 0 <= k <= 1
    // Solves monotone f(t) = (1-k^2)*sin(t)*cos(t) + k*u0*sin(t) - v0*cos(t) = 0 with safeguarded Newton.
    void SolveUnitEllipse2D(float k, float u0, float v0, out float outCos, out float outSin)
    {
        float k2 = k * k;
        float ku = k * u0;
        if (ku <= 1e-6)
        {
            float denom = max(1.0 - k2, 1e-6);
            if (v0 < denom)
            {
                outSin = v0 / denom;
                outCos = sqrt(max(1.0 - outSin * outSin, 0.0));
                return;
            }
            outCos = 0.0;
            outSin = 1.0;
            return;
        }
        if (v0 <= 1e-6)
        {
            outCos = 1.0;
            outSin = 0.0;
            return;
        }

        float lo = 0.0;
        float hi = 1.57079633;
        float t  = atan2(v0, max(ku, 1e-6));
        float ecc = 1.0 - k2;

        [loop]
        for (int iter = 0; iter < 9; ++iter)
        {
            float st = sin(t);
            float ct = cos(t);
            float f  = ecc * st * ct + ku * st - v0 * ct;
            if (abs(f) >= 1e-6)
            {
                if (f < 0.0) lo = t;
                else         hi = t;
                float fp = ecc * (ct * ct - st * st) + ku * ct + v0 * st;
                float tn = (fp > 1e-6) ? (t - f / fp) : (0.5 * (lo + hi));
                t = (tn > lo && tn < hi) ? tn : (0.5 * (lo + hi));
            }
        }
        outCos = cos(t);
        outSin = sin(t);
    }

    // Exact 3D ray-to-ellipse closest point via orthogonal projection onto the plane perpendicular to rayDir.
    // Handles Ring Light (3D circle) and Closed Halo Loop (3D ellipse) identically from 0 deg head-on to 90 deg edge-on
    // with ZERO hourglass pinch, ZERO horizontal bulging, and ZERO edge-on discontinuity.
    void ClosestPointOnEllipse3DToRay(
        float3 rayDir,
        float3 ctr,
        float3 axA,
        float3 axB,
        out float outDist2,
        out float outHitZ)
    {
        outDist2 = 1e12;
        outHitZ  = 1e6;

        float3 e1, e2;
        BuildChordBasis(rayDir, e1, e2);

        float2 c2 = float2(dot(ctr, e1), dot(ctr, e2));
        float2 a2 = float2(dot(axA, e1), dot(axA, e2));
        float2 b2 = float2(dot(axB, e1), dot(axB, e2));

        // Diagonalize projected 2D ellipse into orthogonal principal axes u2, v2
        float ab   = dot(a2, b2);
        float aabb = dot(a2, a2) - dot(b2, b2);
        float alpha = (abs(ab) + abs(aabb) > 1e-9) ? (0.5 * atan2(2.0 * ab, aabb)) : 0.0;
        float ca = cos(alpha);
        float sa = sin(alpha);

        float2 u2 = a2 * ca + b2 * sa;
        float2 v2 = -a2 * sa + b2 * ca;
        float3 U3 = axA * ca + axB * sa;
        float3 V3 = -axA * sa + axB * ca;

        float ru = length(u2);
        float rv = length(v2);
        if (ru > rv)
        {
            float2 tmp2 = u2; u2 = v2; v2 = tmp2;
            float3 tmp3 = U3; U3 = V3; V3 = tmp3;
            float  tmpr = ru; ru = rv; rv = tmpr;
        }

        if (rv < 1e-5)
        {
            float tRay = max(dot(ctr, rayDir), 0.0);
            float hz   = rayDir.z * tRay;
            if (hz > 0.08)
            {
                float3 d = rayDir * tRay - ctr;
                outDist2 = dot(d, d);
                outHitZ  = hz;
            }
            return;
        }

        float2 v2Hat = v2 / rv;
        float2 u2Hat = float2(-v2Hat.y, v2Hat.x);
        if (dot(u2, u2Hat) < 0.0)
            u2Hat = -u2Hat;

        float px = -dot(c2, u2Hat);
        float py = -dot(c2, v2Hat);
        float k  = saturate(ru / rv);

        float ct, st;
        SolveUnitEllipse2D(k, abs(px) / rv, abs(py) / rv, ct, st);

        float sinT = (py < 0.0) ? -st : st;
        float cosT;
        if (k < 1e-4 || abs(px) < 1e-5)
            cosT = (dot(U3, rayDir) >= 0.0) ? -ct : ct; // Edge-on / centered: pick frontmost side of ring
        else
            cosT = (px < 0.0) ? -ct : ct;

        float3 ellPt = ctr + U3 * cosT + V3 * sinT;
        float  tRay  = max(dot(ellPt, rayDir), 0.0);
        float  hz    = rayDir.z * tRay;
        if (hz > 0.08)
        {
            float3 delta = rayDir * tRay - ellPt;
            outDist2 = dot(delta, delta);
            outHitZ  = hz;
        }
        else
        {
            // Fallback when camera sits inside a large Ring/Halo Loop: test opposite quadrants in front of camera
            float2 opp[3] = { float2(-cosT, sinT), float2(cosT, -sinT), float2(-cosT, -sinT) };
            [unroll]
            for (int oi = 0; oi < 3; ++oi)
            {
                float3 candPt = ctr + U3 * opp[oi].x + V3 * opp[oi].y;
                float  cT     = max(dot(candPt, rayDir), 0.0);
                float  cHz    = rayDir.z * cT;
                if (cHz > 0.08)
                {
                    float3 cDelta = rayDir * cT - candPt;
                    float  cD2    = dot(cDelta, cDelta);
                    if (cD2 < outDist2)
                    {
                        outDist2 = cD2;
                        outHitZ  = cHz;
                    }
                }
            }
        }
    }

    float ComputeNeonHaloReach(float tubeR, bool isPlane)
    {
        float bodyR     = isPlane ? 0.0 : tubeR;
        float haloScale = min(tubeR, 0.14) + max(tubeR - 0.14, 0.0) * 0.25;
        float haloEnd   = max(haloScale * 9.0, 0.55);
        return bodyR + haloEnd;
    }

    // ========================================================================
    //  TYPE 9: O(1) ANALYTICAL 3D SPIRAL / HELIX / DOUBLE HELIX / VORTEX
    // ========================================================================
    void UnpackSpiralExtra(float extraParam, out float outTubeR, out float outWorldPhase)
    {
        float raw = max(extraParam, 0.0);
        float bin = floor(raw);
        float f   = raw - bin;
        outTubeR      = clamp((f > 0.005) ? f : 0.04, 0.012, 0.30);
        outWorldPhase = bin * (2.0 * HSL_PI / 4096.0);
    }

    void EvalHelixRadiusProfile(float R0, float taper, int styleMode, float s, out float r, out float dr, out float d2r, out float zFrac)
    {
        if (styleMode == 3)
        {
            // Style 3: Spindle / Barrel Coil (pinched at both ends, full bulge at s = 0.5)
            float pinch = clamp(taper, 0.05, 0.95);
            float amp   = R0 * (1.0 - pinch);
            float sp    = sin(HSL_PI * s);
            float cp    = cos(HSL_PI * s);
            r     = R0 * pinch + amp * sp;
            dr    = amp * HSL_PI * cp;
            d2r   = -amp * (HSL_PI * HSL_PI) * sp;
            zFrac = s;
        }
        else if (styleMode == 4)
        {
            // Style 4: Flat Archimedean Spiral / Portal Disc (lies in plane at p0 perpendicular to axis)
            float hole = clamp(taper, 0.02, 0.85);
            r     = R0 * lerp(hole, 1.0, s);
            dr    = R0 * (1.0 - hole);
            d2r   = 0.0;
            zFrac = 0.0;
        }
        else
        {
            // Styles 0/1/2: Single Helix, Double Helix (DNA), Tapered Vortex
            r     = R0 * lerp(1.0, taper, s);
            dr    = R0 * (taper - 1.0);
            d2r   = 0.0;
            zFrac = s;
        }
    }

    float3 EvalHelixPoint(
        float3 p0, float3 axis, float H, float3 u, float3 v,
        float R0, float taper, float omega, float phase, int styleMode, float s)
    {
        float r, dr, d2r, zFrac;
        EvalHelixRadiusProfile(R0, taper, styleMode, s, r, dr, d2r, zFrac);
        float a = omega * s + phase;
        return p0 + axis * (zFrac * H) + (u * cos(a) + v * sin(a)) * r;
    }

    float3 EvalHelixTangent(
        float3 axis, float H, float3 u, float3 v,
        float R0, float taper, float omega, float phase, int styleMode, float s)
    {
        float r, dr, d2r, zFrac;
        EvalHelixRadiusProfile(R0, taper, styleMode, s, r, dr, d2r, zFrac);
        float a  = omega * s + phase;
        float ca = cos(a);
        float sa = sin(a);
        float hTerm = (styleMode == 4) ? 0.0 : H;
        return axis * hTerm + u * (dr * ca - r * omega * sa) + v * (dr * sa + r * omega * ca);
    }

    float3 EvalHelixAccel(
        float3 u, float3 v,
        float R0, float taper, float omega, float phase, int styleMode, float s)
    {
        float r, dr, d2r, zFrac;
        EvalHelixRadiusProfile(R0, taper, styleMode, s, r, dr, d2r, zFrac);
        float a  = omega * s + phase;
        float ca = cos(a);
        float sa = sin(a);
        float w2 = omega * omega;
        float radC = d2r - r * w2;
        return u * (radC * ca - 2.0 * dr * omega * sa) + v * (radC * sa + 2.0 * dr * omega * ca);
    }

    // O(1) C1-continuous normal-guided smooth emitter lookup on 3D helix / spindle / flat portal
    // Uses zero-boundary windowed inverse-distance blending across adjacent turns so there is
    // ZERO Voronoi diagonal seam or hard switch across skin/arms/chest at any zoom/FOV!
    float3 ClosestPointOnHelixToPoint(
        float3 p, float3 surfN, float3 p0, float3 p1, float R0, float taper, float turns, int styleMode, float worldPhase)
    {
        float3 av = p1 - p0;
        float  H  = max(length(av), 0.10);
        float3 axis = av / H;
        float3 u, v;
        BuildChordBasis(axis, u, v);

        float3 rel     = p - p0;
        float3 relRad  = rel - axis * dot(rel, axis);
        float  radDist = length(relRad);
        float  sHit;
        float  rLocal;
        if (styleMode == 4)
        {
            float hole = clamp(taper, 0.02, 0.85);
            sHit   = saturate((radDist / max(R0, 1e-4) - hole) / max(1.0 - hole, 0.05));
            rLocal = max(R0 * lerp(hole, 1.0, sHit), 0.08);
        }
        else
        {
            sHit = saturate(dot(rel, axis) / H);
            float rTmp, drTmp, d2rTmp, zTmp;
            EvalHelixRadiusProfile(R0, taper, styleMode, sHit, rTmp, drTmp, d2rTmp, zTmp);
            rLocal = max(rTmp, 0.08);
        }

        // Smoothly bias azimuth toward surface normal when inside the spiral cylinder
        float3 nRad    = surfN - axis * dot(surfN, axis);
        float  nLen    = length(nRad);
        float3 nDir    = (nLen > 1e-4) ? (nRad / nLen) : u;
        float  insideW = (styleMode == 4) ? 0.0 : smoothstep(rLocal * 1.15, rLocal * 0.15, radDist);
        float3 guideR  = relRad + nDir * (insideW * rLocal * 0.95);
        float  theta   = atan2(dot(guideR, v), dot(guideR, u));
        float  omega   = 2.0 * HSL_PI * turns;

        float turnPitch = ((styleMode == 4) ? R0 : H) / max(turns, 0.5);
        float softR2    = max(turnPitch * 0.48, 0.22);
        softR2 *= softR2;

        float3 sumPt = float3(0.0, 0.0, 0.0);
        float  sumW  = 0.0;
        int strands  = (styleMode == 1) ? 2 : 1;

        [loop]
        for (int st = 0; st < strands; ++st)
        {
            float phase  = worldPhase + ((st == 1) ? HSL_PI : 0.0);
            float kFloat = (omega * sHit + phase - theta) / (2.0 * HSL_PI);
            float kCtr   = floor(kFloat + 0.5);

            [loop]
            for (int dk = -1; dk <= 1; ++dk)
            {
                float kCand = kCtr + float(dk);
                // Smooth window hits exactly 0.0 at |kCand - kFloat| = 1.5 -> ZERO floor() boundary pop!
                float winW  = smoothstep(1.50, 0.35, abs(kCand - kFloat));
                float s     = saturate((theta - phase + 2.0 * HSL_PI * kCand) / max(omega, 1e-4));
                float3 hp   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, styleMode, s);
                float3 d    = hp - p;
                float  d2   = dot(d, d);
                float  face = lerp(1.0, 0.30 + 0.70 * saturate(dot(normalize(d + 1e-5), surfN)), insideW);
                float  invD = rcp(d2 + softR2);
                float  w    = winW * invD * invD * face;

                sumPt += hp * w;
                sumW  += w;
            }
        }

        if (sumW > 1e-6)
            return sumPt / sumW;
        return EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, worldPhase, styleMode, sHit);
    }

    // O(1) depth-aware closest point on 3D helix / spindle / flat portal to camera ray using Damped Full-Newton (with 2nd-order curvature P''(s)!)
    // Eliminates elbow starburst/caustic streaks completely (error ~1e-5 right across tangent silhouettes!).
    void ClosestPointOnHelixToRay(
        float3 rayDir, float sceneZ, float occMargin,
        float3 p0, float3 p1, float R0, float taper, float turns, int styleMode, float worldPhase,
        out float outDist2, out float outHitZ)
    {
        outDist2 = 1e12;
        outHitZ  = 1e6;

        float3 av = p1 - p0;
        float  H  = max(length(av), 0.10);
        float3 axis = av / H;
        float3 u, v;
        BuildChordBasis(axis, u, v);
        float omega = 2.0 * HSL_PI * turns;

        float3 o = -p0;
        float oX = dot(o, u);
        float oY = dot(o, v);
        float oZ = dot(o, axis);
        float dX = dot(rayDir, u);
        float dY = dot(rayDir, v);
        float dZ = dot(rayDir, axis);

        float tCand[3] = { -1.0, -1.0, -1.0 };
        if (styleMode == 4)
        {
            // Flat Spiral / Portal: exact plane intersection at p0 with normal = axis (+ grazing fallback)
            float tPlane = (abs(dZ) > 0.03) ? (-oZ / dZ) : max(dot(p0, rayDir), 0.08);
            tCand[0] = tPlane;
            // Edge-on fallback seeds near rim when viewing nearly parallel to the disc plane
            if (abs(dZ) <= 0.12)
            {
                float tNear = max(dot(p0, rayDir), 0.08);
                tCand[1] = max(tNear - R0 * 0.65, 0.08);
                tCand[2] = tNear + R0 * 0.65;
            }
        }
        else
        {
            // Exact cone/cylinder surface intersection (for Spindle style 3, use effective cylinder radius 0.72*R0 + axis)
            float dr = (styleMode == 3) ? 0.0 : (R0 * (taper - 1.0) / H);
            float rBase = (styleMode == 3) ? (R0 * 0.72) : R0;
            float rO = rBase + dr * oZ;
            float rD = dr * dZ;
            float qa = dX * dX + dY * dY - rD * rD;
            float qb = oX * dX + oY * dY - rO * rD;
            float qc = oX * oX + oY * oY - rO * rO;

            float tMid = -(oX * dX + oY * dY) / max(dX * dX + dY * dY, 1e-6);
            float disc = qb * qb - qa * qc;

            tCand[2] = tMid;
            if (disc > 0.0 && abs(qa) > 1e-5)
            {
                float sd = sqrt(disc);
                float t1 = (-qb - sd) / qa;
                float t2 = (-qb + sd) / qa;
                tCand[0] = min(t1, t2);
                tCand[1] = max(t1, t2);
            }
        }

        float visDist2 = 1e12;
        float visHitZ  = 1e6;
        float anyDist2 = 1e12;
        float anyHitZ  = 1e6;

        int strands = (styleMode == 1) ? 2 : 1;
        float maxStep = 0.25 / max(turns, 0.5);

        [loop]
        for (int st = 0; st < strands; ++st)
        {
            float phase = worldPhase + ((st == 1) ? HSL_PI : 0.0);
            [loop]
            for (int ci = 0; ci < 3; ++ci)
            {
                float tH = tCand[ci];
                if (tH <= 0.02)
                    continue;
                float hx = oX + tH * dX;
                float hy = oY + tH * dY;
                float theta = atan2(hy, hx);
                float sHit;
                if (styleMode == 4)
                {
                    float hole = clamp(taper, 0.02, 0.85);
                    float rho  = sqrt(hx * hx + hy * hy);
                    sHit = saturate((rho / max(R0, 1e-4) - hole) / max(1.0 - hole, 0.05));
                }
                else
                {
                    sHit = saturate((oZ + tH * dZ) / H);
                }
                float kCtr  = floor((omega * sHit + phase - theta) / (2.0 * HSL_PI) + 0.5);

                [loop]
                for (int dk = -1; dk <= 1; ++dk)
                {
                    float s = saturate((theta - phase + 2.0 * HSL_PI * (kCtr + float(dk))) / max(omega, 1e-4));
                    float3 hp = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, styleMode, s);
                    float  tR = max(dot(hp, rayDir), 0.0);
                    float3 q  = hp - rayDir * tR;
                    float  curD2 = dot(q, q);

                    [loop]
                    for (int it = 0; it < 5; ++it)
                    {
                        float3 tg   = EvalHelixTangent(axis, H, u, v, R0, taper, omega, phase, styleMode, s);
                        float3 acc  = EvalHelixAccel(u, v, R0, taper, omega, phase, styleMode, s);
                        float3 tgp  = tg  - rayDir * dot(tg,  rayDir);
                        float3 accp = acc - rayDir * dot(acc, rayDir);

                        float g1   = dot(q, tgp);
                        float t2n  = dot(tgp, tgp);
                        float qa2  = dot(q, accp);
                        float g2   = t2n + qa2;
                        float hess = (g2 > 1e-4) ? g2 : (t2n + abs(qa2) + 1e-4);
                        float ds   = clamp(-g1 / hess, -maxStep, maxStep);

                        float  sTry  = saturate(s + ds);
                        float3 hp2   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, styleMode, sTry);
                        float  tR2   = max(dot(hp2, rayDir), 0.0);
                        float3 q2    = hp2 - rayDir * tR2;
                        float  d2Try = dot(q2, q2);

                        if (d2Try < curD2)
                        {
                            s = sTry; hp = hp2; tR = tR2; q = q2; curD2 = d2Try;
                        }
                        else
                        {
                            // Damped fallback prevents any overshoot/oscillation at tangent elbows
                            sTry  = saturate(s + ds * 0.35);
                            hp2   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, styleMode, sTry);
                            tR2   = max(dot(hp2, rayDir), 0.0);
                            q2    = hp2 - rayDir * tR2;
                            d2Try = dot(q2, q2);
                            if (d2Try < curD2)
                            {
                                s = sTry; hp = hp2; tR = tR2; q = q2; curD2 = d2Try;
                            }
                        }
                    }

                    float hz = rayDir.z * tR;
                    if (hz > 0.08)
                    {
                        if (curD2 < anyDist2)
                        {
                            anyDist2 = curD2;
                            anyHitZ  = hz;
                        }
                        if (hz <= sceneZ + occMargin && curD2 < visDist2)
                        {
                            visDist2 = curD2;
                            visHitZ  = hz;
                        }
                    }
                }
            }
        }

        if (visDist2 < 1e11)
        {
            outDist2 = visDist2;
            outHitZ  = visHitZ;
        }
        else
        {
            outDist2 = anyDist2;
            outHitZ  = anyHitZ;
        }
    }

    // Plane Light (Type 7) oriented rectangle helpers
    void BuildPlaneBasis(float3 planeN, float rollDeg, out float3 u, out float3 v)
    {
        float3 u0, v0;
        BuildChordBasis(planeN, u0, v0);
        float r = radians(rollDeg);
        float cr = cos(r);
        float sr = sin(r);
        u = u0 * cr + v0 * sr;
        v = -u0 * sr + v0 * cr;
    }

    float3 ClosestPointOnRect(float3 p, float3 planeC, float3 u, float3 v, float halfW, float halfH)
    {
        float3 rel = p - planeC;
        float lx = clamp(dot(rel, u), -halfW, halfW);
        float ly = clamp(dot(rel, v), -halfH, halfH);
        return planeC + u * lx + v * ly;
    }

    // IES Photometric Light (Type 8) polar LUT lookup (4 slots x 32 samples over 0..180 deg)
    float GetIesSample(int slot, int k)
    {
        int s = clamp(slot, 0, 3);
        int idx = clamp(k, 0, 31);
        float4 v = HSB_IesLUT[s * 8 + (idx / 4)];
        int sub = idx - (idx / 4) * 4;
        if (sub == 0) return v.x;
        if (sub == 1) return v.y;
        if (sub == 2) return v.z;
        return v.w;
    }

    float SampleIesProfile(int slot, float cosTheta)
    {
        float theta = acos(clamp(cosTheta, -1.0, 1.0)); // 0 (aim axis) .. PI (back)
        float fIdx  = saturate(theta / HSL_PI) * 31.0;
        int   i0    = int(floor(fIdx));
        int   i1    = min(i0 + 1, 31);
        float fracI = fIdx - float(i0);
        float v0    = GetIesSample(slot, i0);
        float v1    = GetIesSample(slot, i1);
        return saturate(lerp(v0, v1, fracI));
    }

    float GetResolutionScale()
    {
        return clamp(float(BUFFER_HEIGHT) / 1080.0, 1.0, 4.0);
    }

    float GetFovScale()
    {
        return tan(radians(GetFOV()) * 0.5) / 0.26794919; // normalized to 30 deg ref FOV
    }

    float GetEffectiveProjDist(float viewZ)
    {
        return max(viewZ * GetFovScale(), 0.15);
    }

    float GetPixelWorldSize(float viewZ)
    {
        return max(viewZ * tan(radians(GetFOV()) * 0.5) * 2.0 * ReShade::PixelSize.y, 1e-5);
    }

    // 5-tap exact median filter: seals 1-pixel FFXIV alpha-dithered hair depth holes with ZERO blur on solid surfaces
    float Median5(float a, float b, float c, float d, float e)
    {
        float t;
        t = min(a, b); b = max(a, b); a = t;
        t = min(c, d); d = max(c, d); c = t;
        a = max(a, c);
        b = min(b, d);
        t = min(a, b); b = max(a, b); a = t;
        return clamp(e, a, b);
    }

    float GetCleanDepthWithNeighbors(float2 uv, float dC, out float dL, out float dR, out float dU, out float dD)
    {
        float2 px = ReShade::PixelSize;
        dL = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
        dR = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
        dU = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        dD = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
        return Median5(dL, dR, dU, dD, dC);
    }

    float GetCleanDepth(float2 uv)
    {
        float dL, dR, dU, dD;
        return GetCleanDepthWithNeighbors(uv, ReShade::GetLinearizedDepth(uv), dL, dR, dU, dD);
    }

    // Engine v2.0 Phase 3B: Decode FFXIV World-Space G-Buffer Normal (RT0) -> Shader View Space
    bool TrySampleGBufferViewNormal(float2 uv, out float3 outViewN)
    {
        outViewN = float3(0.0, 0.0, -1.0);
        if (HSB_HasGBuffer == 0 || HSB_CamRight.w < 0.5)
            return false;

        float3 raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
        if (dot(raw, raw) < 1e-4)
            return false;

        float3 wN = raw * 2.0 - 1.0;
        float len2 = dot(wN, wN);
        if (len2 < 1e-4)
            return false;

        wN *= rsqrt(len2);
        outViewN = normalize(float3(
            dot(wN, HSB_CamRight.xyz),
            dot(wN, HSB_CamUp.xyz),
            dot(wN, HSB_CamFwd.xyz)) + 1e-6);
        return true;
    }

    float3 ReconstructNormal(float2 uv, float centerDepth, float3 centerPos)
    {
        // Use Median5-sealed depth so FFXIV dithered hair cards don't produce checkerboard cliff normals!
        float2 px = ReShade::PixelSize;
        float dL = GetCleanDepth(uv + float2(-px.x, 0.0));
        float dR = GetCleanDepth(uv + float2( px.x, 0.0));
        float dU = GetCleanDepth(uv + float2( 0.0, -px.y));
        float dD = GetCleanDepth(uv + float2( 0.0,  px.y));

        float diffL = abs(dL - centerDepth);
        float diffR = abs(dR - centerDepth);
        float diffU = abs(dU - centerDepth);
        float diffD = abs(dD - centerDepth);

        float tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float3 dPdx = (diffL < diffR)
            ? (centerPos - GetViewPosFast(uv + float2(-px.x, 0.0), dL, tanHalfFov))
            : (GetViewPosFast(uv + float2(px.x, 0.0), dR, tanHalfFov) - centerPos);

        float3 dPdy = (diffU < diffD)
            ? (GetViewPosFast(uv + float2(0.0, -px.y), dU, tanHalfFov) - centerPos)
            : (centerPos - GetViewPosFast(uv + float2(0.0, px.y), dD, tanHalfFov));

        float3 c = cross(dPdy * 1000.0, dPdx * 1000.0);
        float  cLen2 = dot(c, c);
        float3 viewDir = normalize(-centerPos);
        float3 n = (cLen2 > 1e-12) ? (c * rsqrt(cLen2)) : viewDir;
        if (dot(n, viewDir) < 0.0)
            n = -n;

        // Only soften true isolated 1-pixel strands where BOTH sides jump (never one-sided edges, avoiding outlines!)
        float pixelDepthUnit = max(centerDepth * tanHalfFov * 2.0 * ReShade::PixelSize.y, 1e-7);
        float thinSlope  = max(min(diffL, diffR), min(diffU, diffD)) / pixelDepthUnit;
        float thinFactor = smoothstep(3.5, 12.0, thinSlope);

        n = normalize(lerp(n, viewDir, thinFactor * 0.65));
        return n;
    }

    // ========================================================================
    //  PROGRESSIVE CONTACT-HARDENING AREA-LIGHT SHADOW TRACE (v2.0)
    //  - 4-Step Micro-Contact Detail Pass (0.5cm..9.5cm, zero peter-panning)
    //  - Main Quadratic Raymarch + 3-Step Binary Search Hit Refinement
    //  - Smooth Screen-Edge Fade & Adaptive Grazing Slope Bias
    // ========================================================================
    float ComputeScreenEdgeFade(float2 uv)
    {
        float2 edgeDist = min(uv, 1.0 - uv);
        return smoothstep(0.0, 0.035, min(edgeDist.x, edgeDist.y));
    }

    float TraceScreenSpaceShadow(
        float3 viewPos,
        float3 normal,
        ResolvedLight Lgt,
        float rayJitter,
        float2 diskSample)
    {
        float effStrength = saturate(GetShadowStrength() * Lgt.shadowStrength);
        if (effStrength <= 0.001)
            return 1.0;

        float3 toLight;
        float maxDist = GetShadowMaxDistance();
        float depthScale = GetDepthScale();
        bool  enableProg = GetEnableProgShadows();
        float perLightPenumbra = Lgt.shadowSoftness * GetPenumbraScale();
        float tanHalfFov = tan(radians(GetFOV()) * 0.5);

        [branch]
        if (Lgt.type == 3)
        {
            float3 baseDir = normalize(Lgt.viewTarget + 1e-5);
            [branch]
            if (enableProg && perLightPenumbra > 0.002)
            {
                float3 upRef     = (abs(baseDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
                float3 tangent   = normalize(cross(upRef, baseDir));
                float3 bitangent = cross(baseDir, tangent);
                float angSpread  = clamp(Lgt.size * 0.085 * perLightPenumbra, 0.0, 0.38);
                baseDir = normalize(baseDir + (tangent * diskSample.x + bitangent * diskSample.y) * angSpread);
            }
            toLight = baseDir;
        }
        else
        {
            float3 emitterPos = Lgt.viewPos;

            if (Lgt.type == 4)
            {
                // Tube Light: closest point + stochastic sampling along the full LED bar
                float3 closePt = ClosestPointOnSeg(viewPos, Lgt.viewPos, Lgt.viewTarget);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float uSeg = saturate(diskSample.x * 0.5 + 0.5);
                    float3 segRand = lerp(Lgt.viewPos, Lgt.viewTarget, uSeg);
                    emitterPos = lerp(closePt, segRand, saturate(0.45 + 0.50 * perLightPenumbra));
                    float3 toC = normalize(emitterPos - viewPos + 1e-5);
                    float3 uT, vT;
                    BuildChordBasis(toC, uT, vT);
                    emitterPos += (uT * diskSample.y) * (max(Lgt.size, 0.03) * 0.85 * perLightPenumbra);
                }
                else
                {
                    emitterPos = closePt;
                }
            }
            else if (Lgt.type == 5)
            {
                // Ring Light: stochastic points around the 360° ring circumference
                float3 ringN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
                float ringR  = max(Lgt.size, 0.12);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 uR, vR;
                    BuildChordBasis(ringN, uR, vR);
                    float ang = atan2(diskSample.y, diskSample.x);
                    float3 ringRand = Lgt.viewPos + (uR * cos(ang) + vR * sin(ang)) * ringR;
                    float3 closePt  = ClosestPointOnRing(viewPos, Lgt.viewPos, ringN, ringR);
                    emitterPos = lerp(closePt, ringRand, saturate(0.55 + 0.45 * perLightPenumbra));
                }
                else
                {
                    emitterPos = ClosestPointOnRing(viewPos, Lgt.viewPos, ringN, ringR);
                }
            }
            else if (Lgt.type == 6)
            {
                // 3D Curved Spline Light: sample along the Bezier / S-Curve / Halo Loop
                float3 p0 = Lgt.viewPos;
                float3 p2 = Lgt.viewTarget;
                float3 p1 = ReconstructSplineMid(Lgt);
                float uCurve = saturate(diskSample.x * 0.5 + 0.5);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    emitterPos = EvalSplinePoint(p0, p1, p2, Lgt.gobo, uCurve);
                }
                else
                {
                    emitterPos = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.5);
                }
            }
            else if (Lgt.type == 7)
            {
                // V-Ray Plane Light: stochastic uniform area sampling across the 3D rectangle!
                float3 planeN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
                float  halfW  = max(Lgt.size * 0.5, 0.06);
                float  halfH  = max((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06);
                float3 uP, vP;
                BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);
                float3 closePt = ClosestPointOnRect(viewPos, Lgt.viewPos, uP, vP, halfW, halfH);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 rectRand = Lgt.viewPos + uP * (diskSample.x * halfW) + vP * (diskSample.y * halfH);
                    emitterPos = lerp(closePt, rectRand, saturate(0.50 + 0.45 * perLightPenumbra));
                }
                else
                {
                    emitterPos = closePt;
                }
            }
            else if (Lgt.type == 9)
            {
                // Type 9: 3D Spiral / Helix Neon Light — C1-continuous blended emitter + local penumbra disk
                // (zero Voronoi diagonal shadow seam at any zoom/FOV!)
                float R0    = clamp(Lgt.size, 0.08, 3.5);
                float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
                float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
                float tubeR, worldPhase;
                UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);
                float3 smoothPt = ClosestPointOnHelixToPoint(viewPos, normal, Lgt.viewPos, Lgt.viewTarget, R0, taper, turns, Lgt.gobo, worldPhase);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 toC = normalize(smoothPt - viewPos + 1e-5);
                    float3 uT, vT;
                    BuildChordBasis(toC, uT, vT);
                    float jitR = clamp(max(tubeR * 2.2, 0.08), 0.06, 0.35) * perLightPenumbra;
                    emitterPos = smoothPt + (uT * diskSample.x + vT * diskSample.y) * jitR;
                }
                else
                {
                    emitterPos = smoothPt;
                }
            }
            else if (Lgt.type == 10)
            {
                // Type 10: 3D Sphere / Neon Orb Light — true spherical disk penumbra proportional to Sphere Radius
                float sphereR = clamp(Lgt.size, 0.03, 2.50);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 toCenter = normalize(Lgt.viewPos - viewPos + 1e-5);
                    float3 uS, vS;
                    BuildChordBasis(toCenter, uS, vS);
                    float emitterR = sphereR * clamp(perLightPenumbra, 0.10, 1.35);
                    emitterPos = Lgt.viewPos + (uS * diskSample.x + vS * diskSample.y) * emitterR;
                }
            }
            else if (enableProg && perLightPenumbra > 0.002)
            {
                float3 toCenter  = normalize(Lgt.viewPos - viewPos + 1e-5);
                float3 upRef     = (abs(toCenter.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
                float3 tangent   = normalize(cross(upRef, toCenter));
                float3 bitangent = cross(toCenter, tangent);

                float typeMult = (Lgt.type == 0) ? 0.55 : ((Lgt.type == 1) ? 0.28 : 0.22);
                float emitterR = Lgt.size * typeMult * perLightPenumbra;
                emitterPos += (tangent * diskSample.x + bitangent * diskSample.y) * emitterR;
            }

            float3 diff = emitterPos - viewPos;
            float dist  = length(diff);
            toLight = diff / max(dist, 1e-4);
            maxDist = min(maxDist, dist);
        }

        if (dot(normal, toLight) < -0.82)
            return 1.0;

        float NdotL_ray    = saturate(dot(normal, toLight));
        float grazingScale = lerp(2.6, 1.0, smoothstep(0.0, 0.42, NdotL_ray));
        float baseBias     = GetShadowBias();
        float baseThick    = GetShadowThickness();
        float pxWorld      = GetPixelWorldSize(viewPos.z);
        float occlusion    = 0.0;

        // --------------------------------------------------------------------
        //  STAGE A: 4-Step Ultra-Tight Micro-Contact Pass (0.5cm .. 9.5cm)
        //  Pins fine shadows directly to nose, eyes, hair bangs, collars & fingers
        // --------------------------------------------------------------------
        float microMaxDist = min(maxDist, 0.095);
        if (microMaxDist > 0.012 && NdotL_ray > 0.04)
        {
            float  microThick  = clamp(baseThick * 0.34, 0.014, 0.075);
            float  microPxOff  = min(pxWorld * 0.65 * grazingScale, 0.010);
            float  microPxBias = min(pxWorld * 0.85 * grazingScale, microThick * 0.30);
            float3 microOrigin = viewPos + normal * (baseBias * 0.28 * max(viewPos.z * 0.07, 0.08) * grazingScale + microPxOff);
            float  microBias   = max((0.0018 + baseBias * 0.08) * lerp(1.8, 1.0, smoothstep(0.0, 0.40, NdotL_ray)), microPxBias);

            [unroll]
            for (int m = 0; m < 4; ++m)
            {
                float mu = (float(m) + rayJitter) * 0.25;
                float mt = microMaxDist * lerp(mu, mu * mu, 0.55);
                float3 mPos = microOrigin + toLight * mt;
                float2 mUV  = ViewPosToUVFast(mPos, tanHalfFov);

                if (mPos.z > 0.05 && all(mUV >= 0.0) && all(mUV <= 1.0))
                {
                    float mSceneZ = ReShade::GetLinearizedDepth(mUV) * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale;
                    float mDeltaZ = mPos.z - mSceneZ;
                    float mLocalB = microBias + mt * 0.018;

                    if (mDeltaZ > mLocalB && mDeltaZ < microThick)
                    {
                        float eIn  = smoothstep(mLocalB, mLocalB * 2.2 + 0.0025, mDeltaZ);
                        float eOut = 1.0 - smoothstep(microThick * 0.55, microThick, mDeltaZ);
                        float eFad = ComputeScreenEdgeFade(mUV);
                        occlusion  = max(occlusion, eIn * eOut * eFad);
                    }
                }
            }
        }

        // --------------------------------------------------------------------
        //  STAGE B: Main Quadratic Raymarch + 3-Step Binary Search Refinement
        // --------------------------------------------------------------------
        if (occlusion < 0.99)
        {
            float  mainPxOff   = min(pxWorld * 1.10 * grazingScale, 0.024);
            float  mainPxBias  = min(pxWorld * 1.25 * grazingScale, baseThick * 0.32);
            float3 rayOrigin   = viewPos + normal * (baseBias * max(viewPos.z * 0.10, 0.16) * grazingScale + mainPxOff);
            int    steps       = GetShadowSteps();
            float  invSteps    = rcp(float(max(steps, 1)));
            float  softFactor  = clamp(Lgt.size * 0.20 * max(Lgt.shadowSoftness, 0.15), 0.03, 0.55);
            float  castGrowth  = max(softFactor, 0.24);
            float  maxCastThk  = max(baseThick * 2.6, 0.55);
            float  prevT       = 0.0;

            [loop]
            for (int i = 0; i < HSL_MAX_STEPS; ++i)
            {
                if (i >= steps)
                    break;

                float u = (float(i) + rayJitter) * invSteps;
                float t = maxDist * lerp(u, u * u, 0.52);
                float3 samplePos = rayOrigin + toLight * t;

                if (samplePos.z <= 0.05)
                    break;

                float2 sampleUV = ViewPosToUVFast(samplePos, tanHalfFov);
                if (any(sampleUV < 0.0) || any(sampleUV > 1.0))
                    break;

                float sceneDepthLinear = ReShade::GetLinearizedDepth(sampleUV);
                float sceneZ = sceneDepthLinear * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale;
                float deltaZ = samplePos.z - sceneZ;

                float nearMask   = smoothstep(0.0, 0.22, t);
                float localBias  = max((lerp(0.0042, 0.0078, nearMask) + t * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                float localThick = lerp(baseThick * 0.42, min(baseThick * (1.0 + t * castGrowth), maxCastThk), nearMask);

                if (deltaZ > localBias && deltaZ < localThick)
                {
                    // 3-Step Binary Search Refinement between [prevT .. t] for razor-clean thin-object contacts
                    float tLo = prevT;
                    float tHi = t;
                    float bestDeltaZ = deltaZ;
                    float bestT      = t;
                    float2 bestUV    = sampleUV;

                    [unroll]
                    for (int b = 0; b < 3; ++b)
                    {
                        float tMid = 0.5 * (tLo + tHi);
                        float3 midPos = rayOrigin + toLight * tMid;
                        float2 midUV  = ViewPosToUVFast(midPos, tanHalfFov);
                        bool inBounds = (midPos.z > 0.05) && all(midUV >= 0.0) && all(midUV <= 1.0);
                        float midZ    = inBounds ? (ReShade::GetLinearizedDepth(midUV) * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale) : (midPos.z + 10.0);
                        float midDZ   = midPos.z - midZ;
                        float midNear = smoothstep(0.0, 0.22, tMid);
                        float midBias = max((lerp(0.0042, 0.0078, midNear) + tMid * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                        float midThk  = lerp(baseThick * 0.42, min(baseThick * (1.0 + tMid * castGrowth), maxCastThk), midNear);

                        if (midDZ > midBias && midDZ < midThk)
                        {
                            tHi = tMid;
                            bestDeltaZ = midDZ;
                            bestT      = tMid;
                            bestUV     = midUV;
                        }
                        else
                        {
                            tLo = tMid;
                        }
                    }

                    float bNear  = smoothstep(0.0, 0.22, bestT);
                    float bBias  = max((lerp(0.0042, 0.0078, bNear) + bestT * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                    float bThick = lerp(baseThick * 0.42, min(baseThick * (1.0 + bestT * castGrowth), maxCastThk), bNear);

                    float enterSpan = lerp(0.0035, 0.009, bNear);
                    float enterFade = smoothstep(bBias, bBias * 2.0 + enterSpan, bestDeltaZ);
                    float exitFade  = 1.0 - smoothstep(bThick * 0.68, bThick, bestDeltaZ);
                    float distFade  = 1.0 - smoothstep(maxDist * 0.78, maxDist, bestT);
                    float edgeFade  = ComputeScreenEdgeFade(bestUV);
                    occlusion = max(occlusion, enterFade * exitFade * distFade * edgeFade);
                    if (occlusion >= 0.99)
                        break;
                }

                prevT = t;
            }
        }

        return saturate(1.0 - occlusion * effStrength);
    }

    // ========================================================================
    //  STUDIO LIGHT EVALUATION (Softbox / Spotlight / Point / Directional + SSS)
    // ========================================================================
    float3 ViewDirToWorld(float3 vd)
    {
        if (HSB_CamRight.w > 0.5)
            return normalize(HSB_CamRight.xyz * vd.x + HSB_CamUp.xyz * vd.y + HSB_CamFwd.xyz * vd.z + 1e-6);
        return normalize(vd + 1e-6);
    }

    // 360-degree World-Space Rotating Disco Mirror Ball projection (used on Sphere Light Style 3)
    float3 EvaluateDiscoSphere360(float3 viewDirFromLight)
    {
        float  animT = GetStudioAnimTime();
        float3 wDir  = ViewDirToWorld(viewDirFromLight);
        float  theta = asin(clamp(wDir.y, -0.999, 0.999)); // -PI/2 .. +PI/2
        float  phi   = atan2(wDir.z, wDir.x) + animT * 0.32; // Smooth World-Space Y spin (auto-freezes during Stacked DoF!)

        float rows = 14.0;
        float rowF = (theta / HSL_PI + 0.5) * rows;
        float rowI = floor(rowF);
        float rowC = (rowI + 0.5) / rows - 0.5;
        float cols = max(floor(28.0 * cos(rowC * HSL_PI)), 6.0);
        float colF = frac(phi / (2.0 * HSL_PI)) * cols;
        float colI = floor(colF);

        float2 cell = float2(colI, rowI);
        float2 f    = float2(frac(colF), frac(rowF)) - 0.5;

        float h1 = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
        float h2 = frac(sin(dot(cell, float2(269.5, 183.3))) * 43758.5453);

        // Crisp square mirror-tile reflections scattered cleanly across all 360 degrees
        float2 jitter = (float2(h1, h2) - 0.5) * 0.24;
        float2 dTile  = abs(f - jitter);
        float  sq     = max(dTile.x, dTile.y);
        float  tile   = (1.0 - smoothstep(0.16, 0.26, sq)) * step(0.24, h1);

        float shimmer = 0.75 + 0.25 * sin(animT * 2.4 + h2 * 18.85);
        float hue     = frac(h2 + animT * 0.04);
        float3 prism  = saturate(abs(frac(hue + float3(0.0, 0.6667, 0.3333)) * 6.0 - 3.0) - 1.0);
        float3 spotCol = lerp(float3(1.0, 0.98, 0.96), prism * 1.40, 0.72);
        return spotCol * (tile * shimmer * 1.65);
    }

    float3 EvaluateGobo(float3 lightToPixel, float3 spotDir, int goboType, float coneCos)
    {
        if (goboType == 0)
            return float3(1.0, 1.0, 1.0);

        // Lock Gobo projection basis to 3D World Space so orbiting/tilting the camera NEVER spins the Gobo!
        float3 wSpot  = ViewDirToWorld(spotDir);
        float3 wRay   = ViewDirToWorld(lightToPixel);
        float3 upRef  = (abs(wSpot.y) > 0.98) ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
        float3 right  = normalize(cross(upRef, wSpot));
        float3 up     = cross(wSpot, right);

        float projZ = max(dot(wRay, wSpot), 1e-4);
        float2 p = float2(dot(wRay, right), dot(wRay, up)) / projZ;
        float maxR = sqrt(max(1.0 - coneCos * coneCos, 1e-4)) / max(coneCos, 1e-4);
        float2 pn = p / max(maxR, 1e-4); // Normalized [-1..1] across spotlight cone

        switch (goboType)
        {
        case 1: // Window Blinds
            return smoothstep(-0.2, 0.25, sin(pn.y * 20.0)).xxx;
        case 2: // Vertical Slats
            return smoothstep(-0.2, 0.25, sin(pn.x * 20.0)).xxx;
        case 3: // Studio Ring
        {
            float rn = length(pn);
            return (smoothstep(0.25, 0.45, rn) * (1.0 - smoothstep(0.75, 0.98, rn))).xxx;
        }
        case 4: // Window Pane (Cross)
        {
            float frameX = 1.0 - smoothstep(0.70, 0.78, abs(pn.x));
            float frameY = 1.0 - smoothstep(0.70, 0.78, abs(pn.y));
            float barX   = smoothstep(0.055, 0.095, abs(pn.x));
            float barY   = smoothstep(0.055, 0.095, abs(pn.y));
            return (frameX * frameY * barX * barY).xxx;
        }
        case 5: // Cathedral Arch
        {
            float ax = abs(pn.x);
            float archTop = 0.86 - 0.88 * pow(saturate(ax / 0.72), 1.65);
            float inArch = (1.0 - smoothstep(0.66, 0.73, ax))
                         * smoothstep(-0.80, -0.72, pn.y)
                         * (1.0 - smoothstep(archTop - 0.06, archTop + 0.02, pn.y));
            float mullionV = smoothstep(0.032, 0.062, abs(ax - 0.23));
            float transomH = smoothstep(0.032, 0.062, abs(pn.y + 0.14));
            float roseRing = smoothstep(0.030, 0.058, abs(length(pn - float2(0.0, 0.26)) - 0.19));
            return (inArch * mullionV * transomH * roseRing).xxx;
        }
        case 6: // Dappled Foliage (Komorebi tree canopy)
        {
            float2 q1 = pn * 5.2;
            float2 q2 = float2(pn.x * 0.435 - pn.y * 0.900, pn.x * 0.900 + pn.y * 0.435) * 7.8;
            float2 q3 = float2(pn.x * -0.675 - pn.y * 0.738, pn.x * 0.738 - pn.y * 0.675) * 11.4;
            float n1 = sin(q1.x) * cos(q1.y);
            float n2 = sin(q2.x + 1.3) * cos(q2.y - 0.7);
            float n3 = sin(q3.x - 2.1) * cos(q3.y + 1.8);
            float canopy = n1 * 0.50 + n2 * 0.34 + n3 * 0.16;
            return smoothstep(-0.18, 0.32, canopy).xxx;
        }
        case 7: // Palm Fronds
        {
            float u = (pn.x * 0.766 + pn.y * 0.643);
            float v = (-pn.x * 0.643 + pn.y * 0.766);
            float curve = v - 0.28 * u * u;
            float stem  = smoothstep(0.035, 0.075, abs(curve));
            float blade = smoothstep(-0.22, 0.26, sin((u * 13.5 - abs(curve) * 6.5) * 1.4));
            float frondMask = smoothstep(0.62, 0.22, abs(curve));
            return lerp(1.0, stem * (0.18 + 0.82 * blade), frondMask).xxx;
        }
        case 8: // Diamond Lattice
        {
            float d1 = abs(sin((pn.x + pn.y) * 9.5));
            float d2 = abs(sin((pn.x - pn.y) * 9.5));
            return smoothstep(0.18, 0.34, min(d1, d2)).xxx;
        }
        case 9: // Perforated Dots
        {
            float2 cell = frac(pn * 3.1 + 0.5) - 0.5;
            float d = length(cell);
            return (1.0 - smoothstep(0.24, 0.33, d)).xxx;
        }
        case 10: // Radial Sunburst
        {
            float ang = atan2(pn.y, pn.x);
            float rays = smoothstep(-0.18, 0.24, sin(ang * 10.0));
            float hub = 1.0 - smoothstep(0.12, 0.24, length(pn));
            return max(rays, hub).xxx;
        }
        case 11: // Stained Glass (Cathedral Jewel-Tone RGB Kaca Patri)
        {
            float ax = abs(pn.x);
            float archTop = 0.88 - 0.86 * pow(saturate(ax / 0.76), 1.65);
            float inArch = (1.0 - smoothstep(0.70, 0.77, ax))
                         * smoothstep(-0.82, -0.74, pn.y)
                         * (1.0 - smoothstep(archTop - 0.05, archTop + 0.02, pn.y));
            if (inArch <= 0.001)
                return float3(0.0, 0.0, 0.0);

            float mulV = smoothstep(0.024, 0.048, abs(ax - 0.25));
            float traH = smoothstep(0.024, 0.048, abs(pn.y + 0.08));
            float q1   = abs(sin((pn.x + pn.y) * 14.0));
            float q2   = abs(sin((pn.x - pn.y) * 14.0));
            float leadGrid = lerp(0.28, 1.0, smoothstep(0.06, 0.16, min(q1, q2)));

            float2 rp = pn - float2(0.0, 0.28);
            float  rr = length(rp);
            float  ra = atan2(rp.y, rp.x);
            float  roseMask = 1.0 - smoothstep(0.22, 0.25, rr);
            float  roseRim  = smoothstep(0.022, 0.042, abs(rr - 0.24)) * smoothstep(0.018, 0.036, abs(rr - 0.09));
            float  roseSpoke = smoothstep(0.06, 0.16, abs(sin(ra * 4.0)));

            float3 colRuby     = float3(1.15, 0.14, 0.22);
            float3 colSapphire = float3(0.14, 0.42, 1.20);
            float3 colGold     = float3(1.20, 0.82, 0.16);
            float3 colEmerald  = float3(0.16, 0.96, 0.48);
            float3 colAmethyst = float3(0.84, 0.24, 1.15);

            float alt = step(0.0, sin((pn.x + pn.y) * 7.0) * sin((pn.x - pn.y) * 7.0));
            float3 panelCol = (ax < 0.25)
                ? lerp(colRuby, colGold, alt * 0.72)
                : ((pn.x < 0.0) ? lerp(colSapphire, colAmethyst, alt * 0.65) : lerp(colEmerald, colSapphire, alt * 0.55));
            if (pn.y < -0.08)
                panelCol = lerp(panelCol, colGold, 0.22 * alt);

            float petalIdx = frac((ra / 6.2831853) * 4.0 + 0.5);
            float3 roseCol = (rr < 0.09)
                ? colGold
                : ((petalIdx < 0.5) ? colRuby : colSapphire);

            float3 glassCol = lerp(panelCol * mulV * traH * leadGrid, roseCol * roseSpoke, roseMask);
            return glassCol * (inArch * roseRim);
        }
        case 12: // Disco Ball (Rotating Prismatic Mirror-Ball Facets)
        {
            float animT = GetStudioAnimTime();
            float ang = animT * 0.26;
            float ca = cos(ang);
            float sa = sin(ang);
            float2 rp = float2(pn.x * ca - pn.y * sa, pn.x * sa + pn.y * ca);

            float2 grid = rp * 6.8;
            float2 cell = floor(grid);
            float2 f    = frac(grid) - 0.5;

            float h1 = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
            float h2 = frac(sin(dot(cell, float2(269.5, 183.3))) * 43758.5453);

            float2 jitter = (float2(h1, h2) - 0.5) * 0.28;
            float2 dTile  = abs(f - jitter);
            float  sq     = max(dTile.x, dTile.y);
            float  tile   = (1.0 - smoothstep(0.14, 0.25, sq)) * step(0.28, h1);

            float shimmer = 0.72 + 0.28 * sin(animT * 2.2 + h2 * 18.85);
            float hue = frac(h2 + animT * 0.04);
            float3 prism = saturate(abs(frac(hue + float3(0.0, 0.6667, 0.3333)) * 6.0 - 3.0) - 1.0);
            float3 facetCol = lerp(float3(1.0, 0.98, 0.95), prism * 1.35, 0.78);
            return facetCol * (tile * shimmer * 1.45);
        }
        default:
            return float3(1.0, 1.0, 1.0);
        }
    }

    // Height-Correlated Smith GGX Visibility Function (Heitz 2014 / Frostbite / UE4 PBR)
    float Vis_SmithGGXCorrelated(float NdotV, float NdotL, float alpha)
    {
        float a2   = alpha * alpha;
        float nv   = max(NdotV, 0.001);
        float nl   = max(NdotL, 0.001);
        float ggxV = nl * sqrt(nv * nv * (1.0 - a2) + a2);
        float ggxL = nv * sqrt(nl * nl * (1.0 - a2) + a2);
        return 0.5 / max(ggxV + ggxL, 1e-4);
    }

    float3 EvaluateStudioLight(
        float3 viewPos,
        float3 normal,
        float3 viewDir,
        float3 pseudoAlbedo,
        float  skinAffinity,
        float  pixelRoughness,
        float  pixelSpecMult,
        float  pixelMetallic,
        float  normalVar,
        float  hairEdgeFactor,
        ResolvedLight Lgt,
        float  shadowVis)
    {
        if (!Lgt.enabled || Lgt.intensity <= 0.001)
            return float3(0.0, 0.0, 0.0);

        float3 lightColor = SRGBToLinear(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint);

        float3 L;
        float attenuation = 1.0;
        float dist = 1.0;
        float3 R = reflect(-viewDir, normal);
        float3 specL = float3(0.0, 0.0, -1.0);
        bool   customSpec = false;
        float  customRadius = 0.08;
        float  areaWrapBoost = 0.0;

        switch (Lgt.type)
        {
        case 3:
            L = normalize(Lgt.viewTarget + 1e-5);
            break;
        case 4:
        {
            // Type 4: 3D Tube / LED Bar Light (Segment A -> B)
            float3 segA = Lgt.viewPos;
            float3 segB = Lgt.viewTarget;
            float  segLen = length(segB - segA);
            float  tubeR  = clamp(Lgt.size, 0.02, 0.60);

            float3 closePt = ClosestPointOnSeg(viewPos, segA, segB);
            float3 diff = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float lenFactor = 1.0 + clamp(segLen * 0.22, 0.0, 0.75);
            float effR = max(tubeR, 0.15);
            float invSq = lenFactor / (1.0 + (dist * dist) / (effR * effR + 1.35));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((tubeR + segLen * 0.22) / max(dist + 0.5, 0.5) * 0.38);

            float tRay, dSq;
            float3 rayPt = ClosestPointOnSegToRay(viewPos, R, segA, segB, tRay, dSq);
            float3 toRayPt = rayPt - viewPos;
            float  projR = max(dot(toRayPt, R), 0.0);
            float3 centerToRay = projR * R - toRayPt;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toRayPt + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
            break;
        }
        case 5:
        {
            // Type 5: 3D Ring Light (Halo + Circular Eye Catchlight)
            float3 ringC = Lgt.viewPos;
            float3 ringN = normalize(Lgt.viewTarget - ringC + 1e-5);
            float  ringR = clamp(Lgt.size, 0.12, 3.00);
            float  tubeR = clamp(Lgt.extraParam > 0.005 ? Lgt.extraParam : 0.05, 0.015, 0.35);

            float3 closePt = ClosestPointOnRing(viewPos, ringC, ringN, ringR);
            float3 toClose = closePt - viewPos;
            float  dClose  = length(toClose);
            float3 toCtr   = ringC - viewPos;
            float  dCtr    = length(toCtr);
            dist = lerp(dClose, dCtr, 0.28);
            L = normalize(lerp(toClose / max(dClose, 1e-4), toCtr / max(dCtr, 1e-4), 0.25) + 1e-5);

            float effR = max(ringR * 0.65, 0.22);
            float invSq = 1.15 / (1.0 + (dist * dist) / (effR * effR + 1.55));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate(ringR / max(dist + 0.45, 0.45) * 0.45);

            float denom = dot(R, ringN);
            float3 specPt = closePt;
            if (abs(denom) > 1e-4)
            {
                float tPlane = dot(ringC - viewPos, ringN) / denom;
                if (tPlane > 0.0)
                {
                    float3 hitPlane = viewPos + R * tPlane;
                    specPt = ClosestPointOnRing(hitPlane, ringC, ringN, ringR);
                }
            }
            float3 toSpec = specPt - viewPos;
            float  projR = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
            break;
        }
        case 6:
        {
            // Type 6: 3D Curved Spline Light (Arch / S-Curve / Halo Loop)
            float3 p0 = Lgt.viewPos;
            float3 p2 = Lgt.viewTarget;
            float3 p1 = ReconstructSplineMid(Lgt);
            float  tubeR = clamp(Lgt.size, 0.02, 0.60);

            float3 prevPt = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
            float3 bestDiffPt = prevPt;
            float  bestDiffD2 = 1e12;
            float3 bestSpecPt = prevPt;
            float  bestSpecD2 = 1e12;
            float  curveLen   = 0.0;

            [unroll]
            for (int s = 1; s <= 6; ++s)
            {
                float tCurve = float(s) / 6.0;
                float3 curPt = EvalSplinePoint(p0, p1, p2, Lgt.gobo, tCurve);
                curveLen += length(curPt - prevPt);

                float3 cDiff = ClosestPointOnSeg(viewPos, prevPt, curPt);
                float3 dVec  = cDiff - viewPos;
                float  d2    = dot(dVec, dVec);
                if (d2 < bestDiffD2)
                {
                    bestDiffD2 = d2;
                    bestDiffPt = cDiff;
                }

                float tRay, rD2;
                float3 cSpec = ClosestPointOnSegToRay(viewPos, R, prevPt, curPt, tRay, rD2);
                if (rD2 < bestSpecD2)
                {
                    bestSpecD2 = rD2;
                    bestSpecPt = cSpec;
                }

                prevPt = curPt;
            }

            float3 diff = bestDiffPt - viewPos;
            dist = sqrt(max(bestDiffD2, 1e-8));
            L = diff / max(dist, 1e-4);

            float lenFactor = 1.0 + clamp(curveLen * 0.18, 0.0, 0.85);
            float effR = max(tubeR, 0.16);
            float invSq = lenFactor / (1.0 + (dist * dist) / (effR * effR + 1.45));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((tubeR + curveLen * 0.18) / max(dist + 0.5, 0.5) * 0.42);

            float3 toSpec = bestSpecPt - viewPos;
            float  projR = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
            break;
        }
        case 7:
        {
            // Type 7: V-Ray Plane Light (Oriented 3D Rectangular Softbox + Rectangular Catchlight!)
            float3 planeC = Lgt.viewPos;
            float3 planeN = normalize(Lgt.viewTarget - planeC + 1e-5);
            float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
            float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
            float3 uP, vP;
            BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);

            float3 planeToPx = viewPos - planeC;
            float  frontSign = dot(planeToPx, planeN);
            float  sideGate  = (Lgt.gobo == 1) ? 1.0 : smoothstep(-0.08, 0.16, frontSign / max(length(planeToPx), 0.1));

            float3 closePt = ClosestPointOnRect(viewPos, planeC, uP, vP, halfW, halfH);
            float3 diff    = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float emitCos = (Lgt.gobo == 1) ? abs(dot(-L, planeN)) : saturate(dot(-L, planeN));
            float emitFalloff = lerp(0.35, 1.0, pow(saturate(emitCos), 0.65));

            float eqRad = sqrt(halfW * halfH);
            float areaGain = 1.0 + clamp(eqRad * 0.30, 0.0, 0.75);
            float invSq = areaGain / (1.0 + (dist * dist) / (eqRad * eqRad + 1.40));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade * sideGate * emitFalloff;
            areaWrapBoost = saturate(eqRad / max(dist + 0.45, 0.45) * 0.52);

            float denom = dot(R, planeN);
            float3 specPt = closePt;
            if (abs(denom) > 1e-4)
            {
                float tPlane = dot(planeC - viewPos, planeN) / denom;
                if (tPlane > 0.0)
                    specPt = ClosestPointOnRect(viewPos + R * tPlane, planeC, uP, vP, halfW, halfH);
            }
            specL = normalize(specPt - viewPos + 1e-5);
            customSpec = true;
            customRadius = clamp(min(halfW, halfH) * 0.45, 0.04, 0.45);
            break;
        }
        case 8:
        {
            // Type 8: IES Photometric Light (Real IESNA LM-63 Polar Profile!)
            float3 diff = Lgt.viewPos - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float3 aimDir = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  cosTheta = dot(-L, aimDir);
            float  iesProfile = SampleIesProfile(Lgt.gobo, cosTheta);

            float effR = max(Lgt.size, 0.15);
            float invSq = 1.25 / (1.0 + (dist * dist) / (effR * effR + 2.65));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade * iesProfile;
            break;
        }
        case 9:
        {
            // Type 9: 3D Spiral / Helix Neon Light (Single / Double DNA / Tapered Vortex)
            float R0    = clamp(Lgt.size, 0.08, 3.5);
            float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
            float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
            float tubeR, worldPhase;
            UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);

            float3 closePt = ClosestPointOnHelixToPoint(viewPos, normal, Lgt.viewPos, Lgt.viewTarget, R0, taper, turns, Lgt.gobo, worldPhase);
            float3 diff = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float effR = max(R0 * 0.55, 0.22);
            float strandBoost = (Lgt.gobo == 1) ? 1.32 : 1.12;
            float invSq = strandBoost / (1.0 + (dist * dist) / (effR * effR + 1.45));
            float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((R0 * 0.80 + tubeR) / max(dist + 0.35, 0.35) * 0.55);

            float3 toSpec = closePt - viewPos;
            float  projR  = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay   = length(centerToRay);
            float  tSoft = (tubeR * 1.6) / sqrt(distToRay * distToRay + tubeR * tubeR * 2.56 + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
            break;
        }
        case 10:
        {
            // Type 10: Analytical 3D Sphere Area Light (Karis Representative Point + Spherical Wrap!)
            float  sphereR    = clamp(Lgt.size, 0.03, 2.50);
            float3 toSphere   = Lgt.viewPos - viewPos;
            float  centerDist = length(toSphere);
            L = toSphere / max(centerDist, 1e-4);

            dist = max(centerDist - sphereR * 0.72, 0.04);
            float areaGain  = 1.0 + clamp(sphereR * 0.45, 0.0, 0.85);
            float invSq     = areaGain / (1.0 + (dist * dist) / (sphereR * sphereR + 1.15));
            float rangeFade = saturate(1.0 - Pow4(centerDist / max(Lgt.range, 0.1)));
            attenuation     = invSq * rangeFade * rangeFade;
            areaWrapBoost   = saturate(sphereR / max(centerDist + 0.25, 0.25) * 0.68);

            float3 centerToRay = max(dot(toSphere, R), 0.0) * R - toSphere;
            float  distToRay   = length(centerToRay);
            float  tSoft       = sphereR / max(distToRay, sphereR + 1e-4);
            specL = normalize(toSphere + centerToRay * tSoft + 1e-5);
            customSpec   = true;
            customRadius = clamp(sphereR, 0.04, 0.65);

            [branch]
            if (Lgt.gobo == 3)
            {
                float3 discoRgb = EvaluateDiscoSphere360(-L);
                lightColor *= (float3(0.06, 0.06, 0.08) + discoRgb);
            }
            break;
        }
        default:
        {
            float3 diff = Lgt.viewPos - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            [branch]
            if (Lgt.type == 1)
            {
                float effR = max(Lgt.size, 0.25);
                float lensFocus = clamp(35.0 / max(Lgt.spotAngle, 12.0), 0.75, 1.85);
                float spotGain = lerp(1.0, 1.55, saturate((lensFocus - 0.75) / 1.10));
                float invSq = spotGain / (1.0 + (dist * dist) / (effR * effR + 3.60));
                float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
                attenuation = invSq * rangeFade * rangeFade;
            }
            else
            {
                float effectiveSize = (Lgt.type == 0) ? max(Lgt.size, 0.2) : 0.25;
                float invSq = 1.0 / (1.0 + (dist * dist) / (effectiveSize * effectiveSize + 1.5));
                float rangeFade = saturate(1.0 - Pow4(dist / max(Lgt.range, 0.1)));
                attenuation = invSq * rangeFade * rangeFade;
            }
            break;
        }
        }

        [branch]
        if (Lgt.type == 1)
        {
            float3 spotDir = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float3 lightToPixel = -L;
            float cosTheta = dot(lightToPixel, spotDir);
            float clampedSpotAngle = clamp(Lgt.spotAngle, 3.0, 88.0);
            float outerCos = cos(radians(clampedSpotAngle));
            float innerCos = cos(radians(clampedSpotAngle * (1.0 - saturate(Lgt.spotSoftness) * 0.85)));
            float cone = smoothstep(outerCos, max(innerCos, outerCos + 1e-4), cosTheta);
            float3 goboRgb = EvaluateGobo(lightToPixel, spotDir, Lgt.gobo, outerCos);
            lightColor *= goboRgb;
            float goboPeak = max(goboRgb.r, max(goboRgb.g, goboRgb.b));
            attenuation *= cone * step(1e-4, goboPeak);
        }

        if (attenuation <= 1e-4)
            return float3(0.0, 0.0, 0.0);

        float NdotL = dot(normal, L);
        float NdotV = saturate(dot(normal, viewDir));
        float backOcc = GetBacklightOcclusion();

        float backness = smoothstep(0.05, 0.55, -dot(L, viewDir));
        float silhouetteAllow = pow(saturate(1.0 - NdotV * 1.15), 1.35);
        float backGate = lerp(1.0, silhouetteAllow, backness * backOcc);

        float baseWrap  = GetWrapDiffuse() * (0.18 + 1.55 * Lgt.wrapSoftness);
        float areaWrap  = (Lgt.type == 0)
            ? saturate(Lgt.size / max(dist + 0.5, 0.5) * 0.35 * (0.35 + 0.85 * Lgt.wrapSoftness))
            : (areaWrapBoost * (0.40 + 0.85 * Lgt.wrapSoftness));
        float totalWrap = saturate(baseWrap + areaWrap) * (1.0 - backness * 0.90 * backOcc);

        float diffuseFactor = saturate((NdotL + totalWrap) / (1.0 + totalWrap));
        diffuseFactor = pow(diffuseFactor, lerp(1.30, 1.02, Lgt.wrapSoftness));

        float3 sssTerm = float3(0.0, 0.0, 0.0);
        float sssStr = GetSkinSSSStrength();
        [branch]
        if (sssStr > 0.001)
        {
            float sssDist = (NdotL - 0.08) / 0.32;
            float sssBand = exp(-(sssDist * sssDist)) * smoothstep(-0.22, 0.15, NdotL);
            float penumbraWarmth = 4.0 * shadowVis * (1.0 - shadowVis);
            float sssWeight = (sssBand * shadowVis + penumbraWarmth * saturate(NdotL + 0.20) * 0.45);
            float3 sssTint = SRGBToLinear(GetSkinSSSColor());
            sssTerm = pseudoAlbedo * sssTint * sssWeight * sssStr * skinAffinity * 0.50;
        }

        if (!customSpec)
            specL = L;
        float rough = clamp(pixelRoughness, 0.06, 0.98);
        float alpha = saturate(max(rough * rough, 0.025) + normalVar * 0.72 + hairEdgeFactor * 0.45);
        float alphaPrime = alpha;
        float areaNorm = 1.0;

        if (customSpec)
        {
            alphaPrime = saturate(alpha + max(customRadius, 0.04) / max(2.0 * dist, 0.40));
            areaNorm = (alpha * alpha) / max(alphaPrime * alphaPrime, 1e-4);
        }
        else if (Lgt.type == 0)
        {
            float3 diff = Lgt.viewPos - viewPos;
            float projR = max(dot(diff, R), 0.0);
            float3 centerToRay = projR * R - diff;
            float distToRay = length(centerToRay);

            float tSoft = Lgt.size / sqrt(distToRay * distToRay + Lgt.size * Lgt.size + 1e-4);
            float3 closestPoint = diff + centerToRay * tSoft;
            specL = normalize(closestPoint + 1e-5);

            alphaPrime = saturate(alpha + Lgt.size / max(2.0 * dist, 0.5));
            areaNorm = (alpha * alpha) / max(alphaPrime * alphaPrime, 1e-4);
        }

        float3 H     = normalize(specL + viewDir + 1e-5);
        float  NdotH = saturate(dot(normal, H));
        float  VdotH = saturate(dot(viewDir, H));
        float  LdotH = saturate(dot(specL, H));
        float  NdotL_spec = saturate(dot(normal, specL));

        // 1. GGX Microfacet Normal Distribution (D) with Karis Area-Light Normalization
        float a2    = alphaPrime * alphaPrime;
        float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
        float D     = (a2 * areaNorm) / (HSL_PI * denom * denom + 1e-5);

        // 2. Height-Correlated Smith GGX Visibility (V) * cosine irradiance NdotL
        float V = Vis_SmithGGXCorrelated(NdotV, NdotL_spec, alphaPrime) * NdotL_spec;

        // 3. Schlick Fresnel (F) with Dielectric (0.04) vs G-Buffer Metallic (tinted Albedo) split
        float3 dielectricF0 = lerp(float3(0.04, 0.04, 0.04), saturate(pseudoAlbedo * 0.12 + 0.03), 0.15);
        float3 F0           = lerp(dielectricF0, saturate(pseudoAlbedo * 1.18), pixelMetallic);
        float  fresnel5     = Pow5(1.0 - VdotH);
        float3 F            = F0 + (1.0 - F0) * fresnel5 * (1.0 - hairEdgeFactor * 0.90);

        float  specMask = smoothstep(-0.12, 0.32, NdotL) * (1.0 - hairEdgeFactor * 0.96);
        float  specCore = D * V * GetSpecularStrength() * pixelSpecMult * specMask * 1.15;
        float3 specularTerm = min(F * specCore, float3(2.10, 2.10, 2.10));

        // 4. Energy Conservation (kD = 1 - F) + Disney / Burley Roughness-Aware Diffuse
        float3 H_diff       = normalize(L + viewDir + 1e-5);
        float  LdotH_diff   = saturate(dot(L, H_diff));
        float  Fd90         = 0.5 + 2.0 * rough * LdotH_diff * LdotH_diff;
        float  lightScatter = 1.0 + (Fd90 - 1.0) * Pow5(1.0 - saturate(NdotL));
        float  viewScatter  = 1.0 + (Fd90 - 1.0) * Pow5(1.0 - NdotV);
        float  burleyMod    = clamp(lightScatter * viewScatter, 0.75, 1.32);
        float  pbrDiffuse   = diffuseFactor * lerp(1.0, burleyMod, 0.65);

        // Retain 28% base diffuse on metals so darkroom GPose scenes without IBL never crush armor black
        float3 kD          = saturate(1.0 - F) * (1.0 - pixelMetallic * 0.72);
        float3 diffuseTerm = kD * pseudoAlbedo * pbrDiffuse;

        return lightColor * Lgt.intensity * attenuation * backGate * (shadowVis * (diffuseTerm + specularTerm) + sssTerm);
    }

    // ========================================================================
    //  PASS 0A..0E — FULL-RES NORMAL RECONSTRUCTION + 4-PASS A-TROUS SMOOTHING
    // ========================================================================
    float4 SampleEffectiveNormal(float2 uv)
    {
        if ((HSB_HasGBuffer != 0 && HSB_CamRight.w > 0.5) || GetNormalSmoothRadius() <= 0.01)
            return tex2Dlod(sNormalRaw, float4(uv, 0, 0));
        return tex2Dlod(sNormalV, float4(uv, 0, 0));
    }

    float4 PS_Normals(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HSB_Active != 1)
        {
            discard;
        }

        float centerDepth = GetCleanDepth(uv);
        if (centerDepth >= GetSkyCutoff())
            return float4(0.0, 0.0, -1.0, centerDepth);

        float3 viewPos = GetViewPos(uv, centerDepth);
        float3 gbNormal;
        if (TrySampleGBufferViewNormal(uv, gbNormal))
            return float4(gbNormal, centerDepth);

        float3 normal  = ReconstructNormal(uv, centerDepth, viewPos);
        return float4(normal, centerDepth);
    }

    float4 AtrousNormalPass(sampler texSamp, float2 uv, float stridePx, float planeTightness)
    {
        [branch]
        if (HSB_Active != 1 || (HSB_HasGBuffer != 0 && HSB_CamRight.w > 0.5) || GetNormalSmoothRadius() <= 0.01)
        {
            discard;
        }

        float4 center = tex2Dlod(texSamp, float4(uv, 0, 0));
        float skyCut = GetSkyCutoff();
        if (center.a >= skyCut)
            return center;

        float  tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float3 centerN    = normalize(center.xyz + 1e-6);
        float  centerD    = center.a;
        float3 centerPos  = GetViewPosFast(uv, centerD, tanHalfFov);

        // FOV-aware projection auto-scale: bridges wide low-poly neck/cheek/arm facets
        // at close-up while shrinking stride cleanly at zoom-out so samples stay ON curved limbs!
        float effDist      = GetEffectiveProjDist(centerPos.z);
        float closeUpScale = clamp(2.20 / max(effDist, 0.65), 0.45, 2.25);
        float2 stepUV      = ReShade::PixelSize * stridePx * closeUpScale * GetResolutionScale();

        // Relaxed plane weight (capped vs centerPos.z to prevent cross-limb bleeding at wide FOV)
        float tolDist    = clamp(effDist, 0.45, max(centerPos.z * 1.45, 1.80));
        float planeScale = planeTightness / max(tolDist * 0.45, 0.45);
        float zSigmaInv  = 1.0 / max(tolDist * 0.028, 0.032);
        float normPower  = clamp(GetNormalEdgePreserve() * 0.65, 0.25, 4.5);

        float3 nSum = centerN * 0.20;
        float  wSum = 0.20;

        static const float2 offsets[8] = {
            float2(-1.0,  0.0), float2( 1.0,  0.0), float2( 0.0, -1.0), float2( 0.0,  1.0),
            float2(-1.0, -1.0), float2( 1.0, -1.0), float2(-1.0,  1.0), float2( 1.0,  1.0)
        };
        static const float kWeights[8] = {
            0.125, 0.125, 0.125, 0.125,
            0.0625, 0.0625, 0.0625, 0.0625
        };

        [unroll]
        for (int i = 0; i < 8; ++i)
        {
            float2 sampleUV = uv + offsets[i] * stepUV;
            float4 s = tex2Dlod(texSamp, float4(sampleUV, 0, 0));

            float skyMask = step(s.a, skyCut);

            float3 sN   = normalize(s.xyz + 1e-6);
            float3 sPos = GetViewPosFast(sampleUV, s.a, tanHalfFov);

            float planeDist = abs(dot(sPos - centerPos, centerN));
            float zDiffNorm = (sPos.z - centerPos.z) * zSigmaInv;
            float ndot      = dot(centerN, sN);

            float wPlane = exp(-planeDist * planeScale);
            float wDepth = exp(-zDiffNorm * zDiffNorm);
            // Smooth across 0..45° curved skin polygon seams, while blocking sharp ~90° hard corners
            float wCrease = smoothstep(0.25, 0.72, ndot);
            float wNorm   = pow(saturate(ndot * 0.5 + 0.5), normPower) * wCrease;

            float w = kWeights[i] * skyMask * wPlane * wDepth * wNorm;
            nSum += sN * w;
            wSum += w;
        }

        return float4(normalize(nSum / max(wSum, 1e-5)), centerD);
    }

    float4 PS_NormalAtrous1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalRaw, uv, 1.4 * GetNormalSmoothRadius(), 14.0); }
    float4 PS_NormalAtrous2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalH,   uv, 3.0 * GetNormalSmoothRadius(), 10.0); }
    float4 PS_NormalAtrous3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalV,   uv, 6.0 * GetNormalSmoothRadius(),  7.0); }
    float4 PS_NormalAtrous4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalH,   uv, 11.0 * GetNormalSmoothRadius(), 4.5); }

    // ========================================================================
    //  PASS 1 — 8-LIGHT STOCHASTIC CONTACT-HARDENING SHADOWS (MRT)
    // ========================================================================
    float2 SampleUnitDisk(float2 u)
    {
        float r = sqrt(saturate(u.x));
        float theta = u.y * (2.0 * HSL_PI);
        return float2(cos(theta), sin(theta)) * r;
    }

    void PS_Shadows(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oShadA : SV_Target0,
        out float4 oShadB : SV_Target1)
    {
        [branch]
        if (HSB_Active != 1 || (HSB_FeatureMask & 1) == 0)
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            discard;
        }

        // POINT-sampled clean depth from TexNormalRaw avoids bilinear silhouette bleeding & saves 5 depth taps
        float centerDepth = tex2Dlod(sNormalRawPt, float4(uv, 0, 0)).a;
        if (centerDepth >= GetSkyCutoff())
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            return;
        }

        float3 viewPos = GetViewPos(uv, centerDepth);
        float3 normal  = normalize(SampleEffectiveNormal(uv).xyz + 1e-6);

        float  tIdx  = GetEnableProgShadows() ? float(FrameCount % 256u) : 0.0;
        float  baseJ = IGN(pos.xy);
        float2 baseU = float2(IGN(pos.xy + float2(5.1, 13.7)), IGN(pos.xy + float2(29.3, 7.9)));
        float2 r2Off = tIdx * float2(0.7548776662, 0.5698402909);

        float s[8] = { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };
        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);

        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            ResolvedLight RL = ResolveLight(i);
            if (!RL.enabled || RL.shadowSlot < 0 || RL.shadowSlot >= 8 || RL.intensity <= 0.001)
                continue;

            int slot = RL.shadowSlot;
            float  rayJ = frac(baseJ + tIdx * 0.6180339887 + float(slot) * 0.125);
            float2 disk = SampleUnitDisk(frac(baseU + r2Off + float2(float(slot) * 0.193, float(slot) * 0.371)));
            s[slot] = TraceScreenSpaceShadow(viewPos, normal, RL, rayJ, disk);
        }

        oShadA = float4(s[0], s[1], s[2], s[3]);
        oShadB = float4(s[4], s[5], s[6], s[7]);
    }

    // ========================================================================
    //  PASS 2A & 2B — 8-CHANNEL PROGRESSIVE TEMPORAL ACCUMULATION (MRT)
    // ========================================================================
    void PS_ShadowTemporal(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oShadA : SV_Target0,
        out float4 oShadB : SV_Target1,
        out float4 oMeta  : SV_Target2)
    {
        [branch]
        if (HSB_Active != 1 || (HSB_FeatureMask & 1) == 0)
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            oMeta  = float4(0.0, 0.0, 0.0, 0.0);
            discard;
        }

        float4 currA    = tex2Dlod(sShadowRawA, float4(uv, 0, 0));
        float4 currB    = tex2Dlod(sShadowRawB, float4(uv, 0, 0));
        float  currD    = tex2Dlod(sNormalRawPt, float4(uv, 0, 0)).a;
        float  currLuma = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb));
        float  curHash  = HSB_StateHash;

        if (!GetEnableProgShadows() || currD >= GetSkyCutoff())
        {
            oShadA = currA;
            oShadB = currB;
            oMeta  = float4(currD, currLuma, 0.0, curHash);
            return;
        }

        float4 prevA    = tex2Dlod(sShadowHistA,    float4(uv, 0, 0));
        float4 prevB    = tex2Dlod(sShadowHistB,    float4(uv, 0, 0));
        float4 prevMeta = tex2Dlod(sShadowMetaHist, float4(uv, 0, 0));

        float prevD    = prevMeta.r;
        float prevLuma = prevMeta.g;
        float prevConf = prevMeta.b;
        float prevHash = prevMeta.a;

        float invD       = rcp(currD + 0.0015);
        float depthValid = 1.0 - smoothstep(0.002, 0.010, abs(currD - prevD) * invD);
        float lumaValid  = 1.0 - smoothstep(0.025, 0.120, abs(currLuma - prevLuma) / (max(currLuma, prevLuma) + 0.10));
        float hashValid  = step(abs(curHash - prevHash), 0.0005);

        float valid = depthValid * lumaValid * hashValid * step(0.0001, prevD);

        float maxF       = float(GetMaxAccumFrames());
        float prevFrames = prevConf * maxF * valid;
        float blend      = (prevFrames / (prevFrames + 1.0)) * valid;
        float newConf    = min(prevFrames + 1.0, maxF) / maxF;

        oShadA = lerp(currA, prevA, blend);
        oShadB = lerp(currB, prevB, blend);
        oMeta  = float4(currD, currLuma, newConf, curHash);
    }

    void PS_ShadowSaveHistory(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oHistA : SV_Target0,
        out float4 oHistB : SV_Target1,
        out float4 oMeta  : SV_Target2)
    {
        [branch]
        if (HSB_Active != 1 || (HSB_FeatureMask & 1) == 0 || !GetEnableProgShadows())
        {
            oHistA = float4(1.0, 1.0, 1.0, 1.0);
            oHistB = float4(1.0, 1.0, 1.0, 1.0);
            oMeta  = float4(0.0, 0.0, 0.0, 0.0);
            discard;
        }

        oHistA = tex2Dlod(sShadowAccumA,  float4(uv, 0, 0));
        oHistB = tex2Dlod(sShadowAccumB,  float4(uv, 0, 0));
        oMeta  = tex2Dlod(sShadowMetaCur, float4(uv, 0, 0));
    }

    // ========================================================================
    //  PASS 3A & 3B — ADAPTIVE PER-LIGHT DEPTH-AWARE BILATERAL BLUR (MRT)
    // ========================================================================
    void ComputeLightBlurMasks(out float4 maskA, out float4 maskB)
    {
        // Fast-path: use CPU/Bridge precomputed masks when provided (HSB_ShadowBlurMaskA.x >= 0)
        [branch]
        if (HSB_ShadowBlurMaskA.x >= 0.0)
        {
            maskA = HSB_ShadowBlurMaskA;
            maskB = HSB_ShadowBlurMaskB;
            return;
        }

        // Single-pass fallback for older bridge versions (1 loop instead of 8)
        float m[8]    = { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 };
        bool  seen[8] = { false, false, false, false, false, false, false, false };
        float penScale = GetPenumbraScale();
        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            int4 fl = HSB_Flags[i];
            int slot = fl.w;
            if (fl.x != 0 && slot >= 0 && slot < 8 && !seen[slot])
            {
                seen[slot] = true;
                float sz   = max(HSB_TgtSize[i].w, 0.05);
                float soft = clamp(HSB_ShadCfg[i].y, 0.0, 2.0);
                float typeMult = (fl.y == 0 || (fl.y >= 4 && fl.y <= 7)) ? 1.0 : ((fl.y == 1 || fl.y == 8) ? 0.65 : 0.55);
                float effPenumbra = max(sz, (fl.y >= 4 && fl.y <= 7) ? 0.45 : sz) * soft * typeMult * penScale;
                m[slot] = smoothstep(0.06, 0.55, effPenumbra);
            }
        }
        maskA = float4(m[0], m[1], m[2], m[3]);
        maskB = float4(m[4], m[5], m[6], m[7]);
    }

    void BilateralShadowBlurDual(
        sampler sampA,
        sampler sampB,
        float2 uv,
        float2 dir,
        out float4 outA,
        out float4 outB)
    {
        [branch]
        if (HSB_Active != 1 || (HSB_FeatureMask & 1) == 0)
        {
            outA = float4(1.0, 1.0, 1.0, 1.0);
            outB = float4(1.0, 1.0, 1.0, 1.0);
            discard;
        }

        float4 cA   = tex2Dlod(sampA, float4(uv, 0, 0));
        float4 cB   = tex2Dlod(sampB, float4(uv, 0, 0));
        float4 meta = tex2Dlod(sShadowMetaCur, float4(uv, 0, 0));
        float  cD   = meta.r;
        float  blurRad = GetShadowBlurRadius();

        if (blurRad <= 0.01 || cD >= GetSkyCutoff())
        {
            outA = cA;
            outB = cB;
            return;
        }

        float4 blurMaskA, blurMaskB;
        ComputeLightBlurMasks(blurMaskA, blurMaskB);

        if (all(blurMaskA < 0.01) && all(blurMaskB < 0.01))
        {
            outA = cA;
            outB = cB;
            return;
        }

        float conf = GetEnableProgShadows() ? meta.b : 0.0;
        float effRadius = blurRad * lerp(1.0, 0.48, conf);

        float3 cN = normalize(SampleEffectiveNormal(uv).xyz + 1e-6);

#if LUMIA_STUDIO_SHADOW_SCALE == 0
        // Match Half-Res physical penumbra blur reach when running in Full-Res shadow mode
        float2 texel = float2(2.0 / HSL_SHAD_W, 2.0 / HSL_SHAD_H) * effRadius * GetResolutionScale();
#else
        float2 texel = float2(1.0 / HSL_SHAD_W, 1.0 / HSL_SHAD_H) * effRadius * GetResolutionScale();
#endif
        float depthSharp = 55.0 / clamp(GetFovScale(), 0.65, 1.80);
        float4 sumA = cA;
        float4 sumB = cB;
        float  wSum = 1.0;

        static const float weights[4] = { 0.85, 0.60, 0.35, 0.15 };

        [unroll]
        for (int i = 1; i <= 4; ++i)
        {
            float2 off = dir * texel * float(i);
            float2 uvP = uv + off;
            float2 uvN = uv - off;

            float dP = tex2Dlod(sShadowMetaCur, float4(uvP, 0, 0)).r;
            float dN = tex2Dlod(sShadowMetaCur, float4(uvN, 0, 0)).r;

            // Normal-aware + Depth-aware bilateral weights (keeps 90° creases sharp while keeping curved skin smooth!)
            float3 nP = normalize(SampleEffectiveNormal(uvP).xyz + 1e-6);
            float3 nN = normalize(SampleEffectiveNormal(uvN).xyz + 1e-6);
            float wnP = smoothstep(0.24, 0.82, dot(cN, nP));
            float wnN = smoothstep(0.24, 0.82, dot(cN, nN));

            float wdP = exp(-abs(dP - cD) / max(cD, 1e-4) * depthSharp);
            float wdN = exp(-abs(dN - cD) / max(cD, 1e-4) * depthSharp);

            float wP = weights[i - 1] * wdP * wnP;
            float wN = weights[i - 1] * wdN * wnN;

            sumA += tex2Dlod(sampA, float4(uvP, 0, 0)) * wP + tex2Dlod(sampA, float4(uvN, 0, 0)) * wN;
            sumB += tex2Dlod(sampB, float4(uvP, 0, 0)) * wP + tex2Dlod(sampB, float4(uvN, 0, 0)) * wN;
            wSum += wP + wN;
        }

        float invW = rcp(max(wSum, 1e-5));
        outA = lerp(cA, sumA * invW, blurMaskA);
        outB = lerp(cB, sumB * invW, blurMaskB);
    }

    void PS_ShadowBlurH(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 oA : SV_Target0, out float4 oB : SV_Target1)
    {
        BilateralShadowBlurDual(sShadowAccumA, sShadowAccumB, uv, float2(1.0, 0.0), oA, oB);
    }

    void PS_ShadowBlurV(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 oA : SV_Target0, out float4 oB : SV_Target1)
    {
        BilateralShadowBlurDual(sShadowHA, sShadowHB, uv, float2(0.0, 1.0), oA, oB);
    }

    // ========================================================================
    //  3D VIEWPORT LIGHT WIREFRAME GIZMO OVERLAY
    // ========================================================================
    float3 GetGizmoPaletteColor(int idx)
    {
        int k = idx - (idx / 12) * 12;
        if (k == 0)  return float3(1.00, 0.78, 0.15); // Gold
        if (k == 1)  return float3(0.15, 0.85, 1.00); // Cyan
        if (k == 2)  return float3(1.00, 0.25, 0.85); // Magenta
        if (k == 3)  return float3(0.35, 1.00, 0.40); // Lime
        if (k == 4)  return float3(1.00, 0.48, 0.15); // Orange
        if (k == 5)  return float3(0.62, 0.40, 1.00); // Violet
        if (k == 6)  return float3(0.20, 1.00, 0.80); // Mint
        if (k == 7)  return float3(1.00, 0.35, 0.45); // Coral
        if (k == 8)  return float3(0.95, 0.92, 0.35); // Lemon
        if (k == 9)  return float3(0.45, 0.72, 1.00); // Sky
        if (k == 10) return float3(1.00, 0.60, 0.80); // Rose
        return float3(0.65, 1.00, 0.55);              // Pistachio
    }

    float DistToSegmentAspect(float2 uv, float2 uvA, float2 uvB, out float h)
    {
        float2 aspect = float2(HSL_ASPECT, 1.0);
        float2 p  = uv  * aspect;
        float2 a  = uvA * aspect;
        float2 b  = uvB * aspect;
        float2 pa = p - a;
        float2 ba = b - a;
        h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        return length(pa - ba * h);
    }

    float Segment3DMask(float2 uv, float3 posA, float3 posB, float thickness, float sceneZ)
    {
        float zNear = 0.12;
        if (posA.z <= zNear && posB.z <= zNear)
            return 0.0;

        if (posA.z < zNear)
        {
            float t = (zNear - posA.z) / max(posB.z - posA.z, 1e-4);
            posA = lerp(posA, posB, t);
        }
        else if (posB.z < zNear)
        {
            float t = (zNear - posB.z) / max(posA.z - posB.z, 1e-4);
            posB = lerp(posB, posA, t);
        }

        float2 uvA = ViewPosToUV(posA);
        float2 uvB = ViewPosToUV(posB);
        float h;
        float d = DistToSegmentAspect(uv, uvA, uvB, h);
        float lineMask = 1.0 - smoothstep(thickness * 0.5, thickness * 1.4, d);
        if (lineMask <= 0.001)
            return 0.0;

        // Perspective-correct 3D depth occlusion (100% occluded behind characters/walls)
        float segZ = rcp(max(lerp(rcp(posA.z), rcp(posB.z), h), 1e-5));
        float vis  = smoothstep(0.0, 0.015, (sceneZ - segZ) + 0.012);
        return lineMask * vis;
    }

    float3 DrawLightGizmo(float3 color, float2 uv, float sceneZ, ResolvedLight Lgt, float3 ringIDColor, bool isSelected)
    {
        if (!Lgt.enabled)
            return color;

        float3 lightPos  = Lgt.viewPos;
        float3 markerCol = SRGBToLinear(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint);
        float3 ringCol   = SRGBToLinear(ringIDColor);
        float  alphaMult = isSelected ? 1.0 : 0.42;
        float  lineThick = max(ReShade::PixelSize.y * (isSelected ? 1.9 : 1.4), 0.0012);

        float wireMask = 0.0;
        float axisMask = 0.0;

        if (Lgt.type == 1)
        {
            float3 targetPos = Lgt.viewTarget;
            float3 diff      = targetPos - lightPos;
            float  distT     = length(diff);
            float3 spotDir   = diff / max(distT, 1e-4);

            float3 upRef = (abs(spotDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
            float3 right = normalize(cross(upRef, spotDir));
            float3 up    = cross(spotDir, right);

            axisMask = max(axisMask, Segment3DMask(uv, lightPos, targetPos, lineThick * 1.05, sceneZ));

            float coneLen  = clamp(distT * 0.55, 0.25, 2.2);
            float coneRad  = coneLen * tan(radians(clamp(Lgt.spotAngle, 5.0, 78.0)));
            float3 coneCtr = lightPos + spotDir * coneLen;

            float3 rim[8];
            static const float c45 = 0.70710678;
            rim[0] = coneCtr + right * coneRad;
            rim[1] = coneCtr + ( right * c45 + up * c45) * coneRad;
            rim[2] = coneCtr + up * coneRad;
            rim[3] = coneCtr + (-right * c45 + up * c45) * coneRad;
            rim[4] = coneCtr - right * coneRad;
            rim[5] = coneCtr + (-right * c45 - up * c45) * coneRad;
            rim[6] = coneCtr - up * coneRad;
            rim[7] = coneCtr + ( right * c45 - up * c45) * coneRad;

            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[0], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[2], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[4], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[6], lineThick, sceneZ));

            [unroll]
            for (int i = 0; i < 8; ++i)
            {
                int j = (i + 1) % 8;
                wireMask = max(wireMask, Segment3DMask(uv, rim[i], rim[j], lineThick, sceneZ));
            }

            if (targetPos.z > 0.12 && targetPos.z <= sceneZ + 0.015)
            {
                float2 tUV = ViewPosToUV(targetPos);
                if (all(tUV > -0.05) && all(tUV < 1.05))
                {
                    float2 tDiff = (uv - tUV) * float2(HSL_ASPECT, 1.0);
                    float crossH = (1.0 - smoothstep(lineThick * 0.5, lineThick * 1.4, abs(tDiff.y))) * step(abs(tDiff.x), 0.014);
                    float crossV = (1.0 - smoothstep(lineThick * 0.5, lineThick * 1.4, abs(tDiff.x))) * step(abs(tDiff.y), 0.014);
                    axisMask = max(axisMask, max(crossH, crossV));
                }
            }
        }
        else if (Lgt.type == 3)
        {
            float3 travelDir = normalize(-Lgt.viewTarget + 1e-5);
            float  arrowLen  = 0.85;
            float3 tipPos    = lightPos + travelDir * arrowLen;

            float3 upRef = (abs(travelDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
            float3 right = normalize(cross(upRef, travelDir));
            float3 up    = cross(travelDir, right);

            float  headLen  = arrowLen * 0.25;
            float3 headBase = tipPos - travelDir * headLen;

            axisMask = max(axisMask, Segment3DMask(uv, lightPos, tipPos, lineThick * 1.15, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase + right * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase - right * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase + up    * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase - up    * (headLen * 0.55), lineThick, sceneZ));
        }
        else if (Lgt.type == 4)
        {
            // Tube Light wireframe: bright segment A -> B + endpoint B marker
            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewTarget, lineThick * 1.45, sceneZ));
            if (Lgt.viewTarget.z > 0.10 && Lgt.viewTarget.z <= sceneZ + 0.015)
            {
                float2 bUV = ViewPosToUV(Lgt.viewTarget);
                if (all(bUV > -0.05) && all(bUV < 1.05))
                {
                    float dB = length((uv - bUV) * float2(HSL_ASPECT, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dB));
                }
            }
        }
        else if (Lgt.type == 5)
        {
            // Ring Light wireframe: 12-segment 3D circle + short aim vector
            float3 ringN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  ringR = clamp(Lgt.size, 0.12, 3.00);
            float3 uR, vR;
            BuildChordBasis(ringN, uR, vR);

            float3 prevP = Lgt.viewPos + uR * ringR;
            [loop]
            for (int ri = 1; ri <= 12; ++ri)
            {
                float ang = (float(ri) / 12.0) * (2.0 * HSL_PI);
                float3 curP = Lgt.viewPos + (uR * cos(ang) + vR * sin(ang)) * ringR;
                axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.25, sceneZ));
                prevP = curP;
            }
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewPos + ringN * min(ringR * 0.75, 0.65), lineThick, sceneZ));
        }
        else if (Lgt.type == 6)
        {
            // 3D Curved Spline wireframe: 8-segment curve + P0-P1-P2 control cage + P1/P2 markers
            float3 p0 = Lgt.viewPos;
            float3 p2 = Lgt.viewTarget;
            float3 p1 = ReconstructSplineMid(Lgt);

            float3 prevP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
            [loop]
            for (int si = 1; si <= 8; ++si)
            {
                float3 curP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, float(si) / 8.0);
                axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.45, sceneZ));
                prevP = curP;
            }
            // Control hull guide lines (subtle)
            wireMask = max(wireMask, Segment3DMask(uv, p0, p1, lineThick * 0.85, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, p1, p2, lineThick * 0.85, sceneZ));

            // Diamond marker at P1 (Mid Bend control)
            if (p1.z > 0.10 && p1.z <= sceneZ + 0.015)
            {
                float2 mUV = ViewPosToUV(p1);
                if (all(mUV > -0.05) && all(mUV < 1.05))
                {
                    float2 md = abs((uv - mUV) * float2(HSL_ASPECT, 1.0));
                    float diamond = md.x + md.y;
                    axisMask = max(axisMask, 1.0 - smoothstep(0.007, 0.011, diamond));
                }
            }
            // Dot marker at P2 (End)
            if (p2.z > 0.10 && p2.z <= sceneZ + 0.015)
            {
                float2 eUV = ViewPosToUV(p2);
                if (all(eUV > -0.05) && all(eUV < 1.05))
                {
                    float dE = length((uv - eUV) * float2(HSL_ASPECT, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dE));
                }
            }
        }
        else if (Lgt.type == 7)
        {
            // Plane Light wireframe: 3D oriented rectangle + diagonal cross + front aim arrow
            float3 planeN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
            float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
            float3 uP, vP;
            BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);

            float3 c0 = Lgt.viewPos - uP * halfW - vP * halfH;
            float3 c1 = Lgt.viewPos + uP * halfW - vP * halfH;
            float3 c2 = Lgt.viewPos + uP * halfW + vP * halfH;
            float3 c3 = Lgt.viewPos - uP * halfW + vP * halfH;

            axisMask = max(axisMask, Segment3DMask(uv, c0, c1, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c1, c2, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c2, c3, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c3, c0, lineThick * 1.35, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, c0, c2, lineThick * 0.75, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, c1, c3, lineThick * 0.75, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewPos + planeN * min(max(halfW, halfH) * 0.75, 0.85), lineThick * 1.15, sceneZ));
        }
        else if (Lgt.type == 8)
        {
            // IES Photometric Light wireframe: aim axis + photometric emitter diamond & target crosshair
            float3 targetPos = Lgt.viewTarget;
            float3 diff = targetPos - Lgt.viewPos;
            float  distT = length(diff);
            float3 aimDir = diff / max(distT, 1e-4);
            float3 uI, vI;
            BuildChordBasis(aimDir, uI, vI);

            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, targetPos, lineThick * 1.05, sceneZ));
            float coneLen = clamp(distT * 0.45, 0.25, 1.4);
            float coneRad = coneLen * 0.48;
            float3 cCtr = Lgt.viewPos + aimDir * coneLen;
            float3 r0 = cCtr + uI * coneRad;
            float3 r1 = cCtr + vI * coneRad;
            float3 r2 = cCtr - uI * coneRad;
            float3 r3 = cCtr - vI * coneRad;
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r0, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r1, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r2, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r3, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r0, r1, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r1, r2, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r2, r3, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r3, r0, lineThick, sceneZ));
        }
        else if (Lgt.type == 9)
        {
            // Type 9: 3D Spiral / Helix wireframe (center axis + smooth 28-segment spiral guide)
            float3 p0 = Lgt.viewPos;
            float3 p1 = Lgt.viewTarget;
            float3 av = p1 - p0;
            float  H  = max(length(av), 0.10);
            float3 ax = av / H;
            float3 uH, vH;
            BuildChordBasis(ax, uH, vH);

            float R0    = clamp(Lgt.size, 0.08, 3.5);
            float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
            float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
            float omega = 2.0 * HSL_PI * turns;
            float unusedTubeR, worldPhase;
            UnpackSpiralExtra(Lgt.extraParam, unusedTubeR, worldPhase);

            wireMask = max(wireMask, Segment3DMask(uv, p0, p1, lineThick * 0.85, sceneZ));
            int strands = (Lgt.gobo == 1) ? 2 : 1;
            [loop]
            for (int st = 0; st < strands; ++st)
            {
                float ph = worldPhase + ((st == 1) ? HSL_PI : 0.0);
                float3 prevP = EvalHelixPoint(p0, ax, H, uH, vH, R0, taper, omega, ph, Lgt.gobo, 0.0);
                [loop]
                for (int hi = 1; hi <= 48; ++hi)
                {
                    float3 curP = EvalHelixPoint(p0, ax, H, uH, vH, R0, taper, omega, ph, Lgt.gobo, float(hi) / 48.0);
                    axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.25, sceneZ));
                    prevP = curP;
                }
            }
            if (p1.z > 0.10 && p1.z <= sceneZ + 0.015)
            {
                float2 eUV = ViewPosToUV(p1);
                if (all(eUV > -0.05) && all(eUV < 1.05))
                {
                    float dE = length((uv - eUV) * float2(HSL_ASPECT, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dE));
                }
            }
        }
        else if (Lgt.type == 10)
        {
            // Type 10: 3D Sphere / Neon Orb wireframe (3 orthogonal great circles matching Sphere Radius)
            float sphereR = clamp(Lgt.size, 0.03, 2.50);
            float3 axesA[3] = { float3(1.0, 0.0, 0.0), float3(1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0) };
            float3 axesB[3] = { float3(0.0, 1.0, 0.0), float3(0.0, 0.0, 1.0), float3(0.0, 0.0, 1.0) };
            [loop]
            for (int rIdx = 0; rIdx < 3; ++rIdx)
            {
                float3 aU = axesA[rIdx];
                float3 aV = axesB[rIdx];
                float3 prevS = lightPos + aU * sphereR;
                [loop]
                for (int si = 1; si <= 24; ++si)
                {
                    float ang = (float(si) / 24.0) * (2.0 * HSL_PI);
                    float3 curS = lightPos + (aU * cos(ang) + aV * sin(ang)) * sphereR;
                    wireMask = max(wireMask, Segment3DMask(uv, prevS, curS, lineThick * 0.95, sceneZ));
                    prevS = curS;
                }
            }
        }
        else if (Lgt.type == 0)
        {
            float3 aimPt   = Lgt.viewTarget;
            float3 toSubj  = normalize(aimPt - lightPos + 1e-5);
            float3 tickEnd = lightPos + toSubj * min(length(aimPt - lightPos) * 0.35, 0.9);
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, tickEnd, lineThick, sceneZ));
        }

        color = lerp(color, ringCol, wireMask * 0.65 * alphaMult);
        color = lerp(color, lerp(ringCol, float3(1.0, 1.0, 1.0), 0.35), axisMask * 0.85 * alphaMult);

        if (lightPos.z > 0.05 && lightPos.z <= sceneZ + 0.015)
        {
            float2 lUV = ViewPosToUV(lightPos);
            if (all(lUV > -0.05) && all(lUV < 1.05))
            {
                float2 aspectDiff = (uv - lUV) * float2(HSL_ASPECT, 1.0);
                float d = length(aspectDiff);

                float dotMask  = 1.0 - smoothstep(0.006, 0.009, d);
                float ringMask = smoothstep(0.012, 0.014, d) * (1.0 - smoothstep(0.017, 0.020, d));

                color = lerp(color, markerCol * 0.95 + 0.05, dotMask * 0.92 * alphaMult);
                color = lerp(color, ringCol, ringMask * 0.95 * alphaMult);
            }
        }

        return color;
    }

    // ========================================================================
    //  VISIBLE 3D DEPTH-OCCLUDED NEON EMITTER (TUBE / RING / SPLINE)
    //  Uses 5-tap depth-filtered occlusion so alpha-hair strands stay 100% clean
    // ========================================================================
    float3 EvaluateVisibleNeon(float2 uv, float sceneZ)
    {
        float3 rayDir = GetCameraRayDir(uv);
        float3 totalGlow = float3(0.0, 0.0, 0.0);

        // Integer 1px neighborhood depth taps for crisp edge feathering without inward silhouette bleed
        float depthMult = RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale();
        float skyCut = GetSkyCutoff();
        float2 pxOff = ReShade::PixelSize;
        float d0 = ReShade::GetLinearizedDepth(uv + float2(-pxOff.x, -pxOff.y));
        float d1 = ReShade::GetLinearizedDepth(uv + float2( pxOff.x, -pxOff.y));
        float d2 = ReShade::GetLinearizedDepth(uv + float2(-pxOff.x,  pxOff.y));
        float d3 = ReShade::GetLinearizedDepth(uv + float2( pxOff.x,  pxOff.y));
        float z0 = (d0 >= skyCut) ? 1e5 : (d0 * depthMult);
        float z1 = (d1 >= skyCut) ? 1e5 : (d1 * depthMult);
        float z2 = (d2 >= skyCut) ? 1e5 : (d2 * depthMult);
        float z3 = (d3 >= skyCut) ? 1e5 : (d3 * depthMult);

        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            ResolvedLight Lgt = ResolveLight(i);
            if (!Lgt.enabled || Lgt.type < 4 || Lgt.type == 8 || Lgt.visibleGlow <= 0.005)
                continue;

            float bestDist2 = 1e12;
            float bestHitZ  = 1e6;
            float tubeR     = 0.05;

            switch (Lgt.type)
            {
            case 4:
            {
                tubeR = clamp(Lgt.size, 0.015, 0.45);
                float3 bCtr = 0.5 * (Lgt.viewPos + Lgt.viewTarget);
                float  bRad = 0.5 * length(Lgt.viewTarget - Lgt.viewPos) + ComputeNeonHaloReach(tubeR, false) + 0.06;
                float  tB   = max(dot(bCtr, rayDir), 0.0);
                float3 dB   = rayDir * tB - bCtr;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float tRay, d2;
                ClosestPointOnSegToRay(float3(0.0, 0.0, 0.0), rayDir, Lgt.viewPos, Lgt.viewTarget, tRay, d2);
                float hz = rayDir.z * tRay;
                if (hz > 0.08)
                {
                    bestDist2 = d2;
                    bestHitZ  = hz;
                }
                break;
            }
            case 5:
            {
                float3 ringC = Lgt.viewPos;
                float3 ringN = normalize(Lgt.viewTarget - ringC + 1e-5);
                float  ringR = clamp(Lgt.size, 0.12, 3.00);
                tubeR = clamp(Lgt.extraParam > 0.005 ? Lgt.extraParam : 0.045, 0.012, 0.30);

                float  bRad = ringR + ComputeNeonHaloReach(tubeR, false) + 0.06;
                float  tB   = max(dot(ringC, rayDir), 0.0);
                float3 dB   = rayDir * tB - ringC;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float3 uR, vR;
                BuildChordBasis(ringN, uR, vR);
                ClosestPointOnEllipse3DToRay(rayDir, ringC, uR * ringR, vR * ringR, bestDist2, bestHitZ);
                break;
            }
            case 6:
            {
                float3 p0 = Lgt.viewPos;
                float3 p2 = Lgt.viewTarget;
                float3 p1 = ReconstructSplineMid(Lgt);
                tubeR = clamp(Lgt.size, 0.015, 0.45);

                [branch]
                if (Lgt.gobo == 2)
                {
                    float3 ctr     = 0.5 * (p0 + p2);
                    float3 majorAx = 0.5 * (p2 - p0);
                    float3 minorAx = p1 - ctr;

                    float  bRad = max(length(majorAx), length(minorAx)) + ComputeNeonHaloReach(tubeR, false) + 0.06;
                    float  tB   = max(dot(ctr, rayDir), 0.0);
                    float3 dB   = rayDir * tB - ctr;
                    if (dot(dB, dB) > bRad * bRad)
                        continue;

                    ClosestPointOnEllipse3DToRay(rayDir, ctr, majorAx, minorAx, bestDist2, bestHitZ);
                }
                else
                {
                    float3 bCtr = (p0 + p1 + p2) * 0.3333333;
                    float  bRad = max(length(p0 - bCtr), max(length(p1 - bCtr), length(p2 - bCtr))) * 1.45 + ComputeNeonHaloReach(tubeR, false) + 0.06;
                    float  tB   = max(dot(bCtr, rayDir), 0.0);
                    float3 dB   = rayDir * tB - bCtr;
                    if (dot(dB, dB) > bRad * bRad)
                        continue;

                    float3 prevP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
                    [loop]
                    for (int si = 1; si <= 16; ++si)
                    {
                        float3 curP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, float(si) / 16.0);
                        float tRay, d2;
                        ClosestPointOnSegToRay(float3(0.0, 0.0, 0.0), rayDir, prevP, curP, tRay, d2);
                        float hz = rayDir.z * tRay;
                        if (hz > 0.08 && d2 < bestDist2)
                        {
                            bestDist2 = d2;
                            bestHitZ  = hz;
                        }
                        prevP = curP;
                    }
                }
                break;
            }
            case 7:
            {
                float3 planeC = Lgt.viewPos;
                float3 planeN = normalize(Lgt.viewTarget - planeC + 1e-5);
                float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
                float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
                tubeR = clamp(min(halfW, halfH) * 0.12, 0.020, 0.085);

                float  bRad = sqrt(halfW * halfW + halfH * halfH) + ComputeNeonHaloReach(tubeR, true) + 0.06;
                float  tB   = max(dot(planeC, rayDir), 0.0);
                float3 dB   = rayDir * tB - planeC;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float denom = dot(rayDir, planeN);
                if (abs(denom) > 0.025 && (Lgt.gobo == 1 || denom < 0.0))
                {
                    float tPlane = dot(planeC, planeN) / denom;
                    float hz     = rayDir.z * tPlane;
                    if (tPlane > 0.08 && hz > 0.08)
                    {
                        float3 hitPlane = rayDir * tPlane;
                        float3 uP, vP;
                        BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);
                        float3 rel = hitPlane - planeC;
                        float2 localXY = float2(dot(rel, uP), dot(rel, vP));
                        float2 outside = max(abs(localXY) - float2(halfW, halfH), 0.0);
                        bestDist2 = dot(outside, outside);
                        bestHitZ  = hz;
                    }
                }
                break;
            }
            case 9:
            {
                float3 p0    = Lgt.viewPos;
                float3 p1    = Lgt.viewTarget;
                float  R0    = clamp(Lgt.size, 0.08, 3.5);
                float  turns = clamp(Lgt.spotAngle, 0.5, 8.0);
                float  taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
                float  worldPhase;
                UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);

                float3 bCtr  = (Lgt.gobo == 4) ? p0 : (0.5 * (p0 + p1));
                float  halfH = (Lgt.gobo == 4) ? 0.0 : (0.5 * length(p1 - p0));
                float  Rmax  = (Lgt.gobo == 3 || Lgt.gobo == 4) ? R0 : max(R0, R0 * taper);
                float  bRad  = sqrt(halfH * halfH + Rmax * Rmax) + ComputeNeonHaloReach(tubeR, false) + 0.08;
                float  tB    = max(dot(bCtr, rayDir), 0.0);
                float3 dB    = rayDir * tB - bCtr;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float occMargin = tubeR * 0.35 + max(tubeR * 0.70, 0.020);
                ClosestPointOnHelixToRay(rayDir, sceneZ, occMargin, p0, p1, R0, taper, turns, Lgt.gobo, worldPhase, bestDist2, bestHitZ);
                break;
            }
            case 10:
            {
                float3 ctr     = Lgt.viewPos;
                float  sphereR = clamp(Lgt.size, 0.03, 2.50);
                tubeR = sphereR;

                float  bRad = sphereR + ComputeNeonHaloReach(sphereR, false) + 0.08;
                float  tCtr = max(dot(ctr, rayDir), 0.0);
                float3 dVec = rayDir * tCtr - ctr;
                float  d2   = dot(dVec, dVec);
                if (d2 > bRad * bRad)
                    continue;

                float insideChord = (d2 < sphereR * sphereR) ? sqrt(max(sphereR * sphereR - d2, 0.0)) : 0.0;
                float tHit        = max(tCtr - insideChord, 0.08);
                float hz          = rayDir.z * tHit;
                if (hz > 0.08)
                {
                    bestDist2 = d2;
                    bestHitZ  = hz;
                }
                break;
            }
            default:
                break;
            }

            bool  isPlane     = (Lgt.type == 7);
            bool  isSphere    = (Lgt.type == 10);
            float bodyR       = isPlane ? 0.0 : tubeR;
            float haloScale   = min(tubeR, 0.14) + max(tubeR - 0.14, 0.0) * 0.25;
            float haloEnd     = max(haloScale * 9.0, 0.55);
            float maxHaloDist = bodyR + haloEnd;

            if (bestDist2 < maxHaloDist * maxHaloDist && bestHitZ < 1e5)
            {
                float dist     = sqrt(bestDist2);
                float surfDist = max(dist - bodyR, 0.0);
                float occSpan  = isPlane ? 0.018 : (isSphere ? clamp(tubeR * 0.18, 0.014, 0.055) : max(tubeR * 0.70, 0.020));
                float occBias  = isPlane ? 0.008 : (isSphere ? clamp(tubeR * 0.08, 0.006, 0.025) : (tubeR * 0.35));

                // Center pixel uses min(rawDepth, Median5) so 1px hair strands block neon cleanly
                // AND checkerboard dither holes remain sealed without 1px dark outline dilation.
                float occCenter = smoothstep(0.0, occSpan, (sceneZ - bestHitZ) + occBias);
                float occCore   = occCenter;
                float occHalo   = (
                    occCenter * 0.40 +
                    smoothstep(0.0, occSpan, (z0 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z1 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z2 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z3 - bestHitZ) + occBias) * 0.15
                );
                // Lock halo <= center occlusion so backlight never bleeds inward onto character silhouettes!
                occHalo = min(occHalo, occCenter);
                if (isPlane)
                    occHalo = lerp(occCore, occHalo, smoothstep(0.0, max(tubeR * 0.50, 0.012), dist));

                if (occCore > 0.001 || occHalo > 0.001)
                {
                    float3 neonCol  = SRGBToLinear(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint);
                    // Smooth zero-boundary envelope guarantees ZERO hard halo cutoff even at max Radius!
                    float  haloEnv  = 1.0 - smoothstep(haloEnd * 0.35, haloEnd, surfDist);
                    float  haloNear = exp(-surfDist / max(haloScale * 1.35, 0.020)) * 0.36 * haloEnv;
                    float  haloFar  = exp(-surfDist / max(haloScale * 3.10, 0.045)) * 0.09 * haloEnv;

                    float3 coreOut;
                    float3 haloOut = neonCol * ((haloNear + haloFar) * occHalo);

                    [branch]
                    if (isSphere)
                    {
                        float rNorm   = dist / max(tubeR, 1e-4);
                        float ndotv   = sqrt(saturate(1.0 - rNorm * rNorm));
                        float aaWidth = max(GetPixelWorldSize(bestHitZ) * 1.35 / max(tubeR, 0.03), 0.015);
                        float orbMask = 1.0 - smoothstep(1.0 - aaWidth, 1.0 + aaWidth, rNorm);

                        switch (Lgt.gobo)
                        {
                        case 1:
                        {
                            float  rim        = pow(saturate(1.0 - ndotv), 2.15);
                            float  rimHot     = pow(saturate(1.0 - ndotv), 4.20);
                            float3 innerGlass = neonCol * (0.14 + 0.16 * (1.0 - ndotv));
                            float3 rimCol     = lerp(neonCol * 1.35, float3(1.0, 1.0, 1.0), 0.62 * rimHot + 0.22 * rim);
                            coreOut = (innerGlass + rimCol * (rim * 2.35)) * (orbMask * occCore);
                            break;
                        }
                        case 2:
                        {
                            float3 frostCol = lerp(neonCol * 0.72, lerp(neonCol, float3(1.0, 1.0, 1.0), 0.48), pow(ndotv, 0.60));
                            coreOut = frostCol * (orbMask * 1.28 * occCore);
                            haloOut = neonCol * ((haloNear * 0.72 + haloFar * 0.90) * occHalo);
                            break;
                        }
                        case 3:
                        {
                            float  animT  = GetStudioAnimTime();
                            float  tFront = max(dot(Lgt.viewPos, rayDir) - sqrt(max(tubeR * tubeR - bestDist2, 0.0)), 0.08);
                            float3 surfN  = normalize(rayDir * tFront - Lgt.viewPos);
                            float3 wN     = ViewDirToWorld(surfN);
                            float  th     = asin(clamp(wN.y, -0.999, 0.999));
                            float  ph     = atan2(wN.z, wN.x) + animT * 0.32;
                            float  rows   = 14.0;
                            float  rF     = (th / HSL_PI + 0.5) * rows;
                            float  rI     = floor(rF);
                            float  cols   = max(floor(28.0 * cos(((rI + 0.5) / rows - 0.5) * HSL_PI)), 6.0);
                            float  cF     = frac(ph / (2.0 * HSL_PI)) * cols;
                            float2 cell   = float2(floor(cF), rI);
                            float2 ff     = abs(float2(frac(cF), frac(rF)) - 0.5);
                            float  grout  = 1.0 - smoothstep(0.41, 0.47, max(ff.x, ff.y));
                            float  h1     = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                            float  h2     = frac(sin(dot(cell, float2(269.5, 183.3))) * 43758.5453);
                            float  litFac = step(0.24, h1);
                            float  shim   = 0.75 + 0.25 * sin(animT * 2.4 + h2 * 18.85);
                            float  hue    = frac(h2 + animT * 0.04);
                            float3 prism  = saturate(abs(frac(hue + float3(0.0, 0.6667, 0.3333)) * 6.0 - 3.0) - 1.0);
                            float3 spotC  = lerp(float3(1.0, 0.98, 0.96), prism * 1.40, 0.72);
                            float3 darkM  = lerp(float3(0.14, 0.16, 0.20), float3(0.36, 0.38, 0.44), ndotv);
                            float3 tileCol = lerp(darkM, spotC * (1.25 * shim), litFac) * grout;
                            coreOut = (tileCol * neonCol) * (orbMask * occCore);
                            haloOut = neonCol * ((haloNear * 0.45 + haloFar * 0.35) * occHalo);
                            break;
                        }
                        default:
                        {
                            float  coreWhite = lerp(0.26, 0.72, pow(ndotv, 0.75));
                            float3 orbCol    = lerp(neonCol, float3(1.0, 1.0, 1.0), coreWhite);
                            coreOut = orbCol * (orbMask * 1.65 * occCore);
                            break;
                        }
                        }
                    }
                    else
                    {
                        float3 coreCol  = lerp(neonCol, float3(1.0, 1.0, 1.0), 0.58);
                        float  coreMask = isPlane
                            ? (1.0 - smoothstep(0.0, max(tubeR * 0.65, 0.015), dist))
                            : (1.0 - smoothstep(tubeR * 0.55, tubeR * 1.08, dist));
                        coreOut = coreCol * (coreMask * 1.65 * occCore);
                    }

                    totalGlow += (coreOut + haloOut) * Lgt.visibleGlow;
                }
            }
        }

        return totalGlow;
    }

    // ========================================================================
    //  TRUE 3D RAYMARCHED VOLUMETRIC BEAMS, SHADOW TUNNELS & 3D TYNDALL DUST
    //  Operates directly in 3D view space using each Studio Light's exact
    //  position, aim cone, gobo, range, and scene depth occlusion!
    // ========================================================================
    float Hash31Vol(float3 p)
    {
        p = frac(p * float3(0.1031, 0.1030, 0.0973));
        p += dot(p, p.yxz + 33.33);
        return frac((p.x + p.y) * p.z);
    }

    float3 Hash33Vol(float3 p)
    {
        p = frac(p * float3(0.1031, 0.1030, 0.0973));
        p += dot(p, p.yxz + 33.33);
        return frac((p.xxy + p.yxx) * p.zyx);
    }

    float Eval3DTyndallDust(float3 pView)
    {
        // Transform view-space point into stable 3D world-aligned orientation so orbiting camera feels truly 3D
        float3 pW = (HSB_CamRight.w > 0.5)
            ? (HSB_CamRight.xyz * pView.x + HSB_CamUp.xyz * pView.y + HSB_CamFwd.xyz * pView.z)
            : pView;

        float3 g = pW * 5.2;
        float3 id = floor(g);
        float3 f  = frac(g);

        float occ = Hash31Vol(id + 17.3);
        if (occ < 0.72)
            return 0.0;

        float3 rnd = Hash33Vol(id + 5.1);
        float3 ctr = lerp(0.20, 0.80, rnd);
        float d = length(f - ctr);
        float r = lerp(0.06, 0.14, frac(occ * 11.7));
        float mote = 1.0 - smoothstep(r * 0.2, r, d);
        return mote * mote * 2.4;
    }

    float3 EvaluateVolumetricBeams3D(float2 uv, float2 screenPos, float sceneZ)
    {
        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
        if (lightCount <= 0)
            return float3(0.0, 0.0, 0.0);

        float  tanHalfFov    = tan(radians(GetFOV()) * 0.5);
        float3 rayDir        = GetCameraRayDir(uv);
        float  pixelDist     = min(sceneZ / max(rayDir.z, 0.05), 42.0);
        float  depthScaleFar = RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale();
        float  shadThick     = max(GetShadowThickness() * 4.5, 0.65);
        float  ign           = IGN(screenPos);
        float3 volTotal      = float3(0.0, 0.0, 0.0);

        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            ResolvedLight Lgt = ResolveLight(i);
            if (!Lgt.enabled || Lgt.intensity <= 0.001)
                continue;

            // Only light types whose extraParam carries VolumetricFog (Softbox, Spot, Point, IES, Sphere Orb)
            bool supportsVol = (Lgt.type == 0 || Lgt.type == 1 || Lgt.type == 2 || Lgt.type == 8 || Lgt.type == 10);
            if (!supportsVol)
                continue;

            float volFog = clamp(Lgt.extraParam, 0.0, 3.0);
            if (volFog <= 0.001)
                continue;

            // Exact 3D Ray-Sphere intersection with the light's physical range
            float  R = clamp(Lgt.range, 0.5, 28.0);
            float3 C = Lgt.viewPos;
            float  b = dot(C, rayDir);
            float  c = dot(C, C) - R * R;
            float  disc = b * b - c;
            if (disc <= 0.0)
                continue;

            float sqrtD  = sqrt(disc);
            float tEnter = max(b - sqrtD, 0.12);
            float tExit  = min(b + sqrtD, pixelDist);
            if (tExit <= tEnter + 0.02)
                continue;

            float3 lightCol = SRGBToLinear(saturate(Lgt.colorTint) * KelvinToRGB(Lgt.kelvin));

            // Spot / Softbox 3D cone basis
            float3 spotFwd = normalize(Lgt.viewTarget - Lgt.viewPos + float3(0.0, 0.0, 1e-5));

            float halfRad  = radians(clamp(Lgt.spotAngle, 3.0, 88.0));
            float cosOuter = cos(halfRad);
            float cosInner = cos(halfRad * (1.0 - saturate(Lgt.spotSoftness) * 0.85));

            const int VOL_STEPS = 32;
            float stepLen = (tExit - tEnter) / (float)VOL_STEPS;
            float tCur = tEnter + stepLen * (0.15 + ign * 0.75);
            float nearRadius = max(Lgt.size * 0.75, 0.32);

            float3 accum = float3(0.0, 0.0, 0.0);

            [loop]
            for (int st = 0; st < VOL_STEPS; ++st)
            {
                float3 P = rayDir * tCur;
                float3 Lvec = P - Lgt.viewPos;
                float  distL = length(Lvec);
                float3 Ldir = Lvec / max(distL, 1e-4);

                // 3D Cone / Omni angular mask + RGB Color Gobo tint
                float cone = 1.0;
                float3 goboTint = float3(1.0, 1.0, 1.0);
                if (Lgt.type == 1)
                {
                    float cosA = dot(Ldir, spotFwd);
                    cone = smoothstep(cosOuter, max(cosInner, cosOuter + 0.008), cosA);
                    if (cone > 1e-4 && Lgt.gobo > 0)
                    {
                        float3 gRgb = EvaluateGobo(Ldir, spotFwd, Lgt.gobo, cosOuter);
                        goboTint = (Lgt.gobo >= 11)
                            ? (float3(0.06, 0.06, 0.06) + 0.94 * gRgb)
                            : (float3(0.22, 0.22, 0.22) + 0.78 * gRgb);
                    }
                }
                else if (Lgt.type == 8)
                {
                    cone = SampleIesProfile(Lgt.gobo, dot(Ldir, spotFwd));
                }
                else if (Lgt.type == 10 && Lgt.gobo == 3)
                {
                    goboTint = float3(0.06, 0.06, 0.08) + 0.94 * EvaluateDiscoSphere360(Ldir);
                }
                else if (Lgt.type == 0)
                {
                    cone = smoothstep(-0.15, 0.75, dot(Ldir, spotFwd));
                }

                if (cone > 1e-4)
                {
                    // Smooth near-field & physical 3D distance attenuation (Spot/IES connect seamlessly into bright origin)
                    float rangeFade = saturate(1.0 - distL / R);
                    rangeFade *= rangeFade;
                    float baseNear = smoothstep(0.0, nearRadius, distL);
                    float glowBlend = (Lgt.type == 1 || Lgt.type == 8) ? smoothstep(0.05, 0.25, Lgt.visibleGlow) : 0.0;
                    float nearFade = lerp(baseNear, lerp(0.38, 1.0, baseNear), glowBlend);
                    float att = (rangeFade * nearFade) / (0.90 + distL * distL * 0.22);

                    // Henyey-Greenstein forward scattering (g = 0.58) for backlit silver-lining glow
                    float cosV = dot(-rayDir, Ldir);
                    float gHG = 0.58;
                    float hg = (1.0 - gHG * gHG) / pow(max(1.0 + gHG * gHG - 2.0 * gHG * cosV, 0.08), 1.5);
                    float phase = lerp(0.50, clamp(hg * 0.40, 0.25, 2.60), 0.72);

                    // Continuous 4-tap 3D Volumetric Shadow Tunnel with soft depth feather (zero double-ghosting!)
                    float shadowVis = 1.0;
                    if (Lgt.shadowStrength > 0.05 && distL > 0.20)
                    {
                        float maxOcc = 0.0;
                        [loop]
                        for (int sh = 0; sh < 4; ++sh)
                        {
                            float shT = ((float)sh + 0.20 + ign * 0.65) * 0.23;
                            float3 Q = lerp(P, Lgt.viewPos, shT);
                            if (Q.z <= 0.12)
                                continue;

                            float2 qUV = ViewPosToUVFast(Q, tanHalfFov);
                            if (qUV.x <= 0.0 || qUV.x >= 1.0 || qUV.y <= 0.0 || qUV.y >= 1.0)
                                continue;

                            float qSceneZ = ReShade::GetLinearizedDepth(qUV) * depthScaleFar;
                            float dz = Q.z - qSceneZ;
                            float occ = smoothstep(0.03, 0.14, dz) * (1.0 - smoothstep(shadThick * 0.65, shadThick, dz));
                            maxOcc = max(maxOcc, occ);
                        }
                        shadowVis = 1.0 - maxOcc * Lgt.shadowStrength * 0.85;
                    }

                    // 3D Tyndall Dust Motes strictly inside the lit (unshadowed) 3D cone
                    float dust3D = (shadowVis > 0.35) ? Eval3DTyndallDust(P) : 0.0;

                    accum += (lightCol * goboTint) * (att * cone * phase * shadowVis * (1.0 + dust3D * 0.85) * stepLen);
                }

                tCur += stepLen;
            }

            // Analytic luminous origin hotspot & optical glare for Spot (1) and IES (8) lamps (opt-in via VisibleGlow)
            if ((Lgt.type == 1 || Lgt.type == 8) && Lgt.visibleGlow > 0.05 && b > 0.12 && b < pixelDist + 0.08)
            {
                float3 closestP = rayDir * b;
                float  perpDist = length(closestP - C);
                float  coreR    = clamp(Lgt.size * 0.55, 0.10, 0.45);
                float  d2       = perpDist * perpDist;
                float  coreGlow = exp(-d2 / max(coreR * coreR * 0.36, 0.002));
                float  haloGlow = exp(-d2 / max(coreR * coreR * 4.20, 0.02)) * 0.32;

                float cosView = dot(-rayDir, spotFwd);
                float viewIntoBeam = (Lgt.type == 1)
                    ? smoothstep(cosOuter - 0.24, max(cosInner, cosOuter + 0.12), cosView)
                    : SampleIesProfile(Lgt.gobo, cosView);
                float dirBoost = 0.28 + 0.72 * viewIntoBeam;
                float distFade = 1.0 / (1.0 + b * b * 0.015);
                float glowGain  = smoothstep(0.05, 0.15, Lgt.visibleGlow) * Lgt.visibleGlow;
                float originAmt = (coreGlow * 1.45 + haloGlow) * dirBoost * distFade * clamp(volFog, 0.0, 2.0) * min(Lgt.intensity, 4.0) * glowGain * 0.42;
                volTotal += lightCol * originAmt;
            }

            volTotal += accum * (volFog * Lgt.intensity * 0.18);
        }

        return max(volTotal, 0.0);
    }

    // ========================================================================
    //  JOINT-BILATERAL UPSAMPLE FOR DUAL 8-LIGHT SHADOW BUFFERS
    // ========================================================================
    void SampleUpsampledShadowsDual(float2 uv, float fullDepth, out float4 outA, out float4 outB)
    {
#if LUMIA_STUDIO_SHADOW_SCALE == 0
        outA = tex2Dlod(sShadowVA, float4(uv, 0, 0));
        outB = tex2Dlod(sShadowVB, float4(uv, 0, 0));
#else
        float2 lowRes  = float2(HSL_SHAD_W, HSL_SHAD_H);
        float2 invLow  = rcp(lowRes);
        float2 fCoord  = uv * lowRes - 0.5;
        float2 baseIdx = floor(fCoord);
        float2 fracUV  = saturate(fCoord - baseIdx);

        float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invLow;
        float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invLow;
        float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invLow;
        float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invLow;

        float4 a00 = tex2Dlod(sShadowVA, float4(uv00, 0, 0));
        float4 a10 = tex2Dlod(sShadowVA, float4(uv10, 0, 0));
        float4 a01 = tex2Dlod(sShadowVA, float4(uv01, 0, 0));
        float4 a11 = tex2Dlod(sShadowVA, float4(uv11, 0, 0));

        float4 b00v = tex2Dlod(sShadowVB, float4(uv00, 0, 0));
        float4 b10v = tex2Dlod(sShadowVB, float4(uv10, 0, 0));
        float4 b01v = tex2Dlod(sShadowVB, float4(uv01, 0, 0));
        float4 b11v = tex2Dlod(sShadowVB, float4(uv11, 0, 0));

        float invD = rcp(fullDepth + 0.0015);
        float d00 = abs(tex2Dlod(sShadowMetaCur, float4(uv00, 0, 0)).r - fullDepth) * invD;
        float d10 = abs(tex2Dlod(sShadowMetaCur, float4(uv10, 0, 0)).r - fullDepth) * invD;
        float d01 = abs(tex2Dlod(sShadowMetaCur, float4(uv01, 0, 0)).r - fullDepth) * invD;
        float d11 = abs(tex2Dlod(sShadowMetaCur, float4(uv11, 0, 0)).r - fullDepth) * invD;

        float f00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
        float f10 = fracUV.x         * (1.0 - fracUV.y);
        float f01 = (1.0 - fracUV.x) * fracUV.y;
        float f11 = fracUV.x         * fracUV.y;

        float upSharp = 40.0 / clamp(GetFovScale(), 0.65, 1.80);
        float w00 = f00 * exp(-d00 * upSharp);
        float w10 = f10 * exp(-d10 * upSharp);
        float w01 = f01 * exp(-d01 * upSharp);
        float w11 = f11 * exp(-d11 * upSharp);

        float wSum = w00 + w10 + w01 + w11;
        if (wSum < 1e-4)
        {
            outA = a00; outB = b00v; float bestD = d00;
            if (d10 < bestD) { bestD = d10; outA = a10; outB = b10v; }
            if (d01 < bestD) { bestD = d01; outA = a01; outB = b01v; }
            if (d11 < bestD) { outA = a11; outB = b11v; }
            return;
        }

        float invW = rcp(wSum);
        outA = (a00  * w00 + a10  * w10 + a01  * w01 + a11  * w11) * invW;
        outB = (b00v * w00 + b10v * w10 + b01v * w01 + b11v * w11) * invW;
#endif
    }

    // ========================================================================
    //  PASS 4 — FULL-RES 20-LIGHT STUDIO COMPOSITE
    // ========================================================================
    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb;
        [branch]
        if (HSB_Active != 1)
            return float4(origSRGB, 1.0);

        float3 origLinear  = SRGBToLinear(origSRGB);
        float  rawDepth    = ReShade::GetLinearizedDepth(uv);
        float  dL, dR, dU, dD;
        float  centerDepth = GetCleanDepthWithNeighbors(uv, rawDepth, dL, dR, dU, dD);
        int    debugView   = GetDebugView();
        float  skyCutoff   = GetSkyCutoff();

        [branch]
        if (debugView == 4)
        {
            float splitPos = GetSplitPosition();
            if (abs(uv.x - splitPos) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < splitPos)
                return float4(origSRGB, 1.0);
        }

        [branch]
        if (debugView == 5)
        {
            float conf = ((HSB_FeatureMask & 1) != 0) ? tex2Dlod(sShadowMetaCur, float4(uv, 0, 0)).b : 0.0;
            return float4(lerp(float3(0.08, 0.12, 0.30), float3(0.15, 0.95, 0.50), conf), 1.0);
        }

        // Engine v2.0 Phase 3A: Live G-Buffer Inspector (Left 70% = RGB, Right 30% = Alpha)
        [branch]
        if (debugView >= 6 && debugView <= 8)
        {
            if (HSB_HasGBuffer == 0)
            {
                float checker = step(0.5, frac((floor(pos.x * 0.0625) + floor(pos.y * 0.0625)) * 0.5));
                float3 standby = lerp(float3(0.18, 0.07, 0.05), float3(0.28, 0.12, 0.07), checker);
                return float4(lerp(origSRGB * 0.35, standby, 0.55), 1.0);
            }

            float4 gb = (debugView == 6)
                ? tex2Dlod(sHSGBuf0, float4(uv, 0, 0))
                : ((debugView == 7)
                    ? tex2Dlod(sHSGBuf1, float4(uv, 0, 0))
                    : tex2Dlod(sHSGBuf2, float4(uv, 0, 0)));

            const float alphaSplitX = 0.70;
            if (abs(uv.x - alphaSplitX) < ReShade::PixelSize.x * 1.5)
                return float4(0.20, 0.90, 1.00, 1.0);
            if (uv.x > alphaSplitX)
                return float4(gb.aaa, 1.0);
            return float4(saturate(gb.rgb), 1.0);
        }

        float3 anchorPos   = float3(0.0, 0.0, max(HSB_AnchorDepth, 0.2));
        float  effSceneDim = HSB_SceneDimming;
        float  effBgDim    = HSB_BackdropDimming;
        float  effBgStart  = HSB_BackdropStart;
        float  effBgRange  = HSB_BackdropRange;
        float  effExpEV    = HSB_MasterExposureEV;
        bool   showGizmos  = (HSB_ShowGizmos > 0.5);

        float3 combined;
        // Protect 1px hair strands (rawDepth) while sealing alpha-dither holes (centerDepth) BEFORE skyCutoff!
        float  neonDepth  = min(rawDepth, centerDepth);
        float  neonSceneZ = (neonDepth >= skyCutoff)
            ? 1e5
            : max(neonDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale(), 0.01);

        if (centerDepth >= skyCutoff)
        {
            if (debugView == 1) return float4(0.0, 0.0, 0.0, 1.0);
            if (debugView == 2) return float4(1.0, 1.0, 1.0, 1.0);
            if (debugView == 3) return float4(0.5, 0.5, 1.0, 1.0);

            combined = origLinear * (1.0 - effSceneDim) * (1.0 - effBgDim);
        }
        else
        {
            float  tanHalfFov = tan(radians(GetFOV()) * 0.5);
            float3 viewPos    = GetViewPosFast(uv, centerDepth, tanHalfFov);
            float3 viewDir    = normalize(-viewPos);
            float3 normal     = normalize(SampleEffectiveNormal(uv).xyz + 1e-6);
            float3 rawNormal  = normalize(tex2Dlod(sNormalRaw, float4(uv, 0, 0)).xyz + 1e-6);

            bool   hasGbPixel = false;
            float3 gb0Raw     = float3(0.0, 0.0, 0.0);
            [branch]
            if (HSB_HasGBuffer != 0 && HSB_CamRight.w > 0.5)
            {
                gb0Raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
                hasGbPixel = (dot(gb0Raw, gb0Raw) > 1e-4);
            }

            // When native G-Buffer normal is valid, skip depth-noise smoothing penalty so fine detail stays crisp
            float  normalVar = hasGbPixel ? 0.0 : saturate((1.0 - saturate(dot(rawNormal, normal))) * 2.5);

            float4 shadA = float4(1.0, 1.0, 1.0, 1.0);
            float4 shadB = float4(1.0, 1.0, 1.0, 1.0);
            [branch]
            if ((HSB_FeatureMask & 1) != 0)
            {
                SampleUpsampledShadowsDual(uv, centerDepth, shadA, shadB);
            }

            [branch]
            if (debugView == 2)
                return float4(shadA.rgb, 1.0);
            [branch]
            if (debugView == 3)
                return float4(normal * 0.5 + 0.5, 1.0);

            float lum = Luma(origLinear);
            float3 pseudoAlbedo = origLinear / max(pow(lum + 0.12, 0.35), 0.15);
            pseudoAlbedo = clamp(pseudoAlbedo, 0.0, 1.5);

            float3 chroma = origLinear / max(lum, 0.02);
            float skinMask = saturate((chroma.r - chroma.b) * 1.6) * saturate((chroma.r - chroma.g * 0.88) * 2.5);
            float skinAffinity   = lerp(0.18, 1.0, skinMask);
            float pixelRoughness = GetSurfaceRoughness();
            float pixelSpecMult  = 1.0;
            float pixelMetallic  = 0.0;
            float hairZoneMask   = 0.0;

            [branch]
            if (hasGbPixel)
            {
                float4 gb1 = tex2Dlod(sHSGBuf1, float4(uv, 0, 0));
                float3 gb2 = tex2Dlod(sHSGBuf2, float4(uv, 0, 0)).rgb;

                float2 hPx = ReShade::PixelSize * 1.5;
                float4 gb1L = tex2Dlod(sHSGBuf1, float4(uv + float2(-hPx.x,   0.0), 0, 0));
                float4 gb1R = tex2Dlod(sHSGBuf1, float4(uv + float2( hPx.x,   0.0), 0, 0));
                float4 gb1U = tex2Dlod(sHSGBuf1, float4(uv + float2(  0.0, -hPx.y), 0, 0));
                float4 gb1D = tex2Dlod(sHSGBuf1, float4(uv + float2(  0.0,  hPx.y), 0, 0));

                float hC = (1.0 - smoothstep(0.08, 0.22, gb1.a))  * (1.0 - smoothstep(0.22, 0.38, gb1.b));
                float hL = (1.0 - smoothstep(0.08, 0.22, gb1L.a)) * (1.0 - smoothstep(0.22, 0.38, gb1L.b));
                float hR = (1.0 - smoothstep(0.08, 0.22, gb1R.a)) * (1.0 - smoothstep(0.22, 0.38, gb1R.b));
                float hU = (1.0 - smoothstep(0.08, 0.22, gb1U.a)) * (1.0 - smoothstep(0.22, 0.38, gb1U.b));
                float hD = (1.0 - smoothstep(0.08, 0.22, gb1D.a)) * (1.0 - smoothstep(0.22, 0.38, gb1D.b));
                hairZoneMask = max(hC, max(max(hL, hR), max(hU, hD)) * 0.80);

                float3 rawUnlitAlbedo  = max(SRGBToLinear(gb2), 0.015);
                float  litToUnlitRatio = saturate(Luma(origLinear) / max(Luma(rawUnlitAlbedo), 0.03));
                float  gameMicroAO     = lerp(0.30, 1.0, pow(litToUnlitRatio, 0.65));

                float3 origNormChroma  = origLinear / max(Luma(origLinear), 0.02);
                float3 gbNormChroma    = rawUnlitAlbedo / max(Luma(rawUnlitAlbedo), 0.02);
                float  chromaDiff      = length(origNormChroma - gbNormChroma);
                float  gbSurfaceMatch  = 1.0 - smoothstep(0.35, 0.95, chromaDiff);

                float roughBias = clamp(GetSurfaceRoughness() / 0.48, 0.30, 2.20);
                float baseRough = clamp(lerp(0.08, 0.96, gb1.g) * roughBias, 0.06, 0.98);
                float hairRough = clamp(0.56 * roughBias, 0.38, 0.82);
                pixelRoughness  = lerp(baseRough, hairRough, hairZoneMask);

                float2 nPx = ReShade::PixelSize;
                float3 nR  = normalize(tex2Dlod(sNormalRaw, float4(uv + float2(nPx.x, 0.0), 0, 0)).xyz + 1e-6);
                float3 nD  = normalize(tex2Dlod(sNormalRaw, float4(uv + float2(0.0, nPx.y), 0, 0)).xyz + 1e-6);
                float  nDeriv = saturate((length(nR - normal) + length(nD - normal)) * 0.22);
                pixelRoughness = max(pixelRoughness, lerp(0.0, 0.26, nDeriv));

                float baseSpec = lerp(0.35, 1.45, gb1.r) * lerp(0.45, 1.0, gameMicroAO);
                pixelSpecMult  = lerp(baseSpec, 0.55, hairZoneMask);
                skinAffinity   = smoothstep(0.22, 0.65, gb1.b) * (1.0 - hairZoneMask) * lerp(0.25, 1.0, gbSurfaceMatch);
                pixelMetallic  = smoothstep(0.55, 0.92, gb1.r) * (1.0 - hairZoneMask) * (1.0 - skinAffinity);
            }

            // FOV-invariant 8-neighbor geometric slope guard (reuses FP32 cardinal dL/dR/dU/dD from GetCleanDepthWithNeighbors!)
            float2 ePx = ReShade::PixelSize;
            float eL  = abs(dL - centerDepth);
            float eR  = abs(dR - centerDepth);
            float eU  = abs(dU - centerDepth);
            float eD  = abs(dD - centerDepth);
            float eTL = abs(ReShade::GetLinearizedDepth(uv + float2(-ePx.x, -ePx.y)) - centerDepth);
            float eTR = abs(ReShade::GetLinearizedDepth(uv + float2( ePx.x, -ePx.y)) - centerDepth);
            float eBL = abs(ReShade::GetLinearizedDepth(uv + float2(-ePx.x,  ePx.y)) - centerDepth);
            float eBR = abs(ReShade::GetLinearizedDepth(uv + float2( ePx.x,  ePx.y)) - centerDepth);
            float pixelDepthUnit = max(centerDepth * tanHalfFov * 2.0 * ReShade::PixelSize.y, 1e-7);
            float edgeSlope = max(max(max(eL, eR), max(eU, eD)), max(max(eTL, eTR), max(eBL, eBR))) / pixelDepthUnit;
            float hairEdgeFactor = smoothstep(2.6, 8.0, edgeSlope);

            // Prevent 1-pixel bright alpha-hair fringe pixels from being amplified into white/cyan sparkles
            if ((!hasGbPixel || hairZoneMask > 0.20) && hairEdgeFactor > 0.05)
            {
                float lL = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-ePx.x, 0.0), 0, 0)).rgb));
                float lR = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( ePx.x, 0.0), 0, 0)).rgb));
                float lU = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, -ePx.y), 0, 0)).rgb));
                float lD = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0,  ePx.y), 0, 0)).rgb));
                float medL = Median5(lL, lR, lU, lD, lum);
                if (lum > medL * 1.15 + 0.01)
                {
                    float scaleDown = lerp(1.0, (medL + 0.01) / max(lum, 0.01), hairEdgeFactor * 0.90);
                    pseudoAlbedo *= scaleDown;
                }
            }

            float distBehindSubject = viewPos.z - anchorPos.z;
            float bgMask = smoothstep(effBgStart, effBgStart + effBgRange, distBehindSubject);
            // Smoothly soften low-poly studio dome / backdrop normals far behind the subject (gentle when G-Buffer active)
            float bgDomeSmooth = smoothstep(max(effBgStart * 0.65, 0.45), effBgStart + effBgRange * 0.75, distBehindSubject);
            normal = normalize(lerp(normal, viewDir, bgDomeSmooth * (hasGbPixel ? 0.15 : 0.72)) + 1e-6);

            float shadArr[8] = { shadA.x, shadA.y, shadA.z, shadA.w, shadB.x, shadB.y, shadB.z, shadB.w };
            float3 studioLight = float3(0.0, 0.0, 0.0);
            int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
            float effHairEdge = hasGbPixel ? (hairEdgeFactor * lerp(0.25, 0.92, hairZoneMask)) : hairEdgeFactor;

            [loop]
            for (int i = 0; i < lightCount; ++i)
            {
                ResolvedLight RL = ResolveLight(i);
                if (!RL.enabled || RL.intensity <= 0.001)
                    continue;

                float sv = (RL.shadowSlot >= 0 && RL.shadowSlot < 8) ? shadArr[RL.shadowSlot] : 1.0;
                studioLight += EvaluateStudioLight(viewPos, normal, viewDir, pseudoAlbedo, skinAffinity, pixelRoughness, pixelSpecMult, pixelMetallic, normalVar, effHairEdge, RL, sv);
            }

            studioLight *= exp2(effExpEV);
            float rolloff = GetHighlightRolloff();

            [branch]
            if (debugView == 1)
            {
                float3 onlyOut = studioLight / (1.0 + studioLight * rolloff * 0.5);
                return float4(LinearToSRGB(onlyOut), 1.0);
            }

            // Apply Backdrop Falloff to both ambient AND far backdrop studio light so low-poly domes stay silky clean
            float ambientMult = (1.0 - effSceneDim) * (1.0 - effBgDim * bgMask);
            float bgLightMult = 1.0 - effBgDim * bgMask * 0.80;

            combined = origLinear * ambientMult + studioLight * bgLightMult;
        }

        // Single unified Visible 3D Neon + True 3D Volumetric Fog Beam pass (gated by Bridge HSB_FeatureMask)
        [branch]
        if ((HSB_FeatureMask & 2) != 0)
            combined += EvaluateVisibleNeon(uv, neonSceneZ);
        [branch]
        if ((HSB_FeatureMask & 4) != 0)
            combined += EvaluateVolumetricBeams3D(uv, pos.xy, neonSceneZ) * exp2(effExpEV);

        float finalRolloff = GetHighlightRolloff();
        if (finalRolloff > 0.001)
        {
            float cLum = Luma(combined);
            float over = max(cLum - 0.8, 0.0);
            float compressed = (cLum <= 0.8) ? cLum : (0.8 + over / (1.0 + over * finalRolloff * 0.65));
            combined *= compressed / max(cLum, 1e-5);
        }

        [branch]
        if (showGizmos)
        {
            int gCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
            [loop]
            for (int g = 0; g < gCount; ++g)
            {
                ResolvedLight RL = ResolveLight(g);
                combined = DrawLightGizmo(combined, uv, neonSceneZ, RL, GetGizmoPaletteColor(g), g == HSB_SelectedLight);
            }
        }

        return float4(LinearToSRGB(saturate(combined)), 1.0);
    }

    // ========================================================================
    //  TECHNIQUE
    // ========================================================================
    technique Lumia_StudioLight <
        ui_label = "Lumia Studio Light v1.3.3";
        ui_tooltip = "v1.3.3 - Plugin-Driven 20-Light GPose Studio Renderer (/lumia — 8 Dynamic Shadow Slots, V-Ray Plane Light, Real IESNA LM-63 .ies Import, 3D Curved Spline/Tube/Ring/Spiral/Sphere Neon, Volumetric Beams & Hair-Safe PBR Lighting).";
    >
    {
        pass Normals
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_Normals;
            RenderTarget = TexNormalRaw;
        }
        pass NormalAtrous1
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous1;
            RenderTarget = TexNormalH;
        }
        pass NormalAtrous2
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous2;
            RenderTarget = TexNormalV;
        }
        pass NormalAtrous3
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous3;
            RenderTarget = TexNormalH;
        }
        pass NormalAtrous4
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous4;
            RenderTarget = TexNormalV;
        }
        pass Shadows
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_Shadows;
            RenderTarget0 = TexShadowRawA;
            RenderTarget1 = TexShadowRawB;
        }
        pass ShadowTemporal
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowTemporal;
            RenderTarget0 = TexShadowAccumA;
            RenderTarget1 = TexShadowAccumB;
            RenderTarget2 = TexShadowMetaCur;
        }
        pass ShadowSaveHistory
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowSaveHistory;
            RenderTarget0 = TexShadowHistA;
            RenderTarget1 = TexShadowHistB;
            RenderTarget2 = TexShadowMetaHist;
        }
        pass ShadowBlurH
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowBlurH;
            RenderTarget0 = TexShadowHA;
            RenderTarget1 = TexShadowHB;
        }
        pass ShadowBlurV
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowBlurV;
            RenderTarget0 = TexShadowVA;
            RenderTarget1 = TexShadowVB;
        }
        pass Composite
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_Composite;
        }
    }
}
