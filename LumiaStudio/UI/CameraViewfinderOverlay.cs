using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace LumiaStudio.UI;

/// <summary>
/// Live Camera Viewfinder Overlay + Lossless Screenshot Stamper controller.
/// Supports 6 authentic photographic & smartphone styles:
///   Mirrorless, Rangefinder, Cinema, Retro 35mm, iPhone Camera, and Android Pro Camera.
/// </summary>
public sealed class CameraViewfinderOverlay : IDisposable
{
    private const int VkShift   = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu    = 0x12;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly ScreenshotViewfinderStamper _stamper;
    private readonly string _avatarDir;
    private readonly ITextureProvider _textureProvider;
    private readonly List<string> _avatarFiles = [];
    private readonly Dictionary<string, ISharedImmediateTexture> _avatarTexCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _sessionStartMs = Environment.TickCount64;
    private long _hiddenUntilMs;

    // Interactive Discord/Instagram-style Profile Picture Cropper modal state
    private bool _openAvatarCropModal;
    private float _cropDraftZoom = 1.0f;
    private float _cropDraftOffsetX = 0.0f;
    private float _cropDraftOffsetY = 0.0f;
    private Vector2 _cropDragPrevMouse;
    private bool _cropDragging;

    public CameraViewfinderOverlay(string reshadeBasePath, string configRoot, ITextureProvider textureProvider)
    {
        _stamper = new ScreenshotViewfinderStamper(reshadeBasePath);
        _avatarDir = Path.Combine(configRoot, "LiveAvatars");
        _textureProvider = textureProvider;
        try { Directory.CreateDirectory(_avatarDir); } catch { }
        RefreshAvatarList();
    }

    public void RefreshAvatarList()
    {
        _avatarFiles.Clear();
        _avatarTexCache.Clear();
        if (!Directory.Exists(_avatarDir))
            return;
        try
        {
            foreach (string file in Directory.EnumerateFiles(_avatarDir)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f);
                    return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                _avatarFiles.Add(Path.GetFileName(file));
            }
        }
        catch { }
    }

    private string ResolveAvatarFullPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return string.Empty;
        string trimmed = fileName.Trim();
        if (Path.IsPathRooted(trimmed) && File.Exists(trimmed))
            return trimmed;
        return SafeShellHelper.TryResolveContainedPath(_avatarDir, trimmed, out string fullPath) && File.Exists(fullPath)
            ? fullPath
            : string.Empty;
    }

    private ISharedImmediateTexture? GetOrLoadAvatarTexture(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return null;
        if (_avatarTexCache.TryGetValue(fullPath, out var cached))
            return cached;
        try
        {
            var tex = _textureProvider.GetFromFile(fullPath);
            _avatarTexCache[fullPath] = tex;
            return tex;
        }
        catch
        {
            return null;
        }
    }

    public bool IsStamperWatching => _stamper.IsWatching;
    public int StampedCount => _stamper.ProcessedCount;
    public string LastStampStatus => _stamper.LastStatus;

    public void RefreshScreenshotDir(string reshadeBasePath)
        => _stamper.DetectScreenshotDir(reshadeBasePath);

    public int ResolveEffectiveRotationMode(
        StudioConfig cfg,
        SharedCameraTracker cam,
        VerticalPreviewerOverlay verticalPreviewer,
        bool inGpose)
    {
        if (cfg.VerticalPreviewEnabled && (!cfg.VerticalPreviewGposeOnly || inGpose))
            return verticalPreviewer.ResolveEffectiveRotationMode(cfg, cam);

        if (cam.HasCamera)
        {
            if (cam.CamRight.Y < -0.55f) return 1; // +90 CW upright
            if (cam.CamRight.Y >  0.55f) return 2; // -90 CCW upright
        }
        return 0;
    }

    public ViewfinderSnapshot BuildSnapshot(
        StudioConfig cfg,
        SharedCameraTracker cam,
        ColorState colorState,
        float effectiveFocalMm,
        Vector2 effectiveFocusUv,
        int rotMode = 0,
        bool renderViewfinder = true,
        IReadOnlyList<StickerRenderLayer>? stickerLayers = null)
    {
        var look = colorState.ActiveLook;
        var opt = look.Optics;

        string cameraLabel = !string.IsNullOrWhiteSpace(cfg.ViewfinderCustomCameraLabel)
            ? cfg.ViewfinderCustomCameraLabel.Trim()
            : BuildDefaultCameraLabel(look.Camera, cfg.ViewfinderStyle, cam);

        string brandLabel = string.IsNullOrWhiteSpace(look.Camera.Brand) ? "LUMIA" : look.Camera.Brand.ToUpperInvariant();

        string sensorShort = opt.SensorWidth switch
        {
            >= 48.0f => "MF",
            >= 31.0f => "FF",
            >= 20.0f => "APS-C",
            _ => "M4/3",
        };

        string focusModeLabel = opt.FocusMode switch
        {
            0 => "AF-C",
            1 => "AF-S",
            _ => "MF",
        };

        float focusMeters = (opt.FocusMode == 0 && cam.HasTargetTrack)
            ? Math.Clamp(cam.TrackedDistanceMeters, 0.2f, 200f)
            : Math.Clamp(opt.ManualFocusMeters, 0.2f, 200f);

        int kelvin = Math.Clamp((int)MathF.Round(5500f + look.Temperature * 2200f), 2500, 9900);

        float pitchDeg = cam.HasCamera
            ? MathF.Asin(Math.Clamp(cam.CamForward.Y, -1f, 1f)) * (180f / MathF.PI)
            : 0f;

        float rawRoll = cam.HasCamera ? cam.RollDeg : 0f;
        float displayRoll = rawRoll;
        if (MathF.Abs(rawRoll - 90f) < 35f)
            displayRoll = rawRoll - 90f;
        else if (MathF.Abs(rawRoll + 90f) < 35f)
            displayRoll = rawRoll + 90f;

        var now = DateTime.Now;
        string dateText = $"'{now.ToString("yy MM dd", CultureInfo.InvariantCulture)}";

        long elapsedMs = Math.Max(0, Environment.TickCount64 - _sessionStartMs);
        int totalSec = (int)(elapsedMs / 1000);
        int hh = (totalSec / 3600) % 24;
        int mm = (totalSec / 60) % 60;
        int ss = totalSec % 60;
        int ff = (int)((elapsedMs % 1000) * 24 / 1000);
        string tc = $"{hh:00}:{mm:00}:{ss:00}:{ff:00}";

        // Transform 3D Eye-AF screen UV when camera is rolled ±90° so the focus box locks onto the subject's face!
        float focusU = effectiveFocusUv.X;
        float focusV = effectiveFocusUv.Y;
        if (rotMode == 1)
        {
            // +90° CW upright: (u, v) -> (1 - v, u)
            float tmpU = 1f - focusV;
            focusV = focusU;
            focusU = tmpU;
        }
        else if (rotMode == 2)
        {
            // -90° CCW upright: (u, v) -> (v, 1 - u)
            float tmpU = focusV;
            focusV = 1f - focusU;
            focusU = tmpU;
        }

        return new ViewfinderSnapshot(
            Style: Math.Clamp(cfg.ViewfinderStyle, 0, ViewfinderRenderer.StyleNames.Length - 1),
            Opacity: Math.Clamp(cfg.ViewfinderOpacity, 0.15f, 1.0f),
            Scale: Math.Clamp(cfg.ViewfinderScale, 0.65f, 1.50f),
            ShowGrid: cfg.ViewfinderShowGrid,
            ShowFocusBox: false,
            ShowHorizon: cfg.ViewfinderShowHorizon,
            ShowTelemetry: cfg.ViewfinderShowTelemetry,
            ShowDateStamp: cfg.ViewfinderShowDateStamp,
            CinemaMatte: cfg.ViewfinderCinemaMatte,
            CameraLabel: cameraLabel,
            BrandLabel: brandLabel,
            FocalLengthMm: Math.Clamp(effectiveFocalMm, 12f, 250f),
            FNumber: Math.Clamp(opt.FNumber, 0.9f, 22f),
            FocusMeters: focusMeters,
            FocusModeLabel: focusModeLabel,
            ExposureEv: Math.Clamp(look.Exposure, -3f, 3f),
            Kelvin: kelvin,
            SensorFormat: sensorShort,
            HasEyeAfTrack: cam.HasTargetTrack && opt.FocusMode == 0,
            HasTrueEyeLock: cam.HasTargetTrack && cam.TrackedUsingEyeBone && opt.FocusMode == 0,
            FocusUvX: Math.Clamp(focusU, 0.05f, 0.95f),
            FocusUvY: Math.Clamp(focusV, 0.05f, 0.95f),
            RollDeg: displayRoll,
            PitchDeg: pitchDeg,
            DateText: dateText,
            TimecodeText: tc,
            RenderViewfinder: renderViewfinder,
            StickersAboveViewfinder: cfg.StickersAboveViewfinder,
            StickerLayers: stickerLayers,
            CaptureMode: Math.Clamp(cfg.ViewfinderMode, 0, ViewfinderRenderer.CaptureModeNames.Length - 1),
            LiveViewers: string.IsNullOrWhiteSpace(cfg.ViewfinderLiveViewers) ? "1.4K" : cfg.ViewfinderLiveViewers.Trim(),
            LiveLikes: string.IsNullOrWhiteSpace(cfg.ViewfinderLiveLikes) ? "12.4K" : cfg.ViewfinderLiveLikes.Trim(),
            LiveAvatarFullPath: ResolveAvatarFullPath(cfg.ViewfinderLiveAvatarFile),
            LiveMaxComments: Math.Clamp(cfg.ViewfinderLiveMaxComments, 0, 10),
            LiveComments: (cfg.ViewfinderLiveComments ?? []).Take(10).Select(c => c.Clone()).ToList(),
            SocialCaption: string.IsNullOrWhiteSpace(cfg.ViewfinderSocialCaption) ? "Golden hour vibes in Eorzea #ffxiv #gpose" : cfg.ViewfinderSocialCaption.Trim(),
            SocialAudio: string.IsNullOrWhiteSpace(cfg.ViewfinderSocialAudio) ? $"Original Audio · {cameraLabel}" : cfg.ViewfinderSocialAudio.Trim(),
            SocialComments: string.IsNullOrWhiteSpace(cfg.ViewfinderSocialComments) ? "1,747" : cfg.ViewfinderSocialComments.Trim(),
            SocialBookmarks: string.IsNullOrWhiteSpace(cfg.ViewfinderSocialBookmarks) ? "90.1K" : cfg.ViewfinderSocialBookmarks.Trim(),
            SocialShares: string.IsNullOrWhiteSpace(cfg.ViewfinderSocialShares) ? "85.8K" : cfg.ViewfinderSocialShares.Trim(),
            LiveAvatarCropZoom: float.IsFinite(cfg.ViewfinderLiveAvatarCropZoom) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropZoom, 1.0f, 4.0f) : 1.0f,
            LiveAvatarCropOffsetX: float.IsFinite(cfg.ViewfinderLiveAvatarCropOffsetX) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropOffsetX, -0.5f, 0.5f) : 0.0f,
            LiveAvatarCropOffsetY: float.IsFinite(cfg.ViewfinderLiveAvatarCropOffsetY) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropOffsetY, -0.5f, 0.5f) : 0.0f);
    }

    public void OnAutoCroppedScreenshot(string croppedPath)
        => _stamper.QueueExternalFile(croppedPath, alreadyRotated: true);

    public void SyncStamper(
        StudioConfig cfg,
        SharedCameraTracker cam,
        ColorState colorState,
        VerticalPreviewerOverlay verticalPreviewer,
        StickerOverlay stickers,
        bool inGpose,
        float effectiveFocalMm,
        Vector2 effectiveFocusUv)
    {
        bool vfActive = cfg.ViewfinderEnabled && (!cfg.ViewfinderGposeOnly || inGpose);
        var activeLayers = stickers.BuildRenderLayers(cfg, inGpose);
        bool stkStampActive = activeLayers.Count > 0 && cfg.StickersStampToScreenshot;
        bool vfStampActive = vfActive && cfg.ViewfinderStampToScreenshot;
        bool shouldWatch = vfStampActive || stkStampActive;

        int rotMode = ResolveEffectiveRotationMode(cfg, cam, verticalPreviewer, inGpose);
        var snap = BuildSnapshot(
            cfg, cam, colorState, effectiveFocalMm, effectiveFocusUv, rotMode,
            renderViewfinder: vfStampActive,
            stickerLayers: stkStampActive ? activeLayers : null);
        string watchDir = _stamper.ResolveEffectiveWatchDir(cfg);

        // When Vertical Auto-Crop is watching the same folder, let Auto-Crop rotate+crop first
        // and chain the finished image into the Viewfinder Stamper (zero FileSystemWatcher race!).
        bool chainedWithAutoCrop = shouldWatch
            && verticalPreviewer.IsAutoCropWatching
            && !string.IsNullOrWhiteSpace(watchDir)
            && string.Equals(watchDir.TrimEnd('\\', '/'), verticalPreviewer.AutoCropWatchDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        _stamper.SyncState(shouldWatch, watchDir, cfg.ViewfinderStampOverwrite, rotMode, snap, suppressOwnWatcher: chainedWithAutoCrop);
    }

    public void DrawLiveOverlay(
        StudioConfig cfg,
        SharedCameraTracker cam,
        ColorState colorState,
        VerticalPreviewerOverlay verticalPreviewer,
        StickerOverlay stickers,
        bool inGpose,
        float effectiveFocalMm,
        Vector2 effectiveFocusUv)
    {
        bool vfActive = cfg.ViewfinderEnabled && (!cfg.ViewfinderGposeOnly || inGpose);
        var activeLayers = stickers.BuildRenderLayers(cfg, inGpose);
        bool stkActive = activeLayers.Count > 0;
        if (!vfActive && !stkActive)
            return;

        long nowMs = Environment.TickCount64;
        if (cfg.ViewfinderAutoHideLiveOnScreenshot)
        {
            verticalPreviewer.GetActiveHotkey(cfg, out int vk, out bool reqCtrl, out bool reqShift, out bool reqAlt);
            if (vk > 0 && IsKeyComboTriggered(vk, reqCtrl, reqShift, reqAlt))
            {
                int dur = Math.Clamp(cfg.VerticalPreviewHideDurationMs, 250, 3000);
                _hiddenUntilMs = nowMs + dur;
            }
        }
        if (nowMs < _hiddenUntilMs)
            return;

        var vp = ImGui.GetMainViewport();
        Vector2 vpPos = vp.Pos;
        Vector2 vpSize = vp.Size;
        if (vpSize.X < 120f || vpSize.Y < 120f)
            return;

        bool vertActive = cfg.VerticalPreviewEnabled && (!cfg.VerticalPreviewGposeOnly || inGpose);
        int rotMode = ResolveEffectiveRotationMode(cfg, cam, verticalPreviewer, inGpose);

        Vector2 drawPos = vpPos;
        Vector2 drawSize = vpSize;
        int liveUvRotMode = 0;

        if (vertActive)
        {
            float targetAspect = verticalPreviewer.ComputeShaderTargetAspect(cfg, rotMode);
            if (targetAspect <= 0.05f)
                targetAspect = vpSize.Y / MathF.Max(1f, vpSize.X);

            float screenAspect = vpSize.X / MathF.Max(1f, vpSize.Y);
            float previewScale = rotMode != 0 ? Math.Clamp(cfg.VerticalPreviewScale, 0.45f, 1.0f) : 1.0f;

            float frameW, frameH;
            if (targetAspect < screenAspect)
            {
                frameH = vpSize.Y * previewScale;
                frameW = MathF.Min(vpSize.X * previewScale, frameH * targetAspect);
            }
            else
            {
                frameW = vpSize.X * previewScale;
                frameH = MathF.Min(vpSize.Y * previewScale, frameW / MathF.Max(targetAspect, 0.1f));
            }

            float freeX = MathF.Max(0f, vpSize.X - frameW);
            float freeY = MathF.Max(0f, vpSize.Y - frameH);
            float offsetNorm = rotMode == 0 ? Math.Clamp(cfg.VerticalPreviewOffsetX, -1f, 1f) : 0f;

            drawPos = new Vector2(
                MathF.Round(vpPos.X + freeX * (0.5f + 0.5f * offsetNorm)),
                MathF.Round(vpPos.Y + freeY * 0.5f));
            drawSize = new Vector2(MathF.Round(frameW), MathF.Round(frameH));
            liveUvRotMode = rotMode;
        }

        var dl = ImGui.GetBackgroundDrawList();

        if (stkActive && !cfg.StickersAboveViewfinder)
            stickers.DrawLayersLive(dl, drawPos, drawSize, activeLayers);

        if (vfActive)
        {
            var snap = BuildSnapshot(cfg, cam, colorState, effectiveFocalMm, effectiveFocusUv, liveUvRotMode);
            var canvas = new ImGuiViewfinderCanvas(dl, drawPos, drawSize, GetOrLoadAvatarTexture, snap.LiveAvatarCropZoom, snap.LiveAvatarCropOffsetX, snap.LiveAvatarCropOffsetY);
            ViewfinderRenderer.Render(canvas, snap);
        }

        if (stkActive && cfg.StickersAboveViewfinder)
            stickers.DrawLayersLive(dl, drawPos, drawSize, activeLayers);
    }

    public void DrawControls(
        StudioConfig cfg,
        Action saveConfig,
        bool inGpose,
        string reshadeBasePath,
        bool compactPopup = false)
    {
        float ctrlW = compactPopup ? 235f : 270f;

        bool enabled = cfg.ViewfinderEnabled;
        if (ImGui.Checkbox("Enable Overlay", ref enabled))
        {
            cfg.ViewfinderEnabled = enabled;
            saveConfig();
        }
        ImGui.SameLine(0, 14);
        bool gposeOnly = cfg.ViewfinderGposeOnly;
        if (ImGui.Checkbox("GPose Only##vf_gpose", ref gposeOnly))
        {
            cfg.ViewfinderGposeOnly = gposeOnly;
            saveConfig();
        }

        if (cfg.ViewfinderEnabled && cfg.ViewfinderGposeOnly && !inGpose)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Waiting for GPose (/gpose) to display overlay.");
        }

        ImGui.Spacing();
        ImGui.SetNextItemWidth(ctrlW);
        int style = Math.Clamp(cfg.ViewfinderStyle, 0, ViewfinderRenderer.StyleNames.Length - 1);
        if (ImGui.Combo("Overlay Style##vf_style", ref style, ViewfinderRenderer.StyleNames, ViewfinderRenderer.StyleNames.Length))
        {
            cfg.ViewfinderStyle = style;
            saveConfig();
        }

        bool isSocialLive = style is >= 6 and <= 9;
        bool isSocialFeed = style is 10 or 11;
        if (isSocialLive)
        {
            ImGui.SetNextItemWidth(ctrlW);
            int pov = cfg.ViewfinderMode == 1 ? 1 : 0;
            if (ImGui.Combo("Broadcast PoV##vf_pov", ref pov, ViewfinderRenderer.SocialLivePovNames, ViewfinderRenderer.SocialLivePovNames.Length))
            {
                cfg.ViewfinderMode = pov;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Viewer: Subscribe / Follow / Heart / Gift audience screen.\nCreator (Host): Live timer, End/Power & streamer controls.");
        }
        else if (!isSocialFeed)
        {
            ImGui.SetNextItemWidth(ctrlW);
            int captureMode = Math.Clamp(cfg.ViewfinderMode, 0, ViewfinderRenderer.CaptureModeNames.Length - 1);
            if (ImGui.Combo("Capture Mode##vf_mode", ref captureMode, ViewfinderRenderer.CaptureModeNames, ViewfinderRenderer.CaptureModeNames.Length))
            {
                cfg.ViewfinderMode = captureMode;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Switch any Camera / iPhone / Android overlay between Photo, Video (REC), and Broadcast (LIVE) HUD modes.");
        }

        ImGui.SetNextItemWidth(ctrlW);
        float opacity = cfg.ViewfinderOpacity;
        if (ImGui.SliderFloat("Opacity##vf_op", ref opacity, 0.20f, 1.00f, "%.2f"))
        {
            cfg.ViewfinderOpacity = Math.Clamp(opacity, 0.20f, 1.00f);
            saveConfig();
        }

        ImGui.SetNextItemWidth(ctrlW);
        float scale = cfg.ViewfinderScale;
        if (ImGui.SliderFloat("HUD Scale##vf_sc", ref scale, 0.65f, 1.50f, "%.2fx"))
        {
            cfg.ViewfinderScale = Math.Clamp(scale, 0.65f, 1.50f);
            saveConfig();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Overlay Elements:");

        bool showGrid = cfg.ViewfinderShowGrid;
        if (ImGui.Checkbox("3x3 Grid##vf_grid", ref showGrid)) { cfg.ViewfinderShowGrid = showGrid; saveConfig(); }
        ImGui.SameLine(0, 14);
        bool showHorizon = cfg.ViewfinderShowHorizon;
        if (ImGui.Checkbox("Horizon Level##vf_hor", ref showHorizon)) { cfg.ViewfinderShowHorizon = showHorizon; saveConfig(); }
        ImGui.SameLine(0, 14);
        bool showTel = cfg.ViewfinderShowTelemetry;
        string telLabel = isSocialLive
            ? "Live Chat / HUD##vf_tel"
            : (isSocialFeed ? "Feed HUD & Caption##vf_tel" : "Camera HUD / Controls##vf_tel");
        if (ImGui.Checkbox(telLabel, ref showTel)) { cfg.ViewfinderShowTelemetry = showTel; saveConfig(); }

        bool showDate = cfg.ViewfinderShowDateStamp;
        if (ImGui.Checkbox("Retro Date Stamp##vf_date", ref showDate)) { cfg.ViewfinderShowDateStamp = showDate; saveConfig(); }
        if (cfg.ViewfinderStyle == 2)
        {
            ImGui.SameLine(0, 14);
            bool matte = cfg.ViewfinderCinemaMatte;
            if (ImGui.Checkbox("2.39:1 Matte##vf_matte", ref matte)) { cfg.ViewfinderCinemaMatte = matte; saveConfig(); }
        }

        ImGui.SetNextItemWidth(ctrlW);
        string customLabel = cfg.ViewfinderCustomCameraLabel ?? string.Empty;
        string camLabelTitle = isSocialLive
            ? "Host @Username##vf_cam"
            : (isSocialFeed ? "Creator @Username##vf_cam" : "Camera Model##vf_cam");
        string camLabelHint = (isSocialLive || isSocialFeed) ? "Auto from Character Name" : "Auto from Camera Profile";
        if (ImGui.InputTextWithHint(camLabelTitle, camLabelHint, ref customLabel, 48))
        {
            cfg.ViewfinderCustomCameraLabel = customLabel;
            saveConfig();
        }

        if (isSocialLive)
        {
            DrawSocialLiveEditor(cfg, saveConfig, ctrlW, style);
        }
        else if (isSocialFeed)
        {
            DrawSocialFeedEditor(cfg, saveConfig, ctrlW, style);
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.38f, 0.88f, 1.00f, 1f)), "Burn-In to Saved Screenshots (Lossless PNG)");

        bool stamp = cfg.ViewfinderStampToScreenshot;
        if (ImGui.Checkbox("Stamp Overlay into Saved Screenshots##vf_stamp", ref stamp))
        {
            cfg.ViewfinderStampToScreenshot = stamp;
            saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically detects new ReShade / GShade / FFXIV screenshots and burns\nthe exact active overlay at full native resolution (1080p / 4K / 8K).");

        if (cfg.ViewfinderStampToScreenshot)
        {
            bool overwrite = cfg.ViewfinderStampOverwrite;
            if (ImGui.Checkbox("Overwrite original screenshot (off = safe Viewfinder\\ subfolder)##vf_ovw", ref overwrite))
            {
                cfg.ViewfinderStampOverwrite = overwrite;
                saveConfig();
            }

            bool autoHide = cfg.ViewfinderAutoHideLiveOnScreenshot;
            if (ImGui.Checkbox("Auto-hide live preview on screenshot key (prevents double overlay)##vf_ah", ref autoHide))
            {
                cfg.ViewfinderAutoHideLiveOnScreenshot = autoHide;
                saveConfig();
            }

            ImGui.SetNextItemWidth(ctrlW);
            string dirOverride = cfg.ViewfinderScreenshotDir ?? string.Empty;
            if (ImGui.InputTextWithHint("Watch Folder##vf_dir", _stamper.DetectedScreenshotDir, ref dirOverride, 260))
            {
                cfg.ViewfinderScreenshotDir = dirOverride;
                saveConfig();
            }

            if (ImGui.SmallButton("Re-Detect Folder##vf_redet"))
                _stamper.DetectScreenshotDir(reshadeBasePath);

            string openDir = !string.IsNullOrWhiteSpace(_stamper.LastOutputDir)
                ? _stamper.LastOutputDir
                : _stamper.ResolveEffectiveWatchDir(cfg);
            if (!string.IsNullOrWhiteSpace(openDir) && Directory.Exists(openDir))
            {
                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Open Output Folder##vf_open"))
                    SafeShellHelper.TryOpenDirectory(openDir, createIfMissing: false, out _);
            }

            if (_stamper.IsWatching)
                ImGui.TextColored(StudioTheme.StatusGreen, $"● Watching: {_stamper.ActiveWatchDir}");
            else if (cfg.ViewfinderEnabled)
                ImGui.TextColored(StudioTheme.StatusAmber, $"○ Standby ({_stamper.DetectedSource})");

            if (!string.IsNullOrEmpty(_stamper.LastStatus))
            {
                var stCol = _stamper.LastStatusIsError
                    ? StudioTheme.StatusRed
                    : StudioTheme.StatusGreen;
                ImGui.TextColored(stCol, $"{_stamper.LastStatus} (Total: {_stamper.ProcessedCount})");
            }
        }
    }

    private void DrawSocialLiveEditor(StudioConfig cfg, Action saveConfig, float ctrlW, int style)
    {
        cfg.ViewfinderLiveComments ??= LiveChatEntry.CreateDefaults();
        bool isTikTok = (style == 7);

        ImGui.Spacing();
        Vector4 accentCol = style switch
        {
            7 => new Vector4(0.99f, 0.24f, 0.38f, 1f), // TikTok Pink-Red
            8 => new Vector4(1.00f, 0.20f, 0.26f, 1f), // YouTube Red
            9 => new Vector4(0.62f, 0.38f, 1.00f, 1f), // Twitch Purple
            _ => new Vector4(0.92f, 0.32f, 0.56f, 1f), // Instagram Magenta
        };
        if (!StudioTheme.GlassCollapsingHeader($"Live Broadcast Profile & Chat ({cfg.ViewfinderLiveComments.Count}/10)", accentCol, ImGuiTreeNodeFlags.DefaultOpen))
            return;

        ImGui.Indent(6f);

        // 1. Viewers & Likes
        float halfW = MathF.Max(80f, (ctrlW - 8f) * 0.5f);
        ImGui.SetNextItemWidth(isTikTok ? halfW : ctrlW);
        string viewers = cfg.ViewfinderLiveViewers ?? "1.4K";
        if (ImGui.InputTextWithHint(isTikTok ? "##vf_lv_v" : "Viewers##vf_lv_v", "1.4K", ref viewers, 16))
        {
            cfg.ViewfinderLiveViewers = viewers;
            saveConfig();
        }
        if (isTikTok)
        {
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Viewer count shown at top-right (e.g. 2.8K)");
            ImGui.SameLine(0, 8);
            ImGui.SetNextItemWidth(halfW);
            string likes = cfg.ViewfinderLiveLikes ?? "12.4K";
            if (ImGui.InputTextWithHint("Viewers / Likes##vf_lv_l", "12.4K", ref likes, 16))
            {
                cfg.ViewfinderLiveLikes = likes;
                saveConfig();
            }
        }

        // 2. Host Profile Avatar (PNG / JPG from LiveAvatars folder + Discord/IG-style Crop Modal)
        DrawAvatarPickerRow(cfg, saveConfig, ctrlW, "av");
        DrawAvatarCropModal(cfg, saveConfig);

        ImGui.Spacing();

        // 3. Visible Comments Slider (0..10) + Quick Actions
        ImGui.SetNextItemWidth(ctrlW);
        int maxVis = Math.Clamp(cfg.ViewfinderLiveMaxComments, 0, 10);
        if (ImGui.SliderInt("Visible Comments##vf_lc_max", ref maxVis, 0, 10, "%d lines"))
        {
            cfg.ViewfinderLiveMaxComments = Math.Clamp(maxVis, 0, 10);
            saveConfig();
        }

        bool canAdd = cfg.ViewfinderLiveComments.Count < 10;
        if (!canAdd) ImGui.BeginDisabled();
        if (ImGui.SmallButton("+ Add Comment##vf_lc_add"))
        {
            cfg.ViewfinderLiveComments.Add(new LiveChatEntry
            {
                Username = $"viewer_{cfg.ViewfinderLiveComments.Count + 1}",
                Message = "love this shot!",
            });
            if (cfg.ViewfinderLiveMaxComments < cfg.ViewfinderLiveComments.Count)
                cfg.ViewfinderLiveMaxComments = Math.Min(10, cfg.ViewfinderLiveComments.Count);
            saveConfig();
        }
        if (!canAdd) ImGui.EndDisabled();

        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton("Reset Defaults##vf_lc_rst"))
        {
            cfg.ViewfinderLiveComments = LiveChatEntry.CreateDefaults();
            cfg.ViewfinderLiveMaxComments = 6;
            saveConfig();
        }
        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton("Clear All##vf_lc_clr"))
        {
            cfg.ViewfinderLiveComments.Clear();
            saveConfig();
        }

        // 4. Opsi 1 — Compact 2-Column Editable Table ([Username] [Comment] [x])
        float tableH = MathF.Min(178f, MathF.Max(54f, cfg.ViewfinderLiveComments.Count * 26f + 10f));
        if (ImGui.BeginChild("##vf_lc_list", new Vector2(-1f, tableH), true))
        {
            float rowAvail = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
            float delW = 22f;
            float userW = Math.Clamp(rowAvail * 0.30f, 76f, 118f);
            float msgW = MathF.Max(80f, rowAvail - userW - delW - 12f);

            int removeIdx = -1;
            for (int i = 0; i < cfg.ViewfinderLiveComments.Count; i++)
            {
                var entry = cfg.ViewfinderLiveComments[i] ?? (cfg.ViewfinderLiveComments[i] = new LiveChatEntry());
                ImGui.PushID(i);

                string u = entry.Username ?? string.Empty;
                ImGui.SetNextItemWidth(userW);
                if (ImGui.InputTextWithHint("##u", "username", ref u, 24))
                {
                    entry.Username = u;
                    saveConfig();
                }

                ImGui.SameLine(0, 4);
                string m = entry.Message ?? string.Empty;
                ImGui.SetNextItemWidth(msgW);
                if (ImGui.InputTextWithHint("##m", "comment...", ref m, 72))
                {
                    entry.Message = m;
                    saveConfig();
                }

                ImGui.SameLine(0, 4);
                if (ImGui.Button("x##del", new Vector2(delW, 0f)))
                    removeIdx = i;

                ImGui.PopID();
            }

            if (removeIdx >= 0 && removeIdx < cfg.ViewfinderLiveComments.Count)
            {
                cfg.ViewfinderLiveComments.RemoveAt(removeIdx);
                saveConfig();
            }
        }
        ImGui.EndChild();

        ImGui.Unindent(6f);
    }

    private void DrawSocialFeedEditor(StudioConfig cfg, Action saveConfig, float ctrlW, int style)
    {
        bool isTikTok = (style == 11);
        ImGui.Spacing();
        Vector4 accentCol = isTikTok
            ? new Vector4(0.99f, 0.24f, 0.38f, 1f)  // TikTok Pink-Red
            : new Vector4(0.92f, 0.32f, 0.56f, 1f); // Instagram Magenta
        string hdr = isTikTok ? "TikTok FYP Post & Stats" : "Instagram Reels Post & Stats";
        if (!StudioTheme.GlassCollapsingHeader(hdr, accentCol, ImGuiTreeNodeFlags.DefaultOpen))
            return;

        ImGui.Indent(6f);

        // 1. Creator Profile Avatar (reuses LiveAvatars\ folder + Discord/IG-style Crop Modal)
        DrawAvatarPickerRow(cfg, saveConfig, ctrlW, "sf_av");
        DrawAvatarCropModal(cfg, saveConfig);

        ImGui.Spacing();

        // 2. Caption & Audio
        ImGui.SetNextItemWidth(ctrlW);
        string cap = cfg.ViewfinderSocialCaption ?? string.Empty;
        if (ImGui.InputTextWithHint("Caption##vf_sf_cap", "Golden hour vibes in Eorzea #ffxiv #gpose", ref cap, 160))
        {
            cfg.ViewfinderSocialCaption = cap;
            saveConfig();
        }

        ImGui.SetNextItemWidth(ctrlW);
        string aud = cfg.ViewfinderSocialAudio ?? string.Empty;
        if (ImGui.InputTextWithHint("Audio Title##vf_sf_aud", "Original Audio · Lumia Studio", ref aud, 80))
        {
            cfg.ViewfinderSocialAudio = aud;
            saveConfig();
        }

        // 3. Engagement Counters (2x2 compact grid)
        float halfW = MathF.Max(78f, (ctrlW - 8f) * 0.5f);

        ImGui.SetNextItemWidth(halfW);
        string likes = cfg.ViewfinderLiveLikes ?? "12.4K";
        if (ImGui.InputTextWithHint("##vf_sf_likes", "Likes (e.g. 1.4M)", ref likes, 16))
        {
            cfg.ViewfinderLiveLikes = likes;
            saveConfig();
        }
        ImGui.SameLine(0, 8);
        ImGui.SetNextItemWidth(halfW);
        string comms = cfg.ViewfinderSocialComments ?? "1,747";
        if (ImGui.InputTextWithHint("Likes / Comm##vf_sf_comm", "Comments", ref comms, 16))
        {
            cfg.ViewfinderSocialComments = comms;
            saveConfig();
        }

        ImGui.SetNextItemWidth(halfW);
        string saves = cfg.ViewfinderSocialBookmarks ?? "90.1K";
        if (ImGui.InputTextWithHint("##vf_sf_save", "Bookmarks", ref saves, 16))
        {
            cfg.ViewfinderSocialBookmarks = saves;
            saveConfig();
        }
        ImGui.SameLine(0, 8);
        ImGui.SetNextItemWidth(halfW);
        string shares = cfg.ViewfinderSocialShares ?? "85.8K";
        if (ImGui.InputTextWithHint("Save / Share##vf_sf_shr", "Shares", ref shares, 16))
        {
            cfg.ViewfinderSocialShares = shares;
            saveConfig();
        }

        if (ImGui.SmallButton("Reset Post Defaults##vf_sf_rst"))
        {
            cfg.ViewfinderSocialCaption = "Golden hour vibes in Eorzea #ffxiv #gpose";
            cfg.ViewfinderSocialAudio = "Original Audio · Lumia Studio";
            cfg.ViewfinderLiveLikes = isTikTok ? "1.4M" : "7,656";
            cfg.ViewfinderSocialComments = isTikTok ? "1,747" : "185";
            cfg.ViewfinderSocialBookmarks = isTikTok ? "90.1K" : "8,535";
            cfg.ViewfinderSocialShares = isTikTok ? "85.8K" : "1,341";
            saveConfig();
        }

        ImGui.Unindent(6f);
    }

    private void DrawAvatarPickerRow(StudioConfig cfg, Action saveConfig, float ctrlW, string idSuffix)
    {
        string curAvatar = cfg.ViewfinderLiveAvatarFile ?? string.Empty;
        string[] avatarOptions = new string[_avatarFiles.Count + 1];
        avatarOptions[0] = "(Auto Initials)";
        int selectedIdx = 0;
        for (int i = 0; i < _avatarFiles.Count; i++)
        {
            avatarOptions[i + 1] = _avatarFiles[i];
            if (string.Equals(_avatarFiles[i], curAvatar, StringComparison.OrdinalIgnoreCase))
                selectedIdx = i + 1;
        }

        string resolvedAvatar = ResolveAvatarFullPath(curAvatar);
        var avWrap = GetOrLoadAvatarTexture(resolvedAvatar)?.GetWrapOrDefault();
        if (avWrap != null && avWrap.Width > 0 && avWrap.Height > 0)
        {
            Vector2 p0 = ImGui.GetCursorScreenPos();
            float thumb = 22f;
            if (ImGui.InvisibleButton($"##vf_thumb_{idSuffix}", new Vector2(thumb, thumb)))
                BeginOpenAvatarCropModal(cfg);
            bool thumbHov = ImGui.IsItemHovered();
            ComputeSquareCropUv(avWrap.Width, avWrap.Height, cfg.ViewfinderLiveAvatarCropZoom, cfg.ViewfinderLiveAvatarCropOffsetX, cfg.ViewfinderLiveAvatarCropOffsetY, out Vector2 uv0, out Vector2 uv1);
            var dl = ImGui.GetWindowDrawList();
            dl.AddImageRounded(avWrap.Handle, p0, p0 + new Vector2(thumb, thumb), uv0, uv1, 0xFFFFFFFFu, thumb * 0.5f);
            if (thumbHov)
            {
                dl.AddCircle(p0 + new Vector2(thumb * 0.5f, thumb * 0.5f), thumb * 0.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(0.32f, 0.90f, 0.85f, 0.95f)), 24, 1.5f);
                ImGui.SetTooltip("Click to crop & zoom profile picture.");
            }
            ImGui.SameLine(0, 6);
        }

        ImGui.SetNextItemWidth(MathF.Max(110f, ctrlW - (avWrap != null ? 28f : 0f)));
        if (ImGui.Combo($"Profile Avatar##vf_{idSuffix}", ref selectedIdx, avatarOptions, avatarOptions.Length))
        {
            string next = selectedIdx == 0 ? string.Empty : _avatarFiles[selectedIdx - 1];
            if (!string.Equals(next, curAvatar, StringComparison.OrdinalIgnoreCase))
            {
                cfg.ViewfinderLiveAvatarFile = next;
                cfg.ViewfinderLiveAvatarCropZoom = 1.0f;
                cfg.ViewfinderLiveAvatarCropOffsetX = 0.0f;
                cfg.ViewfinderLiveAvatarCropOffsetY = 0.0f;
                saveConfig();
            }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Drop any .png or .jpg into LiveAvatars\\ to use as the circular profile photo.\nClick Crop (or the circular thumbnail) to pan & zoom just like Instagram/Discord!");

        if (ImGui.SmallButton($"Open LiveAvatars Folder##vf_{idSuffix}_dir"))
            SafeShellHelper.TryOpenDirectory(_avatarDir, createIfMissing: true, out _);
        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton($"Refresh##vf_{idSuffix}_ref"))
            RefreshAvatarList();
        if (!string.IsNullOrEmpty(curAvatar))
        {
            ImGui.SameLine(0, 6);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.52f, 0.48f, 0.96f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.62f, 0.58f, 1.00f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
            if (ImGui.SmallButton($"Crop##vf_{idSuffix}_crop"))
                BeginOpenAvatarCropModal(cfg);
            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Adjust circular crop position & zoom (non-destructive; synced with 4K/8K screenshots).");

            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton($"Clear##vf_{idSuffix}_clr"))
            {
                cfg.ViewfinderLiveAvatarFile = string.Empty;
                cfg.ViewfinderLiveAvatarCropZoom = 1.0f;
                cfg.ViewfinderLiveAvatarCropOffsetX = 0.0f;
                cfg.ViewfinderLiveAvatarCropOffsetY = 0.0f;
                saveConfig();
            }
        }
    }

    private void BeginOpenAvatarCropModal(StudioConfig cfg)
    {
        _cropDraftZoom = float.IsFinite(cfg.ViewfinderLiveAvatarCropZoom) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropZoom, 1.0f, 4.0f) : 1.0f;
        _cropDraftOffsetX = float.IsFinite(cfg.ViewfinderLiveAvatarCropOffsetX) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropOffsetX, -0.5f, 0.5f) : 0.0f;
        _cropDraftOffsetY = float.IsFinite(cfg.ViewfinderLiveAvatarCropOffsetY) ? Math.Clamp(cfg.ViewfinderLiveAvatarCropOffsetY, -0.5f, 0.5f) : 0.0f;
        _cropDragging = false;
        _openAvatarCropModal = true;
    }

    private void DrawAvatarCropModal(StudioConfig cfg, Action saveConfig)
    {
        const string modalId = "Crop Profile Picture##vf_av_crop_modal";
        if (_openAvatarCropModal)
        {
            ImGui.OpenPopup(modalId);
            _openAvatarCropModal = false;
        }

        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(316f, 0f), ImGuiCond.Always);

        bool modalOpen = true;
        if (!ImGui.BeginPopupModal(modalId, ref modalOpen, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize))
            return;

        string resolvedAvatar = ResolveAvatarFullPath(cfg.ViewfinderLiveAvatarFile);
        var wrap = GetOrLoadAvatarTexture(resolvedAvatar)?.GetWrapOrDefault();
        if (wrap == null || wrap.Width <= 0 || wrap.Height <= 0)
        {
            ImGui.TextDisabled("Avatar image is loading or unavailable.");
            if (ImGui.Button("Close##vf_crop_err", new Vector2(-1f, 0f)))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        ImGui.TextDisabled("Drag to reposition · Scroll or slide to zoom");
        ImGui.Spacing();

        // Interactive 260x260 circular crop canvas (centered)
        const float canvasSize = 260f;
        float radius = canvasSize * 0.43f;
        float availX = ImGui.GetContentRegionAvail().X;
        if (availX > canvasSize)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (availX - canvasSize) * 0.5f);

        Vector2 cMin = ImGui.GetCursorScreenPos();
        Vector2 cMax = cMin + new Vector2(canvasSize, canvasSize);
        Vector2 center = (cMin + cMax) * 0.5f;

        ImGui.InvisibleButton("##vf_crop_canvas", new Vector2(canvasSize, canvasSize));
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        // Mouse wheel zoom when hovering canvas
        if (hov)
        {
            float wheel = ImGui.GetIO().MouseWheel;
            if (MathF.Abs(wheel) > 0.01f)
                _cropDraftZoom = Math.Clamp(_cropDraftZoom + wheel * 0.15f, 1.0f, 4.0f);
        }

        // Compute current clamped crop UV rect
        ViewfinderRenderer.ComputeAvatarCropUvRect(
            wrap.Width, wrap.Height, _cropDraftZoom, _cropDraftOffsetX, _cropDraftOffsetY,
            out float u0, out float v0, out float u1, out float v1,
            out _cropDraftOffsetX, out _cropDraftOffsetY);

        // Drag-to-pan directly in image space
        if (ImGui.IsItemActivated())
        {
            _cropDragging = true;
            _cropDragPrevMouse = ImGui.GetIO().MousePos;
        }
        else if (act && _cropDragging)
        {
            Vector2 curMouse = ImGui.GetIO().MousePos;
            Vector2 delta = curMouse - _cropDragPrevMouse;
            _cropDragPrevMouse = curMouse;

            float spanU = MathF.Max(u1 - u0, 1e-4f);
            float spanV = MathF.Max(v1 - v0, 1e-4f);
            float diam = radius * 2f;
            _cropDraftOffsetX -= (delta.X / diam) * spanU;
            _cropDraftOffsetY -= (delta.Y / diam) * spanV;

            ViewfinderRenderer.ComputeAvatarCropUvRect(
                wrap.Width, wrap.Height, _cropDraftZoom, _cropDraftOffsetX, _cropDraftOffsetY,
                out u0, out v0, out u1, out v1,
                out _cropDraftOffsetX, out _cropDraftOffsetY);
        }
        else if (!act)
        {
            _cropDragging = false;
        }

        // Map full source image so [u0..u1, v0..v1] lands pixel-exact inside [center-r .. center+r]
        float diamPx = radius * 2f;
        float imgDrawW = diamPx / MathF.Max(u1 - u0, 1e-4f);
        float imgDrawH = diamPx / MathF.Max(v1 - v0, 1e-4f);
        Vector2 imgMin = new(center.X - radius - u0 * imgDrawW, center.Y - radius - v0 * imgDrawH);
        Vector2 imgMax = imgMin + new Vector2(imgDrawW, imgDrawH);

        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRect(cMin, cMax, true);
        dl.AddRectFilled(cMin, cMax, 0xFF0E1118u, 6f);
        dl.AddImage(wrap.Handle, imgMin, imgMax);

        // Smooth circular outside-dimmed cutout mask (64 radial quads from r -> outer corner radius)
        uint dimCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.03f, 0.04f, 0.06f, 0.70f));
        float outerR = canvasSize * 0.80f;
        const int segs = 64;
        for (int i = 0; i < segs; i++)
        {
            float a0 = (i / (float)segs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
            Vector2 d0 = new(MathF.Cos(a0), MathF.Sin(a0));
            Vector2 d1 = new(MathF.Cos(a1), MathF.Sin(a1));
            dl.AddQuadFilled(center + d0 * radius, center + d1 * radius, center + d1 * outerR, center + d0 * outerR, dimCol);
        }

        // Subtle rule-of-thirds grid inside circle while dragging
        if (_cropDragging)
        {
            uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.28f));
            float chord = radius * 0.94f;
            float third = radius * (1f / 3f);
            dl.AddLine(new Vector2(center.X - third, center.Y - chord), new Vector2(center.X - third, center.Y + chord), gridCol, 1f);
            dl.AddLine(new Vector2(center.X + third, center.Y - chord), new Vector2(center.X + third, center.Y + chord), gridCol, 1f);
            dl.AddLine(new Vector2(center.X - chord, center.Y - third), new Vector2(center.X + chord, center.Y - third), gridCol, 1f);
            dl.AddLine(new Vector2(center.X - chord, center.Y + third), new Vector2(center.X + chord, center.Y + third), gridCol, 1f);
        }

        // Crisp circle ring + canvas border
        uint ringCol = _cropDragging
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.32f, 0.90f, 0.85f, 0.95f))
            : ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.88f));
        dl.AddCircle(center, radius, ringCol, 64, 2.0f);
        dl.PopClipRect();
        dl.AddRect(cMin, cMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.40f, 0.50f, 0.65f)), 6f, ImDrawFlags.None, 1.0f);

        ImGui.Spacing();

        // Zoom slider (1.00x .. 4.00x)
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("Zoom");
        ImGui.SameLine(0, 8);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        float z = _cropDraftZoom;
        if (ImGui.SliderFloat("##vf_crop_zoom", ref z, 1.0f, 4.0f, "%.2fx"))
            _cropDraftZoom = Math.Clamp(z, 1.0f, 4.0f);
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            _cropDraftZoom = 1.0f;

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Bottom actions: [Reset]          [Cancel] [Apply]
        if (ImGui.Button("Reset##vf_crop_rst", new Vector2(64f, 0f)))
        {
            _cropDraftZoom = 1.0f;
            _cropDraftOffsetX = 0.0f;
            _cropDraftOffsetY = 0.0f;
        }

        float rightBtnsW = 68f + 6f + 76f;
        float nextX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - rightBtnsW;
        ImGui.SameLine();
        if (nextX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(nextX);

        if (ImGui.Button("Cancel##vf_crop_cancel", new Vector2(68f, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.SameLine(0, 6);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.52f, 0.48f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.62f, 0.58f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
        if (ImGui.Button("Apply##vf_crop_apply", new Vector2(76f, 0f)))
        {
            cfg.ViewfinderLiveAvatarCropZoom = _cropDraftZoom;
            cfg.ViewfinderLiveAvatarCropOffsetX = _cropDraftOffsetX;
            cfg.ViewfinderLiveAvatarCropOffsetY = _cropDraftOffsetY;
            saveConfig();
            ImGui.CloseCurrentPopup();
        }
        ImGui.PopStyleColor(3);

        ImGui.EndPopup();
    }

    private static void ComputeSquareCropUv(int texW, int texH, float zoom, float offsetX, float offsetY, out Vector2 uv0, out Vector2 uv1)
    {
        if (texW <= 0 || texH <= 0)
        {
            uv0 = Vector2.Zero;
            uv1 = Vector2.One;
            return;
        }
        ViewfinderRenderer.ComputeAvatarCropUvRect(
            texW, texH, zoom, offsetX, offsetY,
            out float u0, out float v0, out float u1, out float v1, out _, out _);
        uv0 = new Vector2(u0, v0);
        uv1 = new Vector2(u1, v1);
    }

    private static string BuildDefaultCameraLabel(CameraProfile profile, int style, SharedCameraTracker? cam = null)
    {
        if (style is >= 6 and <= 11)
        {
            string rawName = cam?.TrackedSubjectName?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(rawName))
            {
                string slug = rawName.ToLowerInvariant().Replace(' ', '_');
                return slug.Length > 20 ? slug[..20] : slug;
            }
            return style is 10 or 11 ? "lumia_studio" : "lumia_live";
        }
        if (style == 4) return "iPhone 16 Pro";
        if (style == 5) return "PRO CAMERA";

        if (profile == null || string.Equals(profile.Id, "neutral_bypass", StringComparison.OrdinalIgnoreCase))
        {
            return style switch
            {
                1 => "LEICA M11",
                2 => "ARRI ALEXA 35",
                3 => "FM2 35mm",
                _ => "LUMIA PRO",
            };
        }

        string brand = profile.Brand?.Trim() ?? string.Empty;
        string name = profile.Name?.Trim() ?? string.Empty;
        if (name.StartsWith(brand, StringComparison.OrdinalIgnoreCase))
            return name.Length > 22 ? name[..22] : name;

        string combined = $"{brand} {name}".Trim();
        return combined.Length > 24 ? combined[..24] : combined;
    }

    private static bool IsKeyComboTriggered(int vk, bool reqCtrl, bool reqShift, bool reqAlt)
    {
        if ((GetAsyncKeyState(vk) & 0x8000) == 0)
            return false;
        if (reqCtrl  && (GetAsyncKeyState(VkControl) & 0x8000) == 0) return false;
        if (reqShift && (GetAsyncKeyState(VkShift)   & 0x8000) == 0) return false;
        if (reqAlt   && (GetAsyncKeyState(VkMenu)    & 0x8000) == 0) return false;
        return true;
    }

    public void Dispose()
    {
        _stamper.Dispose();
    }

    private sealed class ImGuiViewfinderCanvas : IViewfinderCanvas
    {
        private readonly ImDrawListPtr _dl;
        private readonly Vector2 _origin;
        private readonly Func<string, ISharedImmediateTexture?> _avatarLoader;
        private readonly float _avatarCropZoom;
        private readonly float _avatarCropOffsetX;
        private readonly float _avatarCropOffsetY;

        public float Width { get; }
        public float Height { get; }

        public ImGuiViewfinderCanvas(ImDrawListPtr dl, Vector2 origin, Vector2 size, Func<string, ISharedImmediateTexture?> avatarLoader, float avatarCropZoom = 1.0f, float avatarCropOffsetX = 0.0f, float avatarCropOffsetY = 0.0f)
        {
            _dl = dl;
            _origin = origin;
            _avatarLoader = avatarLoader;
            _avatarCropZoom = avatarCropZoom;
            _avatarCropOffsetX = avatarCropOffsetX;
            _avatarCropOffsetY = avatarCropOffsetY;
            Width = size.X;
            Height = size.Y;
        }

        private static uint ToImGuiCol(uint argb)
        {
            uint a = (argb >> 24) & 0xFF;
            uint r = (argb >> 16) & 0xFF;
            uint g = (argb >> 8) & 0xFF;
            uint b = argb & 0xFF;
            return (a << 24) | (b << 16) | (g << 8) | r;
        }

        public void DrawLine(float x1, float y1, float x2, float y2, uint argb, float thickness)
            => _dl.AddLine(_origin + new Vector2(x1, y1), _origin + new Vector2(x2, y2), ToImGuiCol(argb), MathF.Max(1f, thickness));

        public void DrawRect(float x, float y, float w, float h, uint argb, float thickness, float radius = 0f)
            => _dl.AddRect(_origin + new Vector2(x, y), _origin + new Vector2(x + w, y + h), ToImGuiCol(argb), radius, ImDrawFlags.None, MathF.Max(1f, thickness));

        public void FillRect(float x, float y, float w, float h, uint argb, float radius = 0f)
            => _dl.AddRectFilled(_origin + new Vector2(x, y), _origin + new Vector2(x + w, y + h), ToImGuiCol(argb), radius);

        public void DrawCircle(float cx, float cy, float r, uint argb, float thickness)
            => _dl.AddCircle(_origin + new Vector2(cx, cy), r, ToImGuiCol(argb), 48, MathF.Max(1f, thickness));

        public void FillCircle(float cx, float cy, float r, uint argb)
            => _dl.AddCircleFilled(_origin + new Vector2(cx, cy), r, ToImGuiCol(argb), 48);

        public void FillTriangle(float x1, float y1, float x2, float y2, float x3, float y3, uint argb)
            => _dl.AddTriangleFilled(_origin + new Vector2(x1, y1), _origin + new Vector2(x2, y2), _origin + new Vector2(x3, y3), ToImGuiCol(argb));

        public void DrawText(string text, float x, float y, float fontSize, uint argb, bool bold = false, int alignH = 0, int alignV = 0, bool monospace = true)
        {
            if (string.IsNullOrEmpty(text))
                return;

            var font = ImGui.GetFont();
            float clampedSize = MathF.Max(9f, fontSize);
            float baseSize = ImGui.GetFontSize();
            Vector2 sz = ImGui.CalcTextSize(text) * (clampedSize / MathF.Max(1f, baseSize));

            float px = alignH == 1 ? x - sz.X * 0.5f : (alignH == 2 ? x - sz.X : x);
            float py = alignV == 1 ? y - sz.Y * 0.5f : (alignV == 2 ? y - sz.Y : y);

            uint col = ToImGuiCol(argb);
            Vector2 pos = _origin + new Vector2(px, py);
            _dl.AddText(font, clampedSize, pos, col, text);
            if (bold)
                _dl.AddText(font, clampedSize, pos + new Vector2(0.75f, 0f), col, text);
        }

        public bool DrawCircleImage(string imagePath, float cx, float cy, float radius, float alpha)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || radius <= 1f || alpha <= 0.01f)
                return false;

            var wrap = _avatarLoader(imagePath)?.GetWrapOrDefault();
            if (wrap == null || wrap.Width <= 0 || wrap.Height <= 0)
                return false;

            ComputeSquareCropUv(wrap.Width, wrap.Height, _avatarCropZoom, _avatarCropOffsetX, _avatarCropOffsetY, out Vector2 uv0, out Vector2 uv1);
            Vector2 pMin = _origin + new Vector2(cx - radius, cy - radius);
            Vector2 pMax = _origin + new Vector2(cx + radius, cy + radius);
            uint tint = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, Math.Clamp(alpha, 0f, 1f)));
            _dl.AddImageRounded(wrap.Handle, pMin, pMax, uv0, uv1, tint, radius);
            return true;
        }
    }
}
