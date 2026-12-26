using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace LumiaStudio.UI;

/// <summary>
/// Decorative Window Ornaments &amp; Custom PNG Texture layer for Lumia Studio's UI chrome.
/// Supports built-in crisp ImDrawList vector motifs (Cat Paw, Starlight, Mixed, Sakura Petal)
/// as well as user-supplied transparent PNG textures, rendered in 3 selectable placement styles:
///   0 = Corner Watermark
///   1 = Subtle Tiled Pattern
///   2 = Header &amp; Card Accents
/// </summary>
public static partial class StudioTheme
{
    private const int CustomPngMotifId = 5;
    private const long MaxCustomOrnamentFileBytes = 16L * 1024L * 1024L; // 16 MB safety guard

    // Stable internal IDs (5 stays Custom PNG for config compatibility); displayed cleanly in dropdown order.
    private static readonly (int Id, string Name)[] OrnamentMotifChoices =
    [
        (0, "None"),
        (1, "Cat Paw"),
        (2, "Starlight"),
        (3, "Paw & Starlight"),
        (4, "Sakura Petal"),
        (6, "Sweet Heart"),
        (7, "Crescent Moon"),
        (9, "Aetheryte Crystal"),
        (5, "Custom PNG"),
    ];

    private static bool IsValidMotifId(int id) => id is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 7 or 9;

    public static readonly string[] OrnamentStyleNames =
    [
        "Corner Watermark",
        "Subtle Tiled",
        "Header & Corners",
    ];

    private static int _ornamentMotif;
    private static int _ornamentStyle;
    private static float _ornamentOpacity = 0.22f;
    private static float _ornamentScale = 1.00f;
    private static bool _ornamentTintWithTheme = true;
    private static string _ornamentCustomFile = string.Empty;

    private static ITextureProvider? _ornamentTexProvider;
    private static string _ornamentTexDir = string.Empty;
    private static readonly List<string> _ornamentFiles = [];
    private static readonly Dictionary<string, ISharedImmediateTexture> _ornamentTexCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, IDalamudTextureWrap?> _ornamentMaskCache = new(StringComparer.OrdinalIgnoreCase);

    public static string OrnamentTextureDirectory => _ornamentTexDir;
    public static IReadOnlyList<string> AvailableOrnamentFiles => _ornamentFiles;

    public static void InitializeOrnamentTextures(string configRoot, ITextureProvider textureProvider)
    {
        _ornamentTexProvider = textureProvider;
        _ornamentTexDir = Path.Combine(configRoot, "ThemeTextures");
        try { Directory.CreateDirectory(_ornamentTexDir); } catch { }
        RefreshOrnamentFiles();
    }

    public static void RefreshOrnamentFiles()
    {
        _ornamentFiles.Clear();
        _ornamentTexCache.Clear();
        DisposeOrnamentMaskCache();
        if (string.IsNullOrWhiteSpace(_ornamentTexDir) || !Directory.Exists(_ornamentTexDir))
            return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(_ornamentTexDir)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f);
                    return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                _ornamentFiles.Add(Path.GetFileName(file));
            }
        }
        catch { }
    }

    public static void ClearOrnamentTextureCache()
    {
        _ornamentTexCache.Clear();
        DisposeOrnamentMaskCache();
        _ornamentFiles.Clear();
        _ornamentTexProvider = null;
    }

    private static void DisposeOrnamentMaskCache()
    {
        foreach (var wrap in _ornamentMaskCache.Values)
        {
            try { wrap?.Dispose(); } catch { }
        }
        _ornamentMaskCache.Clear();
    }

    private static void ApplyOrnamentConfig(StudioConfig cfg)
    {
        _ornamentMotif = IsValidMotifId(cfg.UiOrnamentMotif) ? cfg.UiOrnamentMotif : 0;
        _ornamentStyle = Math.Clamp(cfg.UiOrnamentStyle, 0, OrnamentStyleNames.Length - 1);
        _ornamentOpacity = float.IsFinite(cfg.UiOrnamentOpacity) ? Math.Clamp(cfg.UiOrnamentOpacity, 0.05f, 0.55f) : 0.22f;
        _ornamentScale = float.IsFinite(cfg.UiOrnamentScale) ? Math.Clamp(cfg.UiOrnamentScale, 0.50f, 1.80f) : 1.00f;
        _ornamentTintWithTheme = cfg.UiOrnamentTintWithTheme;
        _ornamentCustomFile = cfg.UiOrnamentCustomFile ?? string.Empty;
    }

    private static IDalamudTextureWrap? GetCustomOrnamentWrap()
    {
        if (_ornamentTexProvider == null || string.IsNullOrWhiteSpace(_ornamentCustomFile) || string.IsNullOrWhiteSpace(_ornamentTexDir))
            return null;

        string safeName = Path.GetFileName(_ornamentCustomFile);
        if (string.IsNullOrWhiteSpace(safeName))
            return null;

        if (!_ornamentTexCache.TryGetValue(safeName, out var immediate))
        {
            if (!SafeShellHelper.TryResolveContainedPath(_ornamentTexDir, safeName, out string fullPath) || !File.Exists(fullPath))
                return null;
            try
            {
                immediate = _ornamentTexProvider.GetFromFile(fullPath);
                _ornamentTexCache[safeName] = immediate;
            }
            catch
            {
                return null;
            }
        }

        return immediate.GetWrapOrDefault();
    }

    private static IDalamudTextureWrap? GetCustomOrnamentMaskWrap()
    {
        if (_ornamentTexProvider == null || string.IsNullOrWhiteSpace(_ornamentCustomFile) || string.IsNullOrWhiteSpace(_ornamentTexDir))
            return null;

        string safeName = Path.GetFileName(_ornamentCustomFile);
        if (string.IsNullOrWhiteSpace(safeName))
            return null;

        if (_ornamentMaskCache.TryGetValue(safeName, out var cached))
            return cached;

        if (!SafeShellHelper.TryResolveContainedPath(_ornamentTexDir, safeName, out string fullPath) || !File.Exists(fullPath))
        {
            _ornamentMaskCache[safeName] = null;
            return null;
        }

        IDalamudTextureWrap? created = null;
        try
        {
            if (new FileInfo(fullPath).Length <= MaxCustomOrnamentFileBytes
                && TryBuildWhiteAlphaMaskRgba(fullPath, out int w, out int h, out byte[] rgba))
            {
                created = _ornamentTexProvider.CreateFromRaw(RawImageSpecification.Rgba32(w, h), rgba, $"LumiaOrnamentMask:{safeName}");
            }
        }
        catch
        {
            created = null;
        }

        _ornamentMaskCache[safeName] = created;
        return created;
    }

    // Minimal zero-dependency GDI+ decode to build a pure-white alpha mask so black/dark PNG icons tint cleanly.
    private const int OrnamentPixelFormat32bppArgb = 0x26200A;

    [StructLayout(LayoutKind.Sequential)]
    private struct OrnamentGdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OrnamentGdipRect
    {
        public int X, Y, Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OrnamentBitmapData
    {
        public uint Width;
        public uint Height;
        public int Stride;
        public int PixelFormat;
        public nint Scan0;
        public nuint Reserved;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdiplusStartup(out nuint token, ref OrnamentGdiplusStartupInput input, nint output);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern void GdiplusShutdown(nuint token);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipCreateBitmapFromFile(string filename, out nint bitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageWidth(nint image, out uint width);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageHeight(nint image, out uint height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipBitmapLockBits(nint bitmap, ref OrnamentGdipRect rect, uint flags, int format, out OrnamentBitmapData lockedBitmapData);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipBitmapUnlockBits(nint bitmap, ref OrnamentBitmapData lockedBitmapData);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImage(nint image);

    private static bool TryBuildWhiteAlphaMaskRgba(string fullPath, out int width, out int height, out byte[] rgba)
    {
        width = 0;
        height = 0;
        rgba = [];

        var input = new OrnamentGdiplusStartupInput { GdiplusVersion = 1 };
        if (GdiplusStartup(out nuint token, ref input, nint.Zero) != 0)
            return false;

        nint bmp = nint.Zero;
        try
        {
            if (GdipCreateBitmapFromFile(fullPath, out bmp) != 0 || bmp == nint.Zero)
                return false;
            if (GdipGetImageWidth(bmp, out uint wU) != 0 || GdipGetImageHeight(bmp, out uint hU) != 0)
                return false;
            if (wU == 0 || hU == 0 || wU > 4096 || hU > 4096)
                return false;

            int w = (int)wU;
            int h = (int)hU;
            var rect = new OrnamentGdipRect { X = 0, Y = 0, Width = w, Height = h };
            if (GdipBitmapLockBits(bmp, ref rect, 1 /* ImageLockModeRead */, OrnamentPixelFormat32bppArgb, out var bd) != 0)
                return false;

            try
            {
                int rowBytes = w * 4;
                if (bd.Scan0 == nint.Zero || Math.Abs(bd.Stride) < rowBytes)
                    return false;
                byte[] rowBuf = new byte[rowBytes];
                byte[] outBuf = new byte[w * h * 4];
                bool hasTransparency = false;

                // First pass: check whether the image has real alpha transparency
                for (int y = 0; y < h && !hasTransparency; y++)
                {
                    nint rowPtr = bd.Scan0 + y * bd.Stride;
                    Marshal.Copy(rowPtr, rowBuf, 0, rowBytes);
                    for (int x = 3; x < rowBytes; x += 4)
                    {
                        if (rowBuf[x] < 250)
                        {
                            hasTransparency = true;
                            break;
                        }
                    }
                }

                // Second pass: build pure-white RGBA32 mask (RGB = 255,255,255, A = alpha or inverted luma)
                for (int y = 0; y < h; y++)
                {
                    nint rowPtr = bd.Scan0 + y * bd.Stride;
                    Marshal.Copy(rowPtr, rowBuf, 0, rowBytes);
                    int dstRow = y * rowBytes;
                    for (int x = 0; x < rowBytes; x += 4)
                    {
                        byte a;
                        if (hasTransparency)
                        {
                            a = rowBuf[x + 3];
                        }
                        else
                        {
                            // Opaque image: treat darker silhouette pixels as mask alpha
                            int luma = (29 * rowBuf[x] + 150 * rowBuf[x + 1] + 77 * rowBuf[x + 2]) >> 8;
                            a = (byte)(255 - Math.Clamp(luma, 0, 255));
                        }

                        outBuf[dstRow + x]     = 255;
                        outBuf[dstRow + x + 1] = 255;
                        outBuf[dstRow + x + 2] = 255;
                        outBuf[dstRow + x + 3] = a;
                    }
                }

                width = w;
                height = h;
                rgba = outBuf;
                return true;
            }
            finally
            {
                GdipBitmapUnlockBits(bmp, ref bd);
            }
        }
        finally
        {
            if (bmp != nint.Zero) GdipDisposeImage(bmp);
            GdiplusShutdown(token);
        }
    }

    private static void DrawWindowOrnaments(ImDrawListPtr dl, Vector2 winPos, Vector2 winSize, float titleH, Vector4 accent)
    {
        if (_ornamentMotif <= 0 || winSize.X < 120f || winSize.Y < 100f)
            return;

        Vector2 clipMin = new(winPos.X + 1f, winPos.Y + titleH + 1f);
        Vector2 clipMax = new(winPos.X + winSize.X - 1f, winPos.Y + winSize.Y - 1f);
        if (clipMax.X <= clipMin.X + 4f || clipMax.Y <= clipMin.Y + 4f)
            return;

        dl.PushClipRect(clipMin, clipMax, true);
        try
        {
            if (_ornamentMotif == CustomPngMotifId)
            {
                var wrap = _ornamentTintWithTheme
                    ? (GetCustomOrnamentMaskWrap() ?? GetCustomOrnamentWrap())
                    : GetCustomOrnamentWrap();
                if (wrap != null && wrap.Width > 0 && wrap.Height > 0)
                    DrawCustomTextureOrnaments(dl, clipMin, clipMax, wrap, accent);
                return;
            }

            DrawVectorOrnaments(dl, clipMin, clipMax, accent);
        }
        finally
        {
            dl.PopClipRect();
        }
    }

    private static void DrawVectorOrnaments(ImDrawListPtr dl, Vector2 min, Vector2 max, Vector4 accent)
    {
        float w = max.X - min.X;
        float h = max.Y - min.Y;
        float scale = _ornamentScale;
        float op = _ornamentOpacity;

        int PickMotif(int idx) => _ornamentMotif switch
        {
            1 => 1, // Cat Paw
            2 => 2, // Starlight
            3 => (idx % 2 == 0) ? 1 : 2, // Mixed Paw + Starlight
            4 => 4, // Sakura Petal
            6 => 6, // Sweet Heart
            7 => 7, // Crescent Moon
            9 => 9, // Aetheryte Crystal
            _ => 1,
        };

        void Stamp(int motifKind, Vector2 center, float radius, float rotDeg, float alphaMul = 1.0f)
        {
            float a = Math.Clamp(op * alphaMul, 0.01f, 0.85f);
            uint col = U32(accent.X, accent.Y, accent.Z, a);
            float rotRad = rotDeg * (MathF.PI / 180f);
            switch (motifKind)
            {
                case 1:
                    DrawCatPaw(dl, center, radius, rotRad, col);
                    break;
                case 2:
                    DrawStarlight(dl, center, radius, rotRad, col);
                    break;
                case 4:
                    DrawSakuraBlossom(dl, center, radius, rotRad, col);
                    break;
                case 6:
                    DrawSweetHeart(dl, center, radius, rotRad, col);
                    break;
                case 7:
                    DrawCrescentMoon(dl, center, radius, rotRad, col);
                    break;
                case 9:
                    DrawAetheryteCrystal(dl, center, radius, rotRad, col, accent, a);
                    break;
            }
        }

        switch (_ornamentStyle)
        {
            case 0: // Corner Watermark (large bottom-right + soft top-left echo)
            {
                float bigR = Math.Clamp(MathF.Min(w, h) * 0.145f, 34f, 76f) * scale;
                Vector2 br = new(max.X - bigR * 0.82f, max.Y - bigR * 0.82f);
                Stamp(PickMotif(0), br, bigR, -18f, 1.00f);
                Stamp(PickMotif(1), new Vector2(br.X - bigR * 1.18f, br.Y + bigR * 0.42f), bigR * 0.38f, 16f, 0.78f);

                float tlR = bigR * 0.44f;
                Vector2 tl = new(min.X + tlR * 1.15f + 6f, min.Y + tlR * 1.05f + 8f);
                Stamp(PickMotif(1), tl, tlR, -12f, 0.82f);
                Stamp(PickMotif(0), new Vector2(tl.X + tlR * 1.45f, tl.Y - tlR * 0.45f), tlR * 0.52f, 22f, 0.60f);
                break;
            }

            case 1: // Subtle Tiled Pattern (staggered diagonal grid)
            {
                float step = MathF.Max(58f, 88f * scale);
                float r = 13.5f * scale;
                int rows = (int)MathF.Ceiling(h / step) + 1;
                int cols = (int)MathF.Ceiling(w / step) + 2;
                int idx = 0;
                for (int row = 0; row < rows; row++)
                {
                    float y = min.Y + 26f + row * step;
                    float xOff = (row % 2 == 1) ? step * 0.5f : 0f;
                    for (int col = 0; col < cols; col++)
                    {
                        float x = min.X + 24f + col * step + xOff - (row % 2 == 1 ? step * 0.25f : 0f);
                        if (x < min.X - r || x > max.X + r || y < min.Y - r || y > max.Y + r)
                            continue;
                        float rot = ((row + col) % 2 == 0) ? -16f : 16f;
                        Stamp(PickMotif(idx++), new Vector2(x, y), r, rot, 0.78f);
                    }
                }
                break;
            }

            case 2: // Header & Card Accents (delicate ribbon under title bar + corner flourishes)
            {
                float r = 15f * scale;
                float ribY = min.Y + 14f + r * 0.45f;
                uint lineCol = U32(accent.X, accent.Y, accent.Z, Math.Clamp(op * 0.55f, 0.02f, 0.45f));

                // Soft dotted-feel subtle curve beneath title bar
                Vector2 p0 = new(min.X + 16f, ribY - 4f);
                Vector2 p1 = new(min.X + w * 0.5f, ribY + 10f);
                Vector2 p2 = new(max.X - 16f, ribY - 4f);
                dl.AddBezierQuadratic(p0, p1, p2, lineCol, 1.2f, 24);

                Stamp(PickMotif(0), new Vector2(min.X + 26f, ribY + 2f), r * 0.92f, -14f, 0.95f);
                Stamp(PickMotif(1), new Vector2(min.X + w * 0.5f, ribY + 5f), r * 0.98f, 0f, 1.00f);
                Stamp(PickMotif(0), new Vector2(max.X - 26f, ribY + 2f), r * 0.92f, 14f, 0.95f);

                // Subtle mid-side sparkles & bottom corner flourishes
                if (h > 220f)
                {
                    Stamp(PickMotif(1), new Vector2(min.X + 18f, min.Y + h * 0.48f), r * 0.65f, 12f, 0.62f);
                    Stamp(PickMotif(1), new Vector2(max.X - 18f, min.Y + h * 0.48f), r * 0.65f, -12f, 0.62f);
                }
                Stamp(PickMotif(1), new Vector2(min.X + 24f, max.Y - 22f), r * 0.85f, 15f, 0.80f);
                Stamp(PickMotif(0), new Vector2(max.X - 26f, max.Y - 24f), r * 1.10f, -14f, 0.92f);
                break;
            }
        }
    }

    private static void DrawCustomTextureOrnaments(
        ImDrawListPtr dl, Vector2 min, Vector2 max, IDalamudTextureWrap wrap, Vector4 accent)
    {
        float w = max.X - min.X;
        float h = max.Y - min.Y;
        float aspect = Math.Clamp(wrap.Width / (float)Math.Max(1, wrap.Height), 0.20f, 5.0f);
        float scale = _ornamentScale;
        float op = _ornamentOpacity;

        uint MakeTint(float alphaMul = 1.0f)
        {
            float a = Math.Clamp(op * alphaMul, 0.01f, 0.90f);
            return _ornamentTintWithTheme
                ? U32(accent.X, accent.Y, accent.Z, a)
                : U32(1f, 1f, 1f, a);
        }

        void BlitCentered(Vector2 center, float boxSize, float alphaMul = 1.0f)
        {
            float iw = aspect >= 1f ? boxSize : boxSize * aspect;
            float ih = aspect >= 1f ? boxSize / aspect : boxSize;
            Vector2 p0 = new(center.X - iw * 0.5f, center.Y - ih * 0.5f);
            Vector2 p1 = new(center.X + iw * 0.5f, center.Y + ih * 0.5f);
            dl.AddImage(wrap.Handle, p0, p1, Vector2.Zero, Vector2.One, MakeTint(alphaMul));
        }

        switch (_ornamentStyle)
        {
            case 0: // Corner Watermark
            {
                float bigSz = Math.Clamp(MathF.Min(w, h) * 0.34f, 84f, 210f) * scale;
                float iw = aspect >= 1f ? bigSz : bigSz * aspect;
                float ih = aspect >= 1f ? bigSz / aspect : bigSz;
                Vector2 brCenter = new(max.X - iw * 0.5f - 10f, max.Y - ih * 0.5f - 10f);
                BlitCentered(brCenter, bigSz, 1.0f);

                float smallSz = bigSz * 0.42f;
                float siw = aspect >= 1f ? smallSz : smallSz * aspect;
                float sih = aspect >= 1f ? smallSz / aspect : smallSz;
                Vector2 tlCenter = new(min.X + siw * 0.5f + 10f, min.Y + sih * 0.5f + 10f);
                BlitCentered(tlCenter, smallSz, 0.68f);
                break;
            }

            case 1: // Subtle Tiled Pattern
            {
                float tileSz = 42f * scale;
                float step = MathF.Max(68f, tileSz * 2.15f);
                int rows = (int)MathF.Ceiling(h / step) + 1;
                int cols = (int)MathF.Ceiling(w / step) + 2;
                for (int row = 0; row < rows; row++)
                {
                    float y = min.Y + 32f + row * step;
                    float xOff = (row % 2 == 1) ? step * 0.5f : 0f;
                    for (int col = 0; col < cols; col++)
                    {
                        float x = min.X + 32f + col * step + xOff - (row % 2 == 1 ? step * 0.25f : 0f);
                        if (x < min.X - tileSz || x > max.X + tileSz || y < min.Y - tileSz || y > max.Y + tileSz)
                            continue;
                        BlitCentered(new Vector2(x, y), tileSz, 0.80f);
                    }
                }
                break;
            }

            case 2: // Header & Corners
            {
                float sz = 36f * scale;
                float topY = min.Y + sz * 0.5f + 8f;
                BlitCentered(new Vector2(min.X + sz * 0.5f + 10f, topY), sz * 0.90f, 0.90f);
                BlitCentered(new Vector2(min.X + w * 0.5f, topY + 2f), sz * 0.95f, 0.95f);
                BlitCentered(new Vector2(max.X - sz * 0.5f - 10f, topY), sz * 0.90f, 0.90f);

                float botY = max.Y - sz * 0.5f - 10f;
                BlitCentered(new Vector2(min.X + sz * 0.5f + 10f, botY), sz * 0.85f, 0.80f);
                BlitCentered(new Vector2(max.X - sz * 0.5f - 10f, botY), sz * 1.15f, 0.95f);
                break;
            }
        }
    }

    // ------------------------------------------------------------------------
    //  ImDrawList Vector Motif Primitives (Zero allocations, crisp at any DPI)
    // ------------------------------------------------------------------------

    private static Vector2 RotPoint(Vector2 origin, float lx, float ly, float cosR, float sinR)
        => new(origin.X + lx * cosR - ly * sinR, origin.Y + lx * sinR + ly * cosR);

    private static void AddRotatedEllipseFilled(
        ImDrawListPtr dl, Vector2 center, float rx, float ry, float rotRad, uint col, int segments = 16)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        dl.PathClear();
        for (int i = 0; i < segments; i++)
        {
            float a = i * (MathF.PI * 2f / segments);
            float lx = MathF.Cos(a) * rx;
            float ly = MathF.Sin(a) * ry;
            dl.PathLineTo(RotPoint(center, lx, ly, cosR, sinR));
        }
        dl.PathFillConvex(col);
    }

    private static void DrawCatPaw(ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float s = radius / 16f;

        // Main palm pad (smooth high-segment ellipse, zero overlap with toe beans)
        Vector2 palmC = RotPoint(center, 0f, 4.6f * s, cosR, sinR);
        AddRotatedEllipseFilled(dl, palmC, 8.2f * s, 6.2f * s, rotRad, col, 32);

        // 4 angled toe beans
        Vector2 t0 = RotPoint(center, -9.2f * s, -3.6f * s, cosR, sinR);
        Vector2 t1 = RotPoint(center, -3.3f * s, -8.8f * s, cosR, sinR);
        Vector2 t2 = RotPoint(center,  3.3f * s, -8.8f * s, cosR, sinR);
        Vector2 t3 = RotPoint(center,  9.2f * s, -3.6f * s, cosR, sinR);

        AddRotatedEllipseFilled(dl, t0, 3.1f * s, 4.2f * s, rotRad - 0.34f, col, 22);
        AddRotatedEllipseFilled(dl, t1, 3.2f * s, 4.5f * s, rotRad - 0.11f, col, 22);
        AddRotatedEllipseFilled(dl, t2, 3.2f * s, 4.5f * s, rotRad + 0.11f, col, 22);
        AddRotatedEllipseFilled(dl, t3, 3.1f * s, 4.2f * s, rotRad + 0.34f, col, 22);
    }

    private static void DrawStarlight(ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float inner = radius * 0.24f;

        // 4-point concave starlight rendered as 4 convex triangles meeting at center
        Vector2 pTop   = RotPoint(center, 0f, -radius, cosR, sinR);
        Vector2 pRight = RotPoint(center, radius, 0f, cosR, sinR);
        Vector2 pBot   = RotPoint(center, 0f, radius, cosR, sinR);
        Vector2 pLeft  = RotPoint(center, -radius, 0f, cosR, sinR);

        Vector2 iTR = RotPoint(center,  inner, -inner, cosR, sinR);
        Vector2 iBR = RotPoint(center,  inner,  inner, cosR, sinR);
        Vector2 iBL = RotPoint(center, -inner,  inner, cosR, sinR);
        Vector2 iTL = RotPoint(center, -inner, -inner, cosR, sinR);

        dl.AddQuadFilled(center, iTL, pTop, iTR, col);
        dl.AddQuadFilled(center, iTR, pRight, iBR, col);
        dl.AddQuadFilled(center, iBR, pBot, iBL, col);
        dl.AddQuadFilled(center, iBL, pLeft, iTL, col);

        // Two delicate companion twinkle dots
        Vector2 d1 = RotPoint(center, radius * 0.78f, -radius * 0.64f, cosR, sinR);
        Vector2 d2 = RotPoint(center, -radius * 0.72f, radius * 0.68f, cosR, sinR);
        dl.AddCircleFilled(d1, MathF.Max(1.4f, radius * 0.13f), col, 10);
        dl.AddCircleFilled(d2, MathF.Max(1.1f, radius * 0.09f), col, 10);
    }

    private static void DrawSakuraBlossom(ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col)
    {
        float petalDist = radius * 0.53f;
        float rx = radius * 0.27f;
        float ry = radius * 0.44f;
        for (int i = 0; i < 5; i++)
        {
            float a = rotRad + i * (MathF.PI * 2f / 5f);
            Vector2 pc = new(center.X + MathF.Sin(a) * petalDist, center.Y - MathF.Cos(a) * petalDist);
            AddRotatedEllipseFilled(dl, pc, rx, ry, a, col, 20);
        }
    }

    private static void DrawSweetHeart(ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float s = radius / 16.5f;

        // Seamless non-overlapping triangle fan along the classic parametric heart curve
        const int segs = 40;
        Vector2 fanOrigin = RotPoint(center, 0f, 1.5f * s, cosR, sinR);
        Vector2 firstPt = default;
        Vector2 prevPt = default;
        for (int i = 0; i <= segs; i++)
        {
            float t = i * (MathF.PI * 2f / segs);
            float st = MathF.Sin(t);
            float lx = 16f * st * st * st * s;
            float ly = (-(13f * MathF.Cos(t) - 5f * MathF.Cos(2f * t) - 2f * MathF.Cos(3f * t) - MathF.Cos(4f * t)) - 1.5f) * s;
            Vector2 pt = RotPoint(center, lx, ly, cosR, sinR);
            if (i == 0)
            {
                firstPt = pt;
            }
            else
            {
                dl.AddTriangleFilled(fanOrigin, prevPt, i == segs ? firstPt : pt, col);
            }
            prevPt = pt;
        }

        // Delicate companion mini sparkle outside top-right lobe (zero overlap)
        Vector2 sp = RotPoint(center, 15.2f * s, -12.5f * s, cosR, sinR);
        DrawMiniSparkle(dl, sp, 4.2f * s, rotRad, col);
    }

    private static void DrawMiniSparkle(ImDrawListPtr dl, Vector2 center, float r, float rotRad, uint col)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float inner = r * 0.25f;
        Vector2 pT = RotPoint(center, 0f, -r, cosR, sinR);
        Vector2 pR = RotPoint(center, r, 0f, cosR, sinR);
        Vector2 pB = RotPoint(center, 0f, r, cosR, sinR);
        Vector2 pL = RotPoint(center, -r, 0f, cosR, sinR);
        Vector2 iTR = RotPoint(center,  inner, -inner, cosR, sinR);
        Vector2 iBR = RotPoint(center,  inner,  inner, cosR, sinR);
        Vector2 iBL = RotPoint(center, -inner,  inner, cosR, sinR);
        Vector2 iTL = RotPoint(center, -inner, -inner, cosR, sinR);
        dl.AddQuadFilled(center, iTL, pT, iTR, col);
        dl.AddQuadFilled(center, iTR, pR, iBR, col);
        dl.AddQuadFilled(center, iBR, pB, iBL, col);
        dl.AddQuadFilled(center, iBL, pL, iTL, col);
    }

    private static void DrawCrescentMoon(ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float rOuter = radius * 0.92f;
        float rInner = radius * 0.72f;
        float innerOffX = radius * 0.34f;
        float innerOffY = -radius * 0.14f;

        // Build crescent as a strip of convex quads between outer arc and inner arc (concave-safe!)
        const int segs = 32;
        const float startA = 0.62f;           // ~35 deg
        const float endA   = MathF.PI * 1.72f; // ~310 deg
        Vector2 prevO = default;
        Vector2 prevI = default;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float a = startA + (endA - startA) * t;
            // Taper thickness smoothly to sharp tips at t=0 and t=1
            float taper = MathF.Sin(t * MathF.PI);
            float ox = MathF.Cos(a) * rOuter;
            float oy = MathF.Sin(a) * rOuter;
            float ix = innerOffX + MathF.Cos(a) * rInner;
            float iy = innerOffY + MathF.Sin(a) * rInner;
            float bx = ox + (ix - ox) * taper;
            float by = oy + (iy - oy) * taper;

            Vector2 curO = RotPoint(center, ox, oy, cosR, sinR);
            Vector2 curI = RotPoint(center, bx, by, cosR, sinR);
            if (i > 0)
                dl.AddQuadFilled(prevO, curO, curI, prevI, col);
            prevO = curO;
            prevI = curI;
        }

        // Hanging mini starlight tucked inside the crescent curve
        Vector2 starC = RotPoint(center, radius * 0.42f, -radius * 0.16f, cosR, sinR);
        DrawMiniSparkle(dl, starC, radius * 0.34f, rotRad, col);
    }

    private static void DrawAetheryteCrystal(
        ImDrawListPtr dl, Vector2 center, float radius, float rotRad, uint col, Vector4 accent, float alpha)
    {
        float cosR = MathF.Cos(rotRad);
        float sinR = MathF.Sin(rotRad);
        float s = radius / 16f;

        // Main elongated Aetheryte crystal diamond
        Vector2 top = RotPoint(center, 0f, -15.5f * s, cosR, sinR);
        Vector2 rgt = RotPoint(center,  7.2f * s, 0f, cosR, sinR);
        Vector2 bot = RotPoint(center, 0f,  15.5f * s, cosR, sinR);
        Vector2 lft = RotPoint(center, -7.2f * s, 0f, cosR, sinR);
        dl.AddQuadFilled(top, rgt, bot, lft, col);

        // Flanking mini floating crystal shards (left & right)
        uint shardCol = U32(accent.X, accent.Y, accent.Z, Math.Clamp(alpha * 0.72f, 0.01f, 0.80f));
        Vector2 lsT = RotPoint(center, -10.5f * s, -7.5f * s, cosR, sinR);
        Vector2 lsR = RotPoint(center,  -8.4f * s, -1.5f * s, cosR, sinR);
        Vector2 lsB = RotPoint(center, -10.8f * s,  4.5f * s, cosR, sinR);
        Vector2 lsL = RotPoint(center, -13.0f * s, -1.5f * s, cosR, sinR);
        dl.AddQuadFilled(lsT, lsR, lsB, lsL, shardCol);

        Vector2 rsT = RotPoint(center, 10.5f * s, -7.5f * s, cosR, sinR);
        Vector2 rsR = RotPoint(center, 13.0f * s, -1.5f * s, cosR, sinR);
        Vector2 rsB = RotPoint(center, 10.8f * s,  4.5f * s, cosR, sinR);
        Vector2 rsL = RotPoint(center,  8.4f * s, -1.5f * s, cosR, sinR);
        dl.AddQuadFilled(rsT, rsR, rsB, rsL, shardCol);

        // Subtle orbit halo ring
        uint ringCol = U32(accent.X, accent.Y, accent.Z, Math.Clamp(alpha * 0.50f, 0.01f, 0.55f));
        dl.AddCircle(center, 13.0f * s, ringCol, 24, MathF.Max(1.0f, 1.15f * s));
    }

    // ------------------------------------------------------------------------
    //  Shared Ornament Settings UI (used by SettingsView & ThemeBuilderView)
    // ------------------------------------------------------------------------

    public static void DrawOrnamentSettingsPanel(StudioConfig cfg, ref bool dirty, string idSuffix)
    {
        float availW = MathF.Max(220f, ImGui.GetContentRegionAvail().X - 4f);
        const float gap = 5f;

        ImGui.TextColored(ActiveAccent, "Window Ornament & Texture");
        ImGui.SameLine(0, 8f);
        ImGui.TextDisabled("(UI background decoration)");

        int motifId = IsValidMotifId(cfg.UiOrnamentMotif) ? cfg.UiOrnamentMotif : 0;
        string currentMotifName = OrnamentMotifChoices[0].Name;
        for (int i = 0; i < OrnamentMotifChoices.Length; i++)
        {
            if (OrnamentMotifChoices[i].Id == motifId)
            {
                currentMotifName = OrnamentMotifChoices[i].Name;
                break;
            }
        }

        ImGui.SetNextItemWidth(MathF.Min(230f, availW));
        if (ImGui.BeginCombo($"Motif##orn_motif_{idSuffix}", currentMotifName))
        {
            for (int i = 0; i < OrnamentMotifChoices.Length; i++)
            {
                var choice = OrnamentMotifChoices[i];
                bool selected = choice.Id == motifId;
                if (ImGui.Selectable(choice.Name, selected))
                {
                    cfg.UiOrnamentMotif = choice.Id;
                    if (choice.Id == CustomPngMotifId && string.IsNullOrWhiteSpace(cfg.UiOrnamentCustomFile) && _ornamentFiles.Count > 0)
                        cfg.UiOrnamentCustomFile = _ornamentFiles[0];
                    ApplyConfig(cfg);
                    dirty = true;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Choose a built-in cute/FFXIV vector ornament or load your own transparent PNG texture.");

        if (cfg.UiOrnamentMotif <= 0)
            return;

        // 3 Placement Style Pills
        float pillW = MathF.Floor((availW - gap * 2f) / 3f);
        for (int s = 0; s < OrnamentStyleNames.Length; s++)
        {
            if (s > 0) ImGui.SameLine(0, gap);
            bool active = cfg.UiOrnamentStyle == s;
            string tip = s switch
            {
                0 => "Large soft watermark in the bottom-right corner with a subtle top-left accent.",
                1 => "Soft diagonal repeating pattern across the window background.",
                _ => "Delicate ribbon and motifs below the title bar with bottom corner flourishes.",
            };
            if (DrawOptionPill($"##orn_style_{idSuffix}_{s}", OrnamentStyleNames[s], new Vector2(pillW, 23f), active, ActiveAccent, tip))
            {
                cfg.UiOrnamentStyle = s;
                ApplyConfig(cfg);
                dirty = true;
            }
        }

        // Opacity & Scale sliders side-by-side
        float halfW = MathF.Floor((availW - 10f) * 0.5f);
        float opPct = Math.Clamp(cfg.UiOrnamentOpacity, 0.05f, 0.55f) * 100f;
        ImGui.SetNextItemWidth(halfW);
        if (ImGui.SliderFloat($"##orn_op_{idSuffix}", ref opPct, 5f, 55f, "Opacity %.0f%%"))
        {
            cfg.UiOrnamentOpacity = Math.Clamp(opPct / 100f, 0.05f, 0.55f);
            ApplyConfig(cfg);
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Controls ornament visibility. Lower values keep text crisp and easy to read.");

        ImGui.SameLine(0, 10f);
        float scPct = Math.Clamp(cfg.UiOrnamentScale, 0.50f, 1.80f) * 100f;
        ImGui.SetNextItemWidth(halfW);
        if (ImGui.SliderFloat($"##orn_sc_{idSuffix}", ref scPct, 50f, 180f, "Scale %.0f%%"))
        {
            cfg.UiOrnamentScale = Math.Clamp(scPct / 100f, 0.50f, 1.80f);
            ApplyConfig(cfg);
            dirty = true;
        }

        // Custom PNG controls
        if (cfg.UiOrnamentMotif == CustomPngMotifId)
        {
            float btnW = 66f;
            float openW = 86f;
            float comboW = MathF.Max(110f, availW - btnW - openW - gap * 2f);
            string currentLabel = string.IsNullOrWhiteSpace(cfg.UiOrnamentCustomFile)
                ? (_ornamentFiles.Count == 0 ? "(No PNGs in ThemeTextures)" : "(Select PNG...)")
                : cfg.UiOrnamentCustomFile;

            ImGui.SetNextItemWidth(comboW);
            if (ImGui.BeginCombo($"##orn_png_{idSuffix}", currentLabel))
            {
                if (_ornamentFiles.Count == 0)
                {
                    ImGui.TextDisabled("Drop .png files into ThemeTextures folder");
                }
                else
                {
                    foreach (string file in _ornamentFiles)
                    {
                        bool sel = string.Equals(cfg.UiOrnamentCustomFile, file, StringComparison.OrdinalIgnoreCase);
                        if (ImGui.Selectable(file, sel))
                        {
                            cfg.UiOrnamentCustomFile = file;
                            ApplyConfig(cfg);
                            dirty = true;
                        }
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine(0, gap);
            if (ImGui.Button($"Refresh##orn_ref_{idSuffix}", new Vector2(btnW, 0)))
            {
                RefreshOrnamentFiles();
                if (string.IsNullOrWhiteSpace(cfg.UiOrnamentCustomFile) && _ornamentFiles.Count > 0)
                {
                    cfg.UiOrnamentCustomFile = _ornamentFiles[0];
                    ApplyConfig(cfg);
                    dirty = true;
                }
            }

            ImGui.SameLine(0, gap);
            if (ImGui.Button($"Open Folder##orn_dir_{idSuffix}", new Vector2(openW, 0)))
            {
                if (!string.IsNullOrWhiteSpace(_ornamentTexDir))
                    SafeShellHelper.TryOpenDirectory(_ornamentTexDir, createIfMissing: true, out _);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Opens the ThemeTextures folder where you can drop custom PNG/WebP ornaments.");

            bool tint = cfg.UiOrnamentTintWithTheme;
            if (ImGui.Checkbox($"Tint PNG with Theme Accent##orn_tint_{idSuffix}", ref tint))
            {
                cfg.UiOrnamentTintWithTheme = tint;
                ApplyConfig(cfg);
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("On: Recolors any transparent PNG (including dark/black icons) to match your active theme accent.\nOff: Displays the PNG's original full colors.");
        }
    }
}
