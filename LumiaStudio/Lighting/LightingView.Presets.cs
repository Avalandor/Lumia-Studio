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
        ImGui.TextUnformatted("Save Lighting + SSGI Preset (Character-Relative):");
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##lightPresetName", "Enter lighting preset name...", ref _newPresetName, 64);

        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Preset"))
        {
            string safe = SafeShellHelper.SanitizePresetName(_newPresetName, "Lumia_Light");
            if (SafeShellHelper.TryResolveContainedPath(_presetDir, safe + ".json", out string path) &&
                _cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                if (_studio.SavePresetToFile(path, cPos, cFwd, _ssgi.Settings))
                {
                    _newPresetName = string.Empty;
                    RefreshPresetList();
                    _presetStatus = $"Saved: {safe}.json";
                }
                else
                {
                    _presetStatus = $"Save failed: {safe}.json";
                }
            }
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_presetDir, createIfMissing: true, out string err))
                _presetStatus = $"Could not open folder: {err}";
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"Saved Lighting Presets ({_presetFiles.Length}):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) RefreshPresetList();

        if (ImGui.BeginChild("LightPresetsChild", new Vector2(0, 260), true))
        {
            foreach (string file in _presetFiles)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (ImGui.Selectable($"{name}##lp_{name}", false, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        LoadPreset(file);
                }
                if (ImGui.BeginPopupContextItem($"lctx_{name}"))
                {
                    if (ImGui.MenuItem("Load Preset")) LoadPreset(file);
                    if (ImGui.MenuItem("Delete Preset"))
                    {
                        try { File.Delete(file); RefreshPresetList(); _presetStatus = $"Deleted: {name}"; }
                        catch (Exception ex) { _presetStatus = ex.Message; }
                    }
                    ImGui.EndPopup();
                }
            }
        }
        ImGui.EndChild();
        ImGui.TextDisabled("Double-click to load, or right-click to Load / Delete.");

        if (!string.IsNullOrEmpty(_presetStatus))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_presetStatus);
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
        try
        {
            _presetFiles = Directory.Exists(_presetDir)
                ? Directory.GetFiles(_presetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
                : [];
        }
        catch { _presetFiles = []; }
    }
}
