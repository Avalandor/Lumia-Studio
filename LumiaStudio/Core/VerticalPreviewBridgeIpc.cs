using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HVPBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Off/Passthrough, 1 = Active
    public uint RequestEnableSeq; // 1-Click Auto-Enable Lumia_VerticalPreview
    public uint Pad0;

    public fixed float Params0[4];  // targetAspect, offsetX, sideDimOpacity, borderOpacity
    public fixed float Params1[4];  // guideOpacity, previewScale, 0, 0
    public fixed int ModesInt[4];   // rotMode (0=Crop,1=+90CW,2=-90CCW), guideMode, guideScope, 0
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HVPBridgeStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint Pad;
}

public sealed unsafe class VerticalPreviewBridgeIpc : BridgeChannelBase<HVPBridgeDataV1, HVPBridgeStatusV1>
{
    public const uint IpcMagic = 0x48565031u;     // 'HVP1'
    public const uint IpcVersion = 1u;
    public static string IpcName { get; } = $@"Local\LumiaVertPrevIPC_v1_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48565331u;  // 'HVS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\LumiaVertPrevStatus_v1_{Environment.ProcessId}";

    public bool HasUniforms { get; private set; }

    public VerticalPreviewBridgeIpc()
        : base(
            IpcName, IpcMagic, IpcVersion, BridgeAbiContract.HVPBridgeDataV1Size,
            StatusName, StatusMagic, StatusVersion, BridgeAbiContract.HVPBridgeStatusV1Size)
    {
    }

    public ShaderConnectionStatus PollStatus()
    {
        if (!TryPollStatus(out var st))
        {
            HasUniforms = false;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }

        HasUniforms = st.HasUniforms != 0;
        return MapShaderStatus(ref st);
    }

    public void Publish(
        bool active,
        float targetAspect,
        float offsetX,
        float sideDimOpacity,
        float borderOpacity,
        float guideOpacity,
        float previewScale,
        int rotMode,
        int guideMode,
        int guideScope,
        uint enableReqSeq)
    {
        if (!IsReady) return;

        HVPBridgeDataV1 data = default;
        data.Active = active ? 1u : 0u;
        data.RequestEnableSeq = enableReqSeq;

        data.Params0[0] = targetAspect;
        data.Params0[1] = Math.Clamp(offsetX, -1f, 1f);
        data.Params0[2] = Math.Clamp(sideDimOpacity, 0f, 1f);
        data.Params0[3] = Math.Clamp(borderOpacity, 0f, 1f);

        data.Params1[0] = Math.Clamp(guideOpacity, 0f, 1f);
        data.Params1[1] = Math.Clamp(previewScale, 0.45f, 1f);
        data.Params1[2] = 0f;
        data.Params1[3] = 0f;

        data.ModesInt[0] = Math.Clamp(rotMode, 0, 2);
        data.ModesInt[1] = Math.Clamp(guideMode, 0, 6);
        data.ModesInt[2] = Math.Clamp(guideScope, 0, 1);
        data.ModesInt[3] = 0;

        WriteSeqlock(ref data);
    }
}
