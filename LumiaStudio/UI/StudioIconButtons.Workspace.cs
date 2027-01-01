using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

public static partial class StudioIconButtons
{
    public static bool DrawToolUndoButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Curved U-turn arrow pointing left (Undo)
        Vector2 tip   = new(c.X - 6.0f, c.Y - 2.2f);
        Vector2 topR  = new(c.X + 1.5f, c.Y - 2.2f);
        Vector2 arcC  = new(c.X + 1.5f, c.Y + 1.6f);
        float arcR    = 3.8f;

        // Top horizontal stem
        dl.AddLine(tip + new Vector2(1.0f, 0f), topR, col, 1.6f);

        // Right semicircle curve
        const int segs = 10;
        Vector2 prev = topR;
        for (int i = 1; i <= segs; i++)
        {
            float a = -MathF.PI * 0.5f + (i / (float)segs) * MathF.PI;
            Vector2 pt = arcC + new Vector2(MathF.Cos(a), MathF.Sin(a)) * arcR;
            dl.AddLine(prev, pt, col, 1.6f);
            prev = pt;
        }
        // Bottom short tail
        dl.AddLine(prev, new Vector2(c.X - 3.2f, arcC.Y + arcR), col, 1.6f);

        // Crisp arrowhead pointing left
        dl.AddLine(tip, tip + new Vector2(3.4f, -3.0f), col, 1.6f);
        dl.AddLine(tip, tip + new Vector2(3.4f,  3.0f), col, 1.6f);

        return clicked;
    }

    public static bool DrawToolRedoButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Curved U-turn arrow pointing right (Redo)
        Vector2 tip   = new(c.X + 6.0f, c.Y - 2.2f);
        Vector2 topL  = new(c.X - 1.5f, c.Y - 2.2f);
        Vector2 arcC  = new(c.X - 1.5f, c.Y + 1.6f);
        float arcR    = 3.8f;

        dl.AddLine(topL, tip - new Vector2(1.0f, 0f), col, 1.6f);

        const int segs = 10;
        Vector2 prev = topL;
        for (int i = 1; i <= segs; i++)
        {
            float a = -MathF.PI * 0.5f - (i / (float)segs) * MathF.PI;
            Vector2 pt = arcC + new Vector2(MathF.Cos(a), MathF.Sin(a)) * arcR;
            dl.AddLine(prev, pt, col, 1.6f);
            prev = pt;
        }
        dl.AddLine(prev, new Vector2(c.X + 3.2f, arcC.Y + arcR), col, 1.6f);

        // Crisp arrowhead pointing right
        dl.AddLine(tip, tip + new Vector2(-3.4f, -3.0f), col, 1.6f);
        dl.AddLine(tip, tip + new Vector2(-3.4f,  3.0f), col, 1.6f);

        return clicked;
    }

    public static bool DrawToolStoreBButton(string id, bool hasSnapshotB, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.32f, 0.85f, 0.98f, 1f);
        bool clicked = DrawToolButtonBase(id, size, false, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Snapshot frame with centered '+' (Capture Snapshot B)
        float hw = 6.2f, hh = 5.2f;
        dl.AddRect(c - new Vector2(hw, hh), c + new Vector2(hw, hh), col, 2.0f, ImDrawFlags.None, 1.45f);

        // '+' inside frame
        dl.AddLine(new Vector2(c.X - 3.0f, c.Y), new Vector2(c.X + 3.0f, c.Y), col, 1.5f);
        dl.AddLine(new Vector2(c.X, c.Y - 3.0f), new Vector2(c.X, c.Y + 3.0f), col, 1.5f);

        // Glowing indicator dot in top-right when Slot B holds a snapshot
        if (hasSnapshotB)
        {
            Vector4 dotCol = StudioTheme.ResolveAccent(accent);
            Vector2 dot = new(c.X + hw + 2.2f, c.Y - hh - 1.5f);
            dl.AddCircleFilled(dot, 3.2f, U32(dotCol.X, dotCol.Y, dotCol.Z, 0.28f), 12);
            dl.AddCircleFilled(dot, 2.0f, U32(dotCol.X, dotCol.Y, dotCol.Z, 1.00f), 12);
        }

        return clicked;
    }

    public static bool DrawToolCompareABButton(string id, bool viewingB, bool hasSnapshotB, Vector2 size, string tooltip)
    {
        var goldAccent = new Vector4(1.00f, 0.76f, 0.26f, 1f);
        bool clicked = DrawToolButtonBase(id, size, viewingB, true, false, goldAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        float hw = 7.0f, hh = 5.4f;
        Vector2 bMin = c - new Vector2(hw, hh);
        Vector2 bMax = c + new Vector2(hw, hh);

        // Active half fill (left = A, right = B)
        uint fillActive = viewingB
            ? U32(1.00f, 0.78f, 0.28f, 0.62f)
            : U32(0.76f, 0.80f, 0.88f, hasSnapshotB ? 0.34f : 0.16f);

        if (viewingB)
            dl.AddRectFilled(new Vector2(c.X, bMin.Y), bMax, fillActive, 1.5f);
        else
            dl.AddRectFilled(bMin, new Vector2(c.X, bMax.Y), fillActive, 1.5f);

        // Outer frame + center A|B divider
        dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.45f);
        dl.AddLine(new Vector2(c.X, bMin.Y - 1.4f), new Vector2(c.X, bMax.Y + 1.4f), col, 1.5f);

        // Tiny crisp indicator dot inside active half
        float dotX = viewingB ? (c.X + hw * 0.5f) : (c.X - hw * 0.5f);
        dl.AddCircleFilled(new Vector2(dotX, c.Y), 1.65f, col, 10);

        return clicked;
    }

    /// <summary>
    /// Hold-to-Compare Original FFXIV icon button (28x28). Returns true while mouse button is held down.
    /// </summary>
    public static bool DrawToolHoldOriginalButton(string id, bool isHeld, Vector2 size, string tooltip)
    {
        var goldAccent = new Vector4(1.00f, 0.78f, 0.28f, 1f);
        DrawToolButtonBase(id, size, isHeld, true, false, goldAccent, tooltip, out var c, out uint col, out _);
        bool heldNow = ImGui.IsItemActive();
        var dl = ImGui.GetWindowDrawList();

        // Crisp eye outline (upper & lower almond curves)
        dl.AddBezierCubic(
            c + new Vector2(-7.2f, 0f),
            c + new Vector2(-3.2f, -5.6f),
            c + new Vector2( 3.2f, -5.6f),
            c + new Vector2( 7.2f, 0f),
            col, 1.5f, 14);
        dl.AddBezierCubic(
            c + new Vector2(-7.2f, 0f),
            c + new Vector2(-3.2f, 5.6f),
            c + new Vector2( 3.2f, 5.6f),
            c + new Vector2( 7.2f, 0f),
            col, 1.5f, 14);

        // Iris + pupil
        dl.AddCircle(c, 2.5f, col, 16, 1.35f);
        dl.AddCircleFilled(c, 1.15f, col, 10);

        // Diagonal slash when actively bypassing shaders (previewing original)
        if (heldNow || isHeld)
            dl.AddLine(c + new Vector2(-6.0f, 5.4f), c + new Vector2(6.0f, -5.4f), col, 1.6f);

        return heldNow;
    }

    public static bool DrawToolSplitWipeButton(string id, int splitMode, Vector2 size, string tooltip, out bool resetToOff)
    {
        var cyanAccent = new Vector4(0.28f, 0.88f, 1.00f, 1f);
        bool active = splitMode > 0;
        bool clicked = DrawToolButtonBase(id, size, active, true, false, cyanAccent, tooltip, out var c, out uint col, out resetToOff);
        var dl = ImGui.GetWindowDrawList();

        float hw = 7.2f, hh = 5.2f;
        Vector2 bMin = c - new Vector2(hw, hh);
        Vector2 bMax = c + new Vector2(hw, hh);
        uint shade = active ? U32(0.28f, 0.88f, 1.00f, 0.34f) : U32(0.65f, 0.68f, 0.75f, 0.14f);

        if (splitMode == 1) // Vertical wipe
        {
            dl.AddRectFilled(bMin, new Vector2(c.X, bMax.Y), shade, 1.5f);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(c.X, bMin.Y - 2.0f), new Vector2(c.X, bMax.Y + 2.0f), col, 1.8f);
        }
        else if (splitMode == 2) // Horizontal wipe
        {
            dl.AddRectFilled(bMin, new Vector2(bMax.X, c.Y), shade, 1.5f);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(bMin.X - 2.0f, c.Y), new Vector2(bMax.X + 2.0f, c.Y), col, 1.8f);
        }
        else if (splitMode == 3) // Diagonal wipe
        {
            dl.AddTriangleFilled(bMin, new Vector2(bMax.X, bMin.Y), new Vector2(bMin.X, bMax.Y), shade);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(bMin.X - 1.2f, bMax.Y + 1.2f), new Vector2(bMax.X + 1.2f, bMin.Y - 1.2f), col, 1.8f);
        }
        else // Off
        {
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.35f);
            // Subtle dotted/split preview
            dl.AddLine(new Vector2(c.X, bMin.Y + 1.5f), new Vector2(c.X, c.Y - 1.0f), col, 1.2f);
            dl.AddLine(new Vector2(c.X, c.Y + 1.0f), new Vector2(c.X, bMax.Y - 1.5f), col, 1.2f);
        }

        return clicked;
    }

    public static bool DrawToolClipWarningButton(string id, bool showClipping, Vector2 size, string tooltip)
    {
        var warnAccent = new Vector4(0.96f, 0.20f, 0.22f, 1f);
        bool clicked = DrawToolButtonBase(id, size, showClipping, true, false, warnAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Lightroom-style Clipping Warning Triangle with '!'
        Vector2 pTop = new(c.X, c.Y - 6.0f);
        Vector2 pBL  = new(c.X - 6.8f, c.Y + 5.2f);
        Vector2 pBR  = new(c.X + 6.8f, c.Y + 5.2f);

        if (showClipping)
        {
            // Vivid solid red warning button glow + crisp white '!' (crystal clear in Dark & Light themes without text clutter)
            Vector2 half = size * 0.5f;
            dl.AddRectFilled(c - half + new Vector2(1f, 1f), c + half - new Vector2(1f, 1f), U32(0.90f, 0.14f, 0.18f, 0.34f), 4f);
            dl.AddTriangleFilled(pTop, pBR, pBL, U32(0.92f, 0.15f, 0.18f, 0.96f));
            dl.AddTriangle(pTop, pBR, pBL, U32(1.00f, 0.42f, 0.44f, 1.00f), 1.35f);

            uint whiteCol = U32(1.00f, 1.00f, 1.00f, 0.98f);
            dl.AddLine(new Vector2(c.X, c.Y - 2.2f), new Vector2(c.X, c.Y + 1.6f), whiteCol, 1.7f);
            dl.AddCircleFilled(new Vector2(c.X, c.Y + 3.5f), 1.05f, whiteCol, 8);
        }
        else
        {
            dl.AddTriangle(pTop, pBR, pBL, col, 1.5f);
            dl.AddLine(new Vector2(c.X, c.Y - 2.2f), new Vector2(c.X, c.Y + 1.6f), col, 1.6f);
            dl.AddCircleFilled(new Vector2(c.X, c.Y + 3.5f), 1.0f, col, 8);
        }

        return clicked;
    }

    public static bool DrawToolHistogramButton(string id, bool active, bool locked, Vector2 size, string tooltip, out bool rightClicked)
    {
        var histAccent = StudioTheme.AccentColor;
        bool clicked = DrawToolButtonBase(id, size, active, true, false, histAccent, tooltip, out var c, out uint col, out _);
        rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var dl = ImGui.GetWindowDrawList();

        // Crisp 5-bar / mountain histogram silhouette (adapts automatically to Dark & Light themes)
        float baseY = c.Y + 5.2f;
        float barW  = 2.0f;
        float[] heights = [3.6f, 8.2f, 10.2f, 6.8f, 4.4f];
        float startX = c.X - 6.6f;

        bool isLight = StudioTheme.IsLightTheme;
        for (int i = 0; i < 5; i++)
        {
            float x0 = startX + i * 2.8f;
            float y0 = baseY - heights[i];
            uint barCol = col;
            if (active)
            {
                // Subtle R / G / B studio tint on center bars when active (ink-vivid on Light, luminous on Dark)
                if (i == 1) barCol = isLight ? U32(0.84f, 0.16f, 0.20f, 0.94f) : U32(0.98f, 0.42f, 0.42f, 0.96f);
                else if (i == 2) barCol = isLight ? U32(0.06f, 0.56f, 0.26f, 0.94f) : U32(0.32f, 0.92f, 0.52f, 0.96f);
                else if (i == 3) barCol = isLight ? U32(0.12f, 0.38f, 0.88f, 0.94f) : U32(0.42f, 0.68f, 1.00f, 0.96f);
            }
            dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x0 + barW, baseY), barCol, 0.6f);
        }

        // Baseline hairline
        dl.AddLine(new Vector2(c.X - 7.4f, baseY + 0.6f), new Vector2(c.X + 7.4f, baseY + 0.6f), col, 1.1f);

        // Amber dot indicator in top-right corner when Click-Through Locked
        if (active && locked)
            dl.AddCircleFilled(c + new Vector2(6.8f, -6.0f), 2.3f, ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber), 10);

        return clicked;
    }

    public static bool DrawToolResetButton(string id, Vector2 size, string tooltip)
    {
        var redAccent = new Vector4(0.98f, 0.38f, 0.40f, 1f);
        bool clicked = DrawToolButtonBase(id, size, false, true, true, redAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Crisp counter-clockwise Reset arrow with tangential triangle tip
        StudioTheme.DrawCircularArrowIcon(dl, c, 5.2f, col, 1.55f, clockwise: false);

        return clicked;
    }

    public static bool DrawToolPopoutButton(string id, bool isPoppedOut, Vector2 size, string tooltip)
    {
        var accent = isPoppedOut ? new Vector4(0.32f, 0.92f, 0.64f, 1f) : new Vector4(0.38f, 0.84f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isPoppedOut, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Outer window frame
        Vector2 bMin = c + new Vector2(-5.8f, -4.8f);
        Vector2 bMax = c + new Vector2( 4.6f,  5.2f);
        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.35f);

        if (!isPoppedOut)
        {
            // Pop-Out arrow (up-right)
            Vector2 a0 = c + new Vector2(-0.8f,  0.8f);
            Vector2 a1 = c + new Vector2( 6.0f, -6.0f);
            dl.AddLine(a0, a1, col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2(-4.0f, 0.0f), col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 0.0f, 4.0f), col, 1.65f);
        }
        else
        {
            // Dock-Back arrow (down-left into window)
            Vector2 a0 = c + new Vector2( 6.0f, -6.0f);
            Vector2 a1 = c + new Vector2(-0.8f,  0.8f);
            dl.AddLine(a0, a1, col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 4.0f,  0.0f), col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 0.0f, -4.0f), col, 1.65f);
        }

        return clicked;
    }

    public static bool DrawToolVerticalPreviewButton(string id, bool active, Vector2 size, string tooltip, out bool rightClicked)
    {
        var accent = new Vector4(0.32f, 0.92f, 0.68f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out bool hovered);
        rightClicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        var dl = ImGui.GetWindowDrawList();

        // Crisp 9:16 portrait frame with subtle rule-of-thirds grid
        float fw = 9.0f;
        float fh = 14.0f;
        Vector2 bMin = new(c.X - fw * 0.5f, c.Y - fh * 0.5f);
        Vector2 bMax = new(c.X + fw * 0.5f, c.Y + fh * 0.5f);

        if (active)
            dl.AddRectFilled(bMin, bMax, U32(accent.X, accent.Y, accent.Z, 0.24f), 1.5f);

        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.45f);

        // Subtle inner thirds tick lines
        uint gridCol = active ? U32(accent.X, accent.Y, accent.Z, 0.70f) : U32(0.85f, 0.88f, 0.94f, 0.42f);
        dl.AddLine(new Vector2(bMin.X + fw / 3f, bMin.Y + 1.5f), new Vector2(bMin.X + fw / 3f, bMax.Y - 1.5f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + fw * 2f / 3f, bMin.Y + 1.5f), new Vector2(bMin.X + fw * 2f / 3f, bMax.Y - 1.5f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, bMin.Y + fh / 3f), new Vector2(bMax.X - 1.5f, bMin.Y + fh / 3f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, bMin.Y + fh * 2f / 3f), new Vector2(bMax.X - 1.5f, bMin.Y + fh * 2f / 3f), gridCol, 0.9f);

        return clicked;
    }

    public static bool DrawToolViewfinderButton(string id, bool active, Vector2 size, string tooltip, out bool rightClicked)
    {
        var accent = new Vector4(0.38f, 0.88f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out bool hovered);
        rightClicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        var dl = ImGui.GetWindowDrawList();

        float hw = 7.2f;
        float hh = 5.4f;
        float arm = 3.4f;
        float thick = 1.45f;

        dl.AddLine(new Vector2(c.X - hw, c.Y - hh), new Vector2(c.X - hw + arm, c.Y - hh), col, thick);
        dl.AddLine(new Vector2(c.X - hw, c.Y - hh), new Vector2(c.X - hw, c.Y - hh + arm), col, thick);
        dl.AddLine(new Vector2(c.X + hw - arm, c.Y - hh), new Vector2(c.X + hw, c.Y - hh), col, thick);
        dl.AddLine(new Vector2(c.X + hw, c.Y - hh), new Vector2(c.X + hw, c.Y - hh + arm), col, thick);
        dl.AddLine(new Vector2(c.X - hw, c.Y + hh), new Vector2(c.X - hw + arm, c.Y + hh), col, thick);
        dl.AddLine(new Vector2(c.X - hw, c.Y + hh - arm), new Vector2(c.X - hw, c.Y + hh), col, thick);
        dl.AddLine(new Vector2(c.X + hw - arm, c.Y + hh), new Vector2(c.X + hw, c.Y + hh), col, thick);
        dl.AddLine(new Vector2(c.X + hw, c.Y + hh - arm), new Vector2(c.X + hw, c.Y + hh), col, thick);

        uint innerCol = active ? U32(accent.X, accent.Y, accent.Z, 0.95f) : col;
        dl.AddCircle(c, 2.2f, innerCol, 16, 1.25f);
        if (active)
            dl.AddCircleFilled(new Vector2(c.X + hw - 1.2f, c.Y - hh + 1.2f), 1.6f, U32(0.95f, 0.28f, 0.28f, 1f), 10);

        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — PERSISTENT WORKSPACE SWITCHER (HUB | LIGHTING | COLOR | STAGE | COMPOSER | SETTINGS)
    // ========================================================================
    public static int DrawWorkspaceSwitcher(int activeMode, bool lightingLive, bool colorLive, bool stageLive = false, bool hasUnreadPatchNotes = false, bool hasShaderUpdate = false, bool composerLive = false, bool composerEnabled = true)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        const float h = 28f;
        float hubW = 32f;  // Icon-only Home button (symmetric with Settings Gear!)
        float gearW = 32f;
        float remW = MathF.Max(260f, availW - hubW - gearW - gap * 5f);

        const string lightFull    = "Lighting & GI";
        const string colorFull    = "Camera & Color";
        const string stageFull    = "Stage & Framing";
        const string composerFull = "Composer";

        float fullNeeded = ImGui.CalcTextSize(lightFull).X + ImGui.CalcTextSize(colorFull).X
                         + ImGui.CalcTextSize(stageFull).X + ImGui.CalcTextSize(composerFull).X
                         + 26f * 4f + (lightingLive ? 9f : 0f) + (colorLive ? 9f : 0f) + (stageLive ? 9f : 0f) + (composerLive ? 9f : 0f);
        bool compact = fullNeeded > remW;

        string lightLabel    = compact ? "Lighting" : lightFull;
        string colorLabel    = compact ? "Color"    : colorFull;
        string stageLabel    = compact ? "Stage"    : stageFull;
        string composerLabel = composerFull;

        float wLightRaw    = ImGui.CalcTextSize(lightLabel).X    + 26f + (lightingLive ? 9f : 0f);
        float wColorRaw    = ImGui.CalcTextSize(colorLabel).X    + 26f + (colorLive    ? 9f : 0f);
        float wStageRaw    = ImGui.CalcTextSize(stageLabel).X    + 26f + (stageLive    ? 9f : 0f);
        float wComposerRaw = ImGui.CalcTextSize(composerLabel).X + 26f + (composerLive ? 9f : 0f);
        float sumRaw = MathF.Max(1f, wLightRaw + wColorRaw + wStageRaw + wComposerRaw);

        float wLight    = MathF.Floor(remW * (wLightRaw / sumRaw));
        float wColor    = MathF.Floor(remW * (wColorRaw / sumRaw));
        float wStage    = MathF.Floor(remW * (wStageRaw / sumRaw));
        float wComposer = MathF.Max(64f, remW - wLight - wColor - wStage);

        var dl = ImGui.GetWindowDrawList();

        // 0: Hub (Icon-only Home button)
        if (DrawSwitcherHomeButton("##ws_hub", new Vector2(hubW, h), activeMode == 0,
            StudioTheme.AccentHub, dl, hasUnreadPatchNotes))
            activeMode = 0;

        ImGui.SameLine(0, gap);
        // 1: Lighting & GI
        if (DrawSwitcherPill("##ws_light", lightLabel, new Vector2(wLight, h), activeMode == 1,
            StudioTheme.AccentLighting, lightingLive, 1, dl))
            activeMode = 1;
        if (compact && ImGui.IsItemHovered())
            ImGui.SetTooltip(lightFull);

        ImGui.SameLine(0, gap);
        // 2: Camera & Color
        if (DrawSwitcherPill("##ws_color", colorLabel, new Vector2(wColor, h), activeMode == 2,
            StudioTheme.AccentColor, colorLive, 2, dl))
            activeMode = 2;
        if (compact && ImGui.IsItemHovered())
            ImGui.SetTooltip(colorFull);

        ImGui.SameLine(0, gap);
        // 4: Stage & Framing (Stage Depth + Particles + Viewfinder + Vertical)
        if (DrawSwitcherPill("##ws_stage", stageLabel, new Vector2(wStage, h), activeMode == 4,
            StudioTheme.AccentStage, stageLive, 3, dl))
            activeMode = 4;
        if (compact && ImGui.IsItemHovered())
            ImGui.SetTooltip(stageFull);

        ImGui.SameLine(0, gap);
        // 5: Preset Composer (Live ReShade 6 Stack & Mix & Match — unlocked in Companion Mode)
        ImGui.BeginDisabled(!composerEnabled);
        if (DrawSwitcherPill("##ws_composer", composerLabel, new Vector2(wComposer, h), activeMode == 5 && composerEnabled,
            StudioTheme.AccentComposer, composerLive && composerEnabled, 4, dl) && composerEnabled)
            activeMode = 5;
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (!composerEnabled)
                ImGui.SetTooltip("Preset Composer (Locked)\nSwitch to Companion (Mix & Match) mode in Studio Hub to unlock.");
            else if (compact)
                ImGui.SetTooltip("Preset Composer (Live ReShade Stack & External Sliders)");
        }

        ImGui.SameLine(0, gap);
        // 3: Settings (Gear icon)
        if (DrawSwitcherGearButton("##ws_settings", new Vector2(gearW, h), activeMode == 3,
            StudioTheme.AccentSettings, dl, hasShaderUpdate))
            activeMode = 3;

        return activeMode;
    }

    private static bool DrawSwitcherHomeButton(
        string id, Vector2 size, bool active, Vector4 accent, ImDrawListPtr dl, bool hasUnreadPatchNotes = false)
    {
        size = new Vector2(MathF.Max(28f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 3f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 3f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 ic = new(origin.X + size.X * 0.5f, origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f));
        // Clean centered 2x2 Studio Hub Grid icon (top-left solid, 3 crisp duotone tiles)
        const float tile = 4.8f;
        const float gap2 = 1.8f;
        float halfSpan = tile + gap2 * 0.5f;
        float x0 = ic.X - halfSpan;
        float y0 = ic.Y - halfSpan;
        float x1 = ic.X + gap2 * 0.5f;
        float y1 = ic.Y + gap2 * 0.5f;
        uint uFillSoft = ImGui.ColorConvertFloat4ToU32(new Vector4(fg.X, fg.Y, fg.Z, active ? 0.20f : 0.14f));

        // Top-left solid accent tile
        dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x0 + tile, y0 + tile), uFg, 1.4f);
        // Top-right, bottom-left, bottom-right crisp outlined tiles
        dl.AddRectFilled(new Vector2(x1, y0), new Vector2(x1 + tile, y0 + tile), uFillSoft, 1.4f);
        dl.AddRect(new Vector2(x1, y0), new Vector2(x1 + tile, y0 + tile), uFg, 1.4f, ImDrawFlags.None, 1.35f);
        dl.AddRectFilled(new Vector2(x0, y1), new Vector2(x0 + tile, y1 + tile), uFillSoft, 1.4f);
        dl.AddRect(new Vector2(x0, y1), new Vector2(x0 + tile, y1 + tile), uFg, 1.4f, ImDrawFlags.None, 1.35f);
        dl.AddRectFilled(new Vector2(x1, y1), new Vector2(x1 + tile, y1 + tile), uFillSoft, 1.4f);
        dl.AddRect(new Vector2(x1, y1), new Vector2(x1 + tile, y1 + tile), uFg, 1.4f, ImDrawFlags.None, 1.35f);

        if (hasUnreadPatchNotes && !active)
        {
            float pulse = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 3.2f);
            Vector2 dot = new(maxPos.X - 5.5f, origin.Y + 5.5f);
            dl.AddCircleFilled(dot, 4.4f + pulse * 1.2f, U32(1.00f, 0.78f, 0.24f, 0.22f + pulse * 0.22f), 14);
            dl.AddCircleFilled(dot, 2.5f, U32(1.00f, 0.84f, 0.30f, 0.96f), 12);
        }

        if (hov)
        {
            string tip = hasUnreadPatchNotes
                ? "Studio Hub\nNew Patch Notes available! Open Studio Hub -> Patch Notes to read what's new."
                : "Studio Hub\nQuick Module Launcher, Full Scene Presets, User Guide & Patch Notes.";
            ImGui.SetTooltip(tip);
        }

        return clicked;
    }

    private static bool DrawSwitcherGearButton(
        string id, Vector2 size, bool active, Vector4 accent, ImDrawListPtr dl, bool hasShaderUpdate = false)
    {
        size = new Vector2(MathF.Max(28f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 3f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 3f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 c = new(origin.X + size.X * 0.5f, origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f));
        // Clean 8-tooth vector gear
        dl.AddCircle(c, 4.4f, uFg, 18, 1.6f);
        dl.AddCircleFilled(c, 1.8f, uFg, 12);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(c + dir * 4.7f, c + dir * 6.8f, uFg, 1.8f);
        }

        if (hasShaderUpdate)
        {
            Vector2 dot = new(maxPos.X - 5.5f, origin.Y + 5.5f);
            dl.AddCircleFilled(dot, 4.2f, U32(1.00f, 0.72f, 0.18f, 0.34f), 12);
            dl.AddCircleFilled(dot, 2.5f, U32(1.00f, 0.78f, 0.24f, 1.00f), 12);
        }

        if (hov)
            ImGui.SetTooltip(hasShaderUpdate
                ? "Studio Settings (Shader update available!)\nClick to open Guided Shader Setup, Automation, & Diagnostics."
                : "Studio Settings\nAutomation, Window Opacity, 3D Gizmo Scale, Defaults & Bridge Diagnostics.");

        return clicked;
    }

    private static bool DrawSwitcherPill(
        string id, string label, Vector2 size, bool active, Vector4 accent, bool liveDot, int iconKind, ImDrawListPtr dl)
    {
        size = new Vector2(MathF.Max(40f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 5f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 5f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 textSize = ImGui.CalcTextSize(label);
        float iconW = 13f;
        float iconGap = 5f;
        float contentW = iconW + iconGap + textSize.X + (liveDot ? 9f : 0f);
        float startX = origin.X + MathF.Max(5f, (size.X - contentW) * 0.5f);
        float cy = origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f);
        Vector2 ic = new(startX + 6.0f, cy);

        dl.PushClipRect(origin + new Vector2(2f, 0f), maxPos - new Vector2(2f, 0f), true);

        if (iconKind == 0) // House icon (Hub)
        {
            dl.AddLine(new Vector2(ic.X - 5.2f, ic.Y - 0.5f), new Vector2(ic.X, ic.Y - 5.2f), uFg, 1.45f);
            dl.AddLine(new Vector2(ic.X, ic.Y - 5.2f), new Vector2(ic.X + 5.2f, ic.Y - 0.5f), uFg, 1.45f);
            dl.AddRect(new Vector2(ic.X - 3.8f, ic.Y - 0.5f), new Vector2(ic.X + 3.8f, ic.Y + 4.8f), uFg, 1f, ImDrawFlags.None, 1.3f);
        }
        else if (iconKind == 1) // Sun / Light icon (Lighting & GI)
        {
            dl.AddCircleFilled(ic, 2.8f, uFg, 12);
            for (int k = 0; k < 6; k++)
            {
                float a = (k / 6f) * MathF.PI * 2f;
                Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
                dl.AddLine(ic + dir * 4.2f, ic + dir * 6.0f, uFg, 1.25f);
            }
        }
        else if (iconKind == 3) // Mini Stage Backdrop Frame + Sparkle (Stage & Framing)
        {
            bool light = StudioTheme.IsLightTheme;
            uint uBack = active
                ? (light ? U32(0.427f, 0.231f, 0.839f, 0.72f) : U32(0.76f, 0.58f, 1.00f, 0.65f))
                : uFg;
            uint uSpark = active
                ? (light ? U32(0.043f, 0.490f, 0.659f, 0.96f) : U32(0.38f, 0.88f, 1.00f, 0.96f))
                : uFg;
            uint uFrontFill = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiIconSurface);
            dl.AddRect(ic + new Vector2(-3.2f, -4.6f), ic + new Vector2(4.6f, 2.2f), uBack, 1.2f, ImDrawFlags.None, 1.1f);
            dl.AddRectFilled(ic + new Vector2(-4.8f, -2.4f), ic + new Vector2(3.0f, 4.4f), uFrontFill, 1.2f);
            dl.AddRect(ic + new Vector2(-4.8f, -2.4f), ic + new Vector2(3.0f, 4.4f), uFg, 1.2f, ImDrawFlags.None, 1.3f);
            dl.AddCircleFilled(ic + new Vector2(4.4f, -4.2f), 1.4f, uSpark, 10);
        }
        else if (iconKind == 4) // Stacked Shader Layers icon (Preset Composer)
        {
            dl.AddQuad(
                ic + new Vector2(0f, -5.0f),
                ic + new Vector2(5.2f, -2.2f),
                ic + new Vector2(0f, 0.5f),
                ic + new Vector2(-5.2f, -2.2f),
                uFg, 1.3f);
            dl.AddLine(ic + new Vector2(-4.8f, 0.8f), ic + new Vector2(0f, 3.2f), uFg, 1.25f);
            dl.AddLine(ic + new Vector2(0f, 3.2f), ic + new Vector2(4.8f, 0.8f), uFg, 1.25f);
            dl.AddLine(ic + new Vector2(-4.8f, 3.2f), ic + new Vector2(0f, 5.4f), uFg, 1.25f);
            dl.AddLine(ic + new Vector2(0f, 5.4f), ic + new Vector2(4.8f, 3.2f), uFg, 1.25f);
        }
        else // Mini RGB triangle discs (Camera & Color)
        {
            dl.AddCircleFilled(ic + new Vector2(0f, -2.5f), 2.4f, active ? U32(1f, 0.30f, 0.34f, 0.92f) : uFg, 12);
            dl.AddCircleFilled(ic + new Vector2(-2.3f, 2.0f), 2.4f, active ? U32(0.22f, 0.92f, 0.45f, 0.90f) : uFg, 12);
            dl.AddCircleFilled(ic + new Vector2(2.3f, 2.0f), 2.4f, active ? U32(0.28f, 0.62f, 1f, 0.90f) : uFg, 12);
        }

        dl.AddText(new Vector2(startX + iconW + iconGap, cy - textSize.Y * 0.5f), uFg, label);

        if (liveDot)
        {
            Vector2 dot = new(startX + iconW + iconGap + textSize.X + 5.5f, cy);
            dl.AddCircleFilled(dot, 3.4f, U32(accent.X, accent.Y, accent.Z, 0.26f), 12);
            dl.AddCircleFilled(dot, 2.1f, U32(accent.X, accent.Y, accent.Z, 1.00f), 12);
        }

        dl.PopClipRect();

        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — HUB LAUNCHER HERO CARDS
    // ========================================================================
    public static bool DrawHubModuleCard(
        string id,
        Vector2 size,
        int emblemKind, // 0 = Lighting & GI, 1 = Camera & Color, 2 = Stage & Framing
        string title,
        string subtitle,
        string line1,
        string line2,
        bool anyLive,
        Vector4 accent)
    {
        size = new Vector2(MathF.Max(120f, size.X), MathF.Max(148f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        accent = StudioTheme.ResolveAccent(accent);
        var dl = ImGui.GetWindowDrawList();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 9f, anyLive || hov, hov, held);

        // Top glowing accent strip + soft outer aura
        dl.AddRectFilled(
            new Vector2(origin.X + 12f, origin.Y + 0.5f),
            new Vector2(maxPos.X - 12f, origin.Y + 3.2f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 1.0f : (anyLive ? 0.82f : 0.52f))), 2f);

        // Top-right LIVE badge dot (follows active theme accent)
        if (anyLive)
        {
            Vector2 dPos = new(maxPos.X - 14f, origin.Y + 14f);
            dl.AddCircleFilled(dPos, 5.5f, U32(accent.X, accent.Y, accent.Z, 0.24f), 16);
            dl.AddCircleFilled(dPos, 3.0f, U32(accent.X, accent.Y, accent.Z, 1.00f), 16);
        }

        // Hero Vector Emblem centered in upper portion with soft radial glass halo
        Vector2 ec = new(origin.X + size.X * 0.5f, origin.Y + 48f);
        dl.AddCircleFilled(ec, 34f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.09f : 0.045f)), 32);
        dl.AddCircleFilled(ec, 25f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.16f : 0.09f)), 32);

        bool isLight = StudioTheme.IsLightTheme;
        if (emblemKind == 0) // Studio Softbox + GI Bounce Rays
        {
            uint gold = isLight
                ? U32(0.761f, 0.455f, 0.000f, hov ? 1.0f : 0.94f)
                : U32(1.00f, 0.80f, 0.28f, hov ? 1.0f : 0.90f);
            uint goldSoft = isLight
                ? U32(0.851f, 0.541f, 0.000f, 0.20f)
                : U32(1.00f, 0.80f, 0.28f, 0.24f);
            Vector2 bMin = ec - new Vector2(14f, 11f);
            Vector2 bMax = ec + new Vector2(14f, 11f);
            dl.AddRectFilled(bMin, bMax, goldSoft, 3.5f);
            dl.AddRect(bMin, bMax, gold, 3.5f, ImDrawFlags.None, 1.8f);
            dl.AddCircleFilled(ec, 4.5f, gold, 16);
            for (int k = 0; k < 8; k++)
            {
                float a = (k / 8f) * MathF.PI * 2f;
                Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
                dl.AddLine(ec + dir * 18f, ec + dir * 23f, gold, 1.6f);
            }
        }
        else if (emblemKind == 1) // RGB Prism Discs + Camera Aperture Ring
        {
            float spread = 7.5f, cr = 8.5f;
            Vector2 pR = ec + new Vector2(0f, -spread * 0.95f);
            Vector2 pG = ec + new Vector2(-spread * 0.95f, spread * 0.72f);
            Vector2 pB = ec + new Vector2(spread * 0.95f, spread * 0.72f);
            if (isLight)
            {
                dl.AddCircleFilled(pR, cr, U32(0.91f, 0.20f, 0.26f, 0.82f), 24);
                dl.AddCircleFilled(pG, cr, U32(0.07f, 0.67f, 0.34f, 0.80f), 24);
                dl.AddCircleFilled(pB, cr, U32(0.14f, 0.44f, 0.90f, 0.82f), 24);
                dl.AddCircle(pR, cr, U32(0.72f, 0.12f, 0.18f, 0.92f), 24, 1.3f);
                dl.AddCircle(pG, cr, U32(0.04f, 0.48f, 0.24f, 0.92f), 24, 1.3f);
                dl.AddCircle(pB, cr, U32(0.09f, 0.30f, 0.70f, 0.92f), 24, 1.3f);
                dl.AddCircleFilled(ec + new Vector2(0f, 1.2f), 3.0f, U32(1f, 1f, 1f, 0.90f), 16);
                dl.AddCircle(ec + new Vector2(0f, 1.2f), 3.0f, U32(0.12f, 0.18f, 0.29f, 0.26f), 16, 1.0f);
            }
            else
            {
                dl.AddCircleFilled(pR, cr, U32(1.00f, 0.26f, 0.32f, 0.75f), 24);
                dl.AddCircleFilled(pG, cr, U32(0.18f, 0.92f, 0.44f, 0.72f), 24);
                dl.AddCircleFilled(pB, cr, U32(0.24f, 0.58f, 1.00f, 0.75f), 24);
                dl.AddCircle(pR, cr, U32(1.00f, 0.65f, 0.68f, 0.95f), 24, 1.3f);
                dl.AddCircle(pG, cr, U32(0.65f, 1.00f, 0.76f, 0.95f), 24, 1.3f);
                dl.AddCircle(pB, cr, U32(0.68f, 0.85f, 1.00f, 0.95f), 24, 1.3f);
                dl.AddCircleFilled(ec + new Vector2(0f, 1.2f), 3.2f, U32(1f, 1f, 1f, 0.72f), 16);
            }
        }
        else if (emblemKind == 2) // Stage Backdrop Frame + Floating 3D Sparkles
        {
            uint vio = isLight
                ? U32(0.427f, 0.231f, 0.839f, hov ? 1.0f : 0.95f)
                : U32(0.76f, 0.58f, 1.00f, hov ? 1.0f : 0.92f);
            uint vioSoft = isLight
                ? U32(0.427f, 0.231f, 0.839f, 0.16f)
                : U32(0.72f, 0.54f, 1.00f, 0.22f);
            uint vioBorderBack = isLight
                ? U32(0.427f, 0.231f, 0.839f, 0.55f)
                : U32(0.72f, 0.54f, 1.00f, 0.55f);
            uint cyan = isLight
                ? U32(0.043f, 0.490f, 0.659f, hov ? 1.0f : 0.94f)
                : U32(0.38f, 0.88f, 1.00f, hov ? 1.0f : 0.88f);
            uint frontFill = isLight
                ? U32(1.00f, 1.00f, 1.00f, 0.96f)
                : U32(0.14f, 0.12f, 0.24f, 0.88f);
            uint mtnFill = isLight
                ? U32(0.427f, 0.231f, 0.839f, 0.34f)
                : U32(0.74f, 0.56f, 1.00f, 0.45f);

            // Layered depth stage cards
            Vector2 backMin = ec + new Vector2(-12f, -12f);
            Vector2 backMax = ec + new Vector2( 16f,   8f);
            dl.AddRectFilled(backMin, backMax, vioSoft, 3.5f);
            dl.AddRect(backMin, backMax, vioBorderBack, 3.5f, ImDrawFlags.None, 1.3f);

            Vector2 frontMin = ec + new Vector2(-16f, -7f);
            Vector2 frontMax = ec + new Vector2( 11f, 12f);
            dl.AddRectFilled(frontMin, frontMax, frontFill, 3.5f);
            dl.AddRect(frontMin, frontMax, vio, 3.5f, ImDrawFlags.None, 1.7f);

            // Subtle horizon silhouette inside front frame
            dl.AddTriangleFilled(
                new Vector2(frontMin.X + 3f, frontMax.Y - 2f),
                new Vector2(frontMin.X + 11f, frontMin.Y + 8f),
                new Vector2(frontMin.X + 19f, frontMax.Y - 2f),
                mtnFill);

            // 4-point floating sparkle stars (Particles)
            Vector2 s1 = ec + new Vector2(12f, -13f);
            dl.AddLine(s1 + new Vector2(-4f, 0f), s1 + new Vector2(4f, 0f), cyan, 1.6f);
            dl.AddLine(s1 + new Vector2(0f, -4f), s1 + new Vector2(0f, 4f), cyan, 1.6f);
            dl.AddCircleFilled(ec + new Vector2(-13f, -13f), 2.1f, cyan, 12);
            dl.AddCircleFilled(ec + new Vector2(16f, 12f), 1.8f, vio, 12);
        }

        // Centered typography (theme-aware for both dark glass & Daylight Paper light mode)
        uint titleCol = ImGui.ColorConvertFloat4ToU32(hov ? accent : StudioTheme.UiTextPrimary);
        uint subCol   = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextSecondary);
        uint dimCol   = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextMuted);

        void DrawCenteredText(float y, uint col, string text)
        {
            float tw = ImGui.CalcTextSize(text).X;
            dl.AddText(new Vector2(origin.X + MathF.Max(8f, (size.X - tw) * 0.5f), y), col, text);
        }

        bool hasDetails = !string.IsNullOrEmpty(line1) || !string.IsNullOrEmpty(line2);
        DrawCenteredText(origin.Y + (hasDetails ? 86f : 88f), titleCol, title);
        DrawCenteredText(origin.Y + (hasDetails ? 106f : 109f), subCol, subtitle);
        if (!string.IsNullOrEmpty(line1))
            DrawCenteredText(origin.Y + 128f, dimCol, line1);
        if (!string.IsNullOrEmpty(line2))
            DrawCenteredText(origin.Y + 144f, dimCol, line2);

        // Footer CTA pill
        string cta = hov ? "Open Workspace  ->" : "Click to Open";
        float ctaW = ImGui.CalcTextSize(cta).X + 20f;
        Vector2 cMin = new(origin.X + (size.X - ctaW) * 0.5f, maxPos.Y - 30f);
        Vector2 cMax = new(cMin.X + ctaW, maxPos.Y - 10f);
        dl.AddRectFilled(cMin, cMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.28f : 0.14f)), 4f);
        dl.AddRect(cMin, cMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.90f : 0.45f)), 4f);
        DrawCenteredText(cMin.Y + 3f, ImGui.ColorConvertFloat4ToU32(accent), cta);

        return clicked;
    }

    // ========================================================================
    //  STUDIO HUB SUB-TABS (Full Scenes | User Guide | Patch Notes)
    // ========================================================================
    public static int DrawHubSubTabs(int activeSubTab, bool highlightPatchNotes = false)
    {
        string[] labels = ["Full Scene Presets", "User Guide", "Patch Notes"];
        Vector4 hubAccent = StudioTheme.AccentHub;
        Vector4 glowGold  = StudioTheme.StatusAmber;
        Vector4[] accents =
        [
            hubAccent,
            hubAccent,
            hubAccent,
        ];

        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 5f;
        float tabW = MathF.Max(80f, MathF.Floor((availW - gap * 2f) / 3f));
        const float tabH = 26f;
        var dl = ImGui.GetWindowDrawList();
        float pulse = highlightPatchNotes ? (0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 3.2f)) : 0f;

        for (int i = 0; i < 3; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##hub_subtab_{i}", size))
                activeSubTab = i;

            bool isAct = activeSubTab == i;
            bool hov   = ImGui.IsItemHovered();
            bool isGlowing = i == 2 && highlightPatchNotes && !isAct;

            if (isGlowing)
            {
                dl.AddRectFilled(
                    origin - new Vector2(1.5f, 1.5f),
                    maxPos + new Vector2(1.5f, 1.5f),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(glowGold.X, glowGold.Y, glowGold.Z, 0.10f + pulse * 0.14f)),
                    6f);
            }

            StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, isGlowing ? glowGold : accents[i], 5f, isAct || isGlowing, hov);

            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 5f, maxPos.Y - 2.2f),
                    new Vector2(maxPos.X - 5f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(accents[i]), 1.2f);
            }
            else if (isGlowing)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 8f, maxPos.Y - 2.0f),
                    new Vector2(maxPos.X - 8f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(glowGold.X, glowGold.Y, glowGold.Z, 0.45f + pulse * 0.45f)), 1.2f);

                Vector2 dot = new(maxPos.X - 7.5f, origin.Y + 7.0f);
                dl.AddCircleFilled(dot, 4.2f + pulse * 1.3f, U32(1.00f, 0.80f, 0.25f, 0.20f + pulse * 0.24f), 14);
                dl.AddCircleFilled(dot, 2.4f, U32(1.00f, 0.88f, 0.36f, 0.98f), 12);

                if (hov)
                    ImGui.SetTooltip("New update! Click to read the latest Patch Notes.");
            }

            Vector4 fg = isAct
                ? accents[i]
                : (isGlowing
                    ? glowGold
                    : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary));
            Vector2 ts = ImGui.CalcTextSize(labels[i]);
            dl.AddText(new Vector2(origin.X + (tabW - ts.X) * 0.5f, origin.Y + (tabH - ts.Y) * 0.5f - (isAct ? 0.5f : 0f)),
                ImGui.ColorConvertFloat4ToU32(fg), labels[i]);
        }

        return activeSubTab;
    }

    public static int DrawSettingsTabBar(int activeTab, bool setupAttention = false)
    {
        string[] tips =
        [
            "Setup & Shaders\nReShade 6 Bridge, Guided Core Shader & Master Preset Installer",
            "General & UI\nStartup & GPose Automation, Window Opacity, 3D Gizmo & Default Guards",
            "Engine v2.0 (Advanced)\nNative Pre-UI Rendering, Native G-Buffer PBR & True Pre-Tonemap HDR",
            "Diagnostics & System\nBridge Health, Support Report, Frame Pass Capture, Preset Folders & Reset",
        ];

        Vector4 accent = StudioTheme.AccentSettings;
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        float tabW = MathF.Max(44f, MathF.Floor((availW - gap * 3f) / 4f));
        const float tabH = 30f;
        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < 4; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            Vector2 p0 = ImGui.GetCursorScreenPos();
            Vector2 sz = new(tabW, tabH);
            Vector2 p1 = p0 + sz;

            if (ImGui.InvisibleButton($"##settings_vtab_{i}", sz))
                activeTab = i;

            bool isAct = activeTab == i;
            bool hov = ImGui.IsItemHovered();
            StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 6f, isAct, hov);
            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(p0.X + 6f, p1.Y - 2.6f),
                    new Vector2(p1.X - 6f, p1.Y),
                    ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
            }

            Vector2 c = (p0 + p1) * 0.5f + new Vector2(0f, -0.5f);
            uint col = ImGui.ColorConvertFloat4ToU32(isAct ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary));

            switch (i)
            {
                case 0: // Setup & Shaders (download/install tray)
                    dl.AddLine(c + new Vector2(0f, -6.2f), c + new Vector2(0f, 2.2f), col, 1.6f);
                    dl.AddLine(c + new Vector2(-3.4f, -1.0f), c + new Vector2(0f, 2.4f), col, 1.6f);
                    dl.AddLine(c + new Vector2(3.4f, -1.0f), c + new Vector2(0f, 2.4f), col, 1.6f);
                    dl.AddLine(c + new Vector2(-6.2f, 5.6f), c + new Vector2(6.2f, 5.6f), col, 1.6f);
                    dl.AddLine(c + new Vector2(-6.2f, 2.4f), c + new Vector2(-6.2f, 5.6f), col, 1.5f);
                    dl.AddLine(c + new Vector2(6.2f, 2.4f), c + new Vector2(6.2f, 5.6f), col, 1.5f);
                    if (setupAttention)
                    {
                        Vector2 dot = new(p1.X - 8.5f, p0.Y + 6.5f);
                        dl.AddCircleFilled(dot, 4.0f, U32(1.00f, 0.72f, 0.18f, 0.34f), 12);
                        dl.AddCircleFilled(dot, 2.4f, U32(1.00f, 0.78f, 0.24f, 1.00f), 12);
                    }
                    break;
                case 1: // General & UI (horizontal tuning sliders)
                    dl.AddLine(c + new Vector2(-6.5f, -3.2f), c + new Vector2(6.5f, -3.2f), col, 1.4f);
                    dl.AddCircleFilled(c + new Vector2(2.2f, -3.2f), 2.2f, col, 12);
                    dl.AddLine(c + new Vector2(-6.5f, 3.2f), c + new Vector2(6.5f, 3.2f), col, 1.4f);
                    dl.AddCircleFilled(c + new Vector2(-2.2f, 3.2f), 2.2f, col, 12);
                    break;
                case 2: // Engine v2.0 (chip / GPU core)
                    dl.AddRect(c + new Vector2(-4.4f, -4.4f), c + new Vector2(4.4f, 4.4f), col, 1.6f, ImDrawFlags.None, 1.5f);
                    dl.AddRectFilled(c + new Vector2(-1.8f, -1.8f), c + new Vector2(1.8f, 1.8f), col, 0.8f);
                    dl.AddLine(c + new Vector2(-2.0f, -6.8f), c + new Vector2(-2.0f, -4.4f), col, 1.3f);
                    dl.AddLine(c + new Vector2(2.0f, -6.8f), c + new Vector2(2.0f, -4.4f), col, 1.3f);
                    dl.AddLine(c + new Vector2(-2.0f, 4.4f), c + new Vector2(-2.0f, 6.8f), col, 1.3f);
                    dl.AddLine(c + new Vector2(2.0f, 4.4f), c + new Vector2(2.0f, 6.8f), col, 1.3f);
                    dl.AddLine(c + new Vector2(-6.8f, -2.0f), c + new Vector2(-4.4f, -2.0f), col, 1.3f);
                    dl.AddLine(c + new Vector2(-6.8f, 2.0f), c + new Vector2(-4.4f, 2.0f), col, 1.3f);
                    dl.AddLine(c + new Vector2(4.4f, -2.0f), c + new Vector2(6.8f, -2.0f), col, 1.3f);
                    dl.AddLine(c + new Vector2(4.4f, 2.0f), c + new Vector2(6.8f, 2.0f), col, 1.3f);
                    break;
                case 3: // Diagnostics & System (heartbeat / pulse graph)
                    dl.AddLine(c + new Vector2(-7.0f, 1.0f), c + new Vector2(-3.5f, 1.0f), col, 1.5f);
                    dl.AddLine(c + new Vector2(-3.5f, 1.0f), c + new Vector2(-1.4f, -5.2f), col, 1.6f);
                    dl.AddLine(c + new Vector2(-1.4f, -5.2f), c + new Vector2(1.4f, 5.2f), col, 1.6f);
                    dl.AddLine(c + new Vector2(1.4f, 5.2f), c + new Vector2(3.5f, -0.5f), col, 1.6f);
                    dl.AddLine(c + new Vector2(3.5f, -0.5f), c + new Vector2(7.0f, -0.5f), col, 1.5f);
                    break;
            }

            if (hov)
                ImGui.SetTooltip(tips[i]);
        }

        return activeTab;
    }
}
