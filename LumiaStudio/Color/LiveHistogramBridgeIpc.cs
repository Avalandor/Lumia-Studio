using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace LumiaStudio;

/// <summary>
/// Shared-memory IPC layout for Zero-Stall 20 Hz Floating Live Histogram.
/// Exact byte-for-byte ABI match with HSLiveHistogramIpcV1 in Bridge\Engine\LiveHistogramCapture.hpp (4,128 bytes).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSLiveHistogramIpcV1
{
    public uint Magic;             // offset 0   ('LHIS')
    public uint Version;           // offset 4   (1)
    public uint Enabled;           // offset 8   (written by C#: 0 = Off / zero overhead, 1 = Active)
    public uint FrameRev;          // offset 12  (incremented by C++ with release barrier)

    public uint TotalSamples;      // offset 16
    public float ShadowClipPct;    // offset 20  (% pixels Luma <= 2)
    public float HighlightClipPct; // offset 24  (% pixels Luma >= 253)
    public uint Flags;             // offset 28  (bit 0 = HDR/scRGB input, bit 1 = hardware mipmap active)

    public fixed uint BinR[256];    // offset 32..1055
    public fixed uint BinG[256];    // offset 1056..2079
    public fixed uint BinB[256];    // offset 2080..3103
    public fixed uint BinLuma[256]; // offset 3104..4127
}

/// <summary>
/// Pure C# (zero-Dalamud) IPC channel for the Floating Live Histogram.
/// Sets Enabled = 0 whenever the floating window is closed (0% GPU/CPU overhead, 0 KB VRAM).
/// Copies the 256-bin arrays only when FrameRev advances.
/// </summary>
public sealed unsafe class LiveHistogramBridgeIpc : IDisposable
{
    public const uint IpcMagic   = 0x4C484953u; // 'LHIS'
    public const uint IpcVersion = 1u;

    public static string IpcMapName { get; } = $@"Local\LumiaLiveHistogramIPC_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _acc;
    private HSLiveHistogramIpcV1* _ptr;
    private uint _lastFrameRev;
    private bool _lastEnabled;
    private bool _disposed;

    public bool IsReady => _ptr != null && !_disposed;
    public bool HasLiveData { get; private set; }
    public uint LastFrameRev => _lastFrameRev;
    public uint TotalSamples { get; private set; }
    public float ShadowClipPct { get; private set; }
    public float HighlightClipPct { get; private set; }
    public bool IsHdrInput { get; private set; }
    public string LastError { get; private set; } = string.Empty;

    public readonly uint[] BinR = new uint[256];
    public readonly uint[] BinG = new uint[256];
    public readonly uint[] BinB = new uint[256];
    public readonly uint[] BinLuma = new uint[256];

    public LiveHistogramBridgeIpc()
    {
        try
        {
            _mmf = MemoryMappedFile.CreateOrOpen(
                IpcMapName,
                BridgeAbiContract.HSLiveHistogramIpcV1Size,
                MemoryMappedFileAccess.ReadWrite);
            _acc = _mmf.CreateViewAccessor(0, BridgeAbiContract.HSLiveHistogramIpcV1Size, MemoryMappedFileAccess.ReadWrite);
            byte* p = null;
            _acc.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            _ptr = (HSLiveHistogramIpcV1*)p;
            if (_ptr != null)
            {
                _ptr->Magic        = IpcMagic;
                _ptr->Version      = IpcVersion;
                _ptr->Enabled      = 0u;
                _ptr->FrameRev     = 0u;
                _ptr->TotalSamples = 0u;
                Thread.MemoryBarrier();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            CleanupViews();
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || _ptr == null)
            return;

        if (_lastEnabled == enabled)
            return;

        _lastEnabled = enabled;
        _ptr->Magic   = IpcMagic;
        _ptr->Version = IpcVersion;
        Volatile.Write(ref _ptr->Enabled, enabled ? 1u : 0u);
        if (!enabled)
            HasLiveData = false;
    }

    /// <summary>
    /// Polls the MMF for new histogram bins (zero-copy when FrameRev hasn't changed).
    /// Returns true if new bins were copied this frame.
    /// </summary>
    public bool Poll()
    {
        if (_disposed || _ptr == null || !_lastEnabled)
            return false;

        uint rev = Volatile.Read(ref _ptr->FrameRev);
        if (rev == 0u || rev == _lastFrameRev)
            return false;

        Thread.MemoryBarrier();
        uint total = _ptr->TotalSamples;
        if (total == 0u)
            return false;

        for (int i = 0; i < 256; i++)
        {
            BinR[i]    = _ptr->BinR[i];
            BinG[i]    = _ptr->BinG[i];
            BinB[i]    = _ptr->BinB[i];
            BinLuma[i] = _ptr->BinLuma[i];
        }

        TotalSamples     = total;
        ShadowClipPct    = Math.Clamp(float.IsFinite(_ptr->ShadowClipPct) ? _ptr->ShadowClipPct : 0f, 0f, 100f);
        HighlightClipPct = Math.Clamp(float.IsFinite(_ptr->HighlightClipPct) ? _ptr->HighlightClipPct : 0f, 0f, 100f);
        IsHdrInput       = (_ptr->Flags & 1u) != 0u;
        _lastFrameRev    = rev;
        HasLiveData      = true;
        return true;
    }

    private void CleanupViews()
    {
        if (_ptr != null && _acc != null)
        {
            try { _acc.SafeMemoryMappedViewHandle.ReleasePointer(); } catch { }
            _ptr = null;
        }
        try { _acc?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
        _acc = null;
        _mmf = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_ptr != null)
        {
            try { Volatile.Write(ref _ptr->Enabled, 0u); } catch { }
        }
        _disposed = true;
        CleanupViews();
    }
}
