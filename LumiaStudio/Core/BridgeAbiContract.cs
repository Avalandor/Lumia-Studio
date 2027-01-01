using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LumiaStudio;

/// <summary>
/// Single source of truth for verifying C# ↔ C++ Bridge IPC ABI layout parity.
/// Exact byte sizes mirror static_assert(sizeof(...)) in Bridge/Channels/IpcStructs.hpp
/// and Bridge/Engine/EngineV2Types.hpp.
/// </summary>
public static unsafe class BridgeAbiContract
{
    public const int HSBridgeLightV4Size          = 96;
    public const int HSBridgeDataV4Size           = 160 + BridgeIpc.MaxLights * HSBridgeLightV4Size; // 2080
    public const int HSBridgeStatusV1Size         = 32;
    public const int HSIesDataV1Size              = 16 + 4 * 32 * 4; // 528

    public const int HCBridgeDataV1Size           = 1696;
    public const int HCBridgeStatusV1Size         = 32;

    public const int HOBridgeDataV1Size           = 136;
    public const int HOBridgeStatusV1Size         = 32;

    public const int HGBridgeDataV1Size           = 136;
    public const int HGBridgeStatusV1Size         = 32;

    public const int HGRBridgeDataV1Size          = 152;
    public const int HGRBridgeStatusV1Size        = 32;

    public const int HVPBridgeDataV1Size          = 72;
    public const int HVPBridgeStatusV1Size        = 32;

    public const int HSDBridgeDataV1Size          = 640;
    public const int HSDBridgeStatusV1Size        = 40;

    public const int HPBBridgeDataV1Size          = 640;
    public const int HPBBridgeStatusV1Size        = 32;

    public const int HSEngineV2ConfigV1Size       = 96;
    public const int HSRenderPassRecordV1Size     = 80;
    public const int HSEngineV2StatusHeaderV1Size = 64;
    public const int HSHdrExrIpcV1Size            = 688;

    public const int HCompCmdSlotV2Size           = 608;
    public const int HCompCmdQueueV2Size          = 19488;
    public const int HCompTechEntryV1Size         = 136;
    public const int HCompStatusV1Size            = 139824;

    public const int HCompParamCmdSlotV2Size      = 184;
    public const int HCompParamCmdQueueV2Size     = 5920;
    public const int HCompParamEntryV2Size        = 880;
    public const int HCompParamSnapshotV2Size     = 225384;
    public const int HSColorLutIpcV1Size          = 131088;
    public const int HSColorLutBakeIpcV1Size      = 98472;
    public const int HSLiveHistogramIpcV1Size     = 4128;

    public static void EnsureSize<T>(int expectedBytes) where T : unmanaged
    {
        int actual = Unsafe.SizeOf<T>();
        if (actual != expectedBytes)
            throw new InvalidOperationException(
                $"ABI size mismatch for {typeof(T).Name}: expected {expectedBytes} bytes, got {actual} bytes.");
    }

    private static void EnsureDataHeader<T>(int expectedBytes) where T : unmanaged
    {
        EnsureSize<T>(expectedBytes);
        EnsureOffset<T>("Magic", 0);
        EnsureOffset<T>("Version", 4);
        EnsureOffset<T>("Sequence", 8);
        EnsureOffset<T>("Active", 12);
    }

    private static void EnsureStatusHeader<T>(int expectedBytes) where T : unmanaged
    {
        EnsureSize<T>(expectedBytes);
        EnsureOffset<T>("Magic", 0);
        EnsureOffset<T>("Version", 4);
        EnsureOffset<T>("BridgeHeartbeat", 8);
        EnsureOffset<T>("ShaderState", 12);
        EnsureOffset<T>("EffectsEnabled", 16);
        EnsureOffset<T>("BridgeVersion", 20);
    }

    private static void EnsureOffset<T>(string fieldName, int expectedOffset) where T : unmanaged
    {
        nint actual = Marshal.OffsetOf<T>(fieldName);
        if ((int)actual != expectedOffset)
            throw new InvalidOperationException(
                $"ABI offset mismatch for {typeof(T).Name}.{fieldName}: expected {expectedOffset}, got {(int)actual}.");
    }

    /// <summary>
    /// Verifies exact struct sizes and shared seqlock/status header field offsets across
    /// all 28 Bridge ABI structs (Channels 1–10B, IES LUT, and Engine v2).
    /// </summary>
    public static int VerifyAll()
    {
        // Channel 1 — Studio Light + Companion IES
        EnsureSize<HSBridgeLightV4>(HSBridgeLightV4Size);
        EnsureDataHeader<HSBridgeDataV4>(HSBridgeDataV4Size);
        EnsureStatusHeader<HSBridgeStatusV1>(HSBridgeStatusV1Size);

        EnsureSize<HSIesDataV1>(HSIesDataV1Size);
        EnsureOffset<HSIesDataV1>("Magic", 0);
        EnsureOffset<HSIesDataV1>("Version", 4);
        EnsureOffset<HSIesDataV1>("Sequence", 8);
        EnsureOffset<HSIesDataV1>("ActiveMask", 12);

        // Channel 2 — Color Studio
        EnsureDataHeader<HCBridgeDataV1>(HCBridgeDataV1Size);
        EnsureStatusHeader<HCBridgeStatusV1>(HCBridgeStatusV1Size);

        // Channel 3 — Optics DoF
        EnsureDataHeader<HOBridgeDataV1>(HOBridgeDataV1Size);
        EnsureStatusHeader<HOBridgeStatusV1>(HOBridgeStatusV1Size);

        // Channel 4 — SSGI Studio
        EnsureDataHeader<HGBridgeDataV1>(HGBridgeDataV1Size);
        EnsureStatusHeader<HGBridgeStatusV1>(HGBridgeStatusV1Size);

        // Channel 5 — Volumetric GodRays
        EnsureDataHeader<HGRBridgeDataV1>(HGRBridgeDataV1Size);
        EnsureStatusHeader<HGRBridgeStatusV1>(HGRBridgeStatusV1Size);

        // Channel 6 — Vertical Previewer
        EnsureDataHeader<HVPBridgeDataV1>(HVPBridgeDataV1Size);
        EnsureStatusHeader<HVPBridgeStatusV1>(HVPBridgeStatusV1Size);

        // Channel 7 — Stage Depth
        EnsureDataHeader<HSDBridgeDataV1>(HSDBridgeDataV1Size);
        EnsureStatusHeader<HSDBridgeStatusV1>(HSDBridgeStatusV1Size);

        // Channel 9 — 3D Particles
        EnsureDataHeader<HPBBridgeDataV1>(HPBBridgeDataV1Size);
        EnsureStatusHeader<HPBBridgeStatusV1>(HPBBridgeStatusV1Size);

        // Channel 8 — Engine v2.0 Telemetry
        EnsureSize<HSEngineV2ConfigV1>(HSEngineV2ConfigV1Size);
        EnsureOffset<HSEngineV2ConfigV1>("Magic", 0);
        EnsureOffset<HSEngineV2ConfigV1>("Version", 4);
        EnsureOffset<HSEngineV2ConfigV1>("Sequence", 8);
        EnsureSize<HSRenderPassRecordV1>(HSRenderPassRecordV1Size);
        EnsureSize<HSEngineV2StatusHeaderV1>(HSEngineV2StatusHeaderV1Size);
        EnsureOffset<HSEngineV2StatusHeaderV1>("Magic", 0);
        EnsureOffset<HSEngineV2StatusHeaderV1>("Version", 4);
        EnsureOffset<HSEngineV2StatusHeaderV1>("Sequence", 8);
        EnsureOffset<HSEngineV2StatusHeaderV1>("BridgeHeartbeat", 12);

        // Channel 10 — ReShade Preset Composer (On-Demand Control Channel, ABI v2)
        EnsureSize<HCompCmdSlotV2>(HCompCmdSlotV2Size);
        EnsureSize<HCompCmdQueueV2>(HCompCmdQueueV2Size);
        EnsureOffset<HCompCmdQueueV2>("Magic", 0);
        EnsureOffset<HCompCmdQueueV2>("Version", 4);
        EnsureOffset<HCompCmdQueueV2>("Capacity", 8);
        EnsureOffset<HCompCmdQueueV2>("WriteIdx", 12);
        EnsureSize<HCompTechEntryV1>(HCompTechEntryV1Size);
        EnsureSize<HCompStatusV1>(HCompStatusV1Size);
        EnsureOffset<HCompStatusV1>("Magic", 0);
        EnsureOffset<HCompStatusV1>("Version", 4);
        EnsureOffset<HCompStatusV1>("Sequence", 8);

        // Channel 10B — External Shader Parameter Inspector (ABI v2)
        EnsureSize<HCompParamCmdSlotV2>(HCompParamCmdSlotV2Size);
        EnsureSize<HCompParamCmdQueueV2>(HCompParamCmdQueueV2Size);
        EnsureOffset<HCompParamCmdQueueV2>("Magic", 0);
        EnsureOffset<HCompParamCmdQueueV2>("Version", 4);
        EnsureOffset<HCompParamCmdQueueV2>("Capacity", 8);
        EnsureOffset<HCompParamCmdQueueV2>("WriteIdx", 12);
        EnsureSize<HCompParamEntryV2>(HCompParamEntryV2Size);
        EnsureSize<HCompParamSnapshotV2>(HCompParamSnapshotV2Size);
        EnsureOffset<HCompParamSnapshotV2>("Magic", 0);
        EnsureOffset<HCompParamSnapshotV2>("Version", 4);
        EnsureOffset<HCompParamSnapshotV2>("Sequence", 8);
        EnsureOffset<HCompParamSnapshotV2>("EntriesVersion", 32);

        // Channel 8B — 16-Bit RAW OpenEXR Pre-Tonemap HDR Exporter
        EnsureSize<HSHdrExrIpcV1>(HSHdrExrIpcV1Size);
        EnsureOffset<HSHdrExrIpcV1>("Magic", 0);
        EnsureOffset<HSHdrExrIpcV1>("Version", 4);
        EnsureOffset<HSHdrExrIpcV1>("RequestSeq", 8);
        EnsureOffset<HSHdrExrIpcV1>("CompletedSeq", 536);
        EnsureOffset<HSHdrExrIpcV1>("StatusText", 560);

        // Channel 2B — Live 1024x32 Base 3D LUT Texture Upload (Color Lab)
        EnsureSize<HSColorLutIpcV1>(HSColorLutIpcV1Size);
        EnsureOffset<HSColorLutIpcV1>("Magic", 0);
        EnsureOffset<HSColorLutIpcV1>("Version", 4);
        EnsureOffset<HSColorLutIpcV1>("Sequence", 8);
        EnsureOffset<HSColorLutIpcV1>("Active", 12);

        // Channel 2C — 1-Frame GPU Live-Bake 3D LUT Capture (Composer -> Lumia Look)
        EnsureSize<HSColorLutBakeIpcV1>(HSColorLutBakeIpcV1Size);
        EnsureOffset<HSColorLutBakeIpcV1>("Magic", 0);
        EnsureOffset<HSColorLutBakeIpcV1>("Version", 4);
        EnsureOffset<HSColorLutBakeIpcV1>("RequestSeq", 8);
        EnsureOffset<HSColorLutBakeIpcV1>("CompletedSeq", 16);
        EnsureOffset<HSColorLutBakeIpcV1>("StatusText", 40);
        EnsureOffset<HSColorLutBakeIpcV1>("Rgb8Strip", 168);

        // Channel 2D — Zero-Stall 20 Hz Floating Live Histogram
        EnsureSize<HSLiveHistogramIpcV1>(HSLiveHistogramIpcV1Size);
        EnsureOffset<HSLiveHistogramIpcV1>("Magic", 0);
        EnsureOffset<HSLiveHistogramIpcV1>("Version", 4);
        EnsureOffset<HSLiveHistogramIpcV1>("Enabled", 8);
        EnsureOffset<HSLiveHistogramIpcV1>("FrameRev", 12);
        EnsureOffset<HSLiveHistogramIpcV1>("BinR", 32);
        EnsureOffset<HSLiveHistogramIpcV1>("BinLuma", 3104);

        return 32;
    }
}
