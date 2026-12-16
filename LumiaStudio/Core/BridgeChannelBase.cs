using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LumiaStudio;

/// <summary>
/// Common 16-byte prefix shared by every shader IPC data struct (offset 0..15).
/// Verified by <see cref="BridgeAbiContract"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct BridgeDataHeader
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;
}

/// <summary>
/// Common 24-byte prefix shared by every shader IPC status struct (offset 0..23).
/// Verified by <see cref="BridgeAbiContract"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct BridgeStatusHeader
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
}

/// <summary>
/// Generic shared-memory IPC channel base for Lumia Studio ReShade Bridge shader channels.
/// Centralizes PID-scoped MMF lifecycle, lock-free Seqlock writes (odd -> barrier -> payload -> barrier -> even),
/// heartbeat stale detection, retry cooldown, and clean shutdown signaling.
/// </summary>
public abstract class BridgeChannelBase<TData, TStatus> : IDisposable
    where TData : unmanaged
    where TStatus : unmanaged
{
    protected const int SequenceFieldOffset = 8;
    protected const int StatusRetryCooldownTicks = 60;
    protected const int HeartbeatStaleLimit = 90;

    private readonly uint _dataMagic;
    private readonly uint _dataVersion;
    private readonly string _statusMapName;
    private readonly uint _statusMagic;
    private readonly uint _statusVersion;
    private readonly bool _createStatusMap;

    private MemoryMappedFile? _dataMmf;
    private MemoryMappedViewAccessor? _dataView;
    private uint _sequence; // Always even when idle; odd during seqlock write

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusView;
    private uint _lastHeartbeat;
    private int _stalePolls = 999;
    private int _statusRetryCooldown;
    private bool _disposed;

    public uint BridgeVersion { get; protected set; }
    public bool IsReady => _dataView != null;
    public string? LastError { get; private set; }
    public int ErrorCount { get; private set; }

    protected void RecordError(string stage, Exception ex)
    {
        ErrorCount++;
        LastError = $"{stage}: {ex.GetType().Name} - {ex.Message}";
    }

    protected BridgeChannelBase(
        string dataMapName,
        uint dataMagic,
        uint dataVersion,
        int expectedDataSize,
        string statusMapName,
        uint statusMagic,
        uint statusVersion,
        int expectedStatusSize,
        bool createStatusMap = false,
        bool readWriteDataView = false)
    {
        BridgeAbiContract.EnsureSize<TData>(expectedDataSize);
        BridgeAbiContract.EnsureSize<TStatus>(expectedStatusSize);

        _dataMagic = dataMagic;
        _dataVersion = dataVersion;
        _statusMapName = statusMapName;
        _statusMagic = statusMagic;
        _statusVersion = statusVersion;
        _createStatusMap = createStatusMap;

        try
        {
            _dataMmf = MemoryMappedFile.CreateOrOpen(dataMapName, expectedDataSize, MemoryMappedFileAccess.ReadWrite);
            _dataView = _dataMmf.CreateViewAccessor(
                0,
                expectedDataSize,
                readWriteDataView ? MemoryMappedFileAccess.ReadWrite : MemoryMappedFileAccess.Write);
        }
        catch (Exception ex)
        {
            RecordError("OpenData", ex);
            CloseData();
        }

        if (_createStatusMap)
        {
            try
            {
                _statusMmf = MemoryMappedFile.CreateOrOpen(_statusMapName, expectedStatusSize, MemoryMappedFileAccess.ReadWrite);
                _statusView = _statusMmf.CreateViewAccessor(0, expectedStatusSize, MemoryMappedFileAccess.Read);
            }
            catch (Exception ex)
            {
                RecordError("CreateStatus", ex);
                CloseStatus();
            }
        }
    }

    /// <summary>
    /// Writes a payload using the strict lock-free Seqlock protocol:
    /// 1) Write odd sequence at offset 8 + MemoryBarrier
    /// 2) Write full payload struct with header (Magic, Version, oddSeq)
    /// 3) MemoryBarrier + write even sequence at offset 8
    /// </summary>
    protected void WriteSeqlock(ref TData data)
    {
        if (_dataView == null)
            return;

        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        ref BridgeDataHeader hdr = ref Unsafe.As<TData, BridgeDataHeader>(ref data);
        hdr.Magic = _dataMagic;
        hdr.Version = _dataVersion;
        hdr.Sequence = oddSeq;

        try
        {
            _dataView.Write(SequenceFieldOffset, oddSeq);
            Thread.MemoryBarrier();
            _dataView.Write(0, ref data);
            Thread.MemoryBarrier();
            _dataView.Write(SequenceFieldOffset, evenSeq);
        }
        catch (Exception ex)
        {
            RecordError("WriteSeqlock", ex);
        }
    }

    /// <summary>
    /// Polls the channel status MMF, validates magic/version and bridge heartbeat freshness.
    /// Returns true if the bridge is alive and <paramref name="status"/> contains valid data.
    /// </summary>
    protected bool TryPollStatus(out TStatus status, bool requireNonZeroHeartbeat = false)
    {
        status = default;

        if (_statusView == null)
        {
            if (_createStatusMap)
                return false;

            if (_statusRetryCooldown > 0)
            {
                _statusRetryCooldown--;
                return false;
            }
            _statusRetryCooldown = StatusRetryCooldownTicks;

            try
            {
                _statusMmf = MemoryMappedFile.OpenExisting(_statusMapName, MemoryMappedFileRights.Read);
                _statusView = _statusMmf.CreateViewAccessor(0, Unsafe.SizeOf<TStatus>(), MemoryMappedFileAccess.Read);
                LastError = null;
            }
            catch (Exception ex)
            {
                RecordError("OpenStatus", ex);
                CloseStatus();
                BridgeVersion = 0;
                return false;
            }
        }

        try
        {
            _statusView.Read(0, out status);
        }
        catch (Exception ex)
        {
            RecordError("ReadStatus", ex);
            if (!_createStatusMap)
                CloseStatus();
            BridgeVersion = 0;
            return false;
        }

        ref BridgeStatusHeader hdr = ref Unsafe.As<TStatus, BridgeStatusHeader>(ref status);
        if (hdr.Magic != _statusMagic || hdr.Version != _statusVersion)
            return false;

        if (hdr.BridgeHeartbeat != _lastHeartbeat)
        {
            _lastHeartbeat = hdr.BridgeHeartbeat;
            _stalePolls = 0;
        }
        else if (_stalePolls < 1000)
        {
            _stalePolls++;
        }

        bool isStale = requireNonZeroHeartbeat
            ? (_lastHeartbeat == 0 || _stalePolls >= HeartbeatStaleLimit)
            : (_stalePolls > HeartbeatStaleLimit);

        if (isStale)
        {
            if (requireNonZeroHeartbeat)
                BridgeVersion = 0;
            return false;
        }

        BridgeVersion = hdr.BridgeVersion;
        return true;
    }

    protected static ShaderConnectionStatus MapShaderStatus(ref TStatus status, bool checkShaderBeforeEffects = false)
    {
        ref BridgeStatusHeader hdr = ref Unsafe.As<TStatus, BridgeStatusHeader>(ref status);
        if (checkShaderBeforeEffects)
        {
            if (hdr.ShaderState == 0)
                return ShaderConnectionStatus.ShaderNotInstalled;
            if (hdr.EffectsEnabled == 0)
                return ShaderConnectionStatus.ReshadeEffectsOff;
            return hdr.ShaderState == 1
                ? ShaderConnectionStatus.ShaderDisabled
                : ShaderConnectionStatus.ShaderEnabled;
        }

        if (hdr.EffectsEnabled == 0)
            return ShaderConnectionStatus.ReshadeEffectsOff;

        return hdr.ShaderState switch
        {
            2 => ShaderConnectionStatus.ShaderEnabled,
            1 => ShaderConnectionStatus.ShaderDisabled,
            _ => ShaderConnectionStatus.ShaderNotInstalled,
        };
    }

    protected static ColorConnectionStatus MapColorStatus(ref TStatus status, bool hasUniforms)
    {
        ref BridgeStatusHeader hdr = ref Unsafe.As<TStatus, BridgeStatusHeader>(ref status);
        if (hdr.EffectsEnabled == 0)
            return ColorConnectionStatus.ReShadeEffectsOff;
        if (hdr.ShaderState == 0 || !hasUniforms)
            return ColorConnectionStatus.ShaderNotFound;
        if (hdr.ShaderState == 1)
            return ColorConnectionStatus.ShaderDisabled;

        return ColorConnectionStatus.ConnectedAndEnabled;
    }

    /// <summary>
    /// Optional hook to populate channel-specific fields in the Active=0 shutdown payload written during Dispose().
    /// </summary>
    protected virtual void OnPrepareShutdownPayload(ref TData off)
    {
    }

    protected void CloseStatus()
    {
        try { _statusView?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        _statusView = null;
        _statusMmf = null;
    }

    private void CloseData()
    {
        try { _dataView?.Dispose(); } catch { }
        try { _dataMmf?.Dispose(); } catch { }
        _dataView = null;
        _dataMmf = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_dataView != null)
        {
            try
            {
                TData off = default;
                ref BridgeDataHeader hdr = ref Unsafe.As<TData, BridgeDataHeader>(ref off);
                hdr.Active = 0u;
                OnPrepareShutdownPayload(ref off);
                WriteSeqlock(ref off);
            }
            catch { }
        }

        CloseStatus();
        CloseData();
    }
}
