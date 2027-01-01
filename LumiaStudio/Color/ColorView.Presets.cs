using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using LumiaStudio.Optics;
using LumiaStudio.UI;
using Newtonsoft.Json;

namespace LumiaStudio;

public sealed partial class ColorView
{
    // ========================================================================
    //  TAB 6 — STARTER LOOKS & USER COLOR PRESETS
    // ========================================================================
    private void DrawPresetsTab()
    {
        string activeStarter = string.IsNullOrWhiteSpace(_state.ActiveLook.ActiveStarterLook)
            ? "None"
            : _state.ActiveLook.ActiveStarterLook;

        bool activeIsColorGrade = StarterLooks.ColorGradeBrandOrder.Any(
            b => activeStarter.StartsWith($"[{b}]", StringComparison.OrdinalIgnoreCase));
        bool activeIsCameraLook = StarterLooks.CameraBrandOrder.Any(
            b => activeStarter.StartsWith($"[{b}]", StringComparison.OrdinalIgnoreCase));

        // --- 1. Color Grade Looks (Dreamy / Natural / Gothic / Seasons) ---
        ImGui.TextUnformatted($"Color Grade Looks ({StarterLooks.ColorGradeCount} — Dreamy / Natural / Gothic / Seasons):");
        string gradePreview = activeIsColorGrade ? activeStarter : "Select a Color Grade Look...";
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##colorGradeLookDropdown", gradePreview, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##cg_search", "Search color grade look... (Right-click to Favorite)", ref _gradeSearch, 48);
            string q = _gradeSearch.Trim();
            bool hasFilter = q.Length > 0;

            bool isNone = string.Equals(activeStarter, "None", StringComparison.OrdinalIgnoreCase);
            if (!hasFilter)
            {
                if (ImGui.Selectable("  None (Reset to Neutral)##cg_none", isNone))
                {
                    _state.ResetAll();
                    _statusToast = "Applied look: None (Neutral)";
                }
                if (isNone) ImGui.SetItemDefaultFocus();
            }

            bool MatchesRecipe(StarterLookRecipe r)
                => !hasFilter
                   || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || r.Brand.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (!string.IsNullOrWhiteSpace(r.Description) && r.Description.Contains(q, StringComparison.OrdinalIgnoreCase));

            void ApplyGradeRecipe(StarterLookRecipe recipe, string display)
            {
                var snap = recipe.BuildSnapshot(_cameraCatalog, _keepCameraOnColorGrade ? _state.Current : null);
                snap.Optics = _state.Current.Optics.Clone();
                _state.LoadSnapshot(snap);
                _state.GradingEnabled = true;
                _statusToast = _keepCameraOnColorGrade
                    ? $"Applied color grade (kept Camera ISP): {display}"
                    : $"Applied color grade look: {display}";
            }

            var favGrades = StarterLooks.All
                .Where(r => StarterLooks.ColorGradeBrandOrder.Any(b => string.Equals(b, r.Brand, StringComparison.OrdinalIgnoreCase))
                         && IsStarterFavorite($"[{r.Brand}] {r.Name}")
                         && MatchesRecipe(r))
                .ToList();
            if (favGrades.Count > 0)
            {
                DrawDropdownBrandHeader("★ FAVORITES", new Vector4(1.00f, 0.84f, 0.28f, 1f), favGrades.Count);
                foreach (var recipe in favGrades)
                {
                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    if (ImGui.Selectable($"  ★ {display}##cg_fav_{recipe.Brand}_{recipe.Name}", isSel))
                        ApplyGradeRecipe(recipe, display);
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleStarterFavorite(display);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{display}\n{recipe.Description}\n(Right-click to remove Favorite)");
                }
            }

            int totalShown = favGrades.Count;
            foreach (string brand in StarterLooks.ColorGradeBrandOrder)
            {
                var items = StarterLooks.All
                    .Where(r => string.Equals(r.Brand, brand, StringComparison.OrdinalIgnoreCase) && MatchesRecipe(r))
                    .ToList();
                if (items.Count == 0) continue;
                totalShown += items.Count;

                Vector4 hdrCol = brand switch
                {
                    "Dreamy"  => new Vector4(0.98f, 0.72f, 0.92f, 1f),
                    "Natural" => new Vector4(0.45f, 0.92f, 0.65f, 1f),
                    "Gothic"  => new Vector4(0.76f, 0.56f, 1.00f, 1f),
                    "Spring"  => new Vector4(1.00f, 0.72f, 0.82f, 1f),
                    "Summer"  => new Vector4(0.32f, 0.88f, 0.96f, 1f),
                    "Autumn"  => new Vector4(0.98f, 0.62f, 0.30f, 1f),
                    "Winter"  => new Vector4(0.70f, 0.88f, 1.00f, 1f),
                    _         => new Vector4(1.00f, 0.85f, 0.25f, 1f),
                };
                DrawDropdownBrandHeader(brand.ToUpperInvariant(), hdrCol, items.Count);

                foreach (var recipe in items)
                {
                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    bool isFav = IsStarterFavorite(display);
                    string prefix = isFav ? "  ★ " : "    ";
                    if (ImGui.Selectable($"{prefix}{recipe.Name}##cg_{recipe.Brand}_{recipe.Name}", isSel))
                        ApplyGradeRecipe(recipe, display);
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleStarterFavorite(display);
                    if (ImGui.IsItemHovered())
                    {
                        string favHint = isFav ? "(Right-click to unfavorite)" : "(Right-click to pin Favorite ★)";
                        string desc = string.IsNullOrWhiteSpace(recipe.Description) ? favHint : $"{recipe.Description}\n{favHint}";
                        ImGui.SetTooltip($"{display}\n{desc}");
                    }
                }
            }

            if (totalShown == 0 && hasFilter)
                ImGui.TextDisabled("  No color grade looks match your search.");

            ImGui.EndCombo();
        }

        ImGui.Checkbox("Keep Current Camera ISP when applying Color Grade Looks", ref _keepCameraOnColorGrade);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("OFF (default): Loads the look's complete curated tone & base camera feel.\nON: Layers only the color grade (Primary, Wheels, HSL, Curves, Tonemap) on top of your currently selected Camera ISP.");

        ImGui.Spacing();

        // --- 2. Camera-Based Looks (33 Signature Camera & Film Stock Recipes) ---
        ImGui.TextUnformatted($"Camera-Based Looks ({StarterLooks.CameraLookCount} Signature Camera Recipes):");
        string camPreview = activeIsCameraLook ? activeStarter : "Select a Camera-Based Look...";
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##cameraLookDropdown", camPreview, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##cl_search", "Search camera recipe or brand... (Right-click to Favorite)", ref _camLookSearch, 48);
            string q = _camLookSearch.Trim();
            bool hasFilter = q.Length > 0;

            bool isNone = string.Equals(activeStarter, "None", StringComparison.OrdinalIgnoreCase);
            if (!hasFilter)
            {
                if (ImGui.Selectable("  None (Reset to Neutral)##cam_none", isNone))
                {
                    _state.ResetAll();
                    _statusToast = "Applied look: None (Neutral)";
                }
                if (isNone) ImGui.SetItemDefaultFocus();
            }

            bool MatchesCamRecipe(StarterLookRecipe r)
                => !hasFilter
                   || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || r.Brand.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (!string.IsNullOrWhiteSpace(r.Description) && r.Description.Contains(q, StringComparison.OrdinalIgnoreCase));

            void ApplyCamRecipe(StarterLookRecipe recipe, string display)
            {
                var snap = recipe.BuildSnapshot(_cameraCatalog);
                snap.Optics = _state.Current.Optics.Clone();
                OpticsPresetCatalog.ApplyLensToExisting(snap.Optics, recipe.CameraId);
                _state.LoadSnapshot(snap);
                _state.GradingEnabled = true;
                _statusToast = $"Applied camera look: {display}";
            }

            var favCamLooks = StarterLooks.All
                .Where(r => StarterLooks.CameraBrandOrder.Any(b => string.Equals(b, r.Brand, StringComparison.OrdinalIgnoreCase))
                         && IsStarterFavorite($"[{r.Brand}] {r.Name}")
                         && MatchesCamRecipe(r))
                .ToList();
            if (favCamLooks.Count > 0)
            {
                DrawDropdownBrandHeader("★ FAVORITES", new Vector4(1.00f, 0.84f, 0.28f, 1f), favCamLooks.Count);
                foreach (var recipe in favCamLooks)
                {
                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    if (ImGui.Selectable($"  ★ {display}##cam_fav_{recipe.Brand}_{recipe.Name}", isSel))
                        ApplyCamRecipe(recipe, display);
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleStarterFavorite(display);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{display}\n{recipe.Description}\n(Right-click to remove Favorite)");
                }
            }

            int totalShown = favCamLooks.Count;
            foreach (string brand in StarterLooks.CameraBrandOrder)
            {
                var items = StarterLooks.All
                    .Where(r => string.Equals(r.Brand, brand, StringComparison.OrdinalIgnoreCase) && MatchesCamRecipe(r))
                    .ToList();
                if (items.Count == 0) continue;
                totalShown += items.Count;

                DrawDropdownBrandHeader(brand.ToUpperInvariant(), GetCameraBrandAccent(brand), items.Count);

                foreach (var recipe in items)
                {
                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    bool isFav = IsStarterFavorite(display);
                    string prefix = isFav ? "  ★ " : "    ";
                    if (ImGui.Selectable($"{prefix}{recipe.Name}##cam_{recipe.Brand}_{recipe.Name}", isSel))
                        ApplyCamRecipe(recipe, display);
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleStarterFavorite(display);
                    if (ImGui.IsItemHovered())
                    {
                        string favHint = isFav ? "(Right-click to unfavorite)" : "(Right-click to pin Favorite ★)";
                        string desc = string.IsNullOrWhiteSpace(recipe.Description) ? favHint : $"{recipe.Description}\n{favHint}";
                        ImGui.SetTooltip($"{display}\n{desc}");
                    }
                }
            }

            if (totalShown == 0 && hasFilter)
                ImGui.TextDisabled("  No camera looks match your search.");

            ImGui.EndCombo();
        }

        ImGui.Separator();
        ImGui.TextUnformatted("Saved Color & Optics Presets:");

        float availW = ImGui.GetContentRegionAvail().X;
        float btnSz = MathF.Max(PresetGroupUi.IconBtnSize, ImGui.GetFrameHeight());
        const float gap = 4f;
        float grpW = Math.Clamp(availW * 0.24f, 96f, 128f);

        // Row 1: [Group ▼] [Folder+] [Enter preset name...] [Save] [Open Folder]
        PresetGroupUi.DrawGroupSelectorInline(
            "color", _presetDir, _presetStore.Groups,
            ref _selectedPresetGroup, ref _newPresetGroup,
            _config, _saveConfig, RefreshPresetList, s => _statusToast = s, grpW);

        ImGui.SameLine(0, gap);
        float nameW = MathF.Max(110f, availW - grpW - btnSz * 3f - gap * 4f);
        ImGui.SetNextItemWidth(nameW);
        bool enterSave = ImGui.InputTextWithHint("##presetName", "Enter preset name...", ref _newPresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine(0, gap);
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        if (PresetGroupUi.DrawSaveIconButton("##saveColBtn", canSave, "Save Color & Optics Preset\nSaves current color & optics look into the selected group.")
            || (enterSave && canSave))
        {
            SavePreset(_newPresetName, _selectedPresetGroup);
            _newPresetName = string.Empty;
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawOpenFolderIconButton("##openColDir", "Open Color Presets Folder in Windows Explorer"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_presetDir, createIfMissing: true, out string err))
                _statusToast = $"Could not open folder: {err}";
        }

        // Row 2: [Filter...] [X] (N) [Copy Look Code] [Paste Look Code] [Refresh] — exact pixel-flush right edge with Row 1
        float countTxtW = ImGui.CalcTextSize($"({_presetStore.Entries.Count})").X;
        float clearTotalW = string.IsNullOrEmpty(_userPresetSearch)
            ? 0f
            : (3f + ImGui.CalcTextSize("X").X + ImGui.GetStyle().FramePadding.X * 2f);
        float rightBtnsW = 3f * btnSz + 2f * gap;
        float searchW = MathF.Max(100f, availW - clearTotalW - 6f - countTxtW - 6f - rightBtnsW);
        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##colUserSearch", "Filter color presets or groups...", ref _userPresetSearch, 48);
        if (!string.IsNullOrEmpty(_userPresetSearch))
        {
            ImGui.SameLine(0, 3);
            if (ImGui.SmallButton("X##clr_col_search")) _userPresetSearch = string.Empty;
        }

        ImGui.SameLine(0, 6);
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled($"({_presetStore.Entries.Count})");

        ImGui.SameLine(0, 6);
        if (PresetGroupUi.DrawCopyCodeIconButton("##cp_col", "Copy Color Look Code (LUMIACG1:...)\nCopies this Color & Optics Look to clipboard for Discord sharing."))
        {
            try
            {
                var exportSnap = _state.Current.DeepClone();
                bool hadBaseLut = !string.IsNullOrWhiteSpace(exportSnap.BaseLutPngBase64);
                if (hadBaseLut)
                    exportSnap.BaseLutPngBase64 = string.Empty;
                string code = FullScenePresetDto.ExportColorLookCode(exportSnap);
                ImGui.SetClipboardText(code);
                _statusToast = hadBaseLut
                    ? "Copied Color Look code (note: embedded Base 3D LUT omitted to fit Discord — share the .json file to include the 3D LUT)."
                    : "Copied shareable Color Look code to clipboard!";
            }
            catch (Exception ex) { _statusToast = $"Copy failed: {ex.Message}"; }
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawPasteCodeIconButton("##ps_col", "Paste Color Look Code (LUMIACG1:...)\nImports a Color & Optics Look from your clipboard."))
        {
            try
            {
                string clip = ImGui.GetClipboardText() ?? string.Empty;
                if (FullScenePresetDto.TryImportColorLookCode(clip, out var snap) && snap != null)
                {
                    _state.LoadSnapshot(snap);
                    _state.GradingEnabled = true;
                    _statusToast = "Imported Color & Optics Look from clipboard!";
                }
                else
                {
                    _statusToast = "Clipboard does not contain a valid LUMIACG1:... code.";
                }
            }
            catch (Exception ex) { _statusToast = $"Paste failed: {ex.Message}"; }
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawRefreshIconButton("##ref_col", "Refresh Saved Color Presets & Groups"))
            RefreshPresetList();

        PresetGroupUi.DrawSelectionStatusBar("color", _presetSelection);

        if (ImGui.BeginChild("UserPresetsChild", new Vector2(0, 240), true))
        {
            string filter = _userPresetSearch.Trim();
            bool hasFilter = filter.Length > 0;
            bool Matches(UserPresetEntry e) => !hasFilter
                || e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || e.Group.Contains(filter, StringComparison.OrdinalIgnoreCase);

            var visibleKeys = new List<string>();
            if (_presetStore.Groups.Count == 0)
            {
                foreach (var e in _presetStore.Entries)
                    if (Matches(e)) visibleKeys.Add(e.RelativeKey);
            }
            else
            {
                foreach (string grp in _presetStore.Groups)
                {
                    if (_collapsedPresetGroups.Contains(grp)) continue;
                    foreach (var e in _presetStore.Entries)
                        if (string.Equals(e.Group, grp, StringComparison.OrdinalIgnoreCase) && Matches(e))
                            visibleKeys.Add(e.RelativeKey);
                }
                if (!_collapsedPresetGroups.Contains("__ungrouped__"))
                {
                    foreach (var e in _presetStore.Entries)
                        if (string.IsNullOrEmpty(e.Group) && Matches(e))
                            visibleKeys.Add(e.RelativeKey);
                }
            }

            void DrawColorPresetRow(UserPresetEntry entry, bool indented)
            {
                bool isSelected = _presetSelection.Contains(entry.RelativeKey);
                string prefix = indented ? "    " : string.Empty;
                if (ImGui.Selectable($"{prefix}{entry.Name}##p_{entry.RelativeKey}", isSelected, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        LoadPreset(entry.FullPath);
                    }
                    else
                    {
                        var io = ImGui.GetIO();
                        _presetSelection.HandleClick(visibleKeys, entry.RelativeKey, io.KeyCtrl, io.KeyShift);
                    }
                }

                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _presetSelection.EnsureContextSelection(entry.RelativeKey);

                if (ImGui.BeginPopupContextItem($"ctx_{entry.RelativeKey}"))
                {
                    bool isBatch = _presetSelection.Count > 1 && _presetSelection.Contains(entry.RelativeKey);
                    if (isBatch)
                    {
                        var batch = _presetSelection.GetSelectedEntries(_presetStore.Entries);
                        ImGui.TextDisabled($"{batch.Count} presets selected");
                        ImGui.Separator();

                        PresetGroupUi.DrawBatchMoveToGroupMenu(
                            "color", _presetDir, batch, _presetStore.Groups,
                            ref _movePresetNewGroup, _config,
                            _ =>
                            {
                                _presetSelection.Clear();
                                RefreshPresetList();
                            },
                            s => _statusToast = s);

                        ImGui.Separator();
                        if (ImGui.MenuItem($"Delete {batch.Count} Selected Presets"))
                        {
                            int deleted = 0;
                            foreach (var item in batch)
                            {
                                try { File.Delete(item.FullPath); deleted++; }
                                catch { }
                            }
                            _presetSelection.Clear();
                            RefreshPresetList();
                            _statusToast = $"Deleted {deleted} preset(s).";
                        }
                    }
                    else
                    {
                        if (ImGui.MenuItem("Load Preset")) LoadPreset(entry.FullPath);
                        if (_profileWindow != null && ImGui.MenuItem("View Preset Profile"))
                            _profileWindow.OpenColor(entry, LoadPreset);
                        PresetGroupUi.DrawMoveToGroupMenu(
                            "color", _presetDir, entry, _presetStore.Groups,
                            ref _movePresetNewGroup, _config,
                            _ =>
                            {
                                _presetSelection.Clear();
                                RefreshPresetList();
                            },
                            s => _statusToast = s);
                        ImGui.Separator();
                        if (ImGui.MenuItem("Delete Preset"))
                        {
                            try { File.Delete(entry.FullPath); _presetSelection.Clear(); RefreshPresetList(); _statusToast = $"Deleted preset: {entry.Name}"; }
                            catch (Exception ex) { _statusToast = ex.Message; }
                        }
                    }
                    ImGui.EndPopup();
                }
            }

            if (_presetStore.Entries.Count == 0 && _presetStore.Groups.Count == 0)
            {
                ImGui.TextDisabled("No color presets saved yet.");
            }
            else if (_presetStore.Groups.Count == 0)
            {
                int shown = 0;
                foreach (var entry in _presetStore.Entries)
                {
                    if (!Matches(entry)) continue;
                    shown++;
                    DrawColorPresetRow(entry, indented: false);
                }
                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No color presets match '{filter}'.");
            }
            else
            {
                int shown = 0;
                foreach (string grp in _presetStore.Groups)
                {
                    var items = _presetStore.Entries
                        .Where(e => string.Equals(e.Group, grp, StringComparison.OrdinalIgnoreCase) && Matches(e))
                        .ToList();
                    if (hasFilter && items.Count == 0) continue;

                    bool open = PresetGroupUi.DrawCollapsibleGroupHeader(
                        "color", _presetDir, grp, items.Count, _collapsedPresetGroups,
                        _config, _saveConfig, RefreshPresetList, s => _statusToast = s);
                    if (open)
                    {
                        foreach (var entry in items)
                        {
                            shown++;
                            DrawColorPresetRow(entry, indented: true);
                        }
                    }
                }

                var ungrouped = _presetStore.Entries
                    .Where(e => string.IsNullOrEmpty(e.Group) && Matches(e))
                    .ToList();
                if (ungrouped.Count > 0)
                {
                    bool open = PresetGroupUi.DrawCollapsibleGroupHeader(
                        "color", _presetDir, string.Empty, ungrouped.Count, _collapsedPresetGroups,
                        _config, _saveConfig, RefreshPresetList, s => _statusToast = s);
                    if (open)
                    {
                        foreach (var entry in ungrouped)
                        {
                            shown++;
                            DrawColorPresetRow(entry, indented: true);
                        }
                    }
                }

                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No color presets match '{filter}'.");
            }
        }
        ImGui.EndChild();
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextWrapped("Double-click to load · Ctrl/Shift+Click to multi-select · Right-click to Move / Delete or color a folder.");
        ImGui.PopStyleColor();

        if (!string.IsNullOrEmpty(_statusToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.45f, 0.85f, 1f, 1f)));
            ImGui.TextWrapped(_statusToast);
            ImGui.PopStyleColor();
        }
    }

    private void SavePreset(string rawName, string? groupName = null)
    {
        try
        {
            if (!UserPresetStore.TryResolveSavePath(_presetDir, groupName, rawName, "Lumia_Preset",
                out string path, out string safeGroup, out string safeName))
            {
                _statusToast = "Invalid preset or group name.";
                return;
            }
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonConvert.SerializeObject(_state.Current, ColorGradingSnapshot.JsonSettings));
            RefreshPresetList();
            _statusToast = string.IsNullOrEmpty(safeGroup)
                ? $"Saved preset: {safeName}.json"
                : $"Saved preset: {safeGroup}/{safeName}.json";
        }
        catch (Exception ex) { _statusToast = $"Save error: {ex.Message}"; }
    }

    private void LoadPreset(string path)
    {
        try
        {
            if (!SafeShellHelper.TryReadBoundedText(path, SafeShellHelper.MaxPresetJsonBytes, out string json))
            {
                _statusToast = "Preset file is missing or exceeds 2 MB limit.";
                return;
            }
            var snap = JsonConvert.DeserializeObject<ColorGradingSnapshot>(json, ColorGradingSnapshot.JsonSettings);
            if (snap != null)
            {
                _state.LoadSnapshot(snap);
                _statusToast = $"Loaded preset: {Path.GetFileNameWithoutExtension(path)}";
            }
        }
        catch (Exception ex) { _statusToast = $"Load error: {ex.Message}"; }
    }

    public void RefreshPresetList()
    {
        _presetStore = UserPresetStore.Scan(_presetDir);
        _presetSelection.Prune(_presetStore.Entries.Select(e => e.RelativeKey));
    }
}
