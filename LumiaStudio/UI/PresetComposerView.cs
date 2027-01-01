using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Dedicated Dual-Pane ReShade 6 Preset Composer workspace (Studio Command Strip + Option A Obsidian Glass Pill).
/// Features async zero-stutter preset scanning, filter-aware reordering, Opsi A collapsible parameter categories,
/// Opsi A unsaved-edits confirmation modal, full int2..4 / uint / Input controls, and unified Undo/Redo.
/// </summary>
public sealed partial class PresetComposerView : IDisposable
{
    private const string DragDropPayloadType = "LUMIA_COMP_TECH";
    private const string UnsavedModalId      = "Unsaved Composer Changes##pc_unsaved_modal";
    private const string SavePresetModalId   = "Save ReShade Preset##pc_save_modal";

    private readonly PresetComposeOptions _mixOpts = new();
    private bool? _lastSyncedCompanionMode = null;

    private string _techFilter = string.Empty;
    private string _presetFilter = string.Empty;
    private string _paramFilter = string.Empty;
    private bool _activeOnly = false;
    private int _rightSubTab = 0; // 0 = Inspector, 1 = Quick Mix
    private string _selectedTechKey = string.Empty;
    private string _lastRequestedInspectFx = string.Empty;
    private bool _hasUnsavedParamEdits = false;
    private string _statusToast = string.Empty;
    private long _statusToastShownAtMs = 0;
    private long _statusToastUntilMs = 0;

    // Auto re-inspect when a selected OFF technique is toggled ON (SkipLoadingDisabledEffects=1)
    private string _pendingReinspectFx = string.Empty;
    private uint _pendingReinspectSnapVer = 0u;

    // Option A: Unsaved preset-switch confirmation modal state
    private bool _openUnsavedModal = false;
    private int _unsavedModalOpenedFrame = -1;
    private string _pendingSwitchPath = string.Empty;
    private string _pendingSwitchName = string.Empty;

    // Option 3: Centered Glass Save / Save As Preset dialog state
    private bool _openSaveModal = false;
    private int _saveModalOpenedFrame = -1;
    private bool _saveModalAsNew = true;
    private string _saveModalName = string.Empty;
    private string _saveModalCheckedPath = string.Empty;
    private bool _saveModalTargetExists = false;

    // Deferred post-Save-As preset folder rescan (waits for Bridge Present() write instead of racing it)
    private string _pendingSaveAsRescanPath = string.Empty;
    private string _pendingSaveAsRescanBase = string.Empty;
    private uint   _pendingSaveAsRescanSnapVer = 0u;
    private long   _pendingSaveAsRescanDeadlineMs = 0;

    // Cached File.Exists check for Quick Mix tab (500ms TTL / path-change invalidated)
    private string _quickMixCheckedPath = string.Empty;
    private bool   _quickMixPathExists = false;
    private long   _quickMixCheckedAtMs = 0;

    // Cached Inspector category grouping (zero per-frame List/Dictionary/string allocations)
    private string _cachedParamCatFx = string.Empty;
    private uint   _cachedParamCatVer = uint.MaxValue;
    private int    _cachedParamCatCount = -1;
    private string _cachedParamCatFilter = string.Empty;
    private readonly List<int> _cachedParamUncat = [];
    private readonly List<(string Category, string CollapseKey, List<int> Indices)> _cachedParamCats = [];
    private int    _cachedParamTotalShown = 0;

    private void TickPendingSaveAsRescan(ReShadeComposerIpc composerIpc)
    {
        if (string.IsNullOrEmpty(_pendingSaveAsRescanPath))
            return;

        long now = Environment.TickCount64;
        bool switched = string.Equals(composerIpc.CurrentPresetPath, _pendingSaveAsRescanPath, StringComparison.OrdinalIgnoreCase);
        bool snapAdvanced = composerIpc.SnapshotVersion != _pendingSaveAsRescanSnapVer;
        if (switched || snapAdvanced || now >= _pendingSaveAsRescanDeadlineMs)
        {
            string target = _pendingSaveAsRescanPath;
            string baseDir = _pendingSaveAsRescanBase;
            _pendingSaveAsRescanPath = string.Empty;
            _pendingSaveAsRescanBase = string.Empty;
            EnsurePresetListScannedAsync(target, baseDir, force: true);
        }
    }

    // Passive Hotkey Conflict Guard cache (zero per-frame disk I/O; re-checks on preset/file change)
    private string _hkGuardPresetPath = string.Empty;
    private string _hkGuardReShadeBase = string.Empty;
    private long   _hkGuardLastCheckMs = 0;
    private long   _hkGuardPresetWriteTicks = 0;
    private long   _hkGuardIniWriteTicks = 0;
    private List<PresetHotkeyConflict> _hkGuardConflicts = [];

    private void InvalidateHotkeyConflictCache()
    {
        _hkGuardLastCheckMs = 0;
        _hkGuardPresetWriteTicks = 0;
        _hkGuardIniWriteTicks = 0;
    }

    private void RefreshHotkeyConflictsIfNeeded(string activePresetPath, string reshadeBasePath)
    {
        if (string.IsNullOrWhiteSpace(activePresetPath) || PresetComposer.IsMasterPresetPath(activePresetPath))
        {
            if (_hkGuardConflicts.Count > 0)
                _hkGuardConflicts = [];
            _hkGuardPresetPath = activePresetPath ?? string.Empty;
            return;
        }

        long nowMs = Environment.TickCount64;
        bool pathChanged = !string.Equals(activePresetPath, _hkGuardPresetPath, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(reshadeBasePath, _hkGuardReShadeBase, StringComparison.OrdinalIgnoreCase);

        if (!pathChanged && nowMs - _hkGuardLastCheckMs < 1500)
            return;

        _hkGuardLastCheckMs = nowMs;

        long presetTicks = 0;
        try { if (File.Exists(activePresetPath)) presetTicks = File.GetLastWriteTimeUtc(activePresetPath).Ticks; } catch { }

        string? rsIni = PresetHotkeyGuard.ResolveActiveReShadeIniPath(reshadeBasePath);
        long iniTicks = 0;
        try { if (!string.IsNullOrEmpty(rsIni) && File.Exists(rsIni)) iniTicks = File.GetLastWriteTimeUtc(rsIni).Ticks; } catch { }

        if (!pathChanged && presetTicks == _hkGuardPresetWriteTicks && iniTicks == _hkGuardIniWriteTicks)
            return;

        _hkGuardPresetPath = activePresetPath;
        _hkGuardReShadeBase = reshadeBasePath;
        _hkGuardPresetWriteTicks = presetTicks;
        _hkGuardIniWriteTicks = iniTicks;

        if (presetTicks == 0 || iniTicks == 0)
        {
            _hkGuardConflicts = [];
            return;
        }

        var globals = PresetHotkeyGuard.ReadReShadeGlobalHotkeys(reshadeBasePath);
        _hkGuardConflicts = PresetHotkeyGuard.FindHotkeyConflicts(activePresetPath, globals);
    }

    private void DrawHotkeyConflictBanner(
        ReShadeComposerIpc composerIpc,
        string activePresetPath,
        string reshadeBasePath)
    {
        RefreshHotkeyConflictsIfNeeded(activePresetPath, reshadeBasePath);
        if (_hkGuardConflicts.Count == 0)
            return;

        float availW = MathF.Max(260f, ImGui.GetContentRegionAvail().X);
        const float bannerH = 30f;
        const float padX = 10f;
        const float btnW = 148f;
        const float btnH = 22f;
        const float iconSize = 14f;

        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = p0 + new Vector2(availW, bannerH);
        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        bool light = StudioTheme.IsLightTheme;
        Vector4 amber = StudioTheme.StatusAmber;

        // Slim Glass Amber Banner background & crisp border (Opsi 1)
        uint bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(amber.X, amber.Y, amber.Z, light ? 0.12f : 0.13f));
        uint bdCol = ImGui.ColorConvertFloat4ToU32(new Vector4(amber.X, amber.Y, amber.Z, light ? 0.42f : 0.48f));
        uint amberU32 = ImGui.ColorConvertFloat4ToU32(amber);

        dl.AddRectFilled(p0, p1, bgCol, 5f);
        dl.AddRect(p0, p1, bdCol, 5f, ImDrawFlags.None, 1f);

        // Vector warning triangle icon on left
        float ix = p0.X + padX;
        float iy = p0.Y + (bannerH - iconSize) * 0.5f;
        Vector2 tTop = new(ix + iconSize * 0.5f, iy + 1f);
        Vector2 tBL  = new(ix + 1f, iy + iconSize - 1f);
        Vector2 tBR  = new(ix + iconSize - 1f, iy + iconSize - 1f);
        dl.AddTriangle(tTop, tBR, tBL, amberU32, 1.4f);
        dl.AddLine(new Vector2(ix + iconSize * 0.5f, iy + 5f), new Vector2(ix + iconSize * 0.5f, iy + 9.2f), amberU32, 1.4f);
        dl.AddCircleFilled(new Vector2(ix + iconSize * 0.5f, iy + 11.4f), 0.9f, amberU32);

        // Truncated conflict message (full breakdown on hover tooltip)
        float textX = ix + iconSize + 7f;
        float maxTextW = MathF.Max(80f, availW - (textX - p0.X) - btnW - padX * 2f);
        string summary = PresetHotkeyGuard.FormatConflictSummary(_hkGuardConflicts);
        string shownText = StudioTheme.TruncateTextWithEllipsis(summary, maxTextW);
        float textY = p0.Y + (bannerH - ImGui.GetTextLineHeight()) * 0.5f;
        dl.AddText(new Vector2(textX, textY), ImGui.ColorConvertFloat4ToU32(pal.Text), shownText);

        // Invisible hover hit area over text region for full multi-conflict tooltip
        ImGui.SetCursorScreenPos(p0);
        ImGui.InvisibleButton("##pc_hk_warn_tip", new Vector2(MathF.Max(40f, availW - btnW - padX - 4f), bannerH));
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(amber, $"External Preset Hotkey Conflict ({_hkGuardConflicts.Count})");
            ImGui.Separator();
            foreach (var c in _hkGuardConflicts)
                ImGui.BulletText($"{c.HotkeyLabel}: {c.GlobalActionLabel} <-> {c.Technique} [{c.EffectFile}]");
            ImGui.Spacing();
            ImGui.TextDisabled("Lumia Studio never edits external presets silently.\nClick 'Clear Conflicting Keys' to remove only the conflicting Key...= lines.");
            ImGui.EndTooltip();
        }

        // Right-aligned 1-click "Clear Conflicting Keys" glass amber button
        Vector2 btnPos = new(p1.X - padX - btnW, p0.Y + (bannerH - btnH) * 0.5f);
        ImGui.SetCursorScreenPos(btnPos);
        if (DrawGlassPillButton(
            "##pc_clear_hk_conflicts",
            "Clear Conflicting Keys",
            new Vector2(btnW, btnH),
            VectorIconKind.None,
            amber,
            active: true,
            enabled: true,
            "Removes only the conflicting Key<Technique>@<File.fx>= lines from this preset .ini and reloads cleanly if active."))
        {
            var snapshot = new List<PresetHotkeyConflict>(_hkGuardConflicts);
            if (PresetHotkeyGuard.TryClearConflictingHotkeys(activePresetPath, snapshot, out int removed, out string err))
            {
                InvalidateHotkeyConflictCache();
                _hkGuardConflicts = [];

                bool isPresetActiveInReShade = composerIpc.IsConnected
                    && !string.IsNullOrWhiteSpace(composerIpc.CurrentPresetPath)
                    && string.Equals(
                        Path.GetFullPath(composerIpc.CurrentPresetPath),
                        Path.GetFullPath(activePresetPath),
                        StringComparison.OrdinalIgnoreCase);

                if (isPresetActiveInReShade)
                {
                    BeginComposerCompiling(composerIpc);
                    composerIpc.RequestReloadAll();
                    SetToast($"Cleared {removed} conflicting hotkey(s) & reloaded cleanly.");
                }
                else
                {
                    SetToast($"Cleared {removed} conflicting hotkey(s) from {Path.GetFileName(activePresetPath)}.");
                }
            }
            else
            {
                SetToast($"Could not clear hotkeys: {err}");
            }
        }

        // Advance layout cursor cleanly below banner
        ImGui.SetCursorScreenPos(new Vector2(p0.X, p1.Y + 4f));
    }

    // Live ReShade compiling tracker (preset switch / Save As / Reload All / native ReShade reload)
    private bool _composerCompiling = false;
    private bool _everSawTechniques = false;
    private uint _compileStartSnapVer = 0u;
    private long _compileMinEndMs = 0;
    private long _compileTimeoutMs = 0;

    private void BeginComposerCompiling(ReShadeComposerIpc composerIpc)
    {
        long now = Environment.TickCount64;
        _composerCompiling = true;
        _compileStartSnapVer = composerIpc.SnapshotVersion;
        _compileMinEndMs = now + 450;
        _compileTimeoutMs = now + 15000;
    }

    public bool IsCompilingShaders(ReShadeComposerIpc? composerIpc)
    {
        if (composerIpc == null || !composerIpc.IsConnected)
        {
            _composerCompiling = false;
            return false;
        }

        composerIpc.PollSnapshot();
        TickPendingSaveAsRescan(composerIpc);
        int techCount = composerIpc.Techniques.Count;
        if (techCount > 0)
            _everSawTechniques = true;

        // Live detection: while ReShade is compiling shaders (from Mini Bar, Composer, or ReShade overlay),
        // it temporarily clears loaded techniques (techCount == 0) until OnComposerReloadedEffects finishes.
        if (_everSawTechniques && techCount == 0)
            return true;

        if (!_composerCompiling)
            return false;

        long now = Environment.TickCount64;
        if (now >= _compileTimeoutMs)
        {
            _composerCompiling = false;
            return false;
        }

        // Wait past the initial OnComposerPresetChanged frame (min 450ms) and require loaded techniques > 0
        if (now >= _compileMinEndMs && techCount > 0 && composerIpc.SnapshotVersion != _compileStartSnapVer)
        {
            _composerCompiling = false;
            return false;
        }

        return true;
    }

    // Option A: Collapsible category state (keyed by "{effectFile}::{category}")
    private readonly HashSet<string> _collapsedCategories = new(StringComparer.OrdinalIgnoreCase);

    // Cached fallback preset path detection (5-second cooldown when bridge is offline)
    private long _lastFallbackDetectMs = 0;
    private string _lastFallbackBasePath = string.Empty;
    private string _cachedFallbackPresetPath = string.Empty;

    private readonly record struct PresetFileEntry(string FullPath, string FileName, string RelativeDir);

    private sealed class PresetTreeNode
    {
        public string Name { get; init; } = string.Empty;
        public string FullDir { get; init; } = string.Empty;
        public List<PresetTreeNode> Children { get; } = [];
        public List<PresetFileEntry> Files { get; } = [];
        public int TotalFileCount { get; set; }
    }

    private sealed class PresetScanSnapshot
    {
        public static readonly PresetScanSnapshot Empty = new([], []);
        public List<PresetTreeNode> Roots { get; }
        public List<PresetFileEntry> Entries { get; }
        public PresetScanSnapshot(List<PresetTreeNode> roots, List<PresetFileEntry> entries)
        {
            Roots = roots;
            Entries = entries;
        }
    }

    private volatile PresetScanSnapshot _scanSnapshot = PresetScanSnapshot.Empty;
    private CancellationTokenSource? _presetScanCts;
    private int _presetScanInFlight = 0;
    private int _presetScanGeneration = 0;
    private int _presetTreeExpandCmd = 0; // 1 = expand all, -1 = collapse all
    private bool _presetPopupJustOpened = false;
    private string _lastScannedDir = string.Empty;
    private long _lastPresetScanMs = 0;
    private bool _requestedInitialRefresh = false;
    private bool _disposed = false;

    // Cached filtered technique indices for zero-allocation viewport-virtualized scrolling
    private readonly List<int> _filteredTechIndices = [];
    private uint _cachedFilterSnapVersion = uint.MaxValue;
    private bool _cachedFilterActiveOnly = false;
    private string _cachedFilterQuery = string.Empty;
    private int _cachedActiveTechCount = 0;

    private enum ComposerHistoryKind { Order, TechToggle, ParamEdit, ParamBatchReset }

    private readonly record struct ParamValSnap(
        float F0, float F1, float F2, float F3,
        int I0, int I1, int I2, int I3);

    private readonly record struct ParamBatchItem(
        string VarName,
        uint BaseType,
        int Rows,
        ParamValSnap Value);

    private sealed class ComposerHistoryEntry
    {
        public ComposerHistoryKind Kind { get; init; }
        public string Description { get; init; } = string.Empty;

        public string TechName { get; init; } = string.Empty;
        public int TechIndex { get; init; }
        public bool BeforeEnabled { get; init; }
        public bool AfterEnabled { get; init; }

        public string EffectFile { get; init; } = string.Empty;
        public string VarName { get; init; } = string.Empty;
        public uint BaseType { get; init; }
        public int Rows { get; init; } = 1;
        public ParamValSnap Before { get; init; }
        public ParamValSnap After { get; init; }
        public bool IsReset { get; init; }

        public List<ParamBatchItem>? BatchBefore { get; init; }
    }

    private const int MaxComposerHistory = 100;
    private readonly List<ComposerHistoryEntry> _undoStack = [];
    private readonly List<ComposerHistoryEntry> _redoStack = [];
    private string _activeDragKey = string.Empty;
    private ParamValSnap _activeDragBefore;
    private string _activeColorKey = string.Empty;
    private string _activeColorEffect = string.Empty;
    private LiveParamItem? _activeColorParam;
    private ParamValSnap _activeColorBefore;
    private string _lastTrackedPresetPath = string.Empty;

    private void PushHistory(ComposerHistoryEntry entry)
    {
        if (_undoStack.Count >= MaxComposerHistory)
            _undoStack.RemoveAt(0);
        _undoStack.Add(entry);
        _redoStack.Clear();
    }

    private void RecordOrderMutation(string desc = "technique order")
    {
        PushHistory(new ComposerHistoryEntry { Kind = ComposerHistoryKind.Order, Description = desc });
        _hasUnsavedParamEdits = true;
    }

    private void RecordTechToggle(string name, string effectFile, int index, bool beforeEnabled, bool afterEnabled)
    {
        PushHistory(new ComposerHistoryEntry
        {
            Kind = ComposerHistoryKind.TechToggle,
            Description = $"{(afterEnabled ? "Enable" : "Disable")} {name}",
            TechName = name,
            EffectFile = effectFile,
            TechIndex = index,
            BeforeEnabled = beforeEnabled,
            AfterEnabled = afterEnabled,
        });
        _hasUnsavedParamEdits = true;
    }

    private void RecordParamEdit(string effectFile, LiveParamItem p, ParamValSnap before, ParamValSnap after, bool isReset = false)
        => PushHistory(new ComposerHistoryEntry
        {
            Kind = ComposerHistoryKind.ParamEdit,
            Description = isReset ? $"Reset {p.Label}" : $"Edit {p.Label}",
            EffectFile = effectFile,
            VarName = p.VarName,
            BaseType = p.BaseType,
            Rows = p.Rows,
            Before = before,
            After = after,
            IsReset = isReset,
        });

    private void RecordParamBatchReset(string effectFile, IReadOnlyList<LiveParamItem> parms)
    {
        var batch = new List<ParamBatchItem>(parms.Count);
        for (int i = 0; i < parms.Count; i++)
        {
            LiveParamItem p = parms[i];
            batch.Add(new ParamBatchItem(p.VarName, p.BaseType, p.Rows, CaptureParam(p)));
        }
        PushHistory(new ComposerHistoryEntry
        {
            Kind = ComposerHistoryKind.ParamBatchReset,
            Description = $"Reset All ({effectFile})",
            EffectFile = effectFile,
            BatchBefore = batch,
        });
        _hasUnsavedParamEdits = true;
    }

    private static ParamValSnap CaptureParam(LiveParamItem p)
        => new(p.F0, p.F1, p.F2, p.F3, p.I0, p.I1, p.I2, p.I3);

    private void ResetOrderHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _activeDragKey = string.Empty;
        _activeColorKey = string.Empty;
        _activeColorParam = null;
    }

    private void ApplyParamValue(ReShadeComposerIpc composerIpc, string effectFile, string varName, uint baseType, int rows, ParamValSnap val)
    {
        if (baseType == 0u)
            composerIpc.RequestSetUniformBool(effectFile, varName, val.I0 != 0);
        else if (baseType == 1u)
            composerIpc.RequestSetUniformFloat(effectFile, varName, rows, val.F0, val.F1, val.F2, val.F3);
        else
            composerIpc.RequestSetUniformInt(effectFile, varName, rows, val.I0, val.I1, val.I2, val.I3, isUint: baseType == 3u);

        if (string.Equals(composerIpc.InspectedEffectFile, effectFile, StringComparison.OrdinalIgnoreCase))
        {
            var parms = composerIpc.Parameters;
            for (int i = 0; i < parms.Count; i++)
            {
                if (string.Equals(parms[i].VarName, varName, StringComparison.Ordinal))
                {
                    parms[i].F0 = val.F0; parms[i].F1 = val.F1; parms[i].F2 = val.F2; parms[i].F3 = val.F3;
                    parms[i].I0 = val.I0; parms[i].I1 = val.I1; parms[i].I2 = val.I2; parms[i].I3 = val.I3;
                    break;
                }
            }
        }
        _hasUnsavedParamEdits = true;
    }

    private void ExecuteUndo(ReShadeComposerIpc composerIpc)
    {
        if (_undoStack.Count == 0) return;
        var entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        if (_redoStack.Count >= MaxComposerHistory) _redoStack.RemoveAt(0);
        _redoStack.Add(entry);

        switch (entry.Kind)
        {
            case ComposerHistoryKind.Order:
                composerIpc.RequestUndoOrder();
                _hasUnsavedParamEdits = true;
                break;
            case ComposerHistoryKind.TechToggle:
                composerIpc.RequestSetTechniqueState(entry.TechName, entry.TechIndex, entry.BeforeEnabled, entry.EffectFile);
                _hasUnsavedParamEdits = true;
                break;
            case ComposerHistoryKind.ParamEdit:
                ApplyParamValue(composerIpc, entry.EffectFile, entry.VarName, entry.BaseType, entry.Rows, entry.Before);
                break;
            case ComposerHistoryKind.ParamBatchReset:
                if (entry.BatchBefore != null)
                {
                    for (int i = 0; i < entry.BatchBefore.Count; i++)
                    {
                        var item = entry.BatchBefore[i];
                        ApplyParamValue(composerIpc, entry.EffectFile, item.VarName, item.BaseType, item.Rows, item.Value);
                    }
                }
                break;
        }
        SetToast($"Undo: {entry.Description}");
    }

    private void ExecuteRedo(ReShadeComposerIpc composerIpc)
    {
        if (_redoStack.Count == 0) return;
        var entry = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        if (_undoStack.Count >= MaxComposerHistory) _undoStack.RemoveAt(0);
        _undoStack.Add(entry);

        switch (entry.Kind)
        {
            case ComposerHistoryKind.Order:
                composerIpc.RequestRedoOrder();
                _hasUnsavedParamEdits = true;
                break;
            case ComposerHistoryKind.TechToggle:
                composerIpc.RequestSetTechniqueState(entry.TechName, entry.TechIndex, entry.AfterEnabled, entry.EffectFile);
                _hasUnsavedParamEdits = true;
                break;
            case ComposerHistoryKind.ParamEdit:
                if (entry.IsReset)
                {
                    composerIpc.RequestResetUniform(entry.EffectFile, entry.VarName);
                    _hasUnsavedParamEdits = true;
                }
                else
                {
                    ApplyParamValue(composerIpc, entry.EffectFile, entry.VarName, entry.BaseType, entry.Rows, entry.After);
                }
                break;
            case ComposerHistoryKind.ParamBatchReset:
                composerIpc.RequestResetAllUniforms(entry.EffectFile);
                _hasUnsavedParamEdits = true;
                break;
        }
        SetToast($"Redo: {entry.Description}");
    }

    public void OnEnteredWorkspace(ReShadeComposerIpc? composerIpc)
    {
        _lastRequestedInspectFx = string.Empty;
        if (composerIpc != null)
        {
            _requestedInitialRefresh = true;
            composerIpc.RequestRefresh();
        }
        else
        {
            _requestedInitialRefresh = false;
        }
    }

    public void DrawWorkspace(
        ReShadeComposerIpc? composerIpc,
        BridgeIpc? lightIpc,
        StudioConfig cfg,
        ColorState colorState,
        string reshadeBasePath,
        Action saveConfig,
        Action<bool> setCompanionMode,
        Action<int> switchWorkspace,
        ColorLutLiveBakeIpc? lutBakeIpc = null,
        string colorPresetDir = "",
        Action? onRefreshColorPresets = null)
    {
        if (composerIpc == null)
        {
            ImGui.TextColored(StudioTheme.StatusRed, "Preset Composer IPC is not initialized.");
            return;
        }

        // Sync Quick Mix ColorStudio option with CompanionMode on first entry or external mode switch
        if (!_lastSyncedCompanionMode.HasValue || _lastSyncedCompanionMode.Value != cfg.CompanionMode)
        {
            _lastSyncedCompanionMode = cfg.CompanionMode;
            _mixOpts.IncludeColorStudio = !cfg.CompanionMode;
        }

        if (!_requestedInitialRefresh)
        {
            _requestedInitialRefresh = true;
            composerIpc.RequestRefresh();
        }

        composerIpc.PollSnapshot();
        composerIpc.PollParamSnapshot(_activeDragKey);
        TickPendingSaveAsRescan(composerIpc);

        // Flush deferred ColorEdit3/4 popup undo once color picker popup closes
        FlushPendingColorEditUndo();

        // Trigger automatic re-inspect once ReShade finishes enabling a previously disabled technique
        if (!string.IsNullOrEmpty(_pendingReinspectFx) && composerIpc.SnapshotVersion != _pendingReinspectSnapVer)
        {
            if (string.Equals(_lastRequestedInspectFx, _pendingReinspectFx, StringComparison.OrdinalIgnoreCase))
                _lastRequestedInspectFx = string.Empty;
            _pendingReinspectFx = string.Empty;
        }

        string activePresetPath = composerIpc.CurrentPresetPath;
        if (string.IsNullOrWhiteSpace(activePresetPath) && !string.IsNullOrWhiteSpace(reshadeBasePath))
            activePresetPath = GetCachedFallbackPresetPath(reshadeBasePath);

        if (!string.Equals(activePresetPath, _lastTrackedPresetPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastTrackedPresetPath = activePresetPath;
            _hasUnsavedParamEdits = false;
            _lastRequestedInspectFx = string.Empty;
            _pendingReinspectFx = string.Empty;
            ResetOrderHistory();
            InvalidateHotkeyConflictCache();
            if (PresetComposer.IsMasterPresetPath(activePresetPath))
                PresetComposer.TrySanitizeMasterPresetHotkeys(activePresetPath, out _);
        }

        EnsurePresetListScannedAsync(activePresetPath, reshadeBasePath, force: false);
        TickGpuBakeStateMachine(composerIpc, lutBakeIpc, colorState, colorPresetDir, setCompanionMode, switchWorkspace, onRefreshColorPresets);

        DrawTopCommandStrip(composerIpc, cfg, activePresetPath, reshadeBasePath, saveConfig);
        DrawUnsavedChangesModal(composerIpc, cfg, saveConfig);
        DrawGpuBakeModal(composerIpc, lutBakeIpc, activePresetPath);
        DrawSavePresetModal(composerIpc, cfg, activePresetPath, reshadeBasePath, saveConfig);
        DrawHotkeyConflictBanner(composerIpc, activePresetPath, reshadeBasePath);

        ImGui.Spacing();

        Vector2 panesOrigin = ImGui.GetCursorScreenPos();
        float availW = MathF.Max(320f, ImGui.GetContentRegionAvail().X);
        float availH = MathF.Max(220f, ImGui.GetContentRegionAvail().Y);
        const float splitGap = 8f;
        float leftW = MathF.Floor((availW - splitGap) * 0.47f);
        float rightW = MathF.Max(160f, availW - splitGap - leftW);

        // Left Pane: Live Shader Stack
        if (ImGui.BeginChild("##pc_left_stack", new Vector2(leftW, availH), true))
        {
            DrawLeftTechniqueStack(composerIpc);
        }
        ImGui.EndChild();

        ImGui.SameLine(0, splitGap);

        // Right Pane: Parameter Inspector & Quick Mix
        if (ImGui.BeginChild("##pc_right_inspector", new Vector2(rightW, availH), true))
        {
            DrawRightPane(composerIpc, lightIpc, cfg, colorState, activePresetPath, reshadeBasePath, saveConfig, setCompanionMode, switchWorkspace);
        }
        ImGui.EndChild();

        // Opsi 1: Non-blocking Floating Bottom-Center Pill Toast (0px layout shift!)
        DrawFloatingComposerToast(panesOrigin, new Vector2(availW, availH));
    }

    private void DrawFloatingComposerToast(Vector2 panesOrigin, Vector2 panesSize)
    {
        if (string.IsNullOrEmpty(_statusToast))
            return;

        long now = Environment.TickCount64;
        if (now >= _statusToastUntilMs)
        {
            _statusToast = string.Empty;
            return;
        }

        // Hide overlay pill while a modal or combo dropdown is open so it never overlaps popups
        if (ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId))
            return;

        float elapsedSec = MathF.Max(0f, (now - _statusToastShownAtMs) / 1000f);
        float remainSec = MathF.Max(0f, (_statusToastUntilMs - now) / 1000f);

        float inT = Math.Clamp(elapsedSec / 0.18f, 0f, 1f);
        float inEase = 1f - (1f - inT) * (1f - inT) * (1f - inT);
        float outT = Math.Clamp(remainSec / 0.32f, 0f, 1f);
        float alpha = inEase * outT;
        if (alpha <= 0.01f)
            return;

        float slideY = (1f - inEase) * 10f;
        float maxPillW = MathF.Max(140f, panesSize.X - 32f);
        const float iconAreaW = 16f;
        const float padX = 12f;
        const float pillH = 26f;

        string msg = StudioTheme.TruncateTextWithEllipsis(_statusToast, MathF.Max(60f, maxPillW - padX * 2f - iconAreaW));
        Vector2 txtSz = ImGui.CalcTextSize(msg);
        float pillW = MathF.Min(maxPillW, padX * 2f + iconAreaW + txtSz.X);

        float cx = panesOrigin.X + panesSize.X * 0.5f;
        Vector2 p0 = new(cx - pillW * 0.5f, panesOrigin.Y + panesSize.Y - pillH - 10f + slideY);
        Vector2 p1 = p0 + new Vector2(pillW, pillH);

        var dl = ImGui.GetForegroundDrawList();
        var pal = StudioTheme.ActivePalette;
        bool light = StudioTheme.IsLightTheme;
        Vector4 green = StudioTheme.StatusGreen;

        dl.PushClipRect(panesOrigin, panesOrigin + panesSize, true);

        // Soft drop shadow
        dl.AddRectFilled(
            p0 + new Vector2(0f, 2.5f),
            p1 + new Vector2(0f, 4.0f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, (light ? 0.16f : 0.38f) * alpha)),
            pillH * 0.5f);

        // Frosted glass pill surface + crisp green accent border
        Vector4 bgCol = light
            ? new Vector4(pal.PopupBg.X, pal.PopupBg.Y, pal.PopupBg.Z, 0.96f * alpha)
            : new Vector4(pal.PopupBg.X, pal.PopupBg.Y, pal.PopupBg.Z, 0.95f * alpha);
        Vector4 bdCol = new(green.X, green.Y, green.Z, (light ? 0.65f : 0.60f) * alpha);

        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(bgCol), pillH * 0.5f);
        dl.AddRect(p0, p1, ImGui.ColorConvertFloat4ToU32(bdCol), pillH * 0.5f, ImDrawFlags.None, 1.2f);

        // Crisp vector green checkmark icon
        Vector2 chkC = new(p0.X + padX + 5f, p0.Y + pillH * 0.5f);
        uint greenU32 = ImGui.ColorConvertFloat4ToU32(new Vector4(green.X, green.Y, green.Z, alpha));
        dl.AddLine(chkC + new Vector2(-4.0f, 0.2f), chkC + new Vector2(-1.2f, 3.0f), greenU32, 1.75f);
        dl.AddLine(chkC + new Vector2(-1.2f, 3.0f), chkC + new Vector2(4.2f, -3.0f), greenU32, 1.75f);

        // Toast label
        dl.AddText(new Vector2(p0.X + padX + iconAreaW, p0.Y + (pillH - txtSz.Y) * 0.5f), greenU32, msg);

        dl.PopClipRect();
    }

    private string GetCachedFallbackPresetPath(string reshadeBasePath)
    {
        long now = Environment.TickCount64;
        if (!string.Equals(reshadeBasePath, _lastFallbackBasePath, StringComparison.OrdinalIgnoreCase)
            || (now - _lastFallbackDetectMs) >= 5000)
        {
            _lastFallbackBasePath = reshadeBasePath;
            _lastFallbackDetectMs = now;
            _cachedFallbackPresetPath = PresetComposer.TryDetectActivePresetPath(reshadeBasePath, out string detected, out _)
                ? detected
                : string.Empty;
        }
        return _cachedFallbackPresetPath;
    }

    private void FlushPendingColorEditUndo()
    {
        if (string.IsNullOrEmpty(_activeColorKey) || _activeColorParam == null)
            return;

        // Wait until no ImGui popup (such as the ColorEdit picker) and no item is active
        if (ImGui.IsAnyItemActive() || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId))
            return;

        ParamValSnap afterSnap = CaptureParam(_activeColorParam);
        if (afterSnap != _activeColorBefore)
            RecordParamEdit(_activeColorEffect, _activeColorParam, _activeColorBefore, afterSnap);

        _activeColorKey = string.Empty;
        _activeColorEffect = string.Empty;
        _activeColorParam = null;
    }

    private void ScheduleReinspectIfSelected(ReShadeComposerIpc composerIpc, LiveTechniqueItem item, bool newEnabled)
    {
        if (!newEnabled || item.Enabled || string.IsNullOrWhiteSpace(item.EffectFile))
            return;

        if (string.Equals(_lastRequestedInspectFx, item.EffectFile, StringComparison.OrdinalIgnoreCase)
            || string.Equals(_selectedTechKey, item.Key, StringComparison.OrdinalIgnoreCase))
        {
            _pendingReinspectFx = item.EffectFile;
            _pendingReinspectSnapVer = composerIpc.SnapshotVersion;
        }
    }

    private bool IsStackFiltered => _activeOnly || !string.IsNullOrWhiteSpace(_techFilter);

    private bool TryGetFilteredMoveTarget(int techIndex, int delta, out int targetActualIndex)
    {
        targetActualIndex = -1;
        if (!IsStackFiltered)
            return false;

        int fi = _filteredTechIndices.IndexOf(techIndex);
        if (fi < 0)
            return false;

        int targetFi = fi + (delta < 0 ? -1 : 1);
        if (targetFi < 0 || targetFi >= _filteredTechIndices.Count)
            return false;

        targetActualIndex = _filteredTechIndices[targetFi];
        return targetActualIndex != techIndex;
    }

    private bool CanMoveTechnique(int techIndex, int totalCount, int delta)
    {
        if (IsStackFiltered)
            return TryGetFilteredMoveTarget(techIndex, delta, out _);
        return delta < 0 ? techIndex > 0 : techIndex < totalCount - 1;
    }

    private void MoveTechniqueSmart(ReShadeComposerIpc composerIpc, LiveTechniqueItem item, int delta)
    {
        string dirLabel = delta < 0 ? "up" : "down";
        if (TryGetFilteredMoveTarget(item.Index, delta, out int targetActualIdx))
        {
            RecordOrderMutation($"Move {item.Name} {dirLabel}");
            composerIpc.RequestReorderTechnique(item.Index, targetActualIdx);
        }
        else if (!IsStackFiltered)
        {
            RecordOrderMutation($"Move {item.Name} {dirLabel}");
            composerIpc.RequestMoveTechnique(item.Index, delta < 0 ? -1 : +1);
        }
    }

    // ========================================================================
    //  TOP PRESET BAR + LUMIA GLASS COMMAND STRIP
    // ========================================================================
    private void DrawTopCommandStrip(ReShadeComposerIpc composerIpc, StudioConfig cfg, string activePresetPath, string reshadeBasePath, Action saveConfig)
    {
        float availW = MathF.Max(260f, ImGui.GetContentRegionAvail().X);
        string activeName = FormatActivePresetDisplay(activePresetPath);
        PresetScanSnapshot snap = _scanSnapshot;
        bool scanning = Volatile.Read(ref _presetScanInFlight) != 0;

        // Row 1: Preset Explorer combo + Glass Refresh icon button + Open Preset Folder button
        const float refreshW = 28f;
        const float openDirW = 28f;
        float comboW = MathF.Max(140f, availW - refreshW - openDirW - 10f);
        float popupW = MathF.Max(360f, comboW);
        ImGui.SetNextItemWidth(comboW);
        ImGui.SetNextWindowSizeConstraints(new Vector2(popupW, 220f), new Vector2(popupW, 440f));
        if (ImGui.BeginCombo("##pc_preset_combo", activeName, ImGuiComboFlags.HeightLargest))
        {
            DrawPresetExplorerComboBody(composerIpc, cfg, activePresetPath, reshadeBasePath, saveConfig, "pc");
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(activePresetPath))
            ImGui.SetTooltip($"Active ReShade Preset:\n{activePresetPath}");

        ImGui.SameLine(0, 6f);
        if (DrawGlassIconButton("##pc_refresh", new Vector2(refreshW, 24f), VectorIconKind.Refresh, StudioTheme.AccentComposer, false, true,
            "Refresh live techniques, parameters & rescan preset folders."))
        {
            EnsurePresetListScannedAsync(activePresetPath, reshadeBasePath, force: true);
            _lastRequestedInspectFx = string.Empty;
            composerIpc.RequestRefresh();
            SetToast("Refreshed live ReShade stack.");
        }

        ImGui.SameLine(0, 4f);
        string activeFolderDir = !string.IsNullOrWhiteSpace(activePresetPath)
            ? (Path.GetDirectoryName(activePresetPath) ?? reshadeBasePath)
            : reshadeBasePath;
        if (PresetGroupUi.DrawOpenFolderIconButton("##pc_top_open_dir",
            $"Open Active Preset Folder in Windows Explorer:\n{activeFolderDir}"))
        {
            TryOpenFolderInExplorer(activeFolderDir);
        }

        ImGui.Spacing();

        // Row 2: Studio Glass Command Strip
        bool connected = composerIpc.IsConnected;
        Vector2 stripMin = ImGui.GetCursorScreenPos();
        const float stripH = 34f;
        Vector2 stripMax = stripMin + new Vector2(availW, stripH);
        var dl = ImGui.GetWindowDrawList();
        StudioTheme.DrawGlassCardBackground(dl, stripMin, stripMax, StudioTheme.AccentComposer, 7f, active: false, hovered: false, held: false);

        ImGui.SetCursorScreenPos(stripMin + new Vector2(6f, 5f));

        // Undo / Redo icon buttons
        string undoTip = _undoStack.Count > 0
            ? $"Undo: {_undoStack[^1].Description} ({_undoStack.Count} step(s))"
            : "No Composer changes to undo.";
        if (DrawGlassIconButton("##pc_undo", new Vector2(28f, 24f), VectorIconKind.Undo, StudioTheme.AccentComposer, false, connected && _undoStack.Count > 0, undoTip))
            ExecuteUndo(composerIpc);

        ImGui.SameLine(0, 4f);
        string redoTip = _redoStack.Count > 0
            ? $"Redo: {_redoStack[^1].Description} ({_redoStack.Count} step(s))"
            : "No Composer changes to redo.";
        if (DrawGlassIconButton("##pc_redo", new Vector2(28f, 24f), VectorIconKind.Redo, StudioTheme.AccentComposer, false, connected && _redoStack.Count > 0, redoTip))
            ExecuteRedo(composerIpc);

        // Subtle vertical divider
        ImGui.SameLine(0, 6f);
        Vector2 divTop = ImGui.GetCursorScreenPos() + new Vector2(0f, 3f);
        dl.AddLine(divTop, divTop + new Vector2(0f, 18f), ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.14f)), 1f);
        ImGui.Dummy(new Vector2(2f, 24f));

        // Auto-Sort glass pill
        ImGui.SameLine(0, 6f);
        if (DrawGlassPillButton("##pc_autosort", "Auto-Sort", new Vector2(88f, 24f), VectorIconKind.AutoSort,
            StudioTheme.AccentComposer, active: true, enabled: connected,
            "Sorts active shaders, preset shaders (.ini), and Lumia modules in 3-tier optical order."))
        {
            RecordOrderMutation("Auto-Sort");
            composerIpc.RequestAutoSortLumia();
            SetToast("Auto-sorted shaders in 3-tier optical order.");
        }

        // Save glass pill (opens Centered Glass Save / Save As dialog; highlights amber when unsaved edits exist)
        ImGui.SameLine(0, 5f);
        string saveLabel = _hasUnsavedParamEdits ? "Save*" : "Save";
        if (DrawGlassPillButton("##pc_save", saveLabel, new Vector2(68f, 24f), VectorIconKind.Save,
            _hasUnsavedParamEdits ? StudioTheme.StatusAmber : StudioTheme.AccentSettings,
            active: _hasUnsavedParamEdits, enabled: connected,
            "Save current technique states, order, and edited parameters — Save As a new named copy or overwrite the active .ini preset."))
        {
            string baseName = !string.IsNullOrWhiteSpace(activePresetPath)
                ? Path.GetFileNameWithoutExtension(activePresetPath)
                : "Lumia_Custom";
            _saveModalName = baseName.EndsWith("_Custom", StringComparison.OrdinalIgnoreCase)
                ? baseName
                : $"{baseName}_Custom";
            _saveModalAsNew = true;
            _openSaveModal = true;
        }

        // Reload FX icon button
        ImGui.SameLine(0, 5f);
        if (DrawGlassIconButton("##pc_reload", new Vector2(28f, 24f), VectorIconKind.Reload, StudioTheme.AccentSettings, false, connected,
            "Reload all ReShade effects cleanly without polluting preset PreprocessorDefinitions."))
        {
            ResetOrderHistory();
            _lastRequestedInspectFx = string.Empty;
            BeginComposerCompiling(composerIpc);
            composerIpc.RequestReloadAll();
            SetToast("Triggered clean ReShade effect reload...");
        }

        // Option A: GPU Live-Bake pill [Experimental] right in the Command Strip
        if (cfg.EnableExperimentalFeatures)
        {
            ImGui.SameLine(0, 5f);
            string bakeLbl = IsGpuBakeBusy ? "Baking..." : "Bake";
            float bakeW = IsGpuBakeBusy ? 76f : 64f;
            if (DrawGlassPillButton("##pc_gpubake", bakeLbl, new Vector2(bakeW, 24f), VectorIconKind.Flask,
                StudioTheme.AccentColor, active: true, enabled: connected && !IsGpuBakeBusy,
                "GPU Live-Bake [Experimental]\nCaptures the exact 1-frame GPU color output of your active ReShade stack into a native 32³ Lumia Studio 3D LUT Look."))
            {
                OpenGpuBakeConfirmationModal(activePresetPath);
            }
        }

        // Right-aligned FX ON/OFF status pill
        const float fxW = 74f;
        float rightX = stripMax.X - 6f - fxW;
        if (rightX > ImGui.GetItemRectMax().X + 6f)
            ImGui.SetCursorScreenPos(new Vector2(rightX, stripMin.Y + 5f));
        else
            ImGui.SameLine(0, 6f);

        bool fxOn = composerIpc.EffectsEnabled;
        Vector4 fxAcc = fxOn ? StudioTheme.StatusGreen : StudioTheme.StatusRed;
        if (DrawGlassStatusPill("##pc_fx", fxOn ? "FX ON" : "FX OFF", new Vector2(fxW, 24f), fxAcc, fxOn, connected,
            "Global ReShade Effects toggle (synced live with ReShade)."))
        {
            composerIpc.RequestSetEffectsState(!fxOn);
            SetToast(fxOn ? "Paused all ReShade effects." : "Resumed ReShade effects.");
        }

        ImGui.SetCursorScreenPos(new Vector2(stripMin.X, stripMax.Y + 2f));
        if (!connected)
            ImGui.TextColored(StudioTheme.StatusAmber, "Waiting for ReShade 6 Bridge...");
    }

    // ========================================================================
    //  OPTION A: OBSIDIAN GLASS UNSAVED CHANGES CONFIRMATION MODAL
    // ========================================================================
    private void DrawUnsavedChangesModal(ReShadeComposerIpc composerIpc, StudioConfig cfg, Action saveConfig)
    {
        if (_openUnsavedModal)
        {
            _openUnsavedModal = false;
            _unsavedModalOpenedFrame = ImGui.GetFrameCount();
            ImGui.OpenPopup(UnsavedModalId);
        }

        ImGui.SetNextWindowSize(new Vector2(360f, 0f), ImGuiCond.Always);
        bool modalOpen = true;
        if (!ImGui.BeginPopupModal(UnsavedModalId, ref modalOpen,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar))
            return;

        Vector2 wPos = ImGui.GetWindowPos();
        Vector2 wSize = ImGui.GetWindowSize();
        Vector2 mouse = ImGui.GetMousePos();
        bool mouseInside = mouse.X >= wPos.X && mouse.X <= wPos.X + wSize.X
                        && mouse.Y >= wPos.Y && mouse.Y <= wPos.Y + wSize.Y;
        if (ImGui.GetFrameCount() > _unsavedModalOpenedFrame
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && !mouseInside)
        {
            _pendingSwitchPath = string.Empty;
            _pendingSwitchName = string.Empty;
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        float wWidth = wSize.X;

        // Top 2px amber->coral gradient accent hairline
        dl.AddRectFilledMultiColor(
            wPos,
            wPos + new Vector2(wWidth, 2.5f),
            ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber),
            ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.AccentComposer.X, StudioTheme.AccentComposer.Y, StudioTheme.AccentComposer.Z, 0.15f)),
            ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.AccentComposer.X, StudioTheme.AccentComposer.Y, StudioTheme.AccentComposer.Z, 0.15f)),
            ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber));

        ImGui.Spacing();

        // Circular amber '!' badge + title
        Vector2 badgePos = ImGui.GetCursorScreenPos();
        Vector2 badgeCenter = badgePos + new Vector2(10f, 9f);
        dl.AddCircleFilled(badgeCenter, 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusAmber.X, StudioTheme.StatusAmber.Y, StudioTheme.StatusAmber.Z, 0.18f)), 16);
        dl.AddCircle(badgeCenter, 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusAmber.X, StudioTheme.StatusAmber.Y, StudioTheme.StatusAmber.Z, 0.62f)), 16, 1.1f);
        Vector2 exclSize = ImGui.CalcTextSize("!");
        dl.AddText(badgeCenter - exclSize * 0.5f, ImGui.ColorConvertFloat4ToU32(StudioTheme.StatusAmber), "!");
        ImGui.Dummy(new Vector2(22f, 18f));

        ImGui.SameLine(0, 6f);
        ImGui.TextColored(StudioTheme.StatusAmber, "Unsaved Composer Changes");

        ImGui.Spacing();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 332f);
        ImGui.TextUnformatted($"Switch to {_pendingSwitchName}? You have unsaved edits on the current preset.");
        ImGui.Spacing();
        ImGui.TextDisabled("Note: If GShade AutoSavePreset is ON, ReShade may auto-save the current preset when switching.");
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        float availW = MathF.Max(240f, ImGui.GetContentRegionAvail().X);
        const float gap = 6f;
        float btnW = MathF.Floor((availW - gap * 2f) / 3f);

        if (DrawGlassPillButton("##pc_um_save", "Save & Switch", new Vector2(btnW, 26f), VectorIconKind.None,
            StudioTheme.StatusAmber, active: true, enabled: true,
            "Save the current preset to disk first, then switch to the selected preset."))
        {
            ExecutePresetSwitch(composerIpc, cfg, _pendingSwitchPath, _pendingSwitchName, saveConfig, saveCurrentFirst: true);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, gap);
        if (DrawGlassPillButton("##pc_um_now", "Switch Now", new Vector2(btnW, 26f), VectorIconKind.None,
            StudioTheme.AccentComposer, active: false, enabled: true,
            "Switch to the selected preset immediately without explicitly calling Save first."))
        {
            ExecutePresetSwitch(composerIpc, cfg, _pendingSwitchPath, _pendingSwitchName, saveConfig, saveCurrentFirst: false);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, gap);
        if (DrawGlassPillButton("##pc_um_cancel", "Cancel", new Vector2(availW - btnW * 2f - gap * 2f, 26f), VectorIconKind.None,
            StudioTheme.AccentSettings, active: false, enabled: true,
            "Stay on the current preset."))
        {
            _pendingSwitchPath = string.Empty;
            _pendingSwitchName = string.Empty;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    // ========================================================================
    //  OPTION 3: CENTERED GLASS SAVE / SAVE AS PRESET DIALOG
    // ========================================================================
    private void DrawSavePresetModal(
        ReShadeComposerIpc composerIpc,
        StudioConfig cfg,
        string activePresetPath,
        string reshadeBasePath,
        Action saveConfig)
    {
        if (_openSaveModal)
        {
            _openSaveModal = false;
            _saveModalOpenedFrame = ImGui.GetFrameCount();
            _saveModalCheckedPath = string.Empty;
            _saveModalTargetExists = false;
            ImGui.OpenPopup(SavePresetModalId);
        }

        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos + vp.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(376f, 0f), ImGuiCond.Always);

        bool modalOpen = true;
        if (!ImGui.BeginPopupModal(SavePresetModalId, ref modalOpen,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar))
            return;

        Vector2 wPos = ImGui.GetWindowPos();
        Vector2 wSize = ImGui.GetWindowSize();
        Vector2 mouse = ImGui.GetMousePos();
        bool mouseInside = mouse.X >= wPos.X && mouse.X <= wPos.X + wSize.X
                        && mouse.Y >= wPos.Y && mouse.Y <= wPos.Y + wSize.Y;
        if (ImGui.GetFrameCount() > _saveModalOpenedFrame
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && !mouseInside)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        float wWidth = wSize.X;
        Vector4 acc = StudioTheme.AccentComposer;

        // Top 2.5px accent gradient hairline
        dl.AddRectFilledMultiColor(
            wPos,
            wPos + new Vector2(wWidth, 2.5f),
            ImGui.ColorConvertFloat4ToU32(acc),
            ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusGreen.X, StudioTheme.StatusGreen.Y, StudioTheme.StatusGreen.Z, 0.25f)),
            ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusGreen.X, StudioTheme.StatusGreen.Y, StudioTheme.StatusGreen.Z, 0.25f)),
            ImGui.ColorConvertFloat4ToU32(acc));

        ImGui.Spacing();
        ImGui.TextColored(StudioTheme.AdaptText(acc), "Save ReShade Preset");

        ImGui.Separator();
        ImGui.Spacing();

        string activeFileName = !string.IsNullOrWhiteSpace(activePresetPath)
            ? Path.GetFileName(activePresetPath)
            : "(Active Preset)";
        string targetDir = !string.IsNullOrWhiteSpace(activePresetPath)
            ? (Path.GetDirectoryName(activePresetPath) ?? reshadeBasePath)
            : reshadeBasePath;
        string folderLabel = !string.IsNullOrWhiteSpace(targetDir) ? Path.GetFileName(targetDir) : "ReShade Folder";

        // Choice 1: Save As New Copy (Recommended)
        if (ImGui.RadioButton("Save As New Copy (Recommended)##pc_sv_new", _saveModalAsNew))
            _saveModalAsNew = true;
        ImGui.Indent(22f);
        ImGui.TextDisabled("Keeps the original creator preset untouched.");
        ImGui.Unindent(22f);

        ImGui.Spacing();

        // Choice 2: Overwrite Active Preset
        if (ImGui.RadioButton("Overwrite Active Preset##pc_sv_ow", !_saveModalAsNew))
            _saveModalAsNew = false;
        ImGui.Indent(22f);
        ImGui.TextDisabled(activeFileName);
        ImGui.Unindent(22f);

        // Name input when Save As New Copy is selected
        string sanitizedName = SafeShellHelper.SanitizePresetName(_saveModalName, string.Empty);
        string candidatePath = string.Empty;
        bool targetExists = false;
        bool canSaveAsNew = false;

        if (_saveModalAsNew)
        {
            ImGui.Spacing();
            ImGui.TextDisabled($"Preset Name (saved in {folderLabel}):");

            float iniW = ImGui.CalcTextSize(".ini").X + 6f;
            ImGui.SetNextItemWidth(MathF.Max(180f, ImGui.GetContentRegionAvail().X - iniW));
            ImGui.InputTextWithHint("##pc_sv_name", "Enter custom preset name...", ref _saveModalName, 96);
            ImGui.SameLine(0, 4f);
            ImGui.TextDisabled(".ini");

            if (!string.IsNullOrWhiteSpace(sanitizedName) && !string.IsNullOrWhiteSpace(targetDir))
            {
                if (SafeShellHelper.TryResolveContainedPath(targetDir, $"{sanitizedName}.ini", out string resolved))
                {
                    candidatePath = resolved;
                    canSaveAsNew = true;
                    if (!string.Equals(candidatePath, _saveModalCheckedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _saveModalCheckedPath = candidatePath;
                        _saveModalTargetExists = File.Exists(candidatePath);
                    }
                    targetExists = _saveModalTargetExists;
                }
            }

            if (targetExists)
            {
                ImGui.TextColored(StudioTheme.StatusAmber, $"Note: {sanitizedName}.ini already exists and will be replaced.");
            }
            else if (string.IsNullOrWhiteSpace(sanitizedName))
            {
                ImGui.TextColored(StudioTheme.StatusAmber, "Enter a valid preset name.");
            }
        }

        // Save Location full folder path detail + quick Open Folder button
        ImGui.Spacing();
        ImGui.TextDisabled("Save Location:");
        if (!string.IsNullOrWhiteSpace(targetDir))
        {
            ImGui.SameLine();
            float openBtnW = 54f;
            float openX = ImGui.GetWindowContentRegionMax().X - openBtnW;
            if (openX > ImGui.GetCursorPosX()) ImGui.SetCursorPosX(openX);
            if (ImGui.SmallButton("Folder##pc_sv_open_dir"))
                TryOpenFolderInExplorer(targetDir);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Open destination folder in Windows Explorer:\n{targetDir}");
        }

        string displayPath = string.IsNullOrWhiteSpace(targetDir) ? "(Unknown folder)" : targetDir;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 350f);
        ImGui.TextColored(StudioTheme.UiTextSecondary, displayPath);
        ImGui.PopTextWrapPos();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        float availW = MathF.Max(240f, ImGui.GetContentRegionAvail().X);
        const float gap = 8f;
        float cancelW = 92f;
        float primaryW = MathF.Max(140f, availW - cancelW - gap);

        if (DrawGlassPillButton("##pc_sv_cancel", "Cancel", new Vector2(cancelW, 26f), VectorIconKind.None,
            StudioTheme.AccentSettings, active: false, enabled: true, "Close without saving."))
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, gap);
        bool canSubmit = _saveModalAsNew ? canSaveAsNew : true;
        string submitLabel = _saveModalAsNew ? "Save As New" : "Overwrite Preset";
        Vector4 submitCol = _saveModalAsNew ? StudioTheme.StatusGreen : StudioTheme.StatusAmber;
        string submitTip = _saveModalAsNew
            ? $"Save current shaders & parameters to {sanitizedName}.ini and switch to it."
            : $"Overwrite {activeFileName} with your current edits.";

        if (DrawGlassPillButton("##pc_sv_ok", submitLabel, new Vector2(primaryW, 26f), VectorIconKind.Save,
            submitCol, active: true, enabled: canSubmit, submitTip))
        {
            _hasUnsavedParamEdits = false;
            if (_saveModalAsNew && canSaveAsNew)
            {
                ResetOrderHistory();
                _lastRequestedInspectFx = string.Empty;
                _pendingReinspectFx = string.Empty;
                cfg.LastCompanionPresetPath = candidatePath;
                saveConfig();
                BeginComposerCompiling(composerIpc);
                _pendingSaveAsRescanPath = candidatePath;
                _pendingSaveAsRescanBase = reshadeBasePath;
                _pendingSaveAsRescanSnapVer = composerIpc.SnapshotVersion;
                _pendingSaveAsRescanDeadlineMs = Environment.TickCount64 + 1500;
                composerIpc.RequestSavePresetAs(candidatePath);
                SetToast($"Saved new preset: {sanitizedName}.ini");
            }
            else
            {
                composerIpc.RequestSavePreset();
                SetToast($"Saved {activeFileName}.");
            }
            ImGui.CloseCurrentPopup();
        }

        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    // ========================================================================
    //  LEFT PANE: LIVE SHADER STACK
    // ========================================================================
    private unsafe void DrawLeftTechniqueStack(ReShadeComposerIpc composerIpc)
    {
        var techs = composerIpc.Techniques;
        string filter = _techFilter.Trim();

        if (_cachedFilterSnapVersion != composerIpc.SnapshotVersion
            || _cachedFilterActiveOnly != _activeOnly
            || !string.Equals(_cachedFilterQuery, filter, StringComparison.Ordinal))
        {
            _cachedFilterSnapVersion = composerIpc.SnapshotVersion;
            _cachedFilterActiveOnly = _activeOnly;
            _cachedFilterQuery = filter;
            _filteredTechIndices.Clear();
            int act = 0;
            for (int i = 0; i < techs.Count; i++)
            {
                LiveTechniqueItem item = techs[i];
                if (item.Enabled) act++;
                if (_activeOnly && !item.Enabled)
                    continue;
                if (filter.Length > 0
                    && !item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !item.EffectFile.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;
                _filteredTechIndices.Add(i);
            }
            _cachedActiveTechCount = act;
        }

        ImGui.TextColored(StudioTheme.AccentComposer, "Live Shader Stack");
        ImGui.SameLine();
        string countStr = $"{_cachedActiveTechCount} / {techs.Count}";
        float countW = ImGui.CalcTextSize(countStr).X;
        ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - countW - 2f));
        ImGui.TextDisabled(countStr);

        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        bool hasSearch = !string.IsNullOrEmpty(_techFilter);
        const float toggleW = 54f;
        float clearW = hasSearch ? 24f : 0f;
        ImGui.SetNextItemWidth(MathF.Max(65f, availW - toggleW - clearW - (hasSearch ? 10f : 6f)));
        ImGui.InputTextWithHint("##pc_tech_filter", "Search technique or .fx...", ref _techFilter, 64);

        if (hasSearch)
        {
            ImGui.SameLine(0, 4f);
            if (ImGui.Button("X##pc_clr_tech", new Vector2(20f, 0)))
                _techFilter = string.Empty;
        }

        ImGui.SameLine(0, 6f);
        if (DrawGlassPillButton("##pc_act", _activeOnly ? "Active" : "All", new Vector2(toggleW, 22f), VectorIconKind.None,
            StudioTheme.AccentColor, active: _activeOnly, enabled: true,
            "Toggle between showing all loaded techniques or only active (enabled) ones."))
        {
            _activeOnly = !_activeOnly;
        }

        ImGui.Separator();

        if (techs.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(composerIpc.IsConnected
                ? "No techniques reported yet. Click Refresh."
                : "Connect ReShade 6 Bridge to inspect live techniques.");
            return;
        }

        int pendingFrom = -1;
        int pendingTo = -1;
        Span<byte> dragBytes = stackalloc byte[sizeof(int)];

        if (ImGui.BeginChild("##pc_tech_list", Vector2.Zero, false))
        {
            int filteredCount = _filteredTechIndices.Count;
            if (filteredCount == 0)
            {
                ImGui.Spacing();
                ImGui.TextDisabled("No techniques match current search.");
            }
            else
            {
                var dl = ImGui.GetWindowDrawList();
                float baseY = ImGui.GetCursorPosY();
                float spacingY = ImGui.GetStyle().ItemSpacing.Y;
                float rowH = MathF.Max(ImGui.GetFrameHeight(), 20f);
                float stride = rowH + spacingY;
                float scrollY = ImGui.GetScrollY();
                float winH = MathF.Max(rowH, ImGui.GetWindowHeight());

                // Render only visible rows (+/- 2 buffer rows for smooth scrolling & drag-and-drop)
                int firstVis = Math.Clamp((int)MathF.Floor(scrollY / stride) - 2, 0, filteredCount);
                int lastVis = Math.Clamp((int)MathF.Ceiling((scrollY + winH) / stride) + 2, firstVis, filteredCount);

                for (int fi = firstVis; fi < lastVis; fi++)
                {
                    LiveTechniqueItem item = techs[_filteredTechIndices[fi]];
                    bool isSelected = string.Equals(_selectedTechKey, item.Key, StringComparison.OrdinalIgnoreCase);

                    ImGui.SetCursorPosY(baseY + fi * stride);
                    ImGui.PushID(item.Index);

                    bool enabled = item.Enabled;
                    if (ImGui.Checkbox("##chk", ref enabled))
                    {
                        RecordTechToggle(item.Name, item.EffectFile, item.Index, item.Enabled, enabled);
                        ScheduleReinspectIfSelected(composerIpc, item, enabled);
                        composerIpc.RequestSetTechniqueState(item.Name, item.Index, enabled, item.EffectFile);
                    }

                    ImGui.SameLine(0, 5f);

                    // Compact glowing glass capsule badge: L (mint) or E (coral-amber)
                    DrawCapsuleBadge(dl, item.IsLumia ? "L" : "E",
                        item.IsLumia ? StudioTheme.AccentColor : StudioTheme.AccentComposer,
                        20f);

                    ImGui.SameLine(0, 5f);

                    float rowAvail = ImGui.GetContentRegionAvail().X;
                    const float moveBtnW = 19f;
                    float selW = MathF.Max(48f, rowAvail - (moveBtnW * 2f + 6f));

                    if (!item.Enabled)
                        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.60f, 0.64f, 0.72f, 0.85f));
                    if (ImGui.Selectable(item.SelectLabel, isSelected, ImGuiSelectableFlags.None, new Vector2(selW, 0)))
                    {
                        _selectedTechKey = item.Key;
                        _rightSubTab = 0;
                    }
                    if (!item.Enabled)
                        ImGui.PopStyleColor();

                    // Drag & Drop Source on row
                    if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullId))
                    {
                        BitConverter.TryWriteBytes(dragBytes, item.Index);
                        ImGui.SetDragDropPayload(DragDropPayloadType, dragBytes);
                        ImGui.TextColored(StudioTheme.AccentComposer, $"Move: {item.Name}");
                        if (!string.IsNullOrWhiteSpace(item.EffectFile))
                            ImGui.TextDisabled(item.EffectFile);
                        ImGui.EndDragDropSource();
                    }

                    // Drag & Drop Target on row (glowing insertion line between shaders)
                    if (ImGui.BeginDragDropTarget())
                    {
                        var payload = ImGui.AcceptDragDropPayload(
                            DragDropPayloadType,
                            ImGuiDragDropFlags.AcceptBeforeDelivery | ImGuiDragDropFlags.AcceptNoDrawDefaultRect);
                        if (!payload.IsNull && payload.Data != null && payload.DataSize == sizeof(int))
                        {
                            int fromIdx = *(int*)payload.Data;
                            Vector2 itemMin = ImGui.GetItemRectMin();
                            Vector2 itemMax = ImGui.GetItemRectMax();
                            bool insertAfter = ImGui.GetMousePos().Y >= (itemMin.Y + itemMax.Y) * 0.5f;

                            float lineY = insertAfter ? (itemMax.Y + 1.5f) : (itemMin.Y - 1.5f);
                            float lineX0 = ImGui.GetWindowPos().X + 6f;
                            float lineX1 = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - 14f;
                            uint glowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.AccentComposer.X, StudioTheme.AccentComposer.Y, StudioTheme.AccentComposer.Z, 0.35f));
                            uint coreCol = ImGui.ColorConvertFloat4ToU32(StudioTheme.AccentComposer);
                            dl.AddLine(new Vector2(lineX0, lineY), new Vector2(lineX1, lineY), glowCol, 5.0f);
                            dl.AddLine(new Vector2(lineX0, lineY), new Vector2(lineX1, lineY), coreCol, 2.2f);
                            dl.AddCircleFilled(new Vector2(lineX0, lineY), 3.0f, coreCol, 10);
                            dl.AddCircleFilled(new Vector2(lineX1, lineY), 3.0f, coreCol, 10);

                            if (payload.IsDelivery())
                            {
                                int toIdx = insertAfter
                                    ? (fromIdx < item.Index ? item.Index : item.Index + 1)
                                    : (fromIdx < item.Index ? item.Index - 1 : item.Index);
                                toIdx = Math.Clamp(toIdx, 0, techs.Count - 1);
                                if (toIdx != fromIdx)
                                {
                                    pendingFrom = fromIdx;
                                    pendingTo = toIdx;
                                }
                            }
                        }
                        ImGui.EndDragDropTarget();
                    }

                    // Right-click context menu
                    if (ImGui.BeginPopupContextItem("##row_ctx"))
                    {
                        ImGui.TextDisabled($"{item.Name} ({item.EffectFile})");
                        ImGui.Separator();
                        if (ImGui.MenuItem(item.Enabled ? "Disable Technique" : "Enable Technique"))
                        {
                            bool nextEnabled = !item.Enabled;
                            RecordTechToggle(item.Name, item.EffectFile, item.Index, item.Enabled, nextEnabled);
                            ScheduleReinspectIfSelected(composerIpc, item, nextEnabled);
                            composerIpc.RequestSetTechniqueState(item.Name, item.Index, nextEnabled, item.EffectFile);
                        }
                        if (ImGui.MenuItem("Move to Top", string.Empty, false, item.Index > 0))
                        {
                            pendingFrom = item.Index;
                            pendingTo = 0;
                        }
                        if (ImGui.MenuItem("Move to Bottom", string.Empty, false, item.Index < techs.Count - 1))
                        {
                            pendingFrom = item.Index;
                            pendingTo = techs.Count - 1;
                        }
                        ImGui.EndPopup();
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{item.Name}\nFile: {item.EffectFile}\nOrder: #{item.Index + 1} ({(item.IsLumia ? "Lumia Studio" : "External ReShade")})\nClick to inspect sliders, drag & drop to reorder, or right-click for Top / Bottom.");

                    bool canUp = CanMoveTechnique(item.Index, techs.Count, -1);
                    bool canDn = CanMoveTechnique(item.Index, techs.Count, +1);

                    ImGui.SameLine(0, 3f);
                    if (DrawGlassIconButton("##up", new Vector2(moveBtnW, 19f), VectorIconKind.ChevronUp, StudioTheme.AccentComposer, false, canUp,
                        IsStackFiltered ? "Move above previous visible shader" : "Move up"))
                    {
                        MoveTechniqueSmart(composerIpc, item, -1);
                    }

                    ImGui.SameLine(0, 2f);
                    if (DrawGlassIconButton("##dn", new Vector2(moveBtnW, 19f), VectorIconKind.ChevronDown, StudioTheme.AccentComposer, false, canDn,
                        IsStackFiltered ? "Move below next visible shader" : "Move down"))
                    {
                        MoveTechniqueSmart(composerIpc, item, +1);
                    }

                    ImGui.PopID();
                }

                // Preserve exact total scroll height for rows below the viewport
                if (lastVis < filteredCount)
                {
                    ImGui.SetCursorPosY(baseY + filteredCount * stride - spacingY);
                    ImGui.Dummy(Vector2.Zero);
                }
            }
        }
        ImGui.EndChild();

        if (pendingFrom >= 0 && pendingTo >= 0 && pendingFrom != pendingTo)
        {
            RecordOrderMutation();
            composerIpc.RequestReorderTechnique(pendingFrom, pendingTo);
            SetToast($"Moved technique to position #{pendingTo + 1}.");
        }
    }

    // ========================================================================
    //  RIGHT PANE: SEGMENTED UNDERLINE TABS + GLASS INSPECTOR / QUICK MIX
    // ========================================================================
    private void DrawRightPane(
        ReShadeComposerIpc composerIpc,
        BridgeIpc? lightIpc,
        StudioConfig cfg,
        ColorState colorState,
        string activePresetPath,
        string reshadeBasePath,
        Action saveConfig,
        Action<bool> setCompanionMode,
        Action<int> switchWorkspace)
    {
        // Segmented Underline Tabs (matching Studio Hub design language)
        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        float tabW = MathF.Floor((availW - 4f) * 0.5f);

        if (DrawSegmentedUnderlineTab("##pc_rtab_0", "Inspector", new Vector2(tabW, 26f), _rightSubTab == 0, StudioTheme.AccentComposer))
            _rightSubTab = 0;

        ImGui.SameLine(0, 4f);
        if (DrawSegmentedUnderlineTab("##pc_rtab_1", "Quick Mix", new Vector2(availW - tabW - 4f, 26f), _rightSubTab == 1, StudioTheme.AccentComposer))
            _rightSubTab = 1;

        ImGui.Spacing();

        if (_rightSubTab == 0)
            DrawInspectorTab(composerIpc, switchWorkspace);
        else
            DrawQuickMixTab(composerIpc, lightIpc, cfg, colorState, activePresetPath, reshadeBasePath, saveConfig, setCompanionMode);
    }

    private void DrawInspectorTab(ReShadeComposerIpc composerIpc, Action<int> switchWorkspace)
    {
        LiveTechniqueItem? selected = FindSelectedTechnique(composerIpc.Techniques);
        if (!selected.HasValue)
        {
            ImGui.Spacing();
            ImGui.TextDisabled("Click any technique on the left to inspect its controls.");
            return;
        }

        var s = selected.Value;
        int totalCount = composerIpc.Techniques.Count;
        var dl = ImGui.GetWindowDrawList();

        // Glass Shader Header Card
        float cardW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        const float cardH = 76f;
        Vector2 cMin = ImGui.GetCursorScreenPos();
        Vector2 cMax = cMin + new Vector2(cardW, cardH);
        Vector4 cardAcc = s.IsLumia ? StudioTheme.AccentColor : StudioTheme.AccentComposer;
        StudioTheme.DrawGlassCardBackground(dl, cMin, cMax, cardAcc, 7f, active: s.Enabled, hovered: false, held: false);

        // Row 1: Clipped shader name (left) + Active/Paused toggle pill (right, zero overlap!)
        const float stPillW = 68f;
        float titleMaxX = cMax.X - 12f - stPillW;
        dl.PushClipRect(cMin + new Vector2(8f, 4f), new Vector2(titleMaxX, cMin.Y + 26f), true);
        ImGui.SetCursorScreenPos(cMin + new Vector2(8f, 8f));
        ImGui.TextUnformatted(s.Name);
        dl.PopClipRect();

        ImGui.SetCursorScreenPos(new Vector2(cMax.X - 8f - stPillW, cMin.Y + 6f));
        if (DrawGlassStatusPill("##pc_sel_tog", s.Enabled ? "Active" : "Paused", new Vector2(stPillW, 22f),
            s.Enabled ? StudioTheme.StatusGreen : StudioTheme.StatusAmber, s.Enabled, true,
            s.Enabled ? "Click to disable this technique." : "Click to enable this technique."))
        {
            bool nextEnabled = !s.Enabled;
            RecordTechToggle(s.Name, s.EffectFile, s.Index, s.Enabled, nextEnabled);
            ScheduleReinspectIfSelected(composerIpc, s, nextEnabled);
            composerIpc.RequestSetTechniqueState(s.Name, s.Index, nextEnabled, s.EffectFile);
        }

        // Row 2: Capsule badge (LUMIA #N / EXT #N) + .fx filename cleanly clipped
        ImGui.SetCursorScreenPos(cMin + new Vector2(8f, 26f));
        float badgeW = s.IsLumia ? 64f : 50f;
        DrawCapsuleBadge(dl, s.IsLumia ? $"LUMIA #{s.Index + 1}" : $"EXT #{s.Index + 1}", cardAcc, badgeW);
        dl.PushClipRect(new Vector2(cMin.X + 12f + badgeW, cMin.Y + 24f), new Vector2(cMax.X - 8f, cMin.Y + 44f), true);
        ImGui.SetCursorScreenPos(new Vector2(cMin.X + 13f + badgeW, cMin.Y + 27f));
        ImGui.TextDisabled(string.IsNullOrWhiteSpace(s.EffectFile) ? "(unknown .fx)" : s.EffectFile);
        dl.PopClipRect();

        // Row 3: 4 Vector Reorder Icon Buttons: Top | Up | Down | Bottom
        float innerW = cardW - 16f;
        float btnW = MathF.Floor((innerW - 12f) / 4f);
        ImGui.SetCursorScreenPos(cMin + new Vector2(8f, 47f));

        bool canUp = CanMoveTechnique(s.Index, totalCount, -1);
        bool canDn = CanMoveTechnique(s.Index, totalCount, +1);

        if (DrawGlassIconButton("##pc_sel_top", new Vector2(btnW, 22f), VectorIconKind.MoveTop, cardAcc, false, s.Index > 0, "Move to Top (#1)"))
        {
            RecordOrderMutation($"Move {s.Name} to Top");
            composerIpc.RequestReorderTechnique(s.Index, 0);
            SetToast($"Moved {s.Name} to top (#1).");
        }
        ImGui.SameLine(0, 4f);
        if (DrawGlassIconButton("##pc_sel_up", new Vector2(btnW, 22f), VectorIconKind.ChevronUp, cardAcc, false, canUp,
            IsStackFiltered ? "Move above previous visible shader" : "Move Up"))
        {
            MoveTechniqueSmart(composerIpc, s, -1);
        }
        ImGui.SameLine(0, 4f);
        if (DrawGlassIconButton("##pc_sel_dn", new Vector2(btnW, 22f), VectorIconKind.ChevronDown, cardAcc, false, canDn,
            IsStackFiltered ? "Move below next visible shader" : "Move Down"))
        {
            MoveTechniqueSmart(composerIpc, s, +1);
        }
        ImGui.SameLine(0, 4f);
        if (DrawGlassIconButton("##pc_sel_btm", new Vector2(innerW - btnW * 3f - 12f, 22f), VectorIconKind.MoveBottom, cardAcc, false, s.Index < totalCount - 1, $"Move to Bottom (#{totalCount})"))
        {
            RecordOrderMutation($"Move {s.Name} to Bottom");
            composerIpc.RequestReorderTechnique(s.Index, totalCount - 1);
            SetToast($"Moved {s.Name} to bottom (#{totalCount}).");
        }

        ImGui.SetCursorScreenPos(new Vector2(cMin.X, cMax.Y + 8f));

        if (s.IsLumia)
        {
            ImGui.TextWrapped("Native Lumia Studio module. Open its dedicated workspace for full 3D controls, presets, and Engine v2.0 features:");
            ImGui.Spacing();
            int targetWs = ResolveLumiaWorkspace(s.Name);
            string wsLabel = targetWs switch
            {
                1 => "Open Lighting & GI →",
                2 => "Open Camera & Color →",
                4 => "Open Stage & Framing →",
                _ => "Open Studio Hub →",
            };
            if (DrawGlassPillButton("##pc_jump_ws", wsLabel, new Vector2(-1f, 28f), VectorIconKind.None, StudioTheme.AccentColor, active: true, enabled: true, "Jump directly to this Lumia Studio workspace."))
                switchWorkspace(targetWs);
            return;
        }

        // --- External Shader Live Parameter Inspector ---
        if (!string.IsNullOrWhiteSpace(s.EffectFile)
            && !string.Equals(_lastRequestedInspectFx, s.EffectFile, StringComparison.OrdinalIgnoreCase))
        {
            _lastRequestedInspectFx = s.EffectFile;
            _paramFilter = string.Empty;
            composerIpc.RequestInspectEffect(s.EffectFile);
        }

        if (composerIpc.PerformanceModeEnabled)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusAmber);
            ImGui.TextWrapped("ReShade Performance Mode is ON — external shader sliders are locked.");
            ImGui.PopStyleColor();
            if (DrawGlassPillButton("##pc_dis_perf", "Disable Performance Mode & Reload", new Vector2(-1f, 26f), VectorIconKind.Reload, StudioTheme.StatusAmber, active: true, enabled: true, "Turns off ReShade Performance Mode and reloads effects cleanly so sliders become editable."))
            {
                composerIpc.RequestSetPerformanceMode(false);
                _lastRequestedInspectFx = string.Empty;
                SetToast("Disabling Performance Mode & reloading effects...");
            }
            ImGui.Spacing();
        }

        if (_hasUnsavedParamEdits)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Unsaved edits — click Save* above.");
        }

        var parms = composerIpc.Parameters;
        bool isCurrentFxLoaded = string.Equals(composerIpc.InspectedEffectFile, s.EffectFile, StringComparison.OrdinalIgnoreCase);

        if (!isCurrentFxLoaded)
        {
            ImGui.TextDisabled($"Loading parameters for {s.EffectFile}...");
            return;
        }

        if (parms.Count == 0)
        {
            ImGui.TextWrapped(composerIpc.PerformanceModeEnabled
                ? "No editable parameters while Performance Mode is enabled."
                : (!s.Enabled
                    ? $"No parameters loaded for disabled shader {s.EffectFile}. Enable it on the left to inspect."
                    : $"No editable uniform parameters found in {s.EffectFile}."));
            return;
        }

        // Parameter search bar + Reset All vector icon
        float pAvailW = MathF.Max(120f, ImGui.GetContentRegionAvail().X);
        bool hasPFilter = !string.IsNullOrEmpty(_paramFilter);
        const float resetAllW = 26f;
        float clrW = hasPFilter ? 24f : 0f;
        ImGui.SetNextItemWidth(MathF.Max(55f, pAvailW - resetAllW - clrW - (hasPFilter ? 10f : 6f)));
        ImGui.InputTextWithHint("##pc_param_filter", "Search params...", ref _paramFilter, 64);

        if (hasPFilter)
        {
            ImGui.SameLine(0, 4f);
            if (ImGui.Button("X##pc_clr_pf", new Vector2(20f, 0)))
                _paramFilter = string.Empty;
        }

        ImGui.SameLine(0, 6f);
        if (DrawGlassIconButton("##pc_rst_all", new Vector2(resetAllW, 22f), VectorIconKind.Reset, StudioTheme.AccentComposer, false,
            !composerIpc.PerformanceModeEnabled,
            $"Reset all parameters in {s.EffectFile} to their default values."))
        {
            RecordParamBatchReset(s.EffectFile, parms);
            composerIpc.RequestResetAllUniforms(s.EffectFile);
            SetToast($"Reset all parameters in {s.EffectFile}.");
        }

        if (composerIpc.TotalUniformsFound > parms.Count)
            ImGui.TextDisabled($"Showing first {parms.Count} of {composerIpc.TotalUniformsFound} parameters.");

        ImGui.Separator();

        // Rebuild ordered unique category groups only when inspected shader, snapshot version, or filter changes
        string pf = _paramFilter.Trim();
        uint paramVer = composerIpc.ParamEntriesVersion;
        if (!string.Equals(_cachedParamCatFx, s.EffectFile, StringComparison.OrdinalIgnoreCase)
            || _cachedParamCatVer != paramVer
            || _cachedParamCatCount != parms.Count
            || !string.Equals(_cachedParamCatFilter, pf, StringComparison.Ordinal))
        {
            _cachedParamCatFx = s.EffectFile;
            _cachedParamCatVer = paramVer;
            _cachedParamCatCount = parms.Count;
            _cachedParamCatFilter = pf;
            _cachedParamUncat.Clear();
            _cachedParamCats.Clear();

            var catIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parms.Count; i++)
            {
                LiveParamItem p = parms[i];
                if (pf.Length > 0
                    && !p.Label.Contains(pf, StringComparison.OrdinalIgnoreCase)
                    && !p.VarName.Contains(pf, StringComparison.OrdinalIgnoreCase)
                    && !p.Category.Contains(pf, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.IsNullOrWhiteSpace(p.Category))
                {
                    _cachedParamUncat.Add(i);
                }
                else
                {
                    if (!catIndexMap.TryGetValue(p.Category, out int catSlot))
                    {
                        catSlot = _cachedParamCats.Count;
                        catIndexMap[p.Category] = catSlot;
                        _cachedParamCats.Add((p.Category, $"{s.EffectFile}::{p.Category}", []));
                    }
                    _cachedParamCats[catSlot].Indices.Add(i);
                }
            }

            int shown = _cachedParamUncat.Count;
            for (int ci = 0; ci < _cachedParamCats.Count; ci++)
                shown += _cachedParamCats[ci].Indices.Count;
            _cachedParamTotalShown = shown;
        }

        if (ImGui.BeginChild("##pc_param_scroll", Vector2.Zero, false))
        {
            if (_cachedParamTotalShown == 0)
            {
                ImGui.TextDisabled("No parameters match search.");
            }
            else
            {
                // Lock all interactive parameter controls when ReShade Performance Mode is active
                ImGui.BeginDisabled(composerIpc.PerformanceModeEnabled);

                for (int u = 0; u < _cachedParamUncat.Count; u++)
                {
                    int idx = _cachedParamUncat[u];
                    DrawSingleParameter(composerIpc, s.EffectFile, parms[idx], idx);
                }

                for (int ci = 0; ci < _cachedParamCats.Count; ci++)
                {
                    var (cat, collapseKey, indices) = _cachedParamCats[ci];
                    bool isCollapsed = pf.Length == 0 && _collapsedCategories.Contains(collapseKey);

                    if (ci > 0 || _cachedParamUncat.Count > 0)
                        ImGui.Spacing();

                    // Option A: Obsidian Glass Pill Collapsible Category Header
                    if (DrawOptionACategoryHeader($"##pc_cat_{ci}", cat, indices.Count, expanded: !isCollapsed))
                    {
                        if (isCollapsed)
                            _collapsedCategories.Remove(collapseKey);
                        else
                            _collapsedCategories.Add(collapseKey);
                        isCollapsed = !isCollapsed;
                    }

                    if (!isCollapsed)
                    {
                        ImGui.Indent(4f);
                        for (int k = 0; k < indices.Count; k++)
                        {
                            int idx = indices[k];
                            DrawSingleParameter(composerIpc, s.EffectFile, parms[idx], idx);
                        }
                        ImGui.Unindent(4f);
                    }
                }

                ImGui.EndDisabled();
            }
        }
        ImGui.EndChild();
    }

    // Option A — Obsidian Glass Pill Category Header (frosted strip + 2.5px left accent bar + chevron + count pill)
    private static bool DrawOptionACategoryHeader(string id, string title, int count, bool expanded)
    {
        float availW = MathF.Max(100f, ImGui.GetContentRegionAvail().X);
        const float h = 23f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = p0 + new Vector2(availW, h);
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, new Vector2(availW, h));
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        Vector4 accent = StudioTheme.AccentComposer;
        StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 5f, active: false, hovered: hov, held: held);

        // 2.5px vertical accent bar on the left edge
        float barAlpha = expanded ? 0.95f : (hov ? 0.72f : 0.42f);
        dl.AddRectFilled(
            new Vector2(p0.X + 0.5f, p0.Y + 2f),
            new Vector2(p0.X + 3.0f, p1.Y - 2f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, barAlpha)),
            1.5f);

        float cy = p0.Y + h * 0.5f;

        // Vector chevron (down when expanded, right when collapsed)
        Vector4 titleCol = expanded ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        uint uTitle = ImGui.ColorConvertFloat4ToU32(titleCol);
        Vector2 chevCenter = new(p0.X + 12f, cy);
        if (expanded)
        {
            dl.AddLine(chevCenter + new Vector2(-3.2f, -1.6f), chevCenter + new Vector2(0f, 2.0f), uTitle, 1.45f);
            dl.AddLine(chevCenter + new Vector2(0f, 2.0f), chevCenter + new Vector2(3.2f, -1.6f), uTitle, 1.45f);
        }
        else
        {
            dl.AddLine(chevCenter + new Vector2(-1.6f, -3.2f), chevCenter + new Vector2(2.0f, 0f), uTitle, 1.45f);
            dl.AddLine(chevCenter + new Vector2(2.0f, 0f), chevCenter + new Vector2(-1.6f, 3.2f), uTitle, 1.45f);
        }

        // Right-aligned count capsule pill
        string countText = count.ToString();
        Vector2 countTs = ImGui.CalcTextSize(countText);
        float pillW = MathF.Max(20f, countTs.X + 10f);
        const float pillH = 15f;
        Vector2 pillMin = new(p1.X - 6f - pillW, cy - pillH * 0.5f);
        Vector2 pillMax = pillMin + new Vector2(pillW, pillH);

        uint pillBg = expanded
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.16f))
            : ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.06f));
        uint pillBd = expanded
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.38f))
            : ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.14f));
        uint pillFg = expanded
            ? ImGui.ColorConvertFloat4ToU32(accent)
            : ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextMuted);

        dl.AddRectFilled(pillMin, pillMax, pillBg, 7.5f);
        dl.AddRect(pillMin, pillMax, pillBd, 7.5f, ImDrawFlags.None, 1f);
        float countFont = ImGui.GetFontSize() * 0.86f;
        Vector2 scaledCountTs = countTs * 0.86f;
        dl.AddText(ImGui.GetFont(), countFont,
            pillMin + new Vector2((pillW - scaledCountTs.X) * 0.5f, (pillH - scaledCountTs.Y) * 0.5f),
            pillFg, countText);

        // Clipped category label between chevron and count pill
        float textLeft = p0.X + 20f;
        float textRight = pillMin.X - 6f;
        if (textRight > textLeft)
        {
            dl.PushClipRect(new Vector2(textLeft, p0.Y), new Vector2(textRight, p1.Y), true);
            Vector2 ts = ImGui.CalcTextSize(title);
            dl.AddText(new Vector2(textLeft, cy - ts.Y * 0.5f), uTitle, title);
            dl.PopClipRect();
        }

        return clicked;
    }

    private static string GetAdaptiveFloatFormat(LiveParamItem p)
    {
        if (p.HasStep && p.StepVal > 0f)
        {
            if (p.StepVal < 0.0001f) return "%.5f";
            if (p.StepVal < 0.001f)  return "%.4f";
            if (p.StepVal < 0.01f)   return "%.3f";
            if (p.StepVal < 0.1f)    return "%.2f";
            return "%.2f";
        }
        return "%.3f";
    }

    private static bool MatchesParamKey(string key, string effectFile, string varName)
        => key.Length == effectFile.Length + 1 + varName.Length
           && key[effectFile.Length] == ':'
           && key.AsSpan(0, effectFile.Length).SequenceEqual(effectFile.AsSpan())
           && key.AsSpan(effectFile.Length + 1).SequenceEqual(varName.AsSpan());

    private void TrackParamDragUndo(string effectFile, LiveParamItem p, ParamValSnap beforeSnap)
    {
        if (ImGui.IsItemActivated())
        {
            _activeDragKey = $"{effectFile}:{p.VarName}";
            _activeDragBefore = beforeSnap;
        }
        if (_activeDragKey.Length > 0 && MatchesParamKey(_activeDragKey, effectFile, p.VarName))
        {
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                ParamValSnap afterSnap = CaptureParam(p);
                if (afterSnap != _activeDragBefore)
                    RecordParamEdit(effectFile, p, _activeDragBefore, afterSnap);
                _activeDragKey = string.Empty;
            }
            else if (ImGui.IsItemDeactivated())
            {
                _activeDragKey = string.Empty;
            }
        }
    }

    private void TrackParamColorEditUndo(string effectFile, LiveParamItem p, ParamValSnap beforeSnap, bool editedNow)
    {
        if (editedNow && !MatchesParamKey(_activeColorKey, effectFile, p.VarName))
        {
            // Flush any previous color param before starting a new one
            FlushPendingColorEditUndo();
            _activeColorKey = $"{effectFile}:{p.VarName}";
            _activeColorEffect = effectFile;
            _activeColorParam = p;
            _activeColorBefore = beforeSnap;
        }
    }

    private void DrawSingleParameter(ReShadeComposerIpc composerIpc, string effectFile, LiveParamItem p, int index)
    {
        ImGui.PushID(index);

        float availW = MathF.Max(100f, ImGui.GetContentRegionAvail().X);
        const float rstW = 20f;

        bool changed = false;
        ParamValSnap beforeSnap = CaptureParam(p);

        if (p.BaseType == 0u) // bool
        {
            bool b = p.I0 != 0;
            if (ImGui.Checkbox($"{p.Label}##v", ref b))
            {
                p.I0 = b ? 1 : 0;
                RecordParamEdit(effectFile, p, beforeSnap, CaptureParam(p));
                composerIpc.RequestSetUniformBool(effectFile, p.VarName, b);
                changed = true;
            }
            ShowParamTooltip(p);
            ImGui.SameLine();
            ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - rstW));
            if (DrawGlassIconButton("##r", new Vector2(rstW, 18f), VectorIconKind.Reset, StudioTheme.AccentComposer, false, true, $"Reset {p.Label} to default"))
            {
                RecordParamEdit(effectFile, p, beforeSnap, beforeSnap, isReset: true);
                composerIpc.RequestResetUniform(effectFile, p.VarName);
                changed = true;
            }
        }
        else
        {
            // Label row + compact Reset vector icon on the right
            ImGui.TextUnformatted(p.Label);
            ShowParamTooltip(p);
            ImGui.SameLine();
            ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - rstW));
            if (DrawGlassIconButton("##r", new Vector2(rstW, 18f), VectorIconKind.Reset, StudioTheme.AccentComposer, false, true, $"Reset {p.Label} to default"))
            {
                RecordParamEdit(effectFile, p, beforeSnap, beforeSnap, isReset: true);
                composerIpc.RequestResetUniform(effectFile, p.VarName);
                changed = true;
            }

            ImGui.SetNextItemWidth(-1f);

            if (p.UiType == 2u && p.Items.Length > 0) // combo / radio
            {
                int cur = Math.Clamp(p.I0, 0, p.Items.Length - 1);
                if (ImGui.Combo("##v", ref cur, p.Items, p.Items.Length))
                {
                    p.I0 = cur;
                    RecordParamEdit(effectFile, p, beforeSnap, CaptureParam(p));
                    composerIpc.RequestSetUniformInt(effectFile, p.VarName, 1, cur, isUint: p.BaseType == 3u);
                    changed = true;
                }
            }
            else if (p.UiType == 3u && p.BaseType == 1u && p.Rows == 3) // RGB color
            {
                var col = new Vector3(p.F0, p.F1, p.F2);
                bool ed = ImGui.ColorEdit3("##v", ref col);
                TrackParamColorEditUndo(effectFile, p, beforeSnap, ed);
                if (ed)
                {
                    p.F0 = col.X; p.F1 = col.Y; p.F2 = col.Z;
                    composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 3, col.X, col.Y, col.Z);
                    changed = true;
                }
            }
            else if (p.UiType == 3u && p.BaseType == 1u && p.Rows == 4) // RGBA color
            {
                var col = new Vector4(p.F0, p.F1, p.F2, p.F3);
                bool ed = ImGui.ColorEdit4("##v", ref col);
                TrackParamColorEditUndo(effectFile, p, beforeSnap, ed);
                if (ed)
                {
                    p.F0 = col.X; p.F1 = col.Y; p.F2 = col.Z; p.F3 = col.W;
                    composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 4, col.X, col.Y, col.Z, col.W);
                    changed = true;
                }
            }
            else if (p.BaseType == 1u) // float / float2..4
            {
                bool validRange = p.HasMin && p.HasMax && p.MaxVal > p.MinVal;
                float speed = p.HasStep && p.StepVal > 0f ? p.StepVal : MathF.Max(0.001f, MathF.Abs(p.MaxVal - p.MinVal) * 0.005f);
                float dragMin = validRange ? p.MinVal : float.MinValue;
                float dragMax = validRange ? p.MaxVal : float.MaxValue;
                string fmt = GetAdaptiveFloatFormat(p);
                bool isInput = (p.UiType == 5u);

                if (p.Rows == 1)
                {
                    float v = p.F0;
                    bool edited = isInput
                        ? ImGui.InputFloat("##v", ref v, speed, speed * 10f, fmt)
                        : ((validRange && p.UiType != 1u)
                            ? StudioTheme.SliderFloatGlass("##v", ref v, p.MinVal, p.MaxVal, fmt, StudioTheme.AccentComposer)
                            : ImGui.DragFloat("##v", ref v, speed, dragMin, dragMax, fmt));
                    if (edited)
                    {
                        if (validRange) v = Math.Clamp(v, p.MinVal, p.MaxVal);
                        p.F0 = v;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 1, v);
                        changed = true;
                    }
                    TrackParamDragUndo(effectFile, p, beforeSnap);
                }
                else if (isInput)
                {
                    int compCount = Math.Clamp(p.Rows, 2, 4);
                    Span<float> vals = [p.F0, p.F1, p.F2, p.F3];
                    const float compGap = 4f;
                    float subW = MathF.Floor((availW - compGap * (compCount - 1)) / compCount);
                    bool anyEdited = false;

                    for (int c = 0; c < compCount; c++)
                    {
                        if (c > 0) ImGui.SameLine(0, compGap);
                        ImGui.SetNextItemWidth(subW);
                        float vc = vals[c];
                        if (ImGui.InputFloat($"##v{c}", ref vc, 0f, 0f, fmt))
                        {
                            if (validRange) vc = Math.Clamp(vc, p.MinVal, p.MaxVal);
                            vals[c] = vc;
                            anyEdited = true;
                        }
                        TrackParamDragUndo(effectFile, p, beforeSnap);
                    }

                    if (anyEdited)
                    {
                        p.F0 = vals[0]; p.F1 = vals[1]; p.F2 = vals[2]; p.F3 = vals[3];
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, compCount, vals[0], vals[1], vals[2], vals[3]);
                        changed = true;
                    }
                }
                else if (p.Rows == 2)
                {
                    var v = new Vector2(p.F0, p.F1);
                    if (ImGui.DragFloat2("##v", ref v, speed, dragMin, dragMax, fmt))
                    {
                        if (validRange) { v.X = Math.Clamp(v.X, p.MinVal, p.MaxVal); v.Y = Math.Clamp(v.Y, p.MinVal, p.MaxVal); }
                        p.F0 = v.X; p.F1 = v.Y;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 2, v.X, v.Y);
                        changed = true;
                    }
                    TrackParamDragUndo(effectFile, p, beforeSnap);
                }
                else if (p.Rows == 3)
                {
                    var v = new Vector3(p.F0, p.F1, p.F2);
                    if (ImGui.DragFloat3("##v", ref v, speed, dragMin, dragMax, fmt))
                    {
                        if (validRange) { v.X = Math.Clamp(v.X, p.MinVal, p.MaxVal); v.Y = Math.Clamp(v.Y, p.MinVal, p.MaxVal); v.Z = Math.Clamp(v.Z, p.MinVal, p.MaxVal); }
                        p.F0 = v.X; p.F1 = v.Y; p.F2 = v.Z;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 3, v.X, v.Y, v.Z);
                        changed = true;
                    }
                    TrackParamDragUndo(effectFile, p, beforeSnap);
                }
                else
                {
                    var v = new Vector4(p.F0, p.F1, p.F2, p.F3);
                    if (ImGui.DragFloat4("##v", ref v, speed, dragMin, dragMax, fmt))
                    {
                        if (validRange)
                        {
                            v.X = Math.Clamp(v.X, p.MinVal, p.MaxVal); v.Y = Math.Clamp(v.Y, p.MinVal, p.MaxVal);
                            v.Z = Math.Clamp(v.Z, p.MinVal, p.MaxVal); v.W = Math.Clamp(v.W, p.MinVal, p.MaxVal);
                        }
                        p.F0 = v.X; p.F1 = v.Y; p.F2 = v.Z; p.F3 = v.W;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 4, v.X, v.Y, v.Z, v.W);
                        changed = true;
                    }
                    TrackParamDragUndo(effectFile, p, beforeSnap);
                }
            }
            else // int / uint (1..4 components)
            {
                bool isUint = p.BaseType == 3u;
                int minI = p.HasMin ? (int)MathF.Round(Math.Clamp(p.MinVal, int.MinValue / 2, int.MaxValue / 2)) : (isUint ? 0 : int.MinValue / 2);
                int maxI = p.HasMax ? (int)MathF.Round(Math.Clamp(p.MaxVal, int.MinValue / 2, int.MaxValue / 2)) : int.MaxValue / 2;
                if (isUint && minI < 0) minI = 0;
                bool validRangeI = p.HasMin && p.HasMax && maxI > minI;
                if (!validRangeI)
                {
                    minI = isUint ? 0 : int.MinValue / 2;
                    maxI = int.MaxValue / 2;
                }
                int stepInt = p.HasStep && p.StepVal >= 1f ? (int)MathF.Round(p.StepVal) : 1;
                float speedI = stepInt;
                bool isInput = (p.UiType == 5u);

                if (p.Rows == 1)
                {
                    int v = p.I0;
                    bool edited = isInput
                        ? ImGui.InputInt("##v", ref v, stepInt, stepInt * 10)
                        : ((validRangeI && p.UiType != 1u)
                            ? StudioTheme.SliderIntGlass("##v", ref v, minI, maxI, StudioTheme.AccentComposer)
                            : ImGui.DragInt("##v", ref v, speedI, minI, maxI));
                    if (edited)
                    {
                        if (validRangeI) v = Math.Clamp(v, minI, maxI);
                        if (isUint && v < 0) v = 0;
                        p.I0 = v;
                        composerIpc.RequestSetUniformInt(effectFile, p.VarName, 1, v, isUint: isUint);
                        changed = true;
                    }
                    TrackParamDragUndo(effectFile, p, beforeSnap);
                }
                else
                {
                    int compCount = Math.Clamp(p.Rows, 2, 4);
                    Span<int> vals = [p.I0, p.I1, p.I2, p.I3];
                    const float compGap = 4f;
                    float subW = MathF.Floor((availW - compGap * (compCount - 1)) / compCount);
                    bool anyEdited = false;

                    for (int c = 0; c < compCount; c++)
                    {
                        if (c > 0) ImGui.SameLine(0, compGap);
                        ImGui.SetNextItemWidth(subW);
                        int vc = vals[c];
                        bool ec = isInput
                            ? ImGui.InputInt($"##v{c}", ref vc, 0, 0)
                            : ImGui.DragInt($"##v{c}", ref vc, speedI, minI, maxI);
                        if (ec)
                        {
                            if (validRangeI) vc = Math.Clamp(vc, minI, maxI);
                            if (isUint && vc < 0) vc = 0;
                            vals[c] = vc;
                            anyEdited = true;
                        }
                        TrackParamDragUndo(effectFile, p, beforeSnap);
                    }

                    if (anyEdited)
                    {
                        p.I0 = vals[0]; p.I1 = vals[1]; p.I2 = vals[2]; p.I3 = vals[3];
                        composerIpc.RequestSetUniformInt(effectFile, p.VarName, compCount, vals[0], vals[1], vals[2], vals[3], isUint);
                        changed = true;
                    }
                }
            }

            ShowParamTooltip(p);
        }

        if (changed)
            _hasUnsavedParamEdits = true;

        ImGui.PopID();
    }

    private static void ShowParamTooltip(LiveParamItem p)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;
        if (!string.IsNullOrWhiteSpace(p.Tooltip))
            ImGui.SetTooltip($"{p.Tooltip}\n({p.VarName})");
        else
            ImGui.SetTooltip(p.VarName);
    }

    private void DrawQuickMixTab(
        ReShadeComposerIpc composerIpc,
        BridgeIpc? lightIpc,
        StudioConfig cfg,
        ColorState colorState,
        string activePresetPath,
        string reshadeBasePath,
        Action saveConfig,
        Action<bool> setCompanionMode)
    {
        ImGui.TextColored(StudioTheme.AccentComposer, "Quick Mix & Safe Copy");
        ImGui.Separator();

        bool comp = cfg.CompanionMode;
        if (ImGui.Checkbox("Companion Mode##pc_comp", ref comp))
        {
            _lastSyncedCompanionMode = comp;
            _mixOpts.IncludeColorStudio = !comp;
            setCompanionMode(comp);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Pauses Lumia ColorStudio (0% GPU) so your external ReShade preset's LUT & color grading stay 100% untouched.");

        ImGui.Spacing();
        ImGui.TextDisabled("Lumia layers for Safe Copy (_Lumia.ini):");

        float halfCol = ImGui.GetCursorPosX() + MathF.Max(92f, ImGui.GetContentRegionAvail().X * 0.50f);

        bool incLight = _mixOpts.IncludeLighting;
        if (ImGui.Checkbox("Lighting", ref incLight)) _mixOpts.IncludeLighting = incLight;
        ImGui.SameLine(); ImGui.SetCursorPosX(halfCol);
        bool incSsgi = _mixOpts.IncludeSsgi;
        if (ImGui.Checkbox("SSGI", ref incSsgi)) _mixOpts.IncludeSsgi = incSsgi;

        bool incDof = _mixOpts.IncludeOpticsDof;
        if (ImGui.Checkbox("Optics DoF", ref incDof)) _mixOpts.IncludeOpticsDof = incDof;
        ImGui.SameLine(); ImGui.SetCursorPosX(halfCol);
        bool incRays = _mixOpts.IncludeGodRays;
        if (ImGui.Checkbox("GodRays", ref incRays)) _mixOpts.IncludeGodRays = incRays;

        bool incStage = _mixOpts.IncludeStageDepth;
        if (ImGui.Checkbox("StageDepth", ref incStage)) _mixOpts.IncludeStageDepth = incStage;
        ImGui.SameLine(); ImGui.SetCursorPosX(halfCol);
        bool incPart = _mixOpts.IncludeParticles;
        if (ImGui.Checkbox("Particles", ref incPart)) _mixOpts.IncludeParticles = incPart;

        bool incCol = _mixOpts.IncludeColorStudio;
        if (ImGui.Checkbox("ColorStudio", ref incCol)) _mixOpts.IncludeColorStudio = incCol;
        ImGui.SameLine(); ImGui.SetCursorPosX(halfCol);
        bool incVert = _mixOpts.IncludeVerticalPreview;
        if (ImGui.Checkbox("Vertical", ref incVert)) _mixOpts.IncludeVerticalPreview = incVert;

        bool cleanConf = _mixOpts.DisableConflictingExternal;
        if (ImGui.Checkbox("Clean KeepUI / DoF / Vertical##pc_clean", ref cleanConf))
            _mixOpts.DisableConflictingExternal = cleanConf;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically removes conflicting external KeepUI, external DoF, and external VerticalPreviewer from the _Lumia.ini copy.");

        ImGui.Spacing();

        long nowQmMs = Environment.TickCount64;
        if (!string.Equals(_quickMixCheckedPath, activePresetPath, StringComparison.OrdinalIgnoreCase)
            || nowQmMs - _quickMixCheckedAtMs > 500)
        {
            _quickMixCheckedPath = activePresetPath;
            _quickMixCheckedAtMs = nowQmMs;
            _quickMixPathExists = !string.IsNullOrWhiteSpace(activePresetPath) && File.Exists(activePresetPath);
        }
        bool canCompose = _quickMixPathExists;
        if (DrawGlassPillButton("##pc_combine", "Combine & Activate (_Lumia.ini)", new Vector2(-1f, 30f),
            VectorIconKind.AutoSort, StudioTheme.AccentComposer, active: canCompose, enabled: canCompose,
            "Saves a non-destructive PresetName_Lumia.ini with optimal layer ordering and immediately switches ReShade to it."))
        {
            _mixOpts.SaveAsSafeCopy = true;
            _mixOpts.NativePreUiEnabled = cfg.EnableNativePreUi;
            if (PresetComposer.TryComposePresetFile(activePresetPath, _mixOpts, out string outPath, out _, out string msg))
            {
                if (!Path.GetFileName(outPath).Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.LastCompanionPresetPath = outPath;
                    saveConfig();
                }
                EnsurePresetListScannedAsync(outPath, reshadeBasePath, force: true);
                if (composerIpc.IsConnected)
                {
                    ResetOrderHistory();
                    _hasUnsavedParamEdits = false;
                    BeginComposerCompiling(composerIpc);
                    composerIpc.RequestSetPreset(outPath);
                    SetToast($"Created & activated {Path.GetFileName(outPath)}!");
                }
                else
                {
                    SetToast(msg);
                }
            }
            else
            {
                SetToast(msg);
            }
        }

        if (lightIpc != null && lightIpc.LiveConflicts != MixMatchConflictFlags.None)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(StudioTheme.StatusAmber, "Live Stack Advisories");
            var c = lightIpc.LiveConflicts;
            if ((c & MixMatchConflictFlags.ExternalKeepUi) != 0)
                ImGui.BulletText("KeepUI / UIMask active alongside Native Pre-UI.");
            if ((c & MixMatchConflictFlags.ExternalDof) != 0)
                ImGui.BulletText("External DoF active alongside Lumia DoF.");
            if ((c & MixMatchConflictFlags.ExternalVerticalPreview) != 0)
                ImGui.BulletText("External VerticalPreviewer active alongside Lumia Vertical.");
            if ((c & MixMatchConflictFlags.ExternalColorAboveLumia) != 0)
                ImGui.BulletText("External Color/LUT runs above Lumia ColorStudio.");
            if ((c & MixMatchConflictFlags.VerticalPreviewNotLast) != 0)
                ImGui.BulletText("Lumia_VerticalPreview is not last (click Auto-Sort).");
        }
    }

    // ========================================================================
    //  LUMIA STUDIO GLASS PRIMITIVES & CRISP VECTOR ICONS
    // ========================================================================
    private enum VectorIconKind
    {
        None,
        Undo,
        Redo,
        Refresh,
        Reload,
        Save,
        AutoSort,
        Reset,
        ChevronUp,
        ChevronDown,
        MoveTop,
        MoveBottom,
        Flask,
    }

    private static bool DrawSegmentedUnderlineTab(string id, string label, Vector2 size, bool active, Vector4 accent)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 3.2f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 5f, maxPos.Y - 2.2f),
                new Vector2(maxPos.X - 5f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary);
        Vector2 ts = ImGui.CalcTextSize(label);
        dl.AddText(origin + new Vector2((size.X - ts.X) * 0.5f, (size.Y - ts.Y) * 0.5f - (active ? 0.5f : 0f)),
            ImGui.ColorConvertFloat4ToU32(fg), label);

        return clicked;
    }

    private static bool DrawGlassIconButton(string id, Vector2 size, VectorIconKind icon, Vector4 accent, bool active, bool enabled, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        var dl = ImGui.GetWindowDrawList();

        ImGui.BeginDisabled(!enabled);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        bool held = ImGui.IsItemActive();
        ImGui.EndDisabled();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 5f, active && enabled, hov && enabled, held && enabled);

        Vector4 fg = !enabled
            ? new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.55f)
            : (active ? accent : (hov ? accent : StudioTheme.UiTextSecondary));
        DrawVectorIcon(dl, icon, origin + size * 0.5f, MathF.Min(size.X, size.Y) * 0.28f, ImGui.ColorConvertFloat4ToU32(fg));

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return enabled && clicked;
    }

    private static bool DrawGlassPillButton(string id, string label, Vector2 size, VectorIconKind icon, Vector4 accent, bool active, bool enabled, string tooltip)
    {
        if (size.X < 0f)
            size.X = MathF.Max(80f, ImGui.GetContentRegionAvail().X);

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        var dl = ImGui.GetWindowDrawList();

        ImGui.BeginDisabled(!enabled);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        bool held = ImGui.IsItemActive();
        ImGui.EndDisabled();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 5.5f, active && enabled, hov && enabled, held && enabled);

        Vector4 fg = !enabled
            ? new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.55f)
            : (active ? accent : (hov ? StudioTheme.UiTextPrimary : StudioTheme.UiTextSecondary));
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 ts = ImGui.CalcTextSize(label);
        float iconW = icon != VectorIconKind.None ? 12f : 0f;
        float gap = icon != VectorIconKind.None ? 5f : 0f;
        float contentW = iconW + gap + ts.X;
        float startX = origin.X + (size.X - contentW) * 0.5f;
        float cy = origin.Y + size.Y * 0.5f;

        if (icon != VectorIconKind.None)
            DrawVectorIcon(dl, icon, new Vector2(startX + 5.5f, cy), 4.6f, uFg);

        dl.AddText(new Vector2(startX + iconW + gap, cy - ts.Y * 0.5f), uFg, label);

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return enabled && clicked;
    }

    private static bool DrawGlassStatusPill(string id, string label, Vector2 size, Vector4 accent, bool active, bool enabled, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        var dl = ImGui.GetWindowDrawList();

        ImGui.BeginDisabled(!enabled);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        bool held = ImGui.IsItemActive();
        ImGui.EndDisabled();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 5.5f, active && enabled, hov && enabled, held && enabled);

        Vector4 fg = !enabled ? new Vector4(0.50f, 0.54f, 0.62f, 0.60f) : accent;
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 ts = ImGui.CalcTextSize(label);
        float contentW = 10f + ts.X;
        float startX = origin.X + (size.X - contentW) * 0.5f;
        float cy = origin.Y + size.Y * 0.5f;

        Vector2 dot = new(startX + 3f, cy);
        if (active && enabled)
            dl.AddCircleFilled(dot, 4.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 12);
        dl.AddCircleFilled(dot, 2.4f, uFg, 12);
        dl.AddText(new Vector2(startX + 10f, cy - ts.Y * 0.5f), uFg, label);

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return enabled && clicked;
    }

    private static void DrawCapsuleBadge(ImDrawListPtr dl, string text, Vector4 accent, float width)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos() + new Vector2(0f, 1.5f);
        const float h = 16f;
        Vector2 p1 = p0 + new Vector2(width, h);

        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.16f)), 8f);
        dl.AddRect(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.52f)), 8f, ImDrawFlags.None, 1f);

        Vector2 ts = ImGui.CalcTextSize(text);
        float scale = ts.X > (width - 6f) ? 0.84f : 0.88f;
        float fontSize = ImGui.GetFontSize() * scale;
        Vector2 scaledTs = ts * scale;
        dl.AddText(ImGui.GetFont(), fontSize, p0 + new Vector2((width - scaledTs.X) * 0.5f, (h - scaledTs.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(accent), text);

        ImGui.Dummy(new Vector2(width, h + 2f));
    }

    private static void DrawVectorIcon(ImDrawListPtr dl, VectorIconKind kind, Vector2 c, float r, uint col)
    {
        float s = MathF.Max(3.6f, r);
        switch (kind)
        {
            case VectorIconKind.Undo:
                dl.PathArcTo(c + new Vector2(0.8f, 1.2f), s * 0.85f, -MathF.PI * 0.92f, MathF.PI * 0.25f, 12);
                dl.PathStroke(col, ImDrawFlags.None, 1.5f);
                dl.AddLine(c + new Vector2(-s * 0.72f, -s * 0.15f), c + new Vector2(-s * 0.72f, -s * 0.82f), col, 1.5f);
                dl.AddLine(c + new Vector2(-s * 0.72f, -s * 0.15f), c + new Vector2(-s * 0.05f, -s * 0.15f), col, 1.5f);
                break;

            case VectorIconKind.Redo:
                dl.PathArcTo(c + new Vector2(-0.8f, 1.2f), s * 0.85f, MathF.PI * 0.75f, MathF.PI * 1.92f, 12);
                dl.PathStroke(col, ImDrawFlags.None, 1.5f);
                dl.AddLine(c + new Vector2(s * 0.72f, -s * 0.15f), c + new Vector2(s * 0.72f, -s * 0.82f), col, 1.5f);
                dl.AddLine(c + new Vector2(s * 0.72f, -s * 0.15f), c + new Vector2(s * 0.05f, -s * 0.15f), col, 1.5f);
                break;

            case VectorIconKind.Refresh:
                StudioTheme.DrawSyncArrowsIcon(dl, c, s * 0.86f, col, 1.45f);
                break;

            case VectorIconKind.Reload:
                StudioTheme.DrawCircularArrowIcon(dl, c, s * 0.84f, col, 1.45f, clockwise: true);
                break;

            case VectorIconKind.Reset:
                StudioTheme.DrawCircularArrowIcon(dl, c, s * 0.84f, col, 1.45f, clockwise: false);
                break;

            case VectorIconKind.Save:
                dl.AddRect(c - new Vector2(s * 0.82f, s * 0.82f), c + new Vector2(s * 0.82f, s * 0.82f), col, 1.2f, ImDrawFlags.None, 1.35f);
                dl.AddRectFilled(c + new Vector2(-s * 0.42f, -s * 0.82f), c + new Vector2(s * 0.30f, -s * 0.25f), col, 0.5f);
                dl.AddRect(c + new Vector2(-s * 0.48f, s * 0.12f), c + new Vector2(s * 0.48f, s * 0.82f), col, 0.5f, ImDrawFlags.None, 1.15f);
                break;

            case VectorIconKind.AutoSort:
                dl.AddLine(c + new Vector2(-s * 0.45f, s * 0.75f), c + new Vector2(-s * 0.45f, -s * 0.75f), col, 1.4f);
                dl.AddLine(c + new Vector2(-s * 0.45f, -s * 0.75f), c + new Vector2(-s * 0.85f, -s * 0.25f), col, 1.4f);
                dl.AddLine(c + new Vector2(-s * 0.45f, -s * 0.75f), c + new Vector2(-s * 0.05f, -s * 0.25f), col, 1.4f);
                dl.AddLine(c + new Vector2(s * 0.45f, -s * 0.75f), c + new Vector2(s * 0.45f, s * 0.75f), col, 1.4f);
                dl.AddLine(c + new Vector2(s * 0.45f, s * 0.75f), c + new Vector2(s * 0.05f, s * 0.25f), col, 1.4f);
                dl.AddLine(c + new Vector2(s * 0.45f, s * 0.75f), c + new Vector2(s * 0.85f, s * 0.25f), col, 1.4f);
                break;

            case VectorIconKind.ChevronUp:
                dl.AddLine(c + new Vector2(-s * 0.70f, s * 0.35f), c + new Vector2(0f, -s * 0.45f), col, 1.5f);
                dl.AddLine(c + new Vector2(0f, -s * 0.45f), c + new Vector2(s * 0.70f, s * 0.35f), col, 1.5f);
                break;

            case VectorIconKind.ChevronDown:
                dl.AddLine(c + new Vector2(-s * 0.70f, -s * 0.35f), c + new Vector2(0f, s * 0.45f), col, 1.5f);
                dl.AddLine(c + new Vector2(0f, s * 0.45f), c + new Vector2(s * 0.70f, -s * 0.35f), col, 1.5f);
                break;

            case VectorIconKind.MoveTop:
                dl.AddLine(c + new Vector2(-s * 0.75f, -s * 0.65f), c + new Vector2(s * 0.75f, -s * 0.65f), col, 1.6f);
                dl.AddLine(c + new Vector2(0f, s * 0.75f), c + new Vector2(0f, -s * 0.35f), col, 1.5f);
                dl.AddLine(c + new Vector2(-s * 0.55f, s * 0.15f), c + new Vector2(0f, -s * 0.38f), col, 1.5f);
                dl.AddLine(c + new Vector2(s * 0.55f, s * 0.15f), c + new Vector2(0f, -s * 0.38f), col, 1.5f);
                break;

            case VectorIconKind.MoveBottom:
                dl.AddLine(c + new Vector2(-s * 0.75f, s * 0.65f), c + new Vector2(s * 0.75f, s * 0.65f), col, 1.6f);
                dl.AddLine(c + new Vector2(0f, -s * 0.75f), c + new Vector2(0f, s * 0.35f), col, 1.5f);
                dl.AddLine(c + new Vector2(-s * 0.55f, -s * 0.15f), c + new Vector2(0f, s * 0.38f), col, 1.5f);
                dl.AddLine(c + new Vector2(s * 0.55f, -s * 0.15f), c + new Vector2(0f, s * 0.38f), col, 1.5f);
                break;

            case VectorIconKind.Flask:
                // Crisp Erlenmeyer flask vector icon (neck + triangular body + liquid meniscus)
                dl.AddLine(c + new Vector2(-s * 0.36f, -s * 0.80f), c + new Vector2(s * 0.36f, -s * 0.80f), col, 1.45f);
                dl.AddLine(c + new Vector2(-s * 0.22f, -s * 0.80f), c + new Vector2(-s * 0.22f, -s * 0.22f), col, 1.35f);
                dl.AddLine(c + new Vector2(s * 0.22f, -s * 0.80f), c + new Vector2(s * 0.22f, -s * 0.22f), col, 1.35f);
                dl.AddLine(c + new Vector2(-s * 0.22f, -s * 0.22f), c + new Vector2(-s * 0.78f, s * 0.74f), col, 1.4f);
                dl.AddLine(c + new Vector2(s * 0.22f, -s * 0.22f), c + new Vector2(s * 0.78f, s * 0.74f), col, 1.4f);
                dl.AddLine(c + new Vector2(-s * 0.78f, s * 0.74f), c + new Vector2(s * 0.78f, s * 0.74f), col, 1.45f);
                dl.AddLine(c + new Vector2(-s * 0.44f, s * 0.30f), c + new Vector2(s * 0.44f, s * 0.30f), col, 1.2f);
                break;
        }
    }

    private LiveTechniqueItem? FindSelectedTechnique(IReadOnlyList<LiveTechniqueItem> techs)
    {
        if (techs.Count == 0) return null;
        if (!string.IsNullOrEmpty(_selectedTechKey))
        {
            for (int i = 0; i < techs.Count; i++)
            {
                if (string.Equals(techs[i].Key, _selectedTechKey, StringComparison.OrdinalIgnoreCase))
                    return techs[i];
            }
        }
        return techs[0];
    }

    private static int ResolveLumiaWorkspace(string techName)
    {
        if (techName.Contains("StudioLight", StringComparison.OrdinalIgnoreCase)
            || techName.Contains("SSGI", StringComparison.OrdinalIgnoreCase)
            || techName.Contains("GodRays", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (techName.Contains("ColorStudio", StringComparison.OrdinalIgnoreCase)
            || techName.Contains("Optics", StringComparison.OrdinalIgnoreCase))
            return 2;
        if (techName.Contains("StageDepth", StringComparison.OrdinalIgnoreCase)
            || techName.Contains("Particles", StringComparison.OrdinalIgnoreCase)
            || techName.Contains("VerticalPreview", StringComparison.OrdinalIgnoreCase))
            return 4;
        return 0;
    }

    private void RequestSwitchPresetFromExplorer(ReShadeComposerIpc composerIpc, StudioConfig cfg, string fullPath, string fileName, Action saveConfig)
    {
        if (_hasUnsavedParamEdits && composerIpc.IsConnected)
        {
            _pendingSwitchPath = fullPath;
            _pendingSwitchName = fileName;
            _openUnsavedModal = true;
            return;
        }

        ExecutePresetSwitch(composerIpc, cfg, fullPath, fileName, saveConfig, saveCurrentFirst: false);
    }

    private void ExecutePresetSwitch(ReShadeComposerIpc composerIpc, StudioConfig cfg, string fullPath, string fileName, Action saveConfig, bool saveCurrentFirst)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return;

        ResetOrderHistory();
        _hasUnsavedParamEdits = false;
        _lastRequestedInspectFx = string.Empty;
        _pendingReinspectFx = string.Empty;
        _pendingSwitchPath = string.Empty;
        _pendingSwitchName = string.Empty;

        if (!fileName.Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase))
        {
            cfg.LastCompanionPresetPath = fullPath;
            saveConfig();
        }
        BeginComposerCompiling(composerIpc);
        composerIpc.RequestSetPreset(fullPath, saveCurrentFirst: saveCurrentFirst);
        SetToast(saveCurrentFirst
            ? $"Saved & switching preset to {fileName}..."
            : $"Switching preset to {fileName}...");
    }

    /// <summary>
    /// Shared Folder-Tree Preset Explorer popup body used by both the Preset Composer tab and the Mini Bar.
    /// </summary>
    private void DrawPresetExplorerComboBody(
        ReShadeComposerIpc composerIpc,
        StudioConfig cfg,
        string activePresetPath,
        string reshadeBasePath,
        Action saveConfig,
        string idPrefix)
    {
        PresetScanSnapshot snap = _scanSnapshot;
        bool scanning = Volatile.Read(ref _presetScanInFlight) != 0;

        _presetPopupJustOpened = ImGui.IsWindowAppearing();
        if (_presetPopupJustOpened)
        {
            ImGui.SetKeyboardFocusHere();
            _presetTreeExpandCmd = 0;
        }

        // Explorer Search + Open Folder bar
        bool hasFilter = !string.IsNullOrEmpty(_presetFilter);
        const float folderBtnW = 54f;
        float clrW = hasFilter ? 24f : 0f;
        float filterW = ImGui.GetContentRegionAvail().X - folderBtnW - clrW - (hasFilter ? 10f : 6f);
        ImGui.SetNextItemWidth(MathF.Max(100f, filterW));
        ImGui.InputTextWithHint($"##{idPrefix}_preset_filter", "Search preset or folder...", ref _presetFilter, 128);
        if (hasFilter)
        {
            ImGui.SameLine(0, 4f);
            if (ImGui.SmallButton($"X##{idPrefix}_clr_pre"))
                _presetFilter = string.Empty;
        }
        ImGui.SameLine(0, 6f);
        if (ImGui.SmallButton($"Folder##{idPrefix}_open_dir"))
        {
            string openDir = !string.IsNullOrWhiteSpace(activePresetPath)
                ? (Path.GetDirectoryName(activePresetPath) ?? reshadeBasePath)
                : reshadeBasePath;
            TryOpenFolderInExplorer(openDir);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Open the active preset's folder in Windows Explorer.");

        string filter = _presetFilter.Trim();
        if (filter.Length == 0 && (snap.Roots.Count > 0 || scanning))
        {
            string statusText = scanning
                ? $"Explorer ({snap.Entries.Count} presets · scanning...)"
                : $"Explorer ({snap.Entries.Count} presets)";
            ImGui.TextDisabled(statusText);
            ImGui.SameLine();
            float expX = ImGui.GetWindowContentRegionMax().X - 92f;
            if (expX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(expX);
            if (ImGui.SmallButton($"+All##{idPrefix}_exp_all"))
                _presetTreeExpandCmd = 1;
            ImGui.SameLine(0, 4f);
            if (ImGui.SmallButton($"-All##{idPrefix}_col_all"))
                _presetTreeExpandCmd = -1;
        }

        ImGui.Separator();

        if (snap.Entries.Count == 0)
        {
            ImGui.TextDisabled(scanning
                ? "Scanning ReShade preset folders in background..."
                : "No .ini presets found in ReShade preset folders.");
        }
        else if (ImGui.BeginChild($"##{idPrefix}_preset_explorer_scroll", new Vector2(0f, 270f), false))
        {
            if (filter.Length > 0)
            {
                int shown = 0;
                foreach (var entry in snap.Entries)
                {
                    if (!entry.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        && !entry.RelativeDir.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isSelected = !string.IsNullOrWhiteSpace(activePresetPath)
                        && string.Equals(entry.FullPath, activePresetPath, StringComparison.OrdinalIgnoreCase);
                    string label = string.IsNullOrEmpty(entry.RelativeDir)
                        ? entry.FileName
                        : $"{entry.FileName}   [{entry.RelativeDir}]";

                    if (ImGui.Selectable($"{label}##{idPrefix}_{entry.FullPath}", isSelected))
                    {
                        RequestSwitchPresetFromExplorer(composerIpc, cfg, entry.FullPath, entry.FileName, saveConfig);
                        ImGui.CloseCurrentPopup();
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(entry.FullPath);
                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                    shown++;
                }

                if (shown == 0)
                    ImGui.TextDisabled("No presets or folders match search.");
            }
            else
            {
                foreach (var root in snap.Roots)
                {
                    DrawPresetTreeNode(composerIpc, cfg, root, activePresetPath, isRoot: true, saveConfig);
                }
                _presetTreeExpandCmd = 0;
            }
        }
        ImGui.EndChild();
    }

    /// <summary>
    /// Compact Quick Preset Composer strip (&lt; Previous | Folder-Tree Explorer Dropdown | &gt; Next)
    /// for the floating Mini Bar. Polls live Bridge snapshots so the displayed preset always matches ReShade.
    /// </summary>
    public void DrawMiniBarPresetSelector(
        ReShadeComposerIpc? composerIpc,
        StudioConfig cfg,
        string reshadeBasePath,
        float totalWidth,
        Action saveConfig)
    {
        if (composerIpc != null)
        {
            if (!_requestedInitialRefresh)
            {
                _requestedInitialRefresh = true;
                composerIpc.RequestRefresh();
            }
            composerIpc.PollSnapshot();
        }

        bool isCompanion = cfg.CompanionMode;
        bool isConnected = composerIpc != null && composerIpc.IsConnected;
        string activePresetPath = isConnected
            ? composerIpc!.CurrentPresetPath
            : (!string.IsNullOrWhiteSpace(cfg.LastCompanionPresetPath) ? cfg.LastCompanionPresetPath : string.Empty);
        if (string.IsNullOrWhiteSpace(activePresetPath) && !string.IsNullOrWhiteSpace(reshadeBasePath))
            activePresetPath = GetCachedFallbackPresetPath(reshadeBasePath);

        if (isCompanion)
            EnsurePresetListScannedAsync(activePresetPath, reshadeBasePath, force: false);

        var entries = _scanSnapshot.Entries;
        int curIdx = -1;
        if (!string.IsNullOrWhiteSpace(activePresetPath) && entries.Count > 0)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].FullPath, activePresetPath, StringComparison.OrdinalIgnoreCase))
                {
                    curIdx = i;
                    break;
                }
            }
        }

        const float navBtnW = 24f;
        const float rowH = 24f;
        const float gap = 4f;
        float comboW = MathF.Max(120f, totalWidth - (navBtnW * 2f + gap * 2f));
        bool canStep = isCompanion && isConnected && entries.Count > 1;
        bool canOpen = isCompanion && isConnected;

        // Previous (<) button
        ImGui.BeginDisabled(!canStep);
        if (ImGui.Button("<##mb_preset_prev", new Vector2(navBtnW, rowH)) && entries.Count > 0)
        {
            int nextIdx = curIdx <= 0 ? entries.Count - 1 : curIdx - 1;
            var target = entries[nextIdx];
            ExecutePresetSwitch(composerIpc!, cfg, target.FullPath, target.FileName, saveConfig, saveCurrentFirst: false);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (!isCompanion)
                ImGui.SetTooltip("Switch to Companion Mode to step through external presets.");
            else if (!isConnected)
                ImGui.SetTooltip("Waiting for ReShade 6 Bridge connection.");
            else if (entries.Count <= 1)
                ImGui.SetTooltip("No other .ini presets found in the active folder.");
            else
            {
                int prevIdx = curIdx <= 0 ? entries.Count - 1 : curIdx - 1;
                ImGui.SetTooltip($"Previous Preset ({prevIdx + 1}/{entries.Count}):\n{entries[prevIdx].FileName}");
            }
        }

        ImGui.SameLine(0, gap);

        // Quick Preset Folder-Tree Explorer Dropdown (identical to Preset Composer tab)
        string previewLabel = !isCompanion
            ? "All-in-One (Lumia Master)"
            : (!string.IsNullOrWhiteSpace(activePresetPath)
                ? FormatActivePresetDisplay(activePresetPath)
                : (Volatile.Read(ref _presetScanInFlight) != 0 ? "Scanning presets..." : "(Select Preset...)"));

        float popupW = MathF.Max(360f, comboW);
        ImGui.BeginDisabled(!canOpen);
        ImGui.SetNextItemWidth(comboW);
        ImGui.SetNextWindowSizeConstraints(new Vector2(popupW, 220f), new Vector2(popupW, 440f));
        if (ImGui.BeginCombo("##mb_preset_dd", previewLabel, ImGuiComboFlags.HeightLargest))
        {
            DrawPresetExplorerComboBody(composerIpc!, cfg, activePresetPath, reshadeBasePath, saveConfig, "mb");
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (!isCompanion)
                ImGui.SetTooltip("Quick Preset Composer is locked in All-in-One Studio mode.\nClick 'Companion' on the left to unlock.");
            else if (!isConnected)
                ImGui.SetTooltip("Waiting for ReShade 6 Bridge connection.");
            else
                ImGui.SetTooltip($"Active ReShade Preset:\n{activePresetPath}\nClick to open Folder-Tree Explorer or use < / > buttons.");
        }

        ImGui.SameLine(0, gap);

        // Next (>) button
        ImGui.BeginDisabled(!canStep);
        if (ImGui.Button(">##mb_preset_next", new Vector2(navBtnW, rowH)) && entries.Count > 0)
        {
            int nextIdx = (curIdx < 0 || curIdx + 1 >= entries.Count) ? 0 : curIdx + 1;
            var target = entries[nextIdx];
            ExecutePresetSwitch(composerIpc!, cfg, target.FullPath, target.FileName, saveConfig, saveCurrentFirst: false);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (!isCompanion)
                ImGui.SetTooltip("Switch to Companion Mode to step through external presets.");
            else if (!isConnected)
                ImGui.SetTooltip("Waiting for ReShade 6 Bridge connection.");
            else if (entries.Count <= 1)
                ImGui.SetTooltip("No other .ini presets found in the active folder.");
            else
            {
                int nextIdx = (curIdx < 0 || curIdx + 1 >= entries.Count) ? 0 : curIdx + 1;
                ImGui.SetTooltip($"Next Preset ({nextIdx + 1}/{entries.Count}):\n{entries[nextIdx].FileName}");
            }
        }
    }

    private string FormatActivePresetDisplay(string activePresetPath)
    {
        if (string.IsNullOrWhiteSpace(activePresetPath))
            return "(No Active Preset Detected)";
        string fileName = Path.GetFileName(activePresetPath);
        string? dir = Path.GetDirectoryName(activePresetPath);
        string folder = string.IsNullOrEmpty(dir) ? string.Empty : Path.GetFileName(dir);
        return string.IsNullOrEmpty(folder) ? fileName : $"{folder} / {fileName}";
    }

    private void DrawPresetTreeNode(ReShadeComposerIpc composerIpc, StudioConfig cfg, PresetTreeNode node, string activePresetPath, bool isRoot, Action saveConfig)
    {
        if (node.TotalFileCount == 0)
            return;

        if (_presetTreeExpandCmd != 0)
            ImGui.SetNextItemOpen(_presetTreeExpandCmd > 0, ImGuiCond.Always);
        else if (_presetPopupJustOpened)
        {
            string dirPrefix = node.FullDir.EndsWith(Path.DirectorySeparatorChar)
                ? node.FullDir
                : node.FullDir + Path.DirectorySeparatorChar;
            bool containsActive = !string.IsNullOrWhiteSpace(activePresetPath)
                && activePresetPath.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase);
            if (isRoot || containsActive)
                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
        }

        ImGui.PushStyleColor(ImGuiCol.Text, isRoot ? StudioTheme.AccentComposer : StudioTheme.AdaptText(new Vector4(0.92f, 0.80f, 0.56f, 1f)));
        bool open = ImGui.TreeNodeEx($"[{node.Name}] ({node.TotalFileCount})##dir_{node.FullDir}", ImGuiTreeNodeFlags.SpanAvailWidth);
        ImGui.PopStyleColor();

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(node.FullDir);

        if (open)
        {
            foreach (var child in node.Children)
                DrawPresetTreeNode(composerIpc, cfg, child, activePresetPath, isRoot: false, saveConfig);

            foreach (var file in node.Files)
            {
                bool isSelected = !string.IsNullOrWhiteSpace(activePresetPath)
                    && string.Equals(file.FullPath, activePresetPath, StringComparison.OrdinalIgnoreCase);
                if (isSelected)
                    ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AccentColor);
                if (ImGui.Selectable($"  {file.FileName}##{file.FullPath}", isSelected))
                {
                    RequestSwitchPresetFromExplorer(composerIpc, cfg, file.FullPath, file.FileName, saveConfig);
                    ImGui.CloseCurrentPopup();
                }
                if (isSelected)
                {
                    ImGui.PopStyleColor();
                    ImGui.SetItemDefaultFocus();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(file.FullPath);
            }

            ImGui.TreePop();
        }
    }

    private static void TryOpenFolderInExplorer(string dir)
    {
        SafeShellHelper.TryOpenDirectory(dir, createIfMissing: false, out _);
    }

    // ========================================================================
    //  ASYNC ZERO-STUTTER BACKGROUND PRESET SCANNER
    // ========================================================================
    private void EnsurePresetListScannedAsync(string activePresetPath, string reshadeBasePath, bool force)
    {
        if (_disposed)
            return;

        string activeDir = !string.IsNullOrWhiteSpace(activePresetPath)
            ? (Path.GetDirectoryName(activePresetPath) ?? string.Empty)
            : string.Empty;

        long now = Environment.TickCount64;
        if (!force
            && _scanSnapshot.Entries.Count > 0
            && string.Equals(activeDir, _lastScannedDir, StringComparison.OrdinalIgnoreCase)
            && (now - _lastPresetScanMs) < 15000)
            return;

        if (!force && Volatile.Read(ref _presetScanInFlight) != 0)
            return;

        _lastScannedDir = activeDir;
        _lastPresetScanMs = now;

        // Cancel any previous scan cleanly and start a new background Task.Run
        try { _presetScanCts?.Cancel(); } catch { }
        try { _presetScanCts?.Dispose(); } catch { }
        var cts = new CancellationTokenSource();
        _presetScanCts = cts;
        CancellationToken ct = cts.Token;
        int myGen = Interlocked.Increment(ref _presetScanGeneration);
        Interlocked.Exchange(ref _presetScanInFlight, 1);

        string baseCopy = reshadeBasePath;
        string activeDirCopy = activeDir;

        _ = Task.Run(() =>
        {
            try
            {
                PresetScanSnapshot built = BuildPresetScanSnapshot(activeDirCopy, baseCopy, ct);
                if (!ct.IsCancellationRequested && !_disposed && Volatile.Read(ref _presetScanGeneration) == myGen)
                {
                    _scanSnapshot = built;
                }
            }
            catch (OperationCanceledException) { }
            catch { }
            finally
            {
                if (Volatile.Read(ref _presetScanGeneration) == myGen)
                    Interlocked.Exchange(ref _presetScanInFlight, 0);
            }
        }, ct);
    }

    private static PresetScanSnapshot BuildPresetScanSnapshot(string activeDir, string reshadeBasePath, CancellationToken ct)
    {
        var roots = new List<PresetTreeNode>();
        var entries = new List<PresetFileEntry>();
        var candidateRoots = new List<string>();

        void AddRoot(string? p)
        {
            if (string.IsNullOrWhiteSpace(p) || !Directory.Exists(p))
                return;
            string full = Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!candidateRoots.Any(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase)))
                candidateRoots.Add(full);
        }

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath))
        {
            string[] commonSubs = ["reshade-presets", "gshade-presets", "Presets"];
            foreach (string sub in commonSubs)
                AddRoot(Path.Combine(reshadeBasePath, sub));
        }

        if (!string.IsNullOrWhiteSpace(activeDir) && Directory.Exists(activeDir))
        {
            string fullActiveDir = Path.GetFullPath(activeDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bool insideExisting = candidateRoots.Any(r =>
                fullActiveDir.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                fullActiveDir.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (!insideExisting)
                AddRoot(fullActiveDir);
        }

        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int maxFiles = 8192;

        foreach (string rootDir in candidateRoots)
        {
            ct.ThrowIfCancellationRequested();
            var rootNode = new PresetTreeNode
            {
                Name = Path.GetFileName(rootDir),
                FullDir = rootDir,
            };

            try
            {
                foreach (string file in Directory.EnumerateFiles(rootDir, "*.ini", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    if (entries.Count >= maxFiles)
                        break;

                    string name = Path.GetFileName(file);
                    if (name.Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("GShade.ini", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!seenFiles.Add(file))
                        continue;

                    string fileDir = Path.GetDirectoryName(file) ?? rootDir;
                    string relDir = Path.GetRelativePath(rootDir, fileDir);
                    if (relDir == ".") relDir = string.Empty;

                    string displayRel = string.IsNullOrEmpty(relDir)
                        ? rootNode.Name
                        : Path.Combine(rootNode.Name, relDir);

                    var entry = new PresetFileEntry(file, name, displayRel);
                    entries.Add(entry);
                    InsertIntoTree(rootNode, relDir, entry);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            SortAndCountTree(rootNode);
            if (rootNode.TotalFileCount > 0)
                roots.Add(rootNode);
        }

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath) && entries.Count < maxFiles)
        {
            ct.ThrowIfCancellationRequested();
            string baseFull = Path.GetFullPath(reshadeBasePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var baseNode = new PresetTreeNode { Name = "ReShade Root", FullDir = baseFull };
            try
            {
                foreach (string file in Directory.EnumerateFiles(baseFull, "*.ini", SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(file);
                    if (name.Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("GShade.ini", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!seenFiles.Add(file))
                        continue;
                    var entry = new PresetFileEntry(file, name, "ReShade Root");
                    entries.Add(entry);
                    baseNode.Files.Add(entry);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            SortAndCountTree(baseNode);
            if (baseNode.TotalFileCount > 0)
                roots.Add(baseNode);
        }

        entries.Sort((a, b) => string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase));
        return new PresetScanSnapshot(roots, entries);
    }

    private static void InsertIntoTree(PresetTreeNode root, string relDir, PresetFileEntry entry)
    {
        if (string.IsNullOrEmpty(relDir))
        {
            root.Files.Add(entry);
            return;
        }

        string[] parts = relDir.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        PresetTreeNode cur = root;
        string curDir = root.FullDir;
        foreach (string part in parts)
        {
            curDir = Path.Combine(curDir, part);
            PresetTreeNode? next = null;
            for (int i = 0; i < cur.Children.Count; i++)
            {
                if (string.Equals(cur.Children[i].Name, part, StringComparison.OrdinalIgnoreCase))
                {
                    next = cur.Children[i];
                    break;
                }
            }
            if (next == null)
            {
                next = new PresetTreeNode { Name = part, FullDir = curDir };
                cur.Children.Add(next);
            }
            cur = next;
        }
        cur.Files.Add(entry);
    }

    private static int SortAndCountTree(PresetTreeNode node)
    {
        node.Children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        node.Files.Sort((a, b) => string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase));
        int total = node.Files.Count;
        foreach (var child in node.Children)
            total += SortAndCountTree(child);
        node.TotalFileCount = total;
        return total;
    }

    private void SetToast(string message)
    {
        long now = Environment.TickCount64;
        _statusToast = message;
        _statusToastShownAtMs = now;
        _statusToastUntilMs = now + 3000;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _presetScanCts?.Cancel(); } catch { }
        try { _presetScanCts?.Dispose(); } catch { }
        _presetScanCts = null;
    }
}
