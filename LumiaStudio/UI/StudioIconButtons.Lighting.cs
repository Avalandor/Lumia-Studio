using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

public static partial class StudioIconButtons
{
    // ========================================================================
    //  STUDIO v2.0 — LIGHTING & SSGI TOP ICON TOGGLES
    // ========================================================================
    public static bool DrawLightToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(1.00f, 0.80f, 0.28f, 0.95f),
            activeFill:   new Vector4(0.24f, 0.19f, 0.10f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.23f;
        bool isLight = StudioTheme.IsLightTheme;

        uint fg = state == ToggleVisualState.Active
            ? (isLight ? U32(0.761f, 0.455f, 0.000f, 1.00f) : U32(1.00f, 0.85f, 0.34f, 1.00f))
            : (state == ToggleVisualState.Standby
                ? (isLight ? U32(0.722f, 0.420f, 0.000f, 0.92f) : U32(0.95f, 0.72f, 0.28f, 0.72f))
                : (isLight
                    ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                    : U32(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f)));

        if (state == ToggleVisualState.Active)
            dl.AddCircleFilled(c, r * 1.55f, isLight ? U32(0.851f, 0.541f, 0.000f, 0.14f) : U32(1.00f, 0.80f, 0.25f, 0.20f), 20);

        // Studio Softbox emitter + 4 rays
        Vector2 bMin = c - new Vector2(r * 0.95f, r * 0.72f);
        Vector2 bMax = c + new Vector2(r * 0.95f, r * 0.72f);
        uint boxFill = state == ToggleVisualState.Active
            ? (isLight ? U32(0.851f, 0.541f, 0.000f, 0.22f) : U32(1.00f, 0.86f, 0.42f, 0.35f))
            : (isLight ? U32(0.306f, 0.365f, 0.459f, 0.14f) : U32(0.6f, 0.62f, 0.68f, 0.14f));
        dl.AddRectFilled(bMin, bMax, boxFill, 2.2f);
        dl.AddRect(bMin, bMax, fg, 2.2f, ImDrawFlags.None, 1.45f);

        for (int k = 0; k < 4; k++)
        {
            float a = (k / 4f) * MathF.PI * 2f + MathF.PI * 0.25f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(c + dir * (r * 1.15f), c + dir * (r * 1.55f), fg, 1.35f);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawSsgiToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.30f, 0.94f, 0.62f, 0.95f),
            activeFill:   new Vector4(0.10f, 0.23f, 0.18f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.25f;
        bool isLight = StudioTheme.IsLightTheme;

        uint fg = state == ToggleVisualState.Active
            ? (isLight ? U32(0.039f, 0.529f, 0.329f, 1.00f) : U32(0.32f, 0.96f, 0.65f, 1.00f))
            : (state == ToggleVisualState.Standby
                ? (isLight ? U32(0.722f, 0.420f, 0.000f, 0.92f) : U32(0.95f, 0.78f, 0.30f, 0.72f))
                : (isLight
                    ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                    : U32(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f)));

        if (state == ToggleVisualState.Active)
            dl.AddCircleFilled(c, r * 1.45f, isLight ? U32(0.039f, 0.529f, 0.329f, 0.15f) : U32(0.28f, 0.94f, 0.62f, 0.18f), 20);

        // Global Illumination Bounce Sphere + indirect bounce arc
        dl.AddCircle(c, r * 0.88f, fg, 20, 1.45f);
        dl.AddCircleFilled(c + new Vector2(-r * 0.28f, -r * 0.28f), r * 0.30f, fg, 12);
        // Bounce wave arrow underneath
        dl.AddLine(new Vector2(c.X - r * 1.1f, c.Y + r * 0.95f), new Vector2(c.X + r * 1.1f, c.Y + r * 0.95f), fg, 1.35f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawGodRaysToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(1.00f, 0.84f, 0.42f, 0.95f),
            activeFill:   new Vector4(0.26f, 0.20f, 0.11f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.28f;
        bool isLight = StudioTheme.IsLightTheme;

        Vector4 fgCol = state == ToggleVisualState.Active
            ? (isLight ? new Vector4(0.722f, 0.420f, 0.000f, 1.00f) : new Vector4(1.00f, 0.88f, 0.45f, 1.00f))
            : (state == ToggleVisualState.Standby
                ? (isLight ? new Vector4(0.722f, 0.420f, 0.000f, 0.90f) : new Vector4(0.95f, 0.78f, 0.30f, 0.72f))
                : (isLight
                    ? (hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                    : new Vector4(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f)));

        DrawTabIconGodRays(dl, c, r * 1.08f, fgCol, state == ToggleVisualState.Active);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private static void DrawTabIconGodRays(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        Vector2 sun = c + new Vector2(-r * 0.42f, -r * 0.48f);

        if (active)
            dl.AddCircleFilled(sun, r * 0.55f, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, 0.24f)), 16);

        dl.AddCircleFilled(sun, r * 0.27f, uCol, 14);

        // 3 diagonal volumetric shafts fanning downward-right from the light source
        dl.AddLine(sun + new Vector2(r * 0.12f, r * 0.32f), c + new Vector2(-r * 0.15f, r * 0.95f), uCol, 1.55f);
        dl.AddLine(sun + new Vector2(r * 0.30f, r * 0.22f), c + new Vector2( r * 0.48f, r * 0.92f), uCol, 1.65f);
        dl.AddLine(sun + new Vector2(r * 0.38f, r * 0.04f), c + new Vector2( r * 0.98f, r * 0.42f), uCol, 1.45f);
    }

    public static bool DrawPhotoModeToggleButton(string id, bool active, Vector2 size, string tooltip)
    {
        var state = active ? ToggleVisualState.Active : ToggleVisualState.Off;
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.95f, 0.56f, 0.25f, 0.95f),
            activeFill:   new Vector4(0.26f, 0.16f, 0.10f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = active
            ? (isLight ? U32(0.76f, 0.34f, 0.04f, 1f) : U32(1.00f, 0.72f, 0.36f, 1f))
            : (isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.74f, 0.76f, 0.82f, hovered ? 0.88f : 0.64f));

        // Eye outline + slash when gizmos hidden
        dl.AddCircle(c, 5.8f, fg, 16, 1.35f);
        dl.AddCircleFilled(c, 2.2f, fg, 10);
        if (active)
            dl.AddLine(c - new Vector2(7.5f, 6.5f), c + new Vector2(7.5f, 6.5f), isLight ? U32(0.78f, 0.16f, 0.18f, 1f) : U32(1.00f, 0.45f, 0.35f, 1f), 1.8f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — LIGHTING & GI 6-ICON TAB BAR (ZERO NUMBERING)
    // ========================================================================
    public static int DrawLightingTabBar(int activeTab)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        const int tabCount = 6;
        float tabW = MathF.Max(28f, MathF.Floor((availW - gap * (tabCount - 1)) / tabCount));
        const float tabH = 34f;

        string[] tooltips =
        [
            "Studio Lights (20 World-Space Lights & 3D Gizmo)",
            "Darkroom, Material & Skin SSS",
            "Contact-Hardening Shadows",
            "SSGI & AO Engine (Live FOV & Motion-Aware)",
            "GodRays Volumetric Shafts (3D Tracked)",
            "Lighting, SSGI & GodRays Presets",
        ];

        Vector4 lightAccent = StudioTheme.AccentLighting;
        Vector4[] accents =
        [
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
        ];

        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < tabCount; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);

            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##light_tab_{i}", size))
                activeTab = i;

            bool isAct = (activeTab == i);
            bool hov   = ImGui.IsItemHovered();

            StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accents[i], 6f, isAct, hov);

            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 4f, maxPos.Y - 3.6f),
                    new Vector2(maxPos.X - 4f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(accents[i].X, accents[i].Y, accents[i].Z, 0.28f)), 2f);
                dl.AddRectFilled(
                    new Vector2(origin.X + 5f, maxPos.Y - 2.6f),
                    new Vector2(maxPos.X - 5f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(accents[i]), 1.5f);
            }

            Vector2 c = (origin + maxPos) * 0.5f - new Vector2(0f, isAct ? 1f : 0f);
            float r = 10.2f;
            Vector4 iconCol = isAct
                ? accents[i]
                : (hov ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff);
            uint uCol = ImGui.ColorConvertFloat4ToU32(iconCol);

            switch (i)
            {
                case 0: // Softbox + rays
                    dl.AddRect(c - new Vector2(7f, 5.5f), c + new Vector2(7f, 5.5f), uCol, 2f, ImDrawFlags.None, 1.5f);
                    dl.AddCircleFilled(c, 2.2f, uCol, 10);
                    dl.AddLine(new Vector2(c.X, c.Y + 5.5f), new Vector2(c.X, c.Y + 9.5f), uCol, 1.4f);
                    dl.AddLine(new Vector2(c.X - 4f, c.Y + 9.5f), new Vector2(c.X + 4f, c.Y + 9.5f), uCol, 1.4f);
                    break;
                case 1: // Material sphere with specular dot
                    dl.AddCircle(c, r * 0.86f, uCol, 24, 1.5f);
                    if (isAct) dl.AddCircleFilled(c, r * 0.86f, ImGui.ColorConvertFloat4ToU32(new Vector4(iconCol.X, iconCol.Y, iconCol.Z, 0.18f)), 24);
                    dl.AddCircleFilled(c + new Vector2(-3.2f, -3.2f), 2.3f, uCol, 12);
                    break;
                case 2: // Cast Shadow sphere + ground shadow ellipse
                    dl.AddCircleFilled(c + new Vector2(-2.5f, -2.5f), 4.8f, uCol, 16);
                    dl.AddRectFilled(new Vector2(c.X - 2f, c.Y + 4.5f), new Vector2(c.X + 8.5f, c.Y + 7.5f),
                        ImGui.ColorConvertFloat4ToU32(new Vector4(iconCol.X, iconCol.Y, iconCol.Z, 0.45f)), 2f);
                    break;
                case 3: // SSGI bounce rays
                    DrawTabIconToneSun(dl, c, r * 0.92f, iconCol, isAct);
                    break;
                case 4: // GodRays volumetric shafts
                    DrawTabIconGodRays(dl, c, r * 0.96f, iconCol, isAct);
                    break;
                case 5: // Preset bookmark
                    DrawTabIconPreset(dl, c, r, iconCol, isAct);
                    break;
            }

            if (hov)
                ImGui.SetTooltip(tooltips[i]);
        }

        return activeTab;
    }

    // ========================================================================
    //  STUDIO v2.0 — LIGHTING ACTION & LISTER VECTOR ICONS
    // ========================================================================

    // Quick Rig 0: 3-Point Studio (3 light nodes around center subject dot)
    public static bool DrawRigThreePointButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(1f, 0.80f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircle(c, 2.0f, col, 10, 1.2f);
        dl.AddCircleFilled(c + new Vector2(-5.5f, -4.0f), 2.2f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 5.5f, -4.0f), 2.2f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 0.0f,  5.5f), 2.2f, col, 10);
        dl.AddLine(c + new Vector2(-4.0f, -2.8f), c + new Vector2(-1.4f, -1.0f), col, 1.1f);
        dl.AddLine(c + new Vector2( 4.0f, -2.8f), c + new Vector2( 1.4f, -1.0f), col, 1.1f);
        dl.AddLine(c + new Vector2( 0.0f,  3.6f), c + new Vector2( 0.0f,  1.8f), col, 1.1f);
        return clicked;
    }

    // Quick Rig 1: Rembrandt (Dramatic split shadow/light portrait circle)
    public static bool DrawRigRembrandtButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(1f, 0.72f, 0.25f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 6.2f;
        dl.AddCircle(c, r, col, 20, 1.45f);
        // Lit left semicircle
        const int segs = 10;
        for (int s = 0; s < segs; s++)
        {
            float a0 = MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
            float a1 = MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
            dl.AddTriangleFilled(c, c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r, c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r, col);
        }
        // Signature Rembrandt cheek highlight triangle on shadow side
        dl.AddTriangleFilled(c + new Vector2(1.8f, -1.2f), c + new Vector2(4.4f, -1.2f), c + new Vector2(2.6f, 1.8f), col);
        return clicked;
    }

    // Quick Rig 2: Clamshell Beauty (Upper + lower softbox arcs cradling subject dot)
    public static bool DrawRigClamshellButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.98f, 0.78f, 0.88f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircleFilled(c, 2.2f, col, 12);
        // Upper softbox arc
        dl.AddLine(c + new Vector2(-6.0f, -3.5f), c + new Vector2(0f, -6.2f), col, 1.65f);
        dl.AddLine(c + new Vector2( 0.0f, -6.2f), c + new Vector2(6.0f, -3.5f), col, 1.65f);
        // Lower fill arc
        dl.AddLine(c + new Vector2(-6.0f,  3.5f), c + new Vector2(0f,  6.2f), col, 1.65f);
        dl.AddLine(c + new Vector2( 0.0f,  6.2f), c + new Vector2(6.0f,  3.5f), col, 1.65f);
        return clicked;
    }

    // Quick Rig 3: Gobo Window Blinds (Framed diagonal/horizontal shutter light bars)
    public static bool DrawRigGoboButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.95f, 0.65f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 bMin = c - new Vector2(6.5f, 5.5f);
        Vector2 bMax = c + new Vector2(6.5f, 5.5f);
        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.35f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y - 2.6f), new Vector2(bMax.X - 1.5f, c.Y - 2.6f), col, 1.6f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y + 0.2f), new Vector2(bMax.X - 1.5f, c.Y + 0.2f), col, 1.6f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y + 3.0f), new Vector2(bMax.X - 1.5f, c.Y + 3.0f), col, 1.6f);
        return clicked;
    }

    // Quick Rig 4: Dual Neon Tubes (Signature vertical glowing bars framing center)
    public static bool DrawRigNeonTubesButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.28f, 0.92f, 0.96f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(c + new Vector2(-6.2f, -5.5f), c + new Vector2(-3.6f, 5.5f), U32(1.00f, 0.74f, 0.30f, 0.95f), 1.3f);
        dl.AddRectFilled(c + new Vector2( 3.6f, -5.5f), c + new Vector2( 6.2f, 5.5f), U32(0.26f, 0.94f, 0.92f, 0.95f), 1.3f);
        dl.AddCircle(c, 2.3f, col, 14, 1.3f);
        return clicked;
    }

    // Quick Rig 5: Beauty Ring + Spline Arch Halo
    public static bool DrawRigRingHaloButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.95f, 0.58f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircle(c + new Vector2(0f, 1.2f), 4.2f, col, 18, 1.55f);
        // Upper glowing arch
        Vector2 a0 = c + new Vector2(-6.8f, -1.0f);
        Vector2 a1 = c + new Vector2(-3.4f, -5.8f);
        Vector2 a2 = c + new Vector2( 3.4f, -5.8f);
        Vector2 a3 = c + new Vector2( 6.8f, -1.0f);
        dl.AddLine(a0, a1, col, 1.4f);
        dl.AddLine(a1, a2, col, 1.4f);
        dl.AddLine(a2, a3, col, 1.4f);
        return clicked;
    }

    // Align Rig to Active Camera PoV (Crosshair reticle + camera-lock target)
    public static bool DrawAlignToCameraButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 4.8f;
        dl.AddCircle(c, r, col, 18, 1.4f);
        dl.AddCircleFilled(c, 1.6f, col, 10);
        dl.AddLine(new Vector2(c.X, c.Y - r - 2.5f), new Vector2(c.X, c.Y - r + 1.2f), col, 1.4f);
        dl.AddLine(new Vector2(c.X, c.Y + r - 1.2f), new Vector2(c.X, c.Y + r + 2.5f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - r - 2.5f, c.Y), new Vector2(c.X - r + 1.2f, c.Y), col, 1.4f);
        dl.AddLine(new Vector2(c.X + r - 1.2f, c.Y), new Vector2(c.X + r + 2.5f, c.Y), col, 1.4f);
        return clicked;
    }

    // Spawn Softbox (+Softbox: rectangle studio emitter + mini '+' corner)
    public static bool DrawSpawnSoftboxButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.80f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddRect(sc - new Vector2(6.0f, 4.5f), sc + new Vector2(6.0f, 4.5f), col, 1.8f, ImDrawFlags.None, 1.45f);
        dl.AddRect(sc - new Vector2(3.2f, 2.2f), sc + new Vector2(3.2f, 2.2f), col, 1.0f, ImDrawFlags.None, 1.0f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Spotlight (+Spotlight: cone beam + emitter head + mini '+')
    public static bool DrawSpawnSpotlightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 top = c + new Vector2(-1.5f, -5.0f);
        Vector2 bl  = c + new Vector2(-7.0f,  5.5f);
        Vector2 br  = c + new Vector2( 4.0f,  5.5f);
        dl.AddTriangle(top, br, bl, col, 1.4f);
        dl.AddCircleFilled(top, 2.1f, col, 10);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Point Light (+Point: glowing omnidirectional bulb with rays + mini '+')
    public static bool DrawSpawnPointLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.84f, 0.34f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddCircleFilled(sc, 3.0f, col, 14);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(sc + dir * 4.4f, sc + dir * 6.4f, col, 1.25f);
        }
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Directional / Sun (+Sun: parallel sunbeams + sun disc + mini '+')
    public static bool DrawSpawnSunLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.72f, 0.25f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sun = c + new Vector2(-4.5f, -3.5f);
        dl.AddCircleFilled(sun, 2.8f, col, 12);
        // 3 parallel directional rays
        dl.AddLine(sun + new Vector2(2.5f,  2.5f), c + new Vector2( 4.5f,  5.5f), col, 1.45f);
        dl.AddLine(sun + new Vector2(-0.5f, 3.8f), c + new Vector2( 1.2f,  6.4f), col, 1.35f);
        dl.AddLine(sun + new Vector2(4.2f,  0.0f), c + new Vector2( 6.8f,  2.6f), col, 1.35f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Tube / LED Bar (+Tube: sleek glowing diagonal capsule + mini '+')
    public static bool DrawSpawnTubeLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.94f, 0.96f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 p0 = c + new Vector2(-6.0f,  5.0f);
        Vector2 p1 = c + new Vector2( 3.5f, -4.5f);
        dl.AddLine(p0, p1, col, 3.0f);
        dl.AddCircleFilled(p0, 1.6f, col, 10);
        dl.AddCircleFilled(p1, 1.6f, col, 10);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Ring Light (+Ring: crisp circular halo + mini '+')
    public static bool DrawSpawnRingLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1.00f, 0.86f, 0.45f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddCircle(sc, 5.2f, col, 20, 2.0f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn 3D Curved Spline Light (+Spline: Bezier arch curve + 3 control dots + mini '+')
    public static bool DrawSpawnSplineLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.95f, 0.56f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 b0 = c + new Vector2(-7.2f,  4.8f);
        Vector2 b1 = c + new Vector2(-1.5f, -5.8f);
        Vector2 b2 = c + new Vector2( 4.2f,  4.8f);
        Vector2 prev = b0;
        for (int s = 1; s <= 8; s++)
        {
            float t = s / 8f;
            float omt = 1f - t;
            Vector2 cur = omt * omt * b0 + 2f * omt * t * b1 + t * t * b2;
            dl.AddLine(prev, cur, col, 1.85f);
            prev = cur;
        }
        dl.AddCircleFilled(b0, 1.5f, col, 8);
        dl.AddCircleFilled(b2, 1.5f, col, 8);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Plane Light (+Plane: angled 3D rectangular softbox panel + emission arrows + mini '+')
    public static bool DrawSpawnPlaneLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.56f, 0.86f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Perspective 3D rectangle panel
        Vector2 p0 = c + new Vector2(-7.0f, -3.5f);
        Vector2 p1 = c + new Vector2( 2.8f, -5.2f);
        Vector2 p2 = c + new Vector2( 4.2f,  3.8f);
        Vector2 p3 = c + new Vector2(-5.6f,  5.5f);
        dl.AddQuadFilled(p0, p1, p2, p3, U32(0.56f, 0.86f, 1.00f, 0.22f));
        dl.AddQuad(p0, p1, p2, p3, col, 1.5f);
        // Center emit arrow
        dl.AddLine(c + new Vector2(-1.4f, 0.2f), c + new Vector2(1.4f, 2.8f), col, 1.25f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn IES Photometric Light (+IES: scalloped double-lobe photometric beam + mini '+')
    public static bool DrawSpawnIesLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1.00f, 0.76f, 0.32f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 top = c + new Vector2(-1.5f, -5.5f);
        dl.AddCircleFilled(top, 2.0f, col, 10);
        // Photometric scalloped lobes (classic V-Ray IES silhouette!)
        Vector2 lOut = c + new Vector2(-7.2f,  4.8f);
        Vector2 lIn  = c + new Vector2(-3.8f,  2.2f);
        Vector2 mid  = c + new Vector2(-1.5f,  6.0f);
        Vector2 rIn  = c + new Vector2( 0.8f,  2.2f);
        Vector2 rOut = c + new Vector2( 4.2f,  4.8f);
        dl.AddLine(top, lOut, col, 1.35f);
        dl.AddLine(lOut, lIn, col, 1.35f);
        dl.AddLine(lIn, mid, col, 1.35f);
        dl.AddLine(mid, rIn, col, 1.35f);
        dl.AddLine(rIn, rOut, col, 1.35f);
        dl.AddLine(rOut, top, col, 1.35f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    public static bool DrawSpawnSpiralLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.82f, 0.48f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Compact 3D helix wave silhouette
        const int segs = 14;
        Vector2 prev = Vector2.Zero;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float ang = t * MathF.PI * 4.5f;
            float px = c.X - 1.5f + MathF.Sin(ang) * 4.2f;
            float py = c.Y + 6.2f - t * 12.4f;
            var cur = new Vector2(px, py);
            if (i > 0)
                dl.AddLine(prev, cur, col, 1.45f);
            prev = cur;
        }
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    public static bool DrawSpawnSphereLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.38f, 0.86f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        var orbCenter = c + new Vector2(-1.5f, 0.5f);
        // Opsi 1: Glowing outer halo + translucent 3D neon orb + bright specular highlight
        uint haloCol = (col & 0x00FFFFFFu) | 0x55000000u;
        uint fillCol = (col & 0x00FFFFFFu) | 0x38000000u;
        uint specCol = enabled ? 0xF2FFFFFFu : ((col & 0x00FFFFFFu) | 0x88000000u);
        dl.AddCircle(orbCenter, 6.8f, haloCol, 24, 1.15f);
        dl.AddCircleFilled(orbCenter, 4.7f, fillCol, 24);
        dl.AddCircle(orbCenter, 4.7f, col, 24, 1.45f);
        dl.AddCircleFilled(orbCenter + new Vector2(-1.4f, -1.4f), 1.35f, specCol, 12);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // 3D Gizmo Operation Button: 0 = Move (Translate), 1 = Rotate, 2 = Scale
    public static bool DrawGizmoOpButton(string id, int opKind, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = opKind switch
        {
            0 => new(0.35f, 0.86f, 1.00f, 1f), // Move (Cyan)
            1 => new(1.00f, 0.78f, 0.28f, 1f), // Rotate (Amber)
            _ => new(0.32f, 0.94f, 0.62f, 1f), // Scale (Mint)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (opKind == 0) // 4-way Move arrows
        {
            float r = 6.2f;
            dl.AddLine(new Vector2(c.X - r, c.Y), new Vector2(c.X + r, c.Y), col, 1.45f);
            dl.AddLine(new Vector2(c.X, c.Y - r), new Vector2(c.X, c.Y + r), col, 1.45f);
            // Arrowheads
            dl.AddTriangleFilled(new(c.X, c.Y - r - 1.2f), new(c.X - 2.3f, c.Y - r + 2.0f), new(c.X + 2.3f, c.Y - r + 2.0f), col);
            dl.AddTriangleFilled(new(c.X, c.Y + r + 1.2f), new(c.X - 2.3f, c.Y + r - 2.0f), new(c.X + 2.3f, c.Y + r - 2.0f), col);
            dl.AddTriangleFilled(new(c.X - r - 1.2f, c.Y), new(c.X - r + 2.0f, c.Y - 2.3f), new(c.X - r + 2.0f, c.Y + 2.3f), col);
            dl.AddTriangleFilled(new(c.X + r + 1.2f, c.Y), new(c.X + r - 2.0f, c.Y - 2.3f), new(c.X + r - 2.0f, c.Y + 2.3f), col);
        }
        else if (opKind == 1) // 3D Rotate orbit ring + arrowhead
        {
            float r = 5.4f;
            const int segs = 14;
            float a0 = -MathF.PI * 0.72f;
            float a1 =  MathF.PI * 0.85f;
            Vector2 prev = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r;
            for (int i = 1; i <= segs; i++)
            {
                float a = a0 + (i / (float)segs) * (a1 - a0);
                Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
                dl.AddLine(prev, pt, col, 1.55f);
                prev = pt;
            }
            // Arrowhead at end
            dl.AddTriangleFilled(prev + new Vector2(1.2f, 0.8f), prev + new Vector2(-3.2f, 1.4f), prev + new Vector2(-0.6f, -3.0f), col);
            dl.AddCircleFilled(c, 1.7f, col, 10);
        }
        else // Scale: inner box + expanding corner arrows
        {
            dl.AddRect(c - new Vector2(5.4f, 5.4f), c + new Vector2(5.4f, 5.4f), col, 1.2f, ImDrawFlags.None, 1.25f);
            dl.AddRectFilled(c - new Vector2(2.2f, 2.2f), c + new Vector2(2.2f, 2.2f), col, 0.8f);
            // Corner ticks
            dl.AddLine(c + new Vector2(2.0f, -2.0f), c + new Vector2(5.6f, -5.6f), col, 1.4f);
            dl.AddLine(c + new Vector2(-2.0f, 2.0f), c + new Vector2(-5.6f, 5.6f), col, 1.4f);
        }
        return clicked;
    }

    // 3D Gizmo Scope Button: wholeObject == true (Uniform Object Cube) vs false (Edit Individual Points)
    public static bool DrawGizmoScopeButton(string id, bool wholeObject, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = wholeObject ? new(0.62f, 0.82f, 1.00f, 1f) : new(0.95f, 0.56f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (wholeObject) // Isometric 3D cube (Whole Object mode)
        {
            Vector2 top = c + new Vector2(0f, -6.0f);
            Vector2 rT  = c + new Vector2(5.4f, -2.8f);
            Vector2 rB  = c + new Vector2(5.4f,  3.2f);
            Vector2 bot = c + new Vector2(0f,   6.2f);
            Vector2 lB  = c + new Vector2(-5.4f, 3.2f);
            Vector2 lT  = c + new Vector2(-5.4f,-2.8f);
            dl.AddLine(top, rT, col, 1.35f); dl.AddLine(rT, rB, col, 1.35f);
            dl.AddLine(rB, bot, col, 1.35f); dl.AddLine(bot, lB, col, 1.35f);
            dl.AddLine(lB, lT, col, 1.35f);  dl.AddLine(lT, top, col, 1.35f);
            dl.AddLine(c, top, col, 1.15f);  dl.AddLine(c, rB, col, 1.15f); dl.AddLine(c, lB, col, 1.15f);
        }
        else // Vertex / Control Points mode (3 nodes linked by curve)
        {
            Vector2 p0 = c + new Vector2(-5.6f,  3.6f);
            Vector2 p1 = c + new Vector2( 0.0f, -4.4f);
            Vector2 p2 = c + new Vector2( 5.6f,  3.6f);
            dl.AddLine(p0, p1, col, 1.25f);
            dl.AddLine(p1, p2, col, 1.25f);
            dl.AddCircleFilled(p0, 2.0f, col, 10);
            dl.AddCircleFilled(p1, 2.2f, col, 10);
            dl.AddCircleFilled(p2, 2.0f, col, 10);
        }
        return clicked;
    }

    // 3D Gizmo Orientation Toggle: World (Globe) vs Local (Tilted Local Axes)
    public static bool DrawGizmoSpaceButton(string id, bool isLocal, Vector2 size, string tooltip)
    {
        Vector4 accent = isLocal ? new(1.00f, 0.78f, 0.28f, 1f) : new(0.32f, 0.88f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isLocal, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        string lbl = isLocal ? "Local" : "World";
        Vector2 ts = ImGui.CalcTextSize(lbl);
        float totalW = 13f + 4f + ts.X;
        float startX = c.X - totalW * 0.5f;
        Vector2 ic = new(startX + 6.0f, c.Y);

        if (!isLocal) // World Globe icon
        {
            dl.AddCircle(ic, 5.2f, col, 16, 1.25f);
            dl.AddLine(ic - new Vector2(5.2f, 0f), ic + new Vector2(5.2f, 0f), col, 1.0f);
            dl.AddLine(ic - new Vector2(0f, 5.2f), ic + new Vector2(0f, 5.2f), col, 1.0f);
            dl.AddCircle(ic, 2.7f, col, 12, 0.95f);
        }
        else // Local Tilted 3D Axes icon
        {
            Vector2 o = ic + new Vector2(-2.2f, 2.2f);
            dl.AddLine(o, o + new Vector2(6.5f, -1.6f), col, 1.4f);  // Local X
            dl.AddLine(o, o + new Vector2(-1.4f, -6.5f), col, 1.4f); // Local Y
            dl.AddLine(o, o + new Vector2(4.2f, 3.6f), col, 1.25f);  // Local Z
            dl.AddCircleFilled(o, 1.8f, col, 10);
        }

        dl.AddText(new Vector2(startX + 16f, c.Y - ts.Y * 0.5f), col, lbl);
        return clicked;
    }

    // Select All Lights Group button (dashed/bracketed multi-node group)
    public static bool DrawSelectAllLightsButton(string id, bool allSelected, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, allSelected, enabled, false, new(0.35f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Corner selection brackets
        float bx = 6.2f, by = 5.2f, t = 2.6f;
        dl.AddLine(c + new Vector2(-bx, -by), c + new Vector2(-bx + t, -by), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx, -by), c + new Vector2(-bx, -by + t), col, 1.3f);
        dl.AddLine(c + new Vector2( bx, -by), c + new Vector2( bx - t, -by), col, 1.3f);
        dl.AddLine(c + new Vector2( bx, -by), c + new Vector2( bx, -by + t), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx,  by), c + new Vector2(-bx + t,  by), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx,  by), c + new Vector2(-bx,  by - t), col, 1.3f);
        dl.AddLine(c + new Vector2( bx,  by), c + new Vector2( bx - t,  by), col, 1.3f);
        dl.AddLine(c + new Vector2( bx,  by), c + new Vector2( bx,  by - t), col, 1.3f);
        // 3 grouped light nodes inside
        dl.AddCircleFilled(c + new Vector2(-2.6f, -1.6f), 1.7f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 2.6f, -1.6f), 1.7f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 0.0f,  2.4f), 1.7f, col, 10);
        return clicked;
    }

    // Trash / Clear All icon (danger red hover)
    public static bool DrawToolTrashButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, true, new(0.98f, 0.36f, 0.38f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Lid + handle
        dl.AddLine(new Vector2(c.X - 5.5f, c.Y - 3.6f), new Vector2(c.X + 5.5f, c.Y - 3.6f), col, 1.5f);
        dl.AddLine(new Vector2(c.X - 2.2f, c.Y - 5.6f), new Vector2(c.X + 2.2f, c.Y - 5.6f), col, 1.4f);
        // Bin body
        dl.AddRect(new Vector2(c.X - 4.2f, c.Y - 3.2f), new Vector2(c.X + 4.2f, c.Y + 5.6f), col, 1.2f, ImDrawFlags.None, 1.35f);
        dl.AddLine(new Vector2(c.X - 1.5f, c.Y - 1.2f), new Vector2(c.X - 1.5f, c.Y + 3.6f), col, 1.15f);
        dl.AddLine(new Vector2(c.X + 1.5f, c.Y - 1.2f), new Vector2(c.X + 1.5f, c.Y + 3.6f), col, 1.15f);
        return clicked;
    }

    // Light Lister: Power ON/OFF icon (22x20)
    public static bool DrawMiniPowerButton(string id, bool isOn, bool effectivelyOn, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.25f, 0.95f, 0.55f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isOn && effectivelyOn, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 4.6f;
        const int segs = 12;
        float aStart = -MathF.PI * 0.28f;
        float aEnd   =  MathF.PI * 1.28f;
        Vector2 prev = c + new Vector2(MathF.Cos(aStart), MathF.Sin(aStart)) * r;
        for (int i = 1; i <= segs; i++)
        {
            float a = aStart + (i / (float)segs) * (aEnd - aStart);
            Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            dl.AddLine(prev, pt, col, 1.45f);
            prev = pt;
        }
        dl.AddLine(new Vector2(c.X, c.Y - r - 1.0f), new Vector2(c.X, c.Y - 0.5f), col, 1.55f);
        return clicked;
    }

    // Light Lister: Solo Star icon (22x20)
    public static bool DrawMiniSoloButton(string id, bool solo, Vector2 size, string tooltip)
    {
        var gold = new Vector4(1.00f, 0.78f, 0.22f, 1f);
        bool clicked = DrawToolButtonBase(id, size, solo, true, false, gold, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Crisp 5-point star outline / filled when solo active
        float rOut = 5.4f, rIn = 2.4f;
        Span<Vector2> pts = stackalloc Vector2[10];
        for (int i = 0; i < 10; i++)
        {
            float ang = -MathF.PI * 0.5f + i * (MathF.PI / 5f);
            float rad = (i % 2 == 0) ? rOut : rIn;
            pts[i] = c + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * rad;
        }
        for (int i = 0; i < 10; i++)
            dl.AddLine(pts[i], pts[(i + 1) % 10], col, solo ? 1.45f : 1.25f);
        if (solo)
            dl.AddCircleFilled(c, 2.4f, col, 10);
        return clicked;
    }

    // Light Lister: Duplicate overlapping squares icon (22x20)
    public static bool DrawMiniDuplicateButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRect(c + new Vector2(-4.8f, -4.5f), c + new Vector2(1.8f, 2.0f), col, 1.2f, ImDrawFlags.None, 1.25f);
        dl.AddRectFilled(c + new Vector2(-1.6f, -1.5f), c + new Vector2(4.8f, 4.8f), ImGui.ColorConvertFloat4ToU32(StudioTheme.UiIconSurface), 1.2f);
        dl.AddRect(c + new Vector2(-1.6f, -1.5f), c + new Vector2(4.8f, 4.8f), col, 1.2f, ImDrawFlags.None, 1.35f);
        return clicked;
    }

    // Light Lister: Delete X / Trash icon (22x20)
    public static bool DrawMiniDeleteButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, true, new(0.98f, 0.36f, 0.38f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float d = 3.8f;
        dl.AddLine(c - new Vector2(d, d), c + new Vector2(d, d), col, 1.6f);
        dl.AddLine(c + new Vector2(d, -d), c + new Vector2(-d, d), col, 1.6f);
        return clicked;
    }

    private static void DrawMiniPlus(ImDrawListPtr dl, Vector2 p, uint col)
    {
        dl.AddLine(new Vector2(p.X - 2.3f, p.Y), new Vector2(p.X + 2.3f, p.Y), col, 1.4f);
        dl.AddLine(new Vector2(p.X, p.Y - 2.3f), new Vector2(p.X, p.Y + 2.3f), col, 1.4f);
    }

    // Shadow Style Vector Icons: 0 = Hard/Crisp, 1 = Balanced, 2 = Silky/Soft
    public static bool DrawShadowStyleButton(string id, int styleKind, bool active, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.68f, 0.74f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Base color components for penumbra feather rings
        Vector4 baseRgb = active
            ? StudioTheme.ResolveAccent(accent)
            : (StudioTheme.IsLightTheme ? StudioTheme.UiIconOff : new Vector4(0.76f, 0.78f, 0.84f, 1f));

        if (styleKind == 0) // Hard / Crisp: sharp solid core + razor-sharp offset shadow circle
        {
            Vector2 sh = c + new Vector2(2.6f, 2.2f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 4.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.45f)), 18);
            dl.AddCircle(sh, 4.5f, col, 18, 1.35f);
            dl.AddCircleFilled(ob, 4.2f, col, 18);
        }
        else if (styleKind == 1) // Balanced: core + medium penumbra ring
        {
            Vector2 sh = c + new Vector2(2.4f, 2.0f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 5.8f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.16f)), 18);
            dl.AddCircleFilled(sh, 4.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.36f)), 18);
            dl.AddCircle(sh, 5.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.50f)), 18, 1.0f);
            dl.AddCircleFilled(ob, 4.0f, col, 18);
        }
        else // Silky / Soft: wide multi-layered feathered penumbra
        {
            Vector2 sh = c + new Vector2(2.2f, 1.8f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 7.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.10f)), 20);
            dl.AddCircleFilled(sh, 5.6f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.18f)), 20);
            dl.AddCircleFilled(sh, 4.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.28f)), 20);
            dl.AddCircleFilled(ob, 3.8f, col, 18);
        }

        return clicked;
    }
}
