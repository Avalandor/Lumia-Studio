// ============================================================================
//  Lumia_ColorStudio.fx  (v1.3.8)
//  @version 1.3.8
//  Pure Plugin-Driven Universal Camera ISP, Solaris-Class HDR Bloom,
//  Spectral Chromatic Aberration & 32-Bit Color Grading Engine for FFXIV
//  100% Controlled by Lumia Studio Dalamud Plugin (/lumia)
//  via LumiaStudioBridge.addon64 (Channel 2: LumiaColorIPC_v3)
//
//  Architecture (100% Data-Driven — Zero External Textures, Zero UI Sliders):
//    - Stage 1: Universal Camera ISP Engine (3x3 Linear Sensor Matrix, 6-Band
//               Sensor Color Calibration + Helmholtz-Kohlrausch Subtractive
//               Color Density, C1-Smooth Knee Roll-Off & Highlight Desat,
//               Shadow/Highlight Tint, Monochrome B&W Channel Mixer, 8-Tap
//               Circular Micro-Contrast, 12-Tap Dual-Ring Halation, Linear Cos^4
//               Optical Vignette). Adding new camera brands requires ZERO shader edits!
//    - Stage 2: Primary Grading (Bradford LMS White Balance, Linear EV Exposure,
//               DaVinci Pivot Contrast, Highlights/Shadows/Whites/Blacks)
//    - Stage 3: 3-Way Color Wheels (Lift / Gamma / Gain)
//    - Stage 4: Local Contrast & Secondary Color (Half-Res Bilateral Edge-Aware
//               Clarity in Oklab L, Skin-Safe Oklab Vibrance/Sat, 6-Band User HSL)
//    - Stage 5: Freehand Spline Tone & RGB Curves (65-Step CPU-Baked PCHIP LUT
//               with Normal RGB / sRGB Luminosity / Oklab Perceptual L Blend)
//    - Stage 6: Filmic Tonemap (AgX, ACES, Neutral, Soft Print), Photoshop
//               Soft Light Pop, 1x Triangular IGN Dithering, Split-Screen & Clipping
//
//  Recommended ReShade Pipeline Placement:
//    FFKeepUI -> SSGI/GTAO -> StudioLight -> Fog/GodRays -> CinematicDOF_Pro
//    -> SoftGlow/HDRBloom -> [Lumia_ColorStudio] -> Lumia_AA
//    -> Lumia_FinishingSuite (CAS + CA + Grain) -> FFRestoreUI
// ============================================================================

#include "ReShade.fxh"

#define HCS_HALF_W       (BUFFER_WIDTH  / 2)
#define HCS_HALF_H       (BUFFER_HEIGHT / 2)
#define HCS_ASPECT       (float(BUFFER_WIDTH) * BUFFER_RCP_HEIGHT)
#define HCS_B0_W         ((BUFFER_WIDTH  + 1) / 2)
#define HCS_B0_H         ((BUFFER_HEIGHT + 1) / 2)
#define HCS_B1_W         ((BUFFER_WIDTH  + 3) / 4)
#define HCS_B1_H         ((BUFFER_HEIGHT + 3) / 4)
#define HCS_B2_W         ((BUFFER_WIDTH  + 7) / 8)
#define HCS_B2_H         ((BUFFER_HEIGHT + 7) / 8)
#define HCS_B3_W         ((BUFFER_WIDTH  + 15) / 16)
#define HCS_B3_H         ((BUFFER_HEIGHT + 15) / 16)
#define HCS_B4_W         ((BUFFER_WIDTH  + 31) / 32)
#define HCS_B4_H         ((BUFFER_HEIGHT + 31) / 32)
#define HCS_B5_W         ((BUFFER_WIDTH  + 63) / 64)
#define HCS_B5_H         ((BUFFER_HEIGHT + 63) / 64)
#define HCS_CALIB_BANDS  6
#define HCS_CURVE_STEPS  65

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (100% Driven by LumiaStudioBridge v1.3.0+)
// ============================================================================
uniform int    HCB_Active         < hidden = true; > = 0; // 0 = Disabled/Passthrough, 1 = Active Grading
uniform float  HCB_MasterStrength < hidden = true; > = 1.0;
uniform int4   HCB_ModesInt       < hidden = true; > = int4(0, 0, 2, 2);             // splitMode, showClipping, curveMode, masterBlendMode
uniform float4 HCB_DiagFloat      < hidden = true; > = float4(0.5, 0.005, 0.005, 1.0); // splitPos, clipShadow, clipHighlight, enableDither

// Stage 1 — Data-Driven Universal Camera ISP
uniform float4 HCB_CamMat0        < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);   // r0, r1, r2, profileStrength
uniform float4 HCB_CamMat1        < hidden = true; > = float4(0.0, 1.0, 0.0, 0.5);   // g0, g1, g2, skinProtect
uniform float4 HCB_CamMat2        < hidden = true; > = float4(0.0, 0.0, 1.0, 0.0);   // b0, b1, b2, colorDensity
uniform float4 HCB_CamTone        < hidden = true; > = float4(0.65, 0.0, 0.0, 0.0);  // kneeStart, rollOffStrength, highlightDesat, shadowToe
uniform float4 HCB_CamBW          < hidden = true; > = float4(0.0, 0.25, 0.62, 0.13);// bwStrength, bwMixR, bwMixG, bwMixB
uniform float4 HCB_CamOptics      < hidden = true; > = float4(0.0, 0.0, 0.85, 0.0);  // microContrast, vigStrength, vigRadius, halationStrength
uniform float4 HCB_CamHal0        < hidden = true; > = float4(0.75, 1.0, 1.0, 0.36); // halThresh, halRadius, halTintR, halTintG
uniform float4 HCB_CamHal1        < hidden = true; > = float4(0.0, 0.0, 0.0, 0.11);  // shadowTintRGB, halTintB
uniform float4 HCB_CamTint        < hidden = true; > = float4(0.0, 0.0, 0.0, 1.0);   // highlightTintRGB, camSatScale
uniform float4 HCB_CamCalib[HCS_CALIB_BANDS] < hidden = true; >;                     // (hueShift, satScale, density/luma, 0)

// Stage 2 — Primary Grading & Clarity
uniform float4 HCB_Prim0          < hidden = true; > = float4(0.0, 0.0, 0.0, 0.0);   // temp, tint, exposure, contrast
uniform float4 HCB_Prim1          < hidden = true; > = float4(0.435, 0.0, 0.0, 0.0); // pivot, highlights, shadows, whites
uniform float4 HCB_Prim2          < hidden = true; > = float4(0.0, 0.0, 1.75, 0.65); // blacks, clarity, clarityRadius, clarityEdgeProtect

// Stage 3 & 4 — 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
uniform float4 HCB_WheelLift      < hidden = true; > = float4(0.5, 0.5, 0.5, 0.35);  // liftRGB, wheelsStrength
uniform float4 HCB_WheelGamma     < hidden = true; > = float4(0.5, 0.5, 0.5, 0.0);   // gammaRGB, vibrance
uniform float4 HCB_WheelGain      < hidden = true; > = float4(0.5, 0.5, 0.5, 0.0);   // gainRGB, saturation
uniform int4   HCB_FinishInt      < hidden = true; > = int4(0, 0, 0, 0);             // enableUserHSL, tonemapMode, aaMode (0=Off,1=Crisp,2=Ultra), aaDebugEdges
uniform float4 HCB_Finish0        < hidden = true; > = float4(1.0, 0.0, 0.85, 0.25); // tonemapBlend, softLightOpacity, aaStrength, aaSharpness
uniform float4 HCB_Finish1        < hidden = true; > = float4(0.0, 0.0, 1.0, 0.06);  // slShadowProt, slHighlightProt, slChromaCtrl, aaThreshold
uniform float4 HCB_UserHSL[HCS_CALIB_BANDS] < hidden = true; >;                      // (hue, sat, lum, 0)

// Stage 5 — Baked 65-Step Spline Curve LUT (R, G, B, Master)
uniform float4 HCB_CurveLUT[HCS_CURVE_STEPS] < hidden = true; >;

// Engine v2.0 Phase 4 — Native Pre-Tonemap Linear HDR Scene (bound by Bridge v1.6.6+)
uniform int    HCB_HasHdrScene  < hidden = true; > = 0; // 1 when HS_HDR_SCENE is live
uniform int    HCB_HdrInspector < hidden = true; > = 0; // 0=Off, 1=HDR Heatmap (>1.0), 2=Raw Linear HDR Preview

// Engine v2.0 Phase 3A — Native G-Buffer Portrait & Skin Retouching (Frequency Separation)
uniform int    HCB_HasGBuffer   < hidden = true; > = 0; // 1 when HS_GBUF_RT1/RT2 are live
uniform float4 HCB_Skin0        < hidden = true; > = float4(0.0, 0.55, 0.0, 0.0); // smooth, texturePreserve, warmth, antiShine
uniform int    HCB_SkinDebug    < hidden = true; > = 0; // 1 = Live Skin Mask Overlay

// Object / Subject Depth Masking
uniform float4 HCB_Mask0        < hidden = true; > = float4(0.0, 3.0, 1.2, 0.35);  // mode (0=Off,1=Subject,2=Background), depthM, zoneM, featherM
uniform float4 HCB_Mask1        < hidden = true; > = float4(0.0, 0.0, 0.0, 120.0); // bgSat (-1=B&W..0.5), bgExpEV (-3..1.5), showOverlay, farM

// Solaris-Class 6-Mip HDR Bloom, Optical Convolution PSF & Spectral Chromatic Aberration
uniform float4 HCB_Bloom0       < hidden = true; > = float4(0.0, 0.35, 0.0, 1.0);  // intensity, threshold, exposure, radius
uniform float4 HCB_Bloom1       < hidden = true; > = float4(1.15, 0.65, 0.0, 0.0); // saturation, softKnee, blendMode (0=FilmicHDR,1=DreamyScreen,2=OpticalPSF,3=VelvetPSF), showBloomOnly
uniform float4 HCB_Bloom2       < hidden = true; > = float4(1.0, 1.0, 1.0, 1.0);   // tintR, tintG, tintB, hdrBoost
uniform float4 HCB_Bloom3       < hidden = true; > = float4(0.55, 0.0, 0.0, 0.25); // convCore (0..1), starStrength (0..1), starBlades (0=6,1=8,2=4,3=12), chromaDispersion (0..1)
uniform float4 HCB_CA0          < hidden = true; > = float4(0.0, 0.0, 0.35, 1.0);  // strength (-1..1), mode (0=RadialPrism,1=Anamorphic,2=ClassicRGB), edgeFalloff, fringeSat
uniform float4 HCB_Grain0       < hidden = true; > = float4(0.0, 1.35, 0.30, 0.65); // amount, size (0.5..3), colorChroma (0..1), highlightProtect (+10 if 24fps animated)
uniform float4 HCB_OptFinish0   < hidden = true; > = float4(0.0, 1.0, 0.0, 1.0);    // proMistStrength, proMistSpread, streakStrength, streakLength
uniform float4 HCB_OptFinish1   < hidden = true; > = float4(0.78, 0.38, 0.70, 1.0); // streakThreshold, streakTintR, streakTintG, streakTintB
uniform float4 HCB_Leak0        < hidden = true; > = float4(0.0, 0.0, 0.0, 0.55);   // intensity, style (0=Off,1=Edge,2=Corner,3=Prism), angleDeg, spread
uniform float4 HCB_BaseLut      < hidden = true; > = float4(0.0, 0.0, 0.0, 0.0);    // (hasGpuLut, strength, 0, 0)
uniform float  HCB_Timer        < source = "timer"; >;

namespace LumiaColorStudio
{
    // ========================================================================
    //  TEXTURES & SAMPLERS (Clarity + 6-Mip Solaris HDR Bloom + Lens Finish)
    // ========================================================================
    texture TexClarityH { Width = HCS_HALF_W; Height = HCS_HALF_H; Format = RG16F; };
    texture TexClarityV { Width = HCS_HALF_W; Height = HCS_HALF_H; Format = R16F;  };

    sampler sClarityH { Texture = TexClarityH; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sClarityV { Texture = TexClarityV; AddressU = CLAMP; AddressV = CLAMP; };

    // 6-Level RGBA16F Bloom Pyramid (1/2 -> 1/64; in-place hardware-blended upsample saves 50% Bloom VRAM)
    texture TexBloomM0 { Width = HCS_B0_W; Height = HCS_B0_H; Format = RGBA16F; };
    texture TexBloomM1 { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexBloomM2 { Width = HCS_B2_W; Height = HCS_B2_H; Format = RGBA16F; };
    texture TexBloomM3 { Width = HCS_B3_W; Height = HCS_B3_H; Format = RGBA16F; };
    texture TexBloomM4 { Width = HCS_B4_W; Height = HCS_B4_H; Format = RGBA16F; };
    texture TexBloomM5 { Width = HCS_B5_W; Height = HCS_B5_H; Format = RGBA16F; };

    sampler sBloomM0 { Texture = TexBloomM0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM1 { Texture = TexBloomM1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM2 { Texture = TexBloomM2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM3 { Texture = TexBloomM3; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM4 { Texture = TexBloomM4; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM5 { Texture = TexBloomM5; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    // Post-Grading 16-bit Intermediate Buffer for Edge-Aware AA, Spectral CA & Split/Dither Finishing
    texture TexGraded { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    sampler sGraded   { Texture = TexGraded; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    // Quarter-Res (1/4) Optical Finish Buffers: 2-Pass Separable Black Pro-Mist & 2-Pass Hierarchical Anamorphic Streak
    texture TexProMistH { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexProMistV { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexStreakA  { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexStreakB  { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };

    sampler sProMistH { Texture = TexProMistH; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sProMistV { Texture = TexProMistV; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sStreakA  { Texture = TexStreakA;  AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sStreakB  { Texture = TexStreakB;  AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    texture TexHSHdrScene : HS_HDR_SCENE;
    sampler sHSHdrScene
    {
        Texture = TexHSHdrScene;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    // Native Base 3D LUT (1024x32 = 32^3 strip, dynamically bound via Bridge HS_COLORLAB_LUT; 0 KB VRAM when off)
    texture TexHSColorLabLut : HS_COLORLAB_LUT;
    sampler sHSColorLabLut
    {
        Texture = TexHSColorLabLut;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    texture TexHSGBuf1 : HS_GBUF_RT1;
    texture TexHSGBuf2 : HS_GBUF_RT2;
    sampler sHSGBuf1
    {
        Texture = TexHSGBuf1;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };
    sampler sHSGBuf2
    {
        Texture = TexHSGBuf2;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    float3 SampleSafeHdrScene(float2 uv)
    {
        float3 h = tex2Dlod(sHSHdrScene, float4(uv, 0.0, 0.0)).rgb;
        return (any(isnan(h)) || any(isinf(h))) ? float3(0.0, 0.0, 0.0) : clamp(h, 0.0, 24.0);
    }

    // ========================================================================
    //  COLOR SPACE HELPERS (IEC Linear sRGB, Oklab, HSV)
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

    float SafeCbrt(float x)
    {
        return (abs(x) > 1e-12) ? (sign(x) * pow(abs(x), 1.0 / 3.0)) : 0.0;
    }

    float3 LinearSRGBToOklab(float3 c)
    {
        c = max(c, 0.0);
        float l = 0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b;
        float m = 0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b;
        float s = 0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b;

        float l_ = SafeCbrt(l);
        float m_ = SafeCbrt(m);
        float s_ = SafeCbrt(s);

        return float3(
            0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
            1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
            0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_
        );
    }

    float3 OklabToLinearSRGB(float3 lab)
    {
        float l_ = lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z;
        float m_ = lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z;
        float s_ = lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z;

        float l = l_ * l_ * l_;
        float m = m_ * m_ * m_;
        float s = s_ * s_ * s_;

        return float3(
             4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s
        );
    }

    float3 SoftClampLinearGamut(float3 linCol)
    {
        float y = saturate(Luma(linCol));
        float minC = min(min(linCol.r, linCol.g), linCol.b);
        float maxC = max(max(linCol.r, linCol.g), linCol.b);

        if (minC < 0.0)
            linCol = y + ((linCol - y) * y) / max(y - minC, 1e-5);
        if (maxC > 1.0)
            linCol = y + ((linCol - y) * (1.0 - y)) / max(maxC - y, 1e-5);

        return max(linCol, 0.0);
    }

    float GetPerceptualL(float3 srgb)
    {
        return pow(max(Luma(SRGBToLinear(srgb)), 1e-6), 1.0 / 3.0);
    }

    float3 RGBToHSV(float3 c)
    {
        float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
        float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
        float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
        float d = q.x - min(q.w, q.y);
        float e = 1.0e-5;
        return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
    }

    float3 HSVToRGB(float3 c)
    {
        float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
        float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
        return c.z * lerp(K.xxx, saturate(p - K.xxx), c.y);
    }

    float HueBandWeight(float h, float center)
    {
        float d = abs(h - center);
        d = min(d, 1.0 - d);
        return smoothstep(1.0 / 6.0, 0.0, d);
    }

    // 65-step uniform spline curve lookup with exact linear interpolation
    float4 SampleCurve65(float x)
    {
        float f = saturate(x) * 64.0;
        int i0 = clamp(int(floor(f)), 0, 63);
        float fracT = f - float(i0);
        return lerp(HCB_CurveLUT[i0], HCB_CurveLUT[i0 + 1], fracT);
    }

    float GetResolutionScale()
    {
        return clamp(float(BUFFER_HEIGHT) / 1080.0, 1.0, 4.0);
    }

    float IGN(float2 p)
    {
        return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
    }

    // Triangular Interleaved Gradient Noise (IGN) for 8-bit anti-banding
    float3 ApplyTriangularDither(float3 color, float2 vposXY)
    {
        float n1 = IGN(vposXY);
        float n2 = IGN(vposXY + float2(17.0, 59.0));
        float tri = (n1 + n2 - 1.0) / 255.0;
        return saturate(color + tri);
    }

    // ========================================================================
    //  STAGE 1 HELPERS — OPTICAL LENS & UNIVERSAL CAMERA ISP
    // ========================================================================
    // 8-Tap Circular Micro-Contrast (XCD / Summilux 3D Pop / G-Master Clarity)
    // Computes center/blur contrast strictly from pre-bloom origLin so Solaris Bloom never triggers contrast halos.
    float3 ApplyLensMicroContrast(float2 uv, float3 linColor, float3 origLin, float strength)
    {
        if (strength <= 0.001)
            return linColor;

        float2 px = ReShade::PixelSize * 1.55 * GetResolutionScale();
        float2 dpx = px * 0.70710678;

        float3 blur = (
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( dpx.x,  dpx.y), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-dpx.x,  dpx.y), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( dpx.x, -dpx.y), 0.0, 0.0)).rgb) +
            SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-dpx.x, -dpx.y), 0.0, 0.0)).rgb)
        ) * 0.125;

        float lumC = Luma(origLin);
        float lumB = Luma(blur);
        float detail = clamp((lumC - lumB) / max(lumC + 0.10, 0.10), -0.22, 0.22);
        return max(linColor * (1.0 + detail * strength * 0.85), 0.0);
    }

    // 12-Tap Dual-Ring Golden-Angle Optical Halation (Sony Cinema / Analog Film)
    float3 SampleOpticalHalation(float2 uv, float2 vposXY, float threshold, float radius, float3 tint)
    {
        static const float2 dirs[12] = {
            float2( 1.0000,  0.0000), float2(-0.7374,  0.6755),
            float2( 0.0875, -0.9962), float2( 0.6088,  0.7934),
            float2(-0.9848, -0.1736), float2( 0.8387, -0.5446),
            float2(-0.2588,  0.9659), float2(-0.4540, -0.8910),
            float2( 0.9336,  0.3584), float2(-0.9135,  0.4067),
            float2( 0.4226, -0.9063), float2( 0.2756,  0.9613)
        };

        float2 px = ReShade::PixelSize * GetResolutionScale();
        float  ang = IGN(vposXY) * 6.2831853;
        float  sa = sin(ang);
        float  ca = cos(ang);
        float3 accum = float3(0.0, 0.0, 0.0);
        float wSum = 0.0;

        [unroll]
        for (int i = 0; i < 12; i++)
        {
            float ringDist = (i < 6) ? (3.5 * radius) : (8.5 * radius);
            float w = (i < 6) ? 1.35 : 0.65;
            float2 dRot = float2(dirs[i].x * ca - dirs[i].y * sa, dirs[i].x * sa + dirs[i].y * ca);
            float2 sUV = saturate(uv + dRot * px * ringDist);
            float3 sLin = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(sUV, 0.0, 0.0)).rgb);
            if (HCB_HasHdrScene != 0)
            {
                float3 hRaw = SampleSafeHdrScene(sUV);
                float3 hExc = min(max(hRaw - 1.0, 0.0), 8.0);
                float  sPk  = max(sLin.r, max(sLin.g, sLin.b));
                sLin += hExc * smoothstep(0.35, 0.80, sPk);
            }
            float sLum = Luma(sLin);
            float mask = smoothstep(threshold, min(threshold + 0.25, 1.05), sLum);
            accum += sLin * mask * w;
            wSum += w;
        }

        return (accum / max(wSum, 1e-4)) * tint;
    }

    // Universal Camera ISP Core (Matrix + Color Density + Per-Hue Calibration + Knee + B&W)
    float3 ApplyCameraISP(float3 linCol)
    {
        float profileStr = saturate(HCB_CamMat0.w);
        [branch]
        if (profileStr <= 0.001)
            return linCol;

        float3 c = linCol;

        // 1. 3x3 Linear Sensor Color Matrix
        float3x3 sensorMat = float3x3(
            HCB_CamMat0.x, HCB_CamMat0.y, HCB_CamMat0.z,
            HCB_CamMat1.x, HCB_CamMat1.y, HCB_CamMat1.z,
            HCB_CamMat2.x, HCB_CamMat2.y, HCB_CamMat2.z
        );
        c = max(mul(sensorMat, c), 0.0);

        // 2. Helmholtz-Kohlrausch Subtractive Color Density (Medium Format / Color Chrome)
        float density = HCB_CamMat2.w;
        float skinProt = saturate(HCB_CamMat1.w);
        [branch]
        if (density > 0.001)
        {
            float maxC = max(c.r, max(c.g, c.b));
            float minC = min(c.r, min(c.g, c.b));
            float sat = (maxC - minC) / (maxC + 1e-4);

            float blueDom  = saturate((c.b - max(c.r, c.g * 0.78)) * 2.5);
            float greenDom = saturate((c.g - max(c.r, c.b)) * 2.0);
            float skinMask = saturate((c.r - c.g) * 4.0) * saturate((c.g - c.b) * 4.0) * skinProt;

            float skyWeight   = blueDom * sat * (1.0 - skinMask);
            float depthWeight = saturate(blueDom * 0.95 + greenDom * 0.65) * sat * (1.0 - skinMask);

            c *= (1.0 - depthWeight * density * 0.48);
            c.g *= (1.0 - skyWeight * density * 0.22);
            c = max(c, 0.0);
        }

        // 3. Per-Hue Sensor Calibration (6 bands: R/Skin, Y, G/Foliage, C, B/Sky, M)
        // Only run HSV conversion if any band has non-zero calibration or saturation offset
        float camSatScale = HCB_CamTint.w;
        bool hasCalib = (abs(camSatScale - 1.0) > 1e-3);
        [unroll]
        for (int k = 0; k < HCS_CALIB_BANDS; k++)
        {
            if (dot(abs(HCB_CamCalib[k].xyz), float3(1.0, 1.0, 1.0)) > 1e-3)
                hasCalib = true;
        }

        [branch]
        if (hasCalib)
        {
            float3 srgbC = LinearToSRGB(c);
            float3 hsv = RGBToHSV(srgbC);
            float h = hsv.x;

            float wR = HueBandWeight(h, 0.0 / 6.0);
            float wY = HueBandWeight(h, 1.0 / 6.0);
            float wG = HueBandWeight(h, 2.0 / 6.0);
            float wC = HueBandWeight(h, 3.0 / 6.0);
            float wB = HueBandWeight(h, 4.0 / 6.0);
            float wM = HueBandWeight(h, 5.0 / 6.0);

            float3 delta = wR * HCB_CamCalib[0].xyz + wY * HCB_CamCalib[1].xyz +
                           wG * HCB_CamCalib[2].xyz + wC * HCB_CamCalib[3].xyz +
                           wB * HCB_CamCalib[4].xyz + wM * HCB_CamCalib[5].xyz;

            float chromaMask = smoothstep(0.03, 0.16, hsv.y);
            hsv.x = frac(hsv.x + delta.x * 0.12 * chromaMask + 1.0);
            hsv.y = saturate(hsv.y * max(1.0 + delta.y * chromaMask, 0.0) * max(camSatScale, 0.0));
            hsv.z = saturate(hsv.z * exp2(delta.z * 0.45 * chromaMask));

            c = SRGBToLinear(HSVToRGB(hsv));
        }

        // 4. Luma-Weighted Skin Tone Refinement (when skinProtect > 0.5, gentle peach warmth like Sony/Canon)
        [branch]
        if (skinProt > 0.501)
        {
            float lumaLin = Luma(c);
            float maxC = max(c.r, max(c.g, c.b));
            float minC = min(c.r, min(c.g, c.b));
            float satLin = (maxC - minC) / (maxC + 1e-4);

            float rgDiff = saturate((c.r - c.g) * 4.0);
            float gbDiff = saturate((c.g - c.b) * 4.0);
            float lMask  = smoothstep(0.02, 0.15, lumaLin) * (1.0 - smoothstep(0.45, 0.85, lumaLin));
            float sMask  = smoothstep(0.10, 0.25, satLin)  * (1.0 - smoothstep(0.65, 0.90, satLin));
            float skinW  = rgDiff * gbDiff * lMask * sMask * saturate((skinProt - 0.5) * 2.0);

            float3 skinTarget = float3(c.r * 1.03, lerp(c.g, c.r * 0.72, 0.18), c.b * 0.92);
            c = lerp(c, skinTarget, skinW);
        }

        // 5. Sensor Shadow/Highlight Split Tint (Leica Classic/Brass/Eternal & Cinema profiles)
        float3 shTint = HCB_CamHal1.xyz;
        float3 hiTint = HCB_CamTint.xyz;
        [branch]
        if (dot(abs(shTint), float3(1.0, 1.0, 1.0)) > 1e-4 || dot(abs(hiTint), float3(1.0, 1.0, 1.0)) > 1e-4)
        {
            float y = saturate(Luma(c));
            float shM = pow(max(1.0 - y, 1e-6), 2.2);
            float hiM = pow(max(y, 1e-6), 1.6);
            c = max(c + shTint * shM * 0.35 + hiTint * hiM * 0.35, 0.0);
        }

        // 6. Sensor C1-Smooth Knee Highlight Roll-Off, Highlight Desat & Shadow Toe
        float kneeStart   = clamp(HCB_CamTone.x, 0.25, 0.95);
        float rollOff     = max(HCB_CamTone.y, 0.0);
        float hiDesat     = saturate(HCB_CamTone.z);
        float shadowToe   = HCB_CamTone.w;

        [branch]
        if (abs(shadowToe) > 1e-4)
        {
            float y = saturate(Luma(c));
            float tToe = 1.0 - y;
            float toeM = tToe * tToe * tToe;
            c = max(c + shadowToe * toeM * 0.12, 0.0);
        }

        [branch]
        if (rollOff > 0.001)
        {
            float lum = Luma(c);
            if (lum > kneeStart)
            {
                float over = lum - kneeStart;
                float headroom = max(1.0 - kneeStart, 0.05);
                // C1-smooth hyperbolic shoulder compression
                float k = 1.0 + rollOff * 2.2;
                float compOver = (over * headroom * k) / (headroom * k + over * (k - 1.0));
                float newLum = kneeStart + compOver;
                c *= (newLum / max(lum, 1e-6));
                lum = newLum;
            }
            if (hiDesat > 0.001)
            {
                float hiM = smoothstep(kneeStart * 0.75, 1.0, lum);
                c = lerp(c, lum.xxx, hiM * hiDesat);
            }
        }

        // 7. Monochrome B&W Channel Mixer (Leica Monochrom / Fujifilm Acros / Nikon Mono)
        float bwStr = saturate(HCB_CamBW.x);
        [branch]
        if (bwStr > 0.001)
        {
            float3 bwW = HCB_CamBW.yzw;
            float wNorm = max(bwW.r + bwW.g + bwW.b, 1e-4);
            float mono = max(dot(c, bwW / wNorm), 0.0);
            c = lerp(c, mono.xxx, bwStr);
        }

        return max(lerp(linCol, c, profileStr), 0.0);
    }

    // ========================================================================
    //  STAGE 2 — BRADFORD LMS WHITE BALANCE
    // ========================================================================
    float3 ApplyWhiteBalance(float3 lin, float temp, float tint)
    {
        if (abs(temp) < 1e-4 && abs(tint) < 1e-4)
            return lin;

        float3x3 RGB2LMS = float3x3(
            0.3904725, 0.54990437, 0.00890159,
            0.07092586, 0.96310739, 0.00135809,
            0.02314268, 0.12801221, 0.93605194
        );
        float3x3 LMS2RGB = float3x3(
             2.85831110, -1.62870796, -0.02481869,
            -0.21043477,  1.15841493,  0.00032046,
            -0.04188950, -0.11815433,  1.06888657
        );

        float3 lms = mul(RGB2LMS, lin);
        float t = temp * 0.28;
        float g = tint * 0.25;

        float3 scale = float3(
            exp2( t + g * 0.5),
            exp2(-g),
            exp2(-t + g * 0.5)
        );
        lms *= scale;
        return max(mul(LMS2RGB, lms), 0.0);
    }

    // ========================================================================
    //  STAGE 6 — FILMIC TONEMAPPERS & PHOTOSHOP SOFT LIGHT POP
    // ========================================================================
    float3 TonemapAgX(float3 val)
    {
        const float3x3 agx_mat = float3x3(
            0.842479062253094, 0.0423282422610123, 0.0423756549057051,
            0.0784335999999992, 0.878468636469772, 0.0784336,
            0.0792237451477643, 0.0791661274605434, 0.879142973793104
        );
        const float3x3 agx_mat_inv = float3x3(
             1.19687900512017,  -0.0528968517574562, -0.0529716355144438,
            -0.0980208811401368, 1.15190312990417,   -0.0980434501171241,
            -0.0990297440797205,-0.0989611768448433,  1.15107367264116
        );

        val = max(val, 1e-6);
        val = mul(val, agx_mat);

        const float minEv = -12.47393;
        const float maxEv =   4.026069;
        val = clamp(log2(max(val, 1e-6)), minEv, maxEv);
        val = (val - minEv) / (maxEv - minEv);

        float3 x2 = val * val;
        float3 x4 = x2 * x2;
        val = + 15.5     * x4 * x2
              - 40.14    * x4 * val
              + 31.96    * x4
              - 6.868    * x2 * val
              + 0.4298   * x2
              + 0.1191   * val
              - 0.00232;

        val = mul(val, agx_mat_inv);
        return pow(max(saturate(val), 1e-6), 2.2);
    }

    float3 TonemapACES(float3 x)
    {
        x *= 0.6;
        return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
    }

    float3 TonemapNeutral(float3 color)
    {
        float startCompression = 0.76;
        float desaturation = 0.15;

        float x = min(color.r, min(color.g, color.b));
        float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
        color -= offset;

        float peak = max(color.r, max(color.g, color.b));
        if (peak < startCompression)
            return max(color, 0.0);

        float d = 1.0 - startCompression;
        float newPeak = 1.0 - d * d / (peak + d - startCompression);
        color *= newPeak / peak;

        float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
        return lerp(color, newPeak.xxx, g);
    }

    float3 TonemapSoftPrint(float3 x)
    {
        x = max(x, 0.0);
        float3 toe = x + 0.012 * exp(-x * 8.0);
        return toe / (toe + 0.65) * 1.62;
    }

    float3 ApplyPhotoshopSoftLight(float3 srgbCol, float opacity, float shProt, float hiProt, float chromaCtrl)
    {
        if (opacity <= 0.001)
            return srgbCol;

        float3 b = saturate(srgbCol);
        float3 lo = 2.0 * b * b + b * b * (1.0 - 2.0 * b);
        float3 hi = 2.0 * b * (1.0 - b) + sqrt(max(b, 1e-6)) * (2.0 * b - 1.0);
        float3 softRGB = saturate(lerp(lo, hi, step(0.5, b)));

        float3 blended = softRGB;
        if (chromaCtrl < 0.999)
        {
            float lOrig = max(Luma(b), 1e-4);
            float lSoft = Luma(softRGB);
            float3 lumaOnly = saturate(b * (lSoft / lOrig));
            blended = lerp(lumaOnly, softRGB, chromaCtrl);
        }

        float luma = Luma(b);
        float shMask = lerp(1.0, smoothstep(0.02, 0.30, luma), shProt);
        float hiMask = lerp(1.0, 1.0 - smoothstep(0.65, 0.98, luma), hiProt);
        return saturate(lerp(b, blended, opacity * shMask * hiMask));
    }

    // ========================================================================
    //  PASS 1 & 2 — HALF-RES BILATERAL EDGE-AWARE CLARITY (Zero Cost When Off)
    // ========================================================================
    float4 PS_ClarityH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || abs(HCB_Prim2.y) < 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        float centerL = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb);
        float centerD = ReShade::GetLinearizedDepth(uv);
        float invD    = rcp(centerD + 0.002);
        float radius = clamp(HCB_Prim2.z, 0.5, 4.0);
        float edgeProt = saturate(HCB_Prim2.w);
        float2 stepUV = float2(ReShade::PixelSize.x * 2.0 * radius * GetResolutionScale(), 0.0);

        static const float gauss[5] = { 0.227027, 0.194595, 0.121622, 0.054054, 0.016216 };
        float edgeSigma  = lerp(0.5, 18.0, edgeProt * edgeProt);
        float depthSigma = edgeProt * 22.0;

        float sum = centerL * gauss[0];
        float wSum = gauss[0];

        [unroll]
        for (int i = 1; i < 5; i++)
        {
            float2 uvP = uv + stepUV * i;
            float2 uvN = uv - stepUV * i;
            float lPos = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uvP, 0.0, 0.0)).rgb);
            float lNeg = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uvN, 0.0, 0.0)).rgb);

            float wdPos = exp(-abs(ReShade::GetLinearizedDepth(uvP) - centerD) * invD * depthSigma);
            float wdNeg = exp(-abs(ReShade::GetLinearizedDepth(uvN) - centerD) * invD * depthSigma);

            float wPos = gauss[i] * exp(-abs(lPos - centerL) * edgeSigma) * wdPos;
            float wNeg = gauss[i] * exp(-abs(lNeg - centerL) * edgeSigma) * wdNeg;

            sum  += lPos * wPos + lNeg * wNeg;
            wSum += wPos + wNeg;
        }

        return float4(sum / max(wSum, 1e-5), centerL, 0.0, 1.0);
    }

    float4 PS_ClarityV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || abs(HCB_Prim2.y) < 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        float2 centerSample = tex2Dlod(sClarityH, float4(uv, 0.0, 0.0)).rg;
        float centerBlur = centerSample.r;
        float centerL    = centerSample.g;
        float centerD    = ReShade::GetLinearizedDepth(uv);
        float invD       = rcp(centerD + 0.002);

        float radius = clamp(HCB_Prim2.z, 0.5, 4.0);
        float edgeProt = saturate(HCB_Prim2.w);
        float2 stepUV = float2(0.0, ReShade::PixelSize.y * 2.0 * radius * GetResolutionScale());

        static const float gauss[5] = { 0.227027, 0.194595, 0.121622, 0.054054, 0.016216 };
        float edgeSigma  = lerp(0.5, 18.0, edgeProt * edgeProt);
        float depthSigma = edgeProt * 22.0;

        float sum = centerBlur * gauss[0];
        float wSum = gauss[0];

        [unroll]
        for (int i = 1; i < 5; i++)
        {
            float2 uvP = uv + stepUV * i;
            float2 uvN = uv - stepUV * i;
            float2 sPos = tex2Dlod(sClarityH, float4(uvP, 0.0, 0.0)).rg;
            float2 sNeg = tex2Dlod(sClarityH, float4(uvN, 0.0, 0.0)).rg;

            float wdPos = exp(-abs(ReShade::GetLinearizedDepth(uvP) - centerD) * invD * depthSigma);
            float wdNeg = exp(-abs(ReShade::GetLinearizedDepth(uvN) - centerD) * invD * depthSigma);

            float wPos = gauss[i] * exp(-abs(sPos.g - centerL) * edgeSigma) * wdPos;
            float wNeg = gauss[i] * exp(-abs(sNeg.g - centerL) * edgeSigma) * wdNeg;

            sum  += sPos.r * wPos + sNeg.r * wNeg;
            wSum += wPos + wNeg;
        }

        return float4(sum / max(wSum, 1e-5), 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  SOLARIS-CLASS 6-MIP PYRAMIDAL HDR BLOOM (Native HS_HDR_SCENE + Karis)
    // ========================================================================
    float3 EvaluateSolarisBloomTap(float2 uv, float thresh, float softKnee, float expGain, float hdrBoost)
    {
        float3 sdrLin = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb);
        float  sdrPeak = max(sdrLin.r, max(sdrLin.g, sdrLin.b));

        float3 col = sdrLin;
        if (HCB_HasHdrScene != 0)
        {
            // Native Pre-Tonemap Linear HDR headroom (>1.0) gated by SDR peak so StudioLight/Darkroom dimming stays accurate
            float3 hdrRaw = SampleSafeHdrScene(uv);
            float3 hdrExc = min(max(hdrRaw - 1.0, 0.0), 16.0);
            float  gate   = smoothstep(0.30, 0.80, sdrPeak);
            col += hdrExc * (gate * hdrBoost);
        }
        else if (hdrBoost > 1e-4)
        {
            // Solaris-style smooth Inverse-Reinhard HDR reconstruction when in SDR fallback mode
            float p3 = sdrPeak * sdrPeak * sdrPeak;
            float invLift = 1.0 + (hdrBoost * 1.15 * p3) / max(1.08 - sdrPeak * 0.92, 0.16);
            col *= invLift;
        }

        col *= expGain;

        // C1-continuous quadratic soft-knee threshold (thresh = 0.0 gives full-scene dreamy Solaris haze)
        float br = max(col.r, max(col.g, col.b));
        if (thresh > 1e-4)
        {
            float knee = max(thresh * softKnee, 1e-4);
            float rq   = clamp(br - thresh + knee, 0.0, 2.0 * knee);
            rq = (rq * rq) / (4.0 * knee + 1e-5);
            float contrib = max(rq, br - thresh) / max(br, 1e-5);
            col *= contrib;
        }

        return min(max(col, 0.0), 24.0);
    }

    float4 PS_BloomPrefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        float thresh   = max(HCB_Bloom0.y, 0.0);
        float expGain  = exp2(clamp(HCB_Bloom0.z, -2.0, 3.0));
        float bloomSat = clamp(HCB_Bloom1.x, 0.0, 2.0);
        float softKnee = saturate(HCB_Bloom1.y);
        float hdrBoost = clamp(HCB_Bloom2.w, 0.0, 2.0);
        float2 o       = ReShade::PixelSize * 0.5;

        // 4-tap anti-firefly box prefilter with Karis luminance weighting (zero shimmering on thin hair/edges)
        float3 s0 = EvaluateSolarisBloomTap(uv + float2(-o.x, -o.y), thresh, softKnee, expGain, hdrBoost);
        float3 s1 = EvaluateSolarisBloomTap(uv + float2( o.x, -o.y), thresh, softKnee, expGain, hdrBoost);
        float3 s2 = EvaluateSolarisBloomTap(uv + float2(-o.x,  o.y), thresh, softKnee, expGain, hdrBoost);
        float3 s3 = EvaluateSolarisBloomTap(uv + float2( o.x,  o.y), thresh, softKnee, expGain, hdrBoost);

        float w0 = rcp(1.0 + max(s0.r, max(s0.g, s0.b)));
        float w1 = rcp(1.0 + max(s1.r, max(s1.g, s1.b)));
        float w2 = rcp(1.0 + max(s2.r, max(s2.g, s2.b)));
        float w3 = rcp(1.0 + max(s3.r, max(s3.g, s3.b)));

        float3 bloom = (s0 * w0 + s1 * w1 + s2 * w2 + s3 * w3) / max(w0 + w1 + w2 + w3, 1e-5);

        // Preserve & sculpt rich Solaris color glow (Saturation + RGB Tint)
        float bLum = Luma(bloom);
        bloom = max(lerp(float3(bLum, bLum, bLum), bloom, bloomSat), 0.0);
        bloom *= max(HCB_Bloom2.rgb, 0.0);

        return float4(bloom, 1.0);
    }

    // Jiménez 13-Tap Energy-Conserving Box/Cross Downsample (zero square halos / zero grid aliasing)
    float3 Downsample13Tap(sampler sSrc, float2 uv, float2 texel)
    {
        float3 a = tex2Dlod(sSrc, float4(uv + texel * float2(-2.0, -2.0), 0.0, 0.0)).rgb;
        float3 b = tex2Dlod(sSrc, float4(uv + texel * float2( 0.0, -2.0), 0.0, 0.0)).rgb;
        float3 c = tex2Dlod(sSrc, float4(uv + texel * float2( 2.0, -2.0), 0.0, 0.0)).rgb;
        float3 d = tex2Dlod(sSrc, float4(uv + texel * float2(-1.0, -1.0), 0.0, 0.0)).rgb;
        float3 e = tex2Dlod(sSrc, float4(uv + texel * float2( 1.0, -1.0), 0.0, 0.0)).rgb;
        float3 f = tex2Dlod(sSrc, float4(uv + texel * float2(-2.0,  0.0), 0.0, 0.0)).rgb;
        float3 g = tex2Dlod(sSrc, float4(uv,                              0.0, 0.0)).rgb;
        float3 h = tex2Dlod(sSrc, float4(uv + texel * float2( 2.0,  0.0), 0.0, 0.0)).rgb;
        float3 i = tex2Dlod(sSrc, float4(uv + texel * float2(-1.0,  1.0), 0.0, 0.0)).rgb;
        float3 j = tex2Dlod(sSrc, float4(uv + texel * float2( 1.0,  1.0), 0.0, 0.0)).rgb;
        float3 k = tex2Dlod(sSrc, float4(uv + texel * float2(-2.0,  2.0), 0.0, 0.0)).rgb;
        float3 l = tex2Dlod(sSrc, float4(uv + texel * float2( 0.0,  2.0), 0.0, 0.0)).rgb;
        float3 m = tex2Dlod(sSrc, float4(uv + texel * float2( 2.0,  2.0), 0.0, 0.0)).rgb;

        float3 res = g * 0.125;
        res += (a + c + k + m) * 0.03125;
        res += (b + f + h + l) * 0.0625;
        res += (d + e + i + j) * 0.125;
        return max(res, 0.0);
    }

    // 3x3 Bilinear Tent Upsample (1-2-1 / 2-4-2 / 1-2-1) for silky continuous circular Solaris falloff
    float3 Upsample9TapTent(sampler sCoarse, float2 uv, float2 texel, float spread)
    {
        float2 d = texel * spread;
        float3 s = tex2Dlod(sCoarse, float4(uv, 0.0, 0.0)).rgb * 4.0;
        s += tex2Dlod(sCoarse, float4(uv + float2(-d.x,  0.0), 0.0, 0.0)).rgb * 2.0;
        s += tex2Dlod(sCoarse, float4(uv + float2( d.x,  0.0), 0.0, 0.0)).rgb * 2.0;
        s += tex2Dlod(sCoarse, float4(uv + float2( 0.0, -d.y), 0.0, 0.0)).rgb * 2.0;
        s += tex2Dlod(sCoarse, float4(uv + float2( 0.0,  d.y), 0.0, 0.0)).rgb * 2.0;
        s += tex2Dlod(sCoarse, float4(uv + float2(-d.x, -d.y), 0.0, 0.0)).rgb;
        s += tex2Dlod(sCoarse, float4(uv + float2( d.x, -d.y), 0.0, 0.0)).rgb;
        s += tex2Dlod(sCoarse, float4(uv + float2(-d.x,  d.y), 0.0, 0.0)).rgb;
        s += tex2Dlod(sCoarse, float4(uv + float2( d.x,  d.y), 0.0, 0.0)).rgb;
        return s * 0.0625;
    }

    // Physical Optical PSF Upsample with subtle glass spectral dispersion (Red scatters wider, Blue tighter)
    float3 Upsample9TapOpticalPSF(sampler sCoarse, float2 uv, float2 texel, float spread, float chromaDisp)
    {
        float3 baseCol = Upsample9TapTent(sCoarse, uv, texel, spread);
        if (chromaDisp <= 0.01)
            return baseCol;

        float2 dR = texel * (spread * (1.0 + chromaDisp * 0.20));
        float2 dB = texel * (spread * max(1.0 - chromaDisp * 0.18, 0.35));

        float rSum = tex2Dlod(sCoarse, float4(uv, 0.0, 0.0)).r * 4.0
                   + tex2Dlod(sCoarse, float4(uv + float2(-dR.x,  0.0), 0.0, 0.0)).r * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( dR.x,  0.0), 0.0, 0.0)).r * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( 0.0, -dR.y), 0.0, 0.0)).r * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( 0.0,  dR.y), 0.0, 0.0)).r * 2.0;

        float bSum = tex2Dlod(sCoarse, float4(uv, 0.0, 0.0)).b * 4.0
                   + tex2Dlod(sCoarse, float4(uv + float2(-dB.x,  0.0), 0.0, 0.0)).b * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( dB.x,  0.0), 0.0, 0.0)).b * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( 0.0, -dB.y), 0.0, 0.0)).b * 2.0
                   + tex2Dlod(sCoarse, float4(uv + float2( 0.0,  dB.y), 0.0, 0.0)).b * 2.0;

        float3 dispCol = float3(rSum * (1.0 / 12.0), baseCol.g, bSum * (1.0 / 12.0));
        return lerp(baseCol, dispCol, saturate(chromaDisp * 0.85));
    }

    // Per-octave Lorentzian / Power-Law PSF scatter weight (keeps M0/M1 pinpoint core crisp while wide M3-M5 veil glides softly)
    float ComputeBloomScatter(int octave, float radius)
    {
        if (HCB_Bloom1.z < 1.5)
            return clamp(0.18 + radius * 0.42, 0.16, 0.92);

        float convCore = saturate(HCB_Bloom3.x);
        float octFrac  = float(octave) * 0.25; // 0.0 at M0 .. 1.0 at M4
        float wideVal  = lerp(0.56, 0.78, octFrac);
        float coreVal  = lerp(0.20, 0.56, octFrac);
        float baseScat = lerp(wideVal, coreVal, convCore);
        float radScale = clamp(0.55 + radius * 0.45, 0.40, 1.25);
        return clamp(baseScat * radScale, 0.14, 0.88);
    }

    float ComputeBloomSpread(int octave, float radius)
    {
        float baseSpread = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        if (HCB_Bloom1.z < 1.5)
            return baseSpread;

        // Tighter inner PSF core on M0/M1, wider optical veiling glare on M3/M4
        float octScale = lerp(0.82, 1.32, float(octave) * 0.25);
        return clamp(baseSpread * octScale, 0.50, 2.35);
    }

    // Single symmetric aperture diffraction ray with exponential falloff and subtle spectral fringe
    float3 SampleDiffractionAxis(float2 uv, float2 axisDir, float2 aspectScale, float stepScale, float chromaDisp)
    {
        float3 acc = float3(0.0, 0.0, 0.0);
        float2 d = axisDir * aspectScale * stepScale;
        [unroll]
        for (int s = 1; s <= 6; s++)
        {
            float sf  = float(s);
            float w   = exp(-sf * 0.46) * 0.26;
            float2 o  = d * (sf * (0.85 + sf * 0.14));
            float3 tP = max(tex2Dlod(sBloomM1, float4(uv + o, 0.0, 0.0)).rgb - 0.10, 0.0);
            float3 tN = max(tex2Dlod(sBloomM1, float4(uv - o, 0.0, 0.0)).rgb - 0.10, 0.0);
            // Subtle optical diffraction rainbow modulation along the spike
            float phase = sf * 0.65;
            float3 specTint = lerp(
                float3(1.0, 1.0, 1.0),
                float3(0.92 + 0.22 * cos(phase), 0.96 + 0.16 * cos(phase - 2.094), 0.92 + 0.22 * cos(phase - 4.188)),
                chromaDisp * 0.65);
            acc += (tP + tN) * (w * specTint);
        }
        return acc;
    }

    // Aperture blade diffraction starburst (0=6-Blade, 1=8-Blade, 2=4-Blade, 3=12-Blade; FXC-safe constant loops)
    float3 EvaluateApertureStarburst(float2 uv, float radius)
    {
        float starStr = saturate(HCB_Bloom3.y);
        if (starStr <= 1e-4)
            return float3(0.0, 0.0, 0.0);

        int   bladeMode  = int(floor(HCB_Bloom3.z + 0.5));
        float chromaDisp = saturate(HCB_Bloom3.w);
        float2 aspectScl = float2(1.0 / max(HCS_ASPECT, 0.5), 1.0);
        float stepScale  = (0.0085 + radius * 0.0065);

        float3 star = float3(0.0, 0.0, 0.0);
        if (bladeMode == 2)
        {
            // 4-Blade Classic Cross (45, 135 deg)
            star += SampleDiffractionAxis(uv, float2( 0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star *= 0.62;
        }
        else if (bladeMode == 1)
        {
            // 8-Blade Prime Sunstar (0, 45, 90, 135 deg)
            star += SampleDiffractionAxis(uv, float2( 1.0,       0.0),      aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2( 0.0,       1.0),      aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2( 0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star *= 0.36;
        }
        else if (bladeMode == 3)
        {
            // 12-Blade Luxury Sunstar (15, 45, 75, 105, 135, 165 deg)
            star += SampleDiffractionAxis(uv, float2( 0.965926,  0.258819), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2( 0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2( 0.258819,  0.965926), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.258819,  0.965926), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.707107,  0.707107), aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.965926,  0.258819), aspectScl, stepScale, chromaDisp);
            star *= 0.26;
        }
        else
        {
            // 6-Blade Cinema Hexagon (30, 90, 150 deg — default)
            star += SampleDiffractionAxis(uv, float2( 0.866025,  0.5),      aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2( 0.0,       1.0),      aspectScl, stepScale, chromaDisp);
            star += SampleDiffractionAxis(uv, float2(-0.866025,  0.5),      aspectScl, stepScale, chromaDisp);
            star *= 0.45;
        }

        return star * (starStr * 1.15);
    }

    float4 PS_BloomDown1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        return float4(Downsample13Tap(sBloomM0, uv, float2(1.0 / float(HCS_B0_W), 1.0 / float(HCS_B0_H))), 1.0);
    }

    float4 PS_BloomDown2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        return float4(Downsample13Tap(sBloomM1, uv, float2(1.0 / float(HCS_B1_W), 1.0 / float(HCS_B1_H))), 1.0);
    }

    float4 PS_BloomDown3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        return float4(Downsample13Tap(sBloomM2, uv, float2(1.0 / float(HCS_B2_W), 1.0 / float(HCS_B2_H))), 1.0);
    }

    float4 PS_BloomDown4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        return float4(Downsample13Tap(sBloomM3, uv, float2(1.0 / float(HCS_B3_W), 1.0 / float(HCS_B3_H))), 1.0);
    }

    float4 PS_BloomDown5(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        return float4(Downsample13Tap(sBloomM4, uv, float2(1.0 / float(HCS_B4_W), 1.0 / float(HCS_B4_H))), 1.0);
    }

    // In-place hardware alpha-blended upsample: outputs float4(coarse, scatter)
    // Hardware SrcBlend=SRCALPHA, DestBlend=INVSRCALPHA computes coarse*scatter + fine*(1-scatter) == lerp(fine, coarse, scatter).
    float4 PS_BloomUp4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = ComputeBloomScatter(4, radius);
        float spread  = ComputeBloomSpread(4, radius);
        float3 coarse = Upsample9TapTent(sBloomM5, uv, float2(1.0 / float(HCS_B5_W), 1.0 / float(HCS_B5_H)), spread);
        return float4(coarse, scatter);
    }

    float4 PS_BloomUp3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = ComputeBloomScatter(3, radius);
        float spread  = ComputeBloomSpread(3, radius);
        float3 coarse = Upsample9TapTent(sBloomM4, uv, float2(1.0 / float(HCS_B4_W), 1.0 / float(HCS_B4_H)), spread);
        return float4(coarse, scatter);
    }

    float4 PS_BloomUp2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = ComputeBloomScatter(2, radius);
        float spread  = ComputeBloomSpread(2, radius);
        float2 texel  = float2(1.0 / float(HCS_B3_W), 1.0 / float(HCS_B3_H));
        float3 coarse = (HCB_Bloom1.z >= 1.5)
            ? Upsample9TapOpticalPSF(sBloomM3, uv, texel, spread, saturate(HCB_Bloom3.w) * 0.70)
            : Upsample9TapTent(sBloomM3, uv, texel, spread);
        return float4(coarse, scatter);
    }

    float4 PS_BloomUp1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = ComputeBloomScatter(1, radius);
        float spread  = ComputeBloomSpread(1, radius);
        float2 texel  = float2(1.0 / float(HCS_B2_W), 1.0 / float(HCS_B2_H));
        float3 coarse = (HCB_Bloom1.z >= 1.5)
            ? Upsample9TapOpticalPSF(sBloomM2, uv, texel, spread, saturate(HCB_Bloom3.w) * 0.85)
            : Upsample9TapTent(sBloomM2, uv, texel, spread);
        return float4(coarse, scatter);
    }

    float4 PS_BloomUp0(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = ComputeBloomScatter(0, radius);
        float spread  = ComputeBloomSpread(0, radius);
        float2 texel  = float2(1.0 / float(HCS_B1_W), 1.0 / float(HCS_B1_H));
        float3 coarse = (HCB_Bloom1.z >= 1.5)
            ? Upsample9TapOpticalPSF(sBloomM1, uv, texel, spread, saturate(HCB_Bloom3.w))
            : Upsample9TapTent(sBloomM1, uv, texel, spread);
        if (HCB_Bloom1.z >= 1.5 && HCB_Bloom3.y > 1e-4)
            coarse += EvaluateApertureStarburst(uv, radius) / max(scatter, 0.18);
        return float4(coarse, scatter);
    }

    // ========================================================================
    //  PASS 3 — UNIFIED 32-BIT FLOAT COLOR STUDIO PIPELINE (Renders to TexGraded)
    // ========================================================================
    float4 PS_ColorStudio(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // Zero-cost discard when disabled or HDR Inspector is active (handled directly in PS_LensFinish)
        [branch]
        if ((HCB_HasHdrScene != 0 && HCB_HdrInspector > 0) || HCB_Active != 1 || HCB_MasterStrength <= 1e-4)
        {
            discard;
        }

        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

        int   splitMode       = HCB_ModesInt.x;
        int   curveMode       = HCB_ModesInt.z;
        int   masterBlendMode = HCB_ModesInt.w;
        float splitPos        = HCB_DiagFloat.x;

        // Safe margin early-skip on the "Before" side (disabled when wide-kernel Pro-Mist/Streak is active so Before pixels never bleed into After)
        [branch]
        if (splitMode > 0 && HCB_OptFinish0.x <= 1e-4 && HCB_OptFinish0.z <= 1e-4)
        {
            float splitCoord = (splitMode == 1) ? uv.x :
                               (splitMode == 2) ? uv.y :
                               (uv.x + uv.y) * 0.5;
            if (splitCoord < (splitPos - 0.04))
                return float4(origSRGB, 1.0);
        }

        // Convert to Linear sRGB (IEC 61966-2-1)
        float3 origLin = SRGBToLinear(origSRGB);
        float3 c = origLin;

        // Engine v2.0 Phase 4: True Pre-Tonemap HDR Highlight Recovery
        // Restores unclipped >1.0 linear HDR headroom before Exposure, Highlights & Filmic Tonemap
        // without altering neutral [0..1] pixels or overriding StudioLight/SSGI!
        [branch]
        if (HCB_HasHdrScene != 0)
        {
            float recExp = max(-HCB_Prim0.z * 1.25, 0.0);
            float recHi  = max(-HCB_Prim1.y * 1.35, 0.0);
            float recTm  = (HCB_FinishInt.y > 0) ? saturate(HCB_Finish0.x) : 0.0;
            float recAmt = saturate(max(max(recExp, recHi), recTm));
            if (recAmt > 1e-4)
            {
                float  sdrPeak  = max(c.r, max(c.g, c.b));
                float  clipGate = smoothstep(0.65, 0.96, sdrPeak);
                if (clipGate > 1e-4)
                {
                    float3 hdrRaw = SampleSafeHdrScene(uv);
                    float3 hdrExc = min(max(hdrRaw - 1.0, 0.0), 8.0);
                    c += hdrExc * (clipGate * recAmt);
                }
            }
        }

        // --------------------------------------------------------------------
        //  STAGE 0: SOLARIS-CLASS 6-MIP HDR BLOOM (Linear Pre-Tonemap Space!)
        // --------------------------------------------------------------------
        float bloomIntensity = HCB_Bloom0.x;
        [branch]
        if (bloomIntensity > 1e-4)
        {
            float3 bloomCol = tex2Dlod(sBloomM0, float4(uv, 0.0, 0.0)).rgb;

            // Optional Solaris Bloom Buffer Debug Preview
            [branch]
            if (HCB_Bloom1.w > 0.5)
                return float4(LinearToSRGB(saturate(TonemapAgX(bloomCol * bloomIntensity))), 1.0);

            if (HCB_Bloom1.z < 0.5)
            {
                // Mode 0: Filmic HDR Add (enters Camera ISP & AgX/ACES Tonemap physically)
                c += bloomCol * (bloomIntensity * 0.85);
            }
            else if (HCB_Bloom1.z < 1.5)
            {
                // Mode 1: Dreamy Soft Screen (Solaris-style atmospheric wrap without harsh highlight clipping)
                float3 b = bloomCol * (bloomIntensity * 0.95);
                c = c + b * rcp(1.0 + c * 1.15);
            }
            else if (HCB_Bloom1.z < 2.5)
            {
                // Mode 2: Optical Convolution PSF (Physical Lens — crisp core + exponential veil, deep blacks preserved)
                c += bloomCol * (bloomIntensity * 0.95);
            }
            else
            {
                // Mode 3: Optical Convolution PSF — Velvety Portrait Roll-Off (C1 soft-compressed HDR bloom peaks)
                float3 b = bloomCol * (bloomIntensity * 1.05);
                c += b * rcp(1.0 + b * 0.42);
            }
        }

        // --------------------------------------------------------------------
        //  STAGE 1A: OPTICAL LENS CHARACTER (Linear Space before Sensor Curve)
        // --------------------------------------------------------------------
        float microContrast = HCB_CamOptics.x;
        float vigStrength   = HCB_CamOptics.y;
        float vigRadius     = max(HCB_CamOptics.z, 0.15);
        float halStrength   = HCB_CamOptics.w;

        [branch]
        if (microContrast > 0.001)
            c = ApplyLensMicroContrast(uv, c, origLin, microContrast);

        [branch]
        if (halStrength > 0.001)
        {
            float3 halTint = float3(HCB_CamHal0.z, HCB_CamHal0.w, HCB_CamHal1.w);
            float3 hal = SampleOpticalHalation(uv, pos.xy, HCB_CamHal0.x, max(HCB_CamHal0.y, 0.25), halTint);
            c += hal * halStrength * 0.68;
        }

        [branch]
        if (vigStrength > 0.001)
        {
            float2 d = (uv - 0.5) * float2(HCS_ASPECT, 1.0);
            float distSq = dot(d, d) / (vigRadius * vigRadius);
            float cosTheta = rsqrt(1.0 + distSq);
            float cos4 = (cosTheta * cosTheta) * (cosTheta * cosTheta);
            c *= lerp(1.0, cos4, saturate(vigStrength));
        }

        // --------------------------------------------------------------------
        //  STAGE 1B: UNIVERSAL DATA-DRIVEN CAMERA SENSOR ISP
        // --------------------------------------------------------------------
        c = ApplyCameraISP(c);

        // --------------------------------------------------------------------
        //  STAGE 1C: NATIVE BASE 3D LUT (32x32x32 Baked Look — 0% GPU cost when OFF)
        // --------------------------------------------------------------------
        [branch]
        if (HCB_BaseLut.x > 0.5 && HCB_BaseLut.y > 0.001)
        {
            float3 lutIn = LinearToSRGB(saturate(c));
            const float lutN = 32.0;
            const float lutMax = 31.0;
            float bScaled = lutIn.b * lutMax;
            float z0 = floor(bScaled);
            float z1 = min(z0 + 1.0, lutMax);
            float zf = bScaled - z0;
            float uBase = (lutIn.r * lutMax + 0.5) / (lutN * lutN);
            float vCoord = (lutIn.g * lutMax + 0.5) / lutN;
            float3 lutS0 = tex2D(sHSColorLabLut, float2(uBase + z0 / lutN, vCoord)).rgb;
            float3 lutS1 = tex2D(sHSColorLabLut, float2(uBase + z1 / lutN, vCoord)).rgb;
            float3 lutOut = lerp(lutS0, lutS1, zf);
            c = SRGBToLinear(lerp(lutIn, lutOut, saturate(HCB_BaseLut.y)));
        }

        // --------------------------------------------------------------------
        //  STAGE 2: PRIMARY GRADING (WB LMS, Exposure, Pivot Contrast, Tone)
        // --------------------------------------------------------------------
        float temp       = HCB_Prim0.x;
        float tint       = HCB_Prim0.y;
        float exposure   = HCB_Prim0.z;
        float contrast   = HCB_Prim0.w;
        float pivot      = HCB_Prim1.x;
        float highlights = HCB_Prim1.y;
        float shadows    = HCB_Prim1.z;
        float whites     = HCB_Prim1.w;
        float blacks     = HCB_Prim2.x;
        float clarity    = HCB_Prim2.y;

        c = ApplyWhiteBalance(c, temp, tint);

        if (abs(exposure) > 1e-4)
            c *= exp2(exposure);

        [branch]
        if (abs(contrast) > 1e-4)
        {
            float pivotLin = pow(clamp(pivot, 0.05, 0.85), 2.2);
            float slope = exp2(contrast * 1.15);
            c = pivotLin * pow(max(c / max(pivotLin, 1e-4), 1e-6), slope);
        }

        [branch]
        if (abs(highlights) > 1e-4 || abs(shadows) > 1e-4 || abs(whites) > 1e-4 || abs(blacks) > 1e-4)
        {
            float y = Luma(c);
            float p = pow(max(saturate(y), 1e-6), 1.0 / 2.2);

            float shadowMask    = (1.0 - smoothstep(0.0, 0.65, p)) * smoothstep(0.0, 0.08, p);
            float highlightMask = smoothstep(0.35, 1.0, p);
            float blackMask     = 1.0 - smoothstep(0.0, 0.28, p);
            float whiteMask     = smoothstep(0.65, 1.0, p);

            float gainEV = shadows * 0.85 * shadowMask
                         + highlights * 0.85 * highlightMask
                         + whites * 0.55 * whiteMask;

            c *= exp2(gainEV);
            c = max(c + (blacks * 0.045) * blackMask, 0.0);
        }

        // --------------------------------------------------------------------
        //  STAGE 3: 3-WAY COLOR WHEELS (Lift / Gamma / Gain)
        // --------------------------------------------------------------------
        float wheelsStr = HCB_WheelLift.w;
        [branch]
        if (wheelsStr > 1e-4)
        {
            float3 lift  = (HCB_WheelLift.xyz  - 0.5) * (0.25 * wheelsStr);
            float3 gamma = (HCB_WheelGamma.xyz - 0.5) * (0.85 * wheelsStr);
            float3 gain  = (HCB_WheelGain.xyz  - 0.5) * (0.85 * wheelsStr);

            if (dot(abs(lift) + abs(gamma) + abs(gain), float3(1.0, 1.0, 1.0)) > 1e-4)
            {
                c = max(c * (1.0 + gain) + lift * (1.0 - saturate(c)), 0.0);
                c = pow(max(c, 1e-6), 1.0 / max(1.0 + gamma, 0.25));
            }
        }

        // --------------------------------------------------------------------
        //  STAGE 3B: TRUE HDR FILMIC TONEMAP (Runs in Linear HDR before SDR clamp)
        // --------------------------------------------------------------------
        int   tonemapMode  = HCB_FinishInt.y;
        float tonemapBlend = saturate(HCB_Finish0.x);

        [branch]
        if (tonemapMode > 0 && tonemapBlend > 1e-4)
        {
            float3 tm = c;
            if (tonemapMode == 1)      tm = TonemapAgX(c);
            else if (tonemapMode == 2) tm = TonemapACES(c);
            else if (tonemapMode == 3) tm = TonemapNeutral(c);
            else                       tm = TonemapSoftPrint(c);
            c = max(lerp(c, tm, tonemapBlend), 0.0);
        }

        // --------------------------------------------------------------------
        //  STAGE 4: EDGE-AWARE CLARITY + OKLAB VIBRANCE/SAT + 6-BAND USER HSL
        // --------------------------------------------------------------------
        float vibrance   = HCB_WheelGamma.w;
        float saturation = HCB_WheelGain.w;

        [branch]
        if (abs(clarity) > 1e-4 || abs(vibrance) > 1e-4 || abs(saturation) > 1e-4)
        {
            float3 lab = LinearSRGBToOklab(c);

            [branch]
            if (abs(clarity) > 1e-4)
            {
                float origL = GetPerceptualL(origSRGB);
                float blurredL = tex2Dlod(sClarityV, float4(uv, 0.0, 0.0)).r;
                float detail = origL - blurredL;
                float midWeight = smoothstep(0.02, 0.22, lab.x) * (1.0 - smoothstep(0.78, 0.98, lab.x));
                lab.x = saturate(lab.x + detail * clarity * 1.15 * midWeight);
            }

            float chroma = length(lab.yz);
            float satMult = 1.0 + saturation;

            [branch]
            if (abs(vibrance) > 1e-4)
            {
                float satHeadroom = 1.0 - saturate(chroma * 4.5);
                float hueAngle = (chroma > 1e-5) ? atan2(lab.z, lab.y) : 0.0;
                float skinMask = exp(-pow((hueAngle - 0.82) / 0.45, 2.0));
                float vibWeight = satHeadroom * (1.0 - skinMask * 0.55);
                satMult *= (1.0 + vibrance * 0.85 * vibWeight);
            }

            lab.yz *= max(satMult, 0.0);
            c = SoftClampLinearGamut(OklabToLinearSRGB(lab));
        }

        [branch]
        if (HCB_FinishInt.x != 0)
        {
            float3 srgbH = LinearToSRGB(saturate(c));
            float3 hsv = RGBToHSV(srgbH);
            float h = hsv.x;

            float3 delta = HueBandWeight(h, 0.0 / 6.0) * HCB_UserHSL[0].xyz
                         + HueBandWeight(h, 1.0 / 6.0) * HCB_UserHSL[1].xyz
                         + HueBandWeight(h, 2.0 / 6.0) * HCB_UserHSL[2].xyz
                         + HueBandWeight(h, 3.0 / 6.0) * HCB_UserHSL[3].xyz
                         + HueBandWeight(h, 4.0 / 6.0) * HCB_UserHSL[4].xyz
                         + HueBandWeight(h, 5.0 / 6.0) * HCB_UserHSL[5].xyz;

            float chromaMask = smoothstep(0.04, 0.18, hsv.y);
            hsv.x = frac(hsv.x + delta.x * 0.14 * chromaMask + 1.0);
            hsv.y = saturate(hsv.y * max(1.0 + delta.y * chromaMask, 0.0));
            hsv.z = saturate(hsv.z * exp2(delta.z * 0.55 * chromaMask));

            c = SRGBToLinear(HSVToRGB(hsv));
        }

        // --------------------------------------------------------------------
        //  STAGE 5: FREEHAND 65-STEP SPLINE CURVES (Master + RGB Channels)
        // --------------------------------------------------------------------
        float3 srgbCur = LinearToSRGB(saturate(c));

        // Guard against uninitialized all-zero HCB_CurveLUT on initial startup/reload frame
        bool curveLutReady = (HCB_CurveLUT[HCS_CURVE_STEPS - 1].a + HCB_CurveLUT[HCS_CURVE_STEPS - 1].r +
                              HCB_CurveLUT[HCS_CURVE_STEPS / 2].a + HCB_CurveLUT[HCS_CURVE_STEPS / 2].r) > 1e-4;

        [branch]
        if (curveLutReady && (curveMode == 1 || curveMode == 2))
        {
            srgbCur.r = SampleCurve65(srgbCur.r).r;
            srgbCur.g = SampleCurve65(srgbCur.g).g;
            srgbCur.b = SampleCurve65(srgbCur.b).b;
        }

        [branch]
        if (curveLutReady && (curveMode == 0 || curveMode == 2))
        {
            if (masterBlendMode == 0)
            {
                // Normal RGB linked (boosts saturation with contrast)
                srgbCur.r = SampleCurve65(srgbCur.r).a;
                srgbCur.g = SampleCurve65(srgbCur.g).a;
                srgbCur.b = SampleCurve65(srgbCur.b).a;
            }
            else if (masterBlendMode == 1)
            {
                // Classic sRGB Luminosity
                float lumaIn = Luma(srgbCur);
                float lumaOut = SampleCurve65(lumaIn).a;
                srgbCur = srgbCur + (lumaOut - lumaIn);

                float newLuma = Luma(srgbCur);
                float minComp = min(min(srgbCur.r, srgbCur.g), srgbCur.b);
                float maxComp = max(max(srgbCur.r, srgbCur.g), srgbCur.b);
                if (minComp < 0.0)
                    srgbCur = newLuma + ((srgbCur - newLuma) * newLuma) / max(newLuma - minComp, 1e-5);
                if (maxComp > 1.0)
                    srgbCur = newLuma + ((srgbCur - newLuma) * (1.0 - newLuma)) / max(maxComp - newLuma, 1e-5);
                srgbCur = saturate(srgbCur);
            }
            else
            {
                // Perceptual Luminosity (Oklab L — highest skin & sky color accuracy)
                float3 labC = LinearSRGBToOklab(SRGBToLinear(srgbCur));
                labC.x = SampleCurve65(labC.x).a;
                srgbCur = LinearToSRGB(SoftClampLinearGamut(OklabToLinearSRGB(labC)));
            }
        }

        // --------------------------------------------------------------------
        //  STAGE 6: SOFT LIGHT POP + MASTER BLEND + DITHER
        // --------------------------------------------------------------------
        float slOpacity = HCB_Finish0.y;
        [branch]
        if (slOpacity > 1e-4)
        {
            srgbCur = ApplyPhotoshopSoftLight(srgbCur, slOpacity, HCB_Finish1.x, HCB_Finish1.y, HCB_Finish1.z);
        }

        float3 gradedCol = saturate(lerp(origSRGB, srgbCur, saturate(HCB_MasterStrength)));
        float3 finalCol = gradedCol;

        // Optional Object / Subject Depth Masking (0=Off, 1=Subject Only, 2=Background Only)
        [branch]
        if (HCB_Mask0.x > 0.5)
        {
            float farM      = max(HCB_Mask1.w, 10.0);
            float pixMeters = ReShade::GetLinearizedDepth(uv) * farM;
            float halfZone  = max(HCB_Mask0.z * 0.5, 0.05);
            float feather   = max(HCB_Mask0.w, 0.02);
            float distSubj  = abs(pixMeters - HCB_Mask0.y);
            float subjMask  = 1.0 - smoothstep(halfZone, halfZone + feather, distSubj);

            float activeMask = 1.0;
            if (HCB_Mask0.x < 1.5)
            {
                // Mode 1: Subject Only (+ optional independent Background Saturation/B&W & Exposure)
                activeMask = subjMask;
                float3 bgCol = origSRGB;
                if (abs(HCB_Mask1.x) > 1e-3 || abs(HCB_Mask1.y) > 1e-3)
                {
                    float3 bgLin = SRGBToLinear(origSRGB) * exp2(HCB_Mask1.y);
                    float  bgLum = Luma(bgLin);
                    bgLin = max(lerp(float3(bgLum, bgLum, bgLum), bgLin, max(1.0 + HCB_Mask1.x, 0.0)), 0.0);
                    bgCol = LinearToSRGB(saturate(bgLin));
                }
                finalCol = lerp(bgCol, gradedCol, subjMask);
            }
            else
            {
                // Mode 2: Background Only (character stays 100% original)
                activeMask = 1.0 - subjMask;
                finalCol = lerp(origSRGB, gradedCol, activeMask);
            }

            if (HCB_Mask1.z > 0.5)
                finalCol = lerp(finalCol, float3(1.0, 0.18, 0.45), activeMask * 0.42);
        }

        return float4(saturate(finalCol), 1.0);
    }

    // ========================================================================
    //  PASS 4 — SPECTRAL PRISM CHROMATIC ABERRATION, SPLIT-SCREEN & DITHERING
    // ========================================================================
    float3 ApplySpectralChromaticAberration(float2 uv, float3 centerCol)
    {
        float caStr       = HCB_CA0.x;
        float caMode      = HCB_CA0.y;
        float edgeFalloff = saturate(HCB_CA0.z);
        float fringeSat   = clamp(HCB_CA0.w, 0.5, 2.0);

        float2 delta   = uv - 0.5;
        float2 aspectD = delta * float2(HCS_ASPECT, 1.0);
        float  r       = length(aspectD);
        float2 pxScale = ReShade::PixelSize * (GetResolutionScale() * 32.0 * caStr);
        float  fallMix = saturate(edgeFalloff * 1.45);

        float2 shift = float2(0.0, 0.0);
        if (caMode > 0.5 && caMode < 1.5)
        {
            // Mode 1: Anamorphic Horizontal Lateral Dispersion
            // edgeFalloff = 0.00 -> uniform full-frame horizontal prism; higher -> outward from center
            float hCurve = smoothstep(edgeFalloff * 0.35, 0.78, abs(delta.x) * 2.0);
            float mask   = lerp(1.0, hCurve, fallMix);
            float sgn    = (edgeFalloff < 0.05) ? 1.0 : ((delta.x >= 0.0) ? 1.0 : -1.0);
            shift = float2(sgn * mask * pxScale.x * 1.15, 0.0);
        }
        else if (caMode >= 1.5)
        {
            // Mode 2: Classic 3-Channel Editorial RGB Split
            // edgeFalloff = 0.00 -> crisp uniform full-frame RGB shift; higher -> radial lens corner split
            float radialCurve = smoothstep(edgeFalloff * 0.45, 0.85, r);
            float mask        = lerp(1.0, radialCurve, fallMix);
            float2 radDir     = aspectD / max(r, 0.08);
            float2 dir        = lerp(float2(1.0, 0.12), radDir, saturate(edgeFalloff * 3.0));
            shift = dir * (mask * pxScale);
        }
        else
        {
            // Mode 0: Radial Spectral Prism (0.00 = strong full-frame radial; higher = center-protected lens)
            float radialCurve = smoothstep(edgeFalloff * 0.45, 0.85, r);
            float mask        = lerp(1.0, radialCurve, fallMix);
            float2 dir        = aspectD / max(r, 0.08);
            shift = dir * (mask * pxScale);
        }

        if (dot(shift, shift) < 1e-10)
            return centerCol;

        float3 caCol = centerCol;
        if (caMode >= 1.5)
        {
            // Mode 2: Classic 3-Channel Editorial RGB Split
            float rTap = tex2Dlod(sGraded, float4(saturate(uv + shift), 0.0, 0.0)).r;
            float bTap = tex2Dlod(sGraded, float4(saturate(uv - shift), 0.0, 0.0)).b;
            caCol = float3(rTap, centerCol.g, bTap);
        }
        else
        {
            // Modes 0 & 1: Crisp 7-Tap Continuous Spectral Prism (Red->Orange->Yellow->Green->Cyan->Blue->Violet)
            // Exact per-channel normalization (sumR=2.10, sumG=2.60, sumB=2.10; Green centroid = 0.000) -> 0% tint drift!
            static const float  kOff[7] = { -1.000, -0.667, -0.333, 0.000, 0.333, 0.667, 1.000 };
            static const float3 kW[7]   = {
                float3(1.00, 0.00, 0.00),
                float3(0.75, 0.15, 0.00),
                float3(0.25, 0.65, 0.00),
                float3(0.00, 1.00, 0.00),
                float3(0.00, 0.65, 0.30),
                float3(0.00, 0.15, 0.80),
                float3(0.10, 0.00, 1.00)
            };

            float3 acc = float3(0.0, 0.0, 0.0);
            [unroll]
            for (int i = 0; i < 7; i++)
            {
                float3 tap = (i == 3)
                    ? centerCol
                    : tex2Dlod(sGraded, float4(saturate(uv + shift * kOff[i]), 0.0, 0.0)).rgb;
                acc += tap * kW[i];
            }
            caCol = acc * float3(1.0 / 2.10, 1.0 / 2.60, 1.0 / 2.10);
        }

        // Fringe intensity / saturation control + Master Strength blend
        float3 diff = (caCol - centerCol) * fringeSat * saturate(HCB_MasterStrength);
        return saturate(centerCol + diff);
    }

    // ========================================================================
    //  STAGE 10 — LUMA + DEPTH EDGE-AWARE ANTI-ALIASING & ADAPTIVE CAS SHARPEN
    // ========================================================================
    float3 ApplyEdgeAwareAAAndCas(float2 uv, float3 centerCol, int aaMode, float aaStrength, float aaThreshold, float aaSharpness, bool debugEdges)
    {
        float2 px = ReShade::PixelSize;

        // 4 cardinal taps (shared by AA & CAS)
        float3 colN = tex2Dlod(sGraded, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb;
        float3 colS = tex2Dlod(sGraded, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb;
        float3 colW = tex2Dlod(sGraded, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb;
        float3 colE = tex2Dlod(sGraded, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb;

        float lumM = Luma(centerCol);
        float lumN = Luma(colN);
        float lumS = Luma(colS);
        float lumW = Luma(colW);
        float lumE = Luma(colE);

        float lumMin = min(lumM, min(min(lumN, lumS), min(lumW, lumE)));
        float lumMax = max(lumM, max(max(lumN, lumS), max(lumW, lumE)));
        float lumRange = lumMax - lumMin;

        // Relative depth discontinuity check (catches hair / Stage Depth / silhouette jaggies even in dark tones)
        float dM = ReShade::GetLinearizedDepth(uv);
        float dN = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        float dS = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
        float dW = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
        float dE = ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0));
        float dDiff = max(max(abs(dN - dM), abs(dS - dM)), max(abs(dW - dM), abs(dE - dM)));
        bool isDepthEdge = (dM < 0.995) && ((dDiff / max(dM, 0.0025)) > 0.14) && (lumRange > 0.012);

        float effThresh = max(0.022, lumMax * clamp(aaThreshold, 0.02, 0.25));
        bool isLumaEdge = (lumRange >= effThresh);

        if (debugEdges)
        {
            float3 dimBg = lumM.xxx * 0.28;
            if (isDepthEdge && !isLumaEdge)
                return float3(1.00, 0.28, 0.86); // Magenta = depth-assisted silhouette edge
            if (isDepthEdge && isLumaEdge)
                return float3(0.55, 0.95, 1.00); // Bright Ice = both luma & depth edge
            if (isLumaEdge)
                return float3(0.14, 0.84, 0.96); // Cyan = luma contrast edge
            return dimBg;
        }

        float3 outCol = centerCol;

        if ((isLumaEdge || isDepthEdge) && aaStrength > 1e-4)
        {
            float lumNW = Luma(tex2Dlod(sGraded, float4(uv + float2(-px.x, -px.y), 0.0, 0.0)).rgb);
            float lumNE = Luma(tex2Dlod(sGraded, float4(uv + float2( px.x, -px.y), 0.0, 0.0)).rgb);
            float lumSW = Luma(tex2Dlod(sGraded, float4(uv + float2(-px.x,  px.y), 0.0, 0.0)).rgb);
            float lumSE = Luma(tex2Dlod(sGraded, float4(uv + float2( px.x,  px.y), 0.0, 0.0)).rgb);

            float lumNS = lumN + lumS;
            float lumWE = lumW + lumE;
            float lumLeft = lumNW + lumSW;
            float lumRight = lumNE + lumSE;
            float lumTop = lumNW + lumNE;
            float lumBot = lumSW + lumSE;

            float edgeHorz = abs(-2.0 * lumW + lumLeft) + abs(-2.0 * lumM + lumNS) * 2.0 + abs(-2.0 * lumE + lumRight);
            float edgeVert = abs(-2.0 * lumN + lumTop)  + abs(-2.0 * lumM + lumWE) * 2.0 + abs(-2.0 * lumS + lumBot);
            bool isHorz = (edgeHorz >= edgeVert);

            float lum1 = isHorz ? lumN : lumW;
            float lum2 = isHorz ? lumS : lumE;
            float grad1 = abs(lum1 - lumM);
            float grad2 = abs(lum2 - lumM);
            bool is1Steepest = (grad1 >= grad2);

            float gradScaled = 0.25 * max(grad1, grad2);
            float stepLen = isHorz ? px.y : px.x;
            float lumLocalAvg = 0.5 * ((is1Steepest ? lum1 : lum2) + lumM);
            if (is1Steepest)
                stepLen = -stepLen;

            float2 curUv = uv;
            if (isHorz) curUv.y += stepLen * 0.5;
            else        curUv.x += stepLen * 0.5;

            float2 offset = isHorz ? float2(px.x, 0.0) : float2(0.0, px.y);
            float2 uv1 = curUv - offset;
            float2 uv2 = curUv + offset;

            float lumEnd1 = Luma(tex2Dlod(sGraded, float4(uv1, 0.0, 0.0)).rgb) - lumLocalAvg;
            float lumEnd2 = Luma(tex2Dlod(sGraded, float4(uv2, 0.0, 0.0)).rgb) - lumLocalAvg;
            bool reached1 = abs(lumEnd1) >= gradScaled;
            bool reached2 = abs(lumEnd2) >= gradScaled;

            static const float kWalk[9] = { 1.0, 1.0, 1.5, 2.0, 2.0, 2.0, 2.0, 4.0, 8.0 };
            int maxSteps = (aaMode == 2) ? 9 : 5;

            [loop]
            for (int step = 0; step < maxSteps; step++)
            {
                float mult = kWalk[step];
                if (!reached1)
                {
                    uv1 -= offset * mult;
                    lumEnd1 = Luma(tex2Dlod(sGraded, float4(uv1, 0.0, 0.0)).rgb) - lumLocalAvg;
                    reached1 = abs(lumEnd1) >= gradScaled;
                }
                if (!reached2)
                {
                    uv2 += offset * mult;
                    lumEnd2 = Luma(tex2Dlod(sGraded, float4(uv2, 0.0, 0.0)).rgb) - lumLocalAvg;
                    reached2 = abs(lumEnd2) >= gradScaled;
                }
            }

            float dist1 = isHorz ? (uv.x - uv1.x) : (uv.y - uv1.y);
            float dist2 = isHorz ? (uv2.x - uv.x) : (uv2.y - uv.y);
            bool isDir1 = (dist1 < dist2);
            float distFinal = min(dist1, dist2);
            float edgeThick = max(dist1 + dist2, 1e-5);

            bool isLumSmall = lumM < lumLocalAvg;
            bool correctVar = ((isDir1 ? lumEnd1 : lumEnd2) < 0.0) != isLumSmall;
            float pixelOffset = correctVar ? (-distFinal / edgeThick + 0.5) : 0.0;

            // Gentle subpixel smoothing (strictly capped to protect eyelashes, iris & skin texture)
            float lumAvg = (1.0 / 12.0) * (2.0 * (lumNS + lumWE) + lumLeft + lumRight);
            float sub1 = clamp(abs(lumAvg - lumM) / max(lumRange, 1e-4), 0.0, 1.0);
            float sub2 = (-2.0 * sub1 + 3.0) * sub1 * sub1;
            float subCap = (aaMode == 2) ? 0.68 : 0.48;
            float subOffset = sub2 * sub2 * subCap;

            float finalOff = max(pixelOffset, subOffset);
            float2 finalUv = uv;
            if (isHorz) finalUv.y += finalOff * stepLen;
            else        finalUv.x += finalOff * stepLen;

            float3 aaCol = tex2Dlod(sGraded, float4(saturate(finalUv), 0.0, 0.0)).rgb;
            outCol = lerp(centerCol, aaCol, saturate(aaStrength) * saturate(HCB_MasterStrength));
        }

        // Optional Halo-Free Adaptive Micro-Sharpening (FidelityFX CAS-inspired)
        if (aaSharpness > 1e-3)
        {
            float3 mnRGB = min(outCol, min(min(colN, colS), min(colW, colE)));
            float3 mxRGB = max(outCol, max(max(colN, colS), max(colW, colE)));
            float3 rcpMx = rcp(max(mxRGB, float3(1e-4, 1e-4, 1e-4)));
            float3 amp   = sqrt(saturate(min(mnRGB, 2.0 - mxRGB) * rcpMx));
            float  peak  = -1.0 / lerp(8.0, 5.0, saturate(aaSharpness));
            float3 w     = amp * peak * saturate(aaSharpness) * saturate(HCB_MasterStrength);
            float3 sharp = (outCol + (colN + colS + colW + colE) * w) / (1.0 + 4.0 * w);
            outCol = saturate(sharp);
        }

        return outCol;
    }

    // ========================================================================
    //  STAGE 11 — ORGANIC FILM GRAIN (MULTI-OCTAVE SILVER HALIDE / COLOR DYE)
    // ========================================================================
    float GrainHash21(float2 p)
    {
        float3 p3 = frac(float3(p.xyx) * 0.1031);
        p3 += dot(p3, p3.yzx + 33.33);
        return frac((p3.x + p3.y) * p3.z);
    }

    float GrainValueNoise(float2 p)
    {
        float2 i = floor(p);
        float2 f = frac(p);
        float2 u = f * f * (3.0 - 2.0 * f);

        float a = GrainHash21(i);
        float b = GrainHash21(i + float2(1.0, 0.0));
        float c = GrainHash21(i + float2(0.0, 1.0));
        float d = GrainHash21(i + float2(1.0, 1.0));
        return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
    }

    // Centered organic 2-octave bell-curve grain sample in [-1, +1]
    float SampleOrganicGrainOctaves(float2 coord, float2 seedOff)
    {
        float fine  = GrainValueNoise(coord * 1.15 + seedOff) - 0.5;
        float clump = GrainValueNoise(coord * 0.52 - seedOff * 0.73 + float2(17.3, 41.9)) - 0.5;
        return (fine * 0.65 + clump * 0.35) * 2.0;
    }

    float3 ApplyOrganicFilmGrain(float3 col, float2 posXY, float amount, float grainSize, float colorChroma, float hiProtectAndAnim)
    {
        bool  animated = (hiProtectAndAnim >= 9.5);
        float hiProt   = saturate(animated ? (hiProtectAndAnim - 10.0) : hiProtectAndAnim);

        // Resolution-independent crystal scale (identical perceived grain at 1080p, 4K & 8K hotsample)
        float resScale = max(BUFFER_HEIGHT * (1.0 / 1080.0), 0.5);
        float2 coord   = posXY / (resScale * clamp(grainSize, 0.5, 3.0));

        // 24fps quantized cinema seed (precision-safe wrap) or static seed (Optical Stack safe)
        float frameStep = animated ? floor(HCB_Timer * 0.024) : 0.0;
        float2 seedOff  = animated
            ? float2(frac(frameStep * 0.0618034) * 197.0, frac(frameStep * 0.0381966) * 241.0)
            : float2(13.7, 29.3);

        // Monochrome silver-halide base grain + optional decorrelated RGB dye-cloud chroma
        float mono = SampleOrganicGrainOctaves(coord, seedOff);
        float3 grainRGB = mono.xxx;
        if (colorChroma > 1e-3)
        {
            float gR = SampleOrganicGrainOctaves(coord + float2(31.7, 11.3), seedOff + float2(7.1, 3.7));
            float gB = SampleOrganicGrainOctaves(coord + float2(59.1, 47.9), seedOff + float2(19.3, 13.1));
            float3 chromaVec = float3(gR, mono, gB);
            grainRGB = lerp(mono.xxx, chromaVec, saturate(colorChroma));
        }

        // Photochemical emulsion luminance response (rich in midtones/upper shadows, clean blacks & highlights)
        float lum       = Luma(col);
        float shTaper   = lerp(0.32, 1.0, smoothstep(0.0, 0.16, lum));
        float hiCurve   = pow(max(saturate(1.0 - lum), 1e-6), 0.70 + hiProt * 1.50);
        float hiWeight  = lerp(1.0, hiCurve, 0.35 + 0.65 * hiProt);
        float response  = shTaper * hiWeight;

        float effAmp = saturate(amount) * 0.155 * response * saturate(HCB_MasterStrength);
        return saturate(col + grainRGB * effAmp);
    }

    // ========================================================================
    //  STAGE 12A: 2-PASS SEPARABLE BLACK PRO-MIST DIFFUSION (169-Tap Effective)
    // ========================================================================
    float4 PS_ProMistH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4 || HCB_OptFinish0.x <= 1e-4 ||
            HCB_Bloom1.w >= 0.5 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        // Precomputed Gaussian weights exp(-0.5 * i^2 / 7.84) for sigma = 2.8
        static const float kProMistW[7] = {
            1.0000000, 0.9382155, 0.7748374, 0.5632794, 0.3604478, 0.2030326, 0.1006689
        };

        float spread   = clamp(HCB_OptFinish0.y, 0.25, 2.0);
        float resScale = clamp(float(BUFFER_HEIGHT) * (1.0 / 1080.0), 0.75, 2.25);
        float stepX    = (1.0 / float(HCS_B1_W)) * (1.15 * spread * resScale);
        float vOff     = ReShade::PixelSize.y * 1.25;

        float3 sum  = float3(0.0, 0.0, 0.0);
        float  wSum = 0.0;

        [unroll]
        for (int i = -6; i <= 6; ++i)
        {
            float fi = (float)i;
            float w  = kProMistW[abs(i)];
            float ux = saturate(uv.x + fi * stepX);

            // 2-tap vertical anti-alias box on sGraded so thin specular glints diffuse smoothly
            float3 s0 = tex2Dlod(sGraded, float4(ux, saturate(uv.y - vOff), 0.0, 0.0)).rgb;
            float3 s1 = tex2Dlod(sGraded, float4(ux, saturate(uv.y + vOff), 0.0, 0.0)).rgb;
            float3 s  = (s0 + s1) * 0.5;

            float  l      = Luma(s);
            float  hiMask = smoothstep(0.32, 0.94, l);

            sum  += s * (hiMask * w);
            wSum += w;
        }

        return float4(max(sum / max(wSum, 1e-4), 0.0), 1.0);
    }

    float4 PS_ProMistV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4 || HCB_OptFinish0.x <= 1e-4 ||
            HCB_Bloom1.w >= 0.5 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        static const float kProMistW[7] = {
            1.0000000, 0.9382155, 0.7748374, 0.5632794, 0.3604478, 0.2030326, 0.1006689
        };

        float spread   = clamp(HCB_OptFinish0.y, 0.25, 2.0);
        float resScale = clamp(float(BUFFER_HEIGHT) * (1.0 / 1080.0), 0.75, 2.25);
        float stepY    = (1.0 / float(HCS_B1_H)) * (1.15 * spread * resScale);

        float3 sum  = float3(0.0, 0.0, 0.0);
        float  wSum = 0.0;

        [unroll]
        for (int i = -6; i <= 6; ++i)
        {
            float fi = (float)i;
            float w  = kProMistW[abs(i)];
            float3 s = tex2Dlod(sProMistH, float4(uv.x, saturate(uv.y + fi * stepY), 0.0, 0.0)).rgb;
            sum  += s * w;
            wSum += w;
        }

        return float4(max(sum / max(wSum, 1e-4), 0.0), 1.0);
    }

    float3 ApplyBlackProMist(float2 uv, float3 baseCol, float strength)
    {
        float3 veil = tex2Dlod(sProMistV, float4(uv, 0.0, 0.0)).rgb;

        // Signature Black Pro-Mist: protects deep blacks/shadows while softening bright skin & lights
        float baseLum    = Luma(baseCol);
        float shadowKeep = lerp(0.22, 1.0, smoothstep(0.04, 0.38, baseLum));
        float amt        = saturate(strength) * 0.72 * shadowKeep * saturate(HCB_MasterStrength);

        float3 diffused = 1.0 - (1.0 - saturate(baseCol)) * (1.0 - saturate(veil * amt));
        return saturate(diffused);
    }

    // ========================================================================
    //  STAGE 12B: 2-PASS HIERARCHICAL ANAMORPHIC LENS STREAK (255-Tap Rotatable)
    // ========================================================================
    float3 SampleAnamorphicPeak(float2 uv, float thr, float2 perpOff)
    {
        // Perpendicular 2-tap box average prevents 1px shimmer at any rotation angle while keeping streak razor-thin
        float3 s0 = tex2Dlod(sGraded, float4(saturate(uv - perpOff), 0.0, 0.0)).rgb;
        float3 s1 = tex2Dlod(sGraded, float4(saturate(uv + perpOff), 0.0, 0.0)).rgb;
        float3 sc = (s0 + s1) * 0.5;

        // Evaluate threshold and optional HDR headroom consistently in Linear space
        float3 scLin  = SRGBToLinear(sc);
        float  pkLin  = max(scLin.r, max(scLin.g, scLin.b));
        float  thrLin = (thr <= 1.0) ? SRGBToLinear(thr.xxx).r : (1.0 + (thr - 1.0) * 2.2);
        float  hp     = 0.0;
        [branch]
        if (HCB_HasHdrScene != 0)
        {
            float3 h = SampleSafeHdrScene(uv);
            float  gate = smoothstep(0.35, 0.80, pkLin);
            hp = min(max(max(h.r, max(h.g, h.b)) - 1.0, 0.0), 8.0) * (0.55 * gate);
        }

        // Smooth quadratic soft-knee extraction in Linear space, preserving SDR calibration
        float br     = pkLin + hp;
        float knee   = 0.08;
        float rq     = clamp(br - thrLin + knee, 0.0, 2.0 * knee);
        rq = (rq * rq) / (4.0 * knee + 1e-5);
        float rawEx  = max(rq, br - thrLin);
        float normEx = rawEx / max(1.0 - min(thrLin, 0.92), 0.12);
        return max(sc * (normEx / max(pkLin, 0.08)), 0.0);
    }

    float4 PS_StreakH1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4 || HCB_OptFinish0.z <= 1e-4 ||
            HCB_Bloom1.w >= 0.5 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        float lenNorm  = clamp(HCB_OptFinish0.w, 0.20, 2.0);
        float thr      = clamp(HCB_OptFinish1.x, 0.35, 1.25);
        float angleRad = radians(clamp(HCB_UserHSL[5].w, -180.0, 180.0));
        float ca       = cos(angleRad);
        float sa       = sin(angleRad);

        // Aspect-corrected 1D streak axis & perpendicular anti-shimmer axis
        float  len1     = lerp(0.65, 1.25, saturate((lenNorm - 0.20) / 1.80));
        float  invH     = 1.0 / float(HCS_B1_H);
        float2 stepDir1 = float2(ca / HCS_ASPECT, sa) * (invH * 1.05 * len1);
        float2 perpOff  = float2(-sa / HCS_ASPECT, ca) * (ReShade::PixelSize.y * 1.25);

        float3 acc  = float3(0.0, 0.0, 0.0);
        float  wSum = 0.0;

        [loop]
        for (int i = -7; i <= 7; ++i)
        {
            float  fi  = (float)i;
            float2 suv = uv + stepDir1 * fi;
            float  w   = 1.0 - abs(fi) * (0.70 / 8.0);
            if (suv.x >= 0.0 && suv.x <= 1.0 && suv.y >= 0.0 && suv.y <= 1.0)
                acc += SampleAnamorphicPeak(suv, thr, perpOff) * w;
            wSum += w;
        }

        // Peak-preserving normalization keeps bright point lamps luminous instead of diluting to grey
        return float4(min(max(acc / max(wSum * 0.45, 1e-4), 0.0), 12.0), 1.0);
    }

    float4 PS_StreakH2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        [branch]
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4 || HCB_OptFinish0.z <= 1e-4 ||
            HCB_Bloom1.w >= 0.5 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
        {
            discard;
        }

        // Precomputed exponential falloff weights exp(-i * 0.28)
        static const float kStreakW[9] = {
            1.0000000, 0.7557837, 0.5712091, 0.4317105, 0.3262798,
            0.2465970, 0.1863740, 0.1408584, 0.1064585
        };

        float lenNorm  = clamp(HCB_OptFinish0.w, 0.20, 2.0);
        float len1     = lerp(0.65, 1.25, saturate((lenNorm - 0.20) / 1.80));
        float len2     = lerp(0.80, 1.40, saturate((lenNorm - 0.20) / 1.80));
        float angleRad = radians(clamp(HCB_UserHSL[5].w, -180.0, 180.0));
        float ca       = cos(angleRad);
        float sa       = sin(angleRad);

        // 50%-overlapping macro step across Pass 1 bars -> 15 x 17 = 255 gap-free cinema streak samples!
        float  invH     = 1.0 / float(HCS_B1_H);
        float2 stepDir2 = float2(ca / HCS_ASPECT, sa) * (invH * 6.2 * len1 * len2);

        float3 acc  = float3(0.0, 0.0, 0.0);
        float  wSum = 0.0;

        [unroll]
        for (int i = -8; i <= 8; ++i)
        {
            float  fi  = (float)i;
            float2 suv = uv + stepDir2 * fi;
            float  w   = kStreakW[abs(i)];
            if (suv.x >= 0.0 && suv.x <= 1.0 && suv.y >= 0.0 && suv.y <= 1.0)
                acc += tex2Dlod(sStreakA, float4(suv, 0.0, 0.0)).rgb * w;
            wSum += w;
        }

        return float4(min(max(acc / max(wSum * 0.45, 1e-4), 0.0), 12.0), 1.0);
    }

    float3 ApplyAnamorphicStreak(float2 uv, float3 baseCol, float strength, float3 tintRGB)
    {
        float3 sTail = tex2Dlod(sStreakB, float4(uv, 0.0, 0.0)).rgb;
        float3 sCore = tex2Dlod(sStreakA, float4(uv, 0.0, 0.0)).rgb;

        // Two-tier Panavision flare: crisp luminous inner bar + long saturated coated horizontal tails
        float3 tint   = max(tintRGB, 0.0);
        float3 tailC  = sTail * tint;
        float3 coreC  = sCore * lerp(tint, float3(1.0, 1.0, 1.0), 0.55);
        float3 streak = (tailC * 0.90 + coreC * 0.45) * (clamp(strength, 0.0, 1.5) * 1.35 * saturate(HCB_MasterStrength));

        float3 softStreak = 1.0 - exp(-max(streak, 0.0));
        return saturate(1.0 - (1.0 - saturate(baseCol)) * (1.0 - softStreak));
    }

    // ========================================================================
    //  STAGE 13: PROCEDURAL ANALOG LIGHT LEAKS & CRYSTAL PRISM (Zero VRAM)
    // ========================================================================
    float3 ApplyAnalogLightLeaks(float2 uv, float3 baseCol, float intensity, float styleF, float angleDeg, float spreadNorm)
    {
        int   style  = int(floor(styleF + 0.5));
        float rad    = angleDeg * 0.0174532925;
        float s      = sin(rad);
        float c      = cos(rad);

        // Rotate centered UV so the leak can enter cleanly from any side or corner (Landscape & Vertical GPose)
        float2 p     = uv - 0.5;
        float2 rp    = float2(p.x * c - p.y * s, p.x * s + p.y * c);
        float  span  = lerp(0.24, 0.88, saturate(spreadNorm));

        float3 leakRgb = float3(0.0, 0.0, 0.0);

        if (style == 1)
        {
            // Style 1: Warm 35mm Edge Burn (organic wavy film-gate crimson -> orange -> golden tail)
            float wave  = 0.075 * sin(rp.y * 4.4 + 0.65) + 0.040 * cos(rp.y * 8.9 - 1.15);
            float edgeD = max(rp.x + 0.52 + wave, 0.0);
            float burn  = exp(-pow(max(edgeD / max(span, 0.08), 1e-6), 1.55) * 2.55);

            // Asymmetric bright 35mm sprocket/gate hotspot along the entry edge
            float2 dHot = rp - float2(-0.46, -0.14);
            float  hot  = exp(-(dHot.x * dHot.x) / max(span * span * 0.34, 0.01) - (dHot.y * dHot.y) * 5.2);

            float3 colOuter = float3(1.00, 0.16, 0.04); // Burnt crimson-red at edge
            float3 colMid   = float3(1.00, 0.48, 0.10); // Classic Kodak orange-amber
            float3 colInner = float3(1.00, 0.82, 0.44); // Soft golden-peach tail

            float tRamp = saturate(edgeD / max(span * 0.85, 0.08));
            float3 ramp = lerp(lerp(colOuter, colMid, smoothstep(0.0, 0.45, tRamp)), colInner, smoothstep(0.35, 1.0, tRamp));
            leakRgb = ramp * (burn * 0.92) + float3(1.00, 0.86, 0.52) * (hot * 0.55);
        }
        else if (style == 2)
        {
            // Style 2: Golden Corner Sun Flare (luminous corner core + elongated halo + diagonal ghost)
            float2 dCor = rp - float2(0.46, -0.44);
            float  rCor = length(dCor * float2(1.0, 1.18));
            float  core = exp(-(rCor * rCor) / max(span * span * 0.24, 0.01));
            float  halo = exp(-rCor / max(span * 0.55, 0.08));

            // Subtle diagonal warm lens ghost across the frame
            float2 dGh  = rp - float2(-0.16, 0.16);
            float  gh   = exp(-dot(dGh, dGh) / max(span * span * 0.18, 0.01)) * 0.22;

            float3 coreCol = float3(1.00, 0.94, 0.74);
            float3 haloCol = float3(1.00, 0.62, 0.22);
            float3 ghCol   = float3(0.96, 0.42, 0.18);

            leakRgb = coreCol * (core * 0.85) + haloCol * (halo * 0.62) + ghCol * gh;
        }
        else
        {
            // Style 3: Crystal Prism Rainbow (curved glass refraction caustic + spectral dispersion bands)
            float2 dPr  = rp - float2(-0.42, -0.22);
            float  rPr  = length(dPr * float2(0.92, 1.22));
            float  env  = exp(-pow(max(rPr / max(span * 0.88, 0.10), 1e-6), 1.65) * 1.95);
            float  edgeMask = smoothstep(0.58, -0.48, rp.x + 0.18 * rp.y);

            float  caustic = 0.78 + 0.22 * sin(rp.y * 9.5 + rp.x * 6.0);
            float  phase   = (rp.x + 0.48) * (2.6 / max(span, 0.20)) + 0.22 * sin(rp.y * 4.8 + 0.5);
            float3 rainbow = 0.52 + 0.48 * cos(6.2831853 * (phase * 0.48 + float3(0.00, 0.28, 0.58)));

            // Bright crisp glass-bevel highlight glint near the prism corner
            float  glint   = exp(-dot(dPr, dPr) / max(span * span * 0.12, 0.008)) * 0.48;
            leakRgb = rainbow * (env * edgeMask * caustic * 0.92) + float3(1.00, 0.95, 0.88) * glint;
        }

        float3 effLeak  = max(leakRgb, 0.0) * (saturate(intensity) * 1.15 * saturate(HCB_MasterStrength));
        float3 softLeak = 1.0 - exp(-effLeak);
        return saturate(1.0 - (1.0 - saturate(baseCol)) * (1.0 - softLeak));
    }

    // ========================================================================
    //  STAGE 9B: G-BUFFER PORTRAIT & SKIN RETOUCHING (FREQUENCY SEPARATION)
    //  Uses FFXIV's Native G-Buffer Skin SSS Mask (HS_GBUF_RT1.b) with hair,
    //  jewelry & depth-edge guards (0 extra VRAM, graceful Oklab fallback).
    // ========================================================================
    float EvaluatePortraitSkinMask(float2 uv, float3 srgbCol)
    {
        float depth = ReShade::GetLinearizedDepth(uv);
        float skyGuard = 1.0 - smoothstep(0.86, 0.99, depth);
        if (skyGuard <= 0.001)
            return 0.0;

        // Perceptual Oklab skin color mask on sGraded (100% uniform on both dry & wet skin, even on greyscale-RT2 mods!)
        float3 lin    = SRGBToLinear(srgbCol);
        float3 lab    = LinearSRGBToOklab(lin);
        float  chroma = length(lab.yz);
        float  hueAng = (chroma > 1e-4) ? atan2(lab.z, lab.y) : 0.0;
        float  hueMask = exp(-pow((hueAng - 0.80) / 0.48, 2.0));
        float  chrMask = smoothstep(0.015, 0.042, chroma) * (1.0 - smoothstep(0.16, 0.28, chroma));
        float  lumMask = smoothstep(0.14, 0.30, lab.x) * (1.0 - smoothstep(0.93, 0.99, lab.x));

        float colLuma     = dot(srgbCol, float3(0.299, 0.587, 0.114));
        float colMax      = max(srgbCol.r, max(srgbCol.g, srgbCol.b));
        float colMin      = min(srgbCol.r, min(srgbCol.g, srgbCol.b));
        float colSat      = (colMax > 1e-4) ? ((colMax - colMin) / colMax) : 0.0;
        float irisGuard   = 1.0 - smoothstep(0.02, 0.10, srgbCol.g - max(srgbCol.r, srgbCol.b));
        float scleraGuard = 1.0 - smoothstep(0.58, 0.80, colLuma) * (1.0 - smoothstep(0.03, 0.09, colSat));
        float baseSkin    = saturate(hueMask * chrMask * lumMask * irisGuard * scleraGuard);
        if (baseSkin <= 0.001)
            return 0.0;

        if (HCB_HasGBuffer != 0)
        {
            // Foreground/portrait depth gate excludes distant sunlit walls while keeping full-body portraits 100%
            float subjectDepthGuard = 1.0 - smoothstep(0.10, 0.30, depth);
            if (subjectDepthGuard <= 0.001)
                return 0.0;

            float4 gb1 = tex2Dlod(sHSGBuf1, float4(uv, 0.0, 0.0));
            float3 gb2 = tex2Dlod(sHSGBuf2, float4(uv, 0.0, 0.0)).rgb;

            // 5-tap RT2 (Unlit Albedo) dark-edge moat: in FFXIV RT2, skin is flat mid-grey (~0.5) while
            // eyelashes, hair bangs, sunglasses rims, jackets & tank tops are pitch-black (< 0.12) -> razor-sharp protection!
            float2 hPx  = ReShade::PixelSize * 1.5;
            float  lC   = dot(gb2, float3(0.299, 0.587, 0.114));
            float  lL   = dot(tex2Dlod(sHSGBuf2, float4(uv + float2(-hPx.x,   0.0), 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
            float  lR   = dot(tex2Dlod(sHSGBuf2, float4(uv + float2( hPx.x,   0.0), 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
            float  lU   = dot(tex2Dlod(sHSGBuf2, float4(uv + float2(  0.0, -hPx.y), 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
            float  lD   = dot(tex2Dlod(sHSGBuf2, float4(uv + float2(  0.0,  hPx.y), 0.0, 0.0)).rgb, float3(0.299, 0.587, 0.114));
            float  minN = min(min(lL, lR), min(lU, lD));
            float  darkMoat   = smoothstep(0.12, 0.26, lC) * smoothstep(0.10, 0.22, minN);

            // FFXIV G-Buffer RT1.r is Specular Intensity (NOT pure metalness!), while RT1.b is Skin SSS.
            // Wet-skin / body-oil mods boost RT1.r (0.65..1.0) along vertical water streaks even in shadows!
            // Exclude real skin materials (gb1.b > 0.08) + RT2-flat horizontal neighbor hole-fill so
            // wet-skin streaks stay 100% solid while non-skin metal jewelry/zippers stay strictly protected.
            float  skinSssSelf = smoothstep(0.08, 0.26, gb1.b);
            float2 sPx         = ReShade::PixelSize * 2.5;
            float4 gb1L        = tex2Dlod(sHSGBuf1, float4(uv + float2(-sPx.x, 0.0), 0.0, 0.0));
            float4 gb1R        = tex2Dlod(sHSGBuf1, float4(uv + float2( sPx.x, 0.0), 0.0, 0.0));
            float  sssNeigh    = smoothstep(0.16, 0.34, max(gb1L.b, gb1R.b));
            float  rt2Flat     = 1.0 - smoothstep(0.04, 0.14, abs(lC - 0.5 * (lL + lR)));
            float  isSkinMat   = max(skinSssSelf, sssNeigh * rt2Flat);
            float  metalGuard  = 1.0 - smoothstep(0.55, 0.85, gb1.r) * (1.0 - isSkinMat);

            return saturate(baseSkin * darkMoat * metalGuard * subjectDepthGuard);
        }

        return saturate(baseSkin * skyGuard);
    }

    // Branchless FXC-safe highlight shoulder used to separate specular glare before Frequency Separation
    float3 SoftCompressSkinHighlight(float3 c, float knee)
    {
        float l = dot(c, float3(0.2126, 0.7152, 0.0722));
        float excess = max(l - knee, 0.0);
        float compressedL = knee + excess / (1.0 + excess * 3.0);
        return (excess > 0.0) ? (c * (compressedL / max(l, 1e-5))) : c;
    }

    float3 ApplyPortraitSkinRetouch(float2 uv, float3 centerCol)
    {
        float skinSmooth = saturate(HCB_Skin0.x);
        float texPres    = saturate(HCB_Skin0.y);
        float skinWarmth = saturate(HCB_Skin0.z);
        float antiShine  = saturate(HCB_Skin0.w);
        bool  debugMask  = (HCB_SkinDebug != 0);

        float skinMask = EvaluatePortraitSkinMask(uv, centerCol);
        if (debugMask)
        {
            float3 dbgCol = (HCB_HasGBuffer != 0)
                ? float3(1.00, 0.24, 0.56)  // Exact G-Buffer Skin SSS Mask (Rose)
                : float3(1.00, 0.68, 0.16); // Fallback Hue Skin Mask (Amber)
            return lerp(centerCol, dbgCol, skinMask * 0.55);
        }

        if (skinMask <= 0.01)
            return centerCol;

        float  masterMix = saturate(HCB_MasterStrength);

        // Specular-preserving decomposition: separate bright water/oil glare before bilateral smoothing
        // so specular micro-facets never break wColor weights or get amplified as grainy pores
        const float specKnee = 0.65;
        float3 baseCenter    = SoftCompressSkinHighlight(centerCol, specKnee);
        float3 specResidual  = centerCol - baseCenter;
        float3 res           = baseCenter;
        float3 lowFreq       = baseCenter;

        // 1. Dual-Ring 12-Tap Frequency Separation (smooths underlying skin while preserving pores & features)
        if (skinSmooth > 1e-4 || antiShine > 1e-4 || skinWarmth > 1e-4)
        {
            float  rs         = GetResolutionScale();
            float2 px         = ReShade::PixelSize * rs;
            float  outerScale = lerp(0.95, 1.85, skinSmooth);
            float  dCenter    = ReShade::GetLinearizedDepth(uv);
            float  invD       = rcp(max(dCenter * 0.018, 0.00025));

            // 4 inner micro-ring + 8 outer shading-ring offsets (FXC-safe constant array)
            static const float2 kSkinOff[12] = {
                float2( 1.60,  0.00), float2(-1.60,  0.00), float2( 0.00,  1.60), float2( 0.00, -1.60),
                float2( 4.00,  0.00), float2(-4.00,  0.00), float2( 0.00,  4.00), float2( 0.00, -4.00),
                float2( 2.85,  2.85), float2(-2.85,  2.85), float2( 2.85, -2.85), float2(-2.85, -2.85)
            };
            static const float kSkinSpatW[12] = {
                0.95, 0.95, 0.95, 0.95,
                0.78, 0.78, 0.78, 0.78,
                0.82, 0.82, 0.82, 0.82
            };

            float3 gb2Center = (HCB_HasGBuffer != 0)
                ? tex2Dlod(sHSGBuf2, float4(uv, 0.0, 0.0)).rgb
                : float3(0.0, 0.0, 0.0);

            float3 lowAcc = baseCenter;
            float  lowW   = 1.0;
            float3 midAcc = baseCenter;
            float  midW   = 1.0;

            [unroll]
            for (int i = 0; i < 12; i++)
            {
                float  ringScale = (i < 4) ? 1.0 : outerScale;
                float2 suv       = saturate(uv + kSkinOff[i] * (px * ringScale));
                float3 tapCol    = tex2Dlod(sGraded, float4(suv, 0.0, 0.0)).rgb;
                float3 baseTap   = SoftCompressSkinHighlight(tapCol, specKnee);
                float  dTap      = ReShade::GetLinearizedDepth(suv);
                float  wDepth    = exp(-abs(dTap - dCenter) * invD);

                float3 diff      = baseTap - baseCenter;
                float  wColor    = exp(-dot(diff, diff) * 11.0);

                float wSkin = 1.0;
                if (HCB_HasGBuffer != 0)
                {
                    float4 gb1Tap   = tex2Dlod(sHSGBuf1, float4(suv, 0.0, 0.0));
                    float3 gb2Tap   = tex2Dlod(sHSGBuf2, float4(suv, 0.0, 0.0)).rgb;
                    float3 albDiff  = gb2Tap - gb2Center;
                    float  wAlbedo  = exp(-dot(albDiff, albDiff) * 42.0);
                    float  tapSss   = smoothstep(0.08, 0.26, gb1Tap.b);
                    float  wMetal   = 1.0 - smoothstep(0.55, 0.85, gb1Tap.r) * (1.0 - tapSss);
                    wSkin = wAlbedo * wMetal;
                }

                float w = kSkinSpatW[i] * wDepth * wColor * wSkin;
                lowAcc += baseTap * w;
                lowW   += w;
                if (i < 4)
                {
                    midAcc += baseTap * w;
                    midW   += w;
                }
            }

            lowFreq = lowAcc / max(lowW, 1e-4);
            if (skinSmooth > 1e-4)
            {
                float3 midFreq     = midAcc / max(midW, 1e-4);
                float3 microDetail = baseCenter - midFreq;
                // Soft-knee limiter: passes subtle skin pores cleanly while taming sharp wet-skin normal ripples
                const float microKnee = 0.035;
                microDetail = microDetail / (1.0 + abs(microDetail) / microKnee);

                float3 freqSep = saturate(lowFreq + microDetail * (texPres * 0.85));
                res = lerp(baseCenter, freqSep, saturate(skinSmooth * 0.96) * skinMask * masterMix);
            }
        }

        // 2. Anti-Shine / Oil Control + Low-Frequency Subsurface Peach Glow in Linear Space
        if (antiShine > 1e-4 || skinWarmth > 1e-4)
        {
            float3 resLin = SRGBToLinear(res);
            float3 lowLin = SRGBToLinear(lowFreq);

            if (antiShine > 1e-4)
            {
                float  peak      = max(resLin.r, max(resLin.g, resLin.b));
                float  lowPeak   = max(lowLin.r, max(lowLin.g, lowLin.b));
                float  shineMask  = smoothstep(0.18, 0.56, peak);
                float  localSpec  = smoothstep(0.015, 0.14, peak - lowPeak * 0.92);
                float  specGate   = max(shineMask * 0.85, localSpec);
                float  matteAmt   = saturate(antiShine * 0.90) * specGate * skinMask * masterMix;
                float  softPeak   = (peak > 0.24) ? (0.24 + (peak - 0.24) * 0.42) : peak;
                float3 shoulderCol = resLin * (softPeak / max(peak, 1e-4));
                float3 targetCol   = lerp(shoulderCol, min(resLin, lowLin * 1.02), 0.52);
                // Keep subtle warm chroma so matte skin never looks grey/chalky
                float  tLum = Luma(targetCol);
                targetCol = max(lerp(float3(tLum, tLum, tLum), targetCol, 1.12), 0.0);
                resLin = lerp(resLin, targetCol, matteAmt);
            }

            if (skinWarmth > 1e-4)
            {
                // Physically low-frequency subsurface scatter (driven by lowLin beneath epidermis -> zero wet-ripple accentuation!)
                float  lowLum = Luma(lowLin);
                float  sssBand = smoothstep(0.02, 0.30, lowLum) * (1.0 - smoothstep(0.58, 0.96, lowLum));
                float3 peachScatter = float3(1.00, 0.46, 0.32) * (lowLin * 0.95 + 0.055);
                resLin += peachScatter * (sssBand * skinWarmth * 0.62 * skinMask * masterMix);
            }

            res = LinearToSRGB(saturate(resLin));
        }

        // 3. Re-inject original specular highlights cleanly (100% crisp wet-skin shine at Anti-Shine = 0, smoothly tamed as Anti-Shine rises)
        float specKeep = 1.0 - saturate(antiShine * 0.92) * skinMask * masterMix;
        res = saturate(res + specResidual * specKeep);

        return res;
    }

    float4 PS_LensFinish(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

        // Engine v2.0 Phase 4: Live Pre-Tonemap HDR Inspector (works even if grading is OFF)
        [branch]
        if (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)
        {
            float3 hdrRaw = SampleSafeHdrScene(uv);
            if (HCB_HdrInspector == 2)
                return float4(LinearToSRGB(saturate(TonemapAgX(hdrRaw))), 1.0);

            float peak = max(hdrRaw.r, max(hdrRaw.g, hdrRaw.b));
            float3 gray = dot(origSRGB, float3(0.299, 0.587, 0.114)).xxx * 0.42;
            if (peak <= 1.0)
                return float4(gray, 1.0);
            float3 heat = (peak < 2.0)
                ? lerp(float3(0.10, 0.88, 1.00), float3(1.00, 0.82, 0.14), saturate(peak - 1.0))
                : lerp(float3(1.00, 0.82, 0.14), float3(1.00, 0.16, 0.86), saturate((peak - 2.0) * 0.5));
            return float4(lerp(gray, heat, 0.85), 1.0);
        }

        // Zero-cost passthrough when Color Studio is offline or disabled
        [branch]
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4)
            return float4(origSRGB, 1.0);

        int   splitMode    = HCB_ModesInt.x;
        bool  showClipping = (HCB_ModesInt.y != 0);
        float splitPos     = HCB_DiagFloat.x;

        [branch]
        if (splitMode > 0)
        {
            float splitCoord = (splitMode == 1) ? uv.x :
                               (splitMode == 2) ? uv.y :
                               (uv.x + uv.y) * 0.5;
            float lineThick = (splitMode == 2) ? (ReShade::PixelSize.y * 1.5) : (ReShade::PixelSize.x * 1.5);
            if (abs(splitCoord - splitPos) < lineThick)
                return float4(0.96, 0.96, 0.96, 1.0);
            if (splitCoord < splitPos)
                return float4(origSRGB, 1.0);
        }

        float3 finalCol = tex2Dlod(sGraded, float4(uv, 0.0, 0.0)).rgb;

        // Stage 9B: G-Buffer Portrait & Skin Retouching (Frequency Separation; 0% cost when OFF)
        [branch]
        if ((HCB_Skin0.x > 1e-4 || HCB_Skin0.z > 1e-4 || HCB_Skin0.w > 1e-4 || HCB_SkinDebug != 0) && HCB_Bloom1.w < 0.5)
        {
            finalCol = ApplyPortraitSkinRetouch(uv, finalCol);
            if (HCB_SkinDebug != 0)
                return float4(finalCol, 1.0);
        }

        // Stage 10: Edge-Aware Anti-Aliasing (Luma + Depth) & Halo-Free Micro-Sharpening (CAS)
        int   aaMode      = HCB_FinishInt.z;
        bool  aaDebug     = (HCB_FinishInt.w != 0);
        float aaStrength  = HCB_Finish0.z;
        float aaSharpness = HCB_Finish0.w;
        float aaThreshold = HCB_Finish1.w;
        [branch]
        if (aaMode > 0 && HCB_Bloom1.w < 0.5)
        {
            finalCol = ApplyEdgeAwareAAAndCas(uv, finalCol, aaMode, aaStrength, aaThreshold, aaSharpness, aaDebug);
            if (aaDebug)
                return float4(finalCol, 1.0);
        }

        // Spectral Prism Chromatic Aberration (skipped completely when CA == 0 or Bloom Debug is active)
        [branch]
        if (abs(HCB_CA0.x) > 1e-4 && HCB_Bloom1.w < 0.5)
            finalCol = ApplySpectralChromaticAberration(uv, finalCol);

        // Stage 12A: Black Pro-Mist Diffusion (2-pass smooth Gaussian; 0% cost when Strength == 0)
        [branch]
        if (HCB_OptFinish0.x > 1e-4 && HCB_Bloom1.w < 0.5)
            finalCol = ApplyBlackProMist(uv, finalCol, HCB_OptFinish0.x);

        // Stage 12B: Anamorphic Lens Streak (2-pass 255-tap continuous flare; 0% cost when Strength == 0)
        [branch]
        if (HCB_OptFinish0.z > 1e-4 && HCB_Bloom1.w < 0.5)
            finalCol = ApplyAnamorphicStreak(uv, finalCol, HCB_OptFinish0.z, HCB_OptFinish1.yzw);

        // Stage 13: Procedural Analog Light Leaks & Crystal Prism (applied before Film Grain; 0% cost when Off)
        [branch]
        if (HCB_Leak0.x > 1e-4 && HCB_Leak0.y > 0.5 && HCB_Bloom1.w < 0.5)
            finalCol = ApplyAnalogLightLeaks(uv, finalCol, HCB_Leak0.x, HCB_Leak0.y, HCB_Leak0.z, HCB_Leak0.w);

        // Stage 11: Organic Film Grain (applied after AA, CA, Optical Finish & Light Leaks so grain stays crisp; 0% cost when Amount == 0)
        [branch]
        if (HCB_Grain0.x > 1e-4 && HCB_Bloom1.w < 0.5)
            finalCol = ApplyOrganicFilmGrain(finalCol, pos.xy, HCB_Grain0.x, HCB_Grain0.y, HCB_Grain0.z, HCB_Grain0.w);

        // Single 8-bit Triangular IGN Dithering pass at the very end of the 32-bit pipeline
        [branch]
        if (HCB_DiagFloat.w > 0.5)
            finalCol = ApplyTriangularDither(finalCol, pos.xy);

        // Optional Clipping Warning Overlay
        [branch]
        if (showClipping)
        {
            float clipSh = HCB_DiagFloat.y;
            float clipHi = HCB_DiagFloat.z;
            float lumF   = Luma(finalCol);
            float maxF   = max(max(finalCol.r, finalCol.g), finalCol.b);
            float minF   = min(min(finalCol.r, finalCol.g), finalCol.b);

            if (maxF >= (1.0 - clipHi) || lumF >= (1.0 - clipHi))
                finalCol = float3(1.0, 0.12, 0.12);
            else if (minF <= clipSh && lumF <= clipSh * 2.0)
                finalCol = float3(0.08, 0.45, 1.0);
        }

        return float4(finalCol, 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Lumia_ColorStudio <
    ui_label = "Lumia Color Studio v1.3.8 (Optical PSF Bloom + Skin Retouching + Pro-Mist + Anamorphic + Grain)";
    ui_tooltip = "100% Plugin-Driven Universal Camera ISP, Solaris-Class 6-Mip HDR Bloom, 7-Tap Spectral Chromatic Aberration & 32-bit Color Grading Engine controlled via /lumia. Supports Native Pre-Tonemap HDR, Object Masking, and zero-cost passthrough when disabled.";
>
{
    pass ClarityH
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ClarityH;
        RenderTarget = LumiaColorStudio::TexClarityH;
    }
    pass ClarityV
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ClarityV;
        RenderTarget = LumiaColorStudio::TexClarityV;
    }
    pass BloomPrefilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomPrefilter;
        RenderTarget = LumiaColorStudio::TexBloomM0;
    }
    pass BloomDown1
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomDown1;
        RenderTarget = LumiaColorStudio::TexBloomM1;
    }
    pass BloomDown2
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomDown2;
        RenderTarget = LumiaColorStudio::TexBloomM2;
    }
    pass BloomDown3
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomDown3;
        RenderTarget = LumiaColorStudio::TexBloomM3;
    }
    pass BloomDown4
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomDown4;
        RenderTarget = LumiaColorStudio::TexBloomM4;
    }
    pass BloomDown5
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomDown5;
        RenderTarget = LumiaColorStudio::TexBloomM5;
    }
    pass BloomUp4
    {
        VertexShader       = PostProcessVS;
        PixelShader        = LumiaColorStudio::PS_BloomUp4;
        RenderTarget       = LumiaColorStudio::TexBloomM4;
        BlendEnable        = true;
        SrcBlend           = SRCALPHA;
        DestBlend          = INVSRCALPHA;
        ClearRenderTargets = false;
    }
    pass BloomUp3
    {
        VertexShader       = PostProcessVS;
        PixelShader        = LumiaColorStudio::PS_BloomUp3;
        RenderTarget       = LumiaColorStudio::TexBloomM3;
        BlendEnable        = true;
        SrcBlend           = SRCALPHA;
        DestBlend          = INVSRCALPHA;
        ClearRenderTargets = false;
    }
    pass BloomUp2
    {
        VertexShader       = PostProcessVS;
        PixelShader        = LumiaColorStudio::PS_BloomUp2;
        RenderTarget       = LumiaColorStudio::TexBloomM2;
        BlendEnable        = true;
        SrcBlend           = SRCALPHA;
        DestBlend          = INVSRCALPHA;
        ClearRenderTargets = false;
    }
    pass BloomUp1
    {
        VertexShader       = PostProcessVS;
        PixelShader        = LumiaColorStudio::PS_BloomUp1;
        RenderTarget       = LumiaColorStudio::TexBloomM1;
        BlendEnable        = true;
        SrcBlend           = SRCALPHA;
        DestBlend          = INVSRCALPHA;
        ClearRenderTargets = false;
    }
    pass BloomUp0
    {
        VertexShader       = PostProcessVS;
        PixelShader        = LumiaColorStudio::PS_BloomUp0;
        RenderTarget       = LumiaColorStudio::TexBloomM0;
        BlendEnable        = true;
        SrcBlend           = SRCALPHA;
        DestBlend          = INVSRCALPHA;
        ClearRenderTargets = false;
    }
    pass ColorStudio
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ColorStudio;
        RenderTarget = LumiaColorStudio::TexGraded;
    }
    pass ProMistH
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ProMistH;
        RenderTarget = LumiaColorStudio::TexProMistH;
    }
    pass ProMistV
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ProMistV;
        RenderTarget = LumiaColorStudio::TexProMistV;
    }
    pass StreakH1
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_StreakH1;
        RenderTarget = LumiaColorStudio::TexStreakA;
    }
    pass StreakH2
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_StreakH2;
        RenderTarget = LumiaColorStudio::TexStreakB;
    }
    pass LensFinish
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_LensFinish;
    }
}
