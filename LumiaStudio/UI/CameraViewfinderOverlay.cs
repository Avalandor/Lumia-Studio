using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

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
    private readonly long _sessionStartMs = Environment.TickCount64;
    private long _hiddenUntilMs;

    public CameraViewfinderOverlay(string reshadeBasePath)
    {
        _stamper = new ScreenshotViewfinderStamper(reshadeBasePath);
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
            : BuildDefaultCameraLabel(look.Camera, cfg.ViewfinderStyle);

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
            StickerLayers: stickerLayers);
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
            var canvas = new ImGuiViewfinderCanvas(dl, drawPos, drawSize);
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
        if (ImGui.Checkbox("Enable Camera Viewfinder", ref enabled))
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
            ImGui.TextColored(new Vector4(0.95f, 0.78f, 0.34f, 1f), "Waiting for GPose (/gpose) to display viewfinder.");
        }

        ImGui.Spacing();
        ImGui.SetNextItemWidth(ctrlW);
        int style = Math.Clamp(cfg.ViewfinderStyle, 0, ViewfinderRenderer.StyleNames.Length - 1);
        if (ImGui.Combo("Camera Style##vf_style", ref style, ViewfinderRenderer.StyleNames, ViewfinderRenderer.StyleNames.Length))
        {
            cfg.ViewfinderStyle = style;
            saveConfig();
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
        ImGui.TextDisabled("Viewfinder Elements:");

        bool showGrid = cfg.ViewfinderShowGrid;
        if (ImGui.Checkbox("3x3 Grid##vf_grid", ref showGrid)) { cfg.ViewfinderShowGrid = showGrid; saveConfig(); }
        ImGui.SameLine(0, 14);
        bool showHorizon = cfg.ViewfinderShowHorizon;
        if (ImGui.Checkbox("Horizon Level##vf_hor", ref showHorizon)) { cfg.ViewfinderShowHorizon = showHorizon; saveConfig(); }
        ImGui.SameLine(0, 14);
        bool showTel = cfg.ViewfinderShowTelemetry;
        if (ImGui.Checkbox("Camera HUD / Controls##vf_tel", ref showTel)) { cfg.ViewfinderShowTelemetry = showTel; saveConfig(); }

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
        if (ImGui.InputTextWithHint("Camera Model##vf_cam", "Auto from Camera Profile", ref customLabel, 48))
        {
            cfg.ViewfinderCustomCameraLabel = customLabel;
            saveConfig();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(new Vector4(0.38f, 0.88f, 1.00f, 1f), "Burn-In to Saved Screenshots (Lossless PNG)");

        bool stamp = cfg.ViewfinderStampToScreenshot;
        if (ImGui.Checkbox("Stamp Viewfinder into Saved Screenshots##vf_stamp", ref stamp))
        {
            cfg.ViewfinderStampToScreenshot = stamp;
            saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically detects new ReShade / GShade / FFXIV screenshots and burns\nthe exact active viewfinder at full native resolution (1080p / 4K / 8K).");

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
                ImGui.TextColored(new Vector4(0.36f, 0.92f, 0.56f, 1f), $"● Watching: {_stamper.ActiveWatchDir}");
            else if (cfg.ViewfinderEnabled)
                ImGui.TextColored(new Vector4(0.95f, 0.72f, 0.30f, 1f), $"○ Standby ({_stamper.DetectedSource})");

            if (!string.IsNullOrEmpty(_stamper.LastStatus))
            {
                var stCol = _stamper.LastStatusIsError
                    ? new Vector4(1.00f, 0.44f, 0.38f, 1f)
                    : new Vector4(0.64f, 0.90f, 0.74f, 1f);
                ImGui.TextColored(stCol, $"{_stamper.LastStatus} (Total: {_stamper.ProcessedCount})");
            }
        }
    }

    private static string BuildDefaultCameraLabel(CameraProfile profile, int style)
    {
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

        public float Width { get; }
        public float Height { get; }

        public ImGuiViewfinderCanvas(ImDrawListPtr dl, Vector2 origin, Vector2 size)
        {
            _dl = dl;
            _origin = origin;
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
    }
}
