using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class LightingView
{
    // ========================================================================
    //  TAB 5 — LIGHTING, SSGI & GODRAYS PRESETS
    // ========================================================================
    private void DrawPresetsTab()
    {
        ImGui.TextUnformatted("Saved Lighting + SSGI Presets (Character-Relative):");

        float availW = ImGui.GetContentRegionAvail().X;
        float btnSz = MathF.Max(PresetGroupUi.IconBtnSize, ImGui.GetFrameHeight());
        const float gap = 4f;
        float grpW = Math.Clamp(availW * 0.24f, 96f, 128f);

        // Row 1: [Group ▼] [Folder+] [Enter lighting preset name...] [Save] [Open Folder]
        PresetGroupUi.DrawGroupSelectorInline(
            "light", _presetDir, _presetStore.Groups,
            ref _selectedPresetGroup, ref _newPresetGroup,
            _config, _saveConfig, RefreshPresetList, s => _presetStatus = s, grpW);

        ImGui.SameLine(0, gap);
        float nameW = MathF.Max(110f, availW - grpW - btnSz * 3f - gap * 4f);
        ImGui.SetNextItemWidth(nameW);
        bool enterSave = ImGui.InputTextWithHint("##lightPresetName", "Enter lighting preset name...", ref _newPresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine(0, gap);
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        if (PresetGroupUi.DrawSaveIconButton("##saveLtBtn", canSave, "Save Lighting + SSGI Preset\nSaves current lights & SSGI into the selected group.")
            || (enterSave && canSave))
        {
            if (UserPresetStore.TryResolveSavePath(_presetDir, _selectedPresetGroup, _newPresetName, "Lumia_Light",
                    out string path, out string safeGroup, out string safeName) &&
                _cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                if (_studio.SavePresetToFile(path, cPos, cFwd, _ssgi.Settings))
                {
                    _newPresetName = string.Empty;
                    RefreshPresetList();
                    _presetStatus = string.IsNullOrEmpty(safeGroup)
                        ? $"Saved: {safeName}.json"
                        : $"Saved: {safeGroup}/{safeName}.json";
                }
                else
                {
                    _presetStatus = $"Save failed: {safeName}.json";
                }
            }
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawOpenFolderIconButton("##openLtDir", "Open Lighting Presets Folder in Windows Explorer"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_presetDir, createIfMissing: true, out string err))
                _presetStatus = $"Could not open folder: {err}";
        }

        // Row 2: [Filter...] [X] (N) [Refresh] — exact pixel-flush right edge with Row 1
        float countTxtW = ImGui.CalcTextSize($"({_presetStore.Entries.Count})").X;
        float clearTotalW = string.IsNullOrEmpty(_presetSearch)
            ? 0f
            : (3f + ImGui.CalcTextSize("X").X + ImGui.GetStyle().FramePadding.X * 2f);
        float searchW = MathF.Max(100f, availW - clearTotalW - 6f - countTxtW - 6f - btnSz);
        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##lightPresetSearch", "Filter lighting presets or groups...", ref _presetSearch, 48);
        if (!string.IsNullOrEmpty(_presetSearch))
        {
            ImGui.SameLine(0, 3);
            if (ImGui.SmallButton("X##clr_lp_search")) _presetSearch = string.Empty;
        }

        ImGui.SameLine(0, 6);
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled($"({_presetStore.Entries.Count})");

        ImGui.SameLine(0, 6);
        if (PresetGroupUi.DrawRefreshIconButton("##ref_lp", "Refresh Saved Lighting Presets & Groups"))
            RefreshPresetList();

        PresetGroupUi.DrawSelectionStatusBar("light", _presetSelection);

        if (ImGui.BeginChild("LightPresetsChild", new Vector2(0, 260), true))
        {
            string filter = _presetSearch.Trim();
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

            void DrawLightPresetRow(UserPresetEntry entry, bool indented)
            {
                bool isSelected = _presetSelection.Contains(entry.RelativeKey);
                string prefix = indented ? "    " : string.Empty;
                if (ImGui.Selectable($"{prefix}{entry.Name}##lp_{entry.RelativeKey}", isSelected, ImGuiSelectableFlags.AllowDoubleClick))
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

                if (ImGui.BeginPopupContextItem($"lctx_{entry.RelativeKey}"))
                {
                    bool isBatch = _presetSelection.Count > 1 && _presetSelection.Contains(entry.RelativeKey);
                    if (isBatch)
                    {
                        var batch = _presetSelection.GetSelectedEntries(_presetStore.Entries);
                        ImGui.TextDisabled($"{batch.Count} presets selected");
                        ImGui.Separator();

                        PresetGroupUi.DrawBatchMoveToGroupMenu(
                            "light", _presetDir, batch, _presetStore.Groups,
                            ref _movePresetNewGroup, _config,
                            _ =>
                            {
                                _presetSelection.Clear();
                                RefreshPresetList();
                            },
                            s => _presetStatus = s);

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
                            _presetStatus = $"Deleted {deleted} preset(s).";
                        }
                    }
                    else
                    {
                        if (ImGui.MenuItem("Load Preset")) LoadPreset(entry.FullPath);
                        if (_profileWindow != null && ImGui.MenuItem("View Preset Profile"))
                            _profileWindow.OpenLighting(entry, LoadPreset);
                        PresetGroupUi.DrawMoveToGroupMenu(
                            "light", _presetDir, entry, _presetStore.Groups,
                            ref _movePresetNewGroup, _config,
                            _ =>
                            {
                                _presetSelection.Clear();
                                RefreshPresetList();
                            },
                            s => _presetStatus = s);
                        ImGui.Separator();
                        if (ImGui.MenuItem("Delete Preset"))
                        {
                            try { File.Delete(entry.FullPath); _presetSelection.Clear(); RefreshPresetList(); _presetStatus = $"Deleted: {entry.Name}"; }
                            catch (Exception ex) { _presetStatus = ex.Message; }
                        }
                    }
                    ImGui.EndPopup();
                }
            }

            if (_presetStore.Entries.Count == 0 && _presetStore.Groups.Count == 0)
            {
                ImGui.TextDisabled("No lighting presets saved yet.");
            }
            else if (_presetStore.Groups.Count == 0)
            {
                int shown = 0;
                foreach (var entry in _presetStore.Entries)
                {
                    if (!Matches(entry)) continue;
                    shown++;
                    DrawLightPresetRow(entry, indented: false);
                }
                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No lighting presets match '{filter}'.");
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
                        "light", _presetDir, grp, items.Count, _collapsedPresetGroups,
                        _config, _saveConfig, RefreshPresetList, s => _presetStatus = s);
                    if (open)
                    {
                        foreach (var entry in items)
                        {
                            shown++;
                            DrawLightPresetRow(entry, indented: true);
                        }
                    }
                }

                var ungrouped = _presetStore.Entries
                    .Where(e => string.IsNullOrEmpty(e.Group) && Matches(e))
                    .ToList();
                if (ungrouped.Count > 0)
                {
                    bool open = PresetGroupUi.DrawCollapsibleGroupHeader(
                        "light", _presetDir, string.Empty, ungrouped.Count, _collapsedPresetGroups,
                        _config, _saveConfig, RefreshPresetList, s => _presetStatus = s);
                    if (open)
                    {
                        foreach (var entry in ungrouped)
                        {
                            shown++;
                            DrawLightPresetRow(entry, indented: true);
                        }
                    }
                }

                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No lighting presets match '{filter}'.");
            }
        }
        ImGui.EndChild();
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextWrapped("Double-click to load · Ctrl/Shift+Click to multi-select · Right-click to Move / Delete or color a folder.");
        ImGui.PopStyleColor();

        if (!string.IsNullOrEmpty(_presetStatus))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.45f, 0.85f, 1f, 1f)));
            ImGui.TextWrapped(_presetStatus);
            ImGui.PopStyleColor();
        }
    }

    public void SnapBuiltInPreset(int presetIndex, bool pushUndo = true)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var chestPos, out var forward))
        {
            if (pushUndo) PushUndo();
            _studio.ApplyBuiltInPreset(chestPos, forward, presetIndex);
        }
    }

    private void AlignExistingRigToLiveCamera()
    {
        if (_studio.Lights.Count == 0 || !_cam.TryGetCameraFocusTransform(_targetManager, _objectTable, out var newChest, out var newFwd))
            return;

        PushUndo();

        Vector3 oldAnchor = _studio.SubjectAnchorWorld;
        Vector3 oldFwd = _studio.Lights[0].WorldPos - oldAnchor;
        oldFwd.Y = 0f;
        if (oldFwd.LengthSquared() < 1e-4f) oldFwd = Vector3.UnitZ;
        oldFwd = Vector3.Normalize(oldFwd);

        Vector3 targetFwd = newFwd;
        targetFwd.Y = 0f;
        if (targetFwd.LengthSquared() < 1e-4f) targetFwd = Vector3.UnitZ;
        targetFwd = Vector3.Normalize(targetFwd);

        float oldAng = MathF.Atan2(oldFwd.X, oldFwd.Z);
        float newAng = MathF.Atan2(targetFwd.X, targetFwd.Z);
        Quaternion rotY = Quaternion.CreateFromAxisAngle(Vector3.UnitY, newAng - oldAng);

        foreach (var l in _studio.Lights)
        {
            l.WorldPos    = newChest + Vector3.Transform(l.WorldPos - oldAnchor, rotY);
            l.WorldTarget = newChest + Vector3.Transform(l.WorldTarget - oldAnchor, rotY);
            l.WorldMid    = newChest + Vector3.Transform(l.WorldMid - oldAnchor, rotY);
        }
        _studio.SubjectAnchorWorld = newChest;
    }

    private void LoadPreset(string file)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
        {
            PushUndo();
            if (_studio.LoadPresetFromFile(file, cPos, cFwd, _ssgi))
                _presetStatus = $"Loaded: {Path.GetFileNameWithoutExtension(file)}";
            else
                _presetStatus = $"Invalid preset: {Path.GetFileName(file)}";
        }
    }

    public void RefreshPresetList()
    {
        _presetStore = UserPresetStore.Scan(_presetDir);
        _presetSelection.Prune(_presetStore.Entries.Select(e => e.RelativeKey));
    }
}
