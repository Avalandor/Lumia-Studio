using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace LumiaStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompCmdV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint CmdSeq;
    public uint CmdType;
    public int  Arg0;
    public int  Arg1;
    public uint Pad0;
    public fixed byte TextArg[528];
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
public unsafe struct HCompParamCmdV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint CmdSeq;
    public uint CmdType;
    public uint ValueType; // 0=bool, 1=float, 2=int, 3=uint
    public uint Rows;      // 1..4
    public int  Arg0;
    public fixed float FVal[4];
    public fixed int   IVal[4];
    public fixed byte  EffectFile[64];
    public fixed byte  VarName[64];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamEntryV1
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
    public fixed byte  Items[192];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCompParamSnapshotV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint LastHandledCmdSeq;
    public uint ParamCount;
    public uint PerformanceMode;
    public uint TotalUniformsFound;
    public uint LastCmdResult;
    public fixed byte EffectFile[64];
    public fixed byte Entries[ReShadeComposerIpc.MaxParams * 560];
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
/// On-demand ReShade 6 Preset Composer &amp; External Parameter Inspector IPC channel (Channel 10 + 10B).
/// Zero per-frame overhead when idle — sends discrete commands and polls snapshots only when open.
/// </summary>
public sealed unsafe class ReShadeComposerIpc : IDisposable
{
    public const uint CmdMagic    = 0x48434D31u; // 'HCM1'
    public const uint CmdVersion  = 1u;
    public const uint StatMagic   = 0x48435331u; // 'HCS1'
    public const uint StatVersion = 2u;
    public const int  MaxTechniques = 1024;

    public const uint PCmdMagic   = 0x48435031u; // 'HCP1'
    public const uint PCmdVersion = 1u;
    public const uint PDatMagic   = 0x48435053u; // 'HCPS'
    public const uint PDatVersion = 1u;
    public const int  MaxParams   = 64;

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

    public static string CmdMapName { get; }       = $@"Local\LumiaComposerCmd_v1_{Environment.ProcessId}";
    public static string StatusMapName { get; }    = $@"Local\LumiaComposerStatus_v2_{Environment.ProcessId}";
    public static string ParamCmdMapName { get; }  = $@"Local\LumiaComposerParamCmd_v1_{Environment.ProcessId}";
    public static string ParamDataMapName { get; } = $@"Local\LumiaComposerParamData_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _cmdMmf;
    private MemoryMappedViewAccessor? _cmdView;
    private MemoryMappedFile? _statMmf;
    private MemoryMappedViewAccessor? _statView;

    private MemoryMappedFile? _paramCmdMmf;
    private MemoryMappedViewAccessor? _paramCmdView;
    private MemoryMappedFile? _paramDatMmf;
    private MemoryMappedViewAccessor? _paramDatView;

    private uint _writeSeq;
    private uint _cmdSeq;
    private uint _lastObservedStatSeq;
    private uint _lastObservedHeartbeat;

    private uint _paramWriteSeq;
    private uint _paramCmdSeq;
    private uint _lastObservedParamSeq;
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
    public bool PerformanceModeEnabled { get; private set; }
    public int TotalUniformsFound { get; private set; }
    public IReadOnlyList<LiveParamItem> Parameters => _parameters;
    private readonly List<LiveParamItem> _parameters = [];

    public ReShadeComposerIpc()
    {
        try
        {
            _cmdMmf = MemoryMappedFile.CreateOrOpen(CmdMapName, BridgeAbiContract.HCompCmdV1Size, MemoryMappedFileAccess.ReadWrite);
            _cmdView = _cmdMmf.CreateViewAccessor(0, BridgeAbiContract.HCompCmdV1Size, MemoryMappedFileAccess.ReadWrite);
            _statMmf = MemoryMappedFile.CreateOrOpen(StatusMapName, BridgeAbiContract.HCompStatusV1Size, MemoryMappedFileAccess.ReadWrite);
            _statView = _statMmf.CreateViewAccessor(0, BridgeAbiContract.HCompStatusV1Size, MemoryMappedFileAccess.ReadWrite);

            _paramCmdMmf = MemoryMappedFile.CreateOrOpen(ParamCmdMapName, BridgeAbiContract.HCompParamCmdV1Size, MemoryMappedFileAccess.ReadWrite);
            _paramCmdView = _paramCmdMmf.CreateViewAccessor(0, BridgeAbiContract.HCompParamCmdV1Size, MemoryMappedFileAccess.ReadWrite);
            _paramDatMmf = MemoryMappedFile.CreateOrOpen(ParamDataMapName, BridgeAbiContract.HCompParamSnapshotV1Size, MemoryMappedFileAccess.ReadWrite);
            _paramDatView = _paramDatMmf.CreateViewAccessor(0, BridgeAbiContract.HCompParamSnapshotV1Size, MemoryMappedFileAccess.ReadWrite);

            IsReady = true;
        }
        catch
        {
            Dispose();
        }
    }

    public uint RequestRefresh() => SendCommand(CmdRefresh, 0, 0, null);
    public uint RequestSetPreset(string fullIniPath, bool saveCurrentFirst = false, bool enforceLumiaOnly = false)
    {
        int flags = (saveCurrentFirst ? 1 : 0) | (enforceLumiaOnly ? 2 : 0);
        return SendCommand(CmdSetPreset, flags, 0, fullIniPath);
    }
    public uint RequestSavePreset() => SendCommand(CmdSavePreset, 0, 0, null);
    public uint RequestSetTechniqueState(string techName, int index, bool enabled) => SendCommand(CmdSetTech, index, enabled ? 1 : 0, techName);
    public uint RequestMoveTechnique(int index, int delta) => SendCommand(CmdMoveTech, index, delta < 0 ? -1 : 1, null);
    public uint RequestAutoSortLumia() => SendCommand(CmdAutoSort, 0, 0, null);
    public uint RequestSetEffectsState(bool enabled) => SendCommand(CmdSetEffects, enabled ? 1 : 0, 0, null);
    public uint RequestReloadAll() => SendCommand(CmdReloadAll, 0, 0, null);
    public uint RequestReorderTechnique(int fromIndex, int toIndex) => SendCommand(CmdReorderTech, fromIndex, toIndex, null);
    public uint RequestUndoOrder() => SendCommand(CmdUndoOrder, 0, 0, null);
    public uint RequestRedoOrder() => SendCommand(CmdRedoOrder, 0, 0, null);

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

    public uint SendCommand(uint cmdType, int arg0, int arg1, string? textArg)
    {
        if (!IsReady || _cmdView == null || _disposed)
            return 0u;

        HCompCmdV1 cmd = default;
        cmd.Magic   = CmdMagic;
        cmd.Version = CmdVersion;
        cmd.CmdSeq  = ++_cmdSeq;
        cmd.CmdType = cmdType;
        cmd.Arg0    = arg0;
        cmd.Arg1    = arg1;

        WriteUtf8(textArg, cmd.TextArg, 528);

        uint odd = ++_writeSeq | 1u;
        _writeSeq = odd;
        cmd.Sequence = odd;
        _cmdView.Write(8, odd);
        Thread.MemoryBarrier();
        _cmdView.Write(0, ref cmd);
        Thread.MemoryBarrier();
        uint even = ++_writeSeq;
        _cmdView.Write(8, even);

        return cmd.CmdSeq;
    }

    private uint SendParamCommand(
        uint cmdType, string? effectFile, string? varName,
        uint valueType, uint rows, int arg0,
        float f0, float f1, float f2, float f3,
        int i0, int i1, int i2, int i3)
    {
        if (!IsReady || _paramCmdView == null || _disposed)
            return 0u;

        HCompParamCmdV1 cmd = default;
        cmd.Magic     = PCmdMagic;
        cmd.Version   = PCmdVersion;
        cmd.CmdSeq    = ++_paramCmdSeq;
        cmd.CmdType   = cmdType;
        cmd.ValueType = valueType;
        cmd.Rows      = rows;
        cmd.Arg0      = arg0;
        cmd.FVal[0] = f0; cmd.FVal[1] = f1; cmd.FVal[2] = f2; cmd.FVal[3] = f3;
        cmd.IVal[0] = i0; cmd.IVal[1] = i1; cmd.IVal[2] = i2; cmd.IVal[3] = i3;

        WriteUtf8(effectFile, cmd.EffectFile, 64);
        WriteUtf8(varName, cmd.VarName, 64);

        uint odd = ++_paramWriteSeq | 1u;
        _paramWriteSeq = odd;
        cmd.Sequence = odd;
        _paramCmdView.Write(8, odd);
        Thread.MemoryBarrier();
        _paramCmdView.Write(0, ref cmd);
        Thread.MemoryBarrier();
        uint even = ++_paramWriteSeq;
        _paramCmdView.Write(8, even);

        return cmd.CmdSeq;
    }

    public bool PollSnapshot()
    {
        if (!IsReady || _statView == null || _disposed)
            return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint seq1 = _statView.ReadUInt32(8);
            if ((seq1 & 1u) != 0u)
                continue;
            if (seq1 == 0u)
                return false;
            if (seq1 == _lastObservedStatSeq && _lastObservedHeartbeat > 0u)
                return true;

            Thread.MemoryBarrier();
            _statView.Read(0, out HCompStatusV1 snap);
            Thread.MemoryBarrier();
            uint seq2 = _statView.ReadUInt32(8);

            if (seq1 != seq2)
                continue;

            if (snap.Magic != StatMagic || snap.Version != StatVersion || snap.BridgeHeartbeat == 0u)
                return false;

            _lastObservedStatSeq = seq1;
            if (snap.BridgeHeartbeat == _lastObservedHeartbeat)
                return true;

            _lastObservedHeartbeat = snap.BridgeHeartbeat;
            EffectsEnabled         = snap.EffectsEnabled != 0u;
            LastHandledCmdSeq      = snap.LastHandledCmdSeq;
            LastCmdResult          = snap.LastCmdResult;
            CurrentPresetPath      = ReadUtf8NullTerminated(snap.CurrentPresetPath, 528);

            _techniques.Clear();
            int count = Math.Clamp((int)snap.TechniqueCount, 0, MaxTechniques);
            byte* basePtr = snap.Techniques;
            for (int i = 0; i < count; i++)
            {
                HCompTechEntryV1* entry = (HCompTechEntryV1*)(basePtr + i * sizeof(HCompTechEntryV1));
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
            return true;
        }

        return false;
    }

    public bool PollParamSnapshot()
    {
        if (!IsReady || _paramDatView == null || _disposed)
            return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint seq1 = _paramDatView.ReadUInt32(8);
            if ((seq1 & 1u) != 0u || seq1 == 0u)
                return false;

            if (seq1 == _lastObservedParamSeq)
                return true;

            Thread.MemoryBarrier();
            _paramDatView.Read(0, out HCompParamSnapshotV1 snap);
            Thread.MemoryBarrier();
            uint seq2 = _paramDatView.ReadUInt32(8);

            if (seq1 != seq2)
                continue;

            if (snap.Magic != PDatMagic || snap.Version != PDatVersion)
                return false;

            _lastObservedParamSeq  = seq1;
            PerformanceModeEnabled = snap.PerformanceMode != 0u;
            TotalUniformsFound     = (int)snap.TotalUniformsFound;
            InspectedEffectFile    = ReadUtf8NullTerminated(snap.EffectFile, 64);

            _parameters.Clear();
            int count = Math.Clamp((int)snap.ParamCount, 0, MaxParams);
            byte* basePtr = snap.Entries;
            for (int i = 0; i < count; i++)
            {
                HCompParamEntryV1* e = (HCompParamEntryV1*)(basePtr + i * sizeof(HCompParamEntryV1));
                string rawItems = ReadUtf8NullTerminated(e->Items, 192);
                string[] items = string.IsNullOrEmpty(rawItems) ? [] : rawItems.Split('|');

                float minVal = SanitizeFloat(e->MinVal, 0f);
                float maxVal = SanitizeFloat(e->MaxVal, e->BaseType == 1u ? 1f : 100f);
                float stepVal = SanitizeFloat(e->StepVal, e->BaseType == 1u ? 0.01f : 1f);

                _parameters.Add(new LiveParamItem
                {
                    VarName  = ReadUtf8NullTerminated(e->VarName, 64),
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
                });
            }
            return true;
        }

        return false;
    }

    private static float SanitizeFloat(float v, float fallback)
        => float.IsFinite(v) ? v : fallback;

    private static void WriteUtf8(string? text, byte* dst, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 1)
            return;
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int copyLen = Math.Min(utf8.Length, maxLen - 1);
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
