using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

public static partial class StudioIconButtons
{
    public static bool DrawRgbGradingButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.32f, 0.88f, 0.56f, 0.95f),
            activeFill:   new Vector4(0.11f, 0.22f, 0.17f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float unit = MathF.Min(size.X, size.Y);
        float circleR = unit * 0.195f;
        float spread  = unit * 0.165f;

        // Equilateral triangle arrangement: Top (Red), Bottom-Left (Green), Bottom-Right (Blue)
        Vector2 pRed   = c + new Vector2(0f, -spread * 0.96f);
        Vector2 pGreen = c + new Vector2(-spread * 0.94f, spread * 0.72f);
        Vector2 pBlue  = c + new Vector2( spread * 0.94f, spread * 0.72f);

        bool isLight = StudioTheme.IsLightTheme;
        if (state == ToggleVisualState.Active)
        {
            if (isLight)
            {
                // Saturated ink-vivid R / G / B discs that stay crisp on Warm Porcelain surfaces
                dl.AddCircleFilled(pRed,   circleR, U32(0.90f, 0.20f, 0.26f, 0.86f), 24);
                dl.AddCircleFilled(pGreen, circleR, U32(0.07f, 0.66f, 0.34f, 0.84f), 24);
                dl.AddCircleFilled(pBlue,  circleR, U32(0.14f, 0.44f, 0.90f, 0.86f), 24);

                dl.AddCircle(pRed,   circleR, U32(0.72f, 0.12f, 0.18f, 0.92f), 24, 1.2f);
                dl.AddCircle(pGreen, circleR, U32(0.04f, 0.48f, 0.24f, 0.92f), 24, 1.2f);
                dl.AddCircle(pBlue,  circleR, U32(0.09f, 0.30f, 0.70f, 0.92f), 24, 1.2f);

                dl.AddCircleFilled(c + new Vector2(0f, spread * 0.12f), circleR * 0.34f, U32(1f, 1f, 1f, 0.88f), 16);
            }
            else
            {
                // Soft outer neon glow halos
                dl.AddCircleFilled(pRed,   circleR * 1.48f, U32(1.00f, 0.20f, 0.26f, 0.22f), 24);
                dl.AddCircleFilled(pGreen, circleR * 1.48f, U32(0.16f, 0.95f, 0.42f, 0.22f), 24);
                dl.AddCircleFilled(pBlue,  circleR * 1.48f, U32(0.22f, 0.55f, 1.00f, 0.24f), 24);

                // Vibrant R / G / B translucent overlapping discs
                dl.AddCircleFilled(pRed,   circleR, U32(1.00f, 0.24f, 0.30f, 0.86f), 24);
                dl.AddCircleFilled(pGreen, circleR, U32(0.18f, 0.92f, 0.42f, 0.82f), 24);
                dl.AddCircleFilled(pBlue,  circleR, U32(0.24f, 0.56f, 1.00f, 0.84f), 24);

                // Crisp luminous rims
                dl.AddCircle(pRed,   circleR, U32(1.00f, 0.62f, 0.66f, 0.95f), 24, 1.25f);
                dl.AddCircle(pGreen, circleR, U32(0.62f, 1.00f, 0.74f, 0.95f), 24, 1.25f);
                dl.AddCircle(pBlue,  circleR, U32(0.65f, 0.82f, 1.00f, 0.95f), 24, 1.25f);

                // Subtle bright additive white core where R+G+B converge
                dl.AddCircleFilled(c + new Vector2(0f, spread * 0.12f), circleR * 0.34f, U32(1f, 1f, 1f, 0.68f), 16);
            }
        }
        else if (state == ToggleVisualState.Standby)
        {
            // Dimmed warm-tinted R/G/B when armed for GPose Only
            dl.AddCircleFilled(pRed,   circleR, U32(0.85f, 0.32f, 0.28f, isLight ? 0.55f : 0.48f), 24);
            dl.AddCircleFilled(pGreen, circleR, U32(0.20f, 0.64f, 0.34f, isLight ? 0.52f : 0.45f), 24);
            dl.AddCircleFilled(pBlue,  circleR, U32(0.24f, 0.48f, 0.82f, isLight ? 0.55f : 0.48f), 24);

            uint sRim = isLight ? U32(0.76f, 0.48f, 0.04f, 0.88f) : U32(1.00f, 0.78f, 0.32f, 0.75f);
            dl.AddCircle(pRed,   circleR, sRim, 24, 1.1f);
            dl.AddCircle(pGreen, circleR, sRim, 24, 1.1f);
            dl.AddCircle(pBlue,  circleR, sRim, 24, 1.1f);
        }
        else
        {
            // Clean monochrome OFF state
            uint fill = isLight
                ? U32(0.306f, 0.365f, 0.459f, hovered ? 0.22f : 0.14f)
                : U32(0.62f, 0.64f, 0.68f, (hovered ? 0.82f : 0.58f) * 0.32f);
            uint rim  = isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.74f, 0.76f, 0.82f, hovered ? 0.82f : 0.58f);

            dl.AddCircleFilled(pRed,   circleR, fill, 24);
            dl.AddCircleFilled(pGreen, circleR, fill, 24);
            dl.AddCircleFilled(pBlue,  circleR, fill, 24);

            dl.AddCircle(pRed,   circleR, rim, 24, 1.25f);
            dl.AddCircle(pGreen, circleR, rim, 24, 1.25f);
            dl.AddCircle(pBlue,  circleR, rim, 24, 1.25f);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    public static bool DrawCameraDofButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.28f, 0.84f, 0.96f, 0.95f),
            activeFill:   new Vector4(0.10f, 0.20f, 0.25f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float unit = MathF.Min(size.X, size.Y);

        // Camera body proportions
        float bodyW = unit * 0.72f;
        float bodyH = unit * 0.46f;
        Vector2 bodyMin = new(c.X - bodyW * 0.5f, c.Y - bodyH * 0.42f);
        Vector2 bodyMax = new(c.X + bodyW * 0.5f, c.Y + bodyH * 0.58f);

        // Top viewfinder pentaprism hump
        float humpWTop = bodyW * 0.28f;
        float humpWBot = bodyW * 0.44f;
        float humpH    = unit * 0.13f;
        Vector2 hTL = new(c.X - humpWTop * 0.5f, bodyMin.Y - humpH);
        Vector2 hTR = new(c.X + humpWTop * 0.5f, bodyMin.Y - humpH);
        Vector2 hBR = new(c.X + humpWBot * 0.5f, bodyMin.Y + 0.5f);
        Vector2 hBL = new(c.X - humpWBot * 0.5f, bodyMin.Y + 0.5f);

        // Shutter button on top-right
        Vector2 shutMin = new(bodyMax.X - bodyW * 0.26f, bodyMin.Y - unit * 0.075f);
        Vector2 shutMax = new(bodyMax.X - bodyW * 0.12f, bodyMin.Y + 0.5f);

        Vector2 lensCenter = new(c.X, (bodyMin.Y + bodyMax.Y) * 0.5f + 0.5f);
        float lensOuterR = bodyH * 0.36f;
        float lensInnerR = bodyH * 0.17f;

        bool isLight = StudioTheme.IsLightTheme;
        if (state == ToggleVisualState.Active)
        {
            // Illuminated camera body (sleek graphite on Light Theme, crisp silver-white on Dark Theme)
            uint bodyCol = isLight
                ? U32(0.176f, 0.227f, 0.310f, 0.98f)
                : U32(0.86f, 0.94f, 0.98f, 0.95f);
            uint shutterCol = isLight
                ? U32(0.055f, 0.624f, 0.431f, 1.0f)
                : U32(0.32f, 0.95f, 0.72f, 1.0f);
            uint lensRingCol = isLight
                ? U32(0.031f, 0.569f, 0.698f, 1.0f)
                : U32(0.26f, 0.92f, 1.00f, 1.0f);
            uint lensInnerCol = isLight
                ? U32(0.055f, 0.647f, 0.800f, 0.95f)
                : U32(0.22f, 0.82f, 0.95f, 0.92f);

            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, shutterCol, 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            // Dark lens barrel + glowing cyan-emerald glass ring
            dl.AddCircleFilled(lensCenter, lensOuterR + 1.5f, U32(0.08f, 0.14f, 0.18f, 1.0f), 24);
            if (!isLight)
                dl.AddCircleFilled(lensCenter, lensOuterR * 1.25f, U32(0.22f, 0.88f, 1.00f, 0.25f), 24);
            dl.AddCircle(lensCenter, lensOuterR, lensRingCol, 24, 1.8f);
            dl.AddCircleFilled(lensCenter, lensInnerR, lensInnerCol, 20);
            // Tiny specular lens glint
            dl.AddCircleFilled(lensCenter + new Vector2(-lensInnerR * 0.45f, -lensInnerR * 0.45f), 1.3f, U32(1f, 1f, 1f, 0.95f), 10);

            // Active status LED on top-left corner of body
            dl.AddCircleFilled(new Vector2(bodyMin.X + bodyW * 0.15f, bodyMin.Y + bodyH * 0.22f), 1.7f,
                isLight ? U32(0.14f, 0.86f, 0.52f, 1.0f) : U32(0.20f, 1.00f, 0.55f, 1.0f), 12);
        }
        else if (state == ToggleVisualState.Standby)
        {
            // Armed (GPose Only while in Gameplay) — amber accent
            uint bodyCol = isLight ? U32(0.42f, 0.36f, 0.24f, 0.92f) : U32(0.74f, 0.70f, 0.60f, 0.80f);
            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, isLight ? U32(0.78f, 0.50f, 0.04f, 1.0f) : U32(1.00f, 0.76f, 0.25f, 0.90f), 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            dl.AddCircleFilled(lensCenter, lensOuterR + 1.2f, U32(0.12f, 0.12f, 0.14f, 1.0f), 24);
            dl.AddCircle(lensCenter, lensOuterR, isLight ? U32(0.86f, 0.58f, 0.08f, 0.98f) : U32(1.00f, 0.78f, 0.28f, 0.95f), 24, 1.6f);
            dl.AddCircleFilled(lensCenter, lensInnerR, U32(0.95f, 0.72f, 0.24f, 0.62f), 18);
        }
        else
        {
            // Clean monochrome OFF state
            float alpha = hovered ? 0.85f : 0.60f;
            uint bodyCol = isLight
                ? ImGui.ColorConvertFloat4ToU32(hovered ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff)
                : U32(0.68f, 0.70f, 0.75f, alpha);
            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, bodyCol, 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            dl.AddCircleFilled(lensCenter, lensOuterR + 1.0f, isLight ? U32(0.94f, 0.96f, 0.98f, 1.0f) : U32(0.14f, 0.15f, 0.17f, 1.0f), 24);
            dl.AddCircle(lensCenter, lensOuterR, bodyCol, 24, 1.4f);
            dl.AddCircleFilled(lensCenter, lensInnerR * 0.85f, isLight ? U32(0.45f, 0.51f, 0.60f, 0.75f) : U32(0.38f, 0.40f, 0.45f, alpha), 16);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    // ========================================================================
    //  STUDIO VECTOR ICON TAB BAR (6 PUBLIC TABS; +1 OPTIONAL DEV TAB)
    // ========================================================================
    public static int DrawStudioTabBar(int activeTab)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
#if LUMIA_DEV_EXT
        const int tabCount = 7;
        float tabW = MathF.Max(26f, MathF.Floor((availW - gap * (tabCount - 1)) / tabCount));
#else
        const int tabCount = 6;
        float tabW = MathF.Max(28f, MathF.Floor((availW - gap * (tabCount - 1)) / tabCount));
#endif
        const float tabH = 34f;

        string[] tooltips =
        [
            "Camera ISP (Sensor Matrix & Profiles)",
            "Lens & DoF (Aperture, Bokeh & 3D Eye-AF)",
            "Tone & Finish (WB, Exposure, Clarity, Tonemap)",
            "Wheels & HSL (3-Way Lift/Gamma/Gain & Selective HSL)",
            "Curves (Click-Drag Monotone Spline Curves)",
            "Presets & Starter Looks",
#if LUMIA_DEV_EXT
            "Color Lab (ReShade / GShade .ini Preset Importer)",
#endif
        ];

        Vector4 colorAccent = StudioTheme.AccentColor;
        Vector4[] accents =
        [
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
#if LUMIA_DEV_EXT
            colorAccent,
#endif
        ];

        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < tabCount; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);

            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##studio_tab_{i}", size))
                activeTab = i;

            bool isAct = (activeTab == i);
            bool hov   = ImGui.IsItemHovered();

            // Frosted-glass tab background pill
            StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accents[i], 6f, isAct, hov);

            // Active glowing bottom accent bar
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
            float r = 10.5f;
            Vector4 iconCol = isAct
                ? accents[i]
                : (hov ? StudioTheme.UiIconOffHover : StudioTheme.UiIconOff);

            switch (i)
            {
                case 0: DrawTabIconSensor(dl, c, r, iconCol, isAct); break;
                case 1: DrawTabIconAperture(dl, c, r, iconCol, isAct); break;
                case 2: DrawTabIconToneSun(dl, c, r, iconCol, isAct); break;
                case 3: DrawTabIconColorWheel(dl, c, r, isAct, hov); break;
                case 4: DrawTabIconCurve(dl, c, r, iconCol, isAct); break;
                case 5: DrawTabIconPreset(dl, c, r, iconCol, isAct); break;
#if LUMIA_DEV_EXT
                case 6: DrawTabIconColorLab(dl, c, r, iconCol, isAct); break;
#endif
            }

            if (hov)
                ImGui.SetTooltip(tooltips[i]);
        }

        return activeTab;
    }

    // Icon 0: Camera Sensor Chip (pins + frame + active inner sensor die)
    private static void DrawTabIconSensor(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.24f : 0.10f));

        float w = r * 1.15f, h = r * 0.82f;
        Vector2 bMin = c - new Vector2(w, h);
        Vector2 bMax = c + new Vector2(w, h);

        dl.AddRectFilled(bMin, bMax, uFill, 2.5f);
        dl.AddRect(bMin, bMax, uCol, 2.5f, ImDrawFlags.None, 1.5f);

        // Inner sensor frame (medium format / 3:2 ratio rectangle)
        dl.AddRect(c - new Vector2(w * 0.58f, h * 0.52f), c + new Vector2(w * 0.58f, h * 0.52f), uCol, 1f, ImDrawFlags.None, 1.2f);
        if (active)
            dl.AddCircleFilled(c, 2.0f, uCol, 12);

        // 3 chip contact pins on top & bottom
        for (int p = -1; p <= 1; p++)
        {
            float px = c.X + p * (w * 0.52f);
            dl.AddLine(new Vector2(px, bMin.Y - 2.6f), new Vector2(px, bMin.Y), uCol, 1.4f);
            dl.AddLine(new Vector2(px, bMax.Y), new Vector2(px, bMax.Y + 2.6f), uCol, 1.4f);
        }
    }

    // Icon 1: Camera Aperture Iris Blades (6-blade optical diaphragm)
    private static void DrawTabIconAperture(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        float outerR = r * 0.98f;
        float innerR = r * 0.42f;

        if (active)
            dl.AddCircleFilled(c, outerR, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, 0.16f)), 24);

        dl.AddCircle(c, outerR, uCol, 24, 1.6f);

        const int blades = 6;
        for (int b = 0; b < blades; b++)
        {
            float a0 = (b / (float)blades) * MathF.PI * 2f;
            float a1 = ((b + 1.35f) / (float)blades) * MathF.PI * 2f;
            Vector2 pIn  = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * innerR;
            Vector2 pOut = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * outerR;
            dl.AddLine(pIn, pOut, uCol, 1.35f);
        }
    }

    // Icon 2: Exposure / Contrast Sun (split contrast disc + 8 rays)
    private static void DrawTabIconToneSun(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        float coreR = r * 0.52f;

        dl.AddCircle(c, coreR, uCol, 20, 1.5f);

        // Filled right semicircle for contrast/exposure feel
        const int segs = 10;
        for (int s = 0; s < segs; s++)
        {
            float a0 = -MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
            float a1 = -MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
            dl.AddTriangleFilled(
                c,
                c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * coreR,
                c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * coreR,
                uCol);
        }

        // 8 radial sun rays
        float rayIn  = coreR + 2.2f;
        float rayOut = r * 1.02f;
        for (int k = 0; k < 8; k++)
        {
            float ang = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(ang), MathF.Sin(ang));
            dl.AddLine(c + dir * rayIn, c + dir * rayOut, uCol, active ? 1.55f : 1.35f);
        }
    }

    // Icon 3: Rainbow Hue Color Wheel Ring (DaVinci Wheels & HSL)
    private static void DrawTabIconColorWheel(ImDrawListPtr dl, Vector2 c, float r, bool active, bool hov)
    {
        float outerR = r * 0.98f;
        float innerR = r * 0.48f;
        float alpha = active ? 0.96f : (hov ? 0.85f : 0.65f);
        float sat   = active ? 0.90f : (hov ? 0.65f : 0.45f);

        const int slices = 18;
        for (int i = 0; i < slices; i++)
        {
            float a0 = (i / (float)slices) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)slices) * MathF.PI * 2f;
            Vector3 rgb = SimpleHsv((i + 0.5f) / slices, sat, active ? 0.98f : 0.82f);
            uint col = U32(rgb.X, rgb.Y, rgb.Z, alpha);

            Vector2 o0 = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * outerR;
            Vector2 o1 = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * outerR;
            Vector2 i0 = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * innerR;
            Vector2 i1 = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * innerR;

            dl.AddQuadFilled(i0, o0, o1, i1, col);
        }

        dl.AddCircleFilled(c, innerR * 0.42f, StudioTheme.IsLightTheme ? U32(0.24f, 0.30f, 0.40f, alpha) : U32(0.95f, 0.95f, 0.98f, alpha), 12);
    }

    // Icon 4: Tone Spline S-Curve Graph
    private static void DrawTabIconCurve(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        uint uBox = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.55f : 0.35f));

        float half = r * 0.90f;
        Vector2 bMin = c - new Vector2(half, half);
        Vector2 bMax = c + new Vector2(half, half);
        dl.AddRect(bMin, bMax, uBox, 2f, ImDrawFlags.None, 1.2f);

        // Smooth S-curve inside box
        Vector2 prev = new(bMin.X + 2f, bMax.Y - 2f);
        const int steps = 10;
        for (int s = 1; s <= steps; s++)
        {
            float t = s / (float)steps;
            float y = t * t * (3f - 2f * t); // Classic S-curve
            Vector2 cur = new(
                bMin.X + 2f + t * (half * 2f - 4f),
                bMax.Y - 2f - y * (half * 2f - 4f));
            dl.AddLine(prev, cur, uCol, 1.8f);
            prev = cur;
        }

        // Two glowing curve anchor dots
        dl.AddCircleFilled(new Vector2(bMin.X + 2.5f, bMax.Y - 2.5f), 2.1f, uCol, 10);
        dl.AddCircleFilled(new Vector2(bMax.X - 2.5f, bMin.Y + 2.5f), 2.1f, uCol, 10);
    }

    // Icon 5: Presets Bookmark Ribbon
    private static void DrawTabIconPreset(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol  = ImGui.ColorConvertFloat4ToU32(col);
        uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.28f : 0.12f));

        float w = r * 0.68f;
        float h = r * 0.92f;
        Vector2 tl = new(c.X - w, c.Y - h);
        Vector2 tr = new(c.X + w, c.Y - h);
        Vector2 br = new(c.X + w, c.Y + h);
        Vector2 mid = new(c.X, c.Y + h * 0.35f);
        Vector2 bl = new(c.X - w, c.Y + h);

        // Fill left & right ribbon halves
        dl.AddQuadFilled(tl, new Vector2(c.X, tl.Y), mid, bl, uFill);
        dl.AddQuadFilled(new Vector2(c.X, tl.Y), tr, br, mid, uFill);

        // Crisp ribbon outline
        dl.AddLine(tl, tr, uCol, 1.55f);
        dl.AddLine(tr, br, uCol, 1.55f);
        dl.AddLine(br, mid, uCol, 1.55f);
        dl.AddLine(mid, bl, uCol, 1.55f);
        dl.AddLine(bl, tl, uCol, 1.55f);

        // Small horizontal preset bar detail inside ribbon
        dl.AddLine(new Vector2(c.X - w * 0.5f, c.Y - h * 0.32f), new Vector2(c.X + w * 0.5f, c.Y - h * 0.32f), uCol, 1.3f);
    }

    // ========================================================================
    //  CAMERA SENSOR FORMAT PROPORTIONAL ICONS (MedFmt 53.7 / FF 36.0 / APS-C 23.5)
    // ========================================================================
    public static bool DrawSensorFormatButton(string id, int formatKind, bool active, Vector2 size, string tooltip)
    {
        var accent = formatKind switch
        {
            0 => new Vector4(1.00f, 0.80f, 0.30f, 1f), // Medium Format (Gold)
            1 => new Vector4(0.28f, 0.88f, 1.00f, 1f), // Full Frame (Cyan)
            _ => new Vector4(0.32f, 0.94f, 0.62f, 1f), // APS-C (Mint)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Outer reference frame (Medium Format 53.7mm scale) so crop factor is visually obvious!
        Vector2 refHalf = new(7.8f, 5.6f);
        if (formatKind > 0)
            dl.AddRect(c - refHalf, c + refHalf, U32(0.55f, 0.58f, 0.65f, 0.30f), 1.5f, ImDrawFlags.None, 1.0f);

        Vector2 dieHalf = formatKind switch
        {
            0 => new(7.8f, 5.6f), // 53.7mm Medium Format (full reference)
            1 => new(5.6f, 3.8f), // 36.0mm Full Frame
            _ => new(3.8f, 2.6f), // 23.5mm APS-C crop
        };

        uint fillCol = active
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.36f))
            : U32(0.75f, 0.78f, 0.84f, 0.14f);

        dl.AddRectFilled(c - dieHalf, c + dieHalf, fillCol, 1.5f);
        dl.AddRect(c - dieHalf, c + dieHalf, col, 1.5f, ImDrawFlags.None, active ? 1.55f : 1.35f);

        // Subtle sensor center reticle dot
        dl.AddCircleFilled(c, 1.2f, col, 8);
        return clicked;
    }

    // ========================================================================
    //  CURVES CHANNEL & RESET VECTOR ICONS (Master / R / G / B / Reset Ch / Reset All)
    // ========================================================================
    public static bool DrawCurveChannelButton(string id, int channel, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = channel switch
        {
            1 => new(1.00f, 0.34f, 0.34f, 1f), // Red
            2 => new(0.28f, 0.94f, 0.45f, 1f), // Green
            3 => new(0.32f, 0.62f, 1.00f, 1f), // Blue
            _ => StudioTheme.IsLightTheme ? new(0.18f, 0.24f, 0.34f, 1f) : new(0.94f, 0.95f, 0.98f, 1f), // Master (Luma)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        float r = 5.4f;
        if (channel == 0) // Master Luma: half-filled luminance/contrast disc
        {
            dl.AddCircle(c, r, col, 20, 1.45f);
            const int segs = 10;
            for (int s = 0; s < segs; s++)
            {
                float a0 = -MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
                float a1 = -MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
                dl.AddTriangleFilled(c, c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r, c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r, col);
            }
        }
        else // R / G / B luminous channel orb
        {
            uint orbFill = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, active ? 0.88f : 0.48f));
            uint orbRim  = ImGui.ColorConvertFloat4ToU32(new Vector4(
                Math.Min(accent.X + 0.25f, 1f),
                Math.Min(accent.Y + 0.25f, 1f),
                Math.Min(accent.Z + 0.25f, 1f),
                active ? 1.0f : 0.72f));
            if (active)
                dl.AddCircleFilled(c, r * 1.32f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.22f)), 18);
            dl.AddCircleFilled(c, r * 0.85f, orbFill, 18);
            dl.AddCircle(c, r * 0.85f, orbRim, 18, 1.25f);
        }
        return clicked;
    }

    public static bool DrawCurveResetChannelButton(string id, int activeChannel, Vector2 size, string tooltip)
    {
        Vector4 accent = activeChannel switch
        {
            1 => new(1.00f, 0.38f, 0.38f, 1f),
            2 => new(0.30f, 0.92f, 0.48f, 1f),
            3 => new(0.36f, 0.65f, 1.00f, 1f),
            _ => StudioTheme.IsLightTheme ? new(0.18f, 0.24f, 0.34f, 1f) : new(0.88f, 0.90f, 0.96f, 1f),
        };
        bool clicked = DrawToolButtonBase(id, size, false, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Diagonal linear reset line (identity curve) + tiny circular reset arc
        dl.AddLine(c + new Vector2(-5.5f, 4.8f), c + new Vector2(5.5f, -4.8f), col, 1.6f);
        dl.AddCircleFilled(c + new Vector2(-5.5f, 4.8f), 1.7f, col, 8);
        dl.AddCircleFilled(c + new Vector2( 5.5f, -4.8f), 1.7f, col, 8);
        // Subtle colored channel indicator dot at top-left
        dl.AddCircleFilled(c + new Vector2(-4.8f, -4.2f), 2.1f, ImGui.ColorConvertFloat4ToU32(accent), 10);
        return clicked;
    }

    public static bool DrawCurveResetAllButton(string id, Vector2 size, string tooltip)
    {
        return DrawToolResetButton(id, size, tooltip);
    }

    // ========================================================================
    //  QUALITY TIER VECTOR ICONS (0 = Fast Bolt, 1 = Balanced Bars, 2 = Ultra Diamond Star)
    // ========================================================================
    public static bool DrawQualityTierButton(string id, int tier, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = tier switch
        {
            0 => new(0.28f, 0.88f, 1.00f, 1f), // Fast (Cyan Bolt)
            1 => new(0.32f, 0.94f, 0.62f, 1f), // Balanced (Mint)
            _ => new(1.00f, 0.80f, 0.30f, 1f), // Ultra (Gold Star)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (tier == 0) // Fast: Crisp Lightning Bolt
        {
            Vector2 p0 = c + new Vector2( 1.2f, -6.2f);
            Vector2 p1 = c + new Vector2(-4.2f,  0.6f);
            Vector2 p2 = c + new Vector2(-0.2f,  0.6f);
            Vector2 p3 = c + new Vector2(-1.5f,  6.2f);
            Vector2 p4 = c + new Vector2( 4.2f, -0.8f);
            Vector2 p5 = c + new Vector2( 0.2f, -0.8f);
            dl.AddTriangleFilled(p0, p5, p1, col);
            dl.AddTriangleFilled(p5, p4, p2, col);
            dl.AddTriangleFilled(p2, p4, p3, col);
        }
        else if (tier == 1) // Balanced: 3-bar quality meter (low, medium, medium-high)
        {
            float bw = 2.6f;
            float baseY = c.Y + 5.2f;
            dl.AddRectFilled(new Vector2(c.X - 6.0f, baseY - 4.2f), new Vector2(c.X - 6.0f + bw, baseY), col, 0.8f);
            dl.AddRectFilled(new Vector2(c.X - 1.3f, baseY - 7.4f), new Vector2(c.X - 1.3f + bw, baseY), col, 0.8f);
            dl.AddRectFilled(new Vector2(c.X + 3.4f, baseY - 10.4f), new Vector2(c.X + 3.4f + bw, baseY),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, active ? 0.55f : 0.35f)), 0.8f);
            dl.AddRect(new Vector2(c.X + 3.4f, baseY - 10.4f), new Vector2(c.X + 3.4f + bw, baseY), col, 0.8f);
        }
        else // Ultra: Luminous 4-Point Diamond Sparkle Star
        {
            float rOut = 6.5f;
            float rIn  = 2.1f;
            Vector2 top = c + new Vector2(0f, -rOut);
            Vector2 bot = c + new Vector2(0f,  rOut);
            Vector2 lft = c + new Vector2(-rOut, 0f);
            Vector2 rgt = c + new Vector2( rOut, 0f);
            Vector2 tl  = c + new Vector2(-rIn, -rIn);
            Vector2 tr  = c + new Vector2( rIn, -rIn);
            Vector2 br  = c + new Vector2( rIn,  rIn);
            Vector2 bl  = c + new Vector2(-rIn,  rIn);

            dl.AddTriangleFilled(c, top, tr, col);
            dl.AddTriangleFilled(c, top, tl, col);
            dl.AddTriangleFilled(c, rgt, tr, col);
            dl.AddTriangleFilled(c, rgt, br, col);
            dl.AddTriangleFilled(c, bot, br, col);
            dl.AddTriangleFilled(c, bot, bl, col);
            dl.AddTriangleFilled(c, lft, bl, col);
            dl.AddTriangleFilled(c, lft, tl, col);
        }

        return clicked;
    }

#if LUMIA_DEV_EXT
    /// <summary>
    /// Crisp vector Erlenmeyer Flask icon for developer tab.
    /// </summary>
    private static void DrawTabIconColorLab(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint stroke = ImGui.ColorConvertFloat4ToU32(col);
        uint fill   = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.36f : 0.18f));
        float th    = active ? 1.65f : 1.40f;

        // Flask silhouette coordinates
        float topY   = c.Y - r * 0.88f;
        float neckY  = c.Y - r * 0.25f;
        float botY   = c.Y + r * 0.82f;
        float neckX  = r * 0.24f;
        float baseX  = r * 0.78f;

        Vector2 lipL  = new(c.X - neckX * 1.45f, topY);
        Vector2 lipR  = new(c.X + neckX * 1.45f, topY);
        Vector2 topL  = new(c.X - neckX, topY);
        Vector2 topR  = new(c.X + neckX, topY);
        Vector2 nckL  = new(c.X - neckX, neckY);
        Vector2 nckR  = new(c.X + neckX, neckY);
        Vector2 botL  = new(c.X - baseX, botY);
        Vector2 botR  = new(c.X + baseX, botY);

        // Glowing liquid trapezoid inside lower flask
        float liqY  = c.Y + r * 0.28f;
        float liqT  = (liqY - neckY) / MathF.Max(botY - neckY, 0.01f);
        float liqX  = neckX + (baseX - neckX) * liqT;
        Vector2 liqTL = new(c.X - liqX + 1.0f, liqY);
        Vector2 liqTR = new(c.X + liqX - 1.0f, liqY);
        Vector2 liqBL = new(c.X - baseX + 1.2f, botY - 0.8f);
        Vector2 liqBR = new(c.X + baseX - 1.2f, botY - 0.8f);
        dl.AddQuadFilled(liqTL, liqTR, liqBR, liqBL, fill);

        // Flask outline
        dl.AddLine(lipL, lipR, stroke, th);
        dl.AddLine(topL, nckL, stroke, th);
        dl.AddLine(topR, nckR, stroke, th);
        dl.AddLine(nckL, botL, stroke, th);
        dl.AddLine(nckR, botR, stroke, th);
        dl.AddLine(botL, botR, stroke, th);

        // Meniscus line & tiny chemistry bubbles
        dl.AddLine(liqTL, liqTR, stroke, 1.1f);
        dl.AddCircleFilled(new Vector2(c.X - r * 0.16f, c.Y + r * 0.54f), 1.3f, stroke, 8);
        dl.AddCircleFilled(new Vector2(c.X + r * 0.22f, c.Y + r * 0.44f), 1.0f, stroke, 8);
    }
#endif
}
