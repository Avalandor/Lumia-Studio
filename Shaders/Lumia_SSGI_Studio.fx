// ============================================================================
//  Lumia_SSGI_Studio.fx  (v1.3.3)
//  @version 1.3.3
//  Bridge-Driven Horizon-Based SSGI & AO for Lumia Studio v2.0
//
//  Driven via Unified Quad-Channel Bridge v1.5.0+ (Channel 4: HSG_*):
//    - Live Camera FOV Sync (physically accurate 3D view-space at every zoom!)
//    - True 3D Camera-Motion Anti-Ghosting (zero smearing during orbit/pan,
//      ultra-clean progressive SVGF-Lite convergence when camera is steady)
//    - Zero-Cost Passthrough when HSG_Active != 1 (0% GPU hit when OFF)
//    - Darkroom-Aware Sky Ambient Attenuation (driven by StudioLight Darkroom)
//    - Zero External Textures & Zero Cluttered ReShade Sliders
// ============================================================================

#include "ReShade.fxh"

#ifndef LUMIA_SSGI_RES_SCALE
    // 0 = Full Res (Ultra GPose), 1 = Half Res (Balanced - Default), 2 = Quarter Res (Fast Gameplay)
    #define LUMIA_SSGI_RES_SCALE 1
#endif

#if LUMIA_SSGI_RES_SCALE == 0
    #define HSGS_W BUFFER_WIDTH
    #define HSGS_H BUFFER_HEIGHT
#elif LUMIA_SSGI_RES_SCALE == 2
    #define HSGS_W (BUFFER_WIDTH  / 4)
    #define HSGS_H (BUFFER_HEIGHT / 4)
#else
    #define HSGS_W (BUFFER_WIDTH  / 2)
    #define HSGS_H (BUFFER_HEIGHT / 2)
#endif

#define HSGS_RAD_W   (BUFFER_WIDTH  / 2)
#define HSGS_RAD_H   (BUFFER_HEIGHT / 2)
#define HSGS_ASPECT  (float(BUFFER_WIDTH) * BUFFER_RCP_HEIGHT)
#define HSGS_PI      3.14159265359
#define HSGS_HALF_PI 1.57079632679

#ifndef RESHADE_DEPTH_LINEARIZATION_FAR_PLANE
    #define RESHADE_DEPTH_LINEARIZATION_FAR_PLANE 1000.0
#endif

// ============================================================================
//  BRIDGE UNIFORMS — CHANNEL 4 (Driven by LumiaStudioBridge v1.5.0+)
// ============================================================================
uniform int    HSG_Active   < hidden = true; > = 0;
uniform float4 HSG_GI0      < hidden = true; > = float4(1.35, 1.15, 0.30, 0.85); // giInt, giSat, skyBounce, emissiveBoost
uniform float4 HSG_GI1      < hidden = true; > = float4(3.00, 0.85, 1.20, 0.75); // hlClamp, aoInt, aoPower, multiBounceAO
uniform float4 HSG_Ray0     < hidden = true; > = float4(4.50, 0.75, 0.24, 0.45); // rayRad, aoRad, maxScreenRad, thickness
uniform float4 HSG_Ray1     < hidden = true; > = float4(0.035, 60.0, 0.0, 0.50); // normalBias, liveFovDeg, camMotion, splitPos
uniform float4 HSG_Denoise0 < hidden = true; > = float4(0.90, 0.55, 1.75, 35.0); // tempStr, antiGhost, denoiseRad, edgeSharp
uniform float4 HSG_Fade0    < hidden = true; > = float4(0.55, 0.45, 0.96, 0.00); // hlProtect, fadeStart, fadeEnd, pad
uniform int4   HSG_ModesInt   < hidden = true; > = int4(4, 8, 1, 0);               // slices, steps, enableTemporal, debugView
uniform int    HSG_HasGBuffer < hidden = true; > = 0;                              // Engine v2.0 Phase 3B: 1 = HS_GBUF_RT0 bound
uniform float4 HSG_CamRight   < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);     // World->View Camera Right.xyz, w = valid
uniform float4 HSG_CamUp      < hidden = true; > = float4(0.0, 1.0, 0.0, 0.0);     // World->View Camera Up.xyz
uniform float4 HSG_CamFwd     < hidden = true; > = float4(0.0, 0.0, 1.0, 0.0);     // World->View Camera Forward.xyz

uniform uint HSG_FrameCount < source = "framecount"; >;

namespace LumiaSSGIStudio
{
    // Engine v2.0 Phase 3B: Optional FFXIV G-Buffer World-Space Normal, Material & Unlit Albedo textures
    texture TexHSGBuf0 : HS_GBUF_RT0;
    texture TexHSGBuf1 : HS_GBUF_RT1;
    texture TexHSGBuf2 : HS_GBUF_RT2;
    sampler sHSGBuf0 { Texture = TexHSGBuf0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf1 { Texture = TexHSGBuf1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf2 { Texture = TexHSGBuf2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    texture TexRadiance    { Width = HSGS_RAD_W; Height = HSGS_RAD_H; Format = RGBA16F; };
    texture TexGI          { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexTemporal    { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexMetaTemp    { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexHistoryGI   { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexHistoryMeta { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexDenoiseH    { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };
    texture TexDenoiseV    { Width = HSGS_W;     Height = HSGS_H;     Format = RGBA16F; };

    sampler sRadiance    { Texture = TexRadiance;    AddressU = CLAMP; AddressV = CLAMP; };
    sampler sRadiancePt  { Texture = TexRadiance;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sGI          { Texture = TexGI;          AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sTemporal    { Texture = TexTemporal;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sMetaTemp    { Texture = TexMetaTemp;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHistoryGI   { Texture = TexHistoryGI;   AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHistoryMeta { Texture = TexHistoryMeta; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sDenoiseH    { Texture = TexDenoiseH;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sDenoiseV    { Texture = TexDenoiseV;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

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

    float Median3(float a, float b, float c)
    {
        return max(min(a, b), min(max(a, b), c));
    }

    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    // 5-tap exact median filter seals 1-pixel FFXIV alpha-dithered hair/tail depth holes cleanly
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

    float GetCleanDepth(float2 uv)
    {
        float2 px = ReShade::PixelSize;
        float dC = ReShade::GetLinearizedDepth(uv);
        float dL = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
        float dR = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
        float dU = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        float dD = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
        return Median5(dL, dR, dU, dD, dC);
    }

    float3 GetViewPos(float2 uv, float linearDepth, float tanHalfFov)
    {
        // Normalized relative depthScale (FFXIV default NearPlane = 0.1) preserves existing AO/GI presets
        // while staying dynamically synced when NearPlane or DepthScaleMultiplier changes in Dalamud.
        float relDepthScale = (HSG_Fade0.w > 0.0001) ? (HSG_Fade0.w / 0.1) : 1.0;
        float z = max(linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * relDepthScale, 0.01);
        float2 ndc = uv * 2.0 - 1.0;
        float2 xy = float2(ndc.x * HSGS_ASPECT, -ndc.y) * tanHalfFov * z;
        return float3(xy, z);
    }

    float3 ReconstructNormal(float2 uv, float centerDepth, float3 centerPos, float tanHalfFov)
    {
        // Single 3x3 neighborhood (8 outer taps + tangent Median3) seals 1px alpha-dither hair holes
        // while cutting depth fetches by 60% compared to 4x full Median5 calls.
        float2 px = ReShade::PixelSize;
        float dTL = ReShade::GetLinearizedDepth(uv + float2(-px.x, -px.y));
        float dT  = ReShade::GetLinearizedDepth(uv + float2(  0.0, -px.y));
        float dTR = ReShade::GetLinearizedDepth(uv + float2( px.x, -px.y));
        float dL0 = ReShade::GetLinearizedDepth(uv + float2(-px.x,   0.0));
        float dR0 = ReShade::GetLinearizedDepth(uv + float2( px.x,   0.0));
        float dBL = ReShade::GetLinearizedDepth(uv + float2(-px.x,  px.y));
        float dB  = ReShade::GetLinearizedDepth(uv + float2(  0.0,  px.y));
        float dBR = ReShade::GetLinearizedDepth(uv + float2( px.x,  px.y));

        float dL = Median3(dTL, dL0, dBL);
        float dR = Median3(dTR, dR0, dBR);
        float dU = Median3(dTL, dT,  dTR);
        float dD = Median3(dBL, dB,  dBR);

        float diffL = abs(dL - centerDepth);
        float diffR = abs(dR - centerDepth);
        float diffU = abs(dU - centerDepth);
        float diffD = abs(dD - centerDepth);

        float3 dPdx = (diffL < diffR)
            ? (centerPos - GetViewPos(uv + float2(-px.x, 0.0), dL, tanHalfFov))
            : (GetViewPos(uv + float2(px.x, 0.0), dR, tanHalfFov) - centerPos);

        float3 dPdy = (diffU < diffD)
            ? (GetViewPos(uv + float2(0.0, -px.y), dU, tanHalfFov) - centerPos)
            : (centerPos - GetViewPos(uv + float2(0.0, px.y), dD, tanHalfFov));

        float3 c = cross(dPdy * 1000.0, dPdx * 1000.0);
        float  cLen2 = dot(c, c);
        float3 viewDir = normalize(-centerPos);
        float3 n = (cLen2 > 1e-12) ? (c * rsqrt(cLen2)) : viewDir;
        if (dot(n, viewDir) < 0.0)
            n = -n;

        float thinX = min(diffL, diffR) / max(centerDepth, 1e-4);
        float thinY = min(diffU, diffD) / max(centerDepth, 1e-4);
        float thinFactor = smoothstep(0.008, 0.035, max(thinX, thinY));
        n = normalize(lerp(n, viewDir, thinFactor * 0.85));
        return n;
    }

    float3 GetBestNormal(float2 uv, float centerDepth, float3 centerPos, float tanHalfFov)
    {
        [branch]
        if (HSG_HasGBuffer != 0 && HSG_CamRight.w > 0.5)
        {
            float3 raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
            if (dot(raw, raw) > 1e-4)
            {
                float3 wN = raw * 2.0 - 1.0;
                float len2 = dot(wN, wN);
                if (len2 > 1e-4)
                {
                    wN *= rsqrt(len2);
                    float3 gbViewN = normalize(float3(
                        dot(wN, HSG_CamRight.xyz),
                        dot(wN, HSG_CamUp.xyz),
                        dot(wN, HSG_CamFwd.xyz)) + 1e-6);

                    // Guard backfacing silhouette normals so GTAO nAngle stays within [-PI/2, +PI/2]
                    float3 viewDir = normalize(-centerPos);
                    float  nv = dot(gbViewN, viewDir);
                    if (nv < 0.05)
                        gbViewN = normalize(gbViewN + viewDir * (0.05 - nv));

                    // On FFXIV Dawntrail hair (RT1.a ~= 0, non-skin RT1.b low), blend gently with depth normal
                    // so bangs & hair strands preserve natural ambient occlusion depth uniformly
                    float4 gb1 = tex2Dlod(sHSGBuf1, float4(uv, 0, 0));
                    float hairMask = (1.0 - smoothstep(0.08, 0.22, gb1.a))
                                   * (1.0 - smoothstep(0.22, 0.38, gb1.b));
                    if (hairMask > 0.05)
                    {
                        float3 depthN = ReconstructNormal(uv, centerDepth, centerPos, tanHalfFov);
                        return normalize(lerp(gbViewN, depthN, hairMask * 0.45) + 1e-6);
                    }
                    return gbViewN;
                }
            }
        }
        return ReconstructNormal(uv, centerDepth, centerPos, tanHalfFov);
    }

    float IntegrateArc(float h1, float h2, float n)
    {
        float cosN = cos(n);
        float sinN = sin(n);
        float a1 = -cos(2.0 * h1 - n) + cosN + 2.0 * h1 * sinN;
        float a2 = -cos(2.0 * h2 - n) + cosN + 2.0 * h2 * sinN;
        return 0.25 * (a1 + a2);
    }

    float3 MultiBounceAO(float ao, float3 albedo)
    {
        float3 a =  2.0404 * albedo - 0.3324;
        float3 b = -4.7951 * albedo + 0.6417;
        float3 c =  2.7552 * albedo + 0.6903;
        return max(ao.xxx, ((ao * a + b) * ao + c) * ao);
    }

    // ========================================================================
    //  PASS 1 — KARIS-FILTERED LINEAR RADIANCE BUFFER
    // ========================================================================
    float4 PS_Prefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HSG_Active != 1)
        {
            discard;
        }

        // Exact half-res box-filter centers at +/-0.5 full-res pixel
        float2 px = ReShade::PixelSize * 0.5;
        float2 uv0 = uv + float2(-px.x, -px.y);
        float2 uv1 = uv + float2( px.x, -px.y);
        float2 uv2 = uv + float2(-px.x,  px.y);
        float2 uv3 = uv + float2( px.x,  px.y);

        float3 cC = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv,  0, 0)).rgb);
        float3 c0 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv0, 0, 0)).rgb);
        float3 c1 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv1, 0, 0)).rgb);
        float3 c2 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv2, 0, 0)).rgb);
        float3 c3 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv3, 0, 0)).rgb);

        // Store alpha-dither-sealed clean depth in .a for downstream Temporal/Denoise passes via sRadiancePt
        float depth = GetCleanDepth(uv);
        float invD  = rcp(depth + 0.0015);
        float wd0   = exp(-abs(ReShade::GetLinearizedDepth(uv0) - depth) * invD * 45.0);
        float wd1   = exp(-abs(ReShade::GetLinearizedDepth(uv1) - depth) * invD * 45.0);
        float wd2   = exp(-abs(ReShade::GetLinearizedDepth(uv2) - depth) * invD * 45.0);
        float wd3   = exp(-abs(ReShade::GetLinearizedDepth(uv3) - depth) * invD * 45.0);

        float wC = 2.0 / (1.0 + Luma(cC) * 1.5);
        float w0 = wd0 / (1.0 + Luma(c0) * 1.5);
        float w1 = wd1 / (1.0 + Luma(c1) * 1.5);
        float w2 = wd2 / (1.0 + Luma(c2) * 1.5);
        float w3 = wd3 / (1.0 + Luma(c3) * 1.5);
        float3 rad = (cC * wC + c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3) / max(wC + w0 + w1 + w2 + w3, 1e-5);

        float emissiveBoost = HSG_GI0.w;
        float hlClamp       = max(HSG_GI1.x, 0.5);

        float lum = Luma(rad);
        float emissive = smoothstep(0.55, 1.15, lum);
        rad *= (1.0 + emissive * emissiveBoost * 1.8);

        float newLum = Luma(rad);
        if (newLum > hlClamp)
            rad *= hlClamp / max(newLum, 1e-5);

        return float4(rad, depth);
    }

    // ========================================================================
    //  PASS 2 — LIVE-FOV HORIZON-BASED SSGI + GTAO INTEGRATOR
    // ========================================================================
    float4 PS_SSGI(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HSG_Active != 1)
        {
            discard;
        }

        float fadeStart = HSG_Fade0.y;
        float fadeEnd   = max(HSG_Fade0.z, 0.05);

        float centerDepth = GetCleanDepth(uv);
        if (centerDepth >= fadeEnd || centerDepth >= 0.999)
            return float4(0.0, 0.0, 0.0, 1.0);

        float fovDeg     = clamp(HSG_Ray1.y, 12.0, 120.0);
        float tanHalfFov = tan(radians(fovDeg) * 0.5);

        float3 viewPos   = GetViewPos(uv, centerDepth, tanHalfFov);
        float3 viewDir   = normalize(-viewPos);
        float3 normal    = GetBestNormal(uv, centerDepth, viewPos, tanHalfFov);
        float3 originPos = viewPos + normal * (HSG_Ray1.x * viewPos.z * 0.05);

        float rayRadius       = max(HSG_Ray0.x, 0.2);
        float aoRadius        = min(max(HSG_Ray0.y, 0.08), rayRadius);
        float maxScreenRadius = clamp(HSG_Ray0.z, 0.04, 0.50);
        float thickness       = saturate(HSG_Ray0.w);
        float skyBounce       = max(HSG_GI0.z, 0.0);

        float screenRadiusY = rayRadius / max(viewPos.z * tanHalfFov * 2.0, 0.01);
        screenRadiusY = clamp(screenRadiusY, ReShade::PixelSize.y * 4.0, maxScreenRadius);
        float2 screenRadius = float2(screenRadiusY / HSGS_ASPECT, screenRadiusY);

        float aoFalloffStart = aoRadius * 0.45;
        float invAOFalloff   = rcp(max(aoRadius - aoFalloffStart, 0.001));
        float giFalloffStart = rayRadius * 0.50;
        float invGIFalloff   = rcp(max(rayRadius - giFalloffStart, 0.001));
        float invGIRadius    = rcp(max(rayRadius, 0.01));

        bool  enableTemp = (HSG_ModesInt.z != 0) && (HSG_Denoise0.x > 0.001);
        float frameIdx   = enableTemp ? float(HSG_FrameCount % 64) : 0.0;
        float noiseRot   = frac(IGN(pos.xy) + frameIdx * 0.61803398875);
        float noiseStep  = frac(IGN(pos.xy + float2(19.37, 43.11)) + frameIdx * 0.7548776662);

        int slices = clamp(HSG_ModesInt.x, 1, 8);
        int steps  = clamp(HSG_ModesInt.y, 2, 16);

        float3 giSum = 0.0;
        float  aoSum = 0.0;

        [loop]
        for (int s = 0; s < slices; s++)
        {
            float angle = (float(s) + noiseRot) * (HSGS_PI / float(slices));
            float2 sliceDirScreen = float2(cos(angle), sin(angle));
            float3 sliceDirView   = float3(sliceDirScreen.x, -sliceDirScreen.y, 0.0);

            float3 orthoDir   = sliceDirView - dot(sliceDirView, viewDir) * viewDir;
            float3 axis       = normalize(cross(orthoDir, viewDir) + 1e-6);
            float3 projNormal = normal - dot(normal, axis) * axis;
            float projLen     = length(projNormal);

            float cosN   = clamp(dot(projNormal, viewDir) / max(projLen, 1e-5), -1.0, 1.0);
            float signN  = sign(dot(orthoDir, projNormal));
            float nAngle = -signN * acos(cosN);

            float lowCos1   = cos(nAngle - HSGS_HALF_PI);
            float lowCos2   = cos(nAngle + HSGS_HALF_PI);
            float maxCos1   = lowCos1;
            float maxCos2   = lowCos2;
            float maxGICos1 = lowCos1;
            float maxGICos2 = lowCos2;

            float maxAng1 = acos(clamp(lowCos1, -1.0, 1.0));
            float maxAng2 = acos(clamp(lowCos2, -1.0, 1.0));

            [loop]
            for (int stepIdx = 0; stepIdx < steps; stepIdx++)
            {
                float t = (float(stepIdx) + noiseStep) / float(steps);
                float sampleDist = t * t;
                float2 uvOffset = sliceDirScreen * screenRadius * sampleDist;

                // Positive direction (+dir)
                float2 uv1 = uv + uvOffset;
                if (all(uv1 >= 0.0) && all(uv1 <= 1.0))
                {
                    float d1 = ReShade::GetLinearizedDepth(uv1);
                    float3 rad1 = tex2Dlod(sRadiance, float4(uv1, 0, 0)).rgb;
                    bool isSky1 = (d1 >= 0.998);

                    if (isSky1)
                    {
                        [branch]
                        if (skyBounce > 0.001)
                        {
                            float openSky1 = saturate(1.0 - max(maxGICos1, 0.0));
                            if (openSky1 > 0.01)
                            {
                                float3 skyDir1 = normalize(sliceDirView + viewDir * 0.5);
                                float  ndlSky1 = saturate(dot(normal, skyDir1));
                                giSum += rad1 * (ndlSky1 * openSky1 * skyBounce * 0.25 / float(steps));
                            }
                        }
                    }
                    else
                    {
                        float3 p1 = GetViewPos(uv1, d1, tanHalfFov) - originPos;
                        float len1 = length(p1);
                        float3 dir1 = p1 / max(len1, 1e-5);
                        float hCos1 = dot(dir1, viewDir);

                        float aoFall1 = saturate((aoRadius - len1) * invAOFalloff);
                        float giFall1 = saturate((rayRadius - len1) * invGIFalloff);
                        float thin1   = lerp(1.0, aoFall1, thickness);
                        float effCos1 = lerp(lowCos1, hCos1, aoFall1 * thin1);

                        float effGICos1 = lerp(lowCos1, hCos1, giFall1);
                        if (effGICos1 > maxGICos1)
                        {
                            float newAng1 = acos(clamp(effGICos1, -1.0, 1.0));
                            float dAng1   = max(0.0, maxAng1 - newAng1);

                            float ndl1 = saturate(dot(normal, dir1));
                            float distAtten1 = rcp(1.0 + (len1 * invGIRadius) * (len1 * invGIRadius) * 2.5);
                            giSum += rad1 * (ndl1 * dAng1 * distAtten1 * giFall1);
                            maxGICos1 = effGICos1;
                            maxAng1 = newAng1;
                        }
                        if (effCos1 > maxCos1)
                            maxCos1 = effCos1;
                    }
                }

                // Negative direction (-dir)
                float2 uv2 = uv - uvOffset;
                if (all(uv2 >= 0.0) && all(uv2 <= 1.0))
                {
                    float d2 = ReShade::GetLinearizedDepth(uv2);
                    float3 rad2 = tex2Dlod(sRadiance, float4(uv2, 0, 0)).rgb;
                    bool isSky2 = (d2 >= 0.998);

                    if (isSky2)
                    {
                        [branch]
                        if (skyBounce > 0.001)
                        {
                            float openSky2 = saturate(1.0 - max(maxGICos2, 0.0));
                            if (openSky2 > 0.01)
                            {
                                float3 skyDir2 = normalize(-sliceDirView + viewDir * 0.5);
                                float  ndlSky2 = saturate(dot(normal, skyDir2));
                                giSum += rad2 * (ndlSky2 * openSky2 * skyBounce * 0.25 / float(steps));
                            }
                        }
                    }
                    else
                    {
                        float3 p2 = GetViewPos(uv2, d2, tanHalfFov) - originPos;
                        float len2 = length(p2);
                        float3 dir2 = p2 / max(len2, 1e-5);
                        float hCos2 = dot(dir2, viewDir);

                        float aoFall2 = saturate((aoRadius - len2) * invAOFalloff);
                        float giFall2 = saturate((rayRadius - len2) * invGIFalloff);
                        float thin2   = lerp(1.0, aoFall2, thickness);
                        float effCos2 = lerp(lowCos2, hCos2, aoFall2 * thin2);

                        float effGICos2 = lerp(lowCos2, hCos2, giFall2);
                        if (effGICos2 > maxGICos2)
                        {
                            float newAng2 = acos(clamp(effGICos2, -1.0, 1.0));
                            float dAng2   = max(0.0, maxAng2 - newAng2);

                            float ndl2 = saturate(dot(normal, dir2));
                            float distAtten2 = rcp(1.0 + (len2 * invGIRadius) * (len2 * invGIRadius) * 2.5);
                            giSum += rad2 * (ndl2 * dAng2 * distAtten2 * giFall2);
                            maxGICos2 = effGICos2;
                            maxAng2 = newAng2;
                        }
                        if (effCos2 > maxCos2)
                            maxCos2 = effCos2;
                    }
                }
            }

            float h1 = -acos(clamp(maxCos1, -1.0, 1.0));
            float h2 =  acos(clamp(maxCos2, -1.0, 1.0));
            h1 = nAngle + max(h1 - nAngle, -HSGS_HALF_PI);
            h2 = nAngle + min(h2 - nAngle,  HSGS_HALF_PI);

            aoSum += projLen * IntegrateArc(h1, h2, nAngle);
        }

        float invSlices = rcp(float(slices));
        float3 gi = giSum * invSlices;
        float  ao = saturate(aoSum * invSlices);

        float fade = 1.0 - smoothstep(fadeStart, max(fadeEnd, fadeStart + 0.001), centerDepth);
        gi *= fade;
        ao = lerp(1.0, ao, fade);

        return float4(max(gi, 0.0), ao);
    }

    // ========================================================================
    //  PASS 3 — MOTION-AWARE SVGF-LITE TEMPORAL ACCUMULATION
    // ========================================================================
    void PS_TemporalAccum(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oGI   : SV_Target0,
        out float4 oMeta : SV_Target1)
    {
        [branch]
        if (HSG_Active != 1)
        {
            oGI   = float4(0.0, 0.0, 0.0, 1.0);
            oMeta = float4(0.0, 0.0, 0.0, 1.0);
            discard;
        }

        float4 currGI    = tex2Dlod(sGI, float4(uv, 0, 0));
        float4 radMeta   = tex2Dlod(sRadiancePt, float4(uv, 0, 0));
        float  currDepth = radMeta.a;
        float  currLuma  = Luma(radMeta.rgb);

        float tempStr   = saturate(HSG_Denoise0.x);
        float antiGhost = saturate(HSG_Denoise0.y);
        float camMotion = saturate(HSG_Ray1.z);
        float fadeEnd   = max(HSG_Fade0.z, 0.05);

        if (HSG_ModesInt.z == 0 || tempStr <= 0.001 || currDepth >= fadeEnd || currDepth >= 0.999)
        {
            oGI   = currGI;
            oMeta = float4(currDepth, currLuma, 0.0, 1.0);
            return;
        }

        float4 prevGI   = tex2Dlod(sHistoryGI,   float4(uv, 0, 0));
        float4 prevMeta = tex2Dlod(sHistoryMeta, float4(uv, 0, 0));

        float prevDepth      = prevMeta.r;
        float prevLuma       = prevMeta.g;
        float prevConfidence = prevMeta.b;

        float invD = rcp(currDepth + 0.0015);

        float depthRelDiff = abs(currDepth - prevDepth) * invD;
        float depthThresh  = lerp(0.030, 0.006, antiGhost);
        float depthValid   = 1.0 - smoothstep(depthThresh * 0.25, depthThresh, depthRelDiff);

        float lumaRelDiff  = abs(currLuma - prevLuma) / (max(currLuma, prevLuma) + 0.12);
        float lumaThresh   = lerp(0.35, 0.08, antiGhost);
        float lumaValid    = 1.0 - smoothstep(lumaThresh * 0.25, lumaThresh, lumaRelDiff);

        // True 3D camera-motion rejection from Dalamud (0% smearing when orbiting, 100% crisp convergence when steady!)
        float motionValid  = saturate(1.0 - camMotion * lerp(1.25, 4.50, antiGhost));
        float historyValid = depthValid * lumaValid * motionValid * step(0.0001, prevDepth);

        float2 texel = float2(1.0 / float(HSGS_W), 1.0 / float(HSGS_H));
        float4 m1   = 0.0;
        float4 m2   = 0.0;
        float  wSum = 0.0;

        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float2 sUV  = uv + float2(x, y) * texel;
                float4 sVal = tex2Dlod(sGI, float4(sUV, 0, 0));
                float  sD   = tex2Dlod(sRadiancePt, float4(sUV, 0, 0)).a;
                float  w    = exp(-abs(sD - currDepth) * invD * 25.0);
                m1   += sVal * w;
                m2   += (sVal * sVal) * w;
                wSum += w;
            }
        }

        float  invW     = rcp(max(wSum, 1e-5));
        float4 mean     = m1 * invW;
        float4 variance = max(m2 * invW - mean * mean, 0.0);
        float4 stdDev   = sqrt(variance);

        float  gamma       = lerp(2.75, 0.90, antiGhost) * lerp(0.55, 1.0, historyValid);
        float4 clampExtent = stdDev * gamma + 0.002;
        float4 clampedPrev = clamp(prevGI, max(mean - clampExtent, 0.0), mean + clampExtent);

        float prevFrames    = prevConfidence * 32.0 * historyValid;
        float rampAlpha     = prevFrames / (prevFrames + 1.0);
        float alpha         = min(rampAlpha, tempStr) * historyValid;
        float newConfidence = min(prevFrames + 1.0, 32.0) / 32.0;

        oGI   = lerp(currGI, clampedPrev, alpha);
        oMeta = float4(currDepth, currLuma, newConfidence, 1.0);
    }

    // ========================================================================
    //  PASS 4 — SAVE TEMPORAL HISTORY
    // ========================================================================
    void PS_SaveHistory(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oGI   : SV_Target0,
        out float4 oMeta : SV_Target1)
    {
        [branch]
        if (HSG_Active != 1 || HSG_ModesInt.z == 0 || HSG_Denoise0.x <= 0.001)
        {
            oGI   = float4(0.0, 0.0, 0.0, 1.0);
            oMeta = float4(0.0, 0.0, 0.0, 1.0);
            discard;
        }
        oGI   = tex2Dlod(sTemporal, float4(uv, 0, 0));
        oMeta = tex2Dlod(sMetaTemp, float4(uv, 0, 0));
    }

    // ========================================================================
    //  PASS 5 & 6 — ADAPTIVE SEPARABLE DEPTH-AWARE BILATERAL DENOISE
    // ========================================================================
    float4 BilateralDenoise(sampler s, float2 uv, float2 stepDir)
    {
        float denoiseRadius = HSG_Denoise0.z;
        [branch]
        if (HSG_Active != 1 || denoiseRadius <= 0.01)
        {
            discard;
        }

        float4 center = tex2Dlod(s, float4(uv, 0, 0));

        float effRadius = denoiseRadius * clamp(float(BUFFER_HEIGHT) / 1080.0, 1.0, 4.0);
        if (HSG_ModesInt.z != 0 && HSG_Denoise0.x > 0.001)
        {
            float confidence = tex2Dlod(sMetaTemp, float4(uv, 0, 0)).b;
            effRadius *= lerp(1.15, 0.72, saturate(confidence * 2.0));
        }

        float centerD  = tex2Dlod(sRadiancePt, float4(uv, 0, 0)).a;
        float invD     = rcp(centerD + 0.0015);
        float edgeShp  = max(HSG_Denoise0.w, 1.0);
        // Quadratic Gaussian edge-stop for GI: stays smooth on gently curved skin/cloth
        // while hard-blocking bright backdrop radiance across silhouette depth jumps!
        float sharpGI2 = edgeShp * edgeShp * 0.85;
        float sharpAO  = edgeShp;

        static const float weights[6] = { 0.21, 0.18, 0.135, 0.085, 0.045, 0.02 };
        float3 giSum  = center.rgb * weights[0];
        float  aoSum  = center.a   * weights[0];
        float  wGISum = weights[0];
        float  wAOSum = weights[0];

        [unroll]
        for (int i = 1; i < 6; i++)
        {
            float2 off = stepDir * (float(i) * effRadius);
            float2 uvP = uv + off;
            float2 uvN = uv - off;

            float dP = tex2Dlod(sRadiancePt, float4(uvP, 0, 0)).a;
            float dN = tex2Dlod(sRadiancePt, float4(uvN, 0, 0)).a;

            float relP = abs(dP - centerD) * invD;
            float relN = abs(dN - centerD) * invD;

            float4 sP = tex2Dlod(s, float4(uvP, 0, 0));
            float4 sN = tex2Dlod(s, float4(uvN, 0, 0));

            float wGIP = weights[i] * exp(-(relP * relP) * sharpGI2);
            float wGIN = weights[i] * exp(-(relN * relN) * sharpGI2);
            giSum  += sP.rgb * wGIP + sN.rgb * wGIN;
            wGISum += wGIP + wGIN;

            float wAOP = weights[i] * exp(-relP * sharpAO);
            float wAON = weights[i] * exp(-relN * sharpAO);
            aoSum  += sP.a * wAOP + sN.a * wAON;
            wAOSum += wAOP + wAON;
        }

        return float4(giSum / max(wGISum, 1e-5), aoSum / max(wAOSum, 1e-5));
    }

    float4 PS_DenoiseH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
#if LUMIA_SSGI_RES_SCALE == 0
        return BilateralDenoise(sTemporal, uv, float2(1.75 / HSGS_W, 0.0));
#else
        return BilateralDenoise(sTemporal, uv, float2(1.0 / HSGS_W, 0.0));
#endif
    }

    float4 PS_DenoiseV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
#if LUMIA_SSGI_RES_SCALE == 0
        return BilateralDenoise(sDenoiseH, uv, float2(0.0, 1.75 / HSGS_H));
#else
        return BilateralDenoise(sDenoiseH, uv, float2(0.0, 1.0 / HSGS_H));
#endif
    }

    // ========================================================================
    //  PASS 7 — JOINT-BILATERAL UPSAMPLE & COMPOSITE
    // ========================================================================
    float4 SampleEffectiveGI(float2 uv)
    {
        if (HSG_Denoise0.z <= 0.01)
            return tex2Dlod(sTemporal, float4(uv, 0, 0));
        return tex2Dlod(sDenoiseV, float4(uv, 0, 0));
    }

    float4 SampleUpsampledGI(float2 uv, float fullDepth)
    {
#if LUMIA_SSGI_RES_SCALE == 0
        return SampleEffectiveGI(uv);
#else
        float2 lowRes  = float2(HSGS_W, HSGS_H);
        float2 invLow  = rcp(lowRes);
        float2 fCoord  = uv * lowRes - 0.5;
        float2 baseIdx = floor(fCoord);
        float2 fracUV  = saturate(fCoord - baseIdx);

        float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invLow;
        float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invLow;
        float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invLow;
        float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invLow;

        float4 c00 = SampleEffectiveGI(uv00);
        float4 c10 = SampleEffectiveGI(uv10);
        float4 c01 = SampleEffectiveGI(uv01);
        float4 c11 = SampleEffectiveGI(uv11);

        float d00 = abs(ReShade::GetLinearizedDepth(uv00) - fullDepth);
        float d10 = abs(ReShade::GetLinearizedDepth(uv10) - fullDepth);
        float d01 = abs(ReShade::GetLinearizedDepth(uv01) - fullDepth);
        float d11 = abs(ReShade::GetLinearizedDepth(uv11) - fullDepth);

        float edgeShp = max(HSG_Denoise0.w, 1.0);
        float invD = rcp(fullDepth + 0.0015);
        float b00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
        float b10 = fracUV.x         * (1.0 - fracUV.y);
        float b01 = (1.0 - fracUV.x) * fracUV.y;
        float b11 = fracUV.x         * fracUV.y;

        float w00 = b00 * exp(-d00 * invD * edgeShp);
        float w10 = b10 * exp(-d10 * invD * edgeShp);
        float w01 = b01 * exp(-d01 * invD * edgeShp);
        float w11 = b11 * exp(-d11 * invD * edgeShp);

        float wSum = w00 + w10 + w01 + w11;
        if (wSum < 1e-4)
        {
            float4 bestC = c00;
            float  bestD = d00;
            if (d10 < bestD) { bestD = d10; bestC = c10; }
            if (d01 < bestD) { bestD = d01; bestC = c01; }
            if (d11 < bestD) { bestC = c11; }
            return bestC;
        }
        return (c00 * w00 + c10 * w10 + c01 * w01 + c11 * w11) / wSum;
#endif
    }

    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb;
        [branch]
        if (HSG_Active != 1)
            return float4(origSRGB, 1.0);

        float fullDepth = ReShade::GetLinearizedDepth(uv);
        int   debugView = HSG_ModesInt.w;
        float splitPos  = saturate(HSG_Ray1.w);

        [branch]
        if (debugView == 5) // Before / After Split Screen
        {
            if (abs(uv.x - splitPos) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < splitPos)
                return float4(origSRGB, 1.0);
        }

        [branch]
        if (debugView == 4) // Normals (G-Buffer Native when active, else Reconstructed)
        {
            float tanHalfFov = tan(radians(clamp(HSG_Ray1.y, 12.0, 120.0)) * 0.5);
            float3 vp = GetViewPos(uv, fullDepth, tanHalfFov);
            float3 n  = GetBestNormal(uv, fullDepth, vp, tanHalfFov);
            return float4(n * 0.5 + 0.5, 1.0);
        }

        [branch]
        if (debugView == 6) // Temporal History Confidence
        {
            float conf = tex2Dlod(sMetaTemp, float4(uv, 0, 0)).b;
            return float4(lerp(float3(0.05, 0.10, 0.25), float3(0.20, 1.0, 0.55), conf), 1.0);
        }

        // Sky / Far-Plane Early-Out: skips bilateral upsample, 4x thin-edge depth taps, and MultiBounceAO
        float fadeEnd = max(HSG_Fade0.z, 0.05);
        if (fullDepth >= fadeEnd || fullDepth >= 0.999)
        {
            [branch] if (debugView == 1) return float4(0.0, 0.0, 0.0, 1.0);
            [branch] if (debugView == 2) return float4(1.0, 1.0, 1.0, 1.0);
            [branch] if (debugView == 3) return float4(LinearToSRGB(float3(0.5, 0.5, 0.5)), 1.0);
            return float4(origSRGB, 1.0);
        }

        float giInt     = max(HSG_GI0.x, 0.0);
        float giSat     = max(HSG_GI0.y, 0.0);
        float aoInt     = max(HSG_GI1.y, 0.0);
        float aoPower   = max(HSG_GI1.z, 0.1);
        float multiAO   = saturate(HSG_GI1.w);
        float hlProtect = saturate(HSG_Fade0.x);

        float4 giSample = SampleUpsampledGI(uv, fullDepth);
        float3 gi = giSample.rgb;
        float  ao = saturate(pow(max(giSample.a, 1e-5), aoPower));
        ao = saturate(1.0 - (1.0 - ao) * aoInt);

        // Protect 1-2px thin geometry (glasses rims, wires, lashes)
        {
            float2 px = ReShade::PixelSize;
            float dL = abs(ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0)) - fullDepth);
            float dR = abs(ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0)) - fullDepth);
            float dU = abs(ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y)) - fullDepth);
            float dD = abs(ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y)) - fullDepth);
            float thinIsolate = max(min(dL, dR), min(dU, dD)) / (fullDepth + 0.0015);
            float thinMask = smoothstep(0.006, 0.025, thinIsolate);
            ao = lerp(ao, 1.0, thinMask * 0.85);
            gi *= (1.0 - thinMask * 0.5);
        }

        float giLum = Luma(gi);
        gi = max(lerp(giLum.xxx, gi, giSat), 0.0) * giInt;

        [branch] if (debugView == 1) return float4(saturate(LinearToSRGB(gi)), 1.0);
        [branch] if (debugView == 2) return float4(ao.xxx, 1.0);
        [branch] if (debugView == 3) return float4(saturate(LinearToSRGB(0.5 * ao + gi)), 1.0);

        float3 lin = SRGBToLinear(origSRGB);
        float sceneLum = Luma(lin);

        float hiMask = smoothstep(0.35, 1.15, sceneLum);
        float effAO  = lerp(ao, 1.0, hiMask * hlProtect);

        float3 chromaTint = lerp(float3(1.0, 1.0, 1.0), saturate(lin / max(sceneLum, 0.015)), smoothstep(0.002, 0.04, sceneLum));
        float  albedoMag  = lerp(0.05, 0.65, smoothstep(0.0, 0.28, sqrt(sceneLum)));
        float3 estAlbedo  = chromaTint * albedoMag;

        // Fase 4: Use native FFXIV G-Buffer unlit albedo (HS_GBUF_RT2) when available and chroma-consistent
        float3 aoAlbedo     = estAlbedo;
        float3 bounceAlbedo = estAlbedo;
        [branch]
        if (HSG_HasGBuffer != 0 && HSG_CamRight.w > 0.5)
        {
            float3 gb0Raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
            if (dot(gb0Raw, gb0Raw) > 1e-4)
            {
                float3 gbAlbedoLin    = saturate(SRGBToLinear(tex2Dlod(sHSGBuf2, float4(uv, 0, 0)).rgb));
                float3 origNormChroma = lin / max(sceneLum, 0.02);
                float3 gbNormChroma   = gbAlbedoLin / max(Luma(gbAlbedoLin), 0.02);
                float  chromaDiff     = length(origNormChroma - gbNormChroma);
                float  gbMatch        = 1.0 - smoothstep(0.35, 0.95, chromaDiff);
                aoAlbedo     = lerp(estAlbedo, gbAlbedoLin, gbMatch);
                bounceAlbedo = lerp(estAlbedo, clamp(gbAlbedoLin * 0.72, 0.04, 0.72), gbMatch);
            }
        }

        float3 aoColor = lerp(effAO.xxx, MultiBounceAO(effAO, aoAlbedo), multiAO);

        float3 shaded    = lin * aoColor;
        float3 bounceAdd = gi * bounceAlbedo * (1.0 - hiMask * hlProtect * 0.75);
        float3 resultLin = shaded + bounceAdd / (1.0 + shaded * 0.65);

        return float4(saturate(LinearToSRGB(resultLin)), 1.0);
    }
}

technique Lumia_SSGI_Studio <
    ui_label = "Lumia SSGI Studio v1.3.3 (Dalamud Bridge)";
    ui_tooltip = "Bridge-driven Live-FOV & Motion-Aware Horizon SSGI + AO controlled by Lumia Studio (/lumia). Zero-cost passthrough when inactive.";
>
{
    pass Prefilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_Prefilter;
        RenderTarget = LumiaSSGIStudio::TexRadiance;
    }
    pass SSGI
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_SSGI;
        RenderTarget = LumiaSSGIStudio::TexGI;
    }
    pass TemporalAccum
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_TemporalAccum;
        RenderTarget0 = LumiaSSGIStudio::TexTemporal;
        RenderTarget1 = LumiaSSGIStudio::TexMetaTemp;
    }
    pass SaveHistory
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_SaveHistory;
        RenderTarget0 = LumiaSSGIStudio::TexHistoryGI;
        RenderTarget1 = LumiaSSGIStudio::TexHistoryMeta;
    }
    pass DenoiseH
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_DenoiseH;
        RenderTarget = LumiaSSGIStudio::TexDenoiseH;
    }
    pass DenoiseV
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_DenoiseV;
        RenderTarget = LumiaSSGIStudio::TexDenoiseV;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaSSGIStudio::PS_Composite;
    }
}
