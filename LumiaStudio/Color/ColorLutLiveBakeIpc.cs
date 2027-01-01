using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace LumiaStudio;

public enum ColorLutBakeStatusCode : uint
{
    Idle              = 0u,
    Ok                = 1u,
    Busy              = 2u,
    ViewportTooSmall  = 3u,
    UnsupportedFormat = 4u,
    CopyFailed        = 5u,
    ReadbackFailed    = 6u,
}

/// <summary>
/// Shared-memory IPC layout for 1-frame exact GPU Live-Bake capture from ReShade Composer.
/// Exact byte-for-byte ABI match with HSColorLutBakeIpcV1 in Bridge\Engine\ColorLutLiveBaker.hpp (98,472 bytes).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSColorLutBakeIpcV1
{
    // Request Block (written by C#; RequestSeq written last with release barrier)
    public uint Magic;          // offset 0  ('HLB1')
    public uint Version;        // offset 4  (1)
    public uint RequestSeq;     // offset 8
    public uint Flags;          // offset 12

    // Response Block (written by Bridge; CompletedSeq written last with release barrier)
    public uint CompletedSeq;   // offset 16
    public uint StatusCode;     // offset 20
    public uint SrcFormat;      // offset 24
    public uint TileX;          // offset 28
    public uint TileY;          // offset 32
    public uint Reserved;       // offset 36
    public fixed byte StatusText[128];                       // offset 40..167
    public fixed byte Rgb8Strip[ColorLutLiveBakeIpc.Rgb8Bytes]; // offset 168..98471
}

public sealed class ColorLutBakeCompletion
{
    public bool Success { get; init; }
    public ColorLutBakeStatusCode StatusCode { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public byte[] Rgb8Strip { get; init; } = [];
    public string PngBase64 { get; init; } = string.Empty;
}

/// <summary>
/// Pure C# (zero-Dalamud) classifier deciding which active Composer techniques must be
/// auto-paused during the 1-frame GPU Live-Bake capture (spatial, depth, adaptive, UI,
/// vignette, fog, grain, and Lumia modules) vs kept active on GPU (point-wise color shaders).
/// </summary>
public static class ColorLabLiveBakeClassifier
{
    private static readonly string[] AutoPauseSubstrings =
    [
        // Lumia Studio's own modules & shared depth/normal helper passes
        "lumia_", "helesthetic", "launchpad",
        // UI preservation, masks, overlays & borders
        "keepui", "restoreui", "uibind", "uimask", "uishadow", "reveil",
        "layercake", "stagedepth", "stage_depth", "multistagedepth", "backdrop",
        "copyright", "watermark", "censor", "border", "letterbox", "aspectratio",
        "verticalpreview", "splitscreen", "composition", "goldenratio", "hotsampling",
        "magical_rectangle", "colorchart", "clipboard",
        // Depth, AO, GI & DoF
        "mxao", "ssdo", "ssao", "hbao", "gtao", "rtgi", "depth", "dof", "adof",
        "emphasize", "tiltshift", "pirate_gi", "mc_dao", "fgfxlspo", "glamayre", "glamarye",
        // Bloom, Glow, AmbientLight, Halation, Flares & Volumetric Lighting
        "bloom", "solaris", "ambientlight", "halation", "flare", "unreallens",
        "lensdiffusion", "spotlight", "godrays", "trackingrays", "rimlight",
        "nglamps", "nglighting", "ssr", "bumpmapping",
        // Adaptive / Temporal / Fog / Atmospheric
        "eyeadaption", "eyeadaptation", "adaptivetonemap", "adaptivecolorgrading",
        "adaptivefog", "volumetricfog", "heightfog", "retrofog", "fogremoval",
        "dehaze", "atmosphericdensity", "lightpersistance", "reallongexposure",
        "motionblur", "motionfocus", "motionvectors", "bluenoisemotion",
        // Spatial Sharpen, Clarity, AA, Blur, Denoise & Deband
        "sharpen", "sharp", "clarity", "fxaa", "smaa", "cmaa", "dlaa", "biaa",
        "hqaa", "nfaa", "tfaa", "deband", "denoise", "deblur", "blur", "gaussian",
        "kuwahara", "bilateral", "localcontrast", "finesharp",
        // Spatial Vignette, Grain, CA, Distortion & Stylization
        "vignette", "grain", "smartnoise", "chromatic", "prism", "fisheye",
        "lensdistort", "perfectperspective", "crt", "vhs", "ascii", "halftone",
        "pixelate", "sketch", "comic", "cartoon", "oilify", "emboss", "dither",
        "crt_lottes", "gtu", "retrotv", "swirl", "wave", "zigzag", "droste",
        "slitscan", "tinyplanet", "bulgepinch", "chromakey", "interlacing", "xbrz",
        "hq4x", "3dfx", "matcap", "meshedges", "lumalines", "outline", "silhouette",
        "liquidlens", "thinfilm", "patternshading", "drunk", "glitch", "deepfry",
        "colorsort", "gravity", "vrs_map", "flatshade", "winuae", "holefiller",
        "before", "after",
    ];

    private static readonly HashSet<string> AutoPauseExact = new(StringComparer.OrdinalIgnoreCase)
    {
        "cas", "ca", "cab", "taa", "layer", "rim", "hdr", "fakehdr", "chromasubsampling",
        "normalmap", "posterize",
    };

    public static bool ShouldAutoPauseForGpuBake(string techName, string effectFile)
    {
        string fxBase = Path.GetFileNameWithoutExtension(effectFile ?? string.Empty).Trim().ToLowerInvariant();
        string tech   = (techName ?? string.Empty).Trim().ToLowerInvariant();

        if (fxBase.Length == 0 && tech.Length == 0)
            return false;

        // Explicitly keep pure point-wise LUT/color shaders even if their name contains a generic word
        if (fxBase is "lut" or "multilut" or "alivelut" or "cubelut1d" or "cubelut3d"
            or "retrotint" or "technicolor" or "technicolor2" or "levels" or "levelsplus"
            or "curves" or "tonemap" or "reinhard" or "vibrance" or "colourfulness" or "colorfulness"
            or "liftgammagain" or "dpx" or "filmicpass" or "filmicgrade" or "sepia" or "colormatrix"
            or "quint_lightroom" or "pd80_04_selective_color" or "pd80_04_selective_color_v2"
            or "pd80_04_color_balance" or "pd80_03_levels" or "pd80_03_curved_levels"
            or "pd80_03_shadows_midtones_highlights" or "pd80_04_contrast_brightness_saturation"
            or "pd80_04_color_temperature" or "pd80_04_blacknwhite" or "pd80_04_technicolor"
            or "pd80_02_cinetools_lut" or "pd80_02_bonus_lut_pack")
            return false;

        if (AutoPauseExact.Contains(fxBase) || AutoPauseExact.Contains(tech))
            return true;

        foreach (string sub in AutoPauseSubstrings)
        {
            if (fxBase.Contains(sub, StringComparison.Ordinal) || tech.Contains(sub, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}

/// <summary>
/// Pure C# (zero-Dalamud) companion IPC channel for 1-frame GPU Live-Bake capture from Composer.
/// </summary>
public sealed unsafe class ColorLutLiveBakeIpc : IDisposable
{
    public const uint IpcMagic   = 0x484C4231u; // 'HLB1'
    public const uint IpcVersion = 1u;
    public const int StripWidth  = 1024;
    public const int StripHeight = 32;
    public const int Rgb8Bytes   = StripWidth * StripHeight * 3; // 98,304 bytes

    public static string IpcMapName { get; } = $@"Local\LumiaColorLutBakeIPC_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _acc;
    private HSColorLutBakeIpcV1* _ptr;
    private uint _reqSeq;
    private bool _disposed;

    public bool IsReady => _ptr != null && !_disposed;
    public string LastError { get; private set; } = string.Empty;

    public ColorLutLiveBakeIpc()
    {
        try
        {
            _mmf = MemoryMappedFile.CreateOrOpen(
                IpcMapName,
                BridgeAbiContract.HSColorLutBakeIpcV1Size,
                MemoryMappedFileAccess.ReadWrite);
            _acc = _mmf.CreateViewAccessor(0, BridgeAbiContract.HSColorLutBakeIpcV1Size, MemoryMappedFileAccess.ReadWrite);
            byte* p = null;
            _acc.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            _ptr = (HSColorLutBakeIpcV1*)p;
            if (_ptr != null)
            {
                _ptr->Magic        = IpcMagic;
                _ptr->Version      = IpcVersion;
                _ptr->RequestSeq   = 0u;
                _ptr->Flags        = 0u;
                _ptr->CompletedSeq = 0u;
                _ptr->StatusCode   = 0u;
                Thread.MemoryBarrier();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            CleanupViews();
        }
    }

    public bool RequestGpuBake(out uint seq, out string error)
    {
        seq = 0u;
        error = string.Empty;
        if (_disposed || _ptr == null)
        {
            error = "GPU Live-Bake IPC is not initialized.";
            return false;
        }

        _reqSeq++;
        if (_reqSeq == 0u) _reqSeq = 1u;
        seq = _reqSeq;

        _ptr->Magic   = IpcMagic;
        _ptr->Version = IpcVersion;
        _ptr->Flags   = 0u;
        Thread.MemoryBarrier();
        Volatile.Write(ref _ptr->RequestSeq, seq);
        return true;
    }

    public bool TryPollCompletion(uint expectedSeq, out ColorLutBakeCompletion? result)
    {
        result = null;
        if (_disposed || _ptr == null || expectedSeq == 0u)
            return false;

        uint done = Volatile.Read(ref _ptr->CompletedSeq);
        if (done != expectedSeq)
            return false;

        Thread.MemoryBarrier();
        var code = (ColorLutBakeStatusCode)_ptr->StatusCode;
        string msg = ReadAsciiFixed(_ptr->StatusText, 128);

        if (code != ColorLutBakeStatusCode.Ok)
        {
            result = new ColorLutBakeCompletion
            {
                Success = false,
                StatusCode = code,
                StatusText = string.IsNullOrWhiteSpace(msg) ? $"GPU Live-Bake failed ({code})." : msg,
            };
            return true;
        }

        var rgb = new byte[Rgb8Bytes];
        fixed (byte* dst = rgb)
        {
            Buffer.MemoryCopy(_ptr->Rgb8Strip, dst, Rgb8Bytes, Rgb8Bytes);
        }

        byte[] pngBytes = LutHubLoader.EncodePngRgb8(StripWidth, StripHeight, rgb);
        result = new ColorLutBakeCompletion
        {
            Success = true,
            StatusCode = code,
            StatusText = string.IsNullOrWhiteSpace(msg) ? "GPU-baked 32³ 3D LUT" : msg,
            Rgb8Strip = rgb,
            PngBase64 = Convert.ToBase64String(pngBytes),
        };
        return true;
    }

    private static string ReadAsciiFixed(byte* buf, int maxLen)
    {
        int len = 0;
        while (len < maxLen && buf[len] != 0)
            len++;
        return len == 0 ? string.Empty : Encoding.ASCII.GetString(buf, len);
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
        _disposed = true;
        CleanupViews();
    }
}
