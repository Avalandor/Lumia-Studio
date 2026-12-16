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

        // --- 1. Color Grade Looks (Dreamy / Natural / Gothic) ---
        ImGui.TextUnformatted($"Color Grade Looks ({StarterLooks.ColorGradeCount} — Dreamy / Natural / Gothic):");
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
        ImGui.TextUnformatted("Save Current Color & Optics Look:");
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##presetName", "Enter preset name...", ref _newPresetName, 64);

        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Preset"))
        {
            SavePreset(_newPresetName);
            _newPresetName = string.Empty;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_presetDir, createIfMissing: true, out string err))
                _statusToast = $"Could not open folder: {err}";
        }

        if (ImGui.SmallButton("Copy Look Code##cp_col"))
        {
            try
            {
                string code = FullScenePresetDto.ExportColorLookCode(_state.Current.DeepClone());
                ImGui.SetClipboardText(code);
                _statusToast = "Copied shareable Color Look code to clipboard!";
            }
            catch (Exception ex) { _statusToast = $"Copy failed: {ex.Message}"; }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copies a compact LUMIACG1:... code you can paste in Discord to share this Color & Optics Look.");
        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton("Paste Look Code##ps_col"))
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

        ImGui.Spacing();
        ImGui.TextUnformatted($"Saved Color Presets ({_presetFiles.Length}):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) RefreshPresetList();

        if (ImGui.BeginChild("UserPresetsChild", new Vector2(0, 240), true))
        {
            foreach (string file in _presetFiles)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (ImGui.Selectable($"{name}##p_{name}", false, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        LoadPreset(file);
                }
                if (ImGui.BeginPopupContextItem($"ctx_{name}"))
                {
                    if (ImGui.MenuItem("Load Preset")) LoadPreset(file);
                    if (ImGui.MenuItem("Delete Preset"))
                    {
                        try { File.Delete(file); RefreshPresetList(); _statusToast = $"Deleted preset: {name}"; }
                        catch (Exception ex) { _statusToast = ex.Message; }
                    }
                    ImGui.EndPopup();
                }
            }
        }
        ImGui.EndChild();
        ImGui.TextDisabled("Double-click to load, or right-click to Load / Delete.");

        if (!string.IsNullOrEmpty(_statusToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_statusToast);
            ImGui.PopStyleColor();
        }
    }

    private void SavePreset(string rawName)
    {
        try
        {
            Directory.CreateDirectory(_presetDir);
            string safe = SafeShellHelper.SanitizePresetName(rawName, "Lumia_Preset");
            if (!SafeShellHelper.TryResolveContainedPath(_presetDir, $"{safe}.json", out string path))
            {
                _statusToast = "Invalid preset name.";
                return;
            }
            File.WriteAllText(path, JsonConvert.SerializeObject(_state.Current, ColorGradingSnapshot.JsonSettings));
            RefreshPresetList();
            _statusToast = $"Saved preset: {safe}.json";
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
        try
        {
            _presetFiles = Directory.Exists(_presetDir)
                ? Directory.GetFiles(_presetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
                : [];
        }
        catch { _presetFiles = []; }
    }
}
