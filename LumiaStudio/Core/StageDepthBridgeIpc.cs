using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSDBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Off/Passthrough, 1 = Active
    public uint RequestEnableSeq; // 1-Click Auto-Enable Lumia_StageDepth
    public uint ImageSeq;         // Increments when ImagePathW changes

    public fixed float Depth0[4];     // depthPlane, feather, opacity, exposure
    public fixed float Transform0[4]; // scale, offsetX, offsetY, rotRad
    public fixed float Color0[4];     // solidR, solidG, solidB, gradientStrength
    public fixed float Color1[4];     // reserved (texAspect), blurRadius, vignette, stackShiftMargin
    public fixed float Wrap0[4];      // lightWrapStrength, lightWrapRadius, bokehHighlight, showWrapPreview
    public fixed int ModesInt[4];     // backdropMode, fitMode, blendMode, flags (bit0=invert, bit1=debugMask, bit3=isOpticalStack)
    public fixed char ImagePathW[260];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSDBridgeStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint TexWidth;
    public uint TexHeight;
    public uint LoadedImageSeq;
}

public sealed unsafe class StageDepthBridgeIpc : BridgeChannelBase<HSDBridgeDataV1, HSDBridgeStatusV1>
{
    public const uint IpcMagic = 0x48534432u;     // 'HSD2'
    public const uint IpcVersion = 2u;
    public static string IpcName { get; } = $@"Local\LumiaStageDepthIPC_v2_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48535331u;  // 'HSS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\LumiaStageDepthStatus_v1_{Environment.ProcessId}";

    public bool HasUniforms { get; private set; }
    public uint TexWidth { get; private set; }
    public uint TexHeight { get; private set; }
    public uint LoadedImageSeq { get; private set; }

    public StageDepthBridgeIpc()
        : base(
            IpcName, IpcMagic, IpcVersion, BridgeAbiContract.HSDBridgeDataV1Size,
            StatusName, StatusMagic, StatusVersion, BridgeAbiContract.HSDBridgeStatusV1Size)
    {
    }

    public ShaderConnectionStatus PollStatus()
    {
        if (!TryPollStatus(out var st))
        {
            HasUniforms = false;
            TexWidth = 0;
            TexHeight = 0;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }

        HasUniforms = st.HasUniforms != 0;
        TexWidth = st.TexWidth;
        TexHeight = st.TexHeight;
        LoadedImageSeq = st.LoadedImageSeq;
        return MapShaderStatus(ref st);
    }

    /// <summary>
    /// Computes effective StageDepth transform, blur, margin, and flags when synchronized
    /// with GPose Optical Stack DoF. Behind-character backdrops shift with the lens aperture
    /// and bypass manual BlurRadius to avoid double-blurring.
    /// </summary>
    public static (float OffsetX, float OffsetY, float BlurRadius, float StackMargin, int Flags) ComputeEffectiveStackParams(
        StageDepthState s,
        float stackShiftU,
        float stackShiftV,
        bool isOpticalStack)
    {
        bool applyStack = isOpticalStack && !s.InvertMask;
        float effShiftU = applyStack ? Math.Clamp(stackShiftU, -0.5f, 0.5f) : 0f;
        float effShiftV = applyStack ? Math.Clamp(stackShiftV, -0.5f, 0.5f) : 0f;
        float effOffsetX = Math.Clamp(s.OffsetX + effShiftU, -1f, 1f);
        float effOffsetY = Math.Clamp(s.OffsetY + effShiftV, -1f, 1f);
        float effBlur = applyStack ? 0f : Math.Clamp(s.BlurRadius, 0f, 10f);
        float stackMargin = applyStack ? MathF.Max(MathF.Abs(effShiftU), MathF.Abs(effShiftV)) : 0f;
        int flags = (s.InvertMask ? 1 : 0) | (s.DebugMask ? 2 : 0) | (applyStack ? 8 : 0);
        return (effOffsetX, effOffsetY, effBlur, stackMargin, flags);
    }

    public void Publish(
        bool active,
        StageDepthState s,
        float effectiveRotRad,
        uint requestEnableSeq,
        float stackShiftU = 0f,
        float stackShiftV = 0f,
        bool isOpticalStack = false)
    {
        if (!IsReady)
            return;

        var eff = ComputeEffectiveStackParams(s, stackShiftU, stackShiftV, isOpticalStack);

        HSDBridgeDataV1 data = default;
        data.Active = active ? 1u : 0u;
        data.RequestEnableSeq = requestEnableSeq;
        data.ImageSeq = s.ImageSequence;

        data.Depth0[0] = Math.Clamp(s.DepthPlane, 0f, 1f);
        data.Depth0[1] = Math.Clamp(s.DepthFeather, 0.00015f, 0.25f);
        data.Depth0[2] = Math.Clamp(s.Opacity, 0f, 1f);
        data.Depth0[3] = Math.Clamp(s.Exposure, -3f, 3f);

        data.Transform0[0] = Math.Clamp(s.Scale, 0.05f, 5f);
        data.Transform0[1] = eff.OffsetX;
        data.Transform0[2] = eff.OffsetY;
        data.Transform0[3] = Math.Clamp(effectiveRotRad, -6.2832f, 6.2832f);

        data.Color0[0] = Math.Clamp(s.SolidColor.X, 0f, 1f);
        data.Color0[1] = Math.Clamp(s.SolidColor.Y, 0f, 1f);
        data.Color0[2] = Math.Clamp(s.SolidColor.Z, 0f, 1f);
        data.Color0[3] = Math.Clamp(s.SolidGradient, 0f, 1f);

        data.Color1[0] = 0f;
        data.Color1[1] = eff.BlurRadius;
        data.Color1[2] = Math.Clamp(s.Vignette, 0f, 1f);
        data.Color1[3] = eff.StackMargin;

        data.Wrap0[0] = Math.Clamp(s.LightWrapStrength, 0f, 1f);
        data.Wrap0[1] = Math.Clamp(s.LightWrapRadius, 0f, 1f);
        data.Wrap0[2] = Math.Clamp(s.BokehHighlight, 0f, 1f);
        data.Wrap0[3] = s.ShowLightWrapPreview ? 1f : 0f;

        data.ModesInt[0] = Math.Clamp(s.BackdropMode, 0, 1);
        data.ModesInt[1] = Math.Clamp(s.FitMode, 0, 2);
        data.ModesInt[2] = Math.Clamp(s.BlendMode, 0, 4);
        data.ModesInt[3] = eff.Flags;

        string path = s.SelectedImagePath ?? string.Empty;
        int copyLen = Math.Min(path.Length, 259);
        for (int i = 0; i < copyLen; i++)
            data.ImagePathW[i] = path[i];
        data.ImagePathW[copyLen] = '\0';

        // Lock-free seqlock publish (odd -> barrier -> payload -> barrier -> even)
        WriteSeqlock(ref data);
    }
}
