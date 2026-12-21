using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Dedicated Dual-Pane ReShade 6 Preset Composer workspace (Option 1 — Studio Command Strip).
/// Matches Lumia Studio's Obsidian Glass design language: glass command strip with custom vector icons,
/// capsule LUMIA/EXT badges, drag-and-drop insertion line, segmented underline tabs, and glass sliders.
/// </summary>
public sealed class PresetComposerView
{
    private const string DragDropPayloadType = "LUMIA_COMP_TECH";

    private readonly PresetComposeOptions _mixOpts = new();
    private string _techFilter = string.Empty;
    private string _presetFilter = string.Empty;
    private string _paramFilter = string.Empty;
    private bool _activeOnly = false;
    private int _rightSubTab = 0; // 0 = Inspector, 1 = Quick Mix
    private string _selectedTechKey = string.Empty;
    private string _lastRequestedInspectFx = string.Empty;
    private bool _hasUnsavedParamEdits = false;
    private string _statusToast = string.Empty;
    private long _statusToastUntilMs = 0;

    private readonly record struct PresetFileEntry(string FullPath, string FileName, string RelativeDir);

    private sealed class PresetTreeNode
    {
        public string Name { get; init; } = string.Empty;
        public string FullDir { get; init; } = string.Empty;
        public List<PresetTreeNode> Children { get; } = [];
        public List<PresetFileEntry> Files { get; } = [];
        public int TotalFileCount { get; set; }
    }

    private readonly List<PresetTreeNode> _presetRoots = [];
    private readonly List<PresetFileEntry> _presetEntries = [];
    private int _presetTreeExpandCmd = 0; // 1 = expand all, -1 = collapse all
    private bool _presetPopupJustOpened = false;
    private string _lastScannedDir = string.Empty;
    private long _lastPresetScanMs = 0;
    private bool _requestedInitialRefresh = false;

    // Cached filtered technique indices for zero-allocation viewport-virtualized scrolling
    private readonly List<int> _filteredTechIndices = [];
    private uint _cachedFilterSnapVersion = uint.MaxValue;
    private bool _cachedFilterActiveOnly = false;
    private string _cachedFilterQuery = string.Empty;
    private int _cachedActiveTechCount = 0;

    private enum ComposerHistoryKind { Order, TechToggle, ParamEdit }

    private readonly record struct ParamValSnap(
        float F0, float F1, float F2, float F3,
        int I0, int I1, int I2, int I3);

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
    }

    private const int MaxComposerHistory = 100;
    private readonly List<ComposerHistoryEntry> _undoStack = [];
    private readonly List<ComposerHistoryEntry> _redoStack = [];
    private string _activeDragKey = string.Empty;
    private ParamValSnap _activeDragBefore;
    private string _lastTrackedPresetPath = string.Empty;

    private void PushHistory(ComposerHistoryEntry entry)
    {
        if (_undoStack.Count >= MaxComposerHistory)
            _undoStack.RemoveAt(0);
        _undoStack.Add(entry);
        _redoStack.Clear();
    }

    private void RecordOrderMutation(string desc = "technique order")
        => PushHistory(new ComposerHistoryEntry { Kind = ComposerHistoryKind.Order, Description = desc });

    private void RecordTechToggle(string name, int index, bool beforeEnabled, bool afterEnabled)
        => PushHistory(new ComposerHistoryEntry
        {
            Kind = ComposerHistoryKind.TechToggle,
            Description = $"{(afterEnabled ? "Enable" : "Disable")} {name}",
            TechName = name,
            TechIndex = index,
            BeforeEnabled = beforeEnabled,
            AfterEnabled = afterEnabled,
        });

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

    private static ParamValSnap CaptureParam(LiveParamItem p)
        => new(p.F0, p.F1, p.F2, p.F3, p.I0, p.I1, p.I2, p.I3);

    private void ResetOrderHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _activeDragKey = string.Empty;
    }

    private void ApplyParamSnap(ReShadeComposerIpc composerIpc, ComposerHistoryEntry e, ParamValSnap val)
    {
        if (e.BaseType == 0u)
            composerIpc.RequestSetUniformBool(e.EffectFile, e.VarName, val.I0 != 0);
        else if (e.BaseType == 1u)
            composerIpc.RequestSetUniformFloat(e.EffectFile, e.VarName, e.Rows, val.F0, val.F1, val.F2, val.F3);
        else
            composerIpc.RequestSetUniformInt(e.EffectFile, e.VarName, e.Rows, val.I0, val.I1, val.I2, val.I3, isUint: e.BaseType == 3u);

        if (string.Equals(composerIpc.InspectedEffectFile, e.EffectFile, StringComparison.OrdinalIgnoreCase))
        {
            var parms = composerIpc.Parameters;
            for (int i = 0; i < parms.Count; i++)
            {
                if (string.Equals(parms[i].VarName, e.VarName, StringComparison.Ordinal))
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
                break;
            case ComposerHistoryKind.TechToggle:
                composerIpc.RequestSetTechniqueState(entry.TechName, entry.TechIndex, entry.BeforeEnabled);
                break;
            case ComposerHistoryKind.ParamEdit:
                ApplyParamSnap(composerIpc, entry, entry.Before);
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
                break;
            case ComposerHistoryKind.TechToggle:
                composerIpc.RequestSetTechniqueState(entry.TechName, entry.TechIndex, entry.AfterEnabled);
                break;
            case ComposerHistoryKind.ParamEdit:
                if (entry.IsReset)
                    composerIpc.RequestResetUniform(entry.EffectFile, entry.VarName);
                else
                    ApplyParamSnap(composerIpc, entry, entry.After);
                break;
        }
        SetToast($"Redo: {entry.Description}");
    }

    public void OnEnteredWorkspace(ReShadeComposerIpc? composerIpc)
    {
        _requestedInitialRefresh = false;
        _lastRequestedInspectFx = string.Empty;
        composerIpc?.RequestRefresh();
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
        Action drawBridgeStatusBar)
    {
        if (composerIpc == null)
        {
            ImGui.TextColored(StudioTheme.StatusRed, "Preset Composer IPC is not initialized.");
            return;
        }

        if (!_requestedInitialRefresh)
        {
            _requestedInitialRefresh = true;
            composerIpc.RequestRefresh();
        }

        composerIpc.PollSnapshot();
        composerIpc.PollParamSnapshot();

        string activePresetPath = composerIpc.CurrentPresetPath;
        if (string.IsNullOrWhiteSpace(activePresetPath) && !string.IsNullOrWhiteSpace(reshadeBasePath))
            PresetComposer.TryDetectActivePresetPath(reshadeBasePath, out activePresetPath, out _);

        if (!string.Equals(activePresetPath, _lastTrackedPresetPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastTrackedPresetPath = activePresetPath;
            _hasUnsavedParamEdits = false;
            _lastRequestedInspectFx = string.Empty;
            ResetOrderHistory();
        }

        EnsurePresetListScanned(activePresetPath, reshadeBasePath, force: false);

        drawBridgeStatusBar();
        ImGui.Spacing();

        DrawTopCommandStrip(composerIpc, cfg, activePresetPath, reshadeBasePath, saveConfig);

        if (!string.IsNullOrEmpty(_statusToast) && Environment.TickCount64 < _statusToastUntilMs)
        {
            ImGui.TextColored(StudioTheme.StatusGreen, _statusToast);
        }

        ImGui.Spacing();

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
    }

    // ========================================================================
    //  TOP PRESET BAR + LUMIA GLASS COMMAND STRIP (OPTION 1)
    // ========================================================================
    private void DrawTopCommandStrip(ReShadeComposerIpc composerIpc, StudioConfig cfg, string activePresetPath, string reshadeBasePath, Action saveConfig)
    {
        float availW = MathF.Max(260f, ImGui.GetContentRegionAvail().X);
        string activeName = FormatActivePresetDisplay(activePresetPath);

        // Row 1: Preset Explorer combo + Glass Refresh icon button
        const float refreshW = 28f;
        float comboW = MathF.Max(160f, availW - refreshW - 6f);
        ImGui.SetNextItemWidth(comboW);
        ImGui.SetNextWindowSizeConstraints(new Vector2(MathF.Max(360f, comboW), 220f), new Vector2(560f, 440f));
        if (ImGui.BeginCombo("##pc_preset_combo", activeName, ImGuiComboFlags.HeightLargest))
        {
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
            ImGui.InputTextWithHint("##pc_preset_filter", "Search preset or folder...", ref _presetFilter, 128);
            if (hasFilter)
            {
                ImGui.SameLine(0, 4f);
                if (ImGui.SmallButton("X##pc_clr_pre"))
                    _presetFilter = string.Empty;
            }
            ImGui.SameLine(0, 6f);
            if (ImGui.SmallButton("Folder##pc_open_dir"))
            {
                string openDir = !string.IsNullOrWhiteSpace(activePresetPath)
                    ? (Path.GetDirectoryName(activePresetPath) ?? reshadeBasePath)
                    : reshadeBasePath;
                TryOpenFolderInExplorer(openDir);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open the active preset's folder in Windows Explorer.");

            string filter = _presetFilter.Trim();
            if (filter.Length == 0 && _presetRoots.Count > 0)
            {
                ImGui.TextDisabled($"Explorer ({_presetEntries.Count} presets)");
                ImGui.SameLine();
                float expX = ImGui.GetWindowContentRegionMax().X - 92f;
                if (expX > ImGui.GetCursorPosX())
                    ImGui.SetCursorPosX(expX);
                if (ImGui.SmallButton("+All##pc_exp_all"))
                    _presetTreeExpandCmd = 1;
                ImGui.SameLine(0, 4f);
                if (ImGui.SmallButton("-All##pc_col_all"))
                    _presetTreeExpandCmd = -1;
            }

            ImGui.Separator();

            if (_presetEntries.Count == 0)
            {
                ImGui.TextDisabled("No .ini presets found in ReShade preset folders.");
            }
            else if (ImGui.BeginChild("##pc_preset_explorer_scroll", new Vector2(0f, 270f), false))
            {
                if (filter.Length > 0)
                {
                    int shown = 0;
                    foreach (var entry in _presetEntries)
                    {
                        if (!entry.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            && !entry.RelativeDir.Contains(filter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        bool isSelected = !string.IsNullOrWhiteSpace(activePresetPath)
                            && string.Equals(entry.FullPath, activePresetPath, StringComparison.OrdinalIgnoreCase);
                        string label = string.IsNullOrEmpty(entry.RelativeDir)
                            ? entry.FileName
                            : $"{entry.FileName}   [{entry.RelativeDir}]";

                        if (ImGui.Selectable($"{label}##{entry.FullPath}", isSelected))
                        {
                            SelectPresetFromExplorer(composerIpc, cfg, entry.FullPath, entry.FileName, saveConfig);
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
                    foreach (var root in _presetRoots)
                    {
                        DrawPresetTreeNode(composerIpc, cfg, root, activePresetPath, isRoot: true, saveConfig);
                    }
                    _presetTreeExpandCmd = 0;
                }
            }
            ImGui.EndChild();

            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(activePresetPath))
            ImGui.SetTooltip($"Active ReShade Preset:\n{activePresetPath}");

        ImGui.SameLine(0, 6f);
        if (DrawGlassIconButton("##pc_refresh", new Vector2(refreshW, 24f), VectorIconKind.Refresh, StudioTheme.AccentComposer, false, true,
            "Refresh live techniques, parameters & rescan preset folders."))
        {
            EnsurePresetListScanned(activePresetPath, reshadeBasePath, force: true);
            _lastRequestedInspectFx = string.Empty;
            composerIpc.RequestRefresh();
            SetToast("Refreshed live ReShade stack.");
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

        // Save glass pill (highlights amber when unsaved edits exist)
        ImGui.SameLine(0, 5f);
        string saveLabel = _hasUnsavedParamEdits ? "Save*" : "Save";
        if (DrawGlassPillButton("##pc_save", saveLabel, new Vector2(68f, 24f), VectorIconKind.Save,
            _hasUnsavedParamEdits ? StudioTheme.StatusAmber : StudioTheme.AccentSettings,
            active: _hasUnsavedParamEdits, enabled: connected,
            "Save current technique states, order, and edited parameters to the active .ini preset."))
        {
            _hasUnsavedParamEdits = false;
            composerIpc.RequestSavePreset();
            SetToast("Saved current ReShade preset.");
        }

        // Reload FX icon button
        ImGui.SameLine(0, 5f);
        if (DrawGlassIconButton("##pc_reload", new Vector2(28f, 24f), VectorIconKind.Reload, StudioTheme.AccentSettings, false, connected,
            "Reload all ReShade effects cleanly without opening ReShade Home."))
        {
            ResetOrderHistory();
            _lastRequestedInspectFx = string.Empty;
            composerIpc.RequestReloadAll();
            SetToast("Triggered ReShade effect reload...");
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
            "Global ReShade Effects toggle (synced live with ReShade Shift+F3 hotkey)."))
        {
            composerIpc.RequestSetEffectsState(!fxOn);
            SetToast(fxOn ? "Paused all ReShade effects." : "Resumed ReShade effects.");
        }

        ImGui.SetCursorScreenPos(new Vector2(stripMin.X, stripMax.Y + 2f));
        if (!connected)
            ImGui.TextColored(StudioTheme.StatusAmber, "Waiting for ReShade 6 Bridge...");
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
                        RecordTechToggle(item.Name, item.Index, item.Enabled, enabled);
                        composerIpc.RequestSetTechniqueState(item.Name, item.Index, enabled);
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
                            RecordTechToggle(item.Name, item.Index, item.Enabled, !item.Enabled);
                            composerIpc.RequestSetTechniqueState(item.Name, item.Index, !item.Enabled);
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

                    ImGui.SameLine(0, 3f);
                    if (DrawGlassIconButton("##up", new Vector2(moveBtnW, 19f), VectorIconKind.ChevronUp, StudioTheme.AccentComposer, false, item.Index > 0, "Move up"))
                    {
                        RecordOrderMutation($"Move {item.Name} up");
                        composerIpc.RequestMoveTechnique(item.Index, -1);
                    }

                    ImGui.SameLine(0, 2f);
                    if (DrawGlassIconButton("##dn", new Vector2(moveBtnW, 19f), VectorIconKind.ChevronDown, StudioTheme.AccentComposer, false, item.Index < techs.Count - 1, "Move down"))
                    {
                        RecordOrderMutation($"Move {item.Name} down");
                        composerIpc.RequestMoveTechnique(item.Index, +1);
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
            RecordTechToggle(s.Name, s.Index, s.Enabled, !s.Enabled);
            composerIpc.RequestSetTechniqueState(s.Name, s.Index, !s.Enabled);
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

        if (DrawGlassIconButton("##pc_sel_top", new Vector2(btnW, 22f), VectorIconKind.MoveTop, cardAcc, false, s.Index > 0, "Move to Top (#1)"))
        {
            RecordOrderMutation($"Move {s.Name} to Top");
            composerIpc.RequestReorderTechnique(s.Index, 0);
            SetToast($"Moved {s.Name} to top (#1).");
        }
        ImGui.SameLine(0, 4f);
        if (DrawGlassIconButton("##pc_sel_up", new Vector2(btnW, 22f), VectorIconKind.ChevronUp, cardAcc, false, s.Index > 0, "Move Up"))
        {
            RecordOrderMutation($"Move {s.Name} up");
            composerIpc.RequestMoveTechnique(s.Index, -1);
        }
        ImGui.SameLine(0, 4f);
        if (DrawGlassIconButton("##pc_sel_dn", new Vector2(btnW, 22f), VectorIconKind.ChevronDown, cardAcc, false, s.Index < totalCount - 1, "Move Down"))
        {
            RecordOrderMutation($"Move {s.Name} down");
            composerIpc.RequestMoveTechnique(s.Index, +1);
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
            if (DrawGlassPillButton("##pc_dis_perf", "Disable Performance Mode & Reload", new Vector2(-1f, 26f), VectorIconKind.Reload, StudioTheme.StatusAmber, active: true, enabled: true, "Turns off ReShade Performance Mode and reloads effects so sliders become editable."))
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
                : $"No editable uniform parameters found in {s.EffectFile}.");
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
        if (DrawGlassIconButton("##pc_rst_all", new Vector2(resetAllW, 22f), VectorIconKind.Reset, StudioTheme.AccentComposer, false, true,
            $"Reset all parameters in {s.EffectFile} to their default values."))
        {
            composerIpc.RequestResetAllUniforms(s.EffectFile);
            _hasUnsavedParamEdits = true;
            SetToast($"Reset all parameters in {s.EffectFile}.");
        }

        if (composerIpc.TotalUniformsFound > parms.Count)
            ImGui.TextDisabled($"Showing first {parms.Count} of {composerIpc.TotalUniformsFound} parameters.");

        ImGui.Separator();

        string pf = _paramFilter.Trim();
        string lastCategory = string.Empty;

        if (ImGui.BeginChild("##pc_param_scroll", Vector2.Zero, false))
        {
            int shown = 0;
            for (int i = 0; i < parms.Count; i++)
            {
                LiveParamItem p = parms[i];
                if (pf.Length > 0
                    && !p.Label.Contains(pf, StringComparison.OrdinalIgnoreCase)
                    && !p.VarName.Contains(pf, StringComparison.OrdinalIgnoreCase)
                    && !p.Category.Contains(pf, StringComparison.OrdinalIgnoreCase))
                    continue;

                shown++;

                if (!string.IsNullOrEmpty(p.Category)
                    && !string.Equals(p.Category, lastCategory, StringComparison.OrdinalIgnoreCase))
                {
                    if (shown > 1) ImGui.Spacing();
                    ImGui.TextColored(StudioTheme.AccentComposer, p.Category);
                    ImGui.Separator();
                    lastCategory = p.Category;
                }

                DrawSingleParameter(composerIpc, s.EffectFile, p, i);
            }

            if (shown == 0)
                ImGui.TextDisabled("No parameters match search.");
        }
        ImGui.EndChild();
    }

    private void DrawSingleParameter(ReShadeComposerIpc composerIpc, string effectFile, LiveParamItem p, int index)
    {
        ImGui.PushID(index);

        float availW = MathF.Max(100f, ImGui.GetContentRegionAvail().X);
        const float rstW = 20f;
        float ctrlW = MathF.Max(70f, availW - rstW - 4f);

        bool changed = false;
        ParamValSnap beforeSnap = CaptureParam(p);
        string dragKey = $"{effectFile}:{p.VarName}";

        void TrackDragUndo()
        {
            if (ImGui.IsItemActivated())
            {
                _activeDragKey = dragKey;
                _activeDragBefore = beforeSnap;
            }
            if (ImGui.IsItemDeactivatedAfterEdit() && string.Equals(_activeDragKey, dragKey, StringComparison.Ordinal))
            {
                ParamValSnap afterSnap = CaptureParam(p);
                if (afterSnap != _activeDragBefore)
                    RecordParamEdit(effectFile, p, _activeDragBefore, afterSnap);
                _activeDragKey = string.Empty;
            }
        }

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
                if (ImGui.ColorEdit3("##v", ref col))
                {
                    p.F0 = col.X; p.F1 = col.Y; p.F2 = col.Z;
                    composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 3, col.X, col.Y, col.Z);
                    changed = true;
                }
                TrackDragUndo();
            }
            else if (p.UiType == 3u && p.BaseType == 1u && p.Rows == 4) // RGBA color
            {
                var col = new Vector4(p.F0, p.F1, p.F2, p.F3);
                if (ImGui.ColorEdit4("##v", ref col))
                {
                    p.F0 = col.X; p.F1 = col.Y; p.F2 = col.Z; p.F3 = col.W;
                    composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 4, col.X, col.Y, col.Z, col.W);
                    changed = true;
                }
                TrackDragUndo();
            }
            else if (p.BaseType == 1u) // float / float2..4
            {
                bool validRange = p.HasMin && p.HasMax && p.MaxVal > p.MinVal;
                float speed = p.HasStep && p.StepVal > 0f ? p.StepVal : MathF.Max(0.001f, MathF.Abs(p.MaxVal - p.MinVal) * 0.005f);
                float dragMin = validRange ? p.MinVal : float.MinValue;
                float dragMax = validRange ? p.MaxVal : float.MaxValue;
                if (p.Rows == 1)
                {
                    float v = p.F0;
                    bool edited = (validRange && p.UiType != 1u)
                        ? StudioTheme.SliderFloatGlass("##v", ref v, p.MinVal, p.MaxVal, "%.3f", StudioTheme.AccentComposer)
                        : ImGui.DragFloat("##v", ref v, speed, dragMin, dragMax, "%.3f");
                    if (edited)
                    {
                        p.F0 = v;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 1, v);
                        changed = true;
                    }
                    TrackDragUndo();
                }
                else if (p.Rows == 2)
                {
                    var v = new Vector2(p.F0, p.F1);
                    if (ImGui.DragFloat2("##v", ref v, speed, dragMin, dragMax, "%.3f"))
                    {
                        p.F0 = v.X; p.F1 = v.Y;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 2, v.X, v.Y);
                        changed = true;
                    }
                    TrackDragUndo();
                }
                else if (p.Rows == 3)
                {
                    var v = new Vector3(p.F0, p.F1, p.F2);
                    if (ImGui.DragFloat3("##v", ref v, speed, dragMin, dragMax, "%.3f"))
                    {
                        p.F0 = v.X; p.F1 = v.Y; p.F2 = v.Z;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 3, v.X, v.Y, v.Z);
                        changed = true;
                    }
                    TrackDragUndo();
                }
                else
                {
                    var v = new Vector4(p.F0, p.F1, p.F2, p.F3);
                    if (ImGui.DragFloat4("##v", ref v, speed, dragMin, dragMax, "%.3f"))
                    {
                        p.F0 = v.X; p.F1 = v.Y; p.F2 = v.Z; p.F3 = v.W;
                        composerIpc.RequestSetUniformFloat(effectFile, p.VarName, 4, v.X, v.Y, v.Z, v.W);
                        changed = true;
                    }
                    TrackDragUndo();
                }
            }
            else // int / uint
            {
                bool isUint = p.BaseType == 3u;
                int minI = p.HasMin ? (int)MathF.Round(Math.Clamp(p.MinVal, int.MinValue / 2, int.MaxValue / 2)) : (isUint ? 0 : int.MinValue / 2);
                int maxI = p.HasMax ? (int)MathF.Round(Math.Clamp(p.MaxVal, int.MinValue / 2, int.MaxValue / 2)) : int.MaxValue / 2;
                bool validRangeI = p.HasMin && p.HasMax && maxI > minI;
                if (!validRangeI)
                {
                    minI = isUint ? 0 : int.MinValue / 2;
                    maxI = int.MaxValue / 2;
                }
                float speedI = p.HasStep && p.StepVal >= 1f ? p.StepVal : 1f;

                if (p.Rows == 1)
                {
                    int v = p.I0;
                    bool edited = (validRangeI && p.UiType != 1u)
                        ? StudioTheme.SliderIntGlass("##v", ref v, minI, maxI, StudioTheme.AccentComposer)
                        : ImGui.DragInt("##v", ref v, speedI, minI, maxI);
                    if (edited)
                    {
                        if (isUint && v < 0) v = 0;
                        p.I0 = v;
                        composerIpc.RequestSetUniformInt(effectFile, p.VarName, 1, v, isUint: isUint);
                        changed = true;
                    }
                    TrackDragUndo();
                }
                else
                {
                    int v0 = p.I0, v1 = p.I1;
                    float subW = MathF.Floor((ctrlW - 4f) * 0.5f);
                    ImGui.SetNextItemWidth(subW);
                    bool e0 = ImGui.DragInt("##v0", ref v0, speedI, minI, maxI);
                    TrackDragUndo();
                    ImGui.SameLine(0, 4f);
                    ImGui.SetNextItemWidth(subW);
                    bool e1 = ImGui.DragInt("##v1", ref v1, speedI, minI, maxI);
                    TrackDragUndo();
                    if (e0 || e1)
                    {
                        p.I0 = v0; p.I1 = v1;
                        composerIpc.RequestSetUniformInt(effectFile, p.VarName, p.Rows, v0, v1, p.I2, p.I3, isUint);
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
        if (!ImGui.IsItemHovered())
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

        bool canCompose = !string.IsNullOrWhiteSpace(activePresetPath) && File.Exists(activePresetPath);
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
                EnsurePresetListScanned(outPath, reshadeBasePath, force: true);
                if (composerIpc.IsConnected)
                {
                    ResetOrderHistory();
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
            case VectorIconKind.Reload:
            case VectorIconKind.Reset:
                dl.PathArcTo(c, s * 0.82f, -MathF.PI * 0.85f, MathF.PI * 0.65f, 14);
                dl.PathStroke(col, ImDrawFlags.None, 1.45f);
                Vector2 tip = c + new Vector2(-s * 0.65f, -s * 0.45f);
                dl.AddLine(tip, tip + new Vector2(0f, s * 0.55f), col, 1.45f);
                dl.AddLine(tip, tip + new Vector2(s * 0.55f, 0f), col, 1.45f);
                break;

            case VectorIconKind.Save:
                dl.AddRect(c - new Vector2(s * 0.82f, s * 0.82f), c + new Vector2(s * 0.82f, s * 0.82f), col, 1.2f, ImDrawFlags.None, 1.35f);
                dl.AddRectFilled(c + new Vector2(-s * 0.42f, -s * 0.82f), c + new Vector2(s * 0.30f, -s * 0.25f), col, 0.5f);
                dl.AddRect(c + new Vector2(-s * 0.48f, s * 0.12f), c + new Vector2(s * 0.48f, s * 0.82f), col, 0.5f, ImDrawFlags.None, 1.15f);
                break;

            case VectorIconKind.AutoSort:
                // Up arrow left + Down arrow right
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

    private void SelectPresetFromExplorer(ReShadeComposerIpc composerIpc, StudioConfig cfg, string fullPath, string fileName, Action saveConfig)
    {
        ResetOrderHistory();
        _hasUnsavedParamEdits = false;
        _lastRequestedInspectFx = string.Empty;
        if (!fileName.Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase))
        {
            cfg.LastCompanionPresetPath = fullPath;
            saveConfig();
        }
        composerIpc.RequestSetPreset(fullPath);
        SetToast($"Switching preset to {fileName}...");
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

        ImGui.PushStyleColor(ImGuiCol.Text, isRoot ? StudioTheme.AccentComposer : new Vector4(0.92f, 0.80f, 0.56f, 1f));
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
                    SelectPresetFromExplorer(composerIpc, cfg, file.FullPath, file.FileName, saveConfig);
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

    private void EnsurePresetListScanned(string activePresetPath, string reshadeBasePath, bool force)
    {
        string activeDir = !string.IsNullOrWhiteSpace(activePresetPath)
            ? (Path.GetDirectoryName(activePresetPath) ?? string.Empty)
            : string.Empty;

        long now = Environment.TickCount64;
        if (!force
            && _presetEntries.Count > 0
            && string.Equals(activeDir, _lastScannedDir, StringComparison.OrdinalIgnoreCase)
            && (now - _lastPresetScanMs) < 15000)
            return;

        _lastScannedDir = activeDir;
        _lastPresetScanMs = now;
        _presetRoots.Clear();
        _presetEntries.Clear();

        // Discover canonical root preset directories without duplicating nested subfolders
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

        // If active preset lives outside standard preset roots, include its parent folder (or root)
        if (!string.IsNullOrWhiteSpace(activeDir) && Directory.Exists(activeDir))
        {
            string fullActiveDir = Path.GetFullPath(activeDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bool insideExisting = candidateRoots.Any(r =>
                fullActiveDir.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                fullActiveDir.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (!insideExisting)
                AddRoot(fullActiveDir);
        }

        // Also check top-level .ini presets directly in reshadeBasePath (non-recursive)
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int maxFiles = 1024;

        foreach (string rootDir in candidateRoots)
        {
            var rootNode = new PresetTreeNode
            {
                Name = Path.GetFileName(rootDir),
                FullDir = rootDir,
            };

            try
            {
                foreach (string file in Directory.EnumerateFiles(rootDir, "*.ini", SearchOption.AllDirectories))
                {
                    if (_presetEntries.Count >= maxFiles)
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
                    _presetEntries.Add(entry);
                    InsertIntoTree(rootNode, relDir, entry);
                }
            }
            catch { }

            SortAndCountTree(rootNode);
            if (rootNode.TotalFileCount > 0)
                _presetRoots.Add(rootNode);
        }

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath) && _presetEntries.Count < maxFiles)
        {
            string baseFull = Path.GetFullPath(reshadeBasePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var baseNode = new PresetTreeNode { Name = "ReShade Root", FullDir = baseFull };
            try
            {
                foreach (string file in Directory.EnumerateFiles(baseFull, "*.ini", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(file);
                    if (name.Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("GShade.ini", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!seenFiles.Add(file))
                        continue;
                    var entry = new PresetFileEntry(file, name, "ReShade Root");
                    _presetEntries.Add(entry);
                    baseNode.Files.Add(entry);
                }
            }
            catch { }

            SortAndCountTree(baseNode);
            if (baseNode.TotalFileCount > 0)
                _presetRoots.Add(baseNode);
        }

        _presetEntries.Sort((a, b) => string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase));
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
        _statusToast = message;
        _statusToastUntilMs = Environment.TickCount64 + 4500;
    }
}
