using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Crisp resolution-independent vector icon toggle buttons rendered via ImGui DrawList:
///   1. RGB Color Grading Toggle (3 triangle-arranged circles that illuminate R / G / B when active)
///   2. Camera Lens DoF Toggle (minimalist camera body + illuminated aperture lens ring & LED)
/// </summary>
public static partial class StudioIconButtons
{
    public enum ToggleVisualState
    {
        Off = 0,
        Standby = 1, // Armed (e.g., GPose Only while outside GPose)
        Active = 2,  // Live rendering
    }

    private static void DrawButtonFrame(
        ImDrawListPtr dl,
        Vector2 min,
        Vector2 max,
        ToggleVisualState state,
        bool hovered,
        bool held,
        Vector4 activeBorder,
        Vector4 activeFill)
    {
        var p = StudioTheme.ActivePalette;
        Vector4 fill;
        Vector4 border;

        if (state == ToggleVisualState.Active)
        {
            if (StudioTheme.UseUnifiedThemeAccent)
            {
                Vector4 ua = StudioTheme.UnifiedThemeAccent;
                activeBorder = ua;
                activeFill = new Vector4(ua.X * 0.24f + 0.06f, ua.Y * 0.24f + 0.06f, ua.Z * 0.24f + 0.07f, 1.00f);
            }
            fill = p.IsLight
                ? new Vector4(
                    Math.Clamp(p.CardTop.X * 0.78f + activeBorder.X * 0.22f, 0f, 1f),
                    Math.Clamp(p.CardTop.Y * 0.78f + activeBorder.Y * 0.22f, 0f, 1f),
                    Math.Clamp(p.CardTop.Z * 0.78f + activeBorder.Z * 0.22f, 0f, 1f),
                    1.00f)
                : activeFill;
            border = activeBorder;
        }
        else if (state == ToggleVisualState.Standby)
        {
            fill = p.IsLight
                ? new Vector4(0.98f, 0.93f, 0.80f, 1.00f)
                : new Vector4(0.22f, 0.19f, 0.11f, 1.00f);
            border = p.IsLight
                ? new Vector4(0.78f, 0.54f, 0.06f, 0.90f)
                : new Vector4(0.95f, 0.74f, 0.24f, 0.88f);
        }
        else
        {
            fill = new Vector4(p.ButtonBg.X, p.ButtonBg.Y, p.ButtonBg.Z, 0.96f);
            border = new Vector4(p.Border.X, p.Border.Y, p.Border.Z, p.IsLight ? 0.32f : 0.45f);
        }

        if (hovered)
        {
            float delta = p.IsLight ? -0.05f : 0.06f;
            fill = new Vector4(
                Math.Clamp(fill.X + delta, 0f, 1f),
                Math.Clamp(fill.Y + delta, 0f, 1f),
                Math.Clamp(fill.Z + delta, 0f, 1f),
                1f);
            border.W = MathF.Min(1f, border.W + 0.30f);
        }
        if (held)
        {
            float m = p.IsLight ? 0.92f : 0.85f;
            fill = new Vector4(fill.X * m, fill.Y * m, fill.Z * m, 1f);
        }

        dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(fill), 6f);
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(border), 6f, ImDrawFlags.None,
            state == ToggleVisualState.Active ? 1.6f : 1.1f);
    }

    private static uint U32(float r, float g, float b, float a)
        => ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));

    private static Vector3 SimpleHsv(float h, float s, float v)
    {
        float r = Math.Clamp(MathF.Abs(((h * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float g = Math.Clamp(MathF.Abs((((h + 2f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float b = Math.Clamp(MathF.Abs((((h + 1f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        return new Vector3(
            v * (1f + s * (r - 1f)),
            v * (1f + s * (g - 1f)),
            v * (1f + s * (b - 1f)));
    }

    // ========================================================================
    //  STUDIO COMPACT UTILITY TOOLBAR ICONS (ROW 2)
    // ========================================================================
    public static void DrawToolbarDivider(float height = 24f)
    {
        ImGui.SameLine(0, 6);
        Vector2 p = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(2f, height));
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(
            new Vector2(p.X + 1f, p.Y + 4f),
            new Vector2(p.X + 1f, p.Y + height - 4f),
            U32(0.45f, 0.48f, 0.56f, 0.38f), 1.0f);
    }

    private static bool DrawToolButtonBase(
        string id,
        Vector2 size,
        bool active,
        bool enabled,
        bool dangerHover,
        Vector4 activeAccent,
        string tooltip,
        out Vector2 center,
        out uint iconColor,
        out bool rightClicked)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        center = (origin + maxPos) * 0.5f;

        bool rawClick = ImGui.InvisibleButton(id, size);
        bool hovered  = ImGui.IsItemHovered();
        bool held     = ImGui.IsItemActive();
        rightClicked  = enabled && hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool clicked  = enabled && rawClick;

        var p = StudioTheme.ActivePalette;
        activeAccent = StudioTheme.ResolveAccent(activeAccent);
        Vector4 fill;
        Vector4 border;
        Vector4 fg;

        if (!enabled)
        {
            fill   = new Vector4(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.60f);
            border = new Vector4(p.Border.X, p.Border.Y, p.Border.Z, 0.22f);
            fg     = new Vector4(p.TextDisabled.X, p.TextDisabled.Y, p.TextDisabled.Z, 0.48f);
        }
        else if (active)
        {
            fill   = p.IsLight
                ? new Vector4(
                    Math.Clamp(p.CardTop.X * 0.80f + activeAccent.X * 0.20f, 0f, 1f),
                    Math.Clamp(p.CardTop.Y * 0.80f + activeAccent.Y * 0.20f, 0f, 1f),
                    Math.Clamp(p.CardTop.Z * 0.80f + activeAccent.Z * 0.20f, 0f, 1f),
                    1.0f)
                : new Vector4(activeAccent.X * 0.24f + 0.06f, activeAccent.Y * 0.24f + 0.06f, activeAccent.Z * 0.24f + 0.07f, 1.0f);
            border = new Vector4(activeAccent.X, activeAccent.Y, activeAccent.Z, hovered ? 1.0f : 0.80f);
            fg     = p.IsLight
                ? activeAccent
                : new Vector4(
                    Math.Min(activeAccent.X + 0.12f, 1f),
                    Math.Min(activeAccent.Y + 0.12f, 1f),
                    Math.Min(activeAccent.Z + 0.12f, 1f),
                    1.0f);
        }
        else if (dangerHover && hovered)
        {
            fill   = p.IsLight ? new Vector4(0.98f, 0.86f, 0.86f, 1.0f) : new Vector4(0.32f, 0.13f, 0.15f, 1.0f);
            border = new Vector4(0.92f, 0.30f, 0.32f, 0.92f);
            fg     = p.IsLight ? new Vector4(0.76f, 0.16f, 0.18f, 1.0f) : new Vector4(1.00f, 0.62f, 0.62f, 1.0f);
        }
        else
        {
            float hShift = p.IsLight ? -0.05f : 0.06f;
            fill   = hovered
                ? new Vector4(Math.Clamp(p.ButtonBg.X + hShift, 0f, 1f), Math.Clamp(p.ButtonBg.Y + hShift, 0f, 1f), Math.Clamp(p.ButtonBg.Z + hShift, 0f, 1f), 1.0f)
                : new Vector4(p.ButtonBg.X, p.ButtonBg.Y, p.ButtonBg.Z, 0.96f);
            border = hovered
                ? new Vector4(StudioTheme.ActiveAccent.X, StudioTheme.ActiveAccent.Y, StudioTheme.ActiveAccent.Z, 0.65f)
                : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, p.IsLight ? 0.32f : 0.45f);
            fg     = hovered ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary;
        }

        if (enabled && held)
        {
            float m = p.IsLight ? 0.92f : 0.82f;
            fill = new Vector4(fill.X * m, fill.Y * m, fill.Z * m, 1.0f);
        }

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(fill), 4.5f);
        dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(border), 4.5f, ImDrawFlags.None, active ? 1.4f : 1.0f);

        iconColor = ImGui.ColorConvertFloat4ToU32(fg);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }
}
