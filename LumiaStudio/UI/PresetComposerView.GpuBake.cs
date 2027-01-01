using System.Numerics;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

namespace LumiaStudio.UI;

public sealed partial class PresetComposerView
{
    private const string GpuBakeModalId = "GPU Live-Bake to Lumia Look##pc_gpubake_modal";

    private enum GpuBakePhase
    {
        Idle = 0,
        WaitingPauseSettle = 1,
        WaitingGpuReadback = 2,
        WaitingRestoreSettle = 3,
    }

    private readonly record struct PausedTechRecord(string Name, string EffectFile, int Index);

    private bool _openGpuBakeModal = false;
    private int _gpuBakeModalOpenedFrame = -1;
    private string _gpuBakePresetName = string.Empty;
    private bool _gpuBakeMapSpatial = true;
    private bool _gpuBakeMapDof = false;
    private bool _gpuBakeSwitchToLumia = true;

    private GpuBakePhase _gpuBakePhase = GpuBakePhase.Idle;
    private readonly List<PausedTechRecord> _gpuBakePausedTechs = [];
    private uint _gpuBakePauseSnapVer = 0u;
    private int _gpuBakeWaitFrames = 0;
    private long _gpuBakePhaseStartMs = 0;
    private uint _gpuBakeActiveSeq = 0u;
    private string _gpuBakeSourcePath = string.Empty;
    private string _gpuBakeSourceFileName = string.Empty;
    private string _gpuBakeTargetName = string.Empty;
    private int _gpuBakeColorCount = 0;
    private ColorGradingSnapshot? _gpuBakePendingSwitchSnap = null;
    private bool _gpuBakePendingEnableDof = false;
    private string _gpuBakeSavedDisplay = string.Empty;

    private bool IsGpuBakeBusy => _gpuBakePhase != GpuBakePhase.Idle;

    private void OpenGpuBakeConfirmationModal(string activePresetPath)
    {
        string baseName = !string.IsNullOrWhiteSpace(activePresetPath)
            ? Path.GetFileNameWithoutExtension(activePresetPath)
            : "Composer_Look";
        _gpuBakePresetName = baseName;
        _openGpuBakeModal = true;
    }

    private void RestoreGpuBakePausedTechniques(ReShadeComposerIpc composerIpc)
    {
        for (int i = 0; i < _gpuBakePausedTechs.Count; i++)
        {
            var rec = _gpuBakePausedTechs[i];
            composerIpc.RequestSetTechniqueState(rec.Name, rec.Index, true, rec.EffectFile);
        }
        _gpuBakePausedTechs.Clear();
    }

    private void TickGpuBakeStateMachine(
        ReShadeComposerIpc composerIpc,
        ColorLutLiveBakeIpc? lutBakeIpc,
        ColorState colorState,
        string colorPresetDir,
        Action<bool> setCompanionMode,
        Action<int> switchWorkspace,
        Action? onRefreshColorPresets)
    {
        if (_gpuBakePhase == GpuBakePhase.Idle)
            return;

        long now = Environment.TickCount64;

        if (_gpuBakePhase == GpuBakePhase.WaitingPauseSettle)
        {
            _gpuBakeWaitFrames++;
            bool snapSettled = _gpuBakePausedTechs.Count == 0
                            || composerIpc.SnapshotVersion != _gpuBakePauseSnapVer
                            || (now - _gpuBakePhaseStartMs) >= 350;

            // Strict Frame N -> N+1 sync: wait at least 3 frames + Composer snapshot update
            // so spatial/depth/adaptive/UI/Lumia shaders are 100% paused before GPU tile capture.
            if (_gpuBakeWaitFrames < 3 || !snapSettled)
                return;

            if (lutBakeIpc == null || !lutBakeIpc.IsReady)
            {
                RestoreGpuBakePausedTechniques(composerIpc);
                _gpuBakePhase = GpuBakePhase.Idle;
                SetToast("GPU Live-Bake IPC is not ready.");
                return;
            }

            if (!lutBakeIpc.RequestGpuBake(out _gpuBakeActiveSeq, out string err))
            {
                RestoreGpuBakePausedTechniques(composerIpc);
                _gpuBakePhase = GpuBakePhase.Idle;
                SetToast(string.IsNullOrWhiteSpace(err) ? "Failed to start GPU Live-Bake." : err);
                return;
            }

            _gpuBakePhase = GpuBakePhase.WaitingGpuReadback;
            _gpuBakePhaseStartMs = now;
            return;
        }

        if (_gpuBakePhase == GpuBakePhase.WaitingGpuReadback)
        {
            if (lutBakeIpc != null && lutBakeIpc.TryPollCompletion(_gpuBakeActiveSeq, out var completion) && completion != null)
            {
                // Always restore paused Composer techniques immediately first!
                RestoreGpuBakePausedTechniques(composerIpc);

                if (!completion.Success || string.IsNullOrWhiteSpace(completion.PngBase64))
                {
                    _gpuBakePhase = GpuBakePhase.Idle;
                    SetToast(string.IsNullOrWhiteSpace(completion.StatusText)
                        ? "GPU Live-Bake failed."
                        : completion.StatusText);
                    return;
                }

                // Build native Lumia ColorGradingSnapshot: exact GPU 3D LUT + optional spatial mapping
                ColorGradingSnapshot snap;
                bool suggestDof = false;
                if (_gpuBakeMapSpatial && !string.IsNullOrWhiteSpace(_gpuBakeSourcePath) && File.Exists(_gpuBakeSourcePath))
                {
                    var spatialOpts = new ColorLabImportOptions
                    {
                        ImportColorAndTone = false,
                        BakeBaseLut        = false,
                        ImportEffects      = true,
                        ImportOpticsDof    = _gpuBakeMapDof,
                        Strength           = 1.0f,
                    };
                    var spatialRes = ColorLabImporter.TranslateFile(_gpuBakeSourcePath, spatialOpts);
                    snap = spatialRes.Success ? spatialRes.Snapshot.DeepClone() : new ColorGradingSnapshot();
                    suggestDof = _gpuBakeMapDof && spatialRes.SuggestEnableDof;
                }
                else
                {
                    snap = new ColorGradingSnapshot();
                }

                if (!_gpuBakeMapDof)
                    snap.Optics = colorState.Current.Optics.Clone();

                snap.BaseLutPngBase64    = completion.PngBase64;
                snap.BaseLutStrength     = 1.0f;
                snap.ConvertedFromPreset = _gpuBakeSourceFileName;
                snap.ConvertedNote       = $"GPU-baked 32³ 3D LUT from \"{_gpuBakeSourceFileName}\" via Lumia Composer ({_gpuBakeColorCount} color fx).";

                if (TrySaveGpuBakedPreset(colorPresetDir, _gpuBakeTargetName, snap, out string savedDisplay, out string saveErr))
                {
                    onRefreshColorPresets?.Invoke();
                    _gpuBakeSavedDisplay = savedDisplay;

                    if (_gpuBakeSwitchToLumia)
                    {
                        // Wait 2 frames for restored ReShade techniques to settle before switching preset to Lumia Master!
                        _gpuBakePendingSwitchSnap = snap;
                        _gpuBakePendingEnableDof  = suggestDof;
                        _gpuBakeWaitFrames        = 0;
                        _gpuBakePhaseStartMs      = now;
                        _gpuBakePhase             = GpuBakePhase.WaitingRestoreSettle;
                        SetToast($"GPU-baked {savedDisplay} — restoring stack & switching to Lumia...");
                    }
                    else
                    {
                        _gpuBakePhase = GpuBakePhase.Idle;
                        SetToast($"GPU-baked & saved Lumia Preset: {savedDisplay}");
                    }
                }
                else
                {
                    _gpuBakePhase = GpuBakePhase.Idle;
                    SetToast($"GPU bake captured, but save failed: {saveErr}");
                }
                return;
            }

            if ((now - _gpuBakePhaseStartMs) >= 3000)
            {
                RestoreGpuBakePausedTechniques(composerIpc);
                _gpuBakePhase = GpuBakePhase.Idle;
                SetToast("GPU Live-Bake timed out — update LumiaStudioBridge.addon64 & restart FFXIV.");
            }
            return;
        }

        if (_gpuBakePhase == GpuBakePhase.WaitingRestoreSettle)
        {
            _gpuBakeWaitFrames++;
            if (_gpuBakeWaitFrames < 3 && (now - _gpuBakePhaseStartMs) < 120)
                return;

            var snap = _gpuBakePendingSwitchSnap;
            bool enableDof = _gpuBakePendingEnableDof;
            string savedDisplay = _gpuBakeSavedDisplay;

            _gpuBakePendingSwitchSnap = null;
            _gpuBakePendingEnableDof  = false;
            _gpuBakePhase             = GpuBakePhase.Idle;

            if (snap != null)
            {
                colorState.LoadSnapshot(snap);
                colorState.GradingEnabled = true;
                if (enableDof)
                    colorState.DoFEnabled = true;
                setCompanionMode(false);
                switchWorkspace(2);
                SetToast($"GPU-baked & applied {savedDisplay} in Lumia Studio!");
            }
        }
    }

    private static bool TrySaveGpuBakedPreset(
        string colorPresetDir,
        string requestedName,
        ColorGradingSnapshot snap,
        out string displayPath,
        out string error)
    {
        displayPath = string.Empty;
        error = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(colorPresetDir))
            {
                error = "Color presets folder is not configured.";
                return false;
            }

            if (!UserPresetStore.TryResolveSavePath(
                    colorPresetDir, "ColorLab", requestedName, "Composer_GPU_Look",
                    out string fullPath, out string safeGroup, out string safeName))
            {
                error = "Invalid preset name.";
                return false;
            }

            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(fullPath, JsonConvert.SerializeObject(snap, ColorGradingSnapshot.JsonSettings));
            displayPath = string.IsNullOrEmpty(safeGroup) ? $"{safeName}.json" : $"{safeGroup}/{safeName}.json";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ========================================================================
    //  OPTION A: OBSIDIAN GLASS GPU LIVE-BAKE CONFIRMATION MODAL
    // ========================================================================
    private void DrawGpuBakeModal(
        ReShadeComposerIpc composerIpc,
        ColorLutLiveBakeIpc? lutBakeIpc,
        string activePresetPath)
    {
        if (_openGpuBakeModal)
        {
            _openGpuBakeModal = false;
            _gpuBakeModalOpenedFrame = ImGui.GetFrameCount();
            ImGui.OpenPopup(GpuBakeModalId);
        }

        ImGui.SetNextWindowSize(new Vector2(396f, 0f), ImGuiCond.Always);
        bool modalOpen = true;
        if (!ImGui.BeginPopupModal(GpuBakeModalId, ref modalOpen,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar))
            return;

        Vector2 wPos = ImGui.GetWindowPos();
        Vector2 wSize = ImGui.GetWindowSize();
        Vector2 mouse = ImGui.GetMousePos();
        bool mouseInside = mouse.X >= wPos.X && mouse.X <= wPos.X + wSize.X
                        && mouse.Y >= wPos.Y && mouse.Y <= wPos.Y + wSize.Y;
        if (ImGui.GetFrameCount() > _gpuBakeModalOpenedFrame
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && !mouseInside)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        Vector4 acc = StudioTheme.AccentColor;
        Vector4 accTxt = StudioTheme.AdaptText(acc);

        // Top 2.5px gradient accent hairline
        dl.AddRectFilledMultiColor(
            wPos,
            wPos + new Vector2(wSize.X, 2.5f),
            ImGui.ColorConvertFloat4ToU32(acc),
            ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber),
            ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber),
            ImGui.ColorConvertFloat4ToU32(acc));

        ImGui.Spacing();
        ImGui.TextColored(accTxt, "GPU Live-Bake to Lumia Look");
        ImGui.SameLine();
        float expW = ImGui.CalcTextSize("EXPERIMENTAL").X + 12f;
        float expX = ImGui.GetWindowContentRegionMax().X - expW;
        if (expX > ImGui.GetCursorPosX()) ImGui.SetCursorPosX(expX);
        DrawCapsuleBadge(dl, "EXPERIMENTAL", StudioTheme.StatusAmber, expW);

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 372f);
        ImGui.TextDisabled("Captures the exact 1-frame GPU color output of your active ReShade stack (centered 256×128 tile) into a native 32³ Lumia 3D LUT — zero external shaders needed afterwards.");
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Classify active techniques into GPU-Baked Color vs Auto-Paused Spatial/Depth/UI
        var techs = composerIpc.Techniques;
        var colorNames = new List<string>();
        var pausedList = new List<PausedTechRecord>();
        for (int i = 0; i < techs.Count; i++)
        {
            var t = techs[i];
            if (!t.Enabled) continue;
            if (ColorLabLiveBakeClassifier.ShouldAutoPauseForGpuBake(t.Name, t.EffectFile))
                pausedList.Add(new PausedTechRecord(t.Name, t.EffectFile, t.Index));
            else
                colorNames.Add(t.Name);
        }

        string srcFile = !string.IsNullOrWhiteSpace(activePresetPath)
            ? Path.GetFileName(activePresetPath)
            : "Active_Stack.ini";

        ImGui.TextDisabled($"Source Preset: {srcFile}");
        ImGui.Spacing();

        ImGui.TextColored(StudioTheme.StatusGreen, $"Color Shaders → GPU Baked ({colorNames.Count}):");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 372f);
        ImGui.TextColored(colorNames.Count > 0 ? StudioTheme.UiTextPrimary : StudioTheme.StatusAmber,
            colorNames.Count > 0 ? string.Join(" · ", colorNames) : "None active — enable at least one color shader in Live Stack.");
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        ImGui.TextDisabled($"Auto-Paused for 1 Frame ({pausedList.Count} — restored automatically):");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 372f);
        ImGui.TextColored(StudioTheme.UiTextMuted,
            pausedList.Count > 0 ? string.Join(" · ", pausedList.Select(p => p.Name)) : "None");
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        ImGui.TextDisabled("Output Lumia Preset Name (ColorLab group):");
        float jsonW = ImGui.CalcTextSize(".json").X + 6f;
        ImGui.SetNextItemWidth(MathF.Max(180f, ImGui.GetContentRegionAvail().X - jsonW));
        ImGui.InputTextWithHint("##pc_gb_name", "Enter Lumia preset name...", ref _gpuBakePresetName, 96);
        ImGui.SameLine(0, 4f);
        ImGui.TextDisabled(".json");

        ImGui.Spacing();
        ImGui.Checkbox("Map Bloom / Pro-Mist / Grain / AA from .ini##pc_gb_sp", ref _gpuBakeMapSpatial);
        ImGui.Checkbox("Also map Lens DoF from .ini##pc_gb_dof", ref _gpuBakeMapDof);
        ImGui.Checkbox("Switch to All-in-One Lumia Studio & Apply##pc_gb_sw", ref _gpuBakeSwitchToLumia);

        bool fxOn = composerIpc.EffectsEnabled;
        bool ipcReady = lutBakeIpc != null && lutBakeIpc.IsReady;
        string safeOut = SafeShellHelper.SanitizePresetName(_gpuBakePresetName, string.Empty);

        if (!fxOn)
            ImGui.TextColored(StudioTheme.StatusAmber, "Enable FX ON in the top strip before GPU baking.");
        else if (!ipcReady)
            ImGui.TextColored(StudioTheme.StatusRed, "GPU Live-Bake IPC not initialized.");
        else if (string.IsNullOrWhiteSpace(safeOut))
            ImGui.TextColored(StudioTheme.StatusAmber, "Enter a valid output preset name.");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        float availW = MathF.Max(240f, ImGui.GetContentRegionAvail().X);
        const float gap = 8f;
        float cancelW = 90f;
        float primaryW = MathF.Max(160f, availW - cancelW - gap);

        if (DrawGlassPillButton("##pc_gb_cancel", "Cancel", new Vector2(cancelW, 26f), VectorIconKind.None,
            StudioTheme.AccentSettings, active: false, enabled: true, "Close without baking."))
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, gap);
        bool canBake = fxOn && ipcReady && colorNames.Count > 0 && !string.IsNullOrWhiteSpace(safeOut) && !IsGpuBakeBusy;
        string actionLabel = _gpuBakeSwitchToLumia ? "Bake & Switch to Lumia" : "Bake & Save Preset";
        if (DrawGlassPillButton("##pc_gb_run", actionLabel, new Vector2(primaryW, 26f), VectorIconKind.Flask,
            acc, active: true, enabled: canBake,
            "1. Temporarily pauses spatial/depth/adaptive/UI shaders for 1 frame.\n2. Captures exact 32³ GPU 3D LUT from viewport center.\n3. Restores all Composer shaders and saves native ColorLab preset."))
        {
            _gpuBakePausedTechs.Clear();
            _gpuBakePausedTechs.AddRange(pausedList);
            for (int i = 0; i < pausedList.Count; i++)
            {
                var rec = pausedList[i];
                composerIpc.RequestSetTechniqueState(rec.Name, rec.Index, false, rec.EffectFile);
            }

            _gpuBakePauseSnapVer   = composerIpc.SnapshotVersion;
            _gpuBakeWaitFrames     = 0;
            _gpuBakePhaseStartMs   = Environment.TickCount64;
            _gpuBakeSourcePath     = activePresetPath;
            _gpuBakeSourceFileName = srcFile;
            _gpuBakeTargetName     = safeOut;
            _gpuBakeColorCount     = colorNames.Count;
            _gpuBakePhase          = GpuBakePhase.WaitingPauseSettle;
            SetToast($"Pausing {pausedList.Count} spatial fx & capturing exact GPU 3D LUT...");
            ImGui.CloseCurrentPopup();
        }

        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }
}
