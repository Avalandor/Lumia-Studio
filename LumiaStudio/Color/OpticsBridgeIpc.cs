using System.Numerics;
using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HOBridgeDataV1
{
    public uint Magic;            // 'HOD1'
    public uint Version;          // 1
    public uint Sequence;
    public uint Active;           // 0 = Passthrough, 1 = Active DoF
    public uint RequestEnableSeq;
    public uint Pad0;

    public fixed float Lens0[4];    // focalLength, fNumber, sensorWidth, farMeters
    public fixed float Lens1[4];    // blurScale, maxBlur, focusDistance, focusSpeed
    public fixed float Focus0[4];   // focusPointX, focusPointY, autoFocusRadius, 0
    public fixed int   FocusInt[4]; // autoFocus, autoFocusMode, debugMode, samples
    public fixed float Bokeh0[4];   // bladeRotDeg, bladeCurvature, anamorphicRatio, highlightBoost
    public fixed float Bokeh1[4];   // highlightThreshold, edgeBright, catEye, chromAb
    public fixed int   BokehInt[4]; // blades, useJitter, enablePostFilter, 0
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HOBridgeStatusV1
{
    public uint Magic;            // 'HOS1'
    public uint Version;          // 1
    public uint BridgeHeartbeat;
    public uint ShaderState;      // 0 = Not Found, 1 = Loaded Disabled, 2 = Loaded & Enabled
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint Pad;
}

public sealed unsafe class OpticsBridgeIpc : BridgeChannelBase<HOBridgeDataV1, HOBridgeStatusV1>
{
    public const uint IpcMagic = 0x484F4432u;     // 'HOD2'
    public const uint IpcVersion = 2u;
    public static string IpcMapName { get; } = $@"Local\LumiaOpticsIPC_v2_{Environment.ProcessId}";

    private const uint StatusMagic = 0x484F5332u;  // 'HOS2'
    private const uint StatusVersion = 2u;
    private static readonly string StatusMapName = $@"Local\LumiaOpticsStatus_v2_{Environment.ProcessId}";

    public OpticsBridgeIpc()
        : base(
            IpcMapName, IpcMagic, IpcVersion, BridgeAbiContract.HOBridgeDataV1Size,
            StatusMapName, StatusMagic, StatusVersion, BridgeAbiContract.HOBridgeStatusV1Size,
            readWriteDataView: true)
    {
    }

    public void Publish(
        OpticsDofSettings opt,
        bool active,
        float effectiveFocalMm,
        Vector2 effectiveFocusUV,
        int debugMode,
        uint requestEnableSeq,
        uint stackMode = 0u,
        uint stackEpoch = 0u,
        uint stackBlendMode = 0u,
        float longExpParam = 0.15f,
        bool longExpIncludeDof = false,
        bool longExpRejectMoon = false)
    {
        if (!IsReady) return;

        HOBridgeDataV1 data = default;
        data.Active           = active ? 1u : 0u;
        data.RequestEnableSeq = requestEnableSeq;

        bool useAutoFocus = opt.FocusMode != 2;
        // Zero-ABI-break bit packing in BokehInt[3] (bit 31 stays 0 for 100% FXC-safe signed->uint unpack):
        // bits 0..1  = stackMode (0=Off, 1=Accumulate, 2=Hold)
        // bits 2..3  = stackBlendMode (0=OpticalDoFStack, 1=SmoothMotion, 2=LightPainting, 3=TrailEcho)
        // bits 4..17 = stackEpoch (14-bit, 0..16383)
        // bits 18..24 = SwirlStrength (0..100 -> 0.00..1.00)
        // bits 25..30 = SwirlSafeZone (0..60  -> 0.00..1.00)
        uint swirlQ = (uint)Math.Clamp((int)MathF.Round(opt.SwirlStrength * 100f), 0, 100);
        uint safeQ  = (uint)Math.Clamp((int)MathF.Round(opt.SwirlSafeZone * 60f), 0, 60);
        int packedStack = unchecked((int)((stackMode & 3u)
                                        | ((stackBlendMode & 3u) << 2)
                                        | ((stackEpoch & 0x3FFFu) << 4)
                                        | ((swirlQ & 0x7Fu) << 18)
                                        | ((safeQ & 0x3Fu) << 25)));

        // Portrait Auto-Blur + Long Exposure zero-ABI-break packing (Focus0[3] + Pad0):
        // bits 0..14  = falloffMm (100..4000, max 32767)
        // bit  15     = LongExposureRejectMoon (0/1 — Morphological Bright-Neighbor Moon Rejection)
        // bit  16     = PortraitBlurForeground
        // bit  17     = PortraitApplyToStack
        // bits 18..25 = PortraitBlurStrength quantized 1..201 (0 = legacy fallback 1.0; 1..201 -> 0.000..1.000)
        // bits 26..30 = LongExposureParam quantized 0..31 (0.00..1.00)
        // bit  31     = LongExposureIncludeDof (0/1)
        float portraitZoneM = opt.PortraitAutoBlur ? Math.Clamp(opt.PortraitSubjectZone, 0.15f, 5.0f) : 0f;
        uint falloffMm = (uint)Math.Clamp((int)MathF.Round(opt.PortraitBgFalloff * 1000f), 100, 4000);
        float portraitStr = OpticsDofSettings.ComputePortraitBlurStrength(opt.PortraitFNumber);
        uint portraitStrQ = 1u + (uint)Math.Clamp((int)MathF.Round(portraitStr * 200f), 0, 200);
        uint leParamQ = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(longExpParam, 0f, 1f) * 31f), 0, 31);
        uint portraitFlags = (falloffMm & 0x7FFFu)
                           | (longExpRejectMoon          ? (1u << 15) : 0u)
                           | (opt.PortraitBlurForeground ? (1u << 16) : 0u)
                           | (opt.PortraitApplyToStack   ? (1u << 17) : 0u)
                           | ((portraitStrQ & 0xFFu) << 18)
                           | ((leParamQ & 0x1Fu) << 26)
                           | (longExpIncludeDof ? (1u << 31) : 0u);
        data.Pad0 = portraitFlags;

        Set4F(data.Lens0, effectiveFocalMm, opt.FNumber, opt.SensorWidth, opt.FarMeters);
        Set4F(data.Lens1, opt.BlurScale, opt.MaxBlur, opt.ManualFocusMeters, opt.FocusSpeed);
        Set4F(data.Focus0, effectiveFocusUV.X, effectiveFocusUV.Y, opt.AutoFocusRadius, portraitZoneM);
        Set4I(data.FocusInt, useAutoFocus ? 1 : 0, opt.AutoFocusMetering, debugMode, opt.Samples);
        Set4F(data.Bokeh0, opt.BladeRotation, opt.BladeCurvature, opt.AnamorphicRatio, opt.HighlightBoost);
        Set4F(data.Bokeh1, opt.HighlightThreshold, opt.EdgeBright, opt.CatEye, opt.ChromaticAberration);
        Set4I(data.BokehInt, opt.Blades, opt.UseJitter ? 1 : 0, opt.EnablePostFilter ? 1 : 0, packedStack);

        WriteSeqlock(ref data);
    }

    public ColorConnectionStatus PollStatus()
    {
        if (!TryPollStatus(out var st))
            return ColorConnectionStatus.BridgeNotInstalled;

        return MapColorStatus(ref st, st.HasUniforms != 0);
    }

    private static void Set4F(float* dst, float x, float y, float z, float w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }

    private static void Set4I(int* dst, int x, int y, int z, int w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }
}
