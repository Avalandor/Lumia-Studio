// ============================================================================
//  Lumia_ColorStudio.fx  (v1.2.1)
//  @version 1.1.1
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
uniform int4   HCB_FinishInt      < hidden = true; > = int4(0, 0, 0, 0);             // enableUserHSL, tonemapMode, 0, 0
uniform float4 HCB_Finish0        < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);   // tonemapBlend, softLightOpacity, 0, 0
uniform float4 HCB_Finish1        < hidden = true; > = float4(0.0, 0.0, 1.0, 0.0);   // slShadowProt, slHighlightProt, slChromaCtrl, 0
uniform float4 HCB_UserHSL[HCS_CALIB_BANDS] < hidden = true; >;                      // (hue, sat, lum, 0)

// Stage 5 — Baked 65-Step Spline Curve LUT (R, G, B, Master)
uniform float4 HCB_CurveLUT[HCS_CURVE_STEPS] < hidden = true; >;

// Engine v2.0 Phase 4 — Native Pre-Tonemap Linear HDR Scene (bound by Bridge v1.6.6+)
uniform int    HCB_HasHdrScene  < hidden = true; > = 0; // 1 when HS_HDR_SCENE is live
uniform int    HCB_HdrInspector < hidden = true; > = 0; // 0=Off, 1=HDR Heatmap (>1.0), 2=Raw Linear HDR Preview

// Object / Subject Depth Masking
uniform float4 HCB_Mask0        < hidden = true; > = float4(0.0, 3.0, 1.2, 0.35);  // mode (0=Off,1=Subject,2=Background), depthM, zoneM, featherM
uniform float4 HCB_Mask1        < hidden = true; > = float4(0.0, 0.0, 0.0, 120.0); // bgSat (-1=B&W..0.5), bgExpEV (-3..1.5), showOverlay, farM

// Solaris-Class 6-Mip HDR Bloom & Spectral Chromatic Aberration
uniform float4 HCB_Bloom0       < hidden = true; > = float4(0.0, 0.35, 0.0, 1.0);  // intensity, threshold, exposure, radius
uniform float4 HCB_Bloom1       < hidden = true; > = float4(1.15, 0.65, 0.0, 0.0); // saturation, softKnee, blendMode (0=FilmicHDR,1=DreamyScreen), showBloomOnly
uniform float4 HCB_Bloom2       < hidden = true; > = float4(1.0, 1.0, 1.0, 1.0);   // tintR, tintG, tintB, hdrBoost
uniform float4 HCB_CA0          < hidden = true; > = float4(0.0, 0.0, 0.35, 1.0);  // strength (-1..1), mode (0=RadialPrism,1=Anamorphic,2=ClassicRGB), edgeFalloff, fringeSat

namespace LumiaColorStudio
{
    // ========================================================================
    //  TEXTURES & SAMPLERS (Clarity + 6-Mip Solaris HDR Bloom + Lens Finish)
    // ========================================================================
    texture TexClarityH { Width = HCS_HALF_W; Height = HCS_HALF_H; Format = RG16F; };
    texture TexClarityV { Width = HCS_HALF_W; Height = HCS_HALF_H; Format = R16F;  };

    sampler sClarityH { Texture = TexClarityH; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sClarityV { Texture = TexClarityV; AddressU = CLAMP; AddressV = CLAMP; };

    // 6-Level RGBA16F Bloom Downsample Pyramid (1/2 -> 1/64)
    texture TexBloomM0 { Width = HCS_B0_W; Height = HCS_B0_H; Format = RGBA16F; };
    texture TexBloomM1 { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexBloomM2 { Width = HCS_B2_W; Height = HCS_B2_H; Format = RGBA16F; };
    texture TexBloomM3 { Width = HCS_B3_W; Height = HCS_B3_H; Format = RGBA16F; };
    texture TexBloomM4 { Width = HCS_B4_W; Height = HCS_B4_H; Format = RGBA16F; };
    texture TexBloomM5 { Width = HCS_B5_W; Height = HCS_B5_H; Format = RGBA16F; };

    // Progressive Tent Upsample Chain (1/32 -> 1/2)
    texture TexBloomU4 { Width = HCS_B4_W; Height = HCS_B4_H; Format = RGBA16F; };
    texture TexBloomU3 { Width = HCS_B3_W; Height = HCS_B3_H; Format = RGBA16F; };
    texture TexBloomU2 { Width = HCS_B2_W; Height = HCS_B2_H; Format = RGBA16F; };
    texture TexBloomU1 { Width = HCS_B1_W; Height = HCS_B1_H; Format = RGBA16F; };
    texture TexBloomU0 { Width = HCS_B0_W; Height = HCS_B0_H; Format = RGBA16F; };

    sampler sBloomM0 { Texture = TexBloomM0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM1 { Texture = TexBloomM1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM2 { Texture = TexBloomM2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM3 { Texture = TexBloomM3; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM4 { Texture = TexBloomM4; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomM5 { Texture = TexBloomM5; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    sampler sBloomU4 { Texture = TexBloomU4; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomU3 { Texture = TexBloomU3; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomU2 { Texture = TexBloomU2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomU1 { Texture = TexBloomU1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };
    sampler sBloomU0 { Texture = TexBloomU0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    // Post-Grading Intermediate Buffer for Spectral Lens Chromatic Aberration & Split/Dither Finishing
    texture TexGraded { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA8; };
    sampler sGraded   { Texture = TexGraded; AddressU = CLAMP; AddressV = CLAMP; MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT; };

    texture TexHSHdrScene : HS_HDR_SCENE;
    sampler sHSHdrScene
    {
        Texture = TexHSHdrScene;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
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
        return lerp(c * 12.92, 1.055 * pow(c, 1.0 / 2.4) - 0.055, step(0.0031308, c));
    }

    float SafeCbrt(float x)
    {
        return sign(x) * pow(abs(x), 1.0 / 3.0);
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
        return pow(max(Luma(SRGBToLinear(srgb)), 0.0), 1.0 / 3.0);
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
    float3 ApplyLensMicroContrast(float2 uv, float3 linColor, float strength)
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

        float lumC = Luma(linColor);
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
        if (dot(abs(shTint), float3(1.0, 1.0, 1.0)) > 1e-4 || dot(abs(hiTint), float3(1.0, 1.0, 1.0)) > 1e-4)
        {
            float y = saturate(Luma(c));
            float shM = pow(1.0 - y, 2.2);
            float hiM = pow(y, 1.6);
            c = max(c + shTint * shM * 0.35 + hiTint * hiM * 0.35, 0.0);
        }

        // 6. Sensor C1-Smooth Knee Highlight Roll-Off, Highlight Desat & Shadow Toe
        float kneeStart   = clamp(HCB_CamTone.x, 0.25, 0.95);
        float rollOff     = max(HCB_CamTone.y, 0.0);
        float hiDesat     = saturate(HCB_CamTone.z);
        float shadowToe   = HCB_CamTone.w;

        if (abs(shadowToe) > 1e-4)
        {
            float y = saturate(Luma(c));
            float toeM = pow(1.0 - y, 3.0);
            c = max(c + shadowToe * toeM * 0.12, 0.0);
        }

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
        return pow(saturate(val), 2.2);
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
        if (HCB_Active != 1 || abs(HCB_Prim2.y) < 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
            discard;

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
        if (HCB_Active != 1 || abs(HCB_Prim2.y) < 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
            discard;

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
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0))
            discard;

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

    float4 PS_BloomDown1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        return float4(Downsample13Tap(sBloomM0, uv, float2(1.0 / float(HCS_B0_W), 1.0 / float(HCS_B0_H))), 1.0);
    }

    float4 PS_BloomDown2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        return float4(Downsample13Tap(sBloomM1, uv, float2(1.0 / float(HCS_B1_W), 1.0 / float(HCS_B1_H))), 1.0);
    }

    float4 PS_BloomDown3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        return float4(Downsample13Tap(sBloomM2, uv, float2(1.0 / float(HCS_B2_W), 1.0 / float(HCS_B2_H))), 1.0);
    }

    float4 PS_BloomDown4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        return float4(Downsample13Tap(sBloomM3, uv, float2(1.0 / float(HCS_B3_W), 1.0 / float(HCS_B3_H))), 1.0);
    }

    float4 PS_BloomDown5(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        return float4(Downsample13Tap(sBloomM4, uv, float2(1.0 / float(HCS_B4_W), 1.0 / float(HCS_B4_H))), 1.0);
    }

    float4 PS_BloomUp4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = clamp(0.18 + radius * 0.42, 0.16, 0.92);
        float spread  = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        float3 fine   = tex2Dlod(sBloomM4, float4(uv, 0.0, 0.0)).rgb;
        float3 coarse = Upsample9TapTent(sBloomM5, uv, float2(1.0 / float(HCS_B5_W), 1.0 / float(HCS_B5_H)), spread);
        return float4(lerp(fine, coarse, scatter), 1.0);
    }

    float4 PS_BloomUp3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = clamp(0.18 + radius * 0.42, 0.16, 0.92);
        float spread  = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        float3 fine   = tex2Dlod(sBloomM3, float4(uv, 0.0, 0.0)).rgb;
        float3 coarse = Upsample9TapTent(sBloomU4, uv, float2(1.0 / float(HCS_B4_W), 1.0 / float(HCS_B4_H)), spread);
        return float4(lerp(fine, coarse, scatter), 1.0);
    }

    float4 PS_BloomUp2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = clamp(0.18 + radius * 0.42, 0.16, 0.92);
        float spread  = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        float3 fine   = tex2Dlod(sBloomM2, float4(uv, 0.0, 0.0)).rgb;
        float3 coarse = Upsample9TapTent(sBloomU3, uv, float2(1.0 / float(HCS_B3_W), 1.0 / float(HCS_B3_H)), spread);
        return float4(lerp(fine, coarse, scatter), 1.0);
    }

    float4 PS_BloomUp1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = clamp(0.18 + radius * 0.42, 0.16, 0.92);
        float spread  = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        float3 fine   = tex2Dlod(sBloomM1, float4(uv, 0.0, 0.0)).rgb;
        float3 coarse = Upsample9TapTent(sBloomU2, uv, float2(1.0 / float(HCS_B2_W), 1.0 / float(HCS_B2_H)), spread);
        return float4(lerp(fine, coarse, scatter), 1.0);
    }

    float4 PS_BloomUp0(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HCB_Active != 1 || HCB_Bloom0.x <= 1e-4 || (HCB_HasHdrScene != 0 && HCB_HdrInspector > 0)) discard;
        float radius  = clamp(HCB_Bloom0.w, 0.1, 2.0);
        float scatter = clamp(0.18 + radius * 0.42, 0.16, 0.92);
        float spread  = clamp(0.75 + radius * 0.55, 0.65, 1.85);
        float3 fine   = tex2Dlod(sBloomM0, float4(uv, 0.0, 0.0)).rgb;
        float3 coarse = Upsample9TapTent(sBloomU1, uv, float2(1.0 / float(HCS_B1_W), 1.0 / float(HCS_B1_H)), spread);
        return float4(lerp(fine, coarse, scatter), 1.0);
    }

    // ========================================================================
    //  PASS 3 — UNIFIED 32-BIT FLOAT COLOR STUDIO PIPELINE (Renders to TexGraded)
    // ========================================================================
    float4 PS_ColorStudio(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // Zero-cost discard when disabled or HDR Inspector is active (handled directly in PS_LensFinish)
        if ((HCB_HasHdrScene != 0 && HCB_HdrInspector > 0) || HCB_Active != 1 || HCB_MasterStrength <= 1e-4)
            discard;

        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

        int   splitMode       = HCB_ModesInt.x;
        int   curveMode       = HCB_ModesInt.z;
        int   masterBlendMode = HCB_ModesInt.w;
        float splitPos        = HCB_DiagFloat.x;

        // Safe margin early-skip on the "Before" side (keeps 4% margin so Spectral CA never reads stale pixels at the seam)
        if (splitMode > 0)
        {
            float splitCoord = (splitMode == 1) ? uv.x :
                               (splitMode == 2) ? uv.y :
                               (uv.x + uv.y) * 0.5;
            if (splitCoord < (splitPos - 0.04))
                return float4(origSRGB, 1.0);
        }

        // Convert to Linear sRGB (IEC 61966-2-1)
        float3 c = SRGBToLinear(origSRGB);

        // Engine v2.0 Phase 4: True Pre-Tonemap HDR Highlight Recovery
        // Restores unclipped >1.0 linear HDR headroom before Exposure, Highlights & Filmic Tonemap
        // without altering neutral [0..1] pixels or overriding StudioLight/SSGI!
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
        if (bloomIntensity > 1e-4)
        {
            float3 bloomCol = tex2Dlod(sBloomU0, float4(uv, 0.0, 0.0)).rgb;

            // Optional Solaris Bloom Buffer Debug Preview
            if (HCB_Bloom1.w > 0.5)
                return float4(LinearToSRGB(saturate(TonemapAgX(bloomCol * bloomIntensity))), 1.0);

            if (HCB_Bloom1.z < 0.5)
            {
                // Mode 0: Filmic HDR Add (enters Camera ISP & AgX/ACES Tonemap physically)
                c += bloomCol * (bloomIntensity * 0.85);
            }
            else
            {
                // Mode 1: Dreamy Soft Screen (Solaris-style atmospheric wrap without harsh highlight clipping)
                float3 b = bloomCol * (bloomIntensity * 0.95);
                c = c + b * rcp(1.0 + c * 1.15);
            }
        }

        // --------------------------------------------------------------------
        //  STAGE 1A: OPTICAL LENS CHARACTER (Linear Space before Sensor Curve)
        // --------------------------------------------------------------------
        float microContrast = HCB_CamOptics.x;
        float vigStrength   = HCB_CamOptics.y;
        float vigRadius     = max(HCB_CamOptics.z, 0.15);
        float halStrength   = HCB_CamOptics.w;

        if (microContrast > 0.001)
            c = ApplyLensMicroContrast(uv, c, microContrast);

        if (halStrength > 0.001)
        {
            float3 halTint = float3(HCB_CamHal0.z, HCB_CamHal0.w, HCB_CamHal1.w);
            float3 hal = SampleOpticalHalation(uv, pos.xy, HCB_CamHal0.x, max(HCB_CamHal0.y, 0.25), halTint);
            c += hal * halStrength * 0.68;
        }

        if (vigStrength > 0.001)
        {
            float2 d = (uv - 0.5) * float2(BUFFER_WIDTH * BUFFER_RCP_HEIGHT, 1.0);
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

        if (abs(contrast) > 1e-4)
        {
            float pivotLin = pow(clamp(pivot, 0.05, 0.85), 2.2);
            float slope = exp2(contrast * 1.15);
            c = pivotLin * pow(max(c / max(pivotLin, 1e-4), 1e-6), slope);
        }

        if (abs(highlights) > 1e-4 || abs(shadows) > 1e-4 || abs(whites) > 1e-4 || abs(blacks) > 1e-4)
        {
            float y = Luma(c);
            float p = pow(saturate(y), 1.0 / 2.2);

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

        if (abs(clarity) > 1e-4 || abs(vibrance) > 1e-4 || abs(saturation) > 1e-4)
        {
            float3 lab = LinearSRGBToOklab(c);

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

        if (curveLutReady && (curveMode == 1 || curveMode == 2))
        {
            srgbCur.r = SampleCurve65(srgbCur.r).r;
            srgbCur.g = SampleCurve65(srgbCur.g).g;
            srgbCur.b = SampleCurve65(srgbCur.b).b;
        }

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
        if (slOpacity > 1e-4)
        {
            srgbCur = ApplyPhotoshopSoftLight(srgbCur, slOpacity, HCB_Finish1.x, HCB_Finish1.y, HCB_Finish1.z);
        }

        float3 gradedCol = saturate(lerp(origSRGB, srgbCur, saturate(HCB_MasterStrength)));
        float3 finalCol = gradedCol;

        // Optional Object / Subject Depth Masking (0=Off, 1=Subject Only, 2=Background Only)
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
        float  aspect  = float(BUFFER_WIDTH) * BUFFER_RCP_HEIGHT;
        float2 aspectD = delta * float2(aspect, 1.0);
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

    float4 PS_LensFinish(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

        // Engine v2.0 Phase 4: Live Pre-Tonemap HDR Inspector (works even if grading is OFF)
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
        if (HCB_Active != 1 || HCB_MasterStrength <= 1e-4)
            return float4(origSRGB, 1.0);

        int   splitMode    = HCB_ModesInt.x;
        bool  showClipping = (HCB_ModesInt.y != 0);
        float splitPos     = HCB_DiagFloat.x;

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

        // Spectral Prism Chromatic Aberration (skipped completely when CA == 0 or Bloom Debug is active)
        if (abs(HCB_CA0.x) > 1e-4 && HCB_Bloom1.w < 0.5)
            finalCol = ApplySpectralChromaticAberration(uv, finalCol);

        // Single 8-bit Triangular IGN Dithering pass at the very end of the 32-bit pipeline
        if (HCB_DiagFloat.w > 0.5)
            finalCol = ApplyTriangularDither(finalCol, pos.xy);

        // Optional Clipping Warning Overlay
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
    ui_label = "Lumia Color Studio v1.1.1 (Plugin-Driven + Solaris HDR Bloom + Spectral CA)";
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
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomUp4;
        RenderTarget = LumiaColorStudio::TexBloomU4;
    }
    pass BloomUp3
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomUp3;
        RenderTarget = LumiaColorStudio::TexBloomU3;
    }
    pass BloomUp2
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomUp2;
        RenderTarget = LumiaColorStudio::TexBloomU2;
    }
    pass BloomUp1
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomUp1;
        RenderTarget = LumiaColorStudio::TexBloomU1;
    }
    pass BloomUp0
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_BloomUp0;
        RenderTarget = LumiaColorStudio::TexBloomU0;
    }
    pass ColorStudio
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_ColorStudio;
        RenderTarget = LumiaColorStudio::TexGraded;
    }
    pass LensFinish
    {
        VertexShader = PostProcessVS;
        PixelShader  = LumiaColorStudio::PS_LensFinish;
    }
}
