using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace LumiaStudio;

/// <summary>
/// Zero-dependency, lossless Windows GDI+ Camera Viewfinder Screenshot Stamper.
/// Watches the ReShade / GShade / FFXIV screenshot folder only while Camera Viewfinder + Stamp to Screenshot
/// is active, waits cleanly for 4K/8K image writes to finish, renders the active Viewfinder style at full
/// native image resolution on a background thread (0% game FPS hit), and saves losslessly to PNG.
/// </summary>
public sealed class ScreenshotViewfinderStamper : IDisposable
{
    private const int PixelFormat32bppArgb = 0x26200A;
    private const int Rotate90FlipNone = 1;  // +90 deg CW
    private const int Rotate270FlipNone = 3; // -90 deg CCW
    private const int UnitPixel = 2;
    private const int SmoothingModeAntiAlias = 4;
    private const int TextRenderingHintAntiAlias = 4;
    private const int FontStyleRegular = 0;
    private const int FontStyleBold = 1;
    private const int FillModeAlternate = 0;

    private static readonly Guid PngEncoderClsid = new("557CF406-1A04-11D3-9A73-0000F81EF32E");

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressBackgroundThread;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectF
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern void GdiplusShutdown(nint token);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipCreateBitmapFromFile(string filename, out nint bitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, nint scan0, out nint bitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipImageRotateFlip(nint image, int rotateFlipType);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageWidth(nint image, out uint width);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageHeight(nint image, out uint height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageGraphicsContext(nint image, out nint graphics);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeleteGraphics(nint graphics);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawImageRectI(nint graphics, nint image, int x, int y, int width, int height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawImageRectRectI(
        nint graphics, nint image,
        int dstx, int dsty, int dstwidth, int dstheight,
        int srcx, int srcy, int srcwidth, int srcheight,
        int srcUnit, nint imageAttributes, nint callback, nint callbackData);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreateImageAttributes(out nint imageattr);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImageAttributes(nint imageattr);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern unsafe int GdipSetImageAttributesColorMatrix(
        nint imageattr, int type, [MarshalAs(UnmanagedType.Bool)] bool enableFlag,
        float* colourMatrix, float* grayMatrix, int flags);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetInterpolationMode(nint graphics, int interpolationMode);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipTranslateWorldTransform(nint graphics, float dx, float dy, int order);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipRotateWorldTransform(nint graphics, float angle, int order);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipResetWorldTransform(nint graphics);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetSmoothingMode(nint graphics, int smoothingMode);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetTextRenderingHint(nint graphics, int mode);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreatePen1(uint color, float width, int unit, out nint pen);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeletePen(nint pen);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreateSolidFill(uint color, out nint brush);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeleteBrush(nint brush);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawLine(nint graphics, nint pen, float x1, float y1, float x2, float y2);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawRectangle(nint graphics, nint pen, float x, float y, float width, float height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipFillRectangle(nint graphics, nint brush, float x, float y, float width, float height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawEllipse(nint graphics, nint pen, float x, float y, float width, float height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipFillEllipse(nint graphics, nint brush, float x, float y, float width, float height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern unsafe int GdipFillPolygon(nint graphics, nint brush, float* points, int count, int fillMode);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreatePath(int brushMode, out nint path);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeletePath(nint path);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipAddPathArc(nint path, float x, float y, float width, float height, float startAngle, float sweepAngle);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipAddPathEllipse(nint path, float x, float y, float width, float height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetClipPath(nint graphics, nint path, int combineMode);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipResetClip(nint graphics);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipClosePathFigure(nint path);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDrawPath(nint graphics, nint pen, nint path);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipFillPath(nint graphics, nint brush, nint path);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipCreateFontFamilyFromName(string name, nint fontCollection, out nint fontFamily);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetGenericFontFamilyMonospace(out nint nativeFamily);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetGenericFontFamilySansSerif(out nint nativeFamily);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeleteFontFamily(nint fontFamily);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreateFont(nint fontFamily, float emSize, int style, int unit, out nint font);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeleteFont(nint font);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCreateStringFormat(int formatAttributes, ushort language, out nint format);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetStringFormatAlign(nint format, int align);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipSetStringFormatLineAlign(nint format, int align);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDeleteStringFormat(nint format);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipDrawString(nint graphics, string text, int length, nint font, ref RectF layoutRect, nint stringFormat, nint brush);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipSaveImageToFile(nint image, string filename, ref Guid clsidEncoder, nint encoderParams);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImage(nint image);

    private const int MaxWorkers = 2;
    private readonly object _watcherLock = new();
    private readonly object _snapshotLock = new();
    private readonly SemaphoreSlim _workerGate = new(MaxWorkers, MaxWorkers);
    private readonly ConcurrentDictionary<string, long> _recentFiles = new(StringComparer.OrdinalIgnoreCase);

    private FileSystemWatcher? _watcher;
    private string _activeWatchDir = string.Empty;
    private nint _gdipToken;
    private bool _gdipReady;
    private volatile bool _disposed;

    private volatile bool _armed;
    private volatile bool _overwriteOriginal;
    private volatile int _rotMode; // 0 = Upright, 1 = +90 CW, 2 = -90 CCW
    private ViewfinderSnapshot _latestSnapshot;

    public string DetectedScreenshotDir { get; private set; } = string.Empty;
    public string DetectedSource { get; private set; } = "Not detected";
    public string ActiveWatchDir => _activeWatchDir;
    public bool IsWatching => _watcher != null && _armed;
    public string LastStatus { get; private set; } = string.Empty;
    public bool LastStatusIsError { get; private set; }
    public string LastOutputDir { get; private set; } = string.Empty;
    public int ProcessedCount { get; private set; }

    public ScreenshotViewfinderStamper(string reshadeBasePath)
    {
        try
        {
            var input = new GdiplusStartupInput { GdiplusVersion = 1 };
            if (GdiplusStartup(out _gdipToken, ref input, 0) == 0 && _gdipToken != 0)
                _gdipReady = true;
        }
        catch
        {
            _gdipReady = false;
        }

        DetectScreenshotDir(reshadeBasePath);
    }

    public void DetectScreenshotDir(string reshadeBasePath)
    {
        DetectedScreenshotDir = string.Empty;
        DetectedSource = "Not detected — enter folder manually";

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath))
        {
            string[] iniNames = ["GShade.ini", "ReShade.ini"];
            foreach (string iniName in iniNames)
            {
                string iniPath = Path.Combine(reshadeBasePath, iniName);
                if (!File.Exists(iniPath))
                    continue;

                try
                {
                    bool inScreenshot = false;
                    foreach (string rawLine in File.ReadLines(iniPath))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                            continue;

                        if (line[0] == '[' && line[^1] == ']')
                        {
                            inScreenshot = line.Equals("[SCREENSHOT]", StringComparison.OrdinalIgnoreCase);
                            continue;
                        }

                        if (!inScreenshot || !line.StartsWith("SavePath=", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string raw = line["SavePath=".Length..].Trim().Trim('"');
                        string resolved = ResolveSavePath(raw, reshadeBasePath);
                        if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
                        {
                            DetectedScreenshotDir = resolved;
                            DetectedSource = $"Auto-detected from {iniName} ([SCREENSHOT])";
                            return;
                        }
                    }
                }
                catch { }
            }

            DetectedScreenshotDir = reshadeBasePath;
            DetectedSource = "ReShade base folder (default SavePath)";
            return;
        }

        try
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string ffxivShots = Path.Combine(docs, "My Games", "FINAL FANTASY XIV - A Realm Reborn", "screenshots");
            if (Directory.Exists(ffxivShots))
            {
                DetectedScreenshotDir = ffxivShots;
                DetectedSource = "FFXIV default screenshots folder";
            }
        }
        catch { }
    }

    public string ResolveEffectiveWatchDir(StudioConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.ViewfinderScreenshotDir))
            return cfg.ViewfinderScreenshotDir.Trim();
        return DetectedScreenshotDir;
    }

    public void SyncState(
        bool shouldWatch,
        string watchDir,
        bool overwriteOriginal,
        int rotMode,
        in ViewfinderSnapshot snapshot,
        bool suppressOwnWatcher = false)
    {
        if (_disposed)
            return;

        lock (_snapshotLock)
            _latestSnapshot = snapshot;

        _armed = shouldWatch && _gdipReady;
        _overwriteOriginal = overwriteOriginal;
        _rotMode = Math.Clamp(rotMode, 0, 2);

        string normalized = shouldWatch && !suppressOwnWatcher && !string.IsNullOrWhiteSpace(watchDir) ? watchDir.Trim() : string.Empty;
        if (!string.Equals(normalized, _activeWatchDir, StringComparison.OrdinalIgnoreCase))
            ReconfigureWatcher(normalized);
    }

    public void QueueExternalFile(string fullPath, bool alreadyRotated = true)
    {
        if (_disposed || !_armed || string.IsNullOrWhiteSpace(fullPath))
            return;

        ViewfinderSnapshot snap;
        lock (_snapshotLock)
            snap = _latestSnapshot;

        bool overwrite = _overwriteOriginal;
        int rotMode = alreadyRotated ? 0 : _rotMode;
        _ = Task.Run(() => ProcessScreenshotAsync(fullPath, overwrite, rotMode, snap));
    }

    private void ReconfigureWatcher(string targetDir)
    {
        lock (_watcherLock)
        {
            if (_watcher != null)
            {
                try
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnFileEvent;
                    _watcher.Renamed -= OnFileRenamed;
                    _watcher.Dispose();
                }
                catch { }
                _watcher = null;
            }

            _activeWatchDir = string.Empty;
            if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
                return;

            try
            {
                var w = new FileSystemWatcher(targetDir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
                };
                w.Created += OnFileEvent;
                w.Renamed += OnFileRenamed;
                w.EnableRaisingEvents = true;
                _watcher = w;
                _activeWatchDir = targetDir;
            }
            catch (Exception ex)
            {
                LastStatus = $"Watcher error: {ex.Message}";
                LastStatusIsError = true;
            }
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => EnqueueIfScreenshot(e.FullPath);
    private void OnFileRenamed(object sender, RenamedEventArgs e) => EnqueueIfScreenshot(e.FullPath);

    private void EnqueueIfScreenshot(string fullPath)
    {
        if (!_armed || _disposed || string.IsNullOrWhiteSpace(fullPath))
            return;

        string ext = Path.GetExtension(fullPath);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            return;

        string fileName = Path.GetFileName(fullPath);
        if (fileName.Contains("_vf_tmp_", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains("_vf.", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains("_hs_tmp_", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith('.'))
            return;

        long now = Environment.TickCount64;
        if (_recentFiles.TryGetValue(fullPath, out long lastMs) && now - lastMs < 3500)
            return;
        _recentFiles[fullPath] = now;

        if (_recentFiles.Count > 64)
        {
            foreach (var kv in _recentFiles)
            {
                if (now - kv.Value > 15000)
                    _recentFiles.TryRemove(kv.Key, out _);
            }
        }

        ViewfinderSnapshot snap;
        lock (_snapshotLock)
            snap = _latestSnapshot;

        bool overwrite = _overwriteOriginal;
        int rotMode = _rotMode;
        _ = Task.Run(() => ProcessScreenshotAsync(fullPath, overwrite, rotMode, snap));
    }

    private async Task ProcessScreenshotAsync(string sourcePath, bool overwrite, int rotMode, ViewfinderSnapshot snap)
    {
        bool gateAcquired = false;
        try
        {
            if (_disposed || !_gdipReady)
                return;

            try
            {
                await _workerGate.WaitAsync().ConfigureAwait(false);
                gateAcquired = true;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (_disposed || !_gdipReady)
                return;

            if (!await WaitForFileReadyAsync(sourcePath).ConfigureAwait(false))
                return;

            if (_disposed || !_gdipReady)
                return;

            string dir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(sourcePath);

            string outDir = overwrite ? dir : Path.Combine(dir, "Viewfinder");
            Directory.CreateDirectory(outDir);

            string finalPath = overwrite
                ? Path.Combine(dir, stem + ".png")
                : Path.Combine(outDir, stem + "_vf.png");

            string tempPath = Path.Combine(outDir, $"{stem}_vf_tmp_{Environment.TickCount64}.png");

            bool ok = StampImageLossless(sourcePath, tempPath, snap, rotMode, out string detail);
            if (!ok)
            {
                TryDeleteFile(tempPath);
                LastStatus = detail;
                LastStatusIsError = true;
                return;
            }

            if (overwrite)
            {
                _recentFiles[finalPath] = Environment.TickCount64;
                File.Move(tempPath, finalPath, overwrite: true);
                if (!string.Equals(sourcePath, finalPath, StringComparison.OrdinalIgnoreCase))
                    TryDeleteFile(sourcePath);
            }
            else
            {
                File.Move(tempPath, finalPath, overwrite: true);
            }

            ProcessedCount++;
            LastOutputDir = outDir;
            LastStatus = $"Stamped {Path.GetFileName(finalPath)} ({detail})";
            LastStatusIsError = false;
        }
        catch (Exception ex)
        {
            LastStatus = $"Viewfinder stamp failed: {ex.Message}";
            LastStatusIsError = true;
        }
        finally
        {
            if (gateAcquired)
            {
                try { _workerGate.Release(); } catch { }
            }
        }
    }

    private async Task<bool> WaitForFileReadyAsync(string path)
    {
        long prevLen = -1;
        int stableCount = 0;

        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (_disposed)
                return false;
            await Task.Delay(attempt < 5 ? 120 : 180).ConfigureAwait(false);
            if (_disposed || !File.Exists(path))
                return false;

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                long len = fs.Length;
                if (len > 1024 && len == prevLen)
                {
                    stableCount++;
                    if (stableCount >= 2)
                        return true;
                }
                else
                {
                    prevLen = len;
                    stableCount = 0;
                }
            }
            catch (IOException)
            {
                stableCount = 0;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static bool StampImageLossless(string srcPath, string dstPath, in ViewfinderSnapshot snap, int rotMode, out string detail)
    {
        nint srcBmp = 0;
        nint dstBmp = 0;
        nint graphics = 0;
        detail = string.Empty;

        try
        {
            int st = GdipCreateBitmapFromFile(srcPath, out srcBmp);
            if (st != 0 || srcBmp == 0)
            {
                detail = $"GDI+ load failed (code {st})";
                return false;
            }

            if (GdipGetImageWidth(srcBmp, out uint uW) != 0 ||
                GdipGetImageHeight(srcBmp, out uint uH) != 0 ||
                uW < 64 || uH < 64)
            {
                detail = "Invalid screenshot dimensions";
                return false;
            }

            // If user shot in Vertical GPose (±90° camera roll) and the saved raw screenshot is still
            // landscape (w > h), losslessly rotate upright BEFORE stamping the portrait viewfinder!
            if (uW > uH && rotMode != 0)
            {
                GdipImageRotateFlip(srcBmp, rotMode == 1 ? Rotate90FlipNone : Rotate270FlipNone);
                if (GdipGetImageWidth(srcBmp, out uW) != 0 ||
                    GdipGetImageHeight(srcBmp, out uH) != 0 ||
                    uW < 64 || uH < 64)
                {
                    detail = "Invalid rotated screenshot dimensions";
                    return false;
                }
            }

            int w = (int)uW;
            int h = (int)uH;

            st = GdipCreateBitmapFromScan0(w, h, 0, PixelFormat32bppArgb, 0, out dstBmp);
            if (st != 0 || dstBmp == 0)
            {
                detail = $"GDI+ canvas alloc failed (code {st})";
                return false;
            }

            st = GdipGetImageGraphicsContext(dstBmp, out graphics);
            if (st != 0 || graphics == 0)
            {
                detail = $"GDI+ graphics init failed (code {st})";
                return false;
            }

            GdipDrawImageRectI(graphics, srcBmp, 0, 0, w, h);
            GdipSetSmoothingMode(graphics, SmoothingModeAntiAlias);
            GdipSetTextRenderingHint(graphics, TextRenderingHintAntiAlias);

            if (!snap.StickersAboveViewfinder && snap.StickerLayers is { Count: > 0 })
                DrawStickerLayersGdi(graphics, w, h, snap.StickerLayers);

            if (snap.RenderViewfinder)
            {
                using var canvas = new GdiViewfinderCanvas(graphics, w, h, snap.Style, snap.LiveAvatarCropZoom, snap.LiveAvatarCropOffsetX, snap.LiveAvatarCropOffsetY);
                ViewfinderRenderer.Render(canvas, snap);
            }

            if (snap.StickersAboveViewfinder && snap.StickerLayers is { Count: > 0 })
                DrawStickerLayersGdi(graphics, w, h, snap.StickerLayers);

            GdipDeleteGraphics(graphics);
            graphics = 0;
            GdipDisposeImage(srcBmp);
            srcBmp = 0;

            Guid pngClsid = PngEncoderClsid;
            st = GdipSaveImageToFile(dstBmp, dstPath, ref pngClsid, 0);
            if (st != 0)
            {
                detail = $"GDI+ PNG save failed (code {st})";
                return false;
            }

            detail = $"{w}x{h} PNG";
            return true;
        }
        finally
        {
            if (graphics != 0) GdipDeleteGraphics(graphics);
            if (dstBmp != 0) GdipDisposeImage(dstBmp);
            if (srcBmp != 0) GdipDisposeImage(srcBmp);
        }
    }

    private static unsafe void DrawStickerLayersGdi(nint graphics, int frameW, int frameH, IReadOnlyList<StickerRenderLayer> layers)
    {
        GdipSetInterpolationMode(graphics, 7); // HighQualityBicubic
        float* cm = stackalloc float[25];
        for (int i = 0; i < 25; i++) cm[i] = 0f;
        cm[0] = 1f; cm[6] = 1f; cm[12] = 1f; cm[24] = 1f;

        for (int idx = 0; idx < layers.Count; idx++)
        {
            var layer = layers[idx];
            if (string.IsNullOrEmpty(layer.FullPath) || !File.Exists(layer.FullPath))
                continue;

            nint ovBmp = 0;
            nint imgAttr = 0;
            bool transformed = false;
            try
            {
                if (GdipCreateBitmapFromFile(layer.FullPath, out ovBmp) != 0 || ovBmp == 0)
                    continue;
                if (GdipGetImageWidth(ovBmp, out uint ow) != 0 || GdipGetImageHeight(ovBmp, out uint oh) != 0 || ow == 0 || oh == 0)
                    continue;

                float aspect = (float)ow / oh;
                float dstH = frameH * Math.Clamp(layer.Scale, 0.04f, 2.0f);
                float dstW = dstH * aspect;
                float cx = frameW * Math.Clamp(layer.PosX, 0f, 1f);
                float cy = frameH * Math.Clamp(layer.PosY, 0f, 1f);
                int dw = Math.Max(1, (int)MathF.Round(dstW));
                int dh = Math.Max(1, (int)MathF.Round(dstH));

                float alpha = Math.Clamp(layer.Opacity, 0.05f, 1.0f);
                if (alpha < 0.995f && GdipCreateImageAttributes(out imgAttr) == 0 && imgAttr != 0)
                {
                    cm[18] = alpha;
                    GdipSetImageAttributesColorMatrix(imgAttr, 1 /* Bitmap */, true, cm, null, 0);
                }

                if (MathF.Abs(layer.RotationDeg) >= 0.05f)
                {
                    GdipTranslateWorldTransform(graphics, cx, cy, 0 /* MatrixOrderPrepend */);
                    GdipRotateWorldTransform(graphics, layer.RotationDeg, 0 /* MatrixOrderPrepend */);
                    transformed = true;
                    GdipDrawImageRectRectI(
                        graphics, ovBmp,
                        -(dw / 2), -(dh / 2), dw, dh,
                        0, 0, (int)ow, (int)oh,
                        2 /* UnitPixel */, imgAttr, 0, 0);
                }
                else
                {
                    int x = (int)MathF.Round(cx - dstW * 0.5f);
                    int y = (int)MathF.Round(cy - dstH * 0.5f);
                    GdipDrawImageRectRectI(
                        graphics, ovBmp,
                        x, y, dw, dh,
                        0, 0, (int)ow, (int)oh,
                        2 /* UnitPixel */, imgAttr, 0, 0);
                }
            }
            catch { }
            finally
            {
                if (transformed) GdipResetWorldTransform(graphics);
                if (imgAttr != 0) GdipDisposeImageAttributes(imgAttr);
                if (ovBmp != 0) GdipDisposeImage(ovBmp);
            }
        }
    }

    private sealed class GdiViewfinderCanvas : IViewfinderCanvas, IDisposable
    {
        private readonly nint _g;
        private readonly nint _monoFamily;
        private readonly nint _sansFamily;
        private readonly float _avatarCropZoom;
        private readonly float _avatarCropOffsetX;
        private readonly float _avatarCropOffsetY;
        private bool _disposed;

        public float Width { get; }
        public float Height { get; }

        public GdiViewfinderCanvas(nint graphics, float width, float height, int style = 0, float avatarCropZoom = 1.0f, float avatarCropOffsetX = 0.0f, float avatarCropOffsetY = 0.0f)
        {
            _g = graphics;
            Width = width;
            Height = height;
            _avatarCropZoom = avatarCropZoom;
            _avatarCropOffsetX = avatarCropOffsetX;
            _avatarCropOffsetY = avatarCropOffsetY;

            // Per-camera native Windows font pairing (with safe fallbacks)
            (string monoPrimary, string monoFallback, string sansPrimary, string sansFallback) = style switch
            {
                1 => ("Bahnschrift", "Consolas",    "Bahnschrift", "Segoe UI"),    // Rangefinder (Leica M DIN)
                2 => ("Consolas",    "Consolas",    "Bahnschrift", "Segoe UI"),    // Cinema (ARRI / RED OSD)
                3 => ("Lucida Console", "Courier New", "Courier New", "Consolas"), // Retro Analog 35mm / Camcorder
                4 => ("Segoe UI",    "Segoe UI",    "Segoe UI",    "Segoe UI"),    // iPhone (iOS SF-Pro feel)
                5 => ("Consolas",    "Consolas",    "Segoe UI",    "Segoe UI"),    // Android Pro
                >= 6 and <= 11 => ("Segoe UI", "Segoe UI", "Segoe UI", "Segoe UI"), // Instagram, TikTok, YouTube, Twitch Live & Reels/FYP
                _ => ("Consolas",    "Consolas",    "Segoe UI",    "Segoe UI"),    // Modern Mirrorless
            };

            _monoFamily = CreateFontFamilyWithFallback(monoPrimary, monoFallback, isMono: true);
            _sansFamily = CreateFontFamilyWithFallback(sansPrimary, sansFallback, isMono: false);
        }

        private static nint CreateFontFamilyWithFallback(string primary, string fallback, bool isMono)
        {
            if (GdipCreateFontFamilyFromName(primary, 0, out nint fam) == 0 && fam != 0)
                return fam;
            if (!string.Equals(primary, fallback, StringComparison.OrdinalIgnoreCase) &&
                GdipCreateFontFamilyFromName(fallback, 0, out fam) == 0 && fam != 0)
                return fam;
            if (isMono) GdipGetGenericFontFamilyMonospace(out fam);
            else GdipGetGenericFontFamilySansSerif(out fam);
            return fam;
        }

        public void DrawLine(float x1, float y1, float x2, float y2, uint argb, float thickness)
        {
            if (GdipCreatePen1(argb, MathF.Max(0.75f, thickness), UnitPixel, out nint pen) == 0 && pen != 0)
            {
                GdipDrawLine(_g, pen, x1, y1, x2, y2);
                GdipDeletePen(pen);
            }
        }

        public void DrawRect(float x, float y, float w, float h, uint argb, float thickness, float radius = 0f)
        {
            if (w <= 0f || h <= 0f) return;
            if (GdipCreatePen1(argb, MathF.Max(0.75f, thickness), UnitPixel, out nint pen) != 0 || pen == 0)
                return;

            try
            {
                if (radius > 0.5f)
                {
                    nint path = CreateRoundedRectPath(x, y, w, h, radius);
                    if (path != 0)
                    {
                        GdipDrawPath(_g, pen, path);
                        GdipDeletePath(path);
                        return;
                    }
                }
                GdipDrawRectangle(_g, pen, x, y, w, h);
            }
            finally
            {
                GdipDeletePen(pen);
            }
        }

        public void FillRect(float x, float y, float w, float h, uint argb, float radius = 0f)
        {
            if (w <= 0f || h <= 0f) return;
            if (GdipCreateSolidFill(argb, out nint brush) != 0 || brush == 0)
                return;

            try
            {
                if (radius > 0.5f)
                {
                    nint path = CreateRoundedRectPath(x, y, w, h, radius);
                    if (path != 0)
                    {
                        GdipFillPath(_g, brush, path);
                        GdipDeletePath(path);
                        return;
                    }
                }
                GdipFillRectangle(_g, brush, x, y, w, h);
            }
            finally
            {
                GdipDeleteBrush(brush);
            }
        }

        public void DrawCircle(float cx, float cy, float r, uint argb, float thickness)
        {
            if (r <= 0.25f) return;
            if (GdipCreatePen1(argb, MathF.Max(0.75f, thickness), UnitPixel, out nint pen) == 0 && pen != 0)
            {
                GdipDrawEllipse(_g, pen, cx - r, cy - r, r * 2f, r * 2f);
                GdipDeletePen(pen);
            }
        }

        public void FillCircle(float cx, float cy, float r, uint argb)
        {
            if (r <= 0.25f) return;
            if (GdipCreateSolidFill(argb, out nint brush) == 0 && brush != 0)
            {
                GdipFillEllipse(_g, brush, cx - r, cy - r, r * 2f, r * 2f);
                GdipDeleteBrush(brush);
            }
        }

        public unsafe void FillTriangle(float x1, float y1, float x2, float y2, float x3, float y3, uint argb)
        {
            if (GdipCreateSolidFill(argb, out nint brush) == 0 && brush != 0)
            {
                float* pts = stackalloc float[6];
                pts[0] = x1; pts[1] = y1;
                pts[2] = x2; pts[3] = y2;
                pts[4] = x3; pts[5] = y3;
                GdipFillPolygon(_g, brush, pts, 3, FillModeAlternate);
                GdipDeleteBrush(brush);
            }
        }

        public void DrawText(string text, float x, float y, float fontSize, uint argb, bool bold = false, int alignH = 0, int alignV = 0, bool monospace = true)
        {
            if (string.IsNullOrEmpty(text))
                return;

            nint fam = monospace ? _monoFamily : _sansFamily;
            if (fam == 0)
                return;

            float clampedSize = MathF.Max(8f, fontSize);
            int style = bold ? FontStyleBold : FontStyleRegular;
            if (GdipCreateFont(fam, clampedSize, style, UnitPixel, out nint font) != 0 || font == 0)
                return;

            nint brush = 0;
            nint fmt = 0;
            try
            {
                if (GdipCreateSolidFill(argb, out brush) != 0 || brush == 0)
                    return;

                if (GdipCreateStringFormat(0, 0, out fmt) != 0 || fmt == 0)
                    return;

                GdipSetStringFormatAlign(fmt, Math.Clamp(alignH, 0, 2));
                GdipSetStringFormatLineAlign(fmt, Math.Clamp(alignV, 0, 2));

                float boxW = MathF.Max(Width, 2400f);
                float boxH = clampedSize * 2.2f;
                float rx = alignH == 1 ? x - boxW * 0.5f : (alignH == 2 ? x - boxW : x);
                float ry = alignV == 1 ? y - boxH * 0.5f : (alignV == 2 ? y - boxH : y);

                var rect = new RectF { X = rx, Y = ry, Width = boxW, Height = boxH };
                GdipDrawString(_g, text, text.Length, font, ref rect, fmt, brush);
            }
            finally
            {
                if (fmt != 0) GdipDeleteStringFormat(fmt);
                if (brush != 0) GdipDeleteBrush(brush);
                GdipDeleteFont(font);
            }
        }

        public unsafe bool DrawCircleImage(string imagePath, float cx, float cy, float radius, float alpha)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || radius <= 1f || alpha <= 0.01f || !File.Exists(imagePath))
                return false;

            nint bmp = 0;
            nint path = 0;
            nint imgAttr = 0;
            bool clipped = false;
            try
            {
                if (GdipCreateBitmapFromFile(imagePath, out bmp) != 0 || bmp == 0)
                    return false;

                GdipGetImageWidth(bmp, out uint bw);
                GdipGetImageHeight(bmp, out uint bh);
                if (bw == 0 || bh == 0)
                    return false;

                if (GdipCreatePath(FillModeAlternate, out path) != 0 || path == 0)
                    return false;

                GdipAddPathEllipse(path, cx - radius, cy - radius, radius * 2f, radius * 2f);
                if (GdipSetClipPath(_g, path, 0 /* CombineModeReplace */) != 0)
                    return false;
                clipped = true;

                // Clamped aspect-preserving circular crop matching live ImGui preview & Crop Modal 1:1
                ViewfinderRenderer.ComputeAvatarCropUvRect(
                    bw, bh, _avatarCropZoom, _avatarCropOffsetX, _avatarCropOffsetY,
                    out float u0, out float v0, out float u1, out float v1, out _, out _);
                int sx = Math.Clamp((int)MathF.Floor(u0 * bw), 0, Math.Max(0, (int)bw - 1));
                int sy = Math.Clamp((int)MathF.Floor(v0 * bh), 0, Math.Max(0, (int)bh - 1));
                int sw = Math.Clamp((int)MathF.Round((u1 - u0) * bw), 1, (int)bw - sx);
                int sh = Math.Clamp((int)MathF.Round((v1 - v0) * bh), 1, (int)bh - sy);

                int dx = (int)MathF.Round(cx - radius);
                int dy = (int)MathF.Round(cy - radius);
                int dSize = Math.Max(2, (int)MathF.Round(radius * 2f));

                if (alpha < 0.999f && GdipCreateImageAttributes(out imgAttr) == 0 && imgAttr != 0)
                {
                    float* cm = stackalloc float[25];
                    cm[0] = 1f; cm[6] = 1f; cm[12] = 1f; cm[18] = Math.Clamp(alpha, 0f, 1f); cm[24] = 1f;
                    GdipSetImageAttributesColorMatrix(imgAttr, 1 /* Bitmap */, true, cm, null, 0);
                }

                GdipDrawImageRectRectI(_g, bmp, dx, dy, dSize, dSize, sx, sy, sw, sh, UnitPixel, imgAttr, 0, 0);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (clipped) GdipResetClip(_g);
                if (imgAttr != 0) GdipDisposeImageAttributes(imgAttr);
                if (path != 0) GdipDeletePath(path);
                if (bmp != 0) GdipDisposeImage(bmp);
            }
        }

        private static nint CreateRoundedRectPath(float x, float y, float w, float h, float r)
        {
            float rad = MathF.Min(r, MathF.Min(w, h) * 0.5f);
            float d = rad * 2f;
            if (GdipCreatePath(FillModeAlternate, out nint path) != 0 || path == 0)
                return 0;

            GdipAddPathArc(path, x, y, d, d, 180f, 90f);
            GdipAddPathArc(path, x + w - d, y, d, d, 270f, 90f);
            GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0f, 90f);
            GdipAddPathArc(path, x, y + h - d, d, d, 90f, 90f);
            GdipClosePathFigure(path);
            return path;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_monoFamily != 0) GdipDeleteFontFamily(_monoFamily);
            if (_sansFamily != 0) GdipDeleteFontFamily(_sansFamily);
        }
    }

    private static string ResolveSavePath(string rawPath, string baseDir)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return baseDir;
        if (Path.IsPathRooted(rawPath))
            return rawPath;
        return Path.GetFullPath(Path.Combine(baseDir, rawPath));
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _armed = false;

        lock (_watcherLock)
        {
            if (_watcher != null)
            {
                try
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnFileEvent;
                    _watcher.Renamed -= OnFileRenamed;
                    _watcher.Dispose();
                }
                catch { }
                _watcher = null;
            }
        }

        int acquired = 0;
        long deadline = Environment.TickCount64 + 1500;
        for (int i = 0; i < MaxWorkers; i++)
        {
            int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
            try
            {
                if (_workerGate.Wait(remaining))
                    acquired++;
                else
                    break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }

        if (acquired == MaxWorkers)
        {
            if (_gdipToken != 0)
            {
                try { GdiplusShutdown(_gdipToken); } catch { }
                _gdipToken = 0;
                _gdipReady = false;
            }
            try { _workerGate.Dispose(); } catch { }
        }
    }
}
