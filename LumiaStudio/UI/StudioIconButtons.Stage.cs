using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

public static partial class StudioIconButtons
{
    // ========================================================================
    //  STAGE & FRAMING — TOP VECTOR ICON TOGGLES (Stage / Particles / Viewfinder / Vertical)
    // ========================================================================
    public static bool DrawStageDepthToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            new Vector4(0.76f, 0.56f, 1.00f, 0.96f),
            new Vector4(0.22f, 0.14f, 0.34f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float sc = MathF.Min(size.X, size.Y) / 34f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = state switch
        {
            ToggleVisualState.Active  => isLight ? U32(0.427f, 0.231f, 0.839f, 1.00f) : U32(0.84f, 0.70f, 1.00f, 1.00f),
            ToggleVisualState.Standby => isLight ? U32(0.722f, 0.420f, 0.000f, 0.95f) : U32(0.95f, 0.76f, 0.28f, 0.95f),
            _                         => isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.56f, 0.58f, 0.65f, 0.85f),
        };
        uint fgSoft = state == ToggleVisualState.Active
            ? (isLight ? U32(0.427f, 0.231f, 0.839f, 0.18f) : U32(0.74f, 0.56f, 1.00f, 0.32f))
            : (isLight ? U32(0.306f, 0.365f, 0.459f, 0.14f) : U32(0.45f, 0.47f, 0.54f, 0.22f));

        // Layered backdrop cards
        Vector2 bMin = c + new Vector2(-6.5f, -7.5f) * sc;
        Vector2 bMax = c + new Vector2( 8.5f,  4.5f) * sc;
        dl.AddRectFilled(bMin, bMax, fgSoft, 2.5f);
        dl.AddRect(bMin, bMax, fg, 2.5f, ImDrawFlags.None, 1.2f);

        Vector2 fMin = c + new Vector2(-8.5f, -4.5f) * sc;
        Vector2 fMax = c + new Vector2( 6.0f,  7.5f) * sc;
        dl.AddRectFilled(fMin, fMax, ImGui.ColorConvertFloat4ToU32(StudioTheme.UiIconSurface), 2.5f);
        dl.AddRect(fMin, fMax, fg, 2.5f, ImDrawFlags.None, 1.5f);

        // Minimal mountain/subject silhouette inside front card
        dl.AddTriangleFilled(
            new Vector2(fMin.X + 2.2f * sc, fMax.Y - 1.5f * sc),
            new Vector2(fMin.X + 7.2f * sc, fMin.Y + 4.8f * sc),
            new Vector2(fMax.X - 2.2f * sc, fMax.Y - 1.5f * sc),
            fgSoft);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawParticlesToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            new Vector4(1.00f, 0.62f, 0.84f, 0.96f),
            new Vector4(0.32f, 0.14f, 0.26f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float sc = MathF.Min(size.X, size.Y) / 34f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = state switch
        {
            ToggleVisualState.Active  => isLight ? U32(0.753f, 0.149f, 0.478f, 1.00f) : U32(1.00f, 0.74f, 0.90f, 1.00f),
            ToggleVisualState.Standby => isLight ? U32(0.722f, 0.420f, 0.000f, 0.95f) : U32(0.95f, 0.76f, 0.28f, 0.95f),
            _                         => isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.56f, 0.58f, 0.65f, 0.85f),
        };

        // Main 4-point sparkle star
        float rOut = 6.8f * sc;
        float rIn  = 2.0f * sc;
        Vector2 sc1 = c + new Vector2(-1.5f, 0.5f) * sc;
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(0f, -rOut), sc1 + new Vector2(rIn, -rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(0f, -rOut), sc1 + new Vector2(-rIn, -rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(rOut, 0f), sc1 + new Vector2(rIn, -rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(rOut, 0f), sc1 + new Vector2(rIn, rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(0f, rOut), sc1 + new Vector2(rIn, rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(0f, rOut), sc1 + new Vector2(-rIn, rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(-rOut, 0f), sc1 + new Vector2(-rIn, rIn), fg);
        dl.AddTriangleFilled(sc1, sc1 + new Vector2(-rOut, 0f), sc1 + new Vector2(-rIn, -rIn), fg);

        // Secondary floating bokeh dots
        dl.AddCircleFilled(c + new Vector2(6.5f, -5.5f) * sc, 2.2f * sc, fg, 12);
        dl.AddCircleFilled(c + new Vector2(5.5f,  6.0f) * sc, 1.5f * sc, fg, 10);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawViewfinderToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            new Vector4(0.38f, 0.88f, 1.00f, 0.96f),
            new Vector4(0.12f, 0.25f, 0.34f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float sc = MathF.Min(size.X, size.Y) / 34f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = state switch
        {
            ToggleVisualState.Active  => isLight ? U32(0.043f, 0.490f, 0.659f, 1.00f) : U32(0.55f, 0.92f, 1.00f, 1.00f),
            ToggleVisualState.Standby => isLight ? U32(0.722f, 0.420f, 0.000f, 0.95f) : U32(0.95f, 0.76f, 0.28f, 0.95f),
            _                         => isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.56f, 0.58f, 0.65f, 0.85f),
        };

        float w = 8.0f * sc, h = 6.2f * sc, leg = 3.8f * sc;
        // 4 viewfinder corner brackets
        dl.AddLine(c + new Vector2(-w, -h), c + new Vector2(-w + leg, -h), fg, 1.6f);
        dl.AddLine(c + new Vector2(-w, -h), c + new Vector2(-w, -h + leg), fg, 1.6f);
        dl.AddLine(c + new Vector2(w, -h), c + new Vector2(w - leg, -h), fg, 1.6f);
        dl.AddLine(c + new Vector2(w, -h), c + new Vector2(w, -h + leg), fg, 1.6f);
        dl.AddLine(c + new Vector2(-w, h), c + new Vector2(-w + leg, h), fg, 1.6f);
        dl.AddLine(c + new Vector2(-w, h), c + new Vector2(-w, h - leg), fg, 1.6f);
        dl.AddLine(c + new Vector2(w, h), c + new Vector2(w - leg, h), fg, 1.6f);
        dl.AddLine(c + new Vector2(w, h), c + new Vector2(w, h - leg), fg, 1.6f);
        // Center AF reticle dot
        dl.AddCircle(c, 2.4f * sc, fg, 14, 1.3f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawVerticalToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            new Vector4(0.32f, 0.94f, 0.64f, 0.96f),
            new Vector4(0.11f, 0.28f, 0.22f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float sc = MathF.Min(size.X, size.Y) / 34f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = state switch
        {
            ToggleVisualState.Active  => isLight ? U32(0.039f, 0.529f, 0.329f, 1.00f) : U32(0.45f, 0.98f, 0.72f, 1.00f),
            ToggleVisualState.Standby => isLight ? U32(0.722f, 0.420f, 0.000f, 0.95f) : U32(0.95f, 0.76f, 0.28f, 0.95f),
            _                         => isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.56f, 0.58f, 0.65f, 0.85f),
        };

        // Upright 9:16 portrait frame with rule-of-thirds hint
        Vector2 rMin = c + new Vector2(-4.8f, -7.8f) * sc;
        Vector2 rMax = c + new Vector2( 4.8f,  7.8f) * sc;
        dl.AddRect(rMin, rMax, fg, 2.0f, ImDrawFlags.None, 1.6f);
        uint gridCol = state == ToggleVisualState.Active
            ? (isLight ? U32(0.039f, 0.529f, 0.329f, 0.45f) : U32(0.45f, 0.98f, 0.72f, 0.45f))
            : (isLight ? U32(0.306f, 0.365f, 0.459f, 0.40f) : U32(0.56f, 0.58f, 0.65f, 0.35f));
        dl.AddLine(new Vector2(rMin.X + 1.5f, c.Y - 2.4f * sc), new Vector2(rMax.X - 1.5f, c.Y - 2.4f * sc), gridCol, 1.0f);
        dl.AddLine(new Vector2(rMin.X + 1.5f, c.Y + 2.4f * sc), new Vector2(rMax.X - 1.5f, c.Y + 2.4f * sc), gridCol, 1.0f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawStickersToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            new Vector4(1.00f, 0.78f, 0.36f, 0.96f),
            new Vector4(0.32f, 0.22f, 0.10f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float sc = MathF.Min(size.X, size.Y) / 34f;
        bool isLight = StudioTheme.IsLightTheme;
        uint fg = state switch
        {
            ToggleVisualState.Active  => isLight ? U32(0.761f, 0.455f, 0.000f, 1.00f) : U32(1.00f, 0.84f, 0.44f, 1.00f),
            ToggleVisualState.Standby => isLight ? U32(0.722f, 0.420f, 0.000f, 0.95f) : U32(0.95f, 0.76f, 0.28f, 0.95f),
            _                         => isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.56f, 0.58f, 0.65f, 0.85f),
        };
        uint fgSoft = state == ToggleVisualState.Active
            ? (isLight ? U32(0.851f, 0.541f, 0.000f, 0.18f) : U32(1.00f, 0.80f, 0.36f, 0.28f))
            : (isLight ? U32(0.306f, 0.365f, 0.459f, 0.12f) : U32(0.45f, 0.47f, 0.54f, 0.20f));

        // Peeled sticker / layered badge icon (rounded square with peeled bottom-right corner)
        float hw = 7.4f * sc;
        float hh = 7.4f * sc;
        Vector2 p0 = c + new Vector2(-hw, -hh);
        Vector2 p1 = c + new Vector2( hw,  hh);
        dl.AddRectFilled(p0, p1, fgSoft, 2.5f);
        dl.AddRect(p0, p1, fg, 2.5f, ImDrawFlags.None, 1.5f);

        // Peeled corner fold at bottom-right
        Vector2 foldA = new(p1.X - 5.2f * sc, p1.Y);
        Vector2 foldB = new(p1.X, p1.Y - 5.2f * sc);
        Vector2 foldC = new(p1.X - 5.2f * sc, p1.Y - 5.2f * sc);
        uint peelCutout = isLight
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.ActivePalette.ButtonBg, 1.0f))
            : U32(0.11f, 0.11f, 0.15f, 0.95f);
        dl.AddTriangleFilled(foldA, foldB, p1, peelCutout);
        dl.AddTriangleFilled(foldA, foldB, foldC, fg);

        // Small star accent inside sticker
        Vector2 stC = c + new Vector2(-1.8f, -1.6f) * sc;
        dl.AddLine(stC + new Vector2(-2.6f, 0f) * sc, stC + new Vector2(2.6f, 0f) * sc, fg, 1.3f);
        dl.AddLine(stC + new Vector2(0f, -2.6f) * sc, stC + new Vector2(0f, 2.6f) * sc, fg, 1.3f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    // ========================================================================
    //  STAGE & FRAMING - 5-ICON VECTOR TAB BAR (Stage | Particles | Viewfinder | Stickers | Vertical)
    // ========================================================================
    public static int DrawStageTabBar(int activeTab)
    {
        string[] tips =
        [
            "Stage Depth\nDepth-keyed virtual backdrops & studio cyclorama behind your character",
            "3D Particles\nDepth-occluded sakura petals, snow, feathers, butterflies & bokeh",
            "Overlay\nCamera viewfinders, live broadcast & social feed HUD + screenshot stamper",
            "Stickers & Layers\nMulti-layer transparent PNG stickers, AF boxes, frames & watermarks",
            "Vertical Preview\nLive 90 deg upright portrait previewer & lossless Auto-Crop",
        ];

        Vector4 accent = StudioTheme.AccentStage;
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        float tabW = MathF.Max(36f, MathF.Floor((availW - gap * 4f) / 5f));
        const float tabH = 30f;
        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < 5; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            Vector2 p0 = ImGui.GetCursorScreenPos();
            Vector2 sz = new(tabW, tabH);
            Vector2 p1 = p0 + sz;

            if (ImGui.InvisibleButton($"##stage_vtab_{i}", sz))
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
            uint col = ImGui.ColorConvertFloat4ToU32(isAct ? accent : (hov ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff));

            switch (i)
            {
                case 0: // Stage Depth (layered frames)
                    dl.AddRect(c + new Vector2(-5.5f, -6.2f), c + new Vector2(7.0f, 3.8f), col, 2f, ImDrawFlags.None, 1.2f);
                    dl.AddRectFilled(c + new Vector2(-7.0f, -3.6f), c + new Vector2(5.2f, 6.2f), ImGui.ColorConvertFloat4ToU32(StudioTheme.UiIconSurface), 2f);
                    dl.AddRect(c + new Vector2(-7.0f, -3.6f), c + new Vector2(5.2f, 6.2f), col, 2f, ImDrawFlags.None, 1.5f);
                    break;
                case 1: // 3D Particles (sparkle + dots)
                    dl.AddLine(c + new Vector2(-6.5f, 0.5f), c + new Vector2(3.5f, 0.5f), col, 1.6f);
                    dl.AddLine(c + new Vector2(-1.5f, -4.5f), c + new Vector2(-1.5f, 5.5f), col, 1.6f);
                    dl.AddCircleFilled(c + new Vector2(5.2f, -4.2f), 2.0f, col, 12);
                    dl.AddCircleFilled(c + new Vector2(4.4f,  4.8f), 1.5f, col, 10);
                    break;
                case 2: // Camera Viewfinder (corner brackets + reticle)
                    dl.AddLine(c + new Vector2(-7f, -5.5f), c + new Vector2(-3.5f, -5.5f), col, 1.5f);
                    dl.AddLine(c + new Vector2(-7f, -5.5f), c + new Vector2(-7f, -2f), col, 1.5f);
                    dl.AddLine(c + new Vector2(7f, -5.5f), c + new Vector2(3.5f, -5.5f), col, 1.5f);
                    dl.AddLine(c + new Vector2(7f, -5.5f), c + new Vector2(7f, -2f), col, 1.5f);
                    dl.AddLine(c + new Vector2(-7f, 5.5f), c + new Vector2(-3.5f, 5.5f), col, 1.5f);
                    dl.AddLine(c + new Vector2(-7f, 5.5f), c + new Vector2(-7f, 2f), col, 1.5f);
                    dl.AddLine(c + new Vector2(7f, 5.5f), c + new Vector2(3.5f, 5.5f), col, 1.5f);
                    dl.AddLine(c + new Vector2(7f, 5.5f), c + new Vector2(7f, 2f), col, 1.5f);
                    dl.AddCircle(c, 2.2f, col, 14, 1.3f);
                    break;
                case 3: // Stickers & Layers (peeled sticker badge)
                    dl.AddRect(c + new Vector2(-6.2f, -6.2f), c + new Vector2(6.2f, 6.2f), col, 2.0f, ImDrawFlags.None, 1.4f);
                    dl.AddTriangleFilled(c + new Vector2(1.6f, 6.2f), c + new Vector2(6.2f, 1.6f), c + new Vector2(1.6f, 1.6f), col);
                    dl.AddLine(c + new Vector2(-3.8f, -1.6f), c + new Vector2(0.8f, -1.6f), col, 1.2f);
                    dl.AddLine(c + new Vector2(-1.5f, -3.9f), c + new Vector2(-1.5f, 0.7f), col, 1.2f);
                    break;
                case 4: // Vertical Preview (upright 9:16 portrait rectangle)
                    dl.AddRect(c + new Vector2(-4.4f, -6.8f), c + new Vector2(4.4f, 6.8f), col, 1.8f, ImDrawFlags.None, 1.5f);
                    dl.AddLine(c + new Vector2(-3.2f, -2.0f), c + new Vector2(3.2f, -2.0f), col, 1.0f);
                    dl.AddLine(c + new Vector2(-3.2f,  2.0f), c + new Vector2(3.2f,  2.0f), col, 1.0f);
                    break;
            }

            if (hov)
                ImGui.SetTooltip(tips[i]);
        }

        return activeTab;
    }
}
