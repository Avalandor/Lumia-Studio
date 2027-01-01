using System.Numerics;
using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCBridgeDataV1
{
    // Header & Control (32 bytes)
    public uint Magic;             // 'HCL1'
    public uint Version;           // 1
    public uint Sequence;          // Heartbeat
    public uint Active;            // 0 = Off/Passthrough, 1 = Active

    public uint CurveSequence;     // Increments only when CurveLUT changes
    public uint RequestEnableSeq;  // 1-Click Enable ReShade + Lumia_ColorStudio
    public float MasterStrength;
    public float Pad0;

    // Diagnostics & Mode Flags (32 bytes)
    public int SplitMode;
    public int ShowClipping;
    public int CurveMode;
    public int MasterBlendMode;

    public float SplitPos;
    public float ClipShadow;
    public float ClipHighlight;
    public int EnableDither;

    // Stage 1 — Data-Driven Universal Camera ISP (240 bytes)
    public fixed float CamMat0[4];
    public fixed float CamMat1[4];
    public fixed float CamMat2[4];
    public fixed float CamTone[4];
    public fixed float CamBW[4];
    public fixed float CamOptics[4];
    public fixed float CamHal0[4];
    public fixed float CamHal1[4];
    public fixed float CamTint[4];
    public fixed float CamCalib[24]; // 6 * 4

    // Stage 2 — Primary Grading & Clarity (48 bytes)
    public fixed float Prim0[4];
    public fixed float Prim1[4];
    public fixed float Prim2[4];

    // Stage 3 & 4 — 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light (176 bytes)
    public fixed float WheelLift[4];
    public fixed float WheelGamma[4];
    public fixed float WheelGain[4];

    public int EnableUserHSL;
    public int TonemapMode;
    public float TonemapBlend;
    public float SoftLightOpacity;

    public fixed float SoftLightCfg[4];
    public fixed float UserHSL[24]; // 6 * 4

    // Stage 5 — Baked Freehand Spline Curve LUT (1,040 bytes)
    public fixed float CurveLUT[260]; // 65 * 4

    // Stage 6 — Solaris-Class 6-Mip HDR Bloom & Spectral Chromatic Aberration (64 bytes)
    public fixed float Bloom0[4];     // intensity, threshold, exposure, radius
    public fixed float Bloom1[4];     // saturation, softKnee, blendMode, showBloomOnly
    public fixed float Bloom2[4];     // tintR, tintG, tintB, hdrBoost
    public fixed float CA0[4];        // strength, mode, edgeFalloff, fringeSat

    // Stage 7 — Organic Film Grain (16 bytes)
    public fixed float Grain0[4];     // amount, size, colorChroma, highlightProtect (+10 if animated 24fps)

    // Stage 8 — Cinematic Optical Finish: Black Pro-Mist & Anamorphic Streak (32 bytes)
    public fixed float OptFinish0[4]; // proMistStrength, proMistSpread, streakStrength, streakLength
    public fixed float OptFinish1[4]; // streakThreshold, streakTintR, streakTintG, streakTintB

    // Stage 9 — Procedural Analog Light Leaks & Crystal Prism (16 bytes)
    public fixed float Leak0[4];      // intensity, style (0..3), angleDeg (0..360), spread (0.15..1)
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HCBridgeStatusV1
{
    public uint Magic;            // 'HCS1'
    public uint Version;          // 1
    public uint BridgeHeartbeat;
    public uint ShaderState;      // 0 = Not Found, 1 = Loaded Disabled, 2 = Loaded & Enabled
    public uint EffectsEnabled;   // 0 = Global Off, 1 = On
    public uint BridgeVersion;    // 10300 = v1.3.0
    public uint HasUniforms;      // 0/1
    public uint Pad;
}

public enum ColorConnectionStatus
{
    BridgeNotInstalled,
    ReShadeEffectsOff,
    ShaderNotFound,
    ShaderDisabled,
    ConnectedAndEnabled,
}

public sealed unsafe class ColorBridgeIpc : BridgeChannelBase<HCBridgeDataV1, HCBridgeStatusV1>
{
    public const uint IpcMagic = 0x48434C36u;     // 'HCL6'
    public const uint IpcVersion = 6u;
    public static string IpcMapName { get; } = $@"Local\LumiaColorIPC_v6_{Environment.ProcessId}";

    private const uint StatusMagic = 0x48435332u;  // 'HCS2'
    private const uint StatusVersion = 2u;
    private static readonly string StatusMapName = $@"Local\LumiaColorStatus_v2_{Environment.ProcessId}";

    public ColorBridgeIpc()
        : base(
            IpcMapName, IpcMagic, IpcVersion, BridgeAbiContract.HCBridgeDataV1Size,
            StatusMapName, StatusMagic, StatusVersion, BridgeAbiContract.HCBridgeStatusV1Size,
            readWriteDataView: true)
    {
    }

    public void Publish(ColorState state, bool active, uint requestEnableSeq, float trackedSubjectMeters = 3.0f, float effectiveStreakAngleDeg = 0f)
    {
        if (!IsReady) return;
        var look = state.ActiveLook;
        var cam = look.Camera;

        HCBridgeDataV1 data = default;
        data.Active           = active ? 1u : 0u;
        data.CurveSequence    = state.CurveSequence;
        data.RequestEnableSeq = requestEnableSeq;
        data.MasterStrength   = Math.Clamp(look.MasterStrength, 0f, 1f);
        data.Pad0             = 0f; // Dedicated to Object/Subject Masking below (Base 3D LUT strength travels via HSColorLutIpcV1.Active)

        data.SplitMode        = state.SplitMode;
        data.ShowClipping     = state.ShowClipping ? 1 : 0;
        data.CurveMode        = look.CurveMode;
        data.MasterBlendMode  = look.MasterBlendMode;
        data.SplitPos         = Math.Clamp(state.SplitPos, 0f, 1f);
        data.ClipShadow       = state.ClipShadow;
        data.ClipHighlight    = state.ClipHighlight;

        // Zero-ABI-break bit-packing in EnableDither (int32):
        // bit 0 = EnableDithering, bits 1..7 = SkinSmooth (0..100), bits 8..14 = SkinTexturePreserve (0..100),
        // bits 15..21 = SkinWarmth (0..100), bits 22..28 = SkinAntiShine (0..100),
        // bit 29 = SkinDebugMask, bit 30 = sentinel flag (1 = explicit skin payload)
        uint skinSmoothQ = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.SkinSmooth, 0f, 1f) * 100f), 0, 100);
        uint skinTexQ    = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.SkinTexturePreserve, 0f, 1f) * 100f), 0, 100);
        uint skinWarmQ   = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.SkinWarmth, 0f, 1f) * 100f), 0, 100);
        uint skinShineQ  = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.SkinAntiShine, 0f, 1f) * 100f), 0, 100);
        uint packedDitherSkin = (look.EnableDithering ? 1u : 0u)
                              | ((skinSmoothQ & 0x7Fu) << 1)
                              | ((skinTexQ & 0x7Fu) << 8)
                              | ((skinWarmQ & 0x7Fu) << 15)
                              | ((skinShineQ & 0x7Fu) << 22)
                              | (look.SkinDebugMask ? (1u << 29) : 0u)
                              | (1u << 30);
        data.EnableDither     = unchecked((int)packedDitherSkin);

        // Stage 1: Camera ISP
        Set4(data.CamMat0, cam.MatrixRow0.X, cam.MatrixRow0.Y, cam.MatrixRow0.Z, look.ProfileStrength);
        Set4(data.CamMat1, cam.MatrixRow1.X, cam.MatrixRow1.Y, cam.MatrixRow1.Z, cam.SkinProtect);
        Set4(data.CamMat2, cam.MatrixRow2.X, cam.MatrixRow2.Y, cam.MatrixRow2.Z, cam.ColorDensity);
        Set4(data.CamTone, cam.KneeStart, cam.RollOffStrength, cam.HighlightDesat, cam.ShadowToe);
        Set4(data.CamBW,   cam.BWStrength, cam.BWMix.X, cam.BWMix.Y, cam.BWMix.Z);
        Set4(data.CamOptics, cam.MicroContrast, cam.VignetteStrength, cam.VignetteRadius, cam.HalationStrength);
        Set4(data.CamHal0, cam.HalationThreshold, cam.HalationRadius, cam.HalationTint.X, cam.HalationTint.Y);
        Set4(data.CamHal1, cam.ShadowTint.X, cam.ShadowTint.Y, cam.ShadowTint.Z, cam.HalationTint.Z);
        Set4(data.CamTint, cam.HighlightTint.X, cam.HighlightTint.Y, cam.HighlightTint.Z, cam.CamSatScale);

        // Zero-ABI-break packing in CamCalib[0..5][3]:
        // [0..4] = Stage 10 Anti-Aliasing + CAS Micro-Sharpening
        // [5]    = Optical Convolution PSF (24-bit exact integer inside float32:
        //          bits 0..6 = convCore, bits 7..13 = starStrength, bits 14..15 = starBlades, bits 16..22 = chromaDisp, bit 23 = sentinel)
        uint psfCoreQ   = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.BloomConvCore, 0f, 1f) * 100f), 0, 100);
        uint psfStarQ   = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.BloomStarStrength, 0f, 1f) * 100f), 0, 100);
        uint psfBladesQ = (uint)Math.Clamp(look.BloomStarBlades, 0, 3);
        uint psfChromaQ = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(look.BloomChromaDispersion, 0f, 1f) * 100f), 0, 100);
        uint psfPacked  = (1u << 23)
                        | (psfCoreQ & 0x7Fu)
                        | ((psfStarQ & 0x7Fu) << 7)
                        | ((psfBladesQ & 0x3u) << 14)
                        | ((psfChromaQ & 0x7Fu) << 16);

        float[] aaPacked =
        [
            Math.Clamp(look.AaMode, 0, 2),
            Math.Clamp(look.AaStrength, 0f, 1f),
            Math.Clamp(look.AaThreshold, 0.02f, 0.25f),
            Math.Clamp(look.AaSharpness, 0f, 1f),
            look.AaDebugEdges ? 1f : 0f,
            (float)psfPacked,
        ];
        for (int i = 0; i < 6; i++)
        {
            Vector3 cb = (cam.CalibBands != null && i < cam.CalibBands.Length) ? cam.CalibBands[i] : Vector3.Zero;
            data.CamCalib[i * 4 + 0] = cb.X;
            data.CamCalib[i * 4 + 1] = cb.Y;
            data.CamCalib[i * 4 + 2] = cb.Z;
            data.CamCalib[i * 4 + 3] = aaPacked[i];
        }

        // Stage 2: Primary & Clarity
        Set4(data.Prim0, look.Temperature, look.Tint, look.Exposure, look.Contrast);
        Set4(data.Prim1, look.ContrastPivot, look.Highlights, look.Shadows, look.Whites);
        Set4(data.Prim2, look.Blacks, look.Clarity, look.ClarityRadius, look.ClarityEdgeProtect);

        // Stage 3 & 4: Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
        Set4(data.WheelLift,  look.LiftColor.X,  look.LiftColor.Y,  look.LiftColor.Z,  look.WheelsStrength);
        Set4(data.WheelGamma, look.GammaColor.X, look.GammaColor.Y, look.GammaColor.Z, look.Vibrance);
        Set4(data.WheelGain,  look.GainColor.X,  look.GainColor.Y,  look.GainColor.Z,  look.Saturation);

        float effMaskDepth = look.MaskAutoTrack ? trackedSubjectMeters : look.MaskManualDepth;
        data.Pad0             = look.MaskMode + (look.MaskShowOverlay ? 10.0f : 0.0f);
        data.EnableUserHSL    = look.EnableUserHSL ? 1 : 0;
        data.TonemapMode      = look.TonemapMode;
        data.TonemapBlend     = look.TonemapBlend;
        data.SoftLightOpacity = look.SoftLightOpacity;
        Set4(data.SoftLightCfg, look.SoftLightShadowProtect, look.SoftLightHighlightProtect, look.SoftLightChromaControl, effMaskDepth);

        float[] maskPacked =
        [
            look.MaskZoneMeters,
            look.MaskFeatherMeters,
            look.MaskBgSaturation,
            look.MaskBgExposureEV,
            look.Optics.FarMeters,
            float.IsFinite(effectiveStreakAngleDeg) ? Math.Clamp(effectiveStreakAngleDeg, -180f, 180f) : 0f,
        ];
        for (int i = 0; i < 6; i++)
        {
            Vector3 hsl = (look.UserHSL != null && i < look.UserHSL.Length) ? look.UserHSL[i] : Vector3.Zero;
            data.UserHSL[i * 4 + 0] = hsl.X;
            data.UserHSL[i * 4 + 1] = hsl.Y;
            data.UserHSL[i * 4 + 2] = hsl.Z;
            data.UserHSL[i * 4 + 3] = maskPacked[i];
        }

        // Stage 5: 65-Step Spline Curve LUT
        for (int i = 0; i < SplineMath.CurveLutSamples; i++)
        {
            Vector4 c = state.BakedCurveLut[i];
            data.CurveLUT[i * 4 + 0] = c.X;
            data.CurveLUT[i * 4 + 1] = c.Y;
            data.CurveLUT[i * 4 + 2] = c.Z;
            data.CurveLUT[i * 4 + 3] = c.W;
        }

        // Stage 6: Solaris-Class 6-Mip HDR Bloom & Spectral Chromatic Aberration
        Set4(data.Bloom0, look.BloomIntensity, look.BloomThreshold, look.BloomExposure, look.BloomRadius);
        Set4(data.Bloom1, look.BloomSaturation, look.BloomSoftKnee, look.BloomBlendMode, look.BloomShowOnly ? 1f : 0f);
        Set4(data.Bloom2, look.BloomTint.X, look.BloomTint.Y, look.BloomTint.Z, look.BloomHdrBoost);
        Set4(data.CA0,    look.CaStrength, look.CaMode, look.CaEdgeFalloff, look.CaFringeSat);

        // Stage 7: Organic Film Grain
        float grainHiAndAnim = Math.Clamp(look.GrainHighlightProtect, 0f, 1f) + (look.GrainAnimated ? 10.0f : 0.0f);
        Set4(data.Grain0, look.GrainAmount, look.GrainSize, look.GrainColor, grainHiAndAnim);

        // Stage 8: Black Pro-Mist Diffusion & Anamorphic Lens Streak
        Set4(data.OptFinish0, look.ProMistStrength, look.ProMistSpread, look.StreakStrength, look.StreakLength);
        Set4(data.OptFinish1, look.StreakThreshold, look.StreakTint.X, look.StreakTint.Y, look.StreakTint.Z);

        // Stage 9: Procedural Analog Light Leaks & Crystal Prism
        float effLeakInt = look.LeakStyle > 0 ? Math.Clamp(look.LeakIntensity, 0f, 1f) : 0f;
        Set4(data.Leak0, effLeakInt, look.LeakStyle, look.LeakAngle, look.LeakSpread);

        WriteSeqlock(ref data);
    }

    public ColorConnectionStatus PollStatus()
    {
        if (!TryPollStatus(out var st))
            return ColorConnectionStatus.BridgeNotInstalled;

        return MapColorStatus(ref st, st.HasUniforms != 0);
    }

    private static void Set4(float* dst, float x, float y, float z, float w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }
}
