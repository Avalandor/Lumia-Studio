using System.Numerics;
using System.Runtime.InteropServices;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HGRBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Standalone, 1 = Bridge Active, 2 = Bridge Standby/OFF
    public uint RequestEnableSeq; // 1-Click Enable Lumia_GodRays
    public uint RequestReloadSeq; // 1-Click Reload ReShade/GShade Effects (v1.3.1+)

    public fixed float Source0[4];  // lightPosX, lightPosY, sourceRadius, falloff
    public fixed float Ray0[4];     // density, decay, weight, intensity
    public fixed float Color0[4];   // rayTintR, rayTintG, rayTintB, coreGradient
    public fixed float Thresh0[4];  // threshold, softness, skyDepth, depthSoftness
    public fixed float Depth0[4];   // fgOcclusion, occlusionRange, bilateralSharpness, lightDepth
    public fixed int FlagsInt[4];   // samples, debugView, flagsBitmask, sunScatter_1000
    public fixed float Mist0[4];    // density, startMeters, rangeMeters, heightFade
    public fixed float Mist1[4];    // tintR, tintG, tintB, skyProtect
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HGRBridgeStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint ReloadCompletedCount;
}

public sealed unsafe class GodRaysBridgeIpc : BridgeChannelBase<HGRBridgeDataV1, HGRBridgeStatusV1>
{
    public const uint IpcMagic = 0x48475232u;     // 'HGR2'
    public const uint IpcVersion = 2u;
    public static string IpcName { get; } = $@"Local\LumiaGodRaysIPC_v2_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48525331u;  // 'HRS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\LumiaGodRaysStatus_v1_{Environment.ProcessId}";

    public bool HasUniforms { get; private set; }
    public uint ReloadCompletedCount { get; private set; }

    public GodRaysBridgeIpc()
        : base(
            IpcName, IpcMagic, IpcVersion, BridgeAbiContract.HGRBridgeDataV1Size,
            StatusName, StatusMagic, StatusVersion, BridgeAbiContract.HGRBridgeStatusV1Size)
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
        ReloadCompletedCount = st.ReloadCompletedCount;
        return MapShaderStatus(ref st);
    }

    public void Publish(
        GodRaysState state,
        bool active,
        bool directionalMode,
        Vector2 effectiveUVOrDir,
        float effectiveIntensity,
        uint enableReqSeq,
        uint reloadReqSeq = 0,
        float lightDepth = 0f)
    {
        if (!IsReady) return;

        var s = state.Settings;
        int flagsBitmask =
            (s.ShowLightPos    ? 1  : 0) |
            (s.UseJitter       ? 2  : 0) |
            (s.ScreenBlend     ? 4  : 0) |
            (s.LinearWorkflow  ? 8  : 0) |
            (s.UseDepth        ? 16 : 0) |
            (directionalMode   ? 32 : 0);

        HGRBridgeDataV1 data = default;
        data.Active = active ? 1u : 2u; // 1 = Active, 2 = Standby/OFF passthrough
        data.RequestEnableSeq = enableReqSeq;
        data.RequestReloadSeq = reloadReqSeq;

        data.Source0[0] = effectiveUVOrDir.X;
        data.Source0[1] = effectiveUVOrDir.Y;
        data.Source0[2] = s.SourceRadius;
        data.Source0[3] = s.Falloff;

        data.Ray0[0] = s.Density;
        data.Ray0[1] = s.Decay;
        data.Ray0[2] = s.Weight;
        data.Ray0[3] = effectiveIntensity;

        data.Color0[0] = s.RayTint.X;
        data.Color0[1] = s.RayTint.Y;
        data.Color0[2] = s.RayTint.Z;
        data.Color0[3] = s.CoreGradient;

        data.Thresh0[0] = s.Threshold;
        data.Thresh0[1] = s.Softness;
        data.Thresh0[2] = s.SkyDepth;
        data.Thresh0[3] = s.DepthSoftness;

        data.Depth0[0] = s.ForegroundOcclusion;
        data.Depth0[1] = s.OcclusionRange;
        data.Depth0[2] = s.BilateralSharpness;
        data.Depth0[3] = float.IsFinite(lightDepth) ? Math.Clamp(lightDepth, 0f, 1f) : 0f;

        data.FlagsInt[0] = Math.Clamp(s.Samples, 16, 128);
        data.FlagsInt[1] = Math.Clamp(state.DebugView, 0, 2);
        data.FlagsInt[2] = flagsBitmask;
        data.FlagsInt[3] = (int)MathF.Round(Math.Clamp(s.MistSunScatter, 0f, 1f) * 1000f);

        data.Mist0[0] = Math.Clamp(s.MistDensity, 0f, 1f);
        data.Mist0[1] = Math.Clamp(s.MistStartMeters, 0f, 60f);
        data.Mist0[2] = Math.Clamp(s.MistRangeMeters, 1f, 160f);
        data.Mist0[3] = Math.Clamp(s.MistHeightFade, 0f, 1f);

        data.Mist1[0] = Math.Clamp(s.MistTint.X, 0f, 1f);
        data.Mist1[1] = Math.Clamp(s.MistTint.Y, 0f, 1f);
        data.Mist1[2] = Math.Clamp(s.MistTint.Z, 0f, 1f);
        data.Mist1[3] = Math.Clamp(s.MistSkyProtect, 0f, 1f);

        WriteSeqlock(ref data);
    }
}
