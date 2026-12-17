using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HPBBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Off/Passthrough, 1 = Active
    public uint RequestEnableSeq; // 1-Click Auto-Enable Lumia_Particles
    public uint ImageSeq;         // Increments when ImagePathW changes

    public fixed float Params0[4]; // density, size, speed, windX
    public fixed float Params1[4]; // opacity, glow, timeSec, seedOffset
    public fixed float Depth0[4];  // depthNear, depthFar, depthSoftness, fgBokeh
    public fixed float Color0[4];  // tintR, tintG, tintB, colorVariation
    public fixed float Optics0[4]; // focusDepth, dofCocScale, bgBokeh, reserved
    public fixed int ModesInt[4];  // particleType (0..5), flags (bit0=Additive, bit1=DepthOcclude, bit2=UsePngSprite, bit3=SyncDof), rotMode (0,1,2), 0
    public fixed char ImagePathW[260];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HPBBridgeStatusV1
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

public sealed unsafe class ParticlesBridgeIpc : BridgeChannelBase<HPBBridgeDataV1, HPBBridgeStatusV1>
{
    public const uint IpcMagic = 0x48504231u;     // 'HPB1'
    public const uint IpcVersion = 1u;
    public static string IpcName { get; } = $@"Local\LumiaParticlesIPC_v1_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48505331u;  // 'HPS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\LumiaParticlesStatus_v1_{Environment.ProcessId}";

    public bool HasUniforms { get; private set; }

    public ParticlesBridgeIpc()
        : base(
            IpcName, IpcMagic, IpcVersion, BridgeAbiContract.HPBBridgeDataV1Size,
            StatusName, StatusMagic, StatusVersion, BridgeAbiContract.HPBBridgeStatusV1Size)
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
        ParticlesState s,
        int rotMode,
        float focusDepth,
        float dofCocScale,
        uint requestEnableSeq,
        float stackShiftU = 0f,
        float stackShiftV = 0f,
        bool isOpticalStack = false,
        float? timeOverrideSec = null)
    {
        if (!IsReady)
            return;

        HPBBridgeDataV1 data = default;
        data.Active = active ? 1u : 0u;
        data.RequestEnableSeq = requestEnableSeq;
        data.ImageSeq = s.ImageSequence;

        data.Params0[0] = Math.Clamp(s.Density, 0f, 1f);
        data.Params0[1] = Math.Clamp(s.Size, 0.25f, 3f);
        data.Params0[2] = Math.Clamp(s.Speed, 0f, 4f);
        data.Params0[3] = Math.Clamp(s.WindX, -2f, 2f);

        data.Params1[0] = Math.Clamp(s.Opacity, 0f, 1f);
        data.Params1[1] = Math.Clamp(s.Glow, 0f, 2.5f);
        data.Params1[2] = timeOverrideSec ?? s.GetEffectiveTimeSec();
        data.Params1[3] = Math.Clamp(s.SeedOffset, -100f, 100f);

        data.Depth0[0] = Math.Clamp(s.DepthNear, 0.0002f, 0.5f);
        data.Depth0[1] = Math.Clamp(s.DepthFar, 0.005f, 0.99f);
        data.Depth0[2] = Math.Clamp(s.DepthSoftness, 0.00005f, 0.02f);
        data.Depth0[3] = Math.Clamp(s.ForegroundBokeh, 0f, 1f);

        data.Color0[0] = Math.Clamp(s.TintColor.X, 0f, 1f);
        data.Color0[1] = Math.Clamp(s.TintColor.Y, 0f, 1f);
        data.Color0[2] = Math.Clamp(s.TintColor.Z, 0f, 1f);
        data.Color0[3] = Math.Clamp(s.ColorVariation, 0f, 1f);

        data.Optics0[0] = Math.Clamp(focusDepth, 0.0002f, 0.95f);
        data.Optics0[1] = Math.Clamp(dofCocScale, 0f, 3f);
        data.Optics0[2] = Math.Clamp(s.BackgroundBokeh, 0f, 1f);
        data.Optics0[3] = Math.Clamp(stackShiftU, -0.5f, 0.5f);

        int flags = (s.AdditiveBlend ? 1 : 0)
                  | (s.DepthOcclude ? 2 : 0)
                  | (s.UsePngSprite ? 4 : 0)
                  | (s.SyncWithOpticsDof ? 8 : 0)
                  | (isOpticalStack ? 32 : 0);
        data.ModesInt[0] = Math.Clamp(s.ParticleType, 0, 5);
        data.ModesInt[1] = flags;
        data.ModesInt[2] = Math.Clamp(rotMode, 0, 2);
        data.ModesInt[3] = Math.Clamp((int)MathF.Round(Math.Clamp(stackShiftV, -0.5f, 0.5f) * 100000f), -50000, 50000);

        string path = s.SelectedSpritePath ?? string.Empty;
        int copyLen = Math.Min(path.Length, 259);
        for (int i = 0; i < copyLen; i++)
            data.ImagePathW[i] = path[i];
        data.ImagePathW[copyLen] = '\0';

        WriteSeqlock(ref data);
    }
}
