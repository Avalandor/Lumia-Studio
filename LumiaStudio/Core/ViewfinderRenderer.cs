using System.Globalization;

namespace LumiaStudio;

/// <summary>
/// Minimal 2D vector drawing abstraction shared by both the live ImGui preview
/// (CameraViewfinderOverlay) and the lossless GDI+ screenshot burner
/// (ScreenshotViewfinderStamper), ensuring 100% visual consistency across 1080p, 4K, and 8K.
/// Colors are packed 0xAARRGGBB.
/// </summary>
public interface IViewfinderCanvas
{
    float Width { get; }
    float Height { get; }

    void DrawLine(float x1, float y1, float x2, float y2, uint argb, float thickness);
    void DrawRect(float x, float y, float w, float h, uint argb, float thickness, float radius = 0f);
    void FillRect(float x, float y, float w, float h, uint argb, float radius = 0f);
    void DrawCircle(float cx, float cy, float r, uint argb, float thickness);
    void FillCircle(float cx, float cy, float r, uint argb);
    void FillTriangle(float x1, float y1, float x2, float y2, float x3, float y3, uint argb);

    /// <summary>
    /// alignH: 0=Left, 1=Center, 2=Right.
    /// alignV: 0=Top,  1=Middle, 2=Bottom.
    /// </summary>
    void DrawText(string text, float x, float y, float fontSize, uint argb, bool bold = false, int alignH = 0, int alignV = 0, bool monospace = true);

    /// <summary>
    /// Draws a center-cropped circular image (e.g. Live Broadcast host avatar).
    /// Returns true if the image was loaded and drawn, false to fall back to an initial-letter badge.
    /// </summary>
    bool DrawCircleImage(string imagePath, float cx, float cy, float radius, float alpha);
}

public sealed class LiveChatEntry
{
    public string Username { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public LiveChatEntry Clone() => new()
    {
        Username = Username ?? string.Empty,
        Message = Message ?? string.Empty,
    };

    public static List<LiveChatEntry> CreateDefaults() =>
    [
        new() { Username = "yuna.xiv",   Message = "omg so pretty!!" },
        new() { Username = "kaito_ph",   Message = "love the lighting here" },
        new() { Username = "mio.gpose",  Message = "glam bajunya keren bgt" },
        new() { Username = "sora.ff",    Message = "hello from Limsa!" },
        new() { Username = "ren_studio", Message = "that bokeh is insane" },
        new() { Username = "hana.xiii",  Message = "drop the preset pls" },
        new() { Username = "leo.eorzea", Message = "aesthetic vibes 10/10" },
        new() { Username = "aria.light", Message = "joining live right on time!" },
    ];
}

public readonly record struct StickerRenderLayer(
    string FullPath,
    float PosX,
    float PosY,
    float Scale,
    float Opacity,
    float RotationDeg);

public readonly record struct ViewfinderSnapshot(
    int Style,
    float Opacity,
    float Scale,
    bool ShowGrid,
    bool ShowFocusBox,
    bool ShowHorizon,
    bool ShowTelemetry,
    bool ShowDateStamp,
    bool CinemaMatte,
    string CameraLabel,
    string BrandLabel,
    float FocalLengthMm,
    float FNumber,
    float FocusMeters,
    string FocusModeLabel,
    float ExposureEv,
    int Kelvin,
    string SensorFormat,
    bool HasEyeAfTrack,
    bool HasTrueEyeLock,
    float FocusUvX,
    float FocusUvY,
    float RollDeg,
    float PitchDeg,
    string DateText,
    string TimecodeText,
    bool RenderViewfinder = true,
    bool StickersAboveViewfinder = true,
    IReadOnlyList<StickerRenderLayer>? StickerLayers = null,
    int CaptureMode = 0,
    string LiveViewers = "1.4K",
    string LiveLikes = "12.4K",
    string LiveAvatarFullPath = "",
    int LiveMaxComments = 6,
    IReadOnlyList<LiveChatEntry>? LiveComments = null,
    string SocialCaption = "Golden hour vibes in Eorzea #ffxiv #gpose",
    string SocialAudio = "Original Audio · Lumia Studio",
    string SocialComments = "1,747",
    string SocialBookmarks = "90.1K",
    string SocialShares = "85.8K",
    float LiveAvatarCropZoom = 1.0f,
    float LiveAvatarCropOffsetX = 0.0f,
    float LiveAvatarCropOffsetY = 0.0f);

/// <summary>
/// Renders all 6 Camera Viewfinder styles onto any IViewfinderCanvas:
///   0 = Modern Mirrorless (Sony / Canon / Nikon)
///   1 = Rangefinder Classic (Leica M)
///   2 = Cinema / Camcorder (ARRI / RED / FX)
///   3 = Retro Analog 35mm (Classic Film SLR)
///   4 = iPhone Camera (iOS Adaptive Portrait & Landscape)
///   5 = Android Pro Camera (Pixel / Galaxy Expert RAW Adaptive)
/// </summary>
public static class ViewfinderRenderer
{
    /// <summary>
    /// Computes a clamped, aspect-preserving square UV crop rect [u0..u1, v0..v1] inside an image
    /// of size (imgW, imgH) given social-media-style Zoom [1.0..4.0] and normalized Pan Offset [-0.5..+0.5].
    /// Shared identically by ImGui live preview, the interactive Crop Modal, and GDI+ 4K/8K PNG stamper.
    /// </summary>
    public static void ComputeAvatarCropUvRect(
        float imgW,
        float imgH,
        float zoom,
        float offsetX,
        float offsetY,
        out float u0,
        out float v0,
        out float u1,
        out float v1,
        out float clampedOffsetX,
        out float clampedOffsetY)
    {
        float w = MathF.Max(imgW, 1f);
        float h = MathF.Max(imgH, 1f);
        float z = float.IsFinite(zoom) ? Math.Clamp(zoom, 1.0f, 4.0f) : 1.0f;
        float ox = float.IsFinite(offsetX) ? offsetX : 0f;
        float oy = float.IsFinite(offsetY) ? offsetY : 0f;

        float minSide = MathF.Min(w, h);
        float cropSide = minSide / z;
        float spanU = Math.Clamp(cropSide / w, 1e-4f, 1.0f);
        float spanV = Math.Clamp(cropSide / h, 1e-4f, 1.0f);

        float maxOx = MathF.Max(0f, (1.0f - spanU) * 0.5f);
        float maxOy = MathF.Max(0f, (1.0f - spanV) * 0.5f);
        clampedOffsetX = Math.Clamp(ox, -maxOx, maxOx);
        clampedOffsetY = Math.Clamp(oy, -maxOy, maxOy);

        float cu = 0.5f + clampedOffsetX;
        float cv = 0.5f + clampedOffsetY;
        u0 = Math.Clamp(cu - spanU * 0.5f, 0f, 1f);
        v0 = Math.Clamp(cv - spanV * 0.5f, 0f, 1f);
        u1 = Math.Clamp(cu + spanU * 0.5f, 0f, 1f);
        v1 = Math.Clamp(cv + spanV * 0.5f, 0f, 1f);
    }
    public static readonly string[] StyleNames =
    [
        "Modern Mirrorless (Sony / Canon / Nikon)",
        "Rangefinder Classic (Leica M)",
        "Cinema / Camcorder (ARRI / RED)",
        "Retro Analog 35mm (Film SLR)",
        "iPhone Camera (iOS)",
        "Android Pro Camera (Pixel / Galaxy)",
        "Instagram Live (Broadcast)",
        "TikTok Live (Broadcast)",
        "YouTube Live (Broadcast)",
        "Twitch (Broadcast)",
        "Instagram Reels (Feed)",
        "TikTok FYP (For You)",
    ];

    public static readonly string[] CaptureModeNames =
    [
        "Photo",
        "Video (REC)",
        "Broadcast (LIVE)",
    ];

    public static readonly string[] SocialLivePovNames =
    [
        "Viewer",
        "Creator (Host)",
    ];

    public static void Render(IViewfinderCanvas c, in ViewfinderSnapshot s)
    {
        float w = c.Width;
        float h = c.Height;
        if (w < 120f || h < 120f)
            return;

        float op = Math.Clamp(s.Opacity, 0.10f, 1.0f);
        bool isPortrait = h > w;
        float baseUnit = (MathF.Min(w, h) / 1080f) * (isPortrait ? 1.15f : 1.0f);
        float sc = Math.Clamp(s.Scale, 0.65f, 1.50f) * MathF.Max(0.45f, baseUnit);

        int style = Math.Clamp(s.Style, 0, 11);
        switch (style)
        {
            case 1:
                RenderRangefinder(c, s, w, h, sc, op);
                break;
            case 2:
                RenderCinema(c, s, w, h, sc, op);
                break;
            case 3:
                RenderRetro35mm(c, s, w, h, sc, op);
                break;
            case 4:
                RenderIPhone(c, s, w, h, sc, op);
                break;
            case 5:
                RenderAndroidPro(c, s, w, h, sc, op);
                break;
            case 6:
                RenderInstagramLive(c, s, w, h, sc, op);
                break;
            case 7:
                RenderTikTokLive(c, s, w, h, sc, op);
                break;
            case 8:
                RenderYouTubeLive(c, s, w, h, sc, op);
                break;
            case 9:
                RenderTwitchLive(c, s, w, h, sc, op);
                break;
            case 10:
                RenderInstagramReels(c, s, w, h, sc, op);
                break;
            case 11:
                RenderTikTokFyp(c, s, w, h, sc, op);
                break;
            default:
                RenderMirrorless(c, s, w, h, sc, op);
                break;
        }
    }

    // ========================================================================
    //  STYLE 0: MODERN MIRRORLESS (SONY ALPHA / CANON R / NIKON Z)
    // ========================================================================
    private static void RenderMirrorless(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float barH = s.ShowTelemetry ? 58f * sc : 0f;
        float pad = 26f * sc;
        float frameTop = barH + 16f * sc;
        float frameBot = h - barH - 16f * sc;
        float frameLeft = pad;
        float frameRight = w - pad;

        uint white = Argb(240, 244, 248, 0.92f * op);
        uint whiteSoft = Argb(235, 240, 246, 0.42f * op);
        uint green = Argb(72, 232, 136, 0.94f * op);
        uint amber = Argb(255, 198, 72, 0.94f * op);
        uint barBg = Argb(10, 12, 16, 0.56f * op);

        if (s.ShowGrid)
            DrawThirdsGrid(c, frameLeft, frameTop, frameRight - frameLeft, frameBot - frameTop, Argb(255, 255, 255, 0.22f * op), 1.1f * sc);

        DrawCornerBrackets(c, frameLeft, frameTop, frameRight - frameLeft, frameBot - frameTop, 28f * sc, whiteSoft, 1.8f * sc);

        if (s.ShowHorizon)
            DrawElectronicHorizon(c, w * 0.5f, h * 0.5f, 110f * sc, s.RollDeg, white, green, sc);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX, 0.08f, 0.92f) * w;
            float fy = Math.Clamp(s.FocusUvY, 0.10f, 0.90f) * h;
            uint afCol = s.HasEyeAfTrack ? green : amber;
            // True Eye-AF locks tightly around the nearest eye (like Sony/Canon Eye-AF); Face-AF fallback uses a medium box
            float boxSz = (s.HasTrueEyeLock ? 34f : (s.HasEyeAfTrack ? 58f : 52f)) * sc;
            float armLen = (s.HasTrueEyeLock ? 8.5f : 13f) * sc;
            string afTag = s.HasTrueEyeLock ? "EYE-AF" : (s.HasEyeAfTrack ? "FACE-AF" : s.FocusModeLabel);
            DrawCornerBrackets(c, fx - boxSz * 0.5f, fy - boxSz * 0.5f, boxSz, boxSz, armLen, afCol, 2.0f * sc);
            c.DrawText(afTag, fx - boxSz * 0.5f, fy - boxSz * 0.5f - 5f * sc, 11.5f * sc, afCol, true, 0, 2, true);
        }

        if (s.ShowTelemetry)
        {
            c.FillRect(0, 0, w, barH, barBg);
            float ty = barH * 0.5f;
            float fs = 16.5f * sc;
            bool isRec = s.CaptureMode == 1;
            bool isLive = s.CaptureMode == 2;
            uint recRed = Argb(242, 52, 52, 0.96f * op);
            string shortTimer = FormatShortTimer(s.TimecodeText);

            if (isRec)
            {
                c.FillCircle(pad + 6f * sc, ty, 5.5f * sc, recRed);
                c.DrawText("REC", pad + 17f * sc, ty, fs, recRed, true, 0, 1, true);
                c.DrawText(shortTimer, pad + 66f * sc, ty, fs, white, true, 0, 1, true);
                if (w >= 620f * sc)
                    DrawBadge(c, pad + 194f * sc, ty, 72f * sc, 24f * sc, $"{FormatShortResolutionLabel(w, h)} 60", amber, Argb(255, 198, 72, 0.14f * op), 13.5f * sc, sc);
                if (w >= 780f * sc)
                    c.DrawText(s.CameraLabel, w * 0.5f, ty, 15.5f * sc, whiteSoft, true, 1, 1, false);
                DrawAudioMeterBars(c, w - pad - 118f * sc, ty - 7f * sc, 56f * sc, 14f * sc, op, sc);
                DrawBatteryIcon(c, w - pad - 38f * sc, ty, 34f * sc, 16f * sc, 0.92f, white, green, sc);
            }
            else if (isLive)
            {
                c.FillCircle(pad + 6f * sc, ty, 5.5f * sc, recRed);
                c.DrawText("LIVE", pad + 17f * sc, ty, fs, recRed, true, 0, 1, false);
                c.DrawText(shortTimer, pad + 76f * sc, ty, fs, white, true, 0, 1, true);
                if (w >= 640f * sc)
                    DrawBadge(c, pad + 206f * sc, ty, 68f * sc, 24f * sc, "ON AIR", amber, Argb(255, 198, 72, 0.14f * op), 13f * sc, sc);
                if (w >= 820f * sc)
                    c.DrawText(s.CameraLabel, w * 0.5f, ty, 15.5f * sc, whiteSoft, true, 1, 1, false);
                DrawSignalBars(c, w - pad - 68f * sc, ty, 22f * sc, 15f * sc, green, sc);
                DrawBatteryIcon(c, w - pad - 38f * sc, ty, 34f * sc, 16f * sc, 0.92f, white, green, sc);
            }
            else
            {
                c.DrawText(s.CameraLabel, pad, ty, fs, white, true, 0, 1, false);
                float pillX = pad + MathF.Max(140f, s.CameraLabel.Length * 11.2f) * sc;
                DrawBadge(c, pillX, ty, 48f * sc, 26f * sc, s.SensorFormat, white, Argb(255, 255, 255, 0.14f * op), 14.5f * sc, sc);
                DrawBadge(c, pillX + 56f * sc, ty, 50f * sc, 26f * sc, "RAW", white, Argb(255, 255, 255, 0.14f * op), 14.5f * sc, sc);
                DrawBadge(c, pillX + 114f * sc, ty, 58f * sc, 26f * sc, s.FocusModeLabel, green, Argb(72, 232, 136, 0.14f * op), 14.5f * sc, sc);

                DrawBatteryIcon(c, w - pad - 38f * sc, ty, 34f * sc, 16f * sc, 0.92f, white, green, sc);
                c.DrawText("92%", w - pad - 48f * sc, ty, 15.5f * sc, whiteSoft, false, 2, 1, true);
            }

            float by = h - barH * 0.5f;
            c.FillRect(0, h - barH, w, barH, barBg);

            string shutter = EstimateShutterSpeed(s.FNumber, s.ExposureEv);
            string fStr = FormatFNumber(s.FNumber);
            string mmStr = $"{MathF.Round(s.FocalLengthMm):0}mm";
            string distStr = $"{s.FocusMeters:0.0}m";
            string wbStr = $"{s.Kelvin}K";
            string evStr = $"{(s.ExposureEv >= 0 ? "+" : "")}{s.ExposureEv:0.1} EV";

            bool isPortraitFrame = h > w;
            float colSpan = w - pad * 2f;
            float primaryFs = (isPortraitFrame ? 17.5f : 18.5f) * sc;
            float secondaryFs = (isPortraitFrame ? 15.5f : 16.5f) * sc;
            c.DrawText(shutter, pad, by, primaryFs, white, true, 0, 1, true);
            c.DrawText(fStr, pad + colSpan * 0.13f, by, primaryFs, white, true, 0, 1, true);
            c.DrawText(mmStr, pad + colSpan * 0.25f, by, primaryFs, amber, true, 0, 1, true);

            DrawEvScale(c, w * 0.5f, by, (isPortraitFrame ? 96f : 160f) * sc, s.ExposureEv, white, amber, sc);

            int iso = EstimateIso(s.FNumber, s.ExposureEv);
            c.DrawText($"ISO {iso}", pad + colSpan * (isPortraitFrame ? 0.67f : 0.72f), by, secondaryFs, white, false, 0, 1, true);
            c.DrawText(wbStr, pad + colSpan * (isPortraitFrame ? 0.82f : 0.84f), by, secondaryFs, white, false, 0, 1, true);
            c.DrawText(distStr, w - pad, by, secondaryFs, whiteSoft, false, 2, 1, true);
            if (MathF.Abs(s.ExposureEv) > 0.04f)
                c.DrawText(evStr, w * 0.5f, by - 20f * sc, 13f * sc, amber, true, 1, 2, true);
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, w - pad - 10f * sc, frameBot - 12f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  STYLE 1: RANGEFINDER CLASSIC (LEICA M)
    // ========================================================================
    private static void RenderRangefinder(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float marginX = w * 0.085f;
        float marginY = h * 0.085f;
        float fw = w - marginX * 2f;
        float fh = h - marginY * 2f;

        uint brightline = Argb(248, 245, 236, 0.78f * op);
        uint ledRed = Argb(242, 68, 62, 0.94f * op);
        uint dim = Argb(240, 238, 232, 0.26f * op);

        if (s.ShowGrid)
            DrawThirdsGrid(c, marginX, marginY, fw, fh, Argb(248, 245, 236, 0.16f * op), 1.0f * sc);

        float brLen = MathF.Min(fw, fh) * 0.13f;
        DrawCornerBrackets(c, marginX, marginY, fw, fh, brLen, brightline, 2.0f * sc);

        float tick = 16f * sc;
        c.DrawLine(w * 0.5f - tick, marginY, w * 0.5f + tick, marginY, brightline, 1.8f * sc);
        c.DrawLine(w * 0.5f - tick, marginY + fh, w * 0.5f + tick, marginY + fh, brightline, 1.8f * sc);
        c.DrawLine(marginX, h * 0.5f - tick, marginX, h * 0.5f + tick, brightline, 1.8f * sc);
        c.DrawLine(marginX + fw, h * 0.5f - tick, marginX + fw, h * 0.5f + tick, brightline, 1.8f * sc);

        float pw = 74f * sc;
        float ph = 46f * sc;
        c.FillRect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph, Argb(255, 250, 235, 0.06f * op));
        c.DrawRect(w * 0.5f - pw * 0.5f, h * 0.5f - ph * 0.5f, pw, ph, dim, 1.1f * sc);
        c.DrawLine(w * 0.5f - 8f * sc, h * 0.5f, w * 0.5f + 8f * sc, h * 0.5f, brightline, 1.1f * sc);
        c.DrawLine(w * 0.5f, h * 0.5f - 8f * sc, w * 0.5f, h * 0.5f + 8f * sc, brightline, 1.1f * sc);

        if (s.ShowHorizon && MathF.Abs(s.RollDeg) > 0.25f)
            DrawElectronicHorizon(c, w * 0.5f, h * 0.5f, 82f * sc, s.RollDeg, dim, brightline, sc * 0.85f);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX, 0.10f, 0.90f) * w;
            float fy = Math.Clamp(s.FocusUvY, 0.10f, 0.90f) * h;
            DrawCornerBrackets(c, fx - 26f * sc, fy - 26f * sc, 52f * sc, 52f * sc, 10f * sc, ledRed, 1.6f * sc);
        }

        if (s.ShowTelemetry)
        {
            float ly = h - marginY * 0.48f;
            string shutter = s.CaptureMode is 1 or 2 ? "1/120" : EstimateShutterSpeed(s.FNumber, s.ExposureEv);
            string readout = $"{shutter}    {FormatFNumber(s.FNumber)}    {MathF.Round(s.FocalLengthMm):0}mm    {s.FocusMeters:0.0}m";
            c.DrawText(readout, w * 0.5f, ly, 18.5f * sc, ledRed, true, 1, 1, true);

            float topLineY = marginY - 12f * sc;
            if (s.CaptureMode == 1)
            {
                c.FillCircle(marginX + 5.5f * sc, topLineY - 7f * sc, 4.5f * sc, ledRed);
                c.DrawText($"REC  {FormatShortTimer(s.TimecodeText)}", marginX + 16f * sc, topLineY, 15.5f * sc, ledRed, true, 0, 2, true);
            }
            else if (s.CaptureMode == 2)
            {
                c.FillCircle(marginX + 5.5f * sc, topLineY - 7f * sc, 4.5f * sc, ledRed);
                c.DrawText($"LIVE  {FormatShortTimer(s.TimecodeText)}", marginX + 16f * sc, topLineY, 15.5f * sc, ledRed, true, 0, 2, true);
            }
            c.DrawText(s.CameraLabel.ToUpperInvariant(), marginX + fw, topLineY, 15.5f * sc, brightline, false, 2, 2, true);
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, marginX + fw - 12f * sc, marginY + fh - 16f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  STYLE 2: CINEMA / CAMCORDER (ARRI / RED / SONY FX)
    // ========================================================================
    private static void RenderCinema(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        uint white = Argb(242, 245, 248, 0.90f * op);
        uint whiteSoft = Argb(235, 240, 246, 0.36f * op);
        uint recRed = Argb(238, 52, 52, 0.95f * op);
        uint amber = Argb(245, 186, 66, 0.92f * op);

        float matteH = 0f;
        if (s.CinemaMatte && w > h)
        {
            float targetH = w / 2.39f;
            if (targetH < h)
            {
                matteH = (h - targetH) * 0.5f;
                uint matteCol = Argb(0, 0, 0, MathF.Min(1f, 0.94f * op));
                c.FillRect(0, 0, w, matteH, matteCol);
                c.FillRect(0, h - matteH, w, matteH, matteCol);
                c.DrawLine(0, matteH, w, matteH, Argb(255, 255, 255, 0.14f * op), 1f * sc);
                c.DrawLine(0, h - matteH, w, h - matteH, Argb(255, 255, 255, 0.14f * op), 1f * sc);
            }
        }

        float safeTop = MathF.Max(matteH + 14f * sc, h * 0.065f);
        float safeBot = h - safeTop;
        float safeLeft = w * 0.055f;
        float safeRight = w - safeLeft;

        if (s.ShowGrid)
            DrawThirdsGrid(c, safeLeft, safeTop, safeRight - safeLeft, safeBot - safeTop, Argb(255, 255, 255, 0.16f * op), 1.0f * sc);

        DrawCornerBrackets(c, safeLeft, safeTop, safeRight - safeLeft, safeBot - safeTop, 32f * sc, whiteSoft, 1.8f * sc);

        float cx = w * 0.5f;
        float cy = h * 0.5f;
        float gap = 8f * sc;
        float arm = 22f * sc;
        c.DrawLine(cx - arm, cy, cx - gap, cy, whiteSoft, 1.4f * sc);
        c.DrawLine(cx + gap, cy, cx + arm, cy, whiteSoft, 1.4f * sc);
        c.DrawLine(cx, cy - arm, cx, cy - gap, whiteSoft, 1.4f * sc);
        c.DrawLine(cx, cy + gap, cx, cy + arm, whiteSoft, 1.4f * sc);

        if (s.ShowHorizon)
            DrawElectronicHorizon(c, cx, cy, 125f * sc, s.RollDeg, whiteSoft, amber, sc);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX, 0.08f, 0.92f) * w;
            float fy = Math.Clamp(s.FocusUvY, 0.10f, 0.90f) * h;
            DrawCornerBrackets(c, fx - 34f * sc, fy - 34f * sc, 68f * sc, 68f * sc, 14f * sc, amber, 1.9f * sc);
            c.DrawText($"TRK {s.FocusMeters:0.0}m", fx + 38f * sc, fy, 12f * sc, amber, true, 0, 1, true);
        }

        if (s.ShowTelemetry)
        {
            float topY = matteH > 32f * sc ? matteH * 0.5f : 32f * sc;
            float botY = matteH > 32f * sc ? h - matteH * 0.5f : h - 32f * sc;
            float pad = 30f * sc;

            if (matteH <= 1f)
            {
                c.FillRect(0, 0, w, 56f * sc, Argb(8, 10, 14, 0.48f * op));
                c.FillRect(0, h - 56f * sc, w, 56f * sc, Argb(8, 10, 14, 0.48f * op));
            }

            string resTag = FormatCinemaResolutionLabel(w, h);
            if (s.CaptureMode == 2)
            {
                c.FillCircle(pad + 7f * sc, topY, 6.5f * sc, recRed);
                c.DrawText("LIVE", pad + 20f * sc, topY, 17f * sc, recRed, true, 0, 1, true);
                c.DrawText(FormatShortTimer(s.TimecodeText), pad + 82f * sc, topY, 17f * sc, white, true, 0, 1, true);
                if (w >= 760f * sc)
                    c.DrawText($"ON AIR  ·  {s.CameraLabel.ToUpperInvariant()}", cx, topY, 15.5f * sc, amber, true, 1, 1, true);
                c.DrawText($"{resTag}  60p", w - pad - 54f * sc, topY, 15.5f * sc, white, false, 2, 1, true);
                DrawBatteryIcon(c, w - pad - 38f * sc, topY, 34f * sc, 16f * sc, 0.88f, white, Argb(72, 232, 136, 0.92f * op), sc);
            }
            else if (s.CaptureMode == 1)
            {
                c.FillCircle(pad + 7f * sc, topY, 6.5f * sc, recRed);
                c.DrawText("REC", pad + 20f * sc, topY, 17f * sc, recRed, true, 0, 1, true);
                c.DrawText(s.TimecodeText, pad + 74f * sc, topY, 17f * sc, white, true, 0, 1, true);
                if (w >= 760f * sc)
                    c.DrawText(s.CameraLabel.ToUpperInvariant(), cx, topY, 15.5f * sc, whiteSoft, true, 1, 1, true);
                c.DrawText($"{resTag}  23.976p", w - pad - 54f * sc, topY, 15.5f * sc, white, false, 2, 1, true);
                DrawBatteryIcon(c, w - pad - 38f * sc, topY, 34f * sc, 16f * sc, 0.88f, white, Argb(72, 232, 136, 0.92f * op), sc);
            }
            else
            {
                c.DrawCircle(pad + 7f * sc, topY, 5.5f * sc, amber, 1.8f * sc);
                c.DrawText("STBY", pad + 20f * sc, topY, 17f * sc, amber, true, 0, 1, true);
                c.DrawText(s.TimecodeText, pad + 82f * sc, topY, 17f * sc, white, true, 0, 1, true);
                if (w >= 760f * sc)
                    c.DrawText(s.CameraLabel.ToUpperInvariant(), cx, topY, 15.5f * sc, whiteSoft, true, 1, 1, true);
                c.DrawText($"{resTag}  23.976p", w - pad - 54f * sc, topY, 15.5f * sc, white, false, 2, 1, true);
                DrawBatteryIcon(c, w - pad - 38f * sc, topY, 34f * sc, 16f * sc, 0.88f, white, Argb(72, 232, 136, 0.92f * op), sc);
            }

            string tStop = $"T{s.FNumber:0.1}";
            int ei = EstimateIso(s.FNumber, s.ExposureEv);
            string bottomInfo = w >= 720f * sc
                ? $"EI {ei}    180.0°    {tStop}    {MathF.Round(s.FocalLengthMm):0}mm    {s.Kelvin}K    DIST {s.FocusMeters:0.0}m"
                : $"EI {ei}   {tStop}   {MathF.Round(s.FocalLengthMm):0}mm   {s.Kelvin}K   {s.FocusMeters:0.0}m";
            c.DrawText(bottomInfo, cx, botY, 17f * sc, white, true, 1, 1, true);
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, safeRight - 10f * sc, safeBot - 14f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  STYLE 3: RETRO ANALOG 35MM (CLASSIC FILM SLR)
    // ========================================================================
    private static void RenderRetro35mm(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float pad = 32f * sc;
        uint warmWhite = Argb(246, 238, 220, 0.72f * op);
        uint filmAmber = Argb(255, 168, 56, 0.92f * op);
        uint subtle = Argb(246, 238, 220, 0.24f * op);

        c.DrawRect(pad, pad, w - pad * 2f, h - pad * 2f, subtle, 1.4f * sc);

        if (s.ShowGrid)
            DrawThirdsGrid(c, pad, pad, w - pad * 2f, h - pad * 2f, Argb(246, 238, 220, 0.16f * op), 1.0f * sc);

        float cx = w * 0.5f;
        float cy = h * 0.5f;
        float outerR = 46f * sc;
        float innerR = 23f * sc;
        c.DrawCircle(cx, cy, outerR, warmWhite, 1.4f * sc);
        c.DrawCircle(cx, cy, innerR, warmWhite, 1.5f * sc);
        c.DrawLine(cx - innerR + 2f * sc, cy, cx + innerR - 2f * sc, cy, warmWhite, 1.2f * sc);
        c.DrawLine(cx - outerR - 14f * sc, cy, cx - outerR - 4f * sc, cy, subtle, 1.2f * sc);
        c.DrawLine(cx + outerR + 4f * sc, cy, cx + outerR + 14f * sc, cy, subtle, 1.2f * sc);
        c.DrawLine(cx, cy - outerR - 14f * sc, cx, cy - outerR - 4f * sc, subtle, 1.2f * sc);
        c.DrawLine(cx, cy + outerR + 4f * sc, cx, cy + outerR + 14f * sc, subtle, 1.2f * sc);

        if (s.ShowHorizon && MathF.Abs(s.RollDeg) > 0.25f)
            DrawElectronicHorizon(c, cx, cy, 90f * sc, s.RollDeg, subtle, filmAmber, sc * 0.85f);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX, 0.10f, 0.90f) * w;
            float fy = Math.Clamp(s.FocusUvY, 0.10f, 0.90f) * h;
            DrawCornerBrackets(c, fx - 24f * sc, fy - 24f * sc, 48f * sc, 48f * sc, 9f * sc, filmAmber, 1.5f * sc);
        }

        if (s.ShowTelemetry)
        {
            float by = h - pad - 20f * sc;
            string shutter = s.CaptureMode is 1 or 2 ? "1/60" : EstimateShutterSpeed(s.FNumber, s.ExposureEv);
            int filmIso = EstimateIso(s.FNumber, s.ExposureEv, film35mm: true);
            c.DrawText($"{shutter}   {FormatFNumber(s.FNumber)}   {MathF.Round(s.FocalLengthMm):0}mm   ISO {filmIso}", pad + 18f * sc, by, 18f * sc, filmAmber, true, 0, 2, true);

            uint ledRed = Argb(242, 72, 58, 0.94f * op);
            if (s.CaptureMode == 1)
            {
                c.FillCircle(pad + 24f * sc, pad + 34f * sc, 5f * sc, ledRed);
                c.DrawText($"REC  {FormatShortTimer(s.TimecodeText)}", pad + 36f * sc, pad + 26f * sc, 16.5f * sc, filmAmber, true, 0, 0, true);
                c.DrawText("SP", w - pad - 18f * sc, pad + 26f * sc, 16.5f * sc, warmWhite, false, 2, 0, true);
            }
            else if (s.CaptureMode == 2)
            {
                c.FillCircle(pad + 24f * sc, pad + 34f * sc, 5f * sc, ledRed);
                c.DrawText($"LIVE  {FormatShortTimer(s.TimecodeText)}", pad + 36f * sc, pad + 26f * sc, 16.5f * sc, ledRed, true, 0, 0, true);
                c.DrawText("ON AIR", w - pad - 18f * sc, pad + 26f * sc, 16.5f * sc, filmAmber, true, 2, 0, true);
            }
            else
            {
                c.DrawText("EXP 24", w - pad - 18f * sc, pad + 26f * sc, 16.5f * sc, warmWhite, false, 2, 0, true);
            }
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, w - pad - 20f * sc, h - pad - 22f * sc, s.DateText, sc * 1.15f, op);
    }

    // ========================================================================
    //  STYLE 4: IPHONE CAMERA (iOS — ADAPTIVE PORTRAIT & LANDSCAPE)
    // ========================================================================
    private static void RenderIPhone(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        bool portrait = h >= w;
        uint white = Argb(255, 255, 255, 0.94f * op);
        uint whiteSoft = Argb(255, 255, 255, 0.56f * op);
        uint iosYellow = Argb(255, 214, 10, 0.96f * op);
        uint recRed = Argb(245, 48, 48, 0.98f * op);
        uint barBg = Argb(0, 0, 0, 0.62f * op);
        uint pillBg = Argb(18, 18, 20, 0.58f * op);

        bool isRec = s.CaptureMode == 1;
        bool isLive = s.CaptureMode == 2;
        string shortTimer = FormatShortTimer(s.TimecodeText);

        int activeZoomIdx = s.FocalLengthMm < 20f ? 0 : (s.FocalLengthMm < 38f ? 1 : (s.FocalLengthMm < 65f ? 2 : 3));
        string[] zoomLabels = ["0.5", "1x", "2", "3"];
        bool isPortraitMode = s.FNumber <= 2.4f;

        float viewX, viewY, viewW, viewH;

        if (portrait)
        {
            float topBarH = s.ShowTelemetry ? 92f * sc : 0f;
            float botBarH = s.ShowTelemetry ? 196f * sc : 0f;
            viewX = 0f;
            viewY = topBarH;
            viewW = w;
            viewH = MathF.Max(64f, h - topBarH - botBarH);

            if (s.ShowGrid)
                DrawThirdsGrid(c, viewX, viewY, viewW, viewH, Argb(255, 255, 255, 0.24f * op), 1.0f * sc);

            if (s.ShowTelemetry)
            {
                string arLabel = FormatAspectRatioLabel(w, h);
                c.FillRect(0, 0, w, topBarH, barBg);
                float ty = topBarH * 0.56f;
                if (isRec)
                {
                    string resShort = FormatShortResolutionLabel(w, h, iosStyle: true);
                    DrawIosFlashIcon(c, w * 0.11f, ty, 13f * sc, white, sc);
                    DrawRecTimerPill(c, w * 0.50f, ty, shortTimer, false, recRed, white, sc, op);
                    c.DrawText($"{resShort} · 60", w * 0.86f, ty, 17f * sc, white, true, 1, 1, false);
                }
                else if (isLive)
                {
                    DrawRecTimerPill(c, w * 0.28f, ty, "LIVE", true, recRed, white, sc, op);
                    c.DrawText(shortTimer, w * 0.58f, ty, 17.5f * sc, white, true, 1, 1, true);
                    DrawSignalBars(c, w * 0.84f, ty, 24f * sc, 16f * sc, white, sc);
                }
                else
                {
                    DrawIosFlashIcon(c, w * 0.11f, ty, 13f * sc, white, sc);
                    DrawIosLivePhotoIcon(c, w * 0.28f, ty, 12f * sc, iosYellow, sc);
                    DrawBadge(c, w * 0.49f, ty, 58f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.16f * op), 15.5f * sc, sc);
                    c.DrawText(FormatFNumber(s.FNumber).ToLowerInvariant(), w * 0.70f, ty, 18.5f * sc, white, true, 1, 1, false);
                    c.DrawText(arLabel, w * 0.88f, ty, 18.5f * sc, whiteSoft, true, 1, 1, false);
                }

                float zoomY = viewY + viewH - 34f * sc;
                DrawIosZoomPills(c, w * 0.5f, zoomY, zoomLabels, activeZoomIdx, pillBg, white, iosYellow, sc, true);

                c.FillRect(0, h - botBarH, w, botBarH, barBg);

                float modeY = h - botBarH + 34f * sc;
                if (isLive)
                {
                    c.DrawText("VIDEO", w * 0.22f, modeY, 17.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("LIVE", w * 0.50f, modeY, 19.0f * sc, recRed, true, 1, 1, false);
                    c.DrawText("PHOTO", w * 0.78f, modeY, 17.5f * sc, whiteSoft, true, 1, 1, false);
                }
                else
                {
                    c.DrawText("VIDEO", w * 0.22f, modeY, isRec ? 19.0f * sc : 17.5f * sc, isRec ? iosYellow : whiteSoft, true, 1, 1, false);
                    c.DrawText("PHOTO", w * 0.50f, modeY, !isRec && !isPortraitMode ? 19.0f * sc : 17.5f * sc, !isRec && !isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);
                    c.DrawText("PORTRAIT", w * 0.78f, modeY, !isRec && isPortraitMode ? 19.0f * sc : 17.5f * sc, !isRec && isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);
                }

                float shutterY = h - botBarH + 114f * sc;
                if (isRec || isLive)
                    DrawPhoneVideoShutterButton(c, w * 0.5f, shutterY, 36f * sc, white, recRed, isLive, sc);
                else
                    DrawPhoneShutterButton(c, w * 0.5f, shutterY, 36f * sc, white, false, sc);
                c.FillRect(w * 0.16f - 22f * sc, shutterY - 22f * sc, 44f * sc, 44f * sc, Argb(38, 40, 46, 0.85f * op), 8f * sc);
                c.DrawRect(w * 0.16f - 22f * sc, shutterY - 22f * sc, 44f * sc, 44f * sc, whiteSoft, 1.4f * sc, 8f * sc);
                DrawPhoneFlipIcon(c, w * 0.84f, shutterY, 22f * sc, pillBg, white, sc);
            }
        }
        else
        {
            float leftBarW = s.ShowTelemetry ? 82f * sc : 0f;
            float rightBarW = s.ShowTelemetry ? 186f * sc : 0f;
            viewX = leftBarW;
            viewY = 0f;
            viewW = MathF.Max(64f, w - leftBarW - rightBarW);
            viewH = h;

            if (s.ShowGrid)
                DrawThirdsGrid(c, viewX, viewY, viewW, viewH, Argb(255, 255, 255, 0.24f * op), 1.0f * sc);

            if (s.ShowTelemetry)
            {
                string arLabel = FormatAspectRatioLabel(w, h);
                c.FillRect(0, 0, leftBarW, h, barBg);
                float lx = leftBarW * 0.5f;
                if (isRec)
                {
                    string resShort = FormatShortResolutionLabel(w, h, iosStyle: true);
                    DrawIosFlashIcon(c, lx, h * 0.18f, 13f * sc, white, sc);
                    DrawBadge(c, lx, h * 0.44f, 54f * sc, 28f * sc, resShort, white, Argb(255, 255, 255, 0.16f * op), 14.5f * sc, sc);
                    c.DrawText("60", lx, h * 0.64f, 17f * sc, iosYellow, true, 1, 1, false);
                    c.DrawText(arLabel, lx, h * 0.84f, 16f * sc, whiteSoft, true, 1, 1, false);

                    // Top-center red iOS recording timer pill inside viewport
                    DrawRecTimerPill(c, viewX + viewW * 0.5f, 32f * sc, shortTimer, false, recRed, white, sc, op);
                }
                else if (isLive)
                {
                    string resShort = FormatShortResolutionLabel(w, h, iosStyle: true);
                    DrawSignalBars(c, lx, h * 0.20f, 24f * sc, 16f * sc, white, sc);
                    DrawBadge(c, lx, h * 0.46f, 54f * sc, 28f * sc, resShort, white, Argb(255, 255, 255, 0.16f * op), 14.5f * sc, sc);
                    DrawAudioMeterBars(c, lx - 16f * sc, h * 0.72f, 32f * sc, 14f * sc, op, sc);

                    // Top-left LIVE + timer inside viewport
                    DrawRecTimerPill(c, viewX + 76f * sc, 32f * sc, "LIVE", true, recRed, white, sc, op);
                    DrawBadge(c, viewX + 186f * sc, 32f * sc, 96f * sc, 28f * sc, shortTimer, white, pillBg, 14.5f * sc, sc);
                }
                else
                {
                    DrawIosFlashIcon(c, lx, h * 0.16f, 13f * sc, white, sc);
                    DrawIosLivePhotoIcon(c, lx, h * 0.35f, 12f * sc, iosYellow, sc);
                    DrawBadge(c, lx, h * 0.54f, 54f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.16f * op), 14.5f * sc, sc);
                    c.DrawText(FormatFNumber(s.FNumber).ToLowerInvariant(), lx, h * 0.72f, 17f * sc, white, true, 1, 1, false);
                    c.DrawText(arLabel, lx, h * 0.87f, 16.5f * sc, whiteSoft, true, 1, 1, false);
                }

                DrawIosZoomPills(c, viewX + viewW - 36f * sc, h * 0.5f, zoomLabels, activeZoomIdx, pillBg, white, iosYellow, sc, false);

                c.FillRect(w - rightBarW, 0, rightBarW, h, barBg);
                float modeX = w - rightBarW + 44f * sc;
                if (isLive)
                {
                    c.DrawText("VIDEO", modeX, h * 0.34f, 15.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("LIVE", modeX, h * 0.50f, 17.5f * sc, recRed, true, 1, 1, false);
                    c.DrawText("PHOTO", modeX, h * 0.66f, 15.5f * sc, whiteSoft, true, 1, 1, false);
                }
                else
                {
                    c.DrawText("VIDEO", modeX, h * 0.34f, isRec ? 17.0f * sc : 15.5f * sc, isRec ? iosYellow : whiteSoft, true, 1, 1, false);
                    c.DrawText("PHOTO", modeX, h * 0.50f, !isRec && !isPortraitMode ? 17.0f * sc : 15.5f * sc, !isRec && !isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);
                    c.DrawText("PORTRAIT", modeX, h * 0.66f, !isRec && isPortraitMode ? 17.0f * sc : 15.5f * sc, !isRec && isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);
                }

                float shutterX = w - rightBarW + 124f * sc;
                if (isRec || isLive)
                    DrawPhoneVideoShutterButton(c, shutterX, h * 0.5f, 36f * sc, white, recRed, isLive, sc);
                else
                    DrawPhoneShutterButton(c, shutterX, h * 0.5f, 36f * sc, white, false, sc);
                c.FillRect(shutterX - 21f * sc, h * 0.20f - 21f * sc, 42f * sc, 42f * sc, Argb(38, 40, 46, 0.85f * op), 8f * sc);
                c.DrawRect(shutterX - 21f * sc, h * 0.20f - 21f * sc, 42f * sc, 42f * sc, whiteSoft, 1.4f * sc, 8f * sc);
                DrawPhoneFlipIcon(c, shutterX, h * 0.80f, 22f * sc, pillBg, white, sc);
            }
        }

        if (s.ShowHorizon)
            DrawIosLevelCross(c, viewX + viewW * 0.5f, viewY + viewH * 0.5f, s.RollDeg, white, iosYellow, sc);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX * w, viewX + 48f * sc, viewX + viewW - 64f * sc);
            float fy = Math.Clamp(s.FocusUvY * h, viewY + 48f * sc, viewY + viewH - 48f * sc);
            float box = (s.HasTrueEyeLock ? 54f : 68f) * sc;
            c.DrawRect(fx - box * 0.5f, fy - box * 0.5f, box, box, iosYellow, 1.8f * sc);
            float t = 6f * sc;
            c.DrawLine(fx, fy - box * 0.5f, fx, fy - box * 0.5f + t, iosYellow, 1.5f * sc);
            c.DrawLine(fx, fy + box * 0.5f, fx, fy + box * 0.5f - t, iosYellow, 1.5f * sc);
            c.DrawLine(fx - box * 0.5f, fy, fx - box * 0.5f + t, fy, iosYellow, 1.5f * sc);
            c.DrawLine(fx + box * 0.5f, fy, fx + box * 0.5f - t, fy, iosYellow, 1.5f * sc);

            float sunX = fx + box * 0.5f + 18f * sc;
            float evNorm = Math.Clamp(-s.ExposureEv / 2.0f, -1f, 1f);
            float sunY = fy + evNorm * (box * 0.42f);
            c.DrawLine(sunX, fy - box * 0.48f, sunX, fy + box * 0.48f, Argb(255, 214, 10, 0.55f * op), 1.3f * sc);
            c.FillCircle(sunX, sunY, 5.5f * sc, iosYellow);
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, viewX + viewW - 22f * sc, viewY + viewH - 22f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  STYLE 5: ANDROID PRO CAMERA (PIXEL / GALAXY EXPERT RAW — ADAPTIVE)
    // ========================================================================
    private static void RenderAndroidPro(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        bool portrait = h >= w;
        uint white = Argb(248, 250, 252, 0.94f * op);
        uint whiteSoft = Argb(230, 236, 244, 0.54f * op);
        uint accent = Argb(74, 216, 255, 0.96f * op);
        uint proAmber = Argb(255, 196, 64, 0.96f * op);
        uint recRed = Argb(245, 48, 48, 0.98f * op);
        uint barBg = Argb(12, 14, 18, 0.66f * op);
        uint pillBg = Argb(24, 28, 36, 0.72f * op);

        bool isRec = s.CaptureMode == 1;
        bool isLive = s.CaptureMode == 2;
        string shortTimer = FormatShortTimer(s.TimecodeText);

        int activeZoomIdx = s.FocalLengthMm < 20f ? 0 : (s.FocalLengthMm < 38f ? 1 : (s.FocalLengthMm < 75f ? 2 : 3));
        string[] zoomLabels = [".6", "1x", "2", "5"];

        float viewX, viewY, viewW, viewH;

        if (portrait)
        {
            float topBarH = s.ShowTelemetry ? 88f * sc : 0f;
            float botBarH = s.ShowTelemetry ? 236f * sc : 0f;
            viewX = 0f;
            viewY = topBarH;
            viewW = w;
            viewH = MathF.Max(64f, h - topBarH - botBarH);

            if (s.ShowGrid)
                DrawThirdsGrid(c, viewX, viewY, viewW, viewH, Argb(255, 255, 255, 0.22f * op), 1.0f * sc);

            if (s.ShowTelemetry)
            {
                c.FillRect(0, 0, w, topBarH, barBg);
                float ty = topBarH * 0.55f;
                if (isRec)
                {
                    string resTag = FormatShortResolutionLabel(w, h, androidStyle: true);
                    DrawRecTimerPill(c, 82f * sc, ty, $"REC {shortTimer}", true, recRed, white, sc, op);
                    DrawBadge(c, w - 126f * sc, ty, 78f * sc, 28f * sc, $"{resTag} 60", proAmber, Argb(255, 196, 64, 0.16f * op), 14.5f * sc, sc);
                    DrawAudioMeterBars(c, w - 74f * sc, ty - 8f * sc, 48f * sc, 16f * sc, op, sc);
                }
                else if (isLive)
                {
                    DrawRecTimerPill(c, 68f * sc, ty, "LIVE", true, recRed, white, sc, op);
                    c.DrawText(shortTimer, 168f * sc, ty, 17f * sc, white, true, 1, 1, true);
                    DrawAudioMeterBars(c, w - 116f * sc, ty - 8f * sc, 44f * sc, 16f * sc, op, sc);
                    DrawSignalBars(c, w - 42f * sc, ty, 24f * sc, 16f * sc, accent, sc);
                }
                else
                {
                    DrawBadge(c, 54f * sc, ty, 58f * sc, 28f * sc, "PRO", proAmber, Argb(255, 196, 64, 0.16f * op), 15f * sc, sc);
                    DrawBadge(c, 122f * sc, ty, 58f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.14f * op), 15f * sc, sc);
                    DrawBadge(c, 194f * sc, ty, 66f * sc, 28f * sc, "50MP", white, Argb(255, 255, 255, 0.14f * op), 15f * sc, sc);
                    c.DrawText($"{MathF.Round(s.FocalLengthMm):0}mm  {FormatFNumber(s.FNumber)}", w - 26f * sc, ty, 17.5f * sc, whiteSoft, true, 2, 1, true);
                }

                float zoomY = viewY + viewH - 36f * sc;
                DrawIosZoomPills(c, w * 0.5f, zoomY, zoomLabels, activeZoomIdx, pillBg, white, proAmber, sc, true);

                c.FillRect(0, h - botBarH, w, botBarH, barBg);

                float paramY = h - botBarH + 36f * sc;
                string shutter = isRec || isLive ? "1/120" : EstimateShutterSpeed(s.FNumber, s.ExposureEv);
                string evVal = $"{(s.ExposureEv >= 0 ? "+" : "")}{s.ExposureEv:0.1}";
                string isoVal = EstimateIso(s.FNumber, s.ExposureEv).ToString(CultureInfo.InvariantCulture);
                DrawAndroidParamCell(c, w * 0.11f, paramY, "ISO", isoVal, whiteSoft, white, sc);
                DrawAndroidParamCell(c, w * 0.30f, paramY, "SPEED", shutter, whiteSoft, white, sc);
                DrawAndroidParamCell(c, w * 0.50f, paramY, "EV", evVal, whiteSoft, proAmber, sc);
                DrawAndroidParamCell(c, w * 0.70f, paramY, "FOCUS", $"{s.FocusMeters:0.0}m", whiteSoft, accent, sc);
                DrawAndroidParamCell(c, w * 0.89f, paramY, "WB", $"{s.Kelvin}K", whiteSoft, white, sc);

                float modeY = h - botBarH + 92f * sc;
                if (isLive)
                {
                    c.DrawText("PHOTO", w * 0.22f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("VIDEO", w * 0.48f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("LIVE", w * 0.76f, modeY, 18f * sc, recRed, true, 1, 1, false);
                    c.FillRect(w * 0.76f - 20f * sc, modeY + 14f * sc, 40f * sc, 2.8f * sc, recRed, 1.4f * sc);
                }
                else
                {
                    c.DrawText("PORTRAIT", w * 0.18f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("PHOTO", w * 0.42f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("PRO", w * 0.61f, modeY, !isRec ? 18f * sc : 16.5f * sc, !isRec ? proAmber : whiteSoft, true, 1, 1, false);
                    if (!isRec)
                        c.FillRect(w * 0.61f - 18f * sc, modeY + 14f * sc, 36f * sc, 2.8f * sc, proAmber, 1.4f * sc);
                    c.DrawText("VIDEO", w * 0.82f, modeY, isRec ? 18f * sc : 16.5f * sc, isRec ? proAmber : whiteSoft, true, 1, 1, false);
                    if (isRec)
                        c.FillRect(w * 0.82f - 24f * sc, modeY + 14f * sc, 48f * sc, 2.8f * sc, proAmber, 1.4f * sc);
                }

                float shutterY = h - botBarH + 166f * sc;
                if (isRec || isLive)
                    DrawPhoneVideoShutterButton(c, w * 0.5f, shutterY, 35f * sc, white, recRed, isLive, sc);
                else
                    DrawPhoneShutterButton(c, w * 0.5f, shutterY, 35f * sc, white, true, sc);
                c.FillCircle(w * 0.17f, shutterY, 22f * sc, Argb(36, 40, 48, 0.85f * op));
                c.DrawCircle(w * 0.17f, shutterY, 22f * sc, whiteSoft, 1.5f * sc);
                DrawPhoneFlipIcon(c, w * 0.83f, shutterY, 22f * sc, pillBg, white, sc);
            }
        }
        else
        {
            float botStripH = s.ShowTelemetry ? 70f * sc : 0f;
            float rightBarW = s.ShowTelemetry ? 174f * sc : 0f;
            viewX = 0f;
            viewY = 0f;
            viewW = MathF.Max(64f, w - rightBarW);
            viewH = MathF.Max(64f, h - botStripH);

            if (s.ShowGrid)
                DrawThirdsGrid(c, viewX, viewY, viewW, viewH, Argb(255, 255, 255, 0.22f * op), 1.0f * sc);

            if (s.ShowTelemetry)
            {
                float ty = 32f * sc;
                if (isRec)
                {
                    string resTag = FormatShortResolutionLabel(w, h, androidStyle: true);
                    DrawRecTimerPill(c, 92f * sc, ty, $"REC {shortTimer}", true, recRed, white, sc, op);
                    DrawBadge(c, 220f * sc, ty, 78f * sc, 28f * sc, $"{resTag} 60", proAmber, pillBg, 14.5f * sc, sc);
                    DrawAudioMeterBars(c, viewW - 78f * sc, ty - 8f * sc, 56f * sc, 16f * sc, op, sc);
                }
                else if (isLive)
                {
                    DrawRecTimerPill(c, 64f * sc, ty, "LIVE", true, recRed, white, sc, op);
                    DrawBadge(c, 166f * sc, ty, 94f * sc, 28f * sc, shortTimer, white, pillBg, 14.5f * sc, sc);
                    DrawAudioMeterBars(c, viewW - 116f * sc, ty - 8f * sc, 52f * sc, 16f * sc, op, sc);
                    DrawSignalBars(c, viewW - 38f * sc, ty, 24f * sc, 16f * sc, accent, sc);
                }
                else
                {
                    DrawBadge(c, 54f * sc, ty, 58f * sc, 28f * sc, "PRO", proAmber, pillBg, 15f * sc, sc);
                    DrawBadge(c, 120f * sc, ty, 56f * sc, 28f * sc, "RAW", white, pillBg, 15f * sc, sc);
                    DrawBadge(c, 190f * sc, ty, 64f * sc, 28f * sc, "50MP", white, pillBg, 15f * sc, sc);
                }

                c.FillRect(0, h - botStripH, viewW, botStripH, barBg);
                float py = h - botStripH * 0.5f;
                string shutter = isRec || isLive ? "1/120" : EstimateShutterSpeed(s.FNumber, s.ExposureEv);
                string evVal = $"{(s.ExposureEv >= 0 ? "+" : "")}{s.ExposureEv:0.1}";
                string isoVal = EstimateIso(s.FNumber, s.ExposureEv).ToString(CultureInfo.InvariantCulture);
                DrawAndroidParamCell(c, viewW * 0.12f, py, "ISO", isoVal, whiteSoft, white, sc);
                DrawAndroidParamCell(c, viewW * 0.30f, py, "SPEED", shutter, whiteSoft, white, sc);
                DrawAndroidParamCell(c, viewW * 0.48f, py, "APERTURE", FormatFNumber(s.FNumber), whiteSoft, white, sc);
                DrawAndroidParamCell(c, viewW * 0.66f, py, "EV", evVal, whiteSoft, proAmber, sc);
                DrawAndroidParamCell(c, viewW * 0.84f, py, "WB", $"{s.Kelvin}K", whiteSoft, accent, sc);

                DrawIosZoomPills(c, viewW - 38f * sc, viewH * 0.5f, zoomLabels, activeZoomIdx, pillBg, white, proAmber, sc, false);

                c.FillRect(w - rightBarW, 0, rightBarW, h, barBg);
                float modeX = w - rightBarW + 38f * sc;
                if (isLive)
                {
                    c.DrawText("PHOTO", modeX, h * 0.34f, 15f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("LIVE", modeX, h * 0.50f, 17f * sc, recRed, true, 1, 1, false);
                    c.DrawText("VIDEO", modeX, h * 0.66f, 15f * sc, whiteSoft, true, 1, 1, false);
                }
                else
                {
                    c.DrawText("PHOTO", modeX, h * 0.34f, 15f * sc, whiteSoft, true, 1, 1, false);
                    c.DrawText("PRO", modeX, h * 0.50f, !isRec ? 16.5f * sc : 15f * sc, !isRec ? proAmber : whiteSoft, true, 1, 1, false);
                    c.DrawText("VIDEO", modeX, h * 0.66f, isRec ? 16.5f * sc : 15f * sc, isRec ? proAmber : whiteSoft, true, 1, 1, false);
                }

                float shutterX = w - rightBarW + 114f * sc;
                if (isRec || isLive)
                    DrawPhoneVideoShutterButton(c, shutterX, h * 0.5f, 35f * sc, white, recRed, isLive, sc);
                else
                    DrawPhoneShutterButton(c, shutterX, h * 0.5f, 35f * sc, white, true, sc);
                c.FillCircle(shutterX, h * 0.20f, 21f * sc, Argb(36, 40, 48, 0.85f * op));
                c.DrawCircle(shutterX, h * 0.20f, 21f * sc, whiteSoft, 1.5f * sc);
                DrawPhoneFlipIcon(c, shutterX, h * 0.80f, 21f * sc, pillBg, white, sc);
            }
        }

        if (s.ShowHorizon)
            DrawElectronicHorizon(c, viewX + viewW * 0.5f, viewY + viewH * 0.5f, 92f * sc, s.RollDeg, whiteSoft, accent, sc);

        if (s.ShowFocusBox)
        {
            float fx = Math.Clamp(s.FocusUvX * w, viewX + 46f * sc, viewX + viewW - 46f * sc);
            float fy = Math.Clamp(s.FocusUvY * h, viewY + 46f * sc, viewY + viewH - 46f * sc);
            float ringR = (s.HasTrueEyeLock ? 20f : 30f) * sc;
            c.DrawCircle(fx, fy, ringR, accent, 2.0f * sc);
            c.DrawCircle(fx, fy, 3.2f * sc, accent, 1.5f * sc);
            string afText = s.HasTrueEyeLock ? "EYE-AF" : (s.HasEyeAfTrack ? "FACE-AF" : "AF");
            c.DrawText(afText, fx, fy - ringR - 7f * sc, 11f * sc, accent, true, 1, 2, true);
        }

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, viewX + viewW - 22f * sc, viewY + viewH - 22f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  VIDEO (REC) & BROADCAST (LIVE) HELPERS
    // ========================================================================
    private static string FormatShortTimer(string timecode)
    {
        if (string.IsNullOrWhiteSpace(timecode)) return "00:00:00";
        return timecode.Length >= 8 ? timecode[..8] : timecode;
    }

    private static void DrawRecTimerPill(
        IViewfinderCanvas c, float cx, float cy, string text, bool showDot, uint redCol, uint txtCol, float sc, float op)
    {
        float padX = 11f * sc;
        float dotW = showDot ? 14f * sc : 0f;
        float estW = MathF.Max(68f * sc, text.Length * 9.5f * sc + padX * 2f + dotW);
        float pillH = 28f * sc;

        c.FillRect(cx - estW * 0.5f, cy - pillH * 0.5f, estW, pillH, redCol, pillH * 0.5f);
        if (showDot)
        {
            float dotX = cx - estW * 0.5f + padX + 4f * sc;
            c.FillCircle(dotX, cy, 4.2f * sc, Argb(255, 255, 255, 0.96f * op));
            c.DrawText(text, dotX + 10f * sc, cy, 14.5f * sc, txtCol, true, 0, 1, true);
        }
        else
        {
            c.DrawText(text, cx, cy, 15.0f * sc, txtCol, true, 1, 1, true);
        }
    }

    private static void DrawPhoneVideoShutterButton(
        IViewfinderCanvas c, float cx, float cy, float r, uint whiteCol, uint redCol, bool isLive, float sc)
    {
        c.DrawCircle(cx, cy, r, whiteCol, 3.2f * sc);
        if (isLive)
        {
            c.FillCircle(cx, cy, r * 0.72f, redCol);
            float sq = r * 0.44f;
            c.FillRect(cx - sq * 0.5f, cy - sq * 0.5f, sq, sq, whiteCol, 3.5f * sc);
        }
        else
        {
            float sq = r * 0.62f;
            c.FillRect(cx - sq * 0.5f, cy - sq * 0.5f, sq, sq, redCol, 5.5f * sc);
        }
    }

    private static void DrawSignalBars(IViewfinderCanvas c, float cx, float cy, float w, float h, uint col, float sc)
    {
        const int bars = 4;
        float bw = w / (bars * 1.7f);
        float gap = bw * 0.7f;
        float startX = cx - (bars * bw + (bars - 1) * gap) * 0.5f;
        float baseY = cy + h * 0.5f;
        for (int i = 0; i < bars; i++)
        {
            float bh = h * (0.32f + 0.68f * ((i + 1) / (float)bars));
            c.FillRect(startX + i * (bw + gap), baseY - bh, bw, bh, col, 1.2f * sc);
        }
    }

    private static void DrawAudioMeterBars(IViewfinderCanvas c, float x, float y, float w, float h, float op, float sc)
    {
        uint bg = Argb(255, 255, 255, 0.16f * op);
        uint green = Argb(72, 232, 134, 0.92f * op);
        uint amber = Argb(255, 206, 62, 0.94f * op);

        float barH = MathF.Max(3f * sc, (h - 4f * sc) * 0.5f);
        float lFill = w * 0.74f;
        float rFill = w * 0.62f;

        c.FillRect(x, y, w, barH, bg, 1.5f * sc);
        c.FillRect(x, y, lFill, barH, green, 1.5f * sc);
        c.FillRect(x + lFill - 5f * sc, y, 5f * sc, barH, amber, 1.0f * sc);

        float y2 = y + barH + 4f * sc;
        c.FillRect(x, y2, w, barH, bg, 1.5f * sc);
        c.FillRect(x, y2, rFill, barH, green, 1.5f * sc);
    }

    // ========================================================================
    //  SHARED VECTOR HELPERS
    // ========================================================================
    private static void DrawThirdsGrid(IViewfinderCanvas c, float x, float y, float w, float h, uint col, float thick)
    {
        c.DrawLine(x + w / 3f, y, x + w / 3f, y + h, col, thick);
        c.DrawLine(x + w * 2f / 3f, y, x + w * 2f / 3f, y + h, col, thick);
        c.DrawLine(x, y + h / 3f, x + w, y + h / 3f, col, thick);
        c.DrawLine(x, y + h * 2f / 3f, x + w, y + h * 2f / 3f, col, thick);
    }

    private static void DrawCornerBrackets(IViewfinderCanvas c, float x, float y, float w, float h, float len, uint col, float thick)
    {
        float x2 = x + w;
        float y2 = y + h;
        c.DrawLine(x, y, x + len, y, col, thick);
        c.DrawLine(x, y, x, y + len, col, thick);
        c.DrawLine(x2 - len, y, x2, y, col, thick);
        c.DrawLine(x2, y, x2, y + len, col, thick);
        c.DrawLine(x, y2, x + len, y2, col, thick);
        c.DrawLine(x, y2 - len, x, y2, col, thick);
        c.DrawLine(x2 - len, y2, x2, y2, col, thick);
        c.DrawLine(x2, y2 - len, x2, y2, col, thick);
    }

    private static void DrawElectronicHorizon(IViewfinderCanvas c, float cx, float cy, float halfSpan, float rollDeg, uint neutralCol, uint levelCol, float sc)
    {
        bool isLevel = MathF.Abs(rollDeg) <= 1.5f;
        uint barCol = isLevel ? levelCol : neutralCol;

        c.DrawLine(cx - halfSpan - 18f * sc, cy, cx - halfSpan - 6f * sc, cy, neutralCol, 1.5f * sc);
        c.DrawLine(cx + halfSpan + 6f * sc, cy, cx + halfSpan + 18f * sc, cy, neutralCol, 1.5f * sc);

        float rad = Math.Clamp(rollDeg, -45f, 45f) * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        float gap = 14f * sc;

        c.DrawLine(cx - halfSpan * cos, cy - halfSpan * sin, cx - gap * cos, cy - gap * sin, barCol, 2.0f * sc);
        c.DrawLine(cx + gap * cos, cy + gap * sin, cx + halfSpan * cos, cy + halfSpan * sin, barCol, 2.0f * sc);
    }

    private static void DrawIosLevelCross(IViewfinderCanvas c, float cx, float cy, float rollDeg, uint white, uint yellow, float sc)
    {
        float arm = 12f * sc;
        c.DrawLine(cx - arm, cy, cx + arm, cy, white, 1.4f * sc);
        c.DrawLine(cx, cy - arm, cx, cy + arm, white, 1.4f * sc);

        float rad = Math.Clamp(rollDeg, -45f, 45f) * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        c.DrawLine(cx - arm * cos, cy - arm * sin, cx + arm * cos, cy + arm * sin, yellow, 1.8f * sc);
        c.DrawLine(cx + arm * sin, cy - arm * cos, cx - arm * sin, cy + arm * cos, yellow, 1.8f * sc);
    }

    private static void DrawEvScale(IViewfinderCanvas c, float cx, float cy, float width, float ev, uint white, uint accent, float sc)
    {
        float left = cx - width * 0.5f;
        int ticks = 12;
        for (int i = 0; i <= ticks; i++)
        {
            float tx = left + (width * i / ticks);
            bool major = (i % 3 == 0);
            float th = (major ? 10f : 5.5f) * sc;
            c.DrawLine(tx, cy - th * 0.5f, tx, cy + th * 0.5f, white, (major ? 1.6f : 1.1f) * sc);
        }

        float norm = Math.Clamp(ev / 2.0f, -1f, 1f);
        float mx = cx + norm * (width * 0.5f);
        c.FillRect(mx - 2.5f * sc, cy + 7f * sc, 5f * sc, 7f * sc, accent, 1f * sc);
    }

    private static void DrawBadge(IViewfinderCanvas c, float cx, float cy, float w, float h, string text, uint textCol, uint bgCol, float fontSize, float sc)
    {
        c.FillRect(cx - w * 0.5f, cy - h * 0.5f, w, h, bgCol, 4f * sc);
        c.DrawRect(cx - w * 0.5f, cy - h * 0.5f, w, h, textCol, 1.1f * sc, 4f * sc);
        c.DrawText(text, cx, cy, fontSize, textCol, true, 1, 1, true);
    }

    private static void DrawBatteryIcon(IViewfinderCanvas c, float x, float cy, float w, float h, float level, uint borderCol, uint fillCol, float sc)
    {
        float y = cy - h * 0.5f;
        c.DrawRect(x, y, w, h, borderCol, 1.5f * sc, 2.5f * sc);
        c.FillRect(x + w + 1f * sc, cy - h * 0.25f, 3.2f * sc, h * 0.5f, borderCol, 1f * sc);
        float pad = 2.6f * sc;
        float fillW = MathF.Max(2f * sc, (w - pad * 2f) * Math.Clamp(level, 0.05f, 1f));
        c.FillRect(x + pad, y + pad, fillW, h - pad * 2f, fillCol, 1f * sc);
    }

    private static void DrawRetroDateStamp(IViewfinderCanvas c, float rightX, float botY, string dateText, float sc, float op)
    {
        uint glow = Argb(255, 84, 18, 0.35f * op);
        uint orange = Argb(255, 118, 36, 0.92f * op);
        c.DrawText(dateText, rightX + 1.5f * sc, botY + 1.5f * sc, 21f * sc, glow, true, 2, 2, true);
        c.DrawText(dateText, rightX, botY, 21f * sc, orange, true, 2, 2, true);
    }

    private static void DrawIosFlashIcon(IViewfinderCanvas c, float cx, float cy, float r, uint col, float sc)
    {
        c.DrawCircle(cx, cy, r, col, 1.4f * sc);
        c.DrawLine(cx + 1.5f * sc, cy - r * 0.55f, cx - 3f * sc, cy + 0.5f * sc, col, 1.6f * sc);
        c.DrawLine(cx - 3f * sc, cy + 0.5f * sc, cx + 2.5f * sc, cy + 0.5f * sc, col, 1.6f * sc);
        c.DrawLine(cx + 2.5f * sc, cy + 0.5f * sc, cx - 1.5f * sc, cy + r * 0.55f, col, 1.6f * sc);
    }

    private static void DrawIosLivePhotoIcon(IViewfinderCanvas c, float cx, float cy, float r, uint col, float sc)
    {
        c.DrawCircle(cx, cy, r, col, 1.3f * sc);
        c.DrawCircle(cx, cy, r * 0.62f, col, 1.3f * sc);
        c.DrawCircle(cx, cy, r * 0.25f, col, 1.4f * sc);
    }

    private static void DrawIosZoomPills(IViewfinderCanvas c, float cx, float cy, string[] labels, int activeIdx, uint pillBg, uint white, uint accent, float sc, bool horizontal)
    {
        float step = 48f * sc;
        float pillH = 44f * sc;
        float halfH = pillH * 0.5f;
        float total = step * labels.Length + 10f * sc;
        if (horizontal)
            c.FillRect(cx - total * 0.5f, cy - halfH, total, pillH, pillBg, halfH);
        else
            c.FillRect(cx - halfH, cy - total * 0.5f, pillH, total, pillBg, halfH);

        for (int i = 0; i < labels.Length; i++)
        {
            float offset = (i - (labels.Length - 1) * 0.5f) * step;
            float px = horizontal ? cx + offset : cx;
            float py = horizontal ? cy : cy + offset;
            bool isAct = i == activeIdx;
            if (isAct)
                c.FillCircle(px, py, 18.5f * sc, Argb(0, 0, 0, 0.55f));
            c.DrawText(labels[i], px, py, (isAct ? 17.5f : 15.5f) * sc, isAct ? accent : white, isAct, 1, 1, false);
        }
    }

    private static void DrawPhoneShutterButton(IViewfinderCanvas c, float cx, float cy, float r, uint white, bool androidStyle, float sc)
    {
        c.DrawCircle(cx, cy, r, white, 3.2f * sc);
        c.FillCircle(cx, cy, r * 0.80f, white);
        if (androidStyle)
            c.DrawCircle(cx, cy, r * 0.58f, Argb(24, 28, 36, 0.24f), 1.4f * sc);
    }

    private static void DrawPhoneFlipIcon(IViewfinderCanvas c, float cx, float cy, float r, uint bg, uint white, float sc)
    {
        c.FillCircle(cx, cy, r, bg);
        c.DrawCircle(cx, cy, r * 0.46f, white, 1.7f * sc);
        c.DrawLine(cx - r * 0.46f - 3.5f * sc, cy - 2f * sc, cx - r * 0.46f, cy + 3f * sc, white, 1.5f * sc);
        c.DrawLine(cx + r * 0.46f + 3.5f * sc, cy + 2f * sc, cx + r * 0.46f, cy - 3f * sc, white, 1.5f * sc);
    }

    private static void DrawAndroidParamCell(IViewfinderCanvas c, float cx, float cy, string label, string value, uint labelCol, uint valCol, float sc)
    {
        c.DrawText(label, cx, cy - 13f * sc, 13f * sc, labelCol, true, 1, 1, false);
        c.DrawText(value, cx, cy + 11f * sc, 17.5f * sc, valCol, true, 1, 1, true);
    }

    private static string FormatCinemaResolutionLabel(float w, float h)
    {
        float longEdge = MathF.Max(w, h);
        return longEdge switch
        {
            >= 7000f => "8K DCI",
            >= 3600f => "4K DCI",
            >= 2400f => "2K QHD",
            _ => "FHD 1080p",
        };
    }

    private static string FormatShortResolutionLabel(float w, float h, bool androidStyle = false, bool iosStyle = false)
    {
        float longEdge = MathF.Max(w, h);
        if (androidStyle)
        {
            return longEdge switch
            {
                >= 7000f => "8K",
                >= 3600f => "UHD",
                >= 2400f => "QHD",
                _ => "FHD",
            };
        }
        return longEdge switch
        {
            >= 7000f => "8K",
            >= 3600f => "4K",
            >= 2400f => "2K",
            _ => iosStyle ? "HD" : "FHD",
        };
    }

    private static string FormatFNumber(float f)
        => $"F{f.ToString("0.0", CultureInfo.InvariantCulture)}";

    private static string FormatAspectRatioLabel(float w, float h)
    {
        float ar = w / MathF.Max(h, 1f);
        if (MathF.Abs(ar - 1f) < 0.04f)
            return "1:1";

        if (w >= h)
        {
            return ar switch
            {
                >= 2.20f => "21:9",
                >= 1.70f => "16:9",
                >= 1.56f => "16:10",
                >= 1.42f => "3:2",
                >= 1.28f => "4:3",
                >= 1.18f => "5:4",
                _ => $"{ar.ToString("0.0", CultureInfo.InvariantCulture)}:1",
            };
        }

        float inv = h / MathF.Max(w, 1f);
        return inv switch
        {
            >= 2.20f => "9:21",
            >= 1.70f => "9:16",
            >= 1.56f => "10:16",
            >= 1.42f => "2:3",
            >= 1.28f => "3:4",
            >= 1.18f => "4:5",
            _ => $"1:{inv.ToString("0.0", CultureInfo.InvariantCulture)}",
        };
    }

    private static string EstimateShutterSpeed(float fNumber, float ev)
    {
        float stops = Math.Clamp(6.5f - (fNumber - 1.4f) * 0.45f - ev * 0.8f, 3f, 11f);
        int denom = stops switch
        {
            < 4.0f => 30,
            < 5.0f => 60,
            < 6.0f => 125,
            < 7.0f => 250,
            < 8.0f => 500,
            < 9.0f => 1000,
            < 10.0f => 2000,
            _ => 4000,
        };
        return $"1/{denom}";
    }

    private static int EstimateIso(float fNumber, float ev, bool film35mm = false)
    {
        // Auto-ISO response to exposure push (+EV) and stopped-down aperture (f/5.6..f/16)
        float fStops = MathF.Max(0f, MathF.Log2(MathF.Max(fNumber, 1.4f) / 2.8f) * 1.15f);
        float evPush = MathF.Max(0f, ev * 1.35f);
        float totalStops = (film35mm ? 2.0f : 0.0f) + fStops + evPush;
        if (film35mm && ev < -0.35f)
            totalStops = MathF.Max(0f, totalStops + ev * 1.1f);

        if (film35mm)
        {
            return totalStops switch
            {
                < 0.6f => 100,
                < 1.5f => 200,
                < 2.6f => 400,
                < 3.6f => 800,
                < 4.6f => 1600,
                _      => 3200,
            };
        }

        return totalStops switch
        {
            < 0.45f => 100,
            < 0.95f => 160,
            < 1.55f => 200,
            < 2.45f => 400,
            < 3.45f => 800,
            < 4.45f => 1600,
            < 5.45f => 3200,
            _       => 6400,
        };
    }

    // ========================================================================
    //  STYLE 6: INSTAGRAM LIVE (BROADCAST HUD + EDITABLE CHAT & AVATAR)
    // ========================================================================
    private static void RenderInstagramLive(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float pad = 26f * sc;
        float topY = 28f * sc;

        if (s.ShowGrid)
            DrawThirdsGrid(c, pad, topY + 64f * sc, w - pad * 2f, h - (topY + 148f * sc), Argb(255, 255, 255, 0.16f * op), 1.0f * sc);

        // Top subtle readability scrim
        c.FillRect(0f, 0f, w, 92f * sc, Argb(0, 0, 0, 0.22f * op), 0f);

        bool isCreator = (s.CaptureMode == 1);
        string liveMmSs = (s.TimecodeText != null && s.TimecodeText.Length >= 8) ? s.TimecodeText.Substring(3, 5) : "00:00";
        string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "lumia_live" : s.CameraLabel.Trim();
        string viewers = string.IsNullOrWhiteSpace(s.LiveViewers) ? "1.4K" : s.LiveViewers.Trim();

        float avR = 21f * sc;
        float avCy = topY + avR;
        float pillH = 30f * sc;
        float pillY = avCy - pillH * 0.5f;

        if (isCreator)
        {
            // Creator (Host) PoV Top-Left: [LIVE] + [MM:SS] + [Eye Viewers]
            float liveW = 58f * sc;
            c.FillRect(pad, pillY, liveW, pillH, Argb(225, 42, 108, 0.96f * op), 6f * sc);
            c.DrawText("LIVE", pad + liveW * 0.5f, avCy, 15f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

            float tmX = pad + liveW + 8f * sc;
            float tmW = 68f * sc;
            c.FillRect(tmX, pillY, tmW, pillH, Argb(14, 16, 22, 0.58f * op), 6f * sc);
            c.DrawText(liveMmSs, tmX + tmW * 0.5f, avCy, 15f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: true);

            float vwX = tmX + tmW + 8f * sc;
            float vwW = MathF.Max(74f * sc, (viewers.Length * 9.5f + 38f) * sc);
            c.FillRect(vwX, pillY, vwW, pillH, Argb(14, 16, 22, 0.58f * op), 6f * sc);
            float eyeCx = vwX + 17f * sc;
            c.DrawCircle(eyeCx, avCy, 4.2f * sc, Argb(255, 255, 255, 0.92f * op), 1.5f * sc);
            c.FillCircle(eyeCx, avCy, 1.8f * sc, Argb(255, 255, 255, 0.95f * op));
            c.DrawText(viewers, vwX + 28f * sc, avCy, 15.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

            // Creator (Host) PoV Top-Right: [End] pill
            float endW = 60f * sc;
            float endX = w - pad - endW;
            c.FillRect(endX, pillY, endW, pillH, Argb(14, 16, 22, 0.58f * op), pillH * 0.5f);
            c.DrawText("End", endX + endW * 0.5f, avCy, 15.5f * sc, Argb(255, 112, 150, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }
        else
        {
            // Viewer PoV Top-Left: Host Circular Avatar with Instagram Magenta-Orange Ring + @handle + Verified Tick
            float avCx = pad + avR;
            c.FillCircle(avCx, avCy, avR + 2.8f * sc, Argb(225, 48, 108, 0.96f * op));
            c.DrawCircle(avCx, avCy, avR + 2.8f * sc, Argb(248, 142, 48, 0.85f * op), 1.8f * sc);
            c.FillCircle(avCx, avCy, avR, Argb(24, 28, 38, 0.95f * op));

            if (!c.DrawCircleImage(s.LiveAvatarFullPath, avCx, avCy, avR - 1f * sc, op))
            {
                string initial = handle.TrimStart('@');
                initial = initial.Length > 0 ? initial[..1].ToUpperInvariant() : "L";
                c.DrawText(initial, avCx, avCy, 19f * sc, Argb(255, 255, 255, 0.95f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
            }

            float nameX = avCx + avR + 12f * sc;
            float nameFont = 19f * sc;
            c.DrawText(handle, nameX + 1.2f * sc, avCy + 1.2f * sc, nameFont, Argb(0, 0, 0, 0.45f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
            c.DrawText(handle, nameX, avCy, nameFont, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

            // Verified blue checkmark badge
            float badgeX = nameX + EstimateProportionalWidth(handle, nameFont, bold: true) + 14f * sc;
            float badgeR = 8.5f * sc;
            c.FillCircle(badgeX, avCy, badgeR, Argb(56, 151, 240, 0.96f * op));
            c.DrawLine(badgeX - 3.6f * sc, avCy + 0.2f * sc, badgeX - 1.0f * sc, avCy + 3.0f * sc, Argb(255, 255, 255, 0.98f * op), 1.8f * sc);
            c.DrawLine(badgeX - 1.0f * sc, avCy + 3.0f * sc, badgeX + 4.0f * sc, avCy - 2.8f * sc, Argb(255, 255, 255, 0.98f * op), 1.8f * sc);

            // Viewer PoV Top-Right: [LIVE] magenta pill + [Eye + Viewers] dark glass pill + [X] close
            float closeX = w - pad - 10f * sc;
            float closeS = 7.5f * sc;
            c.DrawLine(closeX - closeS, avCy - closeS, closeX + closeS, avCy + closeS, Argb(255, 255, 255, 0.90f * op), 2.2f * sc);
            c.DrawLine(closeX + closeS, avCy - closeS, closeX - closeS, avCy + closeS, Argb(255, 255, 255, 0.90f * op), 2.2f * sc);

            float viewW = MathF.Max(74f * sc, (viewers.Length * 9.5f + 38f) * sc);
            float viewX = closeX - closeS - 14f * sc - viewW;
            c.FillRect(viewX, pillY, viewW, pillH, Argb(14, 16, 22, 0.58f * op), 6f * sc);
            float eyeCx = viewX + 17f * sc;
            c.DrawCircle(eyeCx, avCy, 4.2f * sc, Argb(255, 255, 255, 0.92f * op), 1.5f * sc);
            c.FillCircle(eyeCx, avCy, 1.8f * sc, Argb(255, 255, 255, 0.95f * op));
            c.DrawText(viewers, viewX + 28f * sc, avCy, 15.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

            float liveW = 58f * sc;
            float liveX = viewX - 8f * sc - liveW;
            c.FillRect(liveX, pillY, liveW, pillH, Argb(225, 42, 108, 0.96f * op), 6f * sc);
            c.DrawText("LIVE", liveX + liveW * 0.5f, avCy, 15f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }

        // Bottom bar
        float barH = 44f * sc;
        float barY = h - pad - barH;
        float btnR = 20f * sc;
        float btnCy = barY + barH * 0.5f;
        float b3Cx = w - pad - btnR;
        float b2Cx = b3Cx - btnR * 2f - 10f * sc;
        float b1Cx = b2Cx - btnR * 2f - 10f * sc;

        float inpW = MathF.Max(140f * sc, (b1Cx - btnR - 14f * sc) - pad);
        c.FillRect(pad, barY, inpW, barH, Argb(12, 14, 20, 0.42f * op), barH * 0.5f);
        c.DrawRect(pad, barY, inpW, barH, Argb(255, 255, 255, 0.34f * op), 1.3f * sc, barH * 0.5f);
        c.DrawText("Comment", pad + 18f * sc, btnCy, 16.5f * sc, Argb(255, 255, 255, 0.72f * op), bold: false, alignH: 0, alignV: 1, monospace: false);

        if (isCreator)
        {
            // Creator (Host) Bottom Controls: [Mic] [Flip Cam] [Effects Sparkle]
            c.FillCircle(b1Cx, btnCy, btnR, Argb(12, 14, 20, 0.48f * op));
            c.DrawCircle(b1Cx, btnCy, btnR, Argb(255, 255, 255, 0.25f * op), 1.2f * sc);
            DrawVectorMicIcon(c, b1Cx, btnCy, 8.5f * sc, Argb(255, 255, 255, 0.94f * op), 1.7f * sc);

            c.FillCircle(b2Cx, btnCy, btnR, Argb(12, 14, 20, 0.48f * op));
            c.DrawCircle(b2Cx, btnCy, btnR, Argb(255, 255, 255, 0.25f * op), 1.2f * sc);
            DrawVectorFlipIcon(c, b2Cx, btnCy, 8.5f * sc, Argb(255, 255, 255, 0.94f * op), 1.7f * sc);

            c.FillCircle(b3Cx, btnCy, btnR, Argb(12, 14, 20, 0.48f * op));
            c.DrawCircle(b3Cx, btnCy, btnR, Argb(255, 255, 255, 0.25f * op), 1.2f * sc);
            DrawVectorSparkleIcon(c, b3Cx, btnCy, 9.0f * sc, Argb(255, 255, 255, 0.96f * op), 1.7f * sc);
        }
        else
        {
            // Viewer Bottom Controls: [?] [Share] [Heart] + floating translucent hearts
            c.FillCircle(b1Cx, btnCy, btnR, Argb(12, 14, 20, 0.44f * op));
            c.DrawCircle(b1Cx, btnCy, btnR, Argb(255, 255, 255, 0.25f * op), 1.2f * sc);
            c.DrawText("?", b1Cx, btnCy, 19f * sc, Argb(255, 255, 255, 0.94f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

            c.FillCircle(b2Cx, btnCy, btnR, Argb(12, 14, 20, 0.44f * op));
            c.DrawCircle(b2Cx, btnCy, btnR, Argb(255, 255, 255, 0.25f * op), 1.2f * sc);
            DrawVectorShareIcon(c, b2Cx, btnCy, 8.5f * sc, Argb(255, 255, 255, 0.94f * op), 1.8f * sc);

            c.FillCircle(b3Cx, btnCy, btnR, Argb(12, 14, 20, 0.44f * op));
            c.DrawCircle(b3Cx, btnCy, btnR, Argb(255, 86, 128, 0.55f * op), 1.3f * sc);
            DrawVectorHeart(c, b3Cx, btnCy, 9.5f * sc, Argb(255, 68, 114, 0.96f * op));

            DrawVectorHeart(c, b3Cx - 4f * sc, barY - 24f * sc, 7.5f * sc, Argb(255, 64, 112, 0.82f * op));
            DrawVectorHeart(c, b3Cx + 6f * sc, barY - 52f * sc, 6.2f * sc, Argb(255, 112, 148, 0.62f * op));
            DrawVectorHeart(c, b3Cx - 5f * sc, barY - 78f * sc, 5.0f * sc, Argb(255, 148, 178, 0.40f * op));
        }

        // Editable Live Chat Feed (0..10 comments, gated by ShowTelemetry)
        if (s.ShowTelemetry && s.LiveMaxComments > 0 && s.LiveComments is { Count: > 0 })
        {
            DrawSocialLiveChatFeed(c, s.LiveComments, s.LiveMaxComments, pad, barY - 16f * sc, w * 0.72f, sc, op, isTikTok: false);
        }
    }

    // ========================================================================
    //  STYLE 7: TIKTOK LIVE (BROADCAST HUD + EDITABLE CHAT & AVATAR)
    // ========================================================================
    private static void RenderTikTokLive(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float chatSc = sc;
        sc *= 1.15f;
        float pad = 24f * sc;
        float topY = 26f * sc;

        if (s.ShowGrid)
            DrawThirdsGrid(c, pad, topY + 76f * sc, w - pad * 2f, h - (topY + 158f * sc), Argb(255, 255, 255, 0.16f * op), 1.0f * sc);

        bool isCreator = (s.CaptureMode == 1);
        string liveMmSs = (s.TimecodeText != null && s.TimecodeText.Length >= 8) ? s.TimecodeText.Substring(3, 5) : "00:00";

        // Top-Left: Dark pill [Avatar | Host Name + Likes (+ Timer in Creator PoV) | Pink Follow (Viewer PoV only)]
        float hostPillH = 44f * sc;
        float avR = 18f * sc;
        float avCx = pad + 5f * sc + avR;
        float avCy = topY + hostPillH * 0.5f;

        string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "lumia_live" : s.CameraLabel.Trim();
        string likes  = string.IsNullOrWhiteSpace(s.LiveLikes)   ? "12.4K"      : s.LiveLikes.Trim();
        string subTxt = isCreator ? $"{likes} · {liveMmSs}" : likes;
        float nameW   = MathF.Max(82f * sc, MathF.Min(MathF.Max(EstimateProportionalWidth(handle, 15.5f * sc, true), EstimateProportionalWidth(subTxt, 12.5f * sc, false) + 16f * sc), 185f * sc));
        float followW = isCreator ? 0f : 68f * sc;
        float hostPillW = (avR * 2f) + 18f * sc + nameW + (isCreator ? 12f * sc : (10f * sc + followW + 8f * sc));

        c.FillRect(pad, topY, hostPillW, hostPillH, Argb(12, 14, 20, 0.56f * op), hostPillH * 0.5f);

        // Avatar circle with TikTok pink ring
        c.FillCircle(avCx, avCy, avR + 1.8f * sc, Argb(254, 44, 85, 0.96f * op));
        c.FillCircle(avCx, avCy, avR, Argb(24, 28, 38, 0.95f * op));
        if (!c.DrawCircleImage(s.LiveAvatarFullPath, avCx, avCy, avR - 1f * sc, op))
        {
            string initial = handle.TrimStart('@');
            initial = initial.Length > 0 ? initial[..1].ToUpperInvariant() : "L";
            c.DrawText(initial, avCx, avCy, 16.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }

        float textX = avCx + avR + 9f * sc;
        c.DrawText(handle, textX, topY + 13.5f * sc, 15.5f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
        DrawVectorHeart(c, textX + 5f * sc, topY + 31f * sc, 4.5f * sc, Argb(254, 44, 85, 0.95f * op));
        c.DrawText(subTxt, textX + 14f * sc, topY + 31f * sc, 12.5f * sc, Argb(230, 236, 245, 0.88f * op), bold: false, alignH: 0, alignV: 1, monospace: false);

        if (!isCreator)
        {
            // Signature TikTok Pink-Red Follow pill (Viewer PoV)
            float flH = 30f * sc;
            float flX = pad + hostPillW - followW - 7f * sc;
            float flY = avCy - flH * 0.5f;
            c.FillRect(flX, flY, followW, flH, Argb(254, 44, 85, 0.96f * op), flH * 0.5f);
            c.DrawText("Follow", flX + followW * 0.5f, avCy, 14f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

            // Under Top-Left: Subtle amber-gold [★ Top LIVE] pill badge
            float rankY = topY + hostPillH + 8f * sc;
            float rankH = 24f * sc;
            float rankW = 94f * sc;
            c.FillRect(pad, rankY, rankW, rankH, Argb(12, 14, 20, 0.48f * op), rankH * 0.5f);
            c.FillCircle(pad + 13f * sc, rankY + rankH * 0.5f, 4.2f * sc, Argb(255, 204, 78, 0.96f * op));
            c.DrawText("Top LIVE", pad + 23f * sc, rankY + rankH * 0.5f, 13f * sc, Argb(255, 218, 122, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
        }

        // Top-Right: Viewer count pill + [Power] (Creator) or [X] (Viewer)
        float rightEndCx = w - pad - 15f * sc;
        if (isCreator)
        {
            float pwrR = 15f * sc;
            c.FillCircle(rightEndCx, avCy, pwrR, Argb(12, 14, 20, 0.56f * op));
            DrawVectorPowerIcon(c, rightEndCx, avCy, 7.2f * sc, Argb(254, 62, 98, 0.98f * op), 2.0f * sc);
        }
        else
        {
            float closeS = 7.5f * sc;
            c.DrawLine(rightEndCx - closeS, avCy - closeS, rightEndCx + closeS, avCy + closeS, Argb(255, 255, 255, 0.90f * op), 2.2f * sc);
            c.DrawLine(rightEndCx + closeS, avCy - closeS, rightEndCx - closeS, avCy + closeS, Argb(255, 255, 255, 0.90f * op), 2.2f * sc);
        }

        string viewers = string.IsNullOrWhiteSpace(s.LiveViewers) ? "2.8K" : s.LiveViewers.Trim();
        float vpH = 30f * sc;
        float vpW = MathF.Max(66f * sc, (viewers.Length * 9.5f + 26f) * sc);
        float vpX = rightEndCx - 16f * sc - 10f * sc - vpW;
        c.FillRect(vpX, avCy - vpH * 0.5f, vpW, vpH, Argb(12, 14, 20, 0.52f * op), vpH * 0.5f);
        c.DrawText(viewers, vpX + vpW * 0.5f, avCy, 15f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

        // Bottom bar
        float barH = 42f * sc;
        float barY = h - pad - barH;
        float btnR = 20f * sc;
        float btnCy = barY + barH * 0.5f;
        float b3Cx = w - pad - btnR;
        float b2Cx = b3Cx - btnR * 2f - 10f * sc;
        float b1Cx = b2Cx - btnR * 2f - 10f * sc;

        float inpW = MathF.Max(140f * sc, (b1Cx - btnR - 12f * sc) - pad);
        c.FillRect(pad, barY, inpW, barH, Argb(12, 14, 20, 0.50f * op), barH * 0.5f);
        c.DrawText(isCreator ? "Comment..." : "Add comment...", pad + 18f * sc, btnCy, 16f * sc, Argb(255, 255, 255, 0.72f * op), bold: false, alignH: 0, alignV: 1, monospace: false);

        if (isCreator)
        {
            // Creator (Host) Bottom Controls: [Flip] [FX Sparkle] [More ...]
            c.FillCircle(b1Cx, btnCy, btnR, Argb(12, 14, 20, 0.54f * op));
            DrawVectorFlipIcon(c, b1Cx, btnCy, 8.5f * sc, Argb(255, 255, 255, 0.94f * op), 1.8f * sc);

            c.FillCircle(b2Cx, btnCy, btnR, Argb(12, 14, 20, 0.54f * op));
            DrawVectorSparkleIcon(c, b2Cx, btnCy, 9.0f * sc, Argb(255, 214, 102, 0.96f * op), 1.8f * sc);

            c.FillCircle(b3Cx, btnCy, btnR, Argb(12, 14, 20, 0.54f * op));
            c.FillCircle(b3Cx - 6f * sc, btnCy, 2.2f * sc, Argb(255, 255, 255, 0.94f * op));
            c.FillCircle(b3Cx,           btnCy, 2.2f * sc, Argb(255, 255, 255, 0.94f * op));
            c.FillCircle(b3Cx + 6f * sc, btnCy, 2.2f * sc, Argb(255, 255, 255, 0.94f * op));
        }
        else
        {
            // Viewer Bottom Controls: [Gift] [Share] [Pink Heart]
            c.FillCircle(b1Cx, btnCy, btnR, Argb(12, 14, 20, 0.52f * op));
            DrawVectorGiftIcon(c, b1Cx, btnCy, 9f * sc, Argb(255, 108, 148, 0.96f * op), Argb(255, 214, 102, 0.96f * op));

            c.FillCircle(b2Cx, btnCy, btnR, Argb(12, 14, 20, 0.52f * op));
            DrawVectorShareIcon(c, b2Cx, btnCy, 8.5f * sc, Argb(255, 255, 255, 0.94f * op), 1.8f * sc);

            c.FillCircle(b3Cx, btnCy, btnR, Argb(254, 44, 85, 0.94f * op));
            DrawVectorHeart(c, b3Cx, btnCy, 9f * sc, Argb(255, 255, 255, 0.98f * op));
        }

        // Editable Live Chat Feed (0..10 comments, gated by ShowTelemetry)
        if (s.ShowTelemetry && s.LiveMaxComments > 0 && s.LiveComments is { Count: > 0 })
        {
            DrawSocialLiveChatFeed(c, s.LiveComments, s.LiveMaxComments, pad, barY - 16f * sc, w * 0.74f, chatSc, op, isTikTok: true);
        }
    }

    // ========================================================================
    //  STYLE 8: YOUTUBE LIVE (OPSI 1 — PLAYER OVERLAY + VIEWER / CREATOR POV)
    // ========================================================================
    private static void RenderYouTubeLive(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float chatSc = sc;
        sc *= 1.12f;
        float pad = 26f * sc;
        float topY = 24f * sc;
        bool isCreator = (s.CaptureMode == 1);
        string liveMmSs = (s.TimecodeText != null && s.TimecodeText.Length >= 8) ? s.TimecodeText.Substring(3, 5) : "00:00";
        string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "lumia_live" : s.CameraLabel.Trim();
        string viewers = string.IsNullOrWhiteSpace(s.LiveViewers) ? "1.4K" : s.LiveViewers.Trim();

        if (s.ShowGrid)
            DrawThirdsGrid(c, pad, topY + 62f * sc, w - pad * 2f, h - (topY + 138f * sc), Argb(255, 255, 255, 0.16f * op), 1.0f * sc);

        // Subtle top & bottom gradient scrims (authentic YouTube player chrome)
        DrawVerticalGradientScrim(c, 0f, 0f, w, 108f * sc, 0, 0, 0, 0.36f * op, topToBottom: true);
        DrawVerticalGradientScrim(c, 0f, h - 110f * sc, w, 110f * sc, 0, 0, 0, 0.44f * op, topToBottom: false);

        // Top-Left: Circular Channel Avatar + Name + [Subscribe] (Viewer) or [MM:SS] (Creator)
        float avR = 20f * sc;
        float avCx = pad + avR;
        float avCy = topY + avR;
        c.FillCircle(avCx, avCy, avR + 2.0f * sc, Argb(255, 0, 51, 0.94f * op));
        c.FillCircle(avCx, avCy, avR, Argb(24, 28, 38, 0.95f * op));
        if (!c.DrawCircleImage(s.LiveAvatarFullPath, avCx, avCy, avR - 1f * sc, op))
        {
            string initial = handle.TrimStart('@');
            initial = initial.Length > 0 ? initial[..1].ToUpperInvariant() : "L";
            c.DrawText(initial, avCx, avCy, 18.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }

        float nameX = avCx + avR + 11f * sc;
        float nameFont = 18.5f * sc;
        c.DrawText(handle, nameX + 1.1f * sc, avCy + 1.1f * sc, nameFont, Argb(0, 0, 0, 0.50f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
        c.DrawText(handle, nameX, avCy, nameFont, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        float afterNameX = nameX + EstimateProportionalWidth(handle, nameFont, bold: true) + 12f * sc;
        float pillH = 28f * sc;
        float pillY = avCy - pillH * 0.5f;
        if (isCreator)
        {
            float tmW = 68f * sc;
            c.FillRect(afterNameX, pillY, tmW, pillH, Argb(14, 16, 22, 0.62f * op), 6f * sc);
            c.DrawText(liveMmSs, afterNameX + tmW * 0.5f, avCy, 14.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: true);
        }
        else
        {
            float subW = 92f * sc;
            c.FillRect(afterNameX, pillY, subW, pillH, Argb(255, 255, 255, 0.95f * op), pillH * 0.5f);
            c.DrawText("Subscribe", afterNameX + subW * 0.5f, avCy, 14f * sc, Argb(15, 15, 18, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }

        // Top-Right: [● LIVE] red badge + [Eye Viewers] pill (+ [End] pill in Creator PoV)
        float rightCursor = w - pad;
        if (isCreator)
        {
            float endW = 92f * sc;
            rightCursor -= endW;
            c.FillRect(rightCursor, pillY, endW, pillH, Argb(220, 32, 48, 0.94f * op), 6f * sc);
            c.DrawText("End Stream", rightCursor + endW * 0.5f, avCy, 13.5f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
            rightCursor -= 8f * sc;
        }

        float viewW = MathF.Max(74f * sc, (viewers.Length * 9.5f + 38f) * sc);
        rightCursor -= viewW;
        c.FillRect(rightCursor, pillY, viewW, pillH, Argb(14, 16, 22, 0.62f * op), 6f * sc);
        float eyeCx = rightCursor + 17f * sc;
        c.DrawCircle(eyeCx, avCy, 4.2f * sc, Argb(255, 255, 255, 0.92f * op), 1.5f * sc);
        c.FillCircle(eyeCx, avCy, 1.8f * sc, Argb(255, 255, 255, 0.95f * op));
        c.DrawText(viewers, rightCursor + 28f * sc, avCy, 15f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        float liveW = 68f * sc;
        rightCursor -= (8f * sc + liveW);
        c.FillRect(rightCursor, pillY, liveW, pillH, Argb(255, 0, 51, 0.95f * op), 6f * sc);
        c.FillCircle(rightCursor + 14f * sc, avCy, 3.6f * sc, Argb(255, 255, 255, 0.98f * op));
        c.DrawText("LIVE", rightCursor + 23f * sc, avCy, 14.5f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        // Bottom YouTube Live Player Bar: Red Seekbar + Scrubber Dot + Play / Volume / ● LIVE + Resolution / Fullscreen
        float ctrlY = h - pad - 14f * sc;
        float seekY = ctrlY - 22f * sc;
        float seekW = w - pad * 2f;
        c.FillRect(pad, seekY, seekW, 4.0f * sc, Argb(255, 0, 51, 0.94f * op), 2f * sc);
        c.FillCircle(pad + seekW, seekY + 2.0f * sc, 6.2f * sc, Argb(255, 0, 51, 0.98f * op));

        // Left controls: Pause bars + Volume icon + ● LIVE
        uint ctrlCol = Argb(248, 250, 252, 0.94f * op);
        c.FillRect(pad + 4f * sc,  ctrlY - 8f * sc, 3.6f * sc, 16f * sc, ctrlCol, 1f * sc);
        c.FillRect(pad + 11f * sc, ctrlY - 8f * sc, 3.6f * sc, 16f * sc, ctrlCol, 1f * sc);
        DrawVectorVolumeIcon(c, pad + 36f * sc, ctrlY, 7.5f * sc, ctrlCol, 1.8f * sc);
        c.FillCircle(pad + 66f * sc, ctrlY, 4.2f * sc, Argb(255, 0, 51, 0.98f * op));
        c.DrawText("LIVE", pad + 76f * sc, ctrlY, 15f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        // Right controls: Dynamic actual resolution pill + Fullscreen brackets
        float fsCx = w - pad - 10f * sc;
        DrawVectorFullscreenIcon(c, fsCx, ctrlY, 7.5f * sc, ctrlCol, 1.9f * sc);
        string resLbl = FormatShortResolutionLabel(w, h) + "60";
        float resW = MathF.Max(60f * sc, (resLbl.Length * 9f + 16f) * sc);
        float resX = fsCx - 16f * sc - resW;
        c.FillRect(resX, ctrlY - 12f * sc, resW, 24f * sc, Argb(255, 255, 255, 0.18f * op), 4f * sc);
        c.DrawText(resLbl, resX + resW * 0.5f, ctrlY, 13.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

        // Editable Live Chat Feed above seekbar
        if (s.ShowTelemetry && s.LiveMaxComments > 0 && s.LiveComments is { Count: > 0 })
        {
            DrawSocialLiveChatFeed(c, s.LiveComments, s.LiveMaxComments, pad, seekY - 16f * sc, w * 0.68f, chatSc, op, isTikTok: false);
        }
    }

    // ========================================================================
    //  STYLE 9: TWITCH (OPSI 1 — PLAYER OVERLAY + VIEWER / CREATOR POV)
    // ========================================================================
    private static void RenderTwitchLive(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        float chatSc = sc;
        sc *= 1.12f;
        float pad = 26f * sc;
        float topY = 24f * sc;
        bool isCreator = (s.CaptureMode == 1);
        string liveMmSs = (s.TimecodeText != null && s.TimecodeText.Length >= 8) ? s.TimecodeText.Substring(3, 5) : "00:00";
        string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "lumia_live" : s.CameraLabel.Trim();
        string viewers = string.IsNullOrWhiteSpace(s.LiveViewers) ? "1.4K" : s.LiveViewers.Trim();

        if (s.ShowGrid)
            DrawThirdsGrid(c, pad, topY + 62f * sc, w - pad * 2f, h - (topY + 128f * sc), Argb(255, 255, 255, 0.16f * op), 1.0f * sc);

        // Subtle top & bottom dark Twitch player scrims
        DrawVerticalGradientScrim(c, 0f, 0f, w, 108f * sc, 14, 14, 18, 0.38f * op, topToBottom: true);
        DrawVerticalGradientScrim(c, 0f, h - 102f * sc, w, 102f * sc, 14, 14, 18, 0.46f * op, topToBottom: false);

        // Top-Left: Circular Streamer Avatar with Twitch Purple (#9146FF) Ring + Name + Purple Follow / Timer
        float avR = 20f * sc;
        float avCx = pad + avR;
        float avCy = topY + avR;
        c.FillCircle(avCx, avCy, avR + 2.6f * sc, Argb(145, 70, 255, 0.98f * op));
        c.FillCircle(avCx, avCy, avR, Argb(24, 24, 30, 0.96f * op));
        if (!c.DrawCircleImage(s.LiveAvatarFullPath, avCx, avCy, avR - 1f * sc, op))
        {
            string initial = handle.TrimStart('@');
            initial = initial.Length > 0 ? initial[..1].ToUpperInvariant() : "L";
            c.DrawText(initial, avCx, avCy, 18.5f * sc, Argb(255, 255, 255, 0.96f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
        }

        float nameX = avCx + avR + 11f * sc;
        float nameFont = 18.5f * sc;
        c.DrawText(handle, nameX + 1.1f * sc, avCy + 1.1f * sc, nameFont, Argb(0, 0, 0, 0.52f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
        c.DrawText(handle, nameX, avCy, nameFont, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        float afterNameX = nameX + EstimateProportionalWidth(handle, nameFont, bold: true) + 12f * sc;
        float pillH = 28f * sc;
        float pillY = avCy - pillH * 0.5f;
        if (isCreator)
        {
            float tmW = 68f * sc;
            c.FillRect(afterNameX, pillY, tmW, pillH, Argb(24, 24, 30, 0.68f * op), 5f * sc);
            c.DrawText(liveMmSs, afterNameX + tmW * 0.5f, avCy, 14.5f * sc, Argb(214, 188, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: true);
        }
        else
        {
            float flW = 82f * sc;
            c.FillRect(afterNameX, pillY, flW, pillH, Argb(145, 70, 255, 0.96f * op), 5f * sc);
            DrawVectorHeart(c, afterNameX + 15f * sc, avCy, 5.0f * sc, Argb(255, 255, 255, 0.96f * op));
            c.DrawText("Follow", afterNameX + 26f * sc, avCy, 14f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);
        }

        // Top-Right: [LIVE] red pill + [● Viewers] red-tinted count (+ [End] in Creator PoV)
        float rightCursor = w - pad;
        if (isCreator)
        {
            float endW = 58f * sc;
            rightCursor -= endW;
            c.FillRect(rightCursor, pillY, endW, pillH, Argb(24, 24, 30, 0.68f * op), 5f * sc);
            c.DrawText("End", rightCursor + endW * 0.5f, avCy, 14.5f * sc, Argb(255, 112, 118, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);
            rightCursor -= 8f * sc;
        }

        float viewW = MathF.Max(74f * sc, (viewers.Length * 9.5f + 34f) * sc);
        rightCursor -= viewW;
        c.FillRect(rightCursor, pillY, viewW, pillH, Argb(24, 24, 30, 0.66f * op), 5f * sc);
        c.FillCircle(rightCursor + 15f * sc, avCy, 4.0f * sc, Argb(235, 64, 64, 0.98f * op));
        c.DrawText(viewers, rightCursor + 26f * sc, avCy, 15f * sc, Argb(255, 162, 162, 0.98f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        float liveW = 56f * sc;
        rightCursor -= (8f * sc + liveW);
        c.FillRect(rightCursor, pillY, liveW, pillH, Argb(233, 25, 22, 0.96f * op), 5f * sc);
        c.DrawText("LIVE", rightCursor + liveW * 0.5f, avCy, 14.5f * sc, Argb(255, 255, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

        // Bottom Twitch Player Controls Bar
        float ctrlY = h - pad - 12f * sc;
        uint ctrlCol = Argb(244, 244, 248, 0.94f * op);
        c.FillRect(pad + 4f * sc,  ctrlY - 8f * sc, 3.6f * sc, 16f * sc, ctrlCol, 1f * sc);
        c.FillRect(pad + 11f * sc, ctrlY - 8f * sc, 3.6f * sc, 16f * sc, ctrlCol, 1f * sc);
        DrawVectorVolumeIcon(c, pad + 36f * sc, ctrlY, 7.5f * sc, ctrlCol, 1.8f * sc);
        c.DrawText("FFXIV · GPose", pad + 62f * sc, ctrlY, 14.5f * sc, Argb(191, 148, 255, 0.96f * op), bold: true, alignH: 0, alignV: 1, monospace: false);

        // Right controls: Purple-tinted quality badge (e.g. 1080p60 / 4K60) + Fullscreen brackets
        float fsCx = w - pad - 10f * sc;
        DrawVectorFullscreenIcon(c, fsCx, ctrlY, 7.5f * sc, ctrlCol, 1.9f * sc);
        string resLbl = FormatShortResolutionLabel(w, h) + "60";
        float resW = MathF.Max(64f * sc, (resLbl.Length * 9f + 18f) * sc);
        float resX = fsCx - 16f * sc - resW;
        c.FillRect(resX, ctrlY - 12f * sc, resW, 24f * sc, Argb(145, 70, 255, 0.36f * op), 4f * sc);
        c.DrawRect(resX, ctrlY - 12f * sc, resW, 24f * sc, Argb(169, 112, 255, 0.72f * op), 1.1f * sc, 4f * sc);
        c.DrawText(resLbl, resX + resW * 0.5f, ctrlY, 13.5f * sc, Argb(240, 232, 255, 0.98f * op), bold: true, alignH: 1, alignV: 1, monospace: false);

        // Editable Live Chat Feed above Twitch player controls (Twitch pill style)
        if (s.ShowTelemetry && s.LiveMaxComments > 0 && s.LiveComments is { Count: > 0 })
        {
            DrawSocialLiveChatFeed(c, s.LiveComments, s.LiveMaxComments, pad, ctrlY - 26f * sc, w * 0.68f, chatSc, op, isTikTok: true);
        }
    }

    private static void DrawVectorVolumeIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.FillRect(cx - r * 0.85f, cy - r * 0.36f, r * 0.45f, r * 0.72f, argb, 1f);
        c.DrawLine(cx - r * 0.40f, cy - r * 0.36f, cx + r * 0.15f, cy - r * 0.78f, argb, thick);
        c.DrawLine(cx + r * 0.15f, cy - r * 0.78f, cx + r * 0.15f, cy + r * 0.78f, argb, thick);
        c.DrawLine(cx - r * 0.40f, cy + r * 0.36f, cx + r * 0.15f, cy + r * 0.78f, argb, thick);
        // Sound wave arcs (clean vertical curved ticks)
        c.DrawLine(cx + r * 0.55f, cy - r * 0.42f, cx + r * 0.55f, cy + r * 0.42f, argb, thick);
        c.DrawLine(cx + r * 0.92f, cy - r * 0.68f, cx + r * 0.92f, cy + r * 0.68f, argb, thick);
    }

    private static void DrawVectorFullscreenIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float k = r * 0.45f;
        // Top-left
        c.DrawLine(cx - r, cy - r, cx - r + k, cy - r, argb, thick);
        c.DrawLine(cx - r, cy - r, cx - r, cy - r + k, argb, thick);
        // Top-right
        c.DrawLine(cx + r, cy - r, cx + r - k, cy - r, argb, thick);
        c.DrawLine(cx + r, cy - r, cx + r, cy - r + k, argb, thick);
        // Bottom-left
        c.DrawLine(cx - r, cy + r, cx - r + k, cy + r, argb, thick);
        c.DrawLine(cx - r, cy + r, cx - r, cy + r - k, argb, thick);
        // Bottom-right
        c.DrawLine(cx + r, cy + r, cx + r - k, cy + r, argb, thick);
        c.DrawLine(cx + r, cy + r, cx + r, cy + r - k, argb, thick);
    }

    private static void DrawSocialLiveChatFeed(
        IViewfinderCanvas c,
        IReadOnlyList<LiveChatEntry> comments,
        int maxVisible,
        float leftX,
        float bottomY,
        float maxW,
        float sc,
        float op,
        bool isTikTok)
    {
        int count = Math.Min(Math.Clamp(maxVisible, 0, 10), comments.Count);
        if (count <= 0)
            return;

        // Deterministic pastel avatar/badge palette for viewers
        uint[] palette =
        [
            Argb(244, 114, 182, 0.92f),
            Argb(96,  165, 250, 0.92f),
            Argb(251, 191,  36, 0.92f),
            Argb(52,  211, 153, 0.92f),
            Argb(167, 139, 250, 0.92f),
            Argb(251, 146,  60, 0.92f),
        ];

        float rowH   = (isTikTok ? 34f : 32f) * sc;
        float rowGap = (isTikTok ? 6.5f : 5.5f) * sc;
        float fontSz = 17.2f * sc;

        // Render bottom-to-top so the newest comment sits cleanly above the input bar and oldest fades gently at top
        int startIdx = Math.Max(0, comments.Count - count);
        for (int k = 0; k < count; k++)
        {
            int srcIdx = startIdx + (count - 1 - k);
            var item = comments[srcIdx];
            string user = string.IsNullOrWhiteSpace(item.Username) ? $"viewer_{srcIdx + 1}" : item.Username.Trim();
            string msg  = (item.Message ?? string.Empty).Trim();
            if (user.Length > 20) user = user[..20];
            if (msg.Length > 58)  msg  = msg[..58] + "...";

            // Smooth top-of-feed fade when displaying 5..10 lines
            float normFromBottom = count <= 1 ? 0f : (float)k / (count - 1);
            float fade = normFromBottom > 0.65f
                ? (1.0f - (normFromBottom - 0.65f) / 0.35f * 0.58f)
                : 1.0f;
            float lineAlpha = op * fade;

            float cy = bottomY - k * (rowH + rowGap) - rowH * 0.5f;
            if (cy < 110f * sc)
                break;

            uint accentRgb = palette[srcIdx % palette.Length];
            byte ar = (byte)((accentRgb >> 16) & 0xFF);
            byte ag = (byte)((accentRgb >> 8) & 0xFF);
            byte ab = (byte)(accentRgb & 0xFF);

            float userW = EstimateProportionalWidth(user, fontSz, bold: true);

            if (isTikTok)
            {
                // TikTok rounded translucent chat pill with level badge
                float msgW = string.IsNullOrEmpty(msg) ? 0f : (EstimateProportionalWidth(msg, fontSz, bold: false) + 10f * sc);
                float pillW = MathF.Min(maxW, MathF.Max(150f * sc, 54f * sc + userW + msgW));
                c.FillRect(leftX, cy - rowH * 0.5f, pillW, rowH, Argb(10, 12, 18, 0.44f * lineAlpha), rowH * 0.48f);

                // Mini level badge
                float lvW = 30f * sc;
                float lvH = 18f * sc;
                c.FillRect(leftX + 8f * sc, cy - lvH * 0.5f, lvW, lvH, Argb(ar, ag, ab, 0.88f * lineAlpha), 4.5f * sc);
                int lvNum = 10 + ((srcIdx * 7) % 35);
                c.DrawText(lvNum.ToString(CultureInfo.InvariantCulture), leftX + 8f * sc + lvW * 0.5f, cy, 12.5f * sc,
                    Argb(255, 255, 255, 0.96f * lineAlpha), bold: true, alignH: 1, alignV: 1, monospace: false);

                float tx = leftX + 44f * sc;
                c.DrawText(user, tx, cy, fontSz, Argb(ar, ag, ab, 0.98f * lineAlpha), bold: true, alignH: 0, alignV: 1, monospace: false);
                if (!string.IsNullOrEmpty(msg))
                {
                    float msgX = tx + userW + 9f * sc;
                    c.DrawText(msg, msgX, cy, fontSz, Argb(255, 255, 255, 0.94f * lineAlpha), bold: false, alignH: 0, alignV: 1, monospace: false);
                }
            }
            else
            {
                // Instagram clean mini avatar + bold username + drop-shadowed white message
                float miniR = 12f * sc;
                float miniCx = leftX + miniR;
                c.FillCircle(miniCx, cy, miniR, Argb(ar, ag, ab, 0.88f * lineAlpha));
                string ini = user.TrimStart('@');
                ini = ini.Length > 0 ? ini[..1].ToUpperInvariant() : "V";
                c.DrawText(ini, miniCx, cy, 12.5f * sc, Argb(255, 255, 255, 0.96f * lineAlpha), bold: true, alignH: 1, alignV: 1, monospace: false);

                float tx = leftX + miniR * 2f + 10f * sc;
                c.DrawText(user, tx + 1.1f * sc, cy + 1.1f * sc, fontSz, Argb(0, 0, 0, 0.50f * lineAlpha), bold: true, alignH: 0, alignV: 1, monospace: false);
                c.DrawText(user, tx, cy, fontSz, Argb(255, 255, 255, 0.98f * lineAlpha), bold: true, alignH: 0, alignV: 1, monospace: false);

                if (!string.IsNullOrEmpty(msg))
                {
                    float msgX = tx + userW + 9f * sc;
                    c.DrawText(msg, msgX + 1.1f * sc, cy + 1.1f * sc, fontSz, Argb(0, 0, 0, 0.50f * lineAlpha), bold: false, alignH: 0, alignV: 1, monospace: false);
                    c.DrawText(msg, msgX, cy, fontSz, Argb(244, 246, 250, 0.94f * lineAlpha), bold: false, alignH: 0, alignV: 1, monospace: false);
                }
            }
        }
    }

    private static float EstimateProportionalWidth(string text, float fontSize, bool bold)
    {
        if (string.IsNullOrEmpty(text))
            return 0f;

        float sum = 0f;
        foreach (char ch in text)
        {
            sum += ch switch
            {
                'i' or 'l' or 'I' or 'j' or '!' or '.' or ',' or ':' or ';' or '\'' or '|' => 0.27f,
                'f' or 't' or 'r' or ' ' or '-' => 0.36f,
                'm' or 'w' or 'M' or 'W' or '@' => 0.78f,
                >= 'A' and <= 'Z' => 0.62f,
                _ => 0.52f,
            };
        }
        return sum * fontSize * (bold ? 1.05f : 1.0f);
    }

    private static void DrawVectorHeart(IViewfinderCanvas c, float cx, float cy, float r, uint argb)
    {
        float lobeR = r * 0.52f;
        float lx = cx - lobeR * 0.86f;
        float rx = cx + lobeR * 0.86f;
        float ly = cy - lobeR * 0.30f;
        c.FillCircle(lx, ly, lobeR, argb);
        c.FillCircle(rx, ly, lobeR, argb);
        // Smooth anti-aliased lower V-body meeting the lobe outer tangents cleanly
        float joinY = ly + lobeR * 0.42f;
        float joinHalfW = lobeR * 1.77f;
        float tipY = cy + r * 0.98f;
        c.FillTriangle(cx - joinHalfW, joinY, cx + joinHalfW, joinY, cx, tipY, argb);
        c.FillTriangle(lx, ly, rx, ly, cx, joinY + lobeR * 0.35f, argb);
    }

    private static void DrawVectorShareIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawLine(cx - r, cy + r * 0.2f, cx + r, cy - r * 0.65f, argb, thick);
        c.DrawLine(cx + r, cy - r * 0.65f, cx + r * 0.15f, cy + r, argb, thick);
        c.DrawLine(cx + r * 0.15f, cy + r, cx - r * 0.15f, cy + r * 0.2f, argb, thick);
        c.DrawLine(cx - r * 0.15f, cy + r * 0.2f, cx - r, cy + r * 0.2f, argb, thick);
    }

    private static void DrawVectorGiftIcon(IViewfinderCanvas c, float cx, float cy, float r, uint boxCol, uint ribbonCol)
    {
        float w = r * 1.75f;
        float h = r * 1.45f;
        c.DrawRect(cx - w * 0.5f, cy - h * 0.30f, w, h * 0.85f, boxCol, MathF.Max(1.5f, r * 0.20f), r * 0.18f);
        c.DrawRect(cx - w * 0.58f, cy - h * 0.58f, w * 1.16f, h * 0.34f, boxCol, MathF.Max(1.5f, r * 0.20f), r * 0.14f);
        c.DrawLine(cx, cy - h * 0.58f, cx, cy + h * 0.55f, ribbonCol, MathF.Max(1.6f, r * 0.22f));
        c.DrawCircle(cx - r * 0.30f, cy - h * 0.72f, r * 0.24f, ribbonCol, MathF.Max(1.3f, r * 0.16f));
        c.DrawCircle(cx + r * 0.30f, cy - h * 0.72f, r * 0.24f, ribbonCol, MathF.Max(1.3f, r * 0.16f));
    }

    private static void DrawVectorMicIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float capW = r * 0.76f;
        float capH = r * 1.15f;
        c.DrawRect(cx - capW * 0.5f, cy - r * 0.92f, capW, capH, argb, thick, capW * 0.5f);
        c.DrawLine(cx - r * 0.68f, cy - r * 0.05f, cx - r * 0.68f, cy + r * 0.32f, argb, thick);
        c.DrawLine(cx + r * 0.68f, cy - r * 0.05f, cx + r * 0.68f, cy + r * 0.32f, argb, thick);
        c.DrawLine(cx - r * 0.68f, cy + r * 0.32f, cx + r * 0.68f, cy + r * 0.32f, argb, thick);
        c.DrawLine(cx, cy + r * 0.32f, cx, cy + r * 0.85f, argb, thick);
        c.DrawLine(cx - r * 0.42f, cy + r * 0.85f, cx + r * 0.42f, cy + r * 0.85f, argb, thick);
    }

    private static void DrawVectorFlipIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawCircle(cx, cy, r * 0.76f, argb, thick);
        // Directional arrow tips at top-right & bottom-left
        c.DrawLine(cx + r * 0.54f, cy - r * 0.54f, cx + r * 0.98f, cy - r * 0.22f, argb, thick);
        c.DrawLine(cx + r * 0.54f, cy - r * 0.54f, cx + r * 0.16f, cy - r * 0.78f, argb, thick);
        c.DrawLine(cx - r * 0.54f, cy + r * 0.54f, cx - r * 0.98f, cy + r * 0.22f, argb, thick);
        c.DrawLine(cx - r * 0.54f, cy + r * 0.54f, cx - r * 0.16f, cy + r * 0.78f, argb, thick);
    }

    private static void DrawVectorSparkleIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawLine(cx, cy - r, cx, cy + r, argb, thick);
        c.DrawLine(cx - r, cy, cx + r, cy, argb, thick);
        float d = r * 0.55f;
        c.DrawLine(cx - d, cy - d, cx + d, cy + d, argb, thick * 0.85f);
        c.DrawLine(cx + d, cy - d, cx - d, cy + d, argb, thick * 0.85f);
    }

    private static void DrawVectorPowerIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawCircle(cx, cy + r * 0.10f, r * 0.82f, argb, thick);
        c.DrawLine(cx, cy - r * 0.95f, cx, cy + r * 0.05f, argb, thick * 1.1f);
    }

    // ========================================================================
    //  STYLE 10: INSTAGRAM REELS (2025/2026 REDESIGN)
    // ========================================================================
    private static void RenderInstagramReels(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        sc *= 1.24f;
        float pad = 20f * sc;
        uint white = Argb(255, 255, 255, 0.96f * op);
        uint whiteSoft = Argb(235, 240, 248, 0.68f * op);
        uint navBg = Argb(9, 11, 16, 0.95f * op);
        uint navBorder = Argb(255, 255, 255, 0.14f * op);
        uint shadowCol = Argb(0, 0, 0, 0.52f * op);
        uint redDot = Argb(255, 59, 92, 0.98f * op);

        float navH = 74f * sc;
        float navTop = h - navH;

        if (s.ShowGrid)
            DrawThirdsGrid(c, 0f, 0f, w, navTop, Argb(255, 255, 255, 0.18f * op), 1.0f * sc);

        if (s.ShowHorizon)
            DrawElectronicHorizon(c, w * 0.5f, navTop * 0.5f, 92f * sc, s.RollDeg, Argb(255, 255, 255, 0.55f * op), Argb(72, 232, 136, 0.85f * op), sc);

        // Smooth feathered top & bottom legibility scrims (no hard horizontal edge)
        DrawVerticalGradientScrim(c, 0f, 0f, w, 128f * sc, 0, 0, 0, 0.42f * op, topToBottom: true);
        DrawVerticalGradientScrim(c, 0f, navTop - 220f * sc, w, 220f * sc, 0, 0, 0, 0.46f * op, topToBottom: false);

        // --- TOP BAR: [+] | Reels v  Friends (ooo) | Sliders ---
        float topY = pad + 18f * sc;
        float stroke = MathF.Max(1.6f, 2.2f * sc);

        // Top-left '+' create icon
        float plusX = pad + 12f * sc;
        float plusR = 11f * sc;
        c.DrawLine(plusX, topY - plusR, plusX, topY + plusR, white, stroke);
        c.DrawLine(plusX - plusR, topY, plusX + plusR, topY, white, stroke);

        // Center tabs: "Reels v" + "Friends" + 3 mini overlapping circles (adaptive horizontal span)
        float tabFont = 19.5f * sc;
        float tabSpan = MathF.Min(64f * sc, w * 0.145f);
        float reelsX = w * 0.5f - tabSpan;
        c.DrawText("Reels", reelsX + 1f * sc, topY + 1f * sc, tabFont, shadowCol, bold: true, alignH: 1, alignV: 1, monospace: false);
        c.DrawText("Reels", reelsX, topY, tabFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);
        float chevX = reelsX + EstimateProportionalWidth("Reels", tabFont, true) * 0.5f + 10f * sc;
        c.DrawLine(chevX - 4.5f * sc, topY - 2f * sc, chevX, topY + 3f * sc, white, stroke * 0.9f);
        c.DrawLine(chevX, topY + 3f * sc, chevX + 4.5f * sc, topY - 2f * sc, white, stroke * 0.9f);

        float friendsX = w * 0.5f + tabSpan * 0.58f;
        c.DrawText("Friends", friendsX, topY, tabFont, whiteSoft, bold: true, alignH: 1, alignV: 1, monospace: false);
        float circStart = friendsX + EstimateProportionalWidth("Friends", tabFont, true) * 0.5f + 14f * sc;
        float miniR = 7.5f * sc;
        for (int i = 0; i < 3; i++)
        {
            float cx = circStart + i * (miniR * 1.35f);
            byte shade = (byte)(150 + i * 32);
            c.FillCircle(cx, topY, miniR, Argb(shade, shade, (byte)(shade + 8), 0.82f * op));
            c.DrawCircle(cx, topY, miniR, Argb(14, 18, 26, 0.85f * op), MathF.Max(1.0f, 1.4f * sc));
        }

        // Top-right tuning sliders icon
        DrawVectorTuningSliders(c, w - pad - 15f * sc, topY, 12f * sc, white, Argb(18, 22, 32, 0.92f * op), stroke * 0.95f);

        if (s.ShowTelemetry)
        {
            string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "heles_chan" : s.CameraLabel.Trim().TrimStart('@');
            string likes = string.IsNullOrWhiteSpace(s.LiveLikes) ? "7,656" : s.LiveLikes.Trim();
            string comments = string.IsNullOrWhiteSpace(s.SocialComments) ? "185" : s.SocialComments.Trim();
            string reposts = "143";
            string shares = string.IsNullOrWhiteSpace(s.SocialShares) ? "1,341" : s.SocialShares.Trim();
            string saves = string.IsNullOrWhiteSpace(s.SocialBookmarks) ? "8,535" : s.SocialBookmarks.Trim();
            string caption = string.IsNullOrWhiteSpace(s.SocialCaption) ? "Golden hour vibes in Eorzea #ffxiv #gpose" : s.SocialCaption.Trim();
            string audio = string.IsNullOrWhiteSpace(s.SocialAudio) ? $"Original Audio · {handle}" : s.SocialAudio.Trim();

            // --- RIGHT ACTION RAIL (Outline icons: Heart, Comment, Repost, Share, Bookmark, Two-line More) ---
            float railX = w - pad - 20f * sc;
            float iconR = 14.5f * sc;
            float cntFont = 13.5f * sc;
            float rowGap = 62f * sc;

            // Bottom-most: Two unequal horizontal lines menu
            float menuY = navTop - 26f * sc;
            c.DrawLine(railX - 11f * sc, menuY - 4f * sc, railX + 11f * sc, menuY - 4f * sc, white, stroke);
            c.DrawLine(railX - 7f * sc, menuY + 4f * sc, railX + 7f * sc, menuY + 4f * sc, white, stroke);

            // Bookmark (Save)
            float saveY = menuY - 56f * sc;
            DrawVectorBookmark(c, railX, saveY, iconR * 0.92f, white, stroke, filled: false);
            c.DrawText(saves, railX, saveY + iconR + 11f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // Share (Paper Plane)
            float shareY = saveY - rowGap;
            DrawVectorPaperPlane(c, railX, shareY, iconR * 0.92f, white, stroke);
            c.DrawText(shares, railX, shareY + iconR + 11f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // Repost (Cycle arrows)
            float repostY = shareY - rowGap;
            DrawVectorRepostIcon(c, railX, repostY, iconR * 0.90f, white, stroke);
            c.DrawText(reposts, railX, repostY + iconR + 11f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // Comment (Outline bubble)
            float commY = repostY - rowGap;
            DrawVectorCommentOutline(c, railX, commY, iconR * 0.92f, white, stroke);
            c.DrawText(comments, railX, commY + iconR + 11f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // Heart (Outline)
            float heartY = commY - rowGap;
            DrawVectorHeartOutline(c, railX, heartY, iconR, white, stroke);
            c.DrawText(likes, railX, heartY + iconR + 11f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // --- BOTTOM-LEFT: Avatar + Username/Verified + Follow + Audio + 2-Line Caption ---
            float leftX = pad;
            float maxLeftW = MathF.Max(180f * sc, railX - iconR - 22f * sc - leftX);
            float capFont = 15.5f * sc;
            float capLineH = 21f * sc;

            var capLines = WrapTextLines(caption, maxLeftW, capFont, 2);
            if (capLines.Count > 0 && !capLines[^1].EndsWith("more", StringComparison.OrdinalIgnoreCase))
            {
                string last = capLines[^1];
                if (EstimateProportionalWidth(last + " ... more", capFont, false) <= maxLeftW)
                    capLines[^1] = last + " ... more";
            }

            float capBotY = navTop - 16f * sc;
            for (int i = capLines.Count - 1; i >= 0; i--)
            {
                float ly = capBotY - (capLines.Count - 1 - i) * capLineH;
                c.DrawText(capLines[i], leftX + 1f * sc, ly + 1f * sc, capFont, shadowCol, bold: false, alignH: 0, alignV: 2, monospace: false);
                c.DrawText(capLines[i], leftX, ly, capFont, Argb(246, 248, 252, 0.95f * op), bold: false, alignH: 0, alignV: 2, monospace: false);
            }

            // Profile row above caption
            float avR = 20f * sc;
            float profileCy = capBotY - capLines.Count * capLineH - 26f * sc;
            float avCx = leftX + avR;
            bool drewAv = c.DrawCircleImage(s.LiveAvatarFullPath, avCx, profileCy, avR, op);
            if (!drewAv)
            {
                c.FillCircle(avCx, profileCy, avR, Argb(32, 38, 52, 0.94f * op));
                string ini = handle.Length > 0 ? handle[..1].ToUpperInvariant() : "H";
                c.DrawText(ini, avCx, profileCy, 16f * sc, white, bold: true, alignH: 1, alignV: 1, monospace: false);
            }
            c.DrawCircle(avCx, profileCy, avR, Argb(255, 255, 255, 0.85f * op), MathF.Max(1.2f, 1.6f * sc));

            float textX = avCx + avR + 12f * sc;
            float nameFont = 16.5f * sc;
            float nameY = profileCy - 9f * sc;
            c.DrawText(handle, textX + 1f * sc, nameY + 1f * sc, nameFont, shadowCol, bold: true, alignH: 0, alignV: 1, monospace: false);
            c.DrawText(handle, textX, nameY, nameFont, white, bold: true, alignH: 0, alignV: 1, monospace: false);

            // Verified white check circle
            float verX = textX + EstimateProportionalWidth(handle, nameFont, true) + 12f * sc;
            float verR = 7f * sc;
            c.FillCircle(verX, nameY, verR, white);
            c.DrawLine(verX - 3.2f * sc, nameY + 0.3f * sc, verX - 0.8f * sc, nameY + 2.8f * sc, Argb(14, 18, 26, 0.95f * op), MathF.Max(1.3f, 1.7f * sc));
            c.DrawLine(verX - 0.8f * sc, nameY + 2.8f * sc, verX + 3.5f * sc, nameY - 2.4f * sc, Argb(14, 18, 26, 0.95f * op), MathF.Max(1.3f, 1.7f * sc));

            // Follow pill button
            float folW = 68f * sc;
            float folH = 26f * sc;
            float folX = MathF.Min(verX + verR + 14f * sc, leftX + maxLeftW - folW);
            c.DrawRect(folX, profileCy - folH * 0.5f, folW, folH, Argb(255, 255, 255, 0.72f * op), MathF.Max(1.2f, 1.5f * sc), 7f * sc);
            c.DrawText("Follow", folX + folW * 0.5f, profileCy, 13.5f * sc, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // Audio row underneath username
            float audY = profileCy + 11f * sc;
            DrawVectorMusicNote(c, textX + 6f * sc, audY, 6.2f * sc, Argb(238, 242, 248, 0.90f * op), MathF.Max(1.2f, 1.5f * sc));
            float audMaxW = MathF.Max(80f * sc, folX - (textX + 18f * sc) - 8f * sc);
            string audTrim = TruncateToWidth(audio, audMaxW, 13.5f * sc, false);
            c.DrawText(audTrim, textX + 18f * sc, audY, 13.5f * sc, Argb(238, 242, 248, 0.90f * op), bold: false, alignH: 0, alignV: 1, monospace: false);
        }

        // --- BOTTOM NAV BAR (2025/2026: Home | Reels(Active) | DM | Search | Profile+dot) ---
        c.FillRect(0f, navTop, w, navH, navBg);
        c.DrawLine(0f, navTop, w, navTop, navBorder, MathF.Max(1.0f, 1.2f * sc));

        float navCy = navTop + navH * 0.43f;
        float navIconR = 13.5f * sc;
        float slotW = w / 5f;
        uint navDim = Argb(245, 248, 255, 0.78f * op);

        // 1. Home (outline)
        DrawVectorHomeIcon(c, slotW * 0.5f, navCy, navIconR, navDim, stroke, filled: false, navBg);
        // 2. Reels (ACTIVE - solid white rounded square + dark play triangle)
        DrawVectorReelsActiveIcon(c, slotW * 1.5f, navCy, navIconR, white, navBg);
        // 3. DM (paper plane)
        DrawVectorPaperPlane(c, slotW * 2.5f, navCy, navIconR * 0.92f, navDim, stroke);
        // 4. Search
        DrawVectorSearchIcon(c, slotW * 3.5f, navCy, navIconR * 0.90f, navDim, stroke);
        // 5. Profile avatar + red dot
        float profCx = slotW * 4.5f;
        float profR = 12.5f * sc;
        if (!c.DrawCircleImage(s.LiveAvatarFullPath, profCx, navCy, profR, op))
        {
            c.FillCircle(profCx, navCy, profR, Argb(44, 52, 70, 0.95f * op));
            string pIni = string.IsNullOrWhiteSpace(s.CameraLabel) ? "H" : s.CameraLabel.Trim().TrimStart('@')[..1].ToUpperInvariant();
            c.DrawText(pIni, profCx, navCy, 11.5f * sc, white, bold: true, alignH: 1, alignV: 1, monospace: false);
        }
        c.DrawCircle(profCx, navCy, profR, navDim, MathF.Max(1.2f, 1.5f * sc));
        c.FillCircle(profCx + profR * 0.78f, navCy + profR * 0.72f, 3.8f * sc, redDot);

        // Bottom gesture home bar
        float barW = MathF.Min(134f * sc, w * 0.34f);
        c.FillRect((w - barW) * 0.5f, h - 10f * sc, barW, 3.5f * sc, Argb(255, 255, 255, 0.78f * op), 2f * sc);

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, w - pad - 12f * sc, navTop - 16f * sc, s.DateText, sc, op);
    }

    // ========================================================================
    //  STYLE 11: TIKTOK FYP (FOR YOU PAGE 2025/2026)
    // ========================================================================
    private static void RenderTikTokFyp(IViewfinderCanvas c, in ViewfinderSnapshot s, float w, float h, float sc, float op)
    {
        sc *= 1.24f;
        float pad = 18f * sc;
        uint white = Argb(255, 255, 255, 0.96f * op);
        uint whiteSoft = Argb(235, 240, 248, 0.64f * op);
        uint navBg = Argb(7, 8, 12, 0.96f * op);
        uint navBorder = Argb(255, 255, 255, 0.14f * op);
        uint shadowCol = Argb(0, 0, 0, 0.54f * op);
        uint ttPink = Argb(254, 44, 85, 0.98f * op);
        uint ttCyan = Argb(37, 244, 238, 0.98f * op);

        float navH = 82f * sc;
        float navTop = h - navH;

        if (s.ShowGrid)
            DrawThirdsGrid(c, 0f, 0f, w, navTop, Argb(255, 255, 255, 0.18f * op), 1.0f * sc);

        if (s.ShowHorizon)
            DrawElectronicHorizon(c, w * 0.5f, navTop * 0.5f, 92f * sc, s.RollDeg, Argb(255, 255, 255, 0.55f * op), Argb(72, 232, 136, 0.85f * op), sc);

        // Smooth feathered top & bottom legibility scrims (no hard horizontal edge)
        DrawVerticalGradientScrim(c, 0f, 0f, w, 132f * sc, 0, 0, 0, 0.44f * op, topToBottom: true);
        DrawVerticalGradientScrim(c, 0f, navTop - 220f * sc, w, 220f * sc, 0, 0, 0, 0.46f * op, topToBottom: false);

        // --- TOP BAR: LIVE TV | Friends  Following(dot)  For You | Search ---
        float topY = pad + 18f * sc;
        float stroke = MathF.Max(1.6f, 2.2f * sc);

        DrawVectorLiveTvIcon(c, pad + 17f * sc, topY, 13.5f * sc, white, stroke * 0.90f);

        float tabFont = 17.5f * sc;
        float tabSpan = MathF.Min(90f * sc, w * 0.195f);
        float followingX = w * 0.5f;
        float friendsX = followingX - tabSpan;
        float fypX = followingX + tabSpan;

        c.DrawText("Friends", friendsX, topY, tabFont, whiteSoft, bold: true, alignH: 1, alignV: 1, monospace: false);
        c.DrawText("Following", followingX, topY, tabFont, whiteSoft, bold: true, alignH: 1, alignV: 1, monospace: false);
        float folHalfW = EstimateProportionalWidth("Following", tabFont, true) * 0.5f;
        c.FillCircle(followingX + folHalfW + 5f * sc, topY - 7f * sc, 3.8f * sc, ttPink);

        c.DrawText("For You", fypX + 1f * sc, topY + 1f * sc, tabFont, shadowCol, bold: true, alignH: 1, alignV: 1, monospace: false);
        c.DrawText("For You", fypX, topY, tabFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);
        float ulW = 30f * sc;
        c.FillRect(fypX - ulW * 0.5f, topY + 14f * sc, ulW, 3.0f * sc, white, 1.5f * sc);

        DrawVectorSearchIcon(c, w - pad - 15f * sc, topY, 12.5f * sc, white, stroke);

        if (s.ShowTelemetry)
        {
            string handle = string.IsNullOrWhiteSpace(s.CameraLabel) ? "heles_chan" : s.CameraLabel.Trim().TrimStart('@');
            string likes = string.IsNullOrWhiteSpace(s.LiveLikes) ? "1.4M" : s.LiveLikes.Trim();
            string comments = string.IsNullOrWhiteSpace(s.SocialComments) ? "1,747" : s.SocialComments.Trim();
            string saves = string.IsNullOrWhiteSpace(s.SocialBookmarks) ? "90.1K" : s.SocialBookmarks.Trim();
            string shares = string.IsNullOrWhiteSpace(s.SocialShares) ? "85.8K" : s.SocialShares.Trim();
            string caption = string.IsNullOrWhiteSpace(s.SocialCaption) ? "Golden hour vibes in Eorzea #ffxiv #gpose" : s.SocialCaption.Trim();
            string audio = string.IsNullOrWhiteSpace(s.SocialAudio) ? $"Original Sound — {handle}" : s.SocialAudio.Trim();

            // --- RIGHT ACTION RAIL (Avatar+(+), Solid Heart, Solid Comment(3 dots), Solid Bookmark, Solid Share, Audio Disc) ---
            float railX = w - pad - 24f * sc;
            float iconR = 16.5f * sc;
            float cntFont = 13.5f * sc;
            float rowGap = 68f * sc;

            // 6. Audio Disc (bottom-right)
            float discR = 20f * sc;
            float discY = navTop - 32f * sc;
            c.FillCircle(railX, discY, discR, Argb(24, 26, 34, 0.96f * op));
            if (!c.DrawCircleImage(s.LiveAvatarFullPath, railX, discY, discR * 0.72f, op))
            {
                c.FillCircle(railX, discY, discR * 0.65f, Argb(52, 60, 78, 0.95f * op));
                string dIni = handle.Length > 0 ? handle[..1].ToUpperInvariant() : "H";
                c.DrawText(dIni, railX, discY, 13f * sc, white, bold: true, alignH: 1, alignV: 1, monospace: false);
            }
            c.DrawCircle(railX, discY, discR, Argb(64, 68, 82, 0.90f * op), MathF.Max(2.0f, 3.2f * sc));

            // 5. Share (Solid curved right arrow)
            float shareY = discY - 68f * sc;
            DrawVectorShareCurveSolid(c, railX, shareY, iconR * 0.95f, white);
            c.DrawText(shares, railX, shareY + iconR + 12f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // 4. Bookmark (Solid white ribbon)
            float saveY = shareY - rowGap;
            DrawVectorBookmark(c, railX, saveY, iconR * 0.90f, white, stroke, filled: true);
            c.DrawText(saves, railX, saveY + iconR + 12f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // 3. Comment (Solid white bubble with 3 dark dots)
            float commY = saveY - rowGap;
            DrawVectorCommentSolid(c, railX, commY, iconR * 0.96f, white, Argb(20, 24, 34, 0.95f * op));
            c.DrawText(comments, railX, commY + iconR + 12f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // 2. Heart (Solid white)
            float heartY = commY - rowGap;
            DrawVectorHeart(c, railX, heartY, iconR, white);
            c.DrawText(likes, railX, heartY + iconR + 12f * sc, cntFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

            // 1. Creator Avatar + pink '+' badge
            float avR = 23f * sc;
            float avY = heartY - rowGap - 8f * sc;
            if (!c.DrawCircleImage(s.LiveAvatarFullPath, railX, avY, avR, op))
            {
                c.FillCircle(railX, avY, avR, Argb(34, 40, 56, 0.95f * op));
                string ini = handle.Length > 0 ? handle[..1].ToUpperInvariant() : "H";
                c.DrawText(ini, railX, avY, 18f * sc, white, bold: true, alignH: 1, alignV: 1, monospace: false);
            }
            c.DrawCircle(railX, avY, avR, white, MathF.Max(1.6f, 2.2f * sc));
            float badgeR = 10.5f * sc;
            float badgeY = avY + avR;
            c.FillCircle(railX, badgeY, badgeR, ttPink);
            c.DrawLine(railX - 4.5f * sc, badgeY, railX + 4.5f * sc, badgeY, white, MathF.Max(1.6f, 2.2f * sc));
            c.DrawLine(railX, badgeY - 4.5f * sc, railX, badgeY + 4.5f * sc, white, MathF.Max(1.6f, 2.2f * sc));

            // --- BOTTOM-LEFT: @username, 2-Line Caption, Audio Ticker ---
            float leftX = pad;
            float maxLeftW = MathF.Max(180f * sc, railX - avR - 20f * sc - leftX);

            // Audio line (bottom-most above nav bar)
            float audY = navTop - 22f * sc;
            float audFont = 14.5f * sc;
            DrawVectorMusicNote(c, leftX + 7f * sc, audY, 6.8f * sc, white, MathF.Max(1.3f, 1.7f * sc));
            string audTrim = TruncateToWidth(audio, maxLeftW - 22f * sc, audFont, false);
            c.DrawText(audTrim, leftX + 21f * sc + 1f * sc, audY + 1f * sc, audFont, shadowCol, bold: false, alignH: 0, alignV: 1, monospace: false);
            c.DrawText(audTrim, leftX + 21f * sc, audY, audFont, white, bold: false, alignH: 0, alignV: 1, monospace: false);

            // Caption (2 lines)
            float capFont = 16.0f * sc;
            float capLineH = 22f * sc;
            var capLines = WrapTextLines(caption, maxLeftW, capFont, 2);
            float capBotY = audY - 22f * sc;
            for (int i = capLines.Count - 1; i >= 0; i--)
            {
                float ly = capBotY - (capLines.Count - 1 - i) * capLineH;
                c.DrawText(capLines[i], leftX + 1f * sc, ly + 1f * sc, capFont, shadowCol, bold: false, alignH: 0, alignV: 2, monospace: false);
                c.DrawText(capLines[i], leftX, ly, capFont, Argb(248, 250, 255, 0.96f * op), bold: false, alignH: 0, alignV: 2, monospace: false);
            }

            // @handle bold
            float nameY = capBotY - capLines.Count * capLineH - 12f * sc;
            string atHandle = "@" + handle;
            c.DrawText(atHandle, leftX + 1f * sc, nameY + 1f * sc, 18f * sc, shadowCol, bold: true, alignH: 0, alignV: 2, monospace: false);
            c.DrawText(atHandle, leftX, nameY, 18f * sc, white, bold: true, alignH: 0, alignV: 2, monospace: false);
        }

        // --- BOTTOM NAV BAR (Home | Shop | [+] cyan-pink | Inbox(dot) | Profile) ---
        c.FillRect(0f, navTop, w, navH, navBg);
        c.DrawLine(0f, navTop, w, navTop, navBorder, MathF.Max(1.0f, 1.2f * sc));

        float navIconY = navTop + 26f * sc;
        float navLblY = navTop + 52f * sc;
        float navLblFont = 11.5f * sc;
        float navIconR = 12.5f * sc;
        float slotW = w / 5f;
        uint navDim = Argb(220, 224, 232, 0.68f * op);

        // 1. Home (solid white + dark door notch)
        DrawVectorHomeIcon(c, slotW * 0.5f, navIconY, navIconR, white, stroke, filled: true, navBg);
        c.DrawText("Home", slotW * 0.5f, navLblY, navLblFont, white, bold: true, alignH: 1, alignV: 1, monospace: false);

        // 2. Shop (shopping bag outline)
        DrawVectorShopBagIcon(c, slotW * 1.5f, navIconY, navIconR, navDim, stroke * 0.90f);
        c.DrawText("Shop", slotW * 1.5f, navLblY, navLblFont, navDim, bold: false, alignH: 1, alignV: 1, monospace: false);

        // 3. Center TikTok [+] button (cyan left, pink right, white center, black '+')
        float plusCx = slotW * 2.5f;
        float plusCy = navTop + 34f * sc;
        float pillW = 46f * sc;
        float pillH = 30f * sc;
        float pillR = 9f * sc;
        float shift = 4.2f * sc;
        c.FillRect(plusCx - pillW * 0.5f - shift, plusCy - pillH * 0.5f, pillW, pillH, ttCyan, pillR);
        c.FillRect(plusCx - pillW * 0.5f + shift, plusCy - pillH * 0.5f, pillW, pillH, ttPink, pillR);
        c.FillRect(plusCx - pillW * 0.5f, plusCy - pillH * 0.5f, pillW, pillH, white, pillR);
        float pArm = 7.5f * sc;
        uint blackCol = Argb(10, 12, 18, 0.98f * op);
        c.DrawLine(plusCx - pArm, plusCy, plusCx + pArm, plusCy, blackCol, MathF.Max(2.2f, 2.8f * sc));
        c.DrawLine(plusCx, plusCy - pArm, plusCx, plusCy + pArm, blackCol, MathF.Max(2.2f, 2.8f * sc));

        // 4. Inbox (speech bubble with dash + red dot)
        DrawVectorInboxIcon(c, slotW * 3.5f, navIconY, navIconR, navDim, stroke * 0.90f, ttPink);
        c.DrawText("Inbox", slotW * 3.5f, navLblY, navLblFont, navDim, bold: false, alignH: 1, alignV: 1, monospace: false);

        // 5. Profile (outline person)
        DrawVectorProfileIcon(c, slotW * 4.5f, navIconY, navIconR, navDim, stroke * 0.90f);
        c.DrawText("Profile", slotW * 4.5f, navLblY, navLblFont, navDim, bold: false, alignH: 1, alignV: 1, monospace: false);

        // Bottom gesture home bar
        float barW = MathF.Min(134f * sc, w * 0.34f);
        c.FillRect((w - barW) * 0.5f, h - 10f * sc, barW, 3.5f * sc, Argb(255, 255, 255, 0.78f * op), 2f * sc);

        if (s.ShowDateStamp)
            DrawRetroDateStamp(c, w - pad - 12f * sc, navTop - 16f * sc, s.DateText, sc, op);
    }

    private static List<string> WrapTextLines(string text, float maxWidth, float fontSize, int maxLines)
    {
        var lines = new List<string>(maxLines);
        if (string.IsNullOrWhiteSpace(text) || maxLines <= 0)
            return lines;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string current = string.Empty;

        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            string candidate = string.IsNullOrEmpty(current) ? word : current + " " + word;
            if (EstimateProportionalWidth(candidate, fontSize, false) <= maxWidth || string.IsNullOrEmpty(current))
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                if (lines.Count >= maxLines)
                {
                    lines[^1] = TruncateToWidth(lines[^1] + " " + word, maxWidth, fontSize, false);
                    return lines;
                }
                current = word;
            }
        }

        if (!string.IsNullOrEmpty(current))
        {
            if (lines.Count >= maxLines)
                lines[^1] = TruncateToWidth(lines[^1] + " " + current, maxWidth, fontSize, false);
            else
                lines.Add(TruncateToWidth(current, maxWidth, fontSize, false));
        }

        return lines;
    }

    private static string TruncateToWidth(string text, float maxWidth, float fontSize, bool bold)
    {
        if (string.IsNullOrEmpty(text) || EstimateProportionalWidth(text, fontSize, bold) <= maxWidth)
            return text;

        int len = text.Length;
        while (len > 3 && EstimateProportionalWidth(text[..len] + "...", fontSize, bold) > maxWidth)
            len--;
        return len > 0 ? text[..len].TrimEnd() + "..." : "...";
    }

    private static void DrawVectorHeartOutline(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        // Symmetric smooth polyline heart outline (24 segments)
        const int steps = 28;
        float prevX = 0f, prevY = 0f;
        for (int i = 0; i <= steps; i++)
        {
            float t = (i / (float)steps) * MathF.PI * 2f;
            float sx = 16f * MathF.Pow(MathF.Sin(t), 3f);
            float sy = -(13f * MathF.Cos(t) - 5f * MathF.Cos(2f * t) - 2f * MathF.Cos(3f * t) - MathF.Cos(4f * t));
            float px = cx + (sx / 16f) * r;
            float py = cy + (sy / 16f) * r;
            if (i > 0)
                c.DrawLine(prevX, prevY, px, py, argb, thick);
            prevX = px;
            prevY = py;
        }
    }

    private static void DrawVectorCommentOutline(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawCircle(cx, cy, r * 0.90f, argb, thick);
        // Bottom-left speech tail
        c.DrawLine(cx - r * 0.60f, cy + r * 0.62f, cx - r * 0.92f, cy + r * 0.95f, argb, thick);
        c.DrawLine(cx - r * 0.92f, cy + r * 0.95f, cx - r * 0.25f, cy + r * 0.85f, argb, thick);
    }

    private static void DrawVectorCommentSolid(IViewfinderCanvas c, float cx, float cy, float r, uint fillArgb, uint dotArgb)
    {
        c.FillCircle(cx, cy - r * 0.04f, r * 0.92f, fillArgb);
        // Smooth anti-aliased bottom-left speech tail
        c.FillTriangle(
            cx - r * 0.62f, cy + r * 0.44f,
            cx - r * 0.90f, cy + r * 0.96f,
            cx - r * 0.12f, cy + r * 0.78f,
            fillArgb);
        // 3 dark dots inside
        float dotR = MathF.Max(1.4f, r * 0.13f);
        float dotGap = r * 0.38f;
        c.FillCircle(cx - dotGap, cy - r * 0.04f, dotR, dotArgb);
        c.FillCircle(cx, cy - r * 0.04f, dotR, dotArgb);
        c.FillCircle(cx + dotGap, cy - r * 0.04f, dotR, dotArgb);
    }

    private static void DrawVectorRepostIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float w = r * 1.45f;
        float h = r * 1.10f;
        // Top arrow (left -> right)
        c.DrawLine(cx - w * 0.5f, cy - h * 0.45f, cx + w * 0.45f, cy - h * 0.45f, argb, thick);
        c.DrawLine(cx - w * 0.5f, cy - h * 0.45f, cx - w * 0.5f, cy + h * 0.05f, argb, thick);
        c.DrawLine(cx + w * 0.45f, cy - h * 0.45f, cx + w * 0.18f, cy - h * 0.78f, argb, thick);
        c.DrawLine(cx + w * 0.45f, cy - h * 0.45f, cx + w * 0.18f, cy - h * 0.12f, argb, thick);
        // Bottom arrow (right -> left)
        c.DrawLine(cx + w * 0.5f, cy + h * 0.45f, cx - w * 0.45f, cy + h * 0.45f, argb, thick);
        c.DrawLine(cx + w * 0.5f, cy + h * 0.45f, cx + w * 0.5f, cy - h * 0.05f, argb, thick);
        c.DrawLine(cx - w * 0.45f, cy + h * 0.45f, cx - w * 0.18f, cy + h * 0.78f, argb, thick);
        c.DrawLine(cx - w * 0.45f, cy + h * 0.45f, cx - w * 0.18f, cy + h * 0.12f, argb, thick);
    }

    private static void DrawVectorPaperPlane(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float tx = cx + r * 0.92f, ty = cy - r * 0.72f;
        float lx = cx - r * 0.92f, ly = cy - r * 0.18f;
        float mx = cx - r * 0.05f, my = cy + r * 0.14f;
        float bx = cx + r * 0.24f, by = cy + r * 0.92f;
        c.DrawLine(lx, ly, tx, ty, argb, thick);
        c.DrawLine(tx, ty, bx, by, argb, thick);
        c.DrawLine(bx, by, mx, my, argb, thick);
        c.DrawLine(mx, my, lx, ly, argb, thick);
        c.DrawLine(tx, ty, mx, my, argb, thick * 0.85f);
    }

    private static void DrawVectorBookmark(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick, bool filled)
    {
        float halfW = r * 0.68f;
        float topY = cy - r * 0.88f;
        float botY = cy + r * 0.90f;
        float notchY = cy + r * 0.34f;
        if (filled)
        {
            c.FillRect(cx - halfW, topY, halfW * 2f, notchY - topY + 0.5f, argb, r * 0.18f);
            // Smooth anti-aliased V-notch legs
            c.FillTriangle(cx - halfW, notchY - 0.5f, cx - halfW, botY, cx, notchY - 0.5f, argb);
            c.FillTriangle(cx + halfW, notchY - 0.5f, cx, notchY - 0.5f, cx + halfW, botY, argb);
        }
        else
        {
            c.DrawLine(cx - halfW, topY, cx + halfW, topY, argb, thick);
            c.DrawLine(cx - halfW, topY, cx - halfW, botY, argb, thick);
            c.DrawLine(cx + halfW, topY, cx + halfW, botY, argb, thick);
            c.DrawLine(cx - halfW, botY, cx, notchY, argb, thick);
            c.DrawLine(cx, notchY, cx + halfW, botY, argb, thick);
        }
    }

    private static void DrawVectorShareCurveSolid(IViewfinderCanvas c, float cx, float cy, float r, uint argb)
    {
        // Smooth anti-aliased right-pointing curved share arrow (TikTok style)
        float tipX = cx + r * 0.96f;
        float tipY = cy - r * 0.10f;
        float headX = cx + r * 0.06f;
        c.FillTriangle(headX, tipY - r * 0.72f, tipX, tipY, headX, tipY + r * 0.68f, argb);

        // Smooth tapered curved tail sweeping from bottom-left into the arrow head
        float p0x = cx - r * 0.92f, p0y = cy + r * 0.76f;
        float p1x = cx - r * 0.42f, p1y = cy - r * 0.18f;
        float p2x = headX + r * 0.06f, p2y = tipY - r * 0.24f;
        float b1x = cx - r * 0.26f, b1y = cy + r * 0.22f;
        float b2x = headX + r * 0.06f, b2y = tipY + r * 0.26f;
        c.FillTriangle(p0x, p0y, p1x, p1y, b1x, b1y, argb);
        c.FillTriangle(p1x, p1y, p2x, p2y, b2x, b2y, argb);
        c.FillTriangle(p1x, p1y, b2x, b2y, b1x, b1y, argb);
    }

    private static void DrawVectorHomeIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick, bool filled, uint doorCol)
    {
        float halfW = r * 0.86f;
        float roofY = cy - r * 0.86f;
        float eaveY = cy - r * 0.10f;
        float botY = cy + r * 0.86f;
        if (filled)
        {
            c.FillTriangle(cx, roofY, cx - halfW, eaveY + 0.5f, cx + halfW, eaveY + 0.5f, argb);
            c.FillRect(cx - halfW * 0.86f, eaveY - 0.5f, halfW * 1.72f, botY - eaveY + 0.5f, argb, r * 0.16f);
            c.FillRect(cx - r * 0.17f, cy + r * 0.18f, r * 0.34f, r * 0.68f, doorCol, r * 0.12f);
        }
        else
        {
            c.DrawLine(cx, roofY, cx - halfW, eaveY, argb, thick);
            c.DrawLine(cx, roofY, cx + halfW, eaveY, argb, thick);
            c.DrawLine(cx - halfW * 0.82f, eaveY, cx - halfW * 0.82f, botY, argb, thick);
            c.DrawLine(cx + halfW * 0.82f, eaveY, cx + halfW * 0.82f, botY, argb, thick);
            c.DrawLine(cx - halfW * 0.82f, botY, cx + halfW * 0.82f, botY, argb, thick);
            c.DrawRect(cx - r * 0.24f, cy + r * 0.22f, r * 0.48f, r * 0.63f, argb, thick * 0.9f);
        }
    }

    private static void DrawVectorReelsActiveIcon(IViewfinderCanvas c, float cx, float cy, float r, uint fillArgb, uint playArgb)
    {
        float sz = r * 1.75f;
        c.FillRect(cx - sz * 0.5f, cy - sz * 0.5f, sz, sz, fillArgb, r * 0.45f);
        // Crisp anti-aliased dark play triangle inside
        c.FillTriangle(
            cx - r * 0.24f, cy - r * 0.42f,
            cx + r * 0.44f, cy,
            cx - r * 0.24f, cy + r * 0.42f,
            playArgb);
    }

    private static void DrawVectorSearchIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float lr = r * 0.62f;
        float lcx = cx - r * 0.16f;
        float lcy = cy - r * 0.16f;
        c.DrawCircle(lcx, lcy, lr, argb, thick);
        c.DrawLine(lcx + lr * 0.72f, lcy + lr * 0.72f, cx + r * 0.88f, cy + r * 0.88f, argb, thick * 1.15f);
    }

    private static void DrawVectorShopBagIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float w = r * 1.48f;
        float h = r * 1.24f;
        c.DrawRect(cx - w * 0.5f, cy - h * 0.28f, w, h, argb, thick, r * 0.18f);
        // Rounded handle arch on top
        c.DrawLine(cx - r * 0.34f, cy - h * 0.28f, cx - r * 0.34f, cy - h * 0.66f, argb, thick);
        c.DrawLine(cx + r * 0.34f, cy - h * 0.28f, cx + r * 0.34f, cy - h * 0.66f, argb, thick);
        c.DrawLine(cx - r * 0.34f, cy - h * 0.66f, cx + r * 0.34f, cy - h * 0.66f, argb, thick);
    }

    private static void DrawVectorInboxIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick, uint dotCol)
    {
        float w = r * 1.62f;
        float h = r * 1.28f;
        c.DrawRect(cx - w * 0.5f, cy - h * 0.55f, w, h, argb, thick, r * 0.34f);
        c.DrawLine(cx - r * 0.34f, cy + h * 0.08f, cx + r * 0.34f, cy + h * 0.08f, argb, thick);
        c.DrawLine(cx - r * 0.18f, cy + h * 0.73f, cx - r * 0.42f, cy + h * 0.96f, argb, thick);
        c.FillCircle(cx + w * 0.46f, cy - h * 0.46f, MathF.Max(2.8f, r * 0.26f), dotCol);
    }

    private static void DrawVectorProfileIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        c.DrawCircle(cx, cy - r * 0.36f, r * 0.40f, argb, thick);
        float shY = cy + r * 0.72f;
        c.DrawLine(cx - r * 0.72f, shY, cx - r * 0.44f, cy + r * 0.26f, argb, thick);
        c.DrawLine(cx - r * 0.44f, cy + r * 0.26f, cx + r * 0.44f, cy + r * 0.26f, argb, thick);
        c.DrawLine(cx + r * 0.44f, cy + r * 0.26f, cx + r * 0.72f, shY, argb, thick);
    }

    private static void DrawVectorMusicNote(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        // Clean double beamed eighth note (♫)
        float x1 = cx - r * 0.45f;
        float x2 = cx + r * 0.65f;
        float headY = cy + r * 0.55f;
        float topY = cy - r * 0.72f;
        c.FillCircle(x1, headY, r * 0.32f, argb);
        c.FillCircle(x2, headY - r * 0.14f, r * 0.32f, argb);
        c.DrawLine(x1 + r * 0.24f, headY, x1 + r * 0.24f, topY, argb, thick);
        c.DrawLine(x2 + r * 0.24f, headY - r * 0.14f, x2 + r * 0.24f, topY - r * 0.18f, argb, thick);
        c.DrawLine(x1 + r * 0.24f, topY, x2 + r * 0.24f, topY - r * 0.18f, argb, thick * 1.4f);
    }

    private static void DrawVectorTuningSliders(IViewfinderCanvas c, float cx, float cy, float r, uint argb, uint fillBg, float thick)
    {
        float y1 = cy - r * 0.42f;
        float y2 = cy + r * 0.42f;
        c.DrawLine(cx - r, y1, cx + r, y1, argb, thick);
        c.FillCircle(cx + r * 0.34f, y1, r * 0.28f, fillBg);
        c.DrawCircle(cx + r * 0.34f, y1, r * 0.28f, argb, thick);

        c.DrawLine(cx - r, y2, cx + r, y2, argb, thick);
        c.FillCircle(cx - r * 0.34f, y2, r * 0.28f, fillBg);
        c.DrawCircle(cx - r * 0.34f, y2, r * 0.28f, argb, thick);
    }

    private static void DrawVectorLiveTvIcon(IViewfinderCanvas c, float cx, float cy, float r, uint argb, float thick)
    {
        float w = r * 2.15f;
        float h = r * 1.38f;
        float topY = cy - h * 0.36f;
        c.DrawRect(cx - w * 0.5f, topY, w, h, argb, thick, r * 0.26f);
        // V-antennae on top
        c.DrawLine(cx - r * 0.42f, topY - r * 0.46f, cx, topY, argb, thick);
        c.DrawLine(cx + r * 0.42f, topY - r * 0.46f, cx, topY, argb, thick);
        c.DrawText("LIVE", cx, topY + h * 0.52f, r * 0.72f, argb, bold: true, alignH: 1, alignV: 1, monospace: false);
    }

    private static void DrawVerticalGradientScrim(
        IViewfinderCanvas c,
        float x, float y, float w, float h,
        byte r, byte g, byte b,
        float maxAlpha,
        bool topToBottom)
    {
        if (w <= 0f || h <= 0f || maxAlpha <= 0.005f)
            return;

        const int bands = 10;
        float bandH = h / bands;
        for (int i = 0; i < bands; i++)
        {
            float t = (i + 0.5f) / bands;
            float strength = topToBottom ? (1f - t) : t;
            float alpha = maxAlpha * strength * strength;
            if (alpha <= 0.004f)
                continue;
            c.FillRect(x, y + i * bandH, w, bandH + 0.75f, Argb(r, g, b, alpha), 0f);
        }
    }

    public static uint Argb(byte r, byte g, byte b, float alpha)
    {
        uint a = (uint)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
        return (a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
    }
}
