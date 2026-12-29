using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompCmdSlotV2
{
    public uint CmdSeq;
    public uint CmdType;
    public int  Arg0;
    public int  Arg1;
    public fixed byte TextArg[528];
    public fixed byte EffectFile[64];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompCmdQueueV2
{
    public uint Magic;
    public uint Version;
    public uint Capacity;
    public uint WriteIdx;
    public uint Pad0;
    public uint Pad1;
    public uint Pad2;
    public uint Pad3;
    public fixed byte Slots[ReShadeComposerIpc.CmdQueueCapacity * 608];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompTechEntryV1
{
    public uint Enabled;
    public uint Flags; // bit 0 = isLumia
    public fixed byte Name[64];
    public fixed byte EffectFile[64];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompStatusV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint LastHandledCmdSeq;
    public uint BridgeHeartbeat;
    public uint EffectsEnabled;
    public uint TechniqueCount;
    public uint LastCmdResult;
    public fixed byte CurrentPresetPath[528];
    public fixed byte Techniques[ReShadeComposerIpc.MaxTechniques * 136];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamCmdSlotV2
{
    public uint CmdSeq;
    public uint CmdType;
    public uint ValueType; // 0=bool, 1=float, 2=int, 3=uint
    public uint Rows;      // 1..4
    public int  Arg0;
    public uint Pad0;
    public fixed float FVal[4];
    public fixed int   IVal[4];
    public fixed byte  EffectFile[64];
    public fixed byte  VarName[64];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamCmdQueueV2
{
    public uint Magic;
    public uint Version;
    public uint Capacity;
    public uint WriteIdx;
    public uint Pad0;
    public uint Pad1;
    public uint Pad2;
    public uint Pad3;
    public fixed byte Slots[ReShadeComposerIpc.ParamCmdQueueCapacity * 184];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamEntryV2
{
    public uint BaseType; // 0=bool, 1=float, 2=int, 3=uint
    public uint Rows;     // 1..4
    public uint UiType;   // 0=slider, 1=drag, 2=combo, 3=color, 4=checkbox, 5=input
    public uint Flags;    // bit 0=hasMin, bit 1=hasMax, bit 2=hasStep
    public float MinVal;
    public float MaxVal;
    public float StepVal;
    public uint Pad0;
    public fixed float FVal[4];
    public fixed int   IVal[4];
    public fixed byte  VarName[64];
    public fixed byte  Label[64];
    public fixed byte  Category[48];
    public fixed byte  Tooltip[128];
    public fixed byte  Items[512];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamSnapshotV2
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint LastHandledCmdSeq;
    public uint ParamCount;
    public uint PerformanceMode;
    public uint TotalUniformsFound;
    public uint LastCmdResult;   // 0=ok, 1=error, 2=locked (PerformanceMode)
    public uint EntriesVersion;  // Incremented only when Entries[] are refreshed
    public uint Pad0;
    public fixed byte EffectFile[64];
    public fixed byte Entries[ReShadeComposerIpc.MaxParams * 880];
}

public readonly record struct LiveTechniqueItem(
    int Index,
    string Name,
    string EffectFile,
    bool Enabled,
    bool IsLumia,
    string Key,
    string SelectLabel);

public sealed class LiveParamItem
{
    public string VarName { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Tooltip { get; init; } = string.Empty;
    public string[] Items { get; init; } = [];
    public uint BaseType { get; init; } // 0=bool, 1=float, 2=int, 3=uint
    public int Rows { get; init; } = 1;
    public uint UiType { get; init; }   // 0=slider, 1=drag, 2=combo, 3=color, 4=checkbox, 5=input
    public bool HasMin { get; init; }
    public bool HasMax { get; init; }
    public bool HasStep { get; init; }
    public float MinVal { get; init; }
    public float MaxVal { get; init; }
    public float StepVal { get; init; }

    public float F0, F1, F2, F3;
    public int I0, I1, I2, I3;
}

/// <summary>
/// On-demand ReShade 6 Preset Composer &amp; External Parameter Inspector IPC channel (Channel 10 + 10B, ABI v2).
/// Uses lock-free SPSC command ring buffers (32 slots) and zero-stack pointer-based snapshot reads.
/// </summary>
public sealed unsafe class ReShadeComposerIpc : IDisposable
{
    public const uint CmdMagic         = 0x48434D32u; // 'HCM2'
    public const uint CmdVersion       = 2u;
    public const int  CmdQueueCapacity = 32;
    public const uint StatMagic        = 0x48435331u; // 'HCS1'
    public const uint StatVersion      = 2u;
    public const int  MaxTechniques    = 1024;

    public const uint PCmdMagic             = 0x48435032u; // 'HCP2'
    public const uint PCmdVersion           = 2u;
    public const int  ParamCmdQueueCapacity = 32;
    public const uint PDatMagic             = 0x48435053u; // 'HCPS'
    public const uint PDatVersion           = 2u;
    public const int  MaxParams             = 256;

    public const uint CmdRefresh     = 1u;
    public const uint CmdSetPreset   = 2u;
    public const uint CmdSavePreset  = 3u;
    public const uint CmdSetTech     = 4u;
    public const uint CmdMoveTech    = 5u;
    public const uint CmdAutoSort    = 6u;
    public const uint CmdSetEffects  = 7u;
    public const uint CmdReloadAll   = 8u;
    public const uint CmdReorderTech = 9u;
    public const uint CmdUndoOrder   = 10u;
    public const uint CmdRedoOrder   = 11u;

    public const uint PCmdInspectEffect = 1u;
    public const uint PCmdSetUniform    = 2u;
    public const uint PCmdResetUniform  = 3u;
    public const uint PCmdResetAll      = 4u;
    public const uint PCmdSetPerfMode   = 5u;

    public static string CmdMapName { get; }       = $@"Local\LumiaComposerCmd_v2_{Environment.ProcessId}";
    public static string StatusMapName { get; }    = $@"Local\LumiaComposerStatus_v2_{Environment.ProcessId}";
    public static string ParamCmdMapName { get; }  = $@"Local\LumiaComposerParamCmd_v2_{Environment.ProcessId}";
    public static string ParamDataMapName { get; } = $@"Local\LumiaComposerParamData_v2_{Environment.ProcessId}";

    private MemoryMappedFile? _cmdMmf;
    private MemoryMappedViewAccessor? _cmdView;
    private MemoryMappedFile? _statMmf;
    private MemoryMappedViewAccessor? _statView;

    private MemoryMappedFile? _paramCmdMmf;
    private MemoryMappedViewAccessor? _paramCmdView;
    private MemoryMappedFile? _paramDatMmf;
    private MemoryMappedViewAccessor? _paramDatView;

    // Reusable heap scratch buffers — zero stack allocation on UI thread
    private readonly HCompTechEntryV1[] _techScratch = new HCompTechEntryV1[MaxTechniques];
    private readonly HCompParamEntryV2[] _paramScratch = new HCompParamEntryV2[MaxParams];
    private readonly byte[] _pathScratch = new byte[528];
    private readonly byte[] _fxScratch = new byte[64];

    private uint _cmdSeq;
    private uint _cmdWriteIdx;
    private uint _lastObservedStatSeq;
    private uint _lastObservedHeartbeat;

    private uint _paramCmdSeq;
    private uint _paramCmdWriteIdx;
    private uint _lastObservedParamSeq;
    private uint _lastObservedEntriesVersion;
    private bool _disposed;

    public bool IsReady { get; private set; }
    public bool IsConnected => _lastObservedHeartbeat > 0u;
    public uint SnapshotVersion => _lastObservedHeartbeat;
    public bool EffectsEnabled { get; private set; } = true;
    public string CurrentPresetPath { get; private set; } = string.Empty;
    public uint LastHandledCmdSeq { get; private set; }
    public uint LastCmdResult { get; private set; }
    public IReadOnlyList<LiveTechniqueItem> Techniques => _techniques;
    private readonly List<LiveTechniqueItem> _techniques = [];

    // External Parameter Inspector snapshot state
    public string InspectedEffectFile { get; private set; } = string.Empty;
    public uint ParamEntriesVersion => _lastObservedEntriesVersion;
    public bool PerformanceModeEnabled { get; private set; }
    public int TotalUniformsFound { get; private set; }
    public uint LastParamHandledCmdSeq { get; private set; }
    public uint LastParamCmdResult { get; private set; } // 0=ok, 1=error, 2=locked (PerformanceMode)
    public IReadOnlyList<LiveParamItem> Parameters => _parameters;
    private readonly List<LiveParamItem> _parameters = [];

    public ReShadeComposerIpc()
    {
        try
        {
            _cmdMmf = MemoryMappedFile.CreateOrOpen(CmdMapName, BridgeAbiContract.HCompCmdQueueV2Size, MemoryMappedFileAccess.ReadWrite);
            _cmdView = _cmdMmf.CreateViewAccessor(0, BridgeAbiContract.HCompCmdQueueV2Size, MemoryMappedFileAccess.ReadWrite);
            _statMmf = MemoryMappedFile.CreateOrOpen(StatusMapName, BridgeAbiContract.HCompStatusV1Size, MemoryMappedFileAccess.ReadWrite);
            _statView = _statMmf.CreateViewAccessor(0, BridgeAbiContract.HCompStatusV1Size, MemoryMappedFileAccess.ReadWrite);

            _paramCmdMmf = MemoryMappedFile.CreateOrOpen(ParamCmdMapName, BridgeAbiContract.HCompParamCmdQueueV2Size, MemoryMappedFileAccess.ReadWrite);
            _paramCmdView = _paramCmdMmf.CreateViewAccessor(0, BridgeAbiContract.HCompParamCmdQueueV2Size, MemoryMappedFileAccess.ReadWrite);
            _paramDatMmf = MemoryMappedFile.CreateOrOpen(ParamDataMapName, BridgeAbiContract.HCompParamSnapshotV2Size, MemoryMappedFileAccess.ReadWrite);
            _paramDatView = _paramDatMmf.CreateViewAccessor(0, BridgeAbiContract.HCompParamSnapshotV2Size, MemoryMappedFileAccess.ReadWrite);

            InitializeCommandQueues();
            IsReady = true;
        }
        catch
        {
            Dispose();
        }
    }

    private void InitializeCommandQueues()
    {
        if (_cmdView != null)
        {
            byte* raw = null;
            _cmdView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
            try
            {
                HCompCmdQueueV2* q = (HCompCmdQueueV2*)(raw + _cmdView.PointerOffset);
                q->Magic    = CmdMagic;
                q->Version  = CmdVersion;
                q->Capacity = CmdQueueCapacity;
                q->WriteIdx = 0u;
                q->Pad0 = 0u; q->Pad1 = 0u; q->Pad2 = 0u; q->Pad3 = 0u;
                Thread.MemoryBarrier();
            }
            finally
            {
                if (raw != null) _cmdView.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }

        if (_paramCmdView != null)
        {
            byte* raw = null;
            _paramCmdView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
            try
            {
                HCompParamCmdQueueV2* q = (HCompParamCmdQueueV2*)(raw + _paramCmdView.PointerOffset);
                q->Magic    = PCmdMagic;
                q->Version  = PCmdVersion;
                q->Capacity = ParamCmdQueueCapacity;
                q->WriteIdx = 0u;
                q->Pad0 = 0u; q->Pad1 = 0u; q->Pad2 = 0u; q->Pad3 = 0u;
                Thread.MemoryBarrier();
            }
            finally
            {
                if (raw != null) _paramCmdView.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    public uint RequestRefresh() => SendCommand(CmdRefresh, 0, 0, null, null);
    public uint RequestSetPreset(string fullIniPath, bool saveCurrentFirst = false, bool enforceLumiaOnly = false, uint lumiaModuleMask = 0u)
    {
        int flags = (saveCurrentFirst ? 1 : 0) | (enforceLumiaOnly ? 2 : 0);
        return SendCommand(CmdSetPreset, flags, unchecked((int)lumiaModuleMask), fullIniPath, null);
    }
    public uint RequestSavePreset() => SendCommand(CmdSavePreset, 0, 0, null, null);
    public uint RequestSavePresetAs(string fullNewIniPath) => SendCommand(CmdSavePreset, 1, 0, fullNewIniPath, null);
    public uint RequestSetTechniqueState(string techName, int index, bool enabled, string? effectFile = null)
        => SendCommand(CmdSetTech, index, enabled ? 1 : 0, techName, effectFile);
    public uint RequestMoveTechnique(int index, int delta) => SendCommand(CmdMoveTech, index, delta < 0 ? -1 : 1, null, null);
    public uint RequestAutoSortLumia() => SendCommand(CmdAutoSort, 0, 0, null, null);
    public uint RequestSetEffectsState(bool enabled) => SendCommand(CmdSetEffects, enabled ? 1 : 0, 0, null, null);
    public uint RequestReloadAll() => SendCommand(CmdReloadAll, 0, 0, null, null);
    public uint RequestReorderTechnique(int fromIndex, int toIndex) => SendCommand(CmdReorderTech, fromIndex, toIndex, null, null);
    public uint RequestUndoOrder() => SendCommand(CmdUndoOrder, 0, 0, null, null);
    public uint RequestRedoOrder() => SendCommand(CmdRedoOrder, 0, 0, null, null);

    public uint RequestInspectEffect(string effectFile)
        => SendParamCommand(PCmdInspectEffect, effectFile, null, 0u, 1u, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public uint RequestSetUniformBool(string effectFile, string varName, bool value)
        => SendParamCommand(PCmdSetUniform, effectFile, varName, 0u, 1u, 0, 0, 0, 0, 0, value ? 1 : 0, 0, 0, 0);

    public uint RequestSetUniformFloat(string effectFile, string varName, int rows, float x, float y = 0f, float z = 0f, float w = 0f)
        => SendParamCommand(PCmdSetUniform, effectFile, varName, 1u, (uint)Math.Clamp(rows, 1, 4), 0, x, y, z, w, 0, 0, 0, 0);

    public uint RequestSetUniformInt(string effectFile, string varName, int rows, int x, int y = 0, int z = 0, int w = 0, bool isUint = false)
        => SendParamCommand(PCmdSetUniform, effectFile, varName, isUint ? 3u : 2u, (uint)Math.Clamp(rows, 1, 4), 0, 0, 0, 0, 0, x, y, z, w);

    public uint RequestResetUniform(string effectFile, string varName)
        => SendParamCommand(PCmdResetUniform, effectFile, varName, 0u, 1u, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public uint RequestResetAllUniforms(string effectFile)
        => SendParamCommand(PCmdResetAll, effectFile, null, 0u, 1u, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public uint RequestSetPerformanceMode(bool enabled)
        => SendParamCommand(PCmdSetPerfMode, null, null, 0u, 1u, enabled ? 1 : 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public uint SendCommand(uint cmdType, int arg0, int arg1, string? textArg, string? effectFile = null)
    {
        if (!IsReady || _cmdView == null || _disposed)
            return 0u;

        HCompCmdSlotV2 slot = default;
        slot.CmdSeq  = ++_cmdSeq;
        slot.CmdType = cmdType;
        slot.Arg0    = arg0;
        slot.Arg1    = arg1;
        WriteUtf8(textArg, slot.TextArg, 528);
        WriteUtf8(effectFile, slot.EffectFile, 64);

        byte* raw = null;
        _cmdView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompCmdQueueV2* q = (HCompCmdQueueV2*)(raw + _cmdView.PointerOffset);
            uint slotIdx = _cmdWriteIdx & (CmdQueueCapacity - 1u);
            HCompCmdSlotV2* dst = (HCompCmdSlotV2*)(q->Slots + slotIdx * (uint)sizeof(HCompCmdSlotV2));
            *dst = slot;
            Thread.MemoryBarrier();
            _cmdWriteIdx++;
            Volatile.Write(ref q->WriteIdx, _cmdWriteIdx);
        }
        finally
        {
            if (raw != null) _cmdView.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        return slot.CmdSeq;
    }

    private uint SendParamCommand(
        uint cmdType, string? effectFile, string? varName,
        uint valueType, uint rows, int arg0,
        float f0, float f1, float f2, float f3,
        int i0, int i1, int i2, int i3)
    {
        if (!IsReady || _paramCmdView == null || _disposed)
            return 0u;

        HCompParamCmdSlotV2 slot = default;
        slot.CmdSeq    = ++_paramCmdSeq;
        slot.CmdType   = cmdType;
        slot.ValueType = valueType;
        slot.Rows      = rows;
        slot.Arg0      = arg0;
        slot.FVal[0] = f0; slot.FVal[1] = f1; slot.FVal[2] = f2; slot.FVal[3] = f3;
        slot.IVal[0] = i0; slot.IVal[1] = i1; slot.IVal[2] = i2; slot.IVal[3] = i3;
        WriteUtf8(effectFile, slot.EffectFile, 64);
        WriteUtf8(varName, slot.VarName, 64);

        byte* raw = null;
        _paramCmdView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompParamCmdQueueV2* q = (HCompParamCmdQueueV2*)(raw + _paramCmdView.PointerOffset);
            uint slotIdx = _paramCmdWriteIdx & (ParamCmdQueueCapacity - 1u);
            HCompParamCmdSlotV2* dst = (HCompParamCmdSlotV2*)(q->Slots + slotIdx * (uint)sizeof(HCompParamCmdSlotV2));
            *dst = slot;
            Thread.MemoryBarrier();
            _paramCmdWriteIdx++;
            Volatile.Write(ref q->WriteIdx, _paramCmdWriteIdx);
        }
        finally
        {
            if (raw != null) _paramCmdView.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        return slot.CmdSeq;
    }

    public bool PollSnapshot()
    {
        if (!IsReady || _statView == null || _disposed)
            return false;

        byte* raw = null;
        _statView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompStatusV1* view = (HCompStatusV1*)(raw + _statView.PointerOffset);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint seq1 = Volatile.Read(ref view->Sequence);
                if ((seq1 & 1u) != 0u)
                    continue;
                if (seq1 == 0u)
                    return false;
                if (seq1 == _lastObservedStatSeq && _lastObservedHeartbeat > 0u)
                    return true;

                Thread.MemoryBarrier();
                uint magic          = view->Magic;
                uint version        = view->Version;
                uint lastHandledSeq = view->LastHandledCmdSeq;
                uint heartbeat      = view->BridgeHeartbeat;
                uint fxEnabled      = view->EffectsEnabled;
                uint rawTechCount   = view->TechniqueCount;
                uint lastCmdResult  = view->LastCmdResult;

                if (magic != StatMagic || version != StatVersion || heartbeat == 0u)
                    return false;

                int count = Math.Clamp((int)rawTechCount, 0, MaxTechniques);
                fixed (byte* pDst = _pathScratch)
                {
                    Buffer.MemoryCopy(view->CurrentPresetPath, pDst, 528, 528);
                }

                if (count > 0)
                {
                    fixed (HCompTechEntryV1* tDst = _techScratch)
                    {
                        long bytes = (long)count * sizeof(HCompTechEntryV1);
                        Buffer.MemoryCopy(view->Techniques, tDst, (long)MaxTechniques * sizeof(HCompTechEntryV1), bytes);
                    }
                }

                Thread.MemoryBarrier();
                uint seq2 = Volatile.Read(ref view->Sequence);
                if (seq1 != seq2)
                    continue;

                _lastObservedStatSeq = seq1;
                if (heartbeat == _lastObservedHeartbeat)
                    return true;

                _lastObservedHeartbeat = heartbeat;
                EffectsEnabled         = fxEnabled != 0u;
                LastHandledCmdSeq      = lastHandledSeq;
                LastCmdResult          = lastCmdResult;

                fixed (byte* pDst = _pathScratch)
                {
                    CurrentPresetPath = ReadUtf8NullTerminated(pDst, 528);
                }

                _techniques.Clear();
                fixed (HCompTechEntryV1* tBase = _techScratch)
                {
                    for (int i = 0; i < count; i++)
                    {
                        HCompTechEntryV1* entry = tBase + i;
                        string name = ReadUtf8NullTerminated(entry->Name, 64);
                        string fx   = ReadUtf8NullTerminated(entry->EffectFile, 64);
                        _techniques.Add(new LiveTechniqueItem(
                            Index: i,
                            Name: name,
                            EffectFile: fx,
                            Enabled: entry->Enabled != 0u,
                            IsLumia: (entry->Flags & 1u) != 0u,
                            Key: $"{name}@{fx}",
                            SelectLabel: $"{name}##sel"));
                    }
                }
                return true;
            }
        }
        finally
        {
            if (raw != null) _statView.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        return false;
    }

    public bool PollParamSnapshot(string? activeDragKey = null)
    {
        if (!IsReady || _paramDatView == null || _disposed)
            return false;

        byte* raw = null;
        _paramDatView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompParamSnapshotV2* view = (HCompParamSnapshotV2*)(raw + _paramDatView.PointerOffset);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint seq1 = Volatile.Read(ref view->Sequence);
                if ((seq1 & 1u) != 0u)
                    continue;
                if (seq1 == 0u)
                    return false;
                if (seq1 == _lastObservedParamSeq)
                    return true;

                Thread.MemoryBarrier();
                uint magic           = view->Magic;
                uint version         = view->Version;
                uint lastHandledSeq  = view->LastHandledCmdSeq;
                uint rawParamCount   = view->ParamCount;
                uint perfMode        = view->PerformanceMode;
                uint totalFound      = view->TotalUniformsFound;
                uint lastCmdResult   = view->LastCmdResult;
                uint entriesVersion  = view->EntriesVersion;

                if (magic != PDatMagic || version != PDatVersion)
                    return false;

                bool entriesChanged = (entriesVersion != _lastObservedEntriesVersion);
                int count = entriesChanged ? Math.Clamp((int)rawParamCount, 0, MaxParams) : 0;

                if (entriesChanged)
                {
                    fixed (byte* fxDst = _fxScratch)
                    {
                        Buffer.MemoryCopy(view->EffectFile, fxDst, 64, 64);
                    }
                    if (count > 0)
                    {
                        fixed (HCompParamEntryV2* eDst = _paramScratch)
                        {
                            long bytes = (long)count * sizeof(HCompParamEntryV2);
                            Buffer.MemoryCopy(view->Entries, eDst, (long)MaxParams * sizeof(HCompParamEntryV2), bytes);
                        }
                    }
                }

                Thread.MemoryBarrier();
                uint seq2 = Volatile.Read(ref view->Sequence);
                if (seq1 != seq2)
                    continue;

                _lastObservedParamSeq  = seq1;
                LastParamHandledCmdSeq = lastHandledSeq;
                LastParamCmdResult     = lastCmdResult;
                PerformanceModeEnabled = perfMode != 0u;

                if (!entriesChanged)
                    return true;

                _lastObservedEntriesVersion = entriesVersion;
                TotalUniformsFound          = (int)totalFound;

                string newEffectFile;
                fixed (byte* fxDst = _fxScratch)
                {
                    newEffectFile = ReadUtf8NullTerminated(fxDst, 64);
                }

                // Preserve active slider value during drag if a settle/refresh snapshot arrives mid-drag
                LiveParamItem? preservedDrag = null;
                if (!string.IsNullOrEmpty(activeDragKey) &&
                    string.Equals(InspectedEffectFile, newEffectFile, StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = 0; i < _parameters.Count; i++)
                    {
                        if (string.Equals($"{InspectedEffectFile}:{_parameters[i].VarName}", activeDragKey, StringComparison.Ordinal))
                        {
                            preservedDrag = _parameters[i];
                            break;
                        }
                    }
                }

                InspectedEffectFile = newEffectFile;
                _parameters.Clear();

                fixed (HCompParamEntryV2* eBase = _paramScratch)
                {
                    for (int i = 0; i < count; i++)
                    {
                        HCompParamEntryV2* e = eBase + i;
                        string varName = ReadUtf8NullTerminated(e->VarName, 64);
                        string rawItems = ReadUtf8NullTerminated(e->Items, 512);
                        string[] items = string.IsNullOrEmpty(rawItems) ? [] : rawItems.Split('|');

                        float minVal  = SanitizeFloat(e->MinVal, 0f);
                        float maxVal  = SanitizeFloat(e->MaxVal, e->BaseType == 1u ? 1f : 100f);
                        float stepVal = SanitizeFloat(e->StepVal, e->BaseType == 1u ? 0.01f : 1f);

                        var item = new LiveParamItem
                        {
                            VarName  = varName,
                            Label    = ReadUtf8NullTerminated(e->Label, 64),
                            Category = ReadUtf8NullTerminated(e->Category, 48),
                            Tooltip  = ReadUtf8NullTerminated(e->Tooltip, 128),
                            Items    = items,
                            BaseType = e->BaseType,
                            Rows     = Math.Clamp((int)e->Rows, 1, 4),
                            UiType   = e->UiType,
                            HasMin   = (e->Flags & 1u) != 0u && float.IsFinite(e->MinVal),
                            HasMax   = (e->Flags & 2u) != 0u && float.IsFinite(e->MaxVal),
                            HasStep  = (e->Flags & 4u) != 0u && float.IsFinite(e->StepVal) && e->StepVal > 0f,
                            MinVal   = minVal,
                            MaxVal   = maxVal,
                            StepVal  = stepVal,
                            F0 = SanitizeFloat(e->FVal[0], 0f),
                            F1 = SanitizeFloat(e->FVal[1], 0f),
                            F2 = SanitizeFloat(e->FVal[2], 0f),
                            F3 = SanitizeFloat(e->FVal[3], 0f),
                            I0 = e->IVal[0], I1 = e->IVal[1], I2 = e->IVal[2], I3 = e->IVal[3],
                        };

                        if (preservedDrag != null && string.Equals(preservedDrag.VarName, varName, StringComparison.Ordinal))
                        {
                            item.F0 = preservedDrag.F0; item.F1 = preservedDrag.F1;
                            item.F2 = preservedDrag.F2; item.F3 = preservedDrag.F3;
                            item.I0 = preservedDrag.I0; item.I1 = preservedDrag.I1;
                            item.I2 = preservedDrag.I2; item.I3 = preservedDrag.I3;
                        }

                        _parameters.Add(item);
                    }
                }
                return true;
            }
        }
        finally
        {
            if (raw != null) _paramDatView.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        return false;
    }

    private static float SanitizeFloat(float v, float fallback)
        => float.IsFinite(v) ? v : fallback;

    private static void WriteUtf8(string? text, byte* dst, int maxLen)
    {
        if (maxLen <= 0)
            return;
        if (string.IsNullOrEmpty(text) || maxLen == 1)
        {
            dst[0] = 0;
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int copyLen = Math.Min(utf8.Length, maxLen - 1);
        // Never slice through a multi-byte UTF-8 character sequence
        if (copyLen < utf8.Length)
        {
            while (copyLen > 0 && (utf8[copyLen] & 0xC0) == 0x80)
                copyLen--;
        }

        for (int i = 0; i < copyLen; i++)
            dst[i] = utf8[i];
        dst[copyLen] = 0;
    }

    private static string ReadUtf8NullTerminated(byte* ptr, int maxLen)
    {
        int len = 0;
        while (len < maxLen && ptr[len] != 0)
            len++;
        if (len == 0)
            return string.Empty;
        return Encoding.UTF8.GetString(ptr, len);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsReady = false;
        try { _cmdView?.Dispose(); } catch { }
        try { _cmdMmf?.Dispose(); } catch { }
        try { _statView?.Dispose(); } catch { }
        try { _statMmf?.Dispose(); } catch { }
        try { _paramCmdView?.Dispose(); } catch { }
        try { _paramCmdMmf?.Dispose(); } catch { }
        try { _paramDatView?.Dispose(); } catch { }
        try { _paramDatMmf?.Dispose(); } catch { }
        _cmdView = null;
        _cmdMmf = null;
        _statView = null;
        _statMmf = null;
        _paramCmdView = null;
        _paramCmdMmf = null;
        _paramDatView = null;
        _paramDatMmf = null;
    }
}
