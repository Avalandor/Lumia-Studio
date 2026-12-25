using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Tracks Explorer-style single, Ctrl+Click, and Shift+Click multi-selection over visible preset keys.
/// </summary>
public sealed class PresetSelectionState
{
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private string _anchorKey = string.Empty;

    public int Count => _selected.Count;
    public bool Contains(string key) => !string.IsNullOrEmpty(key) && _selected.Contains(key);

    public void Clear()
    {
        _selected.Clear();
        _anchorKey = string.Empty;
    }

    public void Prune(IEnumerable<string> validKeys)
    {
        if (_selected.Count == 0) return;
        var valid = new HashSet<string>(validKeys, StringComparer.OrdinalIgnoreCase);
        _selected.RemoveWhere(k => !valid.Contains(k));
        if (!string.IsNullOrEmpty(_anchorKey) && !valid.Contains(_anchorKey))
            _anchorKey = string.Empty;
    }

    public void HandleClick(IReadOnlyList<string> visibleOrder, string clickedKey, bool ctrl, bool shift)
    {
        if (string.IsNullOrEmpty(clickedKey)) return;

        if (shift && !string.IsNullOrEmpty(_anchorKey))
        {
            int a = IndexOfKey(visibleOrder, _anchorKey);
            int b = IndexOfKey(visibleOrder, clickedKey);
            if (a >= 0 && b >= 0)
            {
                if (!ctrl) _selected.Clear();
                int lo = Math.Min(a, b);
                int hi = Math.Max(a, b);
                for (int i = lo; i <= hi; i++)
                    _selected.Add(visibleOrder[i]);
                return;
            }
        }

        if (ctrl)
        {
            if (!_selected.Remove(clickedKey))
                _selected.Add(clickedKey);
            _anchorKey = clickedKey;
        }
        else
        {
            _selected.Clear();
            _selected.Add(clickedKey);
            _anchorKey = clickedKey;
        }
    }

    public void EnsureContextSelection(string clickedKey)
    {
        if (string.IsNullOrEmpty(clickedKey)) return;
        if (!_selected.Contains(clickedKey))
        {
            _selected.Clear();
            _selected.Add(clickedKey);
            _anchorKey = clickedKey;
        }
    }

    public List<UserPresetEntry> GetSelectedEntries(IReadOnlyList<UserPresetEntry> allEntries)
        => allEntries.Where(e => _selected.Contains(e.RelativeKey)).ToList();

    private static int IndexOfKey(IReadOnlyList<string> list, string key)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], key, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }
}

/// <summary>
/// Shared ImGui components for subfolder-based user preset grouping and custom folder colors.
/// Styled to match the glass-strip + 3px left accent bar headers in Color Grade Looks.
/// </summary>
public static class PresetGroupUi
{
    public static Vector4 ResolveGroupAccent(StudioConfig? config, string scope, string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return StudioTheme.AdaptText(new Vector4(UserPresetStore.UngroupedColor, 1f));

        if (config?.PresetGroupColors != null)
        {
            string key = UserPresetStore.MakeColorConfigKey(scope, groupName);
            if (config.PresetGroupColors.TryGetValue(key, out string? hex) &&
                UserPresetStore.TryParseHexColor(hex, out var custom))
            {
                return StudioTheme.AdaptText(new Vector4(custom, 1f));
            }
        }

        return StudioTheme.AdaptText(new Vector4(UserPresetStore.GetDefaultGroupColor(groupName), 1f));
    }

    public static void SetGroupColor(StudioConfig? config, Action? saveConfig, string scope, string groupName, Vector3? rgb)
    {
        if (config == null || string.IsNullOrWhiteSpace(groupName)) return;
        config.PresetGroupColors ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string key = UserPresetStore.MakeColorConfigKey(scope, groupName);
        if (rgb.HasValue)
            config.PresetGroupColors[key] = UserPresetStore.FormatHexColor(rgb.Value);
        else
            config.PresetGroupColors.Remove(key);

        saveConfig?.Invoke();
    }

    /// <summary>
    /// Draws a compact inline target-group selector combo + 26x26 Folder+ icon button popup.
    /// Designed to sit on the same row as the preset name input and Save/Open icons.
    /// </summary>
    public static void DrawGroupSelectorInline(
        string idSuffix,
        string baseDir,
        IReadOnlyList<string> groups,
        ref string selectedGroup,
        ref string newGroupInput,
        StudioConfig? config,
        Action? saveConfig,
        Action onChanged,
        Action<string> setStatus,
        float comboWidth = 112f)
    {
        // Keep selection valid if folder was deleted externally
        string curGroup = selectedGroup;
        if (!string.IsNullOrEmpty(curGroup) &&
            !groups.Any(g => string.Equals(g, curGroup, StringComparison.OrdinalIgnoreCase)))
        {
            selectedGroup = string.Empty;
        }

        string preview = string.IsNullOrEmpty(selectedGroup) ? "Ungrouped" : selectedGroup;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo($"##grpSel_{idSuffix}", preview))
        {
            bool isRoot = string.IsNullOrEmpty(selectedGroup);
            if (ImGui.Selectable($"Ungrouped##grpOpt_root_{idSuffix}", isRoot))
                selectedGroup = string.Empty;
            if (isRoot) ImGui.SetItemDefaultFocus();

            foreach (string g in groups)
            {
                Vector4 col = ResolveGroupAccent(config, idSuffix, g);
                bool isSel = string.Equals(selectedGroup, g, StringComparison.OrdinalIgnoreCase);
                ImGui.PushStyleColor(ImGuiCol.Text, col);
                if (ImGui.Selectable($"  {g}##grpOpt_{idSuffix}_{g}", isSel))
                    selectedGroup = g;
                ImGui.PopStyleColor();
                if (isSel) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Target folder group for saving new presets.");

        ImGui.SameLine(0, 4);
        string popupId = $"newGrpPop_{idSuffix}";
        if (DrawNewGroupIconButton($"##btnGrp_{idSuffix}", "Create New Group\nAdd a folder to organize your saved presets."))
        {
            newGroupInput = string.Empty;
            ImGui.OpenPopup(popupId);
        }

        if (ImGui.BeginPopup(popupId))
        {
            ImGui.TextUnformatted("Create New Preset Group");
            ImGui.SetNextItemWidth(190f);
            if (ImGui.IsWindowAppearing())
                ImGui.SetKeyboardFocusHere();
            bool enterCreate = ImGui.InputTextWithHint(
                $"##newGrpIn_{idSuffix}", "e.g. Portraits, Outdoor...", ref newGroupInput, 48,
                ImGuiInputTextFlags.EnterReturnsTrue);

            bool canCreate = !string.IsNullOrWhiteSpace(newGroupInput);
            ImGui.BeginDisabled(!canCreate);
            if (ImGui.Button($"Create##doGrp_{idSuffix}") || (enterCreate && canCreate))
            {
                if (UserPresetStore.TryCreateGroup(baseDir, newGroupInput, out string safeGroup, out string err))
                {
                    selectedGroup = safeGroup;
                    newGroupInput = string.Empty;
                    onChanged();
                    setStatus($"Created group: {safeGroup}");
                    ImGui.CloseCurrentPopup();
                }
                else
                {
                    setStatus($"Could not create group: {err}");
                }
            }
            ImGui.EndDisabled();

            ImGui.SameLine();
            if (ImGui.Button($"Cancel##canGrp_{idSuffix}"))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }
    }

    // ========================================================================
    //  COMPACT GLASS-OUTLINE VECTOR ICON BUTTONS (26x26px)
    // ========================================================================
    public const float IconBtnSize = 26f;

    private static bool DrawIconBtnBase(
        string id, bool enabled, Vector4? accentTint, string tooltip,
        out Vector2 c, out uint fgCol)
    {
        float sz = MathF.Max(IconBtnSize, ImGui.GetFrameHeight());
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(sz, sz);
        Vector2 maxPos = origin + size;
        c = origin + size * 0.5f;

        ImGui.BeginDisabled(!enabled);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();
        ImGui.EndDisabled();

        var dl = ImGui.GetWindowDrawList();
        var p = StudioTheme.ActivePalette;
        Vector4 bg, border, fg;
        if (p.IsLight)
        {
            if (accentTint.HasValue && enabled)
            {
                var a = StudioTheme.AdaptText(accentTint.Value);
                float bgAlpha = held ? 0.26f : (hov ? 0.22f : 0.15f);
                bg = new Vector4(
                    Math.Clamp(p.CardTop.X * (1f - bgAlpha) + a.X * bgAlpha, 0f, 1f),
                    Math.Clamp(p.CardTop.Y * (1f - bgAlpha) + a.Y * bgAlpha, 0f, 1f),
                    Math.Clamp(p.CardTop.Z * (1f - bgAlpha) + a.Z * bgAlpha, 0f, 1f),
                    1.00f);
                border = new Vector4(a.X, a.Y, a.Z, hov ? 0.85f : 0.56f);
                fg = new Vector4(a.X, a.Y, a.Z, 1.00f);
            }
            else
            {
                bg = !enabled
                    ? new Vector4(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.72f)
                    : (held
                        ? new Vector4(p.ButtonBg.X * 0.90f, p.ButtonBg.Y * 0.90f, p.ButtonBg.Z * 0.90f, 1.00f)
                        : (hov
                            ? new Vector4(p.ButtonBg.X * 0.95f, p.ButtonBg.Y * 0.95f, p.ButtonBg.Z * 0.95f, 1.00f)
                            : new Vector4(p.ButtonBg.X, p.ButtonBg.Y, p.ButtonBg.Z, 1.00f)));
                border = hov && enabled
                    ? new Vector4(StudioTheme.ActiveAccent.X, StudioTheme.ActiveAccent.Y, StudioTheme.ActiveAccent.Z, 0.72f)
                    : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, enabled ? MathF.Max(0.32f, p.Border.W * 1.45f) : 0.16f);
                fg = enabled
                    ? (hov ? StudioTheme.UiTextPrimary : Vector4.Lerp(p.Text, p.TextDisabled, 0.18f))
                    : new Vector4(p.TextDisabled.X, p.TextDisabled.Y, p.TextDisabled.Z, 0.58f);
            }
        }
        else if (accentTint.HasValue && enabled)
        {
            var a = accentTint.Value;
            bg = new Vector4(a.X * 0.20f + 0.08f, a.Y * 0.20f + 0.08f, a.Z * 0.20f + 0.09f, held ? 0.98f : (hov ? 0.92f : 0.78f));
            border = new Vector4(a.X, a.Y, a.Z, hov ? 0.90f : 0.56f);
            fg = new Vector4(MathF.Min(1f, a.X * 0.95f + 0.12f), MathF.Min(1f, a.Y * 0.95f + 0.12f), MathF.Min(1f, a.Z * 0.95f + 0.12f), 1f);
        }
        else
        {
            bg = !enabled
                ? new Vector4(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.65f)
                : (held
                    ? new Vector4(MathF.Min(1f, p.ButtonBg.X * 1.25f), MathF.Min(1f, p.ButtonBg.Y * 1.25f), MathF.Min(1f, p.ButtonBg.Z * 1.25f), 0.96f)
                    : (hov
                        ? new Vector4(MathF.Min(1f, p.ButtonBg.X * 1.15f), MathF.Min(1f, p.ButtonBg.Y * 1.15f), MathF.Min(1f, p.ButtonBg.Z * 1.15f), 0.96f)
                        : new Vector4(p.ButtonBg.X, p.ButtonBg.Y, p.ButtonBg.Z, 0.92f)));
            border = hov && enabled
                ? new Vector4(StudioTheme.ActiveAccent.X, StudioTheme.ActiveAccent.Y, StudioTheme.ActiveAccent.Z, 0.72f)
                : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, enabled ? MathF.Max(0.36f, p.Border.W * 1.50f) : 0.20f);
            fg = enabled
                ? (hov ? p.Text : Vector4.Lerp(p.Text, p.TextDisabled, 0.24f))
                : new Vector4(p.TextDisabled.X, p.TextDisabled.Y, p.TextDisabled.Z, 0.52f);
        }

        dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(bg), 5f);
        dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(border), 5f);
        fgCol = ImGui.ColorConvertFloat4ToU32(fg);

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked && enabled;
    }

    public static bool DrawNewGroupIconButton(string id, string tooltip)
    {
        bool clicked = DrawIconBtnBase(id, true, null, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Clean folder outline + centered '+'
        Vector2 p0 = new(c.X - 6.2f, c.Y - 4.8f);
        Vector2 p1 = new(c.X + 6.2f, c.Y + 5.0f);
        dl.AddLine(new Vector2(p0.X, p0.Y + 1.2f), new Vector2(p0.X, p1.Y - 1f), col, 1.4f);
        dl.AddLine(new Vector2(p0.X, p1.Y), new Vector2(p1.X, p1.Y), col, 1.4f);
        dl.AddLine(new Vector2(p1.X, p1.Y - 1f), new Vector2(p1.X, p0.Y + 2.2f), col, 1.4f);
        dl.AddLine(new Vector2(p0.X, p0.Y), new Vector2(c.X - 1.2f, p0.Y), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 1.2f, p0.Y), new Vector2(c.X + 0.6f, p0.Y + 2.0f), col, 1.4f);
        dl.AddLine(new Vector2(c.X + 0.6f, p0.Y + 2.0f), new Vector2(p1.X, p0.Y + 2.0f), col, 1.4f);
        // '+' inside
        dl.AddLine(new Vector2(c.X, c.Y - 1.0f), new Vector2(c.X, c.Y + 3.2f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 2.1f, c.Y + 1.1f), new Vector2(c.X + 2.1f, c.Y + 1.1f), col, 1.4f);
        return clicked;
    }

    public static bool DrawSaveIconButton(string id, bool enabled, string tooltip)
    {
        var mint = new Vector4(0.32f, 0.88f, 0.64f, 1f);
        bool clicked = DrawIconBtnBase(id, enabled, mint, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Clean floppy disk outline (chamfered top-right)
        float hw = 5.4f, hh = 5.6f;
        dl.AddLine(new Vector2(c.X - hw, c.Y - hh), new Vector2(c.X + hw - 2.4f, c.Y - hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw - 2.4f, c.Y - hh), new Vector2(c.X + hw, c.Y - hh + 2.4f), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw, c.Y - hh + 2.4f), new Vector2(c.X + hw, c.Y + hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw, c.Y + hh), new Vector2(c.X - hw, c.Y + hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X - hw, c.Y + hh), new Vector2(c.X - hw, c.Y - hh), col, 1.45f);
        // Top shutter slot + bottom label box
        dl.AddRect(new Vector2(c.X - 2.8f, c.Y - hh), new Vector2(c.X + 2.0f, c.Y - 1.6f), col, 0f, ImDrawFlags.None, 1.25f);
        dl.AddRect(new Vector2(c.X - 3.2f, c.Y + 1.2f), new Vector2(c.X + 3.2f, c.Y + hh), col, 0f, ImDrawFlags.None, 1.25f);
        return clicked;
    }

    public static bool DrawOpenFolderIconButton(string id, string tooltip)
    {
        bool clicked = DrawIconBtnBase(id, true, null, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Open folder silhouette
        Vector2 p0 = new(c.X - 6.0f, c.Y - 4.8f);
        Vector2 p1 = new(c.X + 6.0f, c.Y + 4.8f);
        dl.AddLine(new Vector2(p0.X, p0.Y), new Vector2(c.X - 1.2f, p0.Y), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 1.2f, p0.Y), new Vector2(c.X + 0.5f, p0.Y + 2.0f), col, 1.4f);
        dl.AddLine(new Vector2(c.X + 0.5f, p0.Y + 2.0f), new Vector2(p1.X - 0.8f, p0.Y + 2.0f), col, 1.4f);
        dl.AddLine(new Vector2(p0.X, p0.Y), new Vector2(p0.X, p1.Y), col, 1.4f);
        // Tilted front flap
        dl.AddLine(new Vector2(p0.X, p1.Y), new Vector2(p0.X + 2.0f, c.Y - 0.4f), col, 1.4f);
        dl.AddLine(new Vector2(p0.X + 2.0f, c.Y - 0.4f), new Vector2(p1.X + 0.8f, c.Y - 0.4f), col, 1.4f);
        dl.AddLine(new Vector2(p1.X + 0.8f, c.Y - 0.4f), new Vector2(p1.X - 1.2f, p1.Y), col, 1.4f);
        dl.AddLine(new Vector2(p0.X, p1.Y), new Vector2(p1.X - 1.2f, p1.Y), col, 1.4f);
        return clicked;
    }

    public static bool DrawCopyCodeIconButton(string id, string tooltip)
    {
        bool clicked = DrawIconBtnBase(id, true, null, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Back sheet (L-shape top-left)
        dl.AddLine(new Vector2(c.X - 5.4f, c.Y - 5.4f), new Vector2(c.X + 1.8f, c.Y - 5.4f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 5.4f, c.Y - 5.4f), new Vector2(c.X - 5.4f, c.Y + 2.0f), col, 1.4f);
        dl.AddLine(new Vector2(c.X + 1.8f, c.Y - 5.4f), new Vector2(c.X + 1.8f, c.Y - 2.6f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 5.4f, c.Y + 2.0f), new Vector2(c.X - 2.6f, c.Y + 2.0f), col, 1.4f);
        // Front sheet
        dl.AddRect(new Vector2(c.X - 2.2f, c.Y - 2.2f), new Vector2(c.X + 5.4f, c.Y + 5.6f), col, 1.4f, ImDrawFlags.None, 1.4f);
        return clicked;
    }

    public static bool DrawPasteCodeIconButton(string id, string tooltip)
    {
        bool clicked = DrawIconBtnBase(id, true, null, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Clipboard board + top clip + down arrow
        dl.AddRect(new Vector2(c.X - 5.0f, c.Y - 4.0f), new Vector2(c.X + 5.0f, c.Y + 5.8f), col, 1.4f, ImDrawFlags.None, 1.4f);
        dl.AddRectFilled(new Vector2(c.X - 2.4f, c.Y - 5.8f), new Vector2(c.X + 2.4f, c.Y - 3.0f), col, 1.0f);
        // Down arrow inside
        dl.AddLine(new Vector2(c.X, c.Y - 0.8f), new Vector2(c.X, c.Y + 3.4f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - 2.2f, c.Y + 1.2f), new Vector2(c.X, c.Y + 3.4f), col, 1.4f);
        dl.AddLine(new Vector2(c.X + 2.2f, c.Y + 1.2f), new Vector2(c.X, c.Y + 3.4f), col, 1.4f);
        return clicked;
    }

    public static bool DrawUpdateActiveIconButton(string id, string tooltip)
    {
        var amber = new Vector4(0.98f, 0.78f, 0.34f, 1f);
        bool clicked = DrawIconBtnBase(id, true, amber, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Floppy frame + up-arrow (overwrite / update)
        float hw = 5.4f, hh = 5.6f;
        dl.AddLine(new Vector2(c.X - hw, c.Y - hh), new Vector2(c.X + hw - 2.4f, c.Y - hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw - 2.4f, c.Y - hh), new Vector2(c.X + hw, c.Y - hh + 2.4f), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw, c.Y - hh + 2.4f), new Vector2(c.X + hw, c.Y + hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X + hw, c.Y + hh), new Vector2(c.X - hw, c.Y + hh), col, 1.45f);
        dl.AddLine(new Vector2(c.X - hw, c.Y + hh), new Vector2(c.X - hw, c.Y - hh), col, 1.45f);
        // Up arrow inside
        dl.AddLine(new Vector2(c.X, c.Y + 3.2f), new Vector2(c.X, c.Y - 2.2f), col, 1.5f);
        dl.AddLine(new Vector2(c.X - 2.4f, c.Y + 0.2f), new Vector2(c.X, c.Y - 2.2f), col, 1.5f);
        dl.AddLine(new Vector2(c.X + 2.4f, c.Y + 0.2f), new Vector2(c.X, c.Y - 2.2f), col, 1.5f);
        return clicked;
    }

    public static bool DrawRefreshIconButton(string id, string tooltip)
    {
        bool clicked = DrawIconBtnBase(id, true, null, tooltip, out var c, out uint col);
        var dl = ImGui.GetWindowDrawList();
        // Open 285-degree circular arc + crisp arrowhead
        const float r = 5.0f;
        const int segs = 14;
        float startA = -MathF.PI * 0.28f;
        float endA   =  MathF.PI * 1.32f;
        Vector2 prev = c + new Vector2(MathF.Cos(startA), MathF.Sin(startA)) * r;
        for (int i = 1; i <= segs; i++)
        {
            float a = startA + (endA - startA) * (i / (float)segs);
            Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            dl.AddLine(prev, pt, col, 1.5f);
            prev = pt;
        }
        // Arrowhead at top-right tip
        Vector2 tip = c + new Vector2(MathF.Cos(startA), MathF.Sin(startA)) * r;
        dl.AddLine(tip, tip + new Vector2(0.4f, -3.4f), col, 1.5f);
        dl.AddLine(tip, tip + new Vector2(-3.2f, -0.3f), col, 1.5f);
        return clicked;
    }

    /// <summary>
    /// Renders a clickable collapsible group header styled identically to the preset dropdown brand headers:
    /// soft tinted glass strip + 3px left accent bar + chevron + uppercase label + count + accent hairline.
    /// Right-click opens Folder Color customization (and Delete Empty Group when empty).
    /// Returns true when the group is expanded.
    /// </summary>
    public static bool DrawCollapsibleGroupHeader(
        string idSuffix,
        string baseDir,
        string groupName,
        int count,
        HashSet<string> collapsedGroups,
        StudioConfig? config,
        Action? saveConfig,
        Action onChanged,
        Action<string> setStatus)
    {
        bool isUngrouped = string.IsNullOrEmpty(groupName);
        string title = isUngrouped ? "UNGROUPED" : groupName.ToUpperInvariant();
        string collapseKey = isUngrouped ? "__ungrouped__" : groupName;
        bool isOpen = !collapsedGroups.Contains(collapseKey);

        Vector4 accent = ResolveGroupAccent(config, idSuffix, groupName);

        ImGui.Dummy(new Vector2(0f, 3f));
        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        float rowH = 22f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = new(p0.X + availW, p0.Y + rowH);

        ImGui.InvisibleButton($"##grpHdr_{idSuffix}_{collapseKey}", new Vector2(availW, rowH));
        bool hovered = ImGui.IsItemHovered();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            if (isOpen) collapsedGroups.Add(collapseKey);
            else collapsedGroups.Remove(collapseKey);
            isOpen = !isOpen;
        }

        if (hovered && !isUngrouped)
            ImGui.SetTooltip("Click to collapse/expand.\nRight-click to change folder color or manage group.");

        var dl = ImGui.GetWindowDrawList();
        float bgAlpha = hovered ? 0.19f : 0.12f;
        uint bgCol   = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, bgAlpha));
        uint barCol  = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.94f));
        uint txtCol  = ImGui.ColorConvertFloat4ToU32(new Vector4(
            MathF.Min(1f, accent.X * 0.95f + 0.08f),
            MathF.Min(1f, accent.Y * 0.95f + 0.08f),
            MathF.Min(1f, accent.Z * 0.95f + 0.08f),
            1f));
        uint lineCol = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f));

        dl.AddRectFilled(p0, p1, bgCol, 4f);
        dl.AddRectFilled(p0, new Vector2(p0.X + 3f, p1.Y), barCol, 2f);

        // Small collapse chevron triangle
        float cx = p0.X + 11f;
        float cy = p0.Y + rowH * 0.5f;
        if (isOpen)
        {
            dl.AddTriangleFilled(
                new Vector2(cx - 3.5f, cy - 2f),
                new Vector2(cx + 3.5f, cy - 2f),
                new Vector2(cx, cy + 3f),
                txtCol);
        }
        else
        {
            dl.AddTriangleFilled(
                new Vector2(cx - 2f, cy - 3.5f),
                new Vector2(cx + 3f, cy),
                new Vector2(cx - 2f, cy + 3.5f),
                txtCol);
        }

        string label = $"{title}  ({count})";
        Vector2 textSize = ImGui.CalcTextSize(label);
        float textX = p0.X + 20f;
        float textY = p0.Y + (rowH - textSize.Y) * 0.5f;
        dl.AddText(new Vector2(textX, textY), txtCol, label);

        float lineStart = textX + textSize.X + 8f;
        float lineEnd   = p1.X - 8f;
        if (lineEnd > lineStart + 6f)
        {
            float ly = p0.Y + rowH * 0.5f;
            dl.AddLine(new Vector2(lineStart, ly), new Vector2(lineEnd, ly), lineCol, 1f);
        }

        // Right-click menu for real folders: color swatches, custom picker, reset, delete empty
        if (!isUngrouped && ImGui.BeginPopupContextItem($"grpCtx_{idSuffix}_{groupName}"))
        {
            ImGui.TextDisabled($"Folder: {groupName}");
            ImGui.Separator();
            ImGui.TextUnformatted("Folder Color:");

            for (int i = 0; i < UserPresetStore.ColorSwatches.Length; i++)
            {
                var sw = UserPresetStore.ColorSwatches[i];
                if (i > 0 && i != 4) ImGui.SameLine(0, 4);
                var sw4 = new Vector4(sw.Color, 1f);
                if (ImGui.ColorButton($"##sw_{idSuffix}_{groupName}_{i}", sw4, ImGuiColorEditFlags.NoTooltip, new Vector2(20, 20)))
                {
                    SetGroupColor(config, saveConfig, idSuffix, groupName, sw.Color);
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(sw.Name);
            }

            Vector3 customRgb = new(accent.X, accent.Y, accent.Z);
            ImGui.SetNextItemWidth(155f);
            if (ImGui.ColorEdit3($"##custCol_{idSuffix}_{groupName}", ref customRgb, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
            {
                SetGroupColor(config, saveConfig, idSuffix, groupName, customRgb);
            }
            ImGui.SameLine(0, 6);
            ImGui.TextDisabled("Custom");
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton($"Reset##rstCol_{idSuffix}_{groupName}"))
            {
                SetGroupColor(config, saveConfig, idSuffix, groupName, null);
            }

            if (count == 0)
            {
                ImGui.Separator();
                if (ImGui.MenuItem("Delete Empty Group"))
                {
                    if (UserPresetStore.TryDeleteEmptyGroup(baseDir, groupName, out string err))
                    {
                        SetGroupColor(config, saveConfig, idSuffix, groupName, null);
                        onChanged();
                        setStatus($"Deleted empty group: {groupName}");
                    }
                    else
                    {
                        setStatus(err);
                    }
                }
            }

            ImGui.EndPopup();
        }

        return isOpen;
    }

    /// <summary>
    /// Draws a "Move to Group" submenu inside a preset's right-click context menu.
    /// </summary>
    public static void DrawMoveToGroupMenu(
        string idSuffix,
        string baseDir,
        UserPresetEntry entry,
        IReadOnlyList<string> groups,
        ref string inlineNewGroup,
        StudioConfig? config,
        Action<string> onMoved,
        Action<string> setStatus)
    {
        if (!ImGui.BeginMenu($"Move to Group##mv_{idSuffix}_{entry.RelativeKey}"))
            return;

        bool alreadyRoot = string.IsNullOrEmpty(entry.Group);
        if (ImGui.MenuItem("Ungrouped", string.Empty, alreadyRoot, !alreadyRoot))
        {
            if (UserPresetStore.TryMoveToGroup(baseDir, entry.FullPath, null, out string newPath, out string err))
            {
                onMoved(newPath);
                setStatus($"Moved '{entry.Name}' to Ungrouped");
            }
            else
            {
                setStatus(err);
            }
        }

        if (groups.Count > 0)
            ImGui.Separator();

        foreach (string g in groups)
        {
            bool isSame = string.Equals(entry.Group, g, StringComparison.OrdinalIgnoreCase);
            Vector4 col = ResolveGroupAccent(config, idSuffix, g);
            ImGui.PushStyleColor(ImGuiCol.Text, col);
            bool clicked = ImGui.MenuItem(g, string.Empty, isSame, !isSame);
            ImGui.PopStyleColor();

            if (clicked)
            {
                if (UserPresetStore.TryMoveToGroup(baseDir, entry.FullPath, g, out string newPath, out string err))
                {
                    onMoved(newPath);
                    setStatus($"Moved '{entry.Name}' to '{g}'");
                }
                else
                {
                    setStatus(err);
                }
            }
        }

        ImGui.Separator();
        ImGui.SetNextItemWidth(140f);
        bool enterMove = ImGui.InputTextWithHint(
            $"##mvNewGrp_{idSuffix}", "New group...", ref inlineNewGroup, 48,
            ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine(0, 4);
        bool canMoveNew = !string.IsNullOrWhiteSpace(inlineNewGroup);
        ImGui.BeginDisabled(!canMoveNew);
        if (ImGui.SmallButton($"Move##mvNewBtn_{idSuffix}") || (enterMove && canMoveNew))
        {
            if (UserPresetStore.TryMoveToGroup(baseDir, entry.FullPath, inlineNewGroup, out string newPath, out string err))
            {
                string destName = SafeShellHelper.SanitizePresetName(inlineNewGroup, inlineNewGroup);
                inlineNewGroup = string.Empty;
                onMoved(newPath);
                setStatus($"Moved '{entry.Name}' to '{destName}'");
                ImGui.CloseCurrentPopup();
            }
            else
            {
                setStatus(err);
            }
        }
        ImGui.EndDisabled();

        ImGui.EndMenu();
    }

    /// <summary>
    /// Draws a compact "N selected [Clear]" strip when multi-selection is active.
    /// </summary>
    public static void DrawSelectionStatusBar(string idSuffix, PresetSelectionState selection)
    {
        if (selection.Count <= 1) return;

        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AccentSettings);
        ImGui.TextUnformatted($"{selection.Count} presets selected — Right-click to Move to Group or Delete");
        ImGui.PopStyleColor();
        ImGui.SameLine(0, 8);
        if (ImGui.SmallButton($"Clear##clrSel_{idSuffix}"))
            selection.Clear();
    }

    /// <summary>
    /// Draws a batch "Move N Selected to Group" submenu inside a preset's right-click context menu.
    /// </summary>
    public static void DrawBatchMoveToGroupMenu(
        string idSuffix,
        string baseDir,
        IReadOnlyList<UserPresetEntry> selectedEntries,
        IReadOnlyList<string> groups,
        ref string inlineNewGroup,
        StudioConfig? config,
        Action<IReadOnlyList<(UserPresetEntry OldEntry, string NewFullPath)>> onBatchMoved,
        Action<string> setStatus)
    {
        if (selectedEntries.Count == 0) return;

        if (!ImGui.BeginMenu($"Move {selectedEntries.Count} Selected to Group##bmv_{idSuffix}"))
            return;

        void ExecuteBatchMove(string? targetGroup)
        {
            var moved = new List<(UserPresetEntry OldEntry, string NewFullPath)>();
            int skipped = 0;
            string lastErr = string.Empty;

            foreach (var item in selectedEntries)
            {
                if (UserPresetStore.TryMoveToGroup(baseDir, item.FullPath, targetGroup, out string newPath, out string err))
                {
                    if (!string.Equals(Path.GetFullPath(item.FullPath), Path.GetFullPath(newPath), StringComparison.OrdinalIgnoreCase))
                        moved.Add((item, newPath));
                }
                else
                {
                    skipped++;
                    lastErr = err;
                }
            }

            string destLabel = string.IsNullOrWhiteSpace(targetGroup)
                ? "Ungrouped"
                : SafeShellHelper.SanitizePresetName(targetGroup, targetGroup);

            if (moved.Count > 0)
                onBatchMoved(moved);

            if (moved.Count > 0 && skipped == 0)
                setStatus($"Moved {moved.Count} preset(s) to '{destLabel}'");
            else if (moved.Count > 0 && skipped > 0)
                setStatus($"Moved {moved.Count} preset(s) to '{destLabel}' ({skipped} skipped: name conflict)");
            else if (skipped > 0)
                setStatus(string.IsNullOrEmpty(lastErr) ? $"Skipped {skipped} preset(s)." : lastErr);
            else
                setStatus($"Selected preset(s) are already in '{destLabel}'.");
        }

        bool allAlreadyRoot = selectedEntries.All(e => string.IsNullOrEmpty(e.Group));
        if (ImGui.MenuItem("Ungrouped", string.Empty, allAlreadyRoot, !allAlreadyRoot))
            ExecuteBatchMove(null);

        if (groups.Count > 0)
            ImGui.Separator();

        foreach (string g in groups)
        {
            bool allInGroup = selectedEntries.All(e => string.Equals(e.Group, g, StringComparison.OrdinalIgnoreCase));
            Vector4 col = ResolveGroupAccent(config, idSuffix, g);
            ImGui.PushStyleColor(ImGuiCol.Text, col);
            bool clicked = ImGui.MenuItem(g, string.Empty, allInGroup, !allInGroup);
            ImGui.PopStyleColor();

            if (clicked)
                ExecuteBatchMove(g);
        }

        ImGui.Separator();
        ImGui.SetNextItemWidth(140f);
        bool enterMove = ImGui.InputTextWithHint(
            $"##bmvNewGrp_{idSuffix}", "New group...", ref inlineNewGroup, 48,
            ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine(0, 4);
        bool canMoveNew = !string.IsNullOrWhiteSpace(inlineNewGroup);
        ImGui.BeginDisabled(!canMoveNew);
        if (ImGui.SmallButton($"Move##bmvNewBtn_{idSuffix}") || (enterMove && canMoveNew))
        {
            string target = inlineNewGroup;
            inlineNewGroup = string.Empty;
            ExecuteBatchMove(target);
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();

        ImGui.EndMenu();
    }
}
