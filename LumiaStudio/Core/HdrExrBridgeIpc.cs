using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace LumiaStudio;

public enum HdrExrStatusCode : uint
{
    Idle              = 0u,
    Ok                = 1u,
    Busy              = 2u,
    NoHdrBuffer       = 3u,
    UnsupportedFormat = 4u,
    ReadbackFailed    = 5u,
    InvalidPath       = 6u,
    WriteFailed       = 7u,
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSHdrExrIpcV1
{
    // Request Block (written by C# plugin; RequestSeq written last with release barrier)
    public uint Magic;                // 'HEXR' (0x48455852)
    public uint Version;              // 1
    public uint RequestSeq;           // Monotonic request counter (> 0 triggers capture)
    public uint Flags;                // 0 = 16-bit Half-Float RGB OpenEXR
    public fixed ushort OutputPath[260];

    // Response Block (written by Bridge; CompletedSeq written last with release barrier)
    public uint CompletedSeq;
    public uint StatusCode;
    public uint Width;
    public uint Height;
    public uint SrcFormat;
    public float PeakHdr;
    public fixed byte StatusText[128];
}

/// <summary>
/// Pure zero-Dalamud PID-scoped MMF channel for 16-bit RAW OpenEXR (.exr) Pre-Tonemap HDR export.
/// Bridge performs on-demand gpu_to_cpu readback of HS_HDR_SCENE (0 idle VRAM) and writes OpenEXR 2.0
/// 16-bit half-float scanlines on a background thread.
/// </summary>
public sealed unsafe class HdrExrBridgeIpc : IDisposable
{
    public const uint IpcMagic   = 0x48455852u; // 'HEXR'
    public const uint IpcVersion = 1u;
    public static string IpcMapName { get; } = $@"Local\LumiaHdrExrIPC_v1_{Environment.ProcessId}";

    private readonly string _fallbackDir;
    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private uint _reqSeq;
    private uint _lastObservedCompletedSeq;
    private bool _pending;
    private long _deadlineMs;
    private string _pendingTargetPath = string.Empty;
    private bool _notifyChatOnComplete;
    private bool _disposed;

    public bool IsReady => _accessor != null && !_disposed;
    public bool IsCapturePending => _pending;
    public bool LastCaptureSucceeded { get; private set; }
    public string LastStatus { get; private set; } = string.Empty;
    public string LastSavedPath { get; private set; } = string.Empty;
    public string LastSavedDir { get; private set; } = string.Empty;
    public uint LastWidth { get; private set; }
    public uint LastHeight { get; private set; }
    public float LastPeakHdr { get; private set; }
    public int ExportCount { get; private set; }

    public Action<bool, string>? OnChatNotify { get; set; }

    public HdrExrBridgeIpc(string fallbackDir)
    {
        _fallbackDir = fallbackDir;
        try
        {
            int size = Marshal.SizeOf<HSHdrExrIpcV1>();
            _mmf = MemoryMappedFile.CreateOrOpen(IpcMapName, size, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);

            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var dst = (HSHdrExrIpcV1*)ptr;
                dst->Magic = IpcMagic;
                dst->Version = IpcVersion;
                dst->RequestSeq = 0u;
                dst->Flags = 0u;
                dst->CompletedSeq = 0u;
                dst->StatusCode = 0u;
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        catch
        {
            CloseMmf();
        }
    }

    public static bool TryBuildSafeExrFilePath(string targetDir, DateTime localTimestamp, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(targetDir))
            return false;

        string trimmed = targetDir.Trim().Trim('"');
        if (trimmed.Length < 3 || trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
            return false;

        char drive = trimmed[0];
        bool isDrive = (drive >= 'A' && drive <= 'Z') || (drive >= 'a' && drive <= 'z');
        if (!isDrive || trimmed[1] != ':' || (trimmed[2] != '\\' && trimmed[2] != '/'))
            return false;

        if (trimmed.Contains("..", StringComparison.Ordinal))
            return false;

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c < 0x20 || c is '*' or '?' or '"' or '<' or '>' or '|')
                return false;
            if (c == ':' && i != 1)
                return false;
        }

        string normDir;
        try { normDir = Path.GetFullPath(trimmed); }
        catch { return false; }

        if (normDir.StartsWith(@"\\", StringComparison.Ordinal))
            return false;

        string stamp = localTimestamp.ToString("yyyyMMdd_HHmmss");
        string candidate = Path.Combine(normDir, $"Lumia_HDR_{stamp}.exr");
        if (File.Exists(candidate))
            candidate = Path.Combine(normDir, $"Lumia_HDR_{stamp}_{localTimestamp:fff}.exr");

        if (candidate.Length >= 259)
            return false;

        fullPath = candidate;
        return true;
    }

    public string ResolveOutputDirectory(string? configuredDir, string? detectedScreenshotDir)
    {
        if (!string.IsNullOrWhiteSpace(configuredDir))
            return configuredDir.Trim();
        if (!string.IsNullOrWhiteSpace(detectedScreenshotDir))
            return Path.Combine(detectedScreenshotDir.Trim(), "RAW_EXR");
        return _fallbackDir;
    }

    public bool RequestCapture(string outputDirectory, bool notifyChat, out string statusMessage)
    {
        if (!IsReady || _accessor == null)
        {
            statusMessage = "RAW EXR IPC channel is unavailable.";
            LastStatus = statusMessage;
            LastCaptureSucceeded = false;
            return false;
        }

        if (_pending)
        {
            statusMessage = "A 16-bit RAW EXR capture is already in progress...";
            LastStatus = statusMessage;
            return false;
        }

        if (!TryBuildSafeExrFilePath(outputDirectory, DateTime.Now, out string targetPath))
        {
            statusMessage = "Invalid output folder path (must be a local drive folder, e.g. C:\\...\\RAW_EXR).";
            LastStatus = statusMessage;
            LastCaptureSucceeded = false;
            return false;
        }

        try
        {
            string? parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
                Directory.CreateDirectory(parentDir);
        }
        catch (Exception ex)
        {
            statusMessage = $"Could not create EXR output folder: {ex.Message}";
            LastStatus = statusMessage;
            LastCaptureSucceeded = false;
            return false;
        }

        try
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var dst = (HSHdrExrIpcV1*)ptr;
                dst->Magic = IpcMagic;
                dst->Version = IpcVersion;
                dst->Flags = 0u;

                int copyLen = Math.Min(targetPath.Length, 259);
                for (int i = 0; i < copyLen; i++)
                    dst->OutputPath[i] = targetPath[i];
                dst->OutputPath[copyLen] = 0;

                _reqSeq++;
                if (_reqSeq == 0u) _reqSeq = 1u;

                Thread.MemoryBarrier();
                Volatile.Write(ref dst->RequestSeq, _reqSeq);
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }

            _pending = true;
            _pendingTargetPath = targetPath;
            _notifyChatOnComplete = notifyChat;
            _deadlineMs = Environment.TickCount64 + 8000;
            statusMessage = "Capturing 16-bit Pre-Tonemap RAW HDR (.exr)...";
            LastStatus = statusMessage;
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"Failed to send EXR capture request: {ex.Message}";
            LastStatus = statusMessage;
            LastCaptureSucceeded = false;
            return false;
        }
    }

    public void Poll()
    {
        if (!_pending || _accessor == null || _disposed)
            return;

        try
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            uint completedSeq;
            HdrExrStatusCode code;
            uint w, h;
            float peak;
            string bridgeMsg;
            try
            {
                var src = (HSHdrExrIpcV1*)ptr;
                completedSeq = Volatile.Read(ref src->CompletedSeq);
                Thread.MemoryBarrier();
                code = (HdrExrStatusCode)src->StatusCode;
                w = src->Width;
                h = src->Height;
                peak = float.IsFinite(src->PeakHdr) ? src->PeakHdr : 0f;

                int len = 0;
                while (len < 128 && src->StatusText[len] != 0)
                    len++;
                bridgeMsg = len > 0 ? Encoding.ASCII.GetString(src->StatusText, len) : string.Empty;
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }

            if (completedSeq == _reqSeq && completedSeq != _lastObservedCompletedSeq)
            {
                _lastObservedCompletedSeq = completedSeq;
                _pending = false;

                if (code == HdrExrStatusCode.Ok)
                {
                    LastCaptureSucceeded = true;
                    LastWidth = w;
                    LastHeight = h;
                    LastPeakHdr = peak;
                    LastSavedPath = _pendingTargetPath;
                    LastSavedDir = Path.GetDirectoryName(_pendingTargetPath) ?? string.Empty;
                    ExportCount++;
                    string fileName = Path.GetFileName(_pendingTargetPath);
                    LastStatus = string.IsNullOrWhiteSpace(bridgeMsg)
                        ? $"Saved {w}x{h} 16-bit EXR ({fileName}, Peak {peak:F2}x HDR)"
                        : $"{bridgeMsg} · {fileName}";
                }
                else
                {
                    LastCaptureSucceeded = false;
                    LastStatus = !string.IsNullOrWhiteSpace(bridgeMsg)
                        ? bridgeMsg
                        : $"16-bit RAW EXR capture failed ({code}).";
                }

                if (_notifyChatOnComplete)
                {
                    _notifyChatOnComplete = false;
                    OnChatNotify?.Invoke(LastCaptureSucceeded, LastStatus);
                }
                return;
            }
        }
        catch
        {
            _pending = false;
            LastCaptureSucceeded = false;
            LastStatus = "Lost connection to Bridge during EXR export.";
            return;
        }

        if (Environment.TickCount64 > _deadlineMs)
        {
            _pending = false;
            LastCaptureSucceeded = false;
            LastStatus = "RAW EXR capture timed out (restart FFXIV once if the Bridge DLL was just updated).";
            if (_notifyChatOnComplete)
            {
                _notifyChatOnComplete = false;
                OnChatNotify?.Invoke(false, LastStatus);
            }
        }
    }

    private void CloseMmf()
    {
        try { _accessor?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
        _accessor = null;
        _mmf = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending = false;
        CloseMmf();
    }
}
