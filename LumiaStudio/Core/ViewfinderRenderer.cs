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

    /// <summary>
    /// alignH: 0=Left, 1=Center, 2=Right.
    /// alignV: 0=Top,  1=Middle, 2=Bottom.
    /// </summary>
    void DrawText(string text, float x, float y, float fontSize, uint argb, bool bold = false, int alignH = 0, int alignV = 0, bool monospace = true);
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
    IReadOnlyList<StickerRenderLayer>? StickerLayers = null);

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
    public static readonly string[] StyleNames =
    [
        "Modern Mirrorless (Sony / Canon / Nikon)",
        "Rangefinder Classic (Leica M)",
        "Cinema / Camcorder (ARRI / RED)",
        "Retro Analog 35mm (Film SLR)",
        "iPhone Camera (iOS)",
        "Android Pro Camera (Pixel / Galaxy)",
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

        switch (Math.Clamp(s.Style, 0, 5))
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

            c.DrawText(s.CameraLabel, pad, ty, fs, white, true, 0, 1, true);
            float pillX = pad + MathF.Max(140f, s.CameraLabel.Length * 11.2f) * sc;
            DrawBadge(c, pillX, ty, 48f * sc, 26f * sc, s.SensorFormat, white, Argb(255, 255, 255, 0.14f * op), 14.5f * sc, sc);
            DrawBadge(c, pillX + 56f * sc, ty, 50f * sc, 26f * sc, "RAW", white, Argb(255, 255, 255, 0.14f * op), 14.5f * sc, sc);
            DrawBadge(c, pillX + 114f * sc, ty, 58f * sc, 26f * sc, s.FocusModeLabel, green, Argb(72, 232, 136, 0.14f * op), 14.5f * sc, sc);

            DrawBatteryIcon(c, w - pad - 38f * sc, ty, 34f * sc, 16f * sc, 0.92f, white, green, sc);
            c.DrawText("92%", w - pad - 48f * sc, ty, 15.5f * sc, whiteSoft, false, 2, 1, true);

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
            string shutter = EstimateShutterSpeed(s.FNumber, s.ExposureEv);
            string readout = $"{shutter}    {FormatFNumber(s.FNumber)}    {MathF.Round(s.FocalLengthMm):0}mm    {s.FocusMeters:0.0}m";
            c.DrawText(readout, w * 0.5f, ly, 18.5f * sc, ledRed, true, 1, 1, true);
            c.DrawText(s.CameraLabel.ToUpperInvariant(), marginX + fw, marginY - 12f * sc, 15.5f * sc, brightline, false, 2, 2, true);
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

            c.FillCircle(pad + 7f * sc, topY, 6.5f * sc, recRed);
            c.DrawText("REC", pad + 20f * sc, topY, 17f * sc, recRed, true, 0, 1, true);
            c.DrawText(s.TimecodeText, pad + 74f * sc, topY, 17f * sc, white, true, 0, 1, true);
            if (w >= 760f * sc)
                c.DrawText(s.CameraLabel.ToUpperInvariant(), cx, topY, 15.5f * sc, whiteSoft, true, 1, 1, true);
            string resTag = FormatCinemaResolutionLabel(w, h);
            c.DrawText($"{resTag}  23.976p", w - pad - 54f * sc, topY, 15.5f * sc, white, false, 2, 1, true);
            DrawBatteryIcon(c, w - pad - 38f * sc, topY, 34f * sc, 16f * sc, 0.88f, white, Argb(72, 232, 136, 0.92f * op), sc);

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
            string shutter = EstimateShutterSpeed(s.FNumber, s.ExposureEv);
            int filmIso = EstimateIso(s.FNumber, s.ExposureEv, film35mm: true);
            c.DrawText($"{shutter}   {FormatFNumber(s.FNumber)}   {MathF.Round(s.FocalLengthMm):0}mm   ISO {filmIso}", pad + 18f * sc, by, 18f * sc, filmAmber, true, 0, 2, true);
            c.DrawText("EXP 24", w - pad - 18f * sc, pad + 26f * sc, 16.5f * sc, warmWhite, false, 2, 0, true);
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
        uint barBg = Argb(0, 0, 0, 0.62f * op);
        uint pillBg = Argb(18, 18, 20, 0.58f * op);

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
                DrawIosFlashIcon(c, w * 0.11f, ty, 13f * sc, white, sc);
                DrawIosLivePhotoIcon(c, w * 0.28f, ty, 12f * sc, iosYellow, sc);
                DrawBadge(c, w * 0.49f, ty, 58f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.16f * op), 15.5f * sc, sc);
                c.DrawText(FormatFNumber(s.FNumber).ToLowerInvariant(), w * 0.70f, ty, 18.5f * sc, white, true, 1, 1, false);
                c.DrawText(arLabel, w * 0.88f, ty, 18.5f * sc, whiteSoft, true, 1, 1, false);

                float zoomY = viewY + viewH - 34f * sc;
                DrawIosZoomPills(c, w * 0.5f, zoomY, zoomLabels, activeZoomIdx, pillBg, white, iosYellow, sc, true);

                c.FillRect(0, h - botBarH, w, botBarH, barBg);

                float modeY = h - botBarH + 34f * sc;
                c.DrawText("VIDEO", w * 0.22f, modeY, 17.5f * sc, whiteSoft, true, 1, 1, false);
                c.DrawText("PHOTO", w * 0.50f, modeY, 19.0f * sc, isPortraitMode ? whiteSoft : iosYellow, true, 1, 1, false);
                c.DrawText("PORTRAIT", w * 0.78f, modeY, 17.5f * sc, isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);

                float shutterY = h - botBarH + 114f * sc;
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
                DrawIosFlashIcon(c, lx, h * 0.16f, 13f * sc, white, sc);
                DrawIosLivePhotoIcon(c, lx, h * 0.35f, 12f * sc, iosYellow, sc);
                DrawBadge(c, lx, h * 0.54f, 54f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.16f * op), 14.5f * sc, sc);
                c.DrawText(FormatFNumber(s.FNumber).ToLowerInvariant(), lx, h * 0.72f, 17f * sc, white, true, 1, 1, false);
                c.DrawText(arLabel, lx, h * 0.87f, 16.5f * sc, whiteSoft, true, 1, 1, false);

                DrawIosZoomPills(c, viewX + viewW - 36f * sc, h * 0.5f, zoomLabels, activeZoomIdx, pillBg, white, iosYellow, sc, false);

                c.FillRect(w - rightBarW, 0, rightBarW, h, barBg);
                float modeX = w - rightBarW + 44f * sc;
                c.DrawText("VIDEO", modeX, h * 0.34f, 15.5f * sc, whiteSoft, true, 1, 1, false);
                c.DrawText("PHOTO", modeX, h * 0.50f, 17.0f * sc, isPortraitMode ? whiteSoft : iosYellow, true, 1, 1, false);
                c.DrawText("PORTRAIT", modeX, h * 0.66f, 15.5f * sc, isPortraitMode ? iosYellow : whiteSoft, true, 1, 1, false);

                float shutterX = w - rightBarW + 124f * sc;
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
        uint barBg = Argb(12, 14, 18, 0.66f * op);
        uint pillBg = Argb(24, 28, 36, 0.72f * op);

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
                DrawBadge(c, 54f * sc, ty, 58f * sc, 28f * sc, "PRO", proAmber, Argb(255, 196, 64, 0.16f * op), 15f * sc, sc);
                DrawBadge(c, 122f * sc, ty, 58f * sc, 28f * sc, "RAW", white, Argb(255, 255, 255, 0.14f * op), 15f * sc, sc);
                DrawBadge(c, 194f * sc, ty, 66f * sc, 28f * sc, "50MP", white, Argb(255, 255, 255, 0.14f * op), 15f * sc, sc);
                c.DrawText($"{MathF.Round(s.FocalLengthMm):0}mm  {FormatFNumber(s.FNumber)}", w - 26f * sc, ty, 17.5f * sc, whiteSoft, true, 2, 1, true);

                float zoomY = viewY + viewH - 36f * sc;
                DrawIosZoomPills(c, w * 0.5f, zoomY, zoomLabels, activeZoomIdx, pillBg, white, proAmber, sc, true);

                c.FillRect(0, h - botBarH, w, botBarH, barBg);

                float paramY = h - botBarH + 36f * sc;
                string shutter = EstimateShutterSpeed(s.FNumber, s.ExposureEv);
                string evVal = $"{(s.ExposureEv >= 0 ? "+" : "")}{s.ExposureEv:0.1}";
                string isoVal = EstimateIso(s.FNumber, s.ExposureEv).ToString(CultureInfo.InvariantCulture);
                DrawAndroidParamCell(c, w * 0.11f, paramY, "ISO", isoVal, whiteSoft, white, sc);
                DrawAndroidParamCell(c, w * 0.30f, paramY, "SPEED", shutter, whiteSoft, white, sc);
                DrawAndroidParamCell(c, w * 0.50f, paramY, "EV", evVal, whiteSoft, proAmber, sc);
                DrawAndroidParamCell(c, w * 0.70f, paramY, "FOCUS", $"{s.FocusMeters:0.0}m", whiteSoft, accent, sc);
                DrawAndroidParamCell(c, w * 0.89f, paramY, "WB", $"{s.Kelvin}K", whiteSoft, white, sc);

                float modeY = h - botBarH + 92f * sc;
                c.DrawText("PORTRAIT", w * 0.18f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                c.DrawText("PHOTO", w * 0.42f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);
                c.DrawText("PRO", w * 0.61f, modeY, 18f * sc, proAmber, true, 1, 1, false);
                c.FillRect(w * 0.61f - 18f * sc, modeY + 14f * sc, 36f * sc, 2.8f * sc, proAmber, 1.4f * sc);
                c.DrawText("VIDEO", w * 0.82f, modeY, 16.5f * sc, whiteSoft, true, 1, 1, false);

                float shutterY = h - botBarH + 166f * sc;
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
                DrawBadge(c, 54f * sc, ty, 58f * sc, 28f * sc, "PRO", proAmber, pillBg, 15f * sc, sc);
                DrawBadge(c, 120f * sc, ty, 56f * sc, 28f * sc, "RAW", white, pillBg, 15f * sc, sc);
                DrawBadge(c, 190f * sc, ty, 64f * sc, 28f * sc, "50MP", white, pillBg, 15f * sc, sc);

                c.FillRect(0, h - botStripH, viewW, botStripH, barBg);
                float py = h - botStripH * 0.5f;
                string shutter = EstimateShutterSpeed(s.FNumber, s.ExposureEv);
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
                c.DrawText("PHOTO", modeX, h * 0.34f, 15f * sc, whiteSoft, true, 1, 1, false);
                c.DrawText("PRO", modeX, h * 0.50f, 16.5f * sc, proAmber, true, 1, 1, false);
                c.DrawText("VIDEO", modeX, h * 0.66f, 15f * sc, whiteSoft, true, 1, 1, false);

                float shutterX = w - rightBarW + 114f * sc;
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

    public static uint Argb(byte r, byte g, byte b, float alpha)
    {
        uint a = (uint)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
        return (a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
    }
}
