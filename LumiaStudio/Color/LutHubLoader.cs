using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace LumiaStudio;

public sealed class LutHubEntry
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public string SourceFolderLabel { get; init; } = string.Empty;
    public bool IsCube { get; init; }
}

public sealed class LutLoadResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string FormatBadge { get; init; } = string.Empty; // e.g. "33³", "64³", "1D", "Hald 8", "32³"
    public int SourceGridSize { get; init; }
    public bool Is1D { get; init; }
    public byte[] Rgb8Strip { get; init; } = [];
    public string PngBase64 { get; init; } = string.Empty;
}

/// <summary>
/// Pure C# (zero-Dalamud) Universal 3D LUT Loader, Resampler &amp; Lossless PNG Codec.
/// Supports:
///   - Adobe .cube 3D LUTs (16³, 17³, 25³, 32³, 33³, 64³, 65³) with TITLE &amp; DOMAIN_MIN/MAX
///   - Adobe .cube 1D LUTs (auto-expanded into 32³ 3D LUT)
///   - ReShade/GShade horizontal .png strips (256x16, 1024x32, 4096x64, MultiLUT sheets)
///   - Hald CLUT square .png images (level 4 = 64x64, level 5 = 125x125, level 6 = 216x216, level 8 = 512x512)
/// Always uses CultureInfo.InvariantCulture and nearest-integer rounding (zero -0.5/255 bias).
/// </summary>
public static class LutHubLoader
{
    public const int TargetGridSize = 32;
    public const int StripWidth     = TargetGridSize * TargetGridSize; // 1024
    public const int StripHeight    = TargetGridSize;                  // 32
    public const int StripRgbBytes  = StripWidth * StripHeight * 3;    // 98,304
    private const long MaxCubeBytes = 32L * 1024L * 1024L;             // 32 MB safety cap
    private const long MaxPngBytes  = 16L * 1024L * 1024L;             // 16 MB safety cap
    private const int  MaxPngDim    = 4096;

    // ========================================================================
    //  FOLDER SCANNER
    // ========================================================================
    public static List<LutHubEntry> ScanFolders(IEnumerable<(string Dir, string Label)> folders, int maxFiles = 1500)
    {
        var results = new List<LutHubEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawDir, label) in folders)
        {
            if (string.IsNullOrWhiteSpace(rawDir) || !Directory.Exists(rawDir))
                continue;

            string rootFull;
            try { rootFull = Path.GetFullPath(rawDir.Trim()); }
            catch { continue; }

            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((rootFull, 0));

            while (queue.Count > 0 && results.Count < maxFiles)
            {
                var (curDir, depth) = queue.Dequeue();
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(curDir); }
                catch { continue; }

                foreach (string f in files)
                {
                    if (results.Count >= maxFiles) break;
                    string ext = Path.GetExtension(f);
                    bool isCube = ext.Equals(".cube", StringComparison.OrdinalIgnoreCase);
                    bool isPng  = ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
                    if (!isCube && !isPng) continue;

                    string full;
                    try { full = Path.GetFullPath(f); }
                    catch { continue; }
                    if (!seen.Add(full)) continue;

                    string rel = Path.GetRelativePath(rootFull, curDir);
                    string group = (string.IsNullOrWhiteSpace(rel) || rel == ".")
                        ? string.Empty
                        : rel.Replace('\\', '/');

                    string fileName = Path.GetFileName(full);
                    results.Add(new LutHubEntry
                    {
                        FullPath          = full,
                        FileName          = fileName,
                        DisplayName       = Path.GetFileNameWithoutExtension(fileName),
                        GroupName         = group,
                        SourceFolderLabel = label,
                        IsCube            = isCube,
                    });
                }

                if (depth < 5)
                {
                    try
                    {
                        foreach (string sub in Directory.EnumerateDirectories(curDir))
                            queue.Enqueue((sub, depth + 1));
                    }
                    catch { }
                }
            }
        }

        results.Sort((a, b) =>
        {
            int g = string.Compare(a.GroupName, b.GroupName, StringComparison.OrdinalIgnoreCase);
            return g != 0 ? g : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });
        return results;
    }

    // ========================================================================
    //  UNIFIED FILE LOADER (.cube / .png)
    // ========================================================================
    public static LutLoadResult TryLoadFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return Fail("LUT file not found.");

        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".cube", StringComparison.OrdinalIgnoreCase))
            return TryLoadCubeFile(filePath);
        if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
            return TryLoadPngFile(filePath);

        return Fail($"Unsupported LUT file extension '{ext}'. Use .cube or .png.");
    }

    // ========================================================================
    //  ADOBE .CUBE PARSER (3D 16³..65³ & 1D AUTO-EXPAND)
    // ========================================================================
    public static LutLoadResult TryLoadCubeFile(string filePath)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length <= 0 || fi.Length > MaxCubeBytes)
                return Fail("Cube LUT file is empty or exceeds 32 MB safety limit.");

            string text = File.ReadAllText(filePath, Encoding.UTF8);
            return TryParseCubeText(text, Path.GetFileNameWithoutExtension(filePath));
        }
        catch (Exception ex)
        {
            return Fail($"Failed to read .cube file: {ex.Message}");
        }
    }

    public static LutLoadResult TryParseCubeText(string text, string fallbackTitle = "Custom LUT")
    {
        if (string.IsNullOrWhiteSpace(text))
            return Fail("Empty .cube file.");

        string title = fallbackTitle;
        int size3d = 0;
        int size1d = 0;
        Vector3 domainMin = Vector3.Zero;
        Vector3 domainMax = Vector3.One;
        var entries = new List<Vector3>(35937); // Pre-size comfortably for common 33^3

        using (var sr = new StringReader(text))
        {
            string? rawLine;
            while ((rawLine = sr.ReadLine()) != null)
            {
                // Strip inline comments starting with '#'
                int hashIdx = rawLine.IndexOf('#');
                string line = (hashIdx >= 0 ? rawLine[..hashIdx] : rawLine).Trim();
                if (line.Length == 0)
                    continue;

                if (line.StartsWith("TITLE", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = line[5..].Trim().Trim('"', '\'');
                    if (rest.Length > 0) title = rest;
                    continue;
                }

                if (line.StartsWith("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = line[11..].Trim();
                    if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 2 && n <= 128)
                        size3d = n;
                    continue;
                }

                if (line.StartsWith("LUT_1D_SIZE", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = line[11..].Trim();
                    if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 2 && n <= 65536)
                        size1d = n;
                    continue;
                }

                if (line.StartsWith("DOMAIN_MIN", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseVec3Tokens(line[10..], out Vector3 v))
                        domainMin = v;
                    continue;
                }

                if (line.StartsWith("DOMAIN_MAX", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseVec3Tokens(line[10..], out Vector3 v))
                        domainMax = v;
                    continue;
                }

                // Skip any other non-numeric metadata keywords (e.g. LUT_1D_INPUT_RANGE, SHAPER, etc.)
                char c0 = line[0];
                if (!char.IsDigit(c0) && c0 != '-' && c0 != '+' && c0 != '.')
                    continue;

                if (TryParseVec3Tokens(line, out Vector3 rgb))
                    entries.Add(rgb);
            }
        }

        if (size3d > 0)
        {
            int expected = size3d * size3d * size3d;
            if (entries.Count < expected)
                return Fail($"Incomplete 3D .cube LUT: expected {expected} RGB entries for {size3d}³, found {entries.Count}.");

            byte[] strip = ResampleCube3DToStrip32(entries, size3d, domainMin, domainMax);
            byte[] png = EncodePngRgb8(StripWidth, StripHeight, strip);
            return new LutLoadResult
            {
                Success        = true,
                Title          = title,
                FormatBadge    = $"{size3d}³",
                SourceGridSize = size3d,
                Is1D           = false,
                Rgb8Strip      = strip,
                PngBase64      = Convert.ToBase64String(png),
            };
        }

        if (size1d > 0)
        {
            if (entries.Count < size1d)
                return Fail($"Incomplete 1D .cube LUT: expected {size1d} entries, found {entries.Count}.");

            byte[] strip = ExpandCube1DToStrip32(entries, size1d, domainMin, domainMax);
            byte[] png = EncodePngRgb8(StripWidth, StripHeight, strip);
            return new LutLoadResult
            {
                Success        = true,
                Title          = title,
                FormatBadge    = $"1D ({size1d})",
                SourceGridSize = size1d,
                Is1D           = true,
                Rgb8Strip      = strip,
                PngBase64      = Convert.ToBase64String(png),
            };
        }

        return Fail("Missing LUT_3D_SIZE or LUT_1D_SIZE header in .cube file.");
    }

    private static bool TryParseVec3Tokens(string spanText, out Vector3 result)
    {
        result = Vector3.Zero;
        string[] parts = spanText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return false;

        if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ||
            !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float g) ||
            !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float b) ||
            !float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b))
            return false;

        result = new Vector3(r, g, b);
        return true;
    }

    private static byte[] ResampleCube3DToStrip32(List<Vector3> table, int n, Vector3 domainMin, Vector3 domainMax)
    {
        var strip = new byte[StripRgbBytes];
        Vector3 span = domainMax - domainMin;
        float invSpanR = MathF.Abs(span.X) > 1e-6f ? 1f / span.X : 1f;
        float invSpanG = MathF.Abs(span.Y) > 1e-6f ? 1f / span.Y : 1f;
        float invSpanB = MathF.Abs(span.Z) > 1e-6f ? 1f / span.Z : 1f;

        const float inv31 = 1.0f / (TargetGridSize - 1);
        float nMax = n - 1;
        int n2 = n * n;

        for (int b = 0; b < TargetGridSize; b++)
        {
            float bf = Math.Clamp((b * inv31 - domainMin.Z) * invSpanB, 0f, 1f) * nMax;
            int b0 = (int)MathF.Floor(bf);
            int b1 = Math.Min(b0 + 1, n - 1);
            float fb = bf - b0;

            for (int g = 0; g < TargetGridSize; g++)
            {
                float gf = Math.Clamp((g * inv31 - domainMin.Y) * invSpanG, 0f, 1f) * nMax;
                int g0 = (int)MathF.Floor(gf);
                int g1 = Math.Min(g0 + 1, n - 1);
                float fg = gf - g0;

                int rowBase = g * StripWidth;

                for (int r = 0; r < TargetGridSize; r++)
                {
                    float rf = Math.Clamp((r * inv31 - domainMin.X) * invSpanR, 0f, 1f) * nMax;
                    int r0 = (int)MathF.Floor(rf);
                    int r1 = Math.Min(r0 + 1, n - 1);
                    float fr = rf - r0;

                    // Adobe .cube spec: R varies fastest, then G, then B -> idx = b*N*N + g*N + r
                    Vector3 c000 = table[b0 * n2 + g0 * n + r0];
                    Vector3 c100 = table[b0 * n2 + g0 * n + r1];
                    Vector3 c010 = table[b0 * n2 + g1 * n + r0];
                    Vector3 c110 = table[b0 * n2 + g1 * n + r1];
                    Vector3 c001 = table[b1 * n2 + g0 * n + r0];
                    Vector3 c101 = table[b1 * n2 + g0 * n + r1];
                    Vector3 c011 = table[b1 * n2 + g1 * n + r0];
                    Vector3 c111 = table[b1 * n2 + g1 * n + r1];

                    Vector3 c00 = Vector3.Lerp(c000, c100, fr);
                    Vector3 c10 = Vector3.Lerp(c010, c110, fr);
                    Vector3 c01 = Vector3.Lerp(c001, c101, fr);
                    Vector3 c11 = Vector3.Lerp(c011, c111, fr);

                    Vector3 c0 = Vector3.Lerp(c00, c10, fg);
                    Vector3 c1 = Vector3.Lerp(c01, c11, fg);
                    Vector3 outCol = Vector3.Lerp(c0, c1, fb);

                    int dst = (rowBase + b * TargetGridSize + r) * 3;
                    strip[dst + 0] = QuantizeByte(outCol.X);
                    strip[dst + 1] = QuantizeByte(outCol.Y);
                    strip[dst + 2] = QuantizeByte(outCol.Z);
                }
            }
        }
        return strip;
    }

    private static byte[] ExpandCube1DToStrip32(List<Vector3> table, int n, Vector3 domainMin, Vector3 domainMax)
    {
        var strip = new byte[StripRgbBytes];
        Vector3 span = domainMax - domainMin;
        float invSpanR = MathF.Abs(span.X) > 1e-6f ? 1f / span.X : 1f;
        float invSpanG = MathF.Abs(span.Y) > 1e-6f ? 1f / span.Y : 1f;
        float invSpanB = MathF.Abs(span.Z) > 1e-6f ? 1f / span.Z : 1f;

        const float inv31 = 1.0f / (TargetGridSize - 1);
        float nMax = n - 1;

        Span<byte> rOut = stackalloc byte[TargetGridSize];
        Span<byte> gOut = stackalloc byte[TargetGridSize];
        Span<byte> bOut = stackalloc byte[TargetGridSize];

        for (int i = 0; i < TargetGridSize; i++)
        {
            float t = i * inv31;

            float rf = Math.Clamp((t - domainMin.X) * invSpanR, 0f, 1f) * nMax;
            int r0 = (int)MathF.Floor(rf), r1 = Math.Min(r0 + 1, n - 1);
            rOut[i] = QuantizeByte(table[r0].X + (table[r1].X - table[r0].X) * (rf - r0));

            float gf = Math.Clamp((t - domainMin.Y) * invSpanG, 0f, 1f) * nMax;
            int g0 = (int)MathF.Floor(gf), g1 = Math.Min(g0 + 1, n - 1);
            gOut[i] = QuantizeByte(table[g0].Y + (table[g1].Y - table[g0].Y) * (gf - g0));

            float bf = Math.Clamp((t - domainMin.Z) * invSpanB, 0f, 1f) * nMax;
            int b0 = (int)MathF.Floor(bf), b1 = Math.Min(b0 + 1, n - 1);
            bOut[i] = QuantizeByte(table[b0].Z + (table[b1].Z - table[b0].Z) * (bf - b0));
        }

        for (int b = 0; b < TargetGridSize; b++)
        {
            byte bv = bOut[b];
            for (int g = 0; g < TargetGridSize; g++)
            {
                byte gv = gOut[g];
                int rowBase = g * StripWidth + b * TargetGridSize;
                for (int r = 0; r < TargetGridSize; r++)
                {
                    int dst = (rowBase + r) * 3;
                    strip[dst + 0] = rOut[r];
                    strip[dst + 1] = gv;
                    strip[dst + 2] = bv;
                }
            }
        }
        return strip;
    }

    // ========================================================================
    //  PNG LUT LOADER (HORIZONTAL STRIPS 256x16 / 1024x32 / 4096x64 & HALD CLUT)
    // ========================================================================
    public static LutLoadResult TryLoadPngFile(string filePath)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length <= 0 || fi.Length > MaxPngBytes)
                return Fail("PNG file is empty or exceeds 16 MB safety limit.");

            byte[] bytes = File.ReadAllBytes(filePath);
            return TryLoadPngBytes(bytes, Path.GetFileNameWithoutExtension(filePath));
        }
        catch (Exception ex)
        {
            return Fail($"Failed to read PNG LUT: {ex.Message}");
        }
    }

    public static LutLoadResult TryLoadPngBytes(byte[] pngBytes, string fallbackTitle = "PNG LUT")
    {
        if (!TryDecodePngRgb8(pngBytes, out int w, out int h, out byte[] rgb, out string err))
            return Fail(err);

        // 1. Standard ReShade/GShade horizontal strip (256x16, 1024x32, 4096x64, or MultiLUT sheet row 0)
        foreach (int n in new[] { 64, 32, 16 })
        {
            if (w == n * n && h >= n && (h % n == 0))
            {
                byte[] strip;
                if (n == TargetGridSize && h == TargetGridSize)
                {
                    strip = rgb;
                }
                else
                {
                    strip = ResampleHorizontalStripToStrip32(rgb, w, n);
                }
                byte[] outPng = (n == TargetGridSize && h == TargetGridSize) ? pngBytes : EncodePngRgb8(StripWidth, StripHeight, strip);
                return new LutLoadResult
                {
                    Success        = true,
                    Title          = fallbackTitle,
                    FormatBadge    = $"{n}³",
                    SourceGridSize = n,
                    Is1D           = false,
                    Rgb8Strip      = strip,
                    PngBase64      = Convert.ToBase64String(outPng),
                };
            }
        }

        // 2. Square Hald CLUT (Level 4 = 64x64 -> 16³, Level 5 = 125x125 -> 25³, Level 6 = 216x216 -> 36³, Level 8 = 512x512 -> 64³)
        if (w == h)
        {
            int haldLevel = w switch
            {
                64  => 4,
                125 => 5,
                216 => 6,
                512 => 8,
                _   => 0,
            };
            if (haldLevel > 0)
            {
                int n = haldLevel * haldLevel;
                byte[] strip = ResampleHaldClutToStrip32(rgb, w, n);
                byte[] outPng = EncodePngRgb8(StripWidth, StripHeight, strip);
                return new LutLoadResult
                {
                    Success        = true,
                    Title          = fallbackTitle,
                    FormatBadge    = $"Hald {haldLevel}",
                    SourceGridSize = n,
                    Is1D           = false,
                    Rgb8Strip      = strip,
                    PngBase64      = Convert.ToBase64String(outPng),
                };
            }
        }

        return Fail($"Not a valid LUT image ({w}x{h}). Expected strip (256x16, 1024x32, 4096x64) or Hald CLUT (64x64, 512x512).");
    }

    private static byte[] ResampleHorizontalStripToStrip32(byte[] srcRgb, int srcW, int n)
    {
        var strip = new byte[StripRgbBytes];
        const float inv31 = 1.0f / (TargetGridSize - 1);
        float nMax = n - 1;

        Vector3 Fetch(int ri, int gi, int bi)
        {
            int x = bi * n + ri;
            int idx = (gi * srcW + x) * 3;
            return new Vector3(srcRgb[idx] / 255f, srcRgb[idx + 1] / 255f, srcRgb[idx + 2] / 255f);
        }

        for (int b = 0; b < TargetGridSize; b++)
        {
            float bf = b * inv31 * nMax;
            int b0 = (int)MathF.Floor(bf), b1 = Math.Min(b0 + 1, n - 1);
            float fb = bf - b0;

            for (int g = 0; g < TargetGridSize; g++)
            {
                float gf = g * inv31 * nMax;
                int g0 = (int)MathF.Floor(gf), g1 = Math.Min(g0 + 1, n - 1);
                float fg = gf - g0;
                int rowBase = g * StripWidth;

                for (int r = 0; r < TargetGridSize; r++)
                {
                    float rf = r * inv31 * nMax;
                    int r0 = (int)MathF.Floor(rf), r1 = Math.Min(r0 + 1, n - 1);
                    float fr = rf - r0;

                    Vector3 c00 = Vector3.Lerp(Fetch(r0, g0, b0), Fetch(r1, g0, b0), fr);
                    Vector3 c10 = Vector3.Lerp(Fetch(r0, g1, b0), Fetch(r1, g1, b0), fr);
                    Vector3 c01 = Vector3.Lerp(Fetch(r0, g0, b1), Fetch(r1, g0, b1), fr);
                    Vector3 c11 = Vector3.Lerp(Fetch(r0, g1, b1), Fetch(r1, g1, b1), fr);
                    Vector3 outCol = Vector3.Lerp(Vector3.Lerp(c00, c10, fg), Vector3.Lerp(c01, c11, fg), fb);

                    int dst = (rowBase + b * TargetGridSize + r) * 3;
                    strip[dst + 0] = QuantizeByte(outCol.X);
                    strip[dst + 1] = QuantizeByte(outCol.Y);
                    strip[dst + 2] = QuantizeByte(outCol.Z);
                }
            }
        }
        return strip;
    }

    private static byte[] ResampleHaldClutToStrip32(byte[] srcRgb, int sideW, int n)
    {
        var strip = new byte[StripRgbBytes];
        const float inv31 = 1.0f / (TargetGridSize - 1);
        float nMax = n - 1;
        int n2 = n * n;

        Vector3 Fetch(int ri, int gi, int bi)
        {
            // Standard Hald CLUT linear pixel index: R fastest, then G, then B
            int pix = bi * n2 + gi * n + ri;
            int idx = pix * 3;
            return new Vector3(srcRgb[idx] / 255f, srcRgb[idx + 1] / 255f, srcRgb[idx + 2] / 255f);
        }

        for (int b = 0; b < TargetGridSize; b++)
        {
            float bf = b * inv31 * nMax;
            int b0 = (int)MathF.Floor(bf), b1 = Math.Min(b0 + 1, n - 1);
            float fb = bf - b0;

            for (int g = 0; g < TargetGridSize; g++)
            {
                float gf = g * inv31 * nMax;
                int g0 = (int)MathF.Floor(gf), g1 = Math.Min(g0 + 1, n - 1);
                float fg = gf - g0;
                int rowBase = g * StripWidth;

                for (int r = 0; r < TargetGridSize; r++)
                {
                    float rf = r * inv31 * nMax;
                    int r0 = (int)MathF.Floor(rf), r1 = Math.Min(r0 + 1, n - 1);
                    float fr = rf - r0;

                    Vector3 c00 = Vector3.Lerp(Fetch(r0, g0, b0), Fetch(r1, g0, b0), fr);
                    Vector3 c10 = Vector3.Lerp(Fetch(r0, g1, b0), Fetch(r1, g1, b0), fr);
                    Vector3 c01 = Vector3.Lerp(Fetch(r0, g0, b1), Fetch(r1, g0, b1), fr);
                    Vector3 c11 = Vector3.Lerp(Fetch(r0, g1, b1), Fetch(r1, g1, b1), fr);
                    Vector3 outCol = Vector3.Lerp(Vector3.Lerp(c00, c10, fg), Vector3.Lerp(c01, c11, fg), fb);

                    int dst = (rowBase + b * TargetGridSize + r) * 3;
                    strip[dst + 0] = QuantizeByte(outCol.X);
                    strip[dst + 1] = QuantizeByte(outCol.Y);
                    strip[dst + 2] = QuantizeByte(outCol.Z);
                }
            }
        }
        return strip;
    }

    private static byte QuantizeByte(float v)
        => (byte)Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f), 0, 255);

    private static LutLoadResult Fail(string msg) => new() { Success = false, ErrorMessage = msg };

    // ========================================================================
    //  PURE-C# 8-BIT RGB/RGBA LOSSLESS PNG CODEC (ZERO EXTERNAL DEPENDENCIES)
    // ========================================================================
    public static bool TryDecodePngRgb8(byte[] data, out int width, out int height, out byte[] rgb, out string error)
    {
        width = 0;
        height = 0;
        rgb = [];
        error = string.Empty;

        if (data == null || data.Length < 33)
        {
            error = "PNG file too small.";
            return false;
        }

        ReadOnlySpan<byte> sig = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!data.AsSpan(0, 8).SequenceEqual(sig))
        {
            error = "Invalid PNG signature.";
            return false;
        }

        int pos = 8;
        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        using var idatStream = new MemoryStream();

        while (pos + 12 <= data.Length)
        {
            uint chunkLen = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos, 4));
            if (chunkLen > MaxPngBytes || pos + 12L + chunkLen > data.Length)
            {
                error = "Corrupt PNG chunk length.";
                return false;
            }

            string chunkType = Encoding.ASCII.GetString(data, pos + 4, 4);
            int payloadOffset = pos + 8;

            if (chunkType == "IHDR" && chunkLen >= 13)
            {
                width     = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(payloadOffset, 4));
                height    = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(payloadOffset + 4, 4));
                bitDepth  = data[payloadOffset + 8];
                colorType = data[payloadOffset + 9];
                interlace = data[payloadOffset + 12];
            }
            else if (chunkType == "IDAT")
            {
                idatStream.Write(data, payloadOffset, (int)chunkLen);
            }
            else if (chunkType == "IEND")
            {
                break;
            }

            pos += 12 + (int)chunkLen;
        }

        if (width <= 0 || height <= 0 || width > MaxPngDim || height > MaxPngDim)
        {
            error = $"Invalid PNG dimensions ({width}x{height}).";
            return false;
        }
        if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
        {
            error = $"Unsupported PNG format (bitDepth={bitDepth}, colorType={colorType}, interlace={interlace}).";
            return false;
        }

        int bpp = colorType == 6 ? 4 : 3;
        int stride = width * bpp;
        int expectedRaw = (stride + 1) * height;
        byte[] raw = new byte[expectedRaw];

        idatStream.Position = 0;
        using (var zlib = new ZLibStream(idatStream, CompressionMode.Decompress))
        {
            int totalRead = 0;
            while (totalRead < expectedRaw)
            {
                int n = zlib.Read(raw, totalRead, expectedRaw - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }
            if (totalRead < expectedRaw)
            {
                error = "Truncated PNG IDAT stream.";
                return false;
            }
        }

        byte[] recon = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            int srcRow = y * (stride + 1);
            int dstRow = y * stride;
            byte filter = raw[srcRow];

            for (int x = 0; x < stride; x++)
            {
                byte xByte = raw[srcRow + 1 + x];
                byte a = x >= bpp ? recon[dstRow + x - bpp] : (byte)0;
                byte b = y > 0 ? recon[dstRow - stride + x] : (byte)0;
                byte c = (x >= bpp && y > 0) ? recon[dstRow - stride + x - bpp] : (byte)0;

                byte val = filter switch
                {
                    0 => xByte,
                    1 => unchecked((byte)(xByte + a)),
                    2 => unchecked((byte)(xByte + b)),
                    3 => unchecked((byte)(xByte + ((a + b) >> 1))),
                    4 => unchecked((byte)(xByte + PaethPredictor(a, b, c))),
                    _ => xByte,
                };
                recon[dstRow + x] = val;
            }
        }

        if (bpp == 3)
        {
            rgb = recon;
        }
        else
        {
            rgb = new byte[width * height * 3];
            for (int i = 0, j = 0; i < recon.Length; i += 4, j += 3)
            {
                rgb[j]     = recon[i];
                rgb[j + 1] = recon[i + 1];
                rgb[j + 2] = recon[i + 2];
            }
        }

        return true;
    }

    private static byte PaethPredictor(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    public static byte[] EncodePngRgb8(int width, int height, byte[] rgb)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8; // bitDepth
        ihdr[9] = 2; // RGB
        WriteChunk(ms, "IHDR", ihdr);

        int stride = width * 3;
        byte[] raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++)
        {
            raw[y * (stride + 1)] = 0; // Filter None
            Buffer.BlockCopy(rgb, y * stride, raw, y * (stride + 1) + 1, stride);
        }

        byte[] compressed;
        using (var cms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(cms, CompressionLevel.Fastest, leaveOpen: true))
                zlib.Write(raw, 0, raw.Length);
            compressed = cms.ToArray();
        }

        WriteChunk(ms, "IDAT", compressed);
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] payload)
    {
        byte[] lenBuf = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, (uint)payload.Length);
        byte[] typeBuf = Encoding.ASCII.GetBytes(type);

        s.Write(lenBuf);
        s.Write(typeBuf);
        if (payload.Length > 0)
            s.Write(payload);

        uint crc = ComputeCrc32(typeBuf, payload);
        byte[] crcBuf = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        s.Write(crcBuf);
    }

    private static uint ComputeCrc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte x in a) crc = UpdateCrc(crc, x);
        foreach (byte x in b) crc = UpdateCrc(crc, x);
        return crc ^ 0xFFFFFFFFu;

        static uint UpdateCrc(uint c, byte v)
        {
            c ^= v;
            for (int k = 0; k < 8; k++)
                c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            return c;
        }
    }
}

/// <summary>
/// Lightweight 32-entry in-memory LRU cache for instant single-click / arrow-key LUT previewing.
/// </summary>
public sealed class LutHubCache
{
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<(string Key, long LastWriteUtcTicks, LutLoadResult Result)>> _map =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<(string Key, long LastWriteUtcTicks, LutLoadResult Result)> _lru = new();

    public LutHubCache(int capacity = 32)
    {
        _capacity = Math.Max(4, capacity);
    }

    public LutLoadResult GetOrLoad(string filePath)
    {
        long mtime = 0;
        try { mtime = File.GetLastWriteTimeUtc(filePath).Ticks; } catch { }

        if (_map.TryGetValue(filePath, out var node))
        {
            if (node.Value.LastWriteUtcTicks == mtime && node.Value.Result.Success)
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Result;
            }
            _lru.Remove(node);
            _map.Remove(filePath);
        }

        var loaded = LutHubLoader.TryLoadFile(filePath);
        if (loaded.Success)
        {
            var fresh = new LinkedListNode<(string, long, LutLoadResult)>((filePath, mtime, loaded));
            _lru.AddFirst(fresh);
            _map[filePath] = fresh;
            while (_lru.Count > _capacity && _lru.Last != null)
            {
                var tail = _lru.Last;
                _lru.RemoveLast();
                _map.Remove(tail.Value.Key);
            }
        }
        return loaded;
    }

    public void Clear()
    {
        _map.Clear();
        _lru.Clear();
    }
}
