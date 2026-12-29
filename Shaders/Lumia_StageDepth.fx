// ============================================================================
//  Lumia_StageDepth.fx  (@version v1.3.3)
//  Lumia Studio — Depth-Aware Custom Backdrop, Optical Bokeh & Edge Light Wrap (Channel 7)
//  Controlled live via /lumia (Stage & Framing -> Stage Depth)
//  Pipeline Position: After Lumia_GodRays, BEFORE Lumia_OpticsDOF & ColorStudio
//  so custom backdrops naturally receive real camera DoF & Color Grading!
// ============================================================================

#include "ReShade.fxh"

// Live GPU texture dynamically bound by LumiaStudioBridge.addon64 (Channel 7)
// via ReShade 6 semantic HS_STAGE_TEX — instant 1-click hot-swap without reload!
texture LumiaStageTex : HS_STAGE_TEX;
sampler sLumiaStageTex
{
    Texture   = LumiaStageTex;
    AddressU  = CLAMP;
    AddressV  = CLAMP;
    MagFilter = LINEAR;
    MinFilter = LINEAR;
    MipFilter = LINEAR;
};

// ============================================================================
//  BRIDGE UNIFORMS (Channel 7 — LumiaStageDepth)
// ============================================================================
uniform int    HSD_Active     < hidden = true; > = 0;
uniform float4 HSD_Depth0     < hidden = true; > = float4(0.08, 0.005, 1.0, 0.0);    // depthPlane, feather, opacity, exposure
uniform float4 HSD_Transform0 < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);      // scale, offsetX, offsetY, rotRad
uniform float4 HSD_Color0     < hidden = true; > = float4(0.14, 0.15, 0.17, 0.35);  // solidR, solidG, solidB, gradientStrength
uniform float4 HSD_Color1     < hidden = true; > = float4(1.7778, 0.0, 0.25, 0.0);  // texAspect, blurRadius, vignette, stackShiftMargin
uniform float4 HSD_Wrap0      < hidden = true; > = float4(0.0, 0.35, 0.35, 0.0);    // wrapStrength, wrapRadius, bokehHighlight, showWrapPreview
uniform int4   HSD_ModesInt   < hidden = true; > = int4(0, 0, 0, 0);                // backdropMode, fitMode, blendMode, flags

// ============================================================================
//  HELPERS
// ============================================================================
float StageIGN(float2 p)
{
    return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
}

float3 ApplyStageBlend(float3 baseCol, float3 stageCol, int blendMode)
{
    if (blendMode == 1) // Screen
        return 1.0 - (1.0 - baseCol) * (1.0 - stageCol);
    if (blendMode == 2) // Multiply
        return baseCol * stageCol;
    if (blendMode == 3) // Soft Light
        return (1.0 - 2.0 * stageCol) * baseCol * baseCol + 2.0 * stageCol * baseCol;
    if (blendMode == 4) // Add
        return saturate(baseCol + stageCol);
    return stageCol; // 0 = Normal
}

float ComputeDepthMaskSingle(float2 uv, float depthPlane, float feather, bool invertMask)
{
    float d = ReShade::GetLinearizedDepth(uv);
    float f = max(feather, 0.00015);
    float m = smoothstep(depthPlane - f, depthPlane + f, d);
    return invertMask ? (1.0 - m) : m;
}

float ComputeDepthMask(float2 uv, float depthPlane, float feather, bool invertMask)
{
    float2 px = ReShade::PixelSize;
    float d0 = ReShade::GetLinearizedDepth(uv);
    float d1 = ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0));
    float d2 = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
    float d3 = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
    float d4 = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));

    float f = max(feather, 0.00015);
    float lo = depthPlane - f;
    float hi = depthPlane + f;

    // Anti-aliased 5-tap depth coverage for clean hair & outfit silhouettes
    float m0 = smoothstep(lo, hi, d0);
    float m1 = smoothstep(lo, hi, d1);
    float m2 = smoothstep(lo, hi, d2);
    float m3 = smoothstep(lo, hi, d3);
    float m4 = smoothstep(lo, hi, d4);

    float mask = m0 * 0.44 + (m1 + m2 + m3 + m4) * 0.14;
    return invertMask ? (1.0 - mask) : mask;
}

float2 TransformStageUV(float2 uv, float texAspect, int fitMode, float scale, float2 offset, float rotRad)
{
    float screenAspect = BUFFER_WIDTH * BUFFER_RCP_HEIGHT;
    float safeTexAr = max(texAspect, 0.1);

    // Center UV to [-0.5, +0.5]
    float2 p = uv - 0.5 - offset;

    // Aspect-preserving rotation in isotropic screen space
    float s = sin(rotRad);
    float c = cos(rotRad);
    float2 iso = float2(p.x * screenAspect, p.y);
    float2 rotIso = float2(iso.x * c - iso.y * s, iso.x * s + iso.y * c);

    // Axis-aligned bounding box of the rotated screen inside the texture's isotropic frame
    float hw = 0.5 * screenAspect;
    float hh = 0.5;
    float absC = abs(c);
    float absS = abs(s);
    float reqHalfW = hw * absC + hh * absS;
    float reqHalfH = hw * absS + hh * absC;

    float2 st;
    if (fitMode == 0) // Cover (Fill 100% of screen at any rotation angle without distortion)
    {
        float isoScale = max((2.0 * reqHalfW) / safeTexAr, 2.0 * reqHalfH);
        st = float2(rotIso.x / (safeTexAr * isoScale), rotIso.y / isoScale);
    }
    else if (fitMode == 1) // Contain (Fit entire rotated image inside screen)
    {
        float isoScale = min((2.0 * hw) / max(safeTexAr * absC + absS, 0.001), (2.0 * hh) / max(safeTexAr * absS + absC, 0.001));
        st = float2(rotIso.x / (safeTexAr * isoScale), rotIso.y / isoScale);
    }
    else // 2 = Stretch (Fill rotated bounding box edge-to-edge)
    {
        st = float2(rotIso.x / max(2.0 * reqHalfW, 0.001), rotIso.y / max(2.0 * reqHalfH, 0.001));
    }

    st /= max(scale, 0.05);
    return st + 0.5;
}

float4 SampleStageTextureBokeh(float2 stUV, float texAspect, float blurRadius, float bokehBoost, float2 vposXY)
{
    [branch]
    if (blurRadius <= 0.05)
        return tex2Dlod(sLumiaStageTex, float4(stUV, 0.0, 0.0));

    // Resolution-independent circular Vogel-disc bokeh with per-pixel IGN rotation (eliminates 20-dot ringing)
    float safeAr = max(texAspect, 0.1);
    float radiusV = (blurRadius * 2.2) * (1.0 / 1080.0);
    float2 discScale = float2(radiusV / safeAr, radiusV);

    const int TAP_COUNT = 20;
    const float GOLDEN_ANGLE = 2.39996323;
    float jitterAng = StageIGN(vposXY) * 6.2831853;

    float3 rgbSum = float3(0.0, 0.0, 0.0);
    float  wSum   = 0.0;
    float  aSum   = 0.0;
    float  boost  = saturate(bokehBoost) * 6.0;

    [loop]
    for (int i = 0; i < TAP_COUNT; ++i)
    {
        float fi = (float)i + 0.5;
        float r  = sqrt(fi * (1.0 / (float)TAP_COUNT));
        float th = fi * GOLDEN_ANGLE + jitterAng;
        float2 tapUV = stUV + float2(cos(th), sin(th)) * (r * discScale);

        float tapIn = step(0.0, tapUV.x) * step(tapUV.x, 1.0) * step(0.0, tapUV.y) * step(tapUV.y, 1.0);
        float4 s = tex2Dlod(sLumiaStageTex, float4(saturate(tapUV), 0.0, 0.0));
        float luma = dot(s.rgb, float3(0.2126, 0.7152, 0.0722));
        float hi   = max(luma - 0.52, 0.0);
        float w    = (1.0 + boost * hi * hi) * max(s.a, 0.001) * tapIn;

        rgbSum += s.rgb * w;
        wSum   += w;
        aSum   += s.a * tapIn;
    }

    return float4(rgbSum / max(wSum, 0.0001), aSum * (1.0 / (float)TAP_COUNT));
}

float3 EvaluateStudioCyclorama(float2 uv, float3 baseColor, float gradStrength, float vigStrength)
{
    // Subtle studio overhead spotlight + floor sweep gradient
    float2 centered = (uv - float2(0.5, 0.42)) * float2(1.15, 1.0);
    float rad = length(centered);
    float spot = exp(-rad * rad * 2.6);
    float verticalSweep = lerp(1.08, 0.84, saturate(uv.y));

    float3 col = baseColor * lerp(1.0, verticalSweep * (0.78 + 0.36 * spot), saturate(gradStrength));

    // Optional studio edge vignette
    float2 vPos = (uv - 0.5) * 2.0;
    float vig = 1.0 - saturate(dot(vPos, vPos) * 0.42 * vigStrength);
    return saturate(col * vig);
}

float4 EvaluateStageColor(
    float2 texcoord,
    float2 vposXY,
    int backdropMode,
    int fitMode,
    bool hasGpuTex,
    float blurRadius,
    float bokehBoost,
    float exposure,
    bool isOpticalStack,
    float stackMargin)
{
    float3 stageRgb = float3(0.0, 0.0, 0.0);
    float  stageAlpha = 1.0;

    [branch]
    if (backdropMode == 0 && hasGpuTex)
    {
        float2 stUV = TransformStageUV(
            texcoord,
            HSD_Color1.x,
            fitMode,
            HSD_Transform0.x,
            HSD_Transform0.yz,
            HSD_Transform0.w);

        float safeScale = max(HSD_Transform0.x, 0.05);
        float2 uvStep   = ReShade::PixelSize / safeScale;
        float  edgeAA   = smoothstep(0.0, uvStep.x, stUV.x) * smoothstep(0.0, uvStep.x, 1.0 - stUV.x)
                        * smoothstep(0.0, uvStep.y, stUV.y) * smoothstep(0.0, uvStep.y, 1.0 - stUV.y);

        float padV = (blurRadius > 0.05) ? ((blurRadius * 2.2) * (1.0 / 1080.0)) : 0.0;
        float padU = padV / max(HSD_Color1.x, 0.1);

        // During Optical Stack, clamp screen-border aperture shifts on Cover/Stretch so raw game background never leaks
        bool  stackClamp = isOpticalStack && (fitMode != 1) && (stackMargin > 0.0001);
        float stackPadU  = stackClamp ? (stackMargin * 1.25 / safeScale + uvStep.x * 2.0) : 0.0;
        float stackPadV  = stackClamp ? (stackMargin * 1.25 / safeScale + uvStep.y * 2.0) : 0.0;

        float boundU = max(padU, stackPadU);
        float boundV = max(padV, stackPadV);
        bool nearBounds = (stUV.x >= -boundU && stUV.x <= 1.0 + boundU && stUV.y >= -boundV && stUV.y <= 1.0 + boundV);

        if (nearBounds)
        {
            float2 sampleUV = stackClamp ? saturate(stUV) : stUV;
            float4 sampled  = SampleStageTextureBokeh(sampleUV, HSD_Color1.x, blurRadius, bokehBoost, vposXY);
            float  effA     = (blurRadius > 0.05 || stackClamp) ? sampled.a : (sampled.a * edgeAA);
            if (fitMode == 1)
            {
                float3 barCol = EvaluateStudioCyclorama(texcoord, HSD_Color0.rgb, HSD_Color0.a, HSD_Color1.z);
                stageRgb   = lerp(barCol, sampled.rgb, saturate(effA));
                stageAlpha = 1.0;
            }
            else
            {
                stageRgb   = sampled.rgb;
                stageAlpha = effA;
            }
        }
        else if (fitMode == 1)
        {
            // Contain letterbox bars fall back to solid studio color
            stageRgb = EvaluateStudioCyclorama(texcoord, HSD_Color0.rgb, HSD_Color0.a, HSD_Color1.z);
            stageAlpha = 1.0;
        }
        else
        {
            stageAlpha = 0.0;
        }
    }
    else
    {
        stageRgb = EvaluateStudioCyclorama(texcoord, HSD_Color0.rgb, HSD_Color0.a, HSD_Color1.z);
        stageAlpha = 1.0;
    }

    stageRgb = saturate(stageRgb * exp2(exposure));

    // Optional edge vignette on image backdrop too
    if (backdropMode == 0 && HSD_Color1.z > 0.005)
    {
        float2 vPos = (texcoord - 0.5) * 2.0;
        float vig = 1.0 - saturate(dot(vPos, vPos) * 0.40 * HSD_Color1.z);
        stageRgb *= vig;
    }

    return float4(stageRgb, stageAlpha);
}

float ComputeEdgeWrapCoverage(
    float2 texcoord,
    float depthPlane,
    float feather,
    bool invertMask,
    float wrapRadiusNorm)
{
    float resScale = max(BUFFER_HEIGHT * (1.0 / 1080.0), 0.5);
    float wrapPx   = (2.0 + saturate(wrapRadiusNorm) * 26.0) * resScale;
    float2 stepUV  = ReShade::PixelSize * wrapPx;

    // Fast 8-tap coarse probe to skip interior foreground pixels cheaply
    float probe = 0.0;
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2( stepUV.x,       0.0)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2(-stepUV.x,       0.0)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2(      0.0,  stepUV.y)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2(      0.0, -stepUV.y)), depthPlane, feather, invertMask));

    float2 diagUV = stepUV * 0.45;
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2( diagUV.x,  diagUV.y)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2(-diagUV.x,  diagUV.y)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2( diagUV.x, -diagUV.y)), depthPlane, feather, invertMask));
    probe = max(probe, ComputeDepthMaskSingle(saturate(texcoord + float2(-diagUV.x, -diagUV.y)), depthPlane, feather, invertMask));

    if (probe <= 0.002)
        return 0.0;

    // Smooth 12-tap Gaussian-weighted Vogel-disc depth gather along the silhouette rim
    const int WRAP_TAPS = 12;
    const float GOLDEN_ANGLE = 2.39996323;

    float covSum = 0.0;
    float wSum   = 0.0;

    [loop]
    for (int i = 0; i < WRAP_TAPS; ++i)
    {
        float fi = (float)i + 0.5;
        float r  = sqrt(fi * (1.0 / (float)WRAP_TAPS));
        float th = fi * GOLDEN_ANGLE;
        float2 offset = float2(cos(th), sin(th)) * (r * stepUV);

        float m = ComputeDepthMaskSingle(saturate(texcoord + offset), depthPlane, feather, invertMask);
        float w = exp(-r * r * 2.2);
        covSum += m * w;
        wSum   += w;
    }

    float bgCov = covSum / max(wSum, 0.0001);
    return smoothstep(0.0, 1.0, saturate(bgCov * 1.85));
}

// ============================================================================
//  PIXEL SHADER
// ============================================================================
float4 PS_LumiaStageDepth(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    float4 orig = tex2Dlod(ReShade::BackBuffer, float4(texcoord, 0.0, 0.0));
    int flags = HSD_ModesInt.w;
    bool debugMask = (flags & 2) != 0;

    [branch]
    if (HSD_Active != 1 || (!debugMask && HSD_Depth0.z <= 0.0005))
        return orig;

    float depthPlane = saturate(HSD_Depth0.x);
    float feather    = clamp(HSD_Depth0.y, 0.00015, 0.25);
    float opacity    = saturate(HSD_Depth0.z);
    float exposure   = clamp(HSD_Depth0.w, -3.0, 3.0);

    int backdropMode = HSD_ModesInt.x; // 0 = Image, 1 = Solid Studio Cyclorama
    int fitMode      = HSD_ModesInt.y; // 0 = Cover, 1 = Contain, 2 = Stretch
    int blendMode    = HSD_ModesInt.z; // 0 = Normal, 1 = Screen, 2 = Multiply, 3 = SoftLight, 4 = Add

    bool invertMask     = (flags & 1) != 0;
    bool hasGpuTex      = (flags & 4) != 0;
    bool isOpticalStack = (flags & 8) != 0;
    float stackMargin   = saturate(HSD_Color1.w);

    float wrapStrength    = saturate(HSD_Wrap0.x);
    float wrapRadius      = saturate(HSD_Wrap0.y);
    float bokehBoost      = saturate(HSD_Wrap0.z);
    bool  showWrapPreview = (HSD_Wrap0.w > 0.5);

    float mask = ComputeDepthMask(texcoord, depthPlane, feather, invertMask);

    [branch]
    if (debugMask)
    {
        // High-contrast cutout preview with cyan contour at depth boundary
        float edge = saturate(1.0 - abs(mask - 0.5) * 14.0);
        float3 dbg = lerp(float3(mask, mask, mask), float3(0.15, 0.92, 1.0), edge);
        return float4(dbg, orig.a);
    }

    bool needBackdrop = (mask > 0.0005);
    bool needWrap     = (mask < 0.998) && (wrapStrength > 0.001 || showWrapPreview);

    if (!needBackdrop && !needWrap)
        return orig;

    float3 outRgb = orig.rgb;
    float4 cachedStage = float4(0.0, 0.0, 0.0, 0.0);

    [branch]
    if (needBackdrop)
    {
        cachedStage = EvaluateStageColor(
            texcoord,
            vpos.xy,
            backdropMode,
            fitMode,
            hasGpuTex,
            HSD_Color1.y,
            bokehBoost,
            exposure,
            isOpticalStack,
            stackMargin);

        float3 blended = ApplyStageBlend(orig.rgb, cachedStage.rgb, blendMode);
        float finalW = saturate(mask * opacity * cachedStage.a);
        outRgb = lerp(orig.rgb, blended, finalW);
    }

    [branch]
    if (needWrap)
    {
        float wrapCov = ComputeEdgeWrapCoverage(texcoord, depthPlane, feather, invertMask, wrapRadius);
        float edgeMask = wrapCov * (1.0 - mask);
        if (edgeMask > 0.001)
        {
            [branch]
            if (showWrapPreview)
            {
                float3 rimTint = float3(1.0, 0.72, 0.24);
                outRgb = lerp(outRgb, rimTint, saturate(edgeMask * 0.85));
            }
            else if (wrapStrength > 0.001)
            {
                // Reuse already-blurred backdrop when blurRadius >= wrapBlur to avoid double 20-tap bokeh on silhouettes
                float wrapBlur = max(HSD_Color1.y, 2.5 + wrapRadius * 5.5);
                float4 wrapStage = (needBackdrop && HSD_Color1.y >= wrapBlur)
                    ? cachedStage
                    : EvaluateStageColor(
                        texcoord,
                        vpos.xy,
                        backdropMode,
                        fitMode,
                        hasGpuTex,
                        wrapBlur,
                        bokehBoost * 0.5,
                        exposure,
                        isOpticalStack,
                        stackMargin);

                float wrapLuma = dot(wrapStage.rgb, float3(0.2126, 0.7152, 0.0722));
                float lumaGain = lerp(0.45, 1.35, saturate(wrapLuma * 1.35));
                float wAmt = saturate(edgeMask * wrapStrength * opacity * wrapStage.a * lumaGain);

                // Screen-additive hybrid: rich colored rim on dark hair without clipping bright skin
                outRgb = saturate(outRgb + wrapStage.rgb * wAmt * (1.0 - outRgb * 0.72));
            }
        }
    }

    return float4(outRgb, orig.a);
}

technique Lumia_StageDepth
<
    ui_label = "Lumia Stage Depth (v1.3.3)";
    ui_tooltip = "Depth-aware custom studio backdrop with optical Vogel-disc bokeh & edge light wrap driven live by Lumia Studio (/lumia).";
>
{
    pass
    {
        VertexShader = PostProcessVS;
        PixelShader  = PS_LumiaStageDepth;
    }
}
