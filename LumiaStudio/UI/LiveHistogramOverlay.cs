using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Option 1 — Obsidian Glass Studio Scope Floating Live Histogram.
/// Adapts seamlessly to all 23 Dark and Light Lumia Studio themes (high-contrast ink curves
/// &amp; charcoal luma outline on Light themes; luminous translucent curves &amp; white luma outline
/// on Dark themes), with 3 view modes (RGB Overlay, Luma Only, RGB Split), Log/Sqrt vs Linear
/// scaling, Shadow/Highlight clipping lights, Opacity control, and Click-Through Lock.
/// </summary>
public sealed class LiveHistogramOverlay
{
    private const float ClipWarnThresholdPct = 1.5f;

    private readonly float[] _normR = new float[256];
    private readonly float[] _normG = new float[256];
    private readonly float[] _normB = new float[256];
    private readonly float[] _normY = new float[256];
    private readonly float[] _smR   = new float[256];
    private readonly float[] _smG   = new float[256];
    private readonly float[] _smB   = new float[256];
    private readonly float[] _smY   = new float[256];
    private readonly float[] _smTmp = new float[256];
    private readonly float[] _pctBuf = new float[248]; // Interior bins 4..251 for 97th-percentile outlier cap
    private readonly Vector2[] _polyPts = new Vector2[258];

    private uint _normalizedRev = uint.MaxValue;
    private bool _normalizedLog = true;

    public bool IsOpen { get; set; } = false;

    public void Draw(LiveHistogramBridgeIpc? ipc, StudioConfig cfg, Action saveConfig)
    {
        if (ipc == null)
            return;

        ipc.SetEnabled(IsOpen);
        if (!IsOpen)
            return;

        ipc.Poll();

        bool isLight = StudioTheme.IsLightTheme;
        var pal      = StudioTheme.ActivePalette;
        Vector4 acc  = StudioTheme.AccentColor;
        Vector4 accTxt = StudioTheme.AdaptText(acc);

        float opacity = Math.Clamp(cfg.HistogramOpacity, 0.35f, 1.00f);
        bool locked   = cfg.HistogramLocked;

        ImGui.SetNextWindowSize(new Vector2(286f, 162f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(236f, 128f), new Vector2(640f, 380f));

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar |
                    ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse |
                    ImGuiWindowFlags.NoDocking;
        if (locked)
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;

        Vector4 winBg = isLight
            ? new Vector4(pal.PopupBg.X, pal.PopupBg.Y, pal.PopupBg.Z, Math.Clamp(opacity * 0.96f, 0.45f, 0.98f))
            : new Vector4(pal.PopupBg.X, pal.PopupBg.Y, pal.PopupBg.Z, Math.Clamp(opacity * 0.92f, 0.38f, 0.96f));
        Vector4 winBorder = isLight
            ? new Vector4(accTxt.X, accTxt.Y, accTxt.Z, 0.58f)
            : new Vector4(acc.X, acc.Y, acc.Z, 0.55f);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.15f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, winBg);
        ImGui.PushStyleColor(ImGuiCol.Border, winBorder);

        bool open = IsOpen;
        if (ImGui.Begin("##LumiaLiveHistogram", ref open, flags))
        {
            var dl = ImGui.GetWindowDrawList();
            Vector2 wPos = ImGui.GetWindowPos();
            Vector2 wSz  = ImGui.GetWindowSize();

            // Subtle header backdrop band (matches Option 1 Obsidian Glass / Daylight Paper header)
            float headerH = 26f;
            Vector4 hdrBg = isLight
                ? new Vector4(pal.CardTop.X, pal.CardTop.Y, pal.CardTop.Z, Math.Clamp(opacity * 0.98f, 0.55f, 1.0f))
                : new Vector4(pal.WinBg.X * 0.85f, pal.WinBg.Y * 0.85f, pal.WinBg.Z * 0.85f, Math.Clamp(opacity * 0.94f, 0.45f, 0.96f));
            dl.AddRectFilled(wPos, new Vector2(wPos.X + wSz.X, wPos.Y + headerH),
                ImGui.ColorConvertFloat4ToU32(hdrBg), 8f, ImDrawFlags.RoundCornersTop);
            dl.AddLine(new Vector2(wPos.X, wPos.Y + headerH), new Vector2(wPos.X + wSz.X, wPos.Y + headerH),
                ImGui.ColorConvertFloat4ToU32(new Vector4(winBorder.X, winBorder.Y, winBorder.Z, isLight ? 0.30f : 0.25f)), 1f);

            // Row 1: Title + Mode Pill + Scale Pill + Opacity Popup + Lock + Close
            ImGui.SetCursorPosY(4f);
            ImGui.TextColored(accTxt, locked ? "Histogram [Locked]" : "Histogram");

            string modeLbl = cfg.HistogramMode switch
            {
                1 => "Luma",
                2 => "Split",
                _ => "RGB",
            };
            string scaleLbl = cfg.HistogramLogScale ? "Log" : "Lin";
            string opLbl    = $"{(int)MathF.Round(opacity * 100f)}%";

            float btnH = 18f;
            float modeW  = ImGui.CalcTextSize(modeLbl).X + 10f;
            float scaleW = ImGui.CalcTextSize(scaleLbl).X + 10f;
            float opW    = ImGui.CalcTextSize(opLbl).X + 8f;
            float lockW  = 20f;
            float closeW = 18f;
            float ctrlTotalW = modeW + scaleW + opW + lockW + closeW + 12f;

            float rightStartX = wSz.X - 8f - ctrlTotalW;
            if (rightStartX > ImGui.GetCursorPosX() + 6f)
            {
                ImGui.SameLine();
                ImGui.SetCursorPos(new Vector2(rightStartX, 4f));
            }
            else
            {
                ImGui.SameLine(0, 4f);
            }

            if (DrawMiniHeaderPill("##hist_mode", modeLbl, new Vector2(modeW, btnH), accTxt, active: true, isLight))
            {
                cfg.HistogramMode = (cfg.HistogramMode + 1) % 3;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Cycle display mode: RGB Overlay -> Luma Only -> RGB Split.");

            ImGui.SameLine(0, 3f);
            if (DrawMiniHeaderPill("##hist_scale", scaleLbl, new Vector2(scaleW, btnH), accTxt, active: cfg.HistogramLogScale, isLight))
            {
                cfg.HistogramLogScale = !cfg.HistogramLogScale;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Toggle vertical scale: Log/Sqrt (perceptual, easier to read) vs Linear.");

            ImGui.SameLine(0, 3f);
            if (DrawMiniHeaderPill("##hist_op", opLbl, new Vector2(opW, btnH), StudioTheme.UiTextSecondary, active: false, isLight))
                ImGui.OpenPopup("##hist_op_pop");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Adjust window background opacity (35% - 100%).");

            if (ImGui.BeginPopup("##hist_op_pop"))
            {
                ImGui.TextColored(accTxt, "Histogram Opacity");
                ImGui.SetNextItemWidth(140f);
                float op = opacity;
                if (ImGui.SliderFloat("##hist_op_sl", ref op, 0.35f, 1.00f, "%.0f%%"))
                {
                    cfg.HistogramOpacity = Math.Clamp(op, 0.35f, 1.00f);
                    saveConfig();
                }
                ImGui.EndPopup();
            }

            ImGui.SameLine(0, 3f);
            if (DrawMiniLockButton("##hist_lock", new Vector2(lockW, btnH), locked, isLight))
            {
                cfg.HistogramLocked = !cfg.HistogramLocked;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lock window (Click-Through mode so camera drag never moves it).\nTo unlock later, right-click the Histogram icon in Color Studio or Mini Bar.");

            ImGui.SameLine(0, 3f);
            if (DrawMiniHeaderPill("##hist_close", "x", new Vector2(closeW, btnH), StudioTheme.UiTextSecondary, active: false, isLight))
                IsOpen = false;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Close Live Histogram (0% GPU overhead & 0 KB VRAM when closed).");

            // Row 2: Clipping Indicators + Live Telemetry
            ImGui.SetCursorPosY(headerH + 4f);
            float shClip = ipc.HasLiveData ? ipc.ShadowClipPct : 0f;
            float hiClip = ipc.HasLiveData ? ipc.HighlightClipPct : 0f;
            bool shWarn  = ipc.HasLiveData && shClip >= ClipWarnThresholdPct;
            bool hiWarn  = ipc.HasLiveData && hiClip >= ClipWarnThresholdPct;

            Vector4 shCol = isLight
                ? (shWarn ? new Vector4(0.01f, 0.45f, 0.85f, 1f) : new Vector4(0.24f, 0.46f, 0.68f, 0.85f))
                : (shWarn ? new Vector4(0.22f, 0.74f, 0.98f, 1f) : new Vector4(0.56f, 0.76f, 0.92f, 0.72f));
            Vector4 hiCol = isLight
                ? (hiWarn ? new Vector4(0.84f, 0.14f, 0.18f, 1f) : new Vector4(0.68f, 0.30f, 0.34f, 0.85f))
                : (hiWarn ? new Vector4(0.98f, 0.30f, 0.32f, 1f) : new Vector4(0.94f, 0.58f, 0.60f, 0.72f));

            Vector2 row2Start = ImGui.GetCursorScreenPos();
            float row2H = ImGui.GetTextLineHeight();
            float dotY  = row2Start.Y + row2H * 0.5f;

            // Shadow Clip dot + %
            Vector2 shDot = new(row2Start.X + 4.5f, dotY);
            if (shWarn)
                dl.AddCircleFilled(shDot, 5.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(shCol.X, shCol.Y, shCol.Z, isLight ? 0.25f : 0.34f)), 12);
            dl.AddCircleFilled(shDot, 3.0f, ImGui.ColorConvertFloat4ToU32(shCol), 12);
            string shTxt = $"{shClip:F1}%";
            dl.AddText(new Vector2(row2Start.X + 12f, row2Start.Y), ImGui.ColorConvertFloat4ToU32(shCol), shTxt);

            // Center status label
            string midTxt = ipc.HasLiveData
                ? (ipc.IsHdrInput ? "HDR · 20 Hz" : "20 Hz · Live")
                : "Waiting for Bridge...";
            Vector2 midSz = ImGui.CalcTextSize(midTxt);
            float availW = ImGui.GetContentRegionAvail().X;
            dl.AddText(new Vector2(row2Start.X + (availW - midSz.X) * 0.5f, row2Start.Y),
                ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextMuted), midTxt);

            // Highlight Clip % + dot
            string hiTxt = $"{hiClip:F1}%";
            Vector2 hiSz = ImGui.CalcTextSize(hiTxt);
            Vector2 hiDot = new(row2Start.X + availW - 4.5f, dotY);
            if (hiWarn)
                dl.AddCircleFilled(hiDot, 5.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(hiCol.X, hiCol.Y, hiCol.Z, isLight ? 0.25f : 0.34f)), 12);
            dl.AddCircleFilled(hiDot, 3.0f, ImGui.ColorConvertFloat4ToU32(hiCol), 12);
            dl.AddText(new Vector2(row2Start.X + availW - 12f - hiSz.X, row2Start.Y), ImGui.ColorConvertFloat4ToU32(hiCol), hiTxt);

            ImGui.InvisibleButton("##hist_clip_row", new Vector2(MathF.Max(60f, availW), row2H));
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(
                    $"Shadow Clipping (Luma <= 2): {shClip:F2}%{(shWarn ? "  [Crushed Blacks!]" : "")}\n" +
                    $"Highlight Clipping (Luma >= 253): {hiClip:F2}%{(hiWarn ? "  [Blown Highlights!]" : "")}\n" +
                    $"Samples: {ipc.TotalSamples:N0} px (Hardware Mipmap · Zero Stall)");
            }

            // Row 3: Histogram Scope Canvas (Dark Studio Scope backing in BOTH Dark & Light themes for maximum RGB pop!)
            Vector2 canvasPos = ImGui.GetCursorScreenPos();
            Vector2 canvasSz  = ImGui.GetContentRegionAvail();
            canvasSz.X = MathF.Max(120f, canvasSz.X);
            canvasSz.Y = MathF.Max(58f, canvasSz.Y);
            Vector2 canvasMax = canvasPos + canvasSz;

            Vector4 wellBg = isLight
                ? new Vector4(0.075f, 0.098f, 0.138f, Math.Clamp(opacity * 0.92f, 0.58f, 0.96f))
                : new Vector4(0.022f, 0.044f, 0.065f, Math.Clamp(opacity * 0.84f, 0.40f, 0.92f));
            Vector4 wellBorder = isLight
                ? new Vector4(0.18f, 0.24f, 0.34f, 0.48f)
                : new Vector4(0.58f, 0.68f, 0.78f, 0.22f);

            dl.AddRectFilled(canvasPos, canvasMax, ImGui.ColorConvertFloat4ToU32(wellBg), 4f);
            dl.AddRect(canvasPos, canvasMax, ImGui.ColorConvertFloat4ToU32(wellBorder), 4f, ImDrawFlags.None, 1f);

            // 3 px Black -> White tonal reference strip along the bottom edge of the scope well
            const float gradH = 3.0f;
            Vector2 gradMin = new(canvasPos.X + 2f, canvasMax.Y - gradH - 1.5f);
            Vector2 gradMax = new(canvasMax.X - 2f, canvasMax.Y - 1.5f);
            uint gradBlack = ImGui.ColorConvertFloat4ToU32(new Vector4(0.04f, 0.05f, 0.07f, 0.95f));
            uint gradWhite = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.96f, 0.98f, 0.95f));
            dl.AddRectFilledMultiColor(gradMin, gradMax, gradBlack, gradWhite, gradWhite, gradBlack);

            // 4-Zone Exposure Vertical Gridlines (Blacks | Shadows | Midtones | Highlights)
            uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.68f, 0.76f, 0.86f, isLight ? 0.20f : 0.16f));
            for (int z = 1; z <= 3; z++)
            {
                float gx = MathF.Floor(canvasPos.X + (canvasSz.X * z) * 0.25f) + 0.5f;
                dl.AddLine(new Vector2(gx, canvasPos.Y + 2f), new Vector2(gx, gradMin.Y - 1.5f), gridCol, 1f);
            }

            if (ipc.HasLiveData)
            {
                EnsureNormalizedBins(ipc, cfg.HistogramLogScale);

                float padX = 2f;
                float padTop = 3f;
                float padBot = gradH + 3.5f;
                Vector2 plotMin = new(canvasPos.X + padX, canvasPos.Y + padTop);
                Vector2 plotSz  = new(MathF.Max(40f, canvasSz.X - padX * 2f), MathF.Max(22f, canvasSz.Y - padTop - padBot));

                if (cfg.HistogramMode == 1)
                {
                    // Luma Only (crisp silver-white over dark scope well)
                    uint yFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.88f, 0.92f, 0.96f, 0.30f));
                    uint yLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.98f, 1.00f, 0.94f));
                    DrawChannelCurve(dl, _normY, plotMin, plotSz, yFill, yLine, 1.35f);
                }
                else if (cfg.HistogramMode == 2)
                {
                    // RGB Split (3 stacked horizontal bands)
                    float gap = 3f;
                    float bandH = MathF.Max(10f, (plotSz.Y - gap * 2f) / 3f);
                    Vector2 bandSz = new(plotSz.X, bandH);

                    uint rFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.27f, 0.27f, 0.42f));
                    uint rLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.99f, 0.48f, 0.48f, 0.94f));
                    uint gFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.15f, 0.80f, 0.40f, 0.38f));
                    uint gLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.34f, 0.92f, 0.54f, 0.94f));
                    uint bFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.24f, 0.54f, 0.99f, 0.42f));
                    uint bLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.46f, 0.72f, 1.00f, 0.96f));

                    DrawChannelCurve(dl, _normR, plotMin, bandSz, rFill, rLine, 1.25f);
                    DrawChannelCurve(dl, _normG, plotMin + new Vector2(0f, bandH + gap), bandSz, gFill, gLine, 1.25f);
                    DrawChannelCurve(dl, _normB, plotMin + new Vector2(0f, (bandH + gap) * 2f), bandSz, bFill, bLine, 1.25f);
                }
                else
                {
                    // RGB Overlay + crisp white Luma outline (maximum contrast on both Dark & Light themes)
                    uint rFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.26f, 0.26f, 0.34f));
                    uint rLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.99f, 0.46f, 0.46f, 0.90f));
                    uint gFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.80f, 0.40f, 0.30f));
                    uint gLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.32f, 0.92f, 0.52f, 0.90f));
                    uint bFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.24f, 0.54f, 0.99f, 0.34f));
                    uint bLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.44f, 0.72f, 1.00f, 0.92f));
                    uint yLine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.98f, 1.00f, 0.84f));

                    DrawChannelCurve(dl, _normB, plotMin, plotSz, bFill, bLine, 1.15f);
                    DrawChannelCurve(dl, _normG, plotMin, plotSz, gFill, gLine, 1.15f);
                    DrawChannelCurve(dl, _normR, plotMin, plotSz, rFill, rLine, 1.15f);
                    DrawChannelCurve(dl, _normY, plotMin, plotSz, 0u, yLine, 1.35f);
                }
            }
            else
            {
                string waitTxt = "No frame data yet — ensure ReShade Bridge is active";
                Vector2 wtSz = ImGui.CalcTextSize(waitTxt);
                if (wtSz.X < canvasSz.X - 10f)
                {
                    dl.AddText(canvasPos + (canvasSz - wtSz) * 0.5f,
                        ImGui.ColorConvertFloat4ToU32(new Vector4(0.66f, 0.74f, 0.82f, 0.80f)), waitTxt);
                }
            }

            ImGui.Dummy(canvasSz);
        }
        ImGui.End();

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    private void EnsureNormalizedBins(LiveHistogramBridgeIpc ipc, bool logScale)
    {
        if (_normalizedRev == ipc.LastFrameRev && _normalizedLog == logScale)
            return;

        // 1. 2-pass 5-tap Gaussian smoothing [1, 4, 6, 4, 1]/16 on interior bins 1..254 (preserves exact clipping at 0 & 255)
        Smooth5Tap2Pass(ipc.BinR, _smR, _smTmp);
        Smooth5Tap2Pass(ipc.BinG, _smG, _smTmp);
        Smooth5Tap2Pass(ipc.BinB, _smB, _smTmp);
        Smooth5Tap2Pass(ipc.BinLuma, _smY, _smTmp);

        // 2. Robust 97th-percentile outlier cap across interior bins 4..251 so bright backlit windows
        //    never crush shadow/skin midtones flat against the bottom of the scope!
        for (int i = 4; i <= 251; i++)
        {
            float m = MathF.Max(MathF.Max(_smR[i], _smG[i]), MathF.Max(_smB[i], _smY[i]));
            _pctBuf[i - 4] = m;
        }
        Array.Sort(_pctBuf);
        float peak = _pctBuf[240] * 1.12f; // 97th percentile (240 / 247) + 12% top breathing room

        // Fallback if scene is purely solid black or solid white (loading screen / fade-out)
        if (peak <= 1.0f)
        {
            peak = 1.0f;
            for (int i = 0; i < 256; i++)
            {
                float m = MathF.Max(MathF.Max(_smR[i], _smG[i]), MathF.Max(_smB[i], _smY[i]));
                if (m > peak) peak = m;
            }
        }

        float invPeak = 1.0f / MathF.Max(peak, 1f);
        ApplyScale(_smR, _normR, invPeak, logScale);
        ApplyScale(_smG, _normG, invPeak, logScale);
        ApplyScale(_smB, _normB, invPeak, logScale);
        ApplyScale(_smY, _normY, invPeak, logScale);

        _normalizedRev = ipc.LastFrameRev;
        _normalizedLog = logScale;
    }

    private static void Smooth5Tap2Pass(uint[] src, float[] dst, float[] tmp)
    {
        for (int i = 0; i < 256; i++)
            dst[i] = src[i];

        for (int pass = 0; pass < 2; pass++)
        {
            tmp[0] = dst[0];
            tmp[255] = dst[255];
            for (int i = 1; i <= 254; i++)
            {
                float vM2 = dst[i >= 2 ? i - 2 : 0];
                float vM1 = dst[i - 1];
                float v0  = dst[i];
                float vP1 = dst[i + 1];
                float vP2 = dst[i <= 253 ? i + 2 : 255];
                tmp[i] = (vM2 + 4f * vM1 + 6f * v0 + 4f * vP1 + vP2) * 0.0625f;
            }
            Array.Copy(tmp, dst, 256);
        }
    }

    private static void ApplyScale(float[] src, float[] dst, float invPeak, bool logScale)
    {
        const float logK = 10.0f;
        float invLogNorm = 1.0f / MathF.Log(1.0f + logK);

        for (int i = 0; i < 256; i++)
        {
            float v = Math.Clamp(src[i] * invPeak, 0f, 1f);
            dst[i] = logScale ? (MathF.Log(1.0f + logK * v) * invLogNorm) : v;
        }
    }

    private void DrawChannelCurve(ImDrawListPtr dl, float[] norm, Vector2 plotMin, Vector2 plotSz, uint fillCol, uint strokeCol, float thickness)
    {
        float baseY = plotMin.Y + plotSz.Y;
        float usableH = MathF.Max(4f, plotSz.Y - 1f);
        float inv255 = 1.0f / 255.0f;

        if (fillCol != 0u)
        {
            // Draw filled vertical bars/quads (convex-safe in ImGui DrawList, zero self-intersection artifacts!)
            float barW = plotSz.X / 256f;
            float drawW = MathF.Max(1.05f, barW + 0.35f);
            for (int i = 0; i < 256; i++)
            {
                float h = norm[i] * usableH;
                if (h < 0.4f) continue;
                float x0 = plotMin.X + i * barW;
                dl.AddRectFilled(new Vector2(x0, baseY - h), new Vector2(MathF.Min(plotMin.X + plotSz.X, x0 + drawW), baseY), fillCol);
            }
        }

        if (strokeCol != 0u)
        {
            for (int i = 0; i < 256; i++)
            {
                float x = plotMin.X + (i * inv255) * plotSz.X;
                float y = baseY - norm[i] * usableH;
                _polyPts[i] = new Vector2(x, y);
            }
            dl.AddPolyline(ref _polyPts[0], 256, strokeCol, ImDrawFlags.None, thickness);
        }
    }

    private static bool DrawMiniHeaderPill(string id, string label, Vector2 size, Vector4 accent, bool active, bool isLight)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = p0 + size;
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();

        Vector4 bg = active
            ? new Vector4(accent.X, accent.Y, accent.Z, isLight ? (hov ? 0.24f : 0.16f) : (hov ? 0.30f : 0.20f))
            : (isLight
                ? new Vector4(0.18f, 0.24f, 0.32f, hov ? 0.16f : 0.08f)
                : new Vector4(0.60f, 0.68f, 0.78f, hov ? 0.22f : 0.12f));
        Vector4 fg = active
            ? accent
            : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);

        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(bg), 4f);
        Vector2 ts = ImGui.CalcTextSize(label);
        dl.AddText(p0 + new Vector2((size.X - ts.X) * 0.5f, (size.Y - ts.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(fg), label);
        return clicked;
    }

    private static bool DrawMiniLockButton(string id, Vector2 size, bool locked, bool isLight)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = p0 + size;
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();

        Vector4 fg = locked
            ? StudioTheme.StatusAmber
            : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        Vector4 bg = locked
            ? new Vector4(StudioTheme.StatusAmber.X, StudioTheme.StatusAmber.Y, StudioTheme.StatusAmber.Z, isLight ? 0.20f : 0.24f)
            : (isLight
                ? new Vector4(0.18f, 0.24f, 0.32f, hov ? 0.16f : 0.08f)
                : new Vector4(0.60f, 0.68f, 0.78f, hov ? 0.22f : 0.12f));

        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(bg), 4f);

        // Crisp vector padlock icon
        Vector2 c = (p0 + p1) * 0.5f;
        uint col = ImGui.ColorConvertFloat4ToU32(fg);
        dl.AddRectFilled(c + new Vector2(-4f, -0.5f), c + new Vector2(4f, 5.0f), col, 1.2f);
        if (locked)
            dl.PathArcTo(c + new Vector2(0f, -0.8f), 2.8f, MathF.PI, MathF.PI * 2f, 10);
        else
            dl.PathArcTo(c + new Vector2(1.2f, -1.6f), 2.8f, MathF.PI * 1.05f, MathF.PI * 1.92f, 10);
        dl.PathStroke(col, ImDrawFlags.None, 1.3f);

        return clicked;
    }
}
