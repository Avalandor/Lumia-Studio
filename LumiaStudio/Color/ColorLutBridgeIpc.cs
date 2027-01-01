using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace LumiaStudio;

/// <summary>
/// Shared-memory layout for live 32x32x32 (1024x32 RGBA8) Base 3D LUT upload
/// to LumiaStudioBridge (semantic HS_COLORLAB_LUT in Lumia_ColorStudio.fx).
/// Exact byte-for-byte ABI match with HSColorLutIpcV1 in Bridge\Engine\ColorLutTextureLoader.hpp.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSColorLutIpcV1
{
    public uint Magic;     // 'HCLU' (0x48434C55)
    public uint Version;   // 1
    public uint Sequence;  // Seqlock: odd during write, even when ready
    public uint Active;    // 0 = Inactive/Unbind (0 KB VRAM), 1 = 1024x32 RGBA8 Active
    public fixed byte Pixels[ColorLutBridgeIpc.LutByteSize];
}

/// <summary>
/// Pure C# (zero-Dalamud) companion IPC channel for Lumia_ColorStudio.fx Base 3D LUT.
/// Caches decoded PNG bytes by reference/string equality so per-frame CPU overhead is 0%
/// unless the user switches LUT presets, undoes/redoes, or clears the Base LUT.
/// </summary>
public sealed unsafe class ColorLutBridgeIpc : IDisposable
{
    public const uint IpcMagic = 0x48434C55u; // 'HCLU'
    public const uint IpcVersion = 1u;
    public const int LutSize = 32;
    public const int LutWidth = 1024;
    public const int LutHeight = 32;
    public const int LutByteSize = LutWidth * LutHeight * 4; // 131,072 bytes

    public static string IpcMapName { get; } = $@"Local\LumiaColorLutIPC_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _acc;
    private byte* _ptr;
    private uint _seq;
    private bool _disposed;

    // Zero-overhead per-frame cache
    private string? _lastPublishedBase64;
    private bool _lastPublishedActive;
    private uint _lastPublishedStrengthQ;
    private uint _texRev;

    public bool IsReady => _ptr != null;
    public string LastError { get; private set; } = string.Empty;
    public uint CurrentTextureRev => _texRev;
    public uint CurrentPackedActive => (_ptr != null && !_disposed) ? ((HSColorLutIpcV1*)_ptr)->Active : 0u;

    public static uint PackActiveWord(uint strengthQ, uint texRev)
    {
        uint sq = Math.Min(strengthQ, 1000u);
        uint rv = Math.Clamp(texRev, 1u, 0xFFFFFu);
        return 1u | (sq << 1) | (rv << 11) | 0x80000000u;
    }

    public ColorLutBridgeIpc()
    {
        try
        {
            _mmf = MemoryMappedFile.CreateOrOpen(
                IpcMapName,
                BridgeAbiContract.HSColorLutIpcV1Size,
                MemoryMappedFileAccess.ReadWrite);
            _acc = _mmf.CreateViewAccessor(0, BridgeAbiContract.HSColorLutIpcV1Size, MemoryMappedFileAccess.ReadWrite);
            byte* p = null;
            _acc.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            _ptr = p;
            if (_ptr != null)
            {
                var hdr = (HSColorLutIpcV1*)_ptr;
                hdr->Magic = IpcMagic;
                hdr->Version = IpcVersion;
                hdr->Active = 0u;
                hdr->Sequence = 2u;
                _seq = 2u;
                Thread.MemoryBarrier();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            CleanupViews();
        }
    }

    /// <summary>
    /// Syncs the active preset's embedded 1024x32 PNG Base64 LUT and strength (0..1) to GPU via Bridge.
    /// Does nothing (0 allocations, 0 copies) if neither LUT nor strength changed since the last call.
    /// Changing only strength updates the 16-byte header without re-copying or recreating the 128 KB GPU texture.
    /// </summary>
    public bool SyncFromBase64Png(string? base64Png, bool wantActive, float strength = 1.0f)
    {
        if (_disposed || _ptr == null)
            return false;

        bool hasData = wantActive && !string.IsNullOrWhiteSpace(base64Png);
        if (!hasData)
        {
            if (!_lastPublishedActive && _lastPublishedBase64 == null)
                return false;
            ClearLut();
            return false;
        }

        uint strengthQ = (uint)Math.Clamp((int)MathF.Round(Math.Clamp(strength, 0f, 1f) * 1000f), 0, 1000);

        if (_lastPublishedActive && string.Equals(_lastPublishedBase64, base64Png, StringComparison.Ordinal))
        {
            if (_lastPublishedStrengthQ != strengthQ)
                PublishStrengthOnly(strengthQ);
            return true;
        }

        try
        {
            byte[] pngBytes = Convert.FromBase64String(base64Png!);
            if (!LutHubLoader.TryDecodePngRgb8(pngBytes, out int w, out int h, out byte[] rgb, out string err)
                || w != LutWidth || h != LutHeight || rgb.Length < LutWidth * LutHeight * 3)
            {
                LastError = string.IsNullOrWhiteSpace(err) ? $"Invalid 3D LUT PNG dimensions ({w}x{h})." : err;
                ClearLut();
                return false;
            }

            PublishRgb8Strip(rgb, strengthQ);
            _lastPublishedBase64 = base64Png;
            _lastPublishedActive = true;
            _lastPublishedStrengthQ = strengthQ;
            LastError = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            ClearLut();
            return false;
        }
    }

    /// <summary>
    /// Updates only the packed strength bits in the header without touching Pixels or TextureRev.
    /// </summary>
    private void PublishStrengthOnly(uint strengthQ)
    {
        if (_disposed || _ptr == null || !_lastPublishedActive)
            return;

        if (_texRev == 0u) _texRev = 1u;
        var dst = (HSColorLutIpcV1*)_ptr;
        uint odd = (_seq + 1u) | 1u;
        dst->Sequence = odd;
        Thread.MemoryBarrier();
        dst->Magic = IpcMagic;
        dst->Version = IpcVersion;
        dst->Active = PackActiveWord(strengthQ, _texRev);
        Thread.MemoryBarrier();
        _seq = odd + 1u;
        dst->Sequence = _seq;
        _lastPublishedStrengthQ = strengthQ;
    }

    /// <summary>
    /// Publishes raw 1024x32 RGB8 strip bytes directly to shared memory (seqlock-protected).
    /// </summary>
    public void PublishRgb8Strip(ReadOnlySpan<byte> rgb8, uint strengthQ = 1000u)
    {
        if (_disposed || _ptr == null || rgb8.Length < LutWidth * LutHeight * 3)
            return;

        _texRev = (_texRev >= 0xFFFFFu) ? 1u : (_texRev + 1u);

        var dst = (HSColorLutIpcV1*)_ptr;
        uint odd = (_seq + 1u) | 1u;
        dst->Sequence = odd;
        Thread.MemoryBarrier();

        dst->Magic = IpcMagic;
        dst->Version = IpcVersion;
        dst->Active = PackActiveWord(strengthQ, _texRev);

        byte* outPx = dst->Pixels;
        int texels = LutWidth * LutHeight;
        for (int i = 0; i < texels; i++)
        {
            int si = i * 3;
            int di = i * 4;
            outPx[di + 0] = rgb8[si + 0];
            outPx[di + 1] = rgb8[si + 1];
            outPx[di + 2] = rgb8[si + 2];
            outPx[di + 3] = 255;
        }

        Thread.MemoryBarrier();
        _seq = odd + 1u;
        dst->Sequence = _seq;
    }

    public void ClearLut()
    {
        if (_disposed || _ptr == null)
            return;

        var dst = (HSColorLutIpcV1*)_ptr;
        uint odd = (_seq + 1u) | 1u;
        dst->Sequence = odd;
        Thread.MemoryBarrier();
        dst->Magic = IpcMagic;
        dst->Version = IpcVersion;
        dst->Active = 0u;
        Thread.MemoryBarrier();
        _seq = odd + 1u;
        dst->Sequence = _seq;

        _lastPublishedBase64 = null;
        _lastPublishedActive = false;
        _lastPublishedStrengthQ = 0u;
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
        ClearLut();
        _disposed = true;
        CleanupViews();
    }
}
