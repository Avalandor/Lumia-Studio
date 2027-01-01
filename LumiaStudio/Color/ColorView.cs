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
    private readonly ColorState _state;
    private readonly CameraCatalog _cameraCatalog;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly CurveEditorWidget _curveEditor = new();
    private readonly string _presetDir;
    private readonly StackedDofController? _stackedDof;
    private readonly LongExposureController? _longExposure;
    private readonly GposeTimeLapseDriver? _timeLapseDriver;
    private readonly EngineV2BridgeIpc? _engineV2Ipc;
    private readonly HdrExrBridgeIpc? _hdrExrIpc;
    private readonly Func<string>? _captureHdrExr;
    private readonly Func<string>? _getDetectedScreenshotDir;
    private readonly StudioConfig? _config;
    private readonly Action? _saveConfig;
    private readonly PresetProfileWindow? _profileWindow;

    private int _activeTab = 0; // 0=Camera, 1=Lens/DoF, 2=Tone, 3=Wheels/HSL, 4=Curves, 5=LUT Hub, 6=Presets
    private int _activeCurveChannel = 0;
    private bool _keepCameraOnColorGrade = false;
    private string _newPresetName = string.Empty;
    private string _statusToast = string.Empty;
    private UserPresetSnapshot _presetStore = UserPresetSnapshot.Empty;
    private string _selectedPresetGroup = string.Empty;
    private string _newPresetGroup = string.Empty;
    private string _movePresetNewGroup = string.Empty;
    private string _userPresetSearch = string.Empty;
    private readonly HashSet<string> _collapsedPresetGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly PresetSelectionState _presetSelection = new();
    private string _camSearch = string.Empty;
    private string _gradeSearch = string.Empty;
    private string _camLookSearch = string.Empty;

    private static readonly string[] SplitModes = ["Off", "Vertical", "Horizontal", "Diagonal"];
    private static readonly string[] FocusModes =
    [
        "3D Target Face/Eye-AF (Auto-Track)",
        "Screen Point AF (Custom X/Y)",
        "Manual Focus Distance (Meters)",
    ];
    private static readonly string[] AfMeteringModes =
    [
        "Nearest Subject (Recommended)",
        "Center-Weighted (Sky-Safe)",
        "Classic 9-Point Average",
    ];
    private static readonly string[] DofDebugModes =
    [
        "Off (Final Bokeh Output)",
        "CoC Depth Map (Red=Near, Green=Focus, Blue=Far)",
        "AF Target Reticle Overlay",
        "Focus Peaking (Sharp Edge Highlight)",
    ];
    private static readonly string[] CurveModes = ["Master Only", "RGB Channels Only", "Master + RGB"];
    private static readonly string[] MasterBlendModes =
    [
        "Normal (RGB Linked)",
        "Luminosity Classic (sRGB)",
        "Perceptual Luminosity (Oklab L)",
    ];
    private static readonly string[] TonemapModes =
    [
        "None (Passthrough)",
        "AgX Filmic (Natural Skin & Highlights)",
        "ACES Filmic (Punchy Cinema)",
        "Neutral Highlight Roll-Off",
        "Soft Film Print (Matte & Smooth)",
    ];
    private static readonly string[] BloomBlendModes =
    [
        "Filmic HDR Add (Physical Pre-Tonemap)",
        "Dreamy Soft Screen (Solaris Haze)",
        "Optical Convolution PSF (Physical Lens)",
        "Optical Convolution PSF (Velvety Portrait)",
    ];
    private static readonly string[] BloomStarBladeModes =
    [
        "6-Blade Cinema Hexagon",
        "8-Blade Prime Sunstar",
        "4-Blade Classic Cross",
        "12-Blade Luxury Sunstar",
    ];
    private static readonly string[] CaModes =
    [
        "Radial Spectral Prism (7-Tap Optical Lens)",
        "Anamorphic Horizontal Prism (7-Tap Cinema)",
        "Classic 3-Channel RGB Split",
    ];
    private static readonly string[] HslBandNames =
    [
        "Red / Skin", "Yellow / Gold", "Green / Foliage",
        "Cyan / Water", "Blue / Sky", "Magenta / Purple",
    ];
    private static readonly Vector4[] HslBandColors =
    [
        new(1.00f, 0.36f, 0.36f, 1f),
        new(1.00f, 0.85f, 0.25f, 1f),
        new(0.32f, 0.90f, 0.42f, 1f),
        new(0.28f, 0.88f, 0.95f, 1f),
        new(0.38f, 0.62f, 1.00f, 1f),
        new(0.92f, 0.42f, 0.95f, 1f),
    ];

    public ColorView(
        ColorState state,
        CameraCatalog cameraCatalog,
        SharedCameraTracker cam,
        IClientState clientState,
        string presetDir,
        StackedDofController? stackedDof = null,
        StudioConfig? config = null,
        Action? saveConfig = null,
        PresetProfileWindow? profileWindow = null,
        LongExposureController? longExposure = null,
        GposeTimeLapseDriver? timeLapseDriver = null,
        EngineV2BridgeIpc? engineV2Ipc = null,
        HdrExrBridgeIpc? hdrExrIpc = null,
        Func<string>? captureHdrExr = null,
        Func<string>? getDetectedScreenshotDir = null)
    {
        _state = state;
        _cameraCatalog = cameraCatalog;
        _cam = cam;
        _clientState = clientState;
        _presetDir = presetDir;
        _stackedDof = stackedDof;
        _longExposure = longExposure;
        _timeLapseDriver = timeLapseDriver;
        _engineV2Ipc = engineV2Ipc;
        _hdrExrIpc = hdrExrIpc;
        _captureHdrExr = captureHdrExr;
        _getDetectedScreenshotDir = getDetectedScreenshotDir;
        _config = config;
        _saveConfig = saveConfig;
        _profileWindow = profileWindow;
        RefreshPresetList();
    }

    private bool IsCameraFavorite(string id)
        => _config?.FavoriteCameraProfiles.Any(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase)) ?? false;

    private void ToggleCameraFavorite(string id)
    {
        if (_config == null || string.IsNullOrWhiteSpace(id)) return;
        int idx = _config.FavoriteCameraProfiles.FindIndex(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _config.FavoriteCameraProfiles.RemoveAt(idx);
        else _config.FavoriteCameraProfiles.Add(id);
        _saveConfig?.Invoke();
    }

    private bool IsStarterFavorite(string key)
        => _config?.FavoriteStarterLooks.Any(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase)) ?? false;

    private void ToggleStarterFavorite(string key)
    {
        if (_config == null || string.IsNullOrWhiteSpace(key)) return;
        int idx = _config.FavoriteStarterLooks.FindIndex(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _config.FavoriteStarterLooks.RemoveAt(idx);
        else _config.FavoriteStarterLooks.Add(key);
        _saveConfig?.Invoke();
    }

    private static Vector4 GetCameraBrandAccent(string brand) => brand.ToUpperInvariant() switch
    {
        "NEUTRAL"    => new Vector4(0.68f, 0.72f, 0.80f, 1f),
        "HASSELBLAD" => new Vector4(1.00f, 0.72f, 0.28f, 1f),
        "LEICA"      => new Vector4(0.96f, 0.34f, 0.34f, 1f),
        "SONY"       => new Vector4(0.36f, 0.76f, 1.00f, 1f),
        "FUJIFILM"   => new Vector4(0.32f, 0.90f, 0.58f, 1f),
        "CANON"      => new Vector4(0.98f, 0.44f, 0.38f, 1f),
        "NIKON"      => new Vector4(1.00f, 0.86f, 0.24f, 1f),
        "KODAK"      => new Vector4(1.00f, 0.78f, 0.22f, 1f),
        _            => new Vector4(0.96f, 0.82f, 0.34f, 1f),
    };

    /// <summary>
    /// Modern 1-line Glass / Soft Accent section header for ImGui dropdowns
    /// (replaces legacy 3-line ASCII "=========" separators).
    /// </summary>
    private static void DrawDropdownBrandHeader(string title, Vector4 accent, int count = 0)
    {
        ImGui.Dummy(new Vector2(0f, 3f));
        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        float rowH = 20f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = new(p0.X + availW, p0.Y + rowH);
        var dl = ImGui.GetWindowDrawList();

        // Soft tinted glass strip + 3px left accent bar (contrast-adapted for Light & pastel themes)
        bool isLight = StudioTheme.IsLightTheme;
        Vector4 effAcc = isLight ? StudioTheme.AdaptText(accent) : accent;
        uint bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(effAcc.X, effAcc.Y, effAcc.Z, isLight ? 0.14f : 0.11f));
        uint barCol = ImGui.ColorConvertFloat4ToU32(new Vector4(effAcc.X, effAcc.Y, effAcc.Z, 0.92f));
        uint txtCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(effAcc.X, effAcc.Y, effAcc.Z, 1f)
            : new Vector4(
                MathF.Min(1f, accent.X * 0.95f + 0.08f),
                MathF.Min(1f, accent.Y * 0.95f + 0.08f),
                MathF.Min(1f, accent.Z * 0.95f + 0.08f),
                1f));
        uint lineCol = ImGui.ColorConvertFloat4ToU32(new Vector4(effAcc.X, effAcc.Y, effAcc.Z, isLight ? 0.36f : 0.28f));

        dl.AddRectFilled(p0, p1, bgCol, 4f);
        dl.AddRectFilled(p0, new Vector2(p0.X + 3f, p1.Y), barCol, 2f);

        string label = count > 0 ? $"{title}  ({count})" : title;
        Vector2 textSize = ImGui.CalcTextSize(label);
        float textX = p0.X + 10f;
        float textY = p0.Y + (rowH - textSize.Y) * 0.5f;
        dl.AddText(new Vector2(textX, textY), txtCol, label);

        float lineX0 = textX + textSize.X + 8f;
        if (lineX0 < p1.X - 6f)
        {
            float midY = p0.Y + rowH * 0.5f;
            dl.AddLine(new Vector2(lineX0, midY), new Vector2(p1.X - 6f, midY), lineCol, 1f);
        }

        ImGui.Dummy(new Vector2(availW, rowH + 2f));
    }

    public StudioIconButtons.ToggleVisualState GetColorVisualState()
    {
        if (!_state.GradingEnabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_state.RestrictToGposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public StudioIconButtons.ToggleVisualState GetDofVisualState()
    {
        if (!_state.DoFEnabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_state.DoFGposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public void DrawWorkspace(Action<Vector2> drawVerticalPreviewTool, float effectiveFocalMm, Action<Vector2>? drawPopoutTool = null, Action<Vector2>? drawViewfinderTool = null, Action<Vector2>? drawCompareTool = null, Action<Vector2>? drawHistogramTool = null)
    {
        DrawStickyHeader(drawVerticalPreviewTool, effectiveFocalMm, drawPopoutTool, drawViewfinderTool, drawCompareTool, drawHistogramTool);

        int prevTab = _activeTab;
        _activeTab = StudioIconButtons.DrawStudioTabBar(_activeTab);
        ImGui.Spacing();

        if (StudioTheme.BeginScrollChild("##ColorTabScrollContent", Vector2.Zero))
        {
            if (_activeTab != prevTab)
                ImGui.SetScrollY(0f);

            switch (_activeTab)
            {
                case 0: DrawCameraTab(); break;
                case 1: DrawLensDofTab(effectiveFocalMm); break;
                case 2: DrawToneTab(); break;
                case 3: DrawWheelsAndHslTab(); break;
                case 4: DrawCurvesTab(); break;
                case 5: DrawLutHubTab(); break;
                case 6: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action<Vector2> drawVerticalPreviewTool, float effectiveFocalMm, Action<Vector2>? drawPopoutTool, Action<Vector2>? drawViewfinderTool, Action<Vector2>? drawCompareTool, Action<Vector2>? drawHistogramTool)
    {
        Vector2 iconSize = new(40f, 34f);
        float rowStartY = ImGui.GetCursorPosY();
        float centerOffsetY = MathF.Max(0f, (iconSize.Y - ImGui.GetFrameHeight()) * 0.5f);

        var colorState = GetColorVisualState();
        string colorTip = colorState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Color Grading: ON (LIVE)\nClick to disable (Passthrough).",
            StudioIconButtons.ToggleVisualState.Standby => "Color Grading: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "Color Grading: OFF (Passthrough)\nClick to enable RGB Color Studio.",
        };
        if (StudioIconButtons.DrawRgbGradingButton("##top_rgb_toggle", colorState, iconSize, colorTip))
            _state.GradingEnabled = !_state.GradingEnabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var dofState = GetDofVisualState();
        var opt = _state.ActiveLook.Optics;
        string dofTip = dofState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => $"Lens Optics DoF: ON (LIVE)\n{opt.LensLabel} ({effectiveFocalMm:F0}mm f/{opt.FNumber:F1})\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => $"Lens Optics DoF: STANDBY (GPose Only)\n{opt.LensLabel}\nClick to disable.",
            _                                           => $"Lens Optics DoF: OFF\n{opt.LensLabel}\nClick to enable Camera Depth of Field.",
        };
        if (StudioIconButtons.DrawCameraDofButton("##top_dof_toggle", dofState, iconSize, dofTip))
            _state.DoFEnabled = !_state.DoFEnabled;

        float ctrlY = rowStartY + centerOffsetY;
        ImGui.SameLine(0, 12);
        ImGui.SetCursorPosY(ctrlY);
        bool gposeOnly = _state.RestrictToGposeOnly;
        if (ImGui.Checkbox("Color GPose", ref gposeOnly))
            _state.RestrictToGposeOnly = gposeOnly;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict Color Grading to GPose only.\nUnchecked = active in both Gameplay & GPose.");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        bool dofGpose = _state.DoFGposeOnly;
        if (ImGui.Checkbox("DoF GPose", ref dofGpose))
            _state.DoFGposeOnly = dofGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict Lens DoF to GPose only (recommended: 0% FPS cost in Gameplay).");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        string colorStatusText;
        Vector4? colorStatusCol;
        if (colorState == StudioIconButtons.ToggleVisualState.Active || dofState == StudioIconButtons.ToggleVisualState.Active)
        {
            colorStatusText = _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE";
            colorStatusCol = StudioTheme.StatusGreen;
        }
        else if (colorState == StudioIconButtons.ToggleVisualState.Standby || dofState == StudioIconButtons.ToggleVisualState.Standby)
        {
            colorStatusText = "STANDBY";
            colorStatusCol = StudioTheme.StatusAmber;
        }
        else
        {
            colorStatusText = "OFF";
            colorStatusCol = null;
        }
        string? modeBadgeText = null;
        Vector4 modeBadgeCol  = StudioTheme.StatusRed;
        if (_state.ViewingSnapshotB)
        {
            modeBadgeText = "VIEWING B";
            modeBadgeCol  = StudioTheme.StatusAmber;
        }
        else if (_state.SplitMode > 0)
        {
            int si = Math.Clamp(_state.SplitMode, 0, SplitModes.Length - 1);
            modeBadgeText = $"SPLIT:{SplitModes[si][..Math.Min(4, SplitModes[si].Length)].ToUpperInvariant()}";
            modeBadgeCol  = StudioTheme.AdaptText(new Vector4(0.32f, 0.88f, 1.00f, 1f));
        }

        const string sepText = " · ";
        float totalBadgeW = ImGui.CalcTextSize(colorStatusText).X
            + (modeBadgeText != null ? ImGui.CalcTextSize(modeBadgeText).X + ImGui.CalcTextSize(sepText).X : 0f);
        float badgeTargetX = ImGui.GetWindowContentRegionMax().X - totalBadgeW;
        if (badgeTargetX > ImGui.GetCursorPosX() + 4f)
            ImGui.SetCursorPosX(badgeTargetX);

        if (modeBadgeText != null)
        {
            ImGui.TextColored(modeBadgeCol, modeBadgeText);
            ImGui.SameLine(0, 0);
            ImGui.TextDisabled(sepText);
            ImGui.SameLine(0, 0);
        }
        if (colorStatusCol.HasValue)
            ImGui.TextColored(colorStatusCol.Value, colorStatusText);
        else
            ImGui.TextDisabled(colorStatusText);

        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Studio Vector Utility Toolbar (pure static 7-left + 5-right icons — never shifts!)
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##tb_undo", _state.CanUndo, toolSize,
            _state.CanUndo ? "Undo last edit" : "Undo (nothing to undo)"))
            _state.Undo();

        ImGui.SameLine(0, 3);
        if (StudioIconButtons.DrawToolRedoButton("##tb_redo", _state.CanRedo, toolSize,
            _state.CanRedo ? "Redo last edit" : "Redo (nothing to redo)"))
            _state.Redo();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 4);
        bool hasB = _state.SnapshotB != null;
        if (StudioIconButtons.DrawToolStoreBButton("##tb_storeb", hasB, toolSize,
            hasB ? "Store Snapshot B (Slot B populated)\nClick to overwrite Slot B."
                 : "Store Snapshot B\nCapture current look for A/B comparison."))
            _state.CaptureSnapshotB();

        ImGui.SameLine(0, 3);
        bool viewingB = _state.ViewingSnapshotB;
        if (StudioIconButtons.DrawToolCompareABButton("##tb_ab", viewingB, hasB, toolSize,
            viewingB ? "A / B Compare: VIEWING SLOT B\nClick to return to live Look A."
                     : "A / B Compare: Viewing Look A\nClick to toggle Snapshot B."))
            _state.SwapWithSnapshotB();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 4);
        int splitIdx = Math.Clamp(_state.SplitMode, 0, SplitModes.Length - 1);
        string splitTip = $"Before / After Split-Screen: {SplitModes[splitIdx]}\nLeft-click: cycle Off / Vertical / Horizontal / Diagonal\nRight-click: turn Off.";
        if (StudioIconButtons.DrawToolSplitWipeButton("##tb_split", splitIdx, toolSize, splitTip, out bool splitReset))
            _state.SplitMode = (_state.SplitMode + 1) % SplitModes.Length;
        else if (splitReset)
            _state.SplitMode = 0;

        ImGui.SameLine(0, 3);
        bool clip = _state.ShowClipping;
        if (StudioIconButtons.DrawToolClipWarningButton("##tb_clip", clip, toolSize,
            clip ? "Clipping Warning: ON\nRed = Clipped Whites, Blue = Crushed Blacks."
                 : "Clipping Warning: OFF\nHighlight clipped whites (Red) and crushed blacks (Blue)."))
            _state.ShowClipping = !clip;

        if (drawHistogramTool != null)
        {
            ImGui.SameLine(0, 3);
            drawHistogramTool(toolSize);
        }

        ImGui.SameLine(0, 6);
        int rightBtnCount = 2 + (drawCompareTool != null ? 1 : 0) + (drawPopoutTool != null ? 1 : 0) + (drawViewfinderTool != null ? 1 : 0);
        float rightGroupW = toolSize.X * rightBtnCount + 3f * (rightBtnCount - 1);
        float curRightX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - rightGroupW);
        if (drawViewfinderTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawViewfinderTool(toolSize);
            curRightX += toolSize.X + 3f;
        }
        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        drawVerticalPreviewTool(toolSize);
        curRightX += toolSize.X + 3f;
        if (drawCompareTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawCompareTool(toolSize);
            curRightX += toolSize.X + 3f;
        }
        if (drawPopoutTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawPopoutTool(toolSize);
            curRightX += toolSize.X + 3f;
        }

        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        if (StudioIconButtons.DrawToolResetButton("##tb_reset", toolSize,
            "Reset All Color Grading & Optics to Neutral\n(Undoable via Undo button)"))
        {
            _state.ResetAll();
            _statusToast = "Reset Color & Optics to Neutral";
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Full-width Master Strength
        var look = _state.Current;
        float masterStr = look.MasterStrength;
        ImGui.SetNextItemWidth(_state.SplitMode > 0 ? 250 : -1);
        if (SliderWithUndo("##masterStr", ref masterStr, 0f, 1f, "Master Strength: %.2f", 1.0f))
            look.MasterStrength = masterStr;

        if (_state.SplitMode > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            float sp = _state.SplitPos;
            if (ImGui.SliderFloat("##splitpos", ref sp, 0f, 1f, "Split %.2f"))
                _state.SplitPos = sp;
            if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                _state.SplitPos = 0.50f;
        }

        // Compact 1-Line Sensor, Lens & DoF Readout (hover for full camera/lens breakdown)
        var activeLook = _state.ActiveLook;
        var cam = activeLook.Camera;
        var aOpt = activeLook.Optics;

        bool hasProfile = activeLook.ProfileStrength > 0.001f && !string.Equals(cam.Brand, "Neutral", StringComparison.OrdinalIgnoreCase);
        string dofText;
        Vector4? dofCol;
        if (_state.DoFEnabled && (!_state.DoFGposeOnly || _clientState.IsGPosing))
        {
            dofText = $"ON ({effectiveFocalMm:F0}mm f/{aOpt.FNumber:F1})";
            dofCol = StudioTheme.StatusGreen;
        }
        else if (_state.DoFEnabled && _state.DoFGposeOnly)
        {
            dofText = "STANDBY";
            dofCol = StudioTheme.StatusAmber;
        }
        else
        {
            dofText = "OFF";
            dofCol = null;
        }

        string sensorShort = hasProfile ? $"{cam.Name} ({activeLook.ProfileStrength * 100f:F0}%)" : cam.Name;
        string leftSummary = $"Sensor: {sensorShort}  |  Lens: {aOpt.LensLabel}  |  DoF: ";
        float dofW = ImGui.CalcTextSize(dofText).X;
        float maxLeftW = MathF.Max(80f, ImGui.GetContentRegionAvail().X - dofW - 4f);
        string displayLeft = StudioTheme.TruncateTextWithEllipsis(leftSummary, maxLeftW);

        ImGui.TextDisabled(displayLeft);
        bool infoHov = ImGui.IsItemHovered();
        ImGui.SameLine(0, 0);
        if (dofCol.HasValue)
            ImGui.TextColored(dofCol.Value, dofText);
        else
            ImGui.TextDisabled(dofText);
        infoHov |= ImGui.IsItemHovered();

        if (infoHov)
        {
            string sensorFull = hasProfile
                ? $"[{cam.Brand}] {cam.Name} ({activeLook.ProfileStrength * 100f:F0}%)"
                : $"[{cam.Brand}] {cam.Name}";
            string tip = $"Sensor: {sensorFull}\nLens: {aOpt.LensLabel} ({aOpt.SensorWidth:F1}mm)\nDoF: {dofText}";
            if (!string.IsNullOrWhiteSpace(activeLook.ConvertedNote))
                tip += $"\n{activeLook.ConvertedNote}";
            ImGui.SetTooltip(tip);
        }

        if (!string.IsNullOrWhiteSpace(activeLook.ConvertedFromPreset))
        {
            bool isLutFile = activeLook.ConvertedFromPreset.EndsWith(".cube", StringComparison.OrdinalIgnoreCase)
                          || activeLook.ConvertedFromPreset.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            string convLine = isLutFile
                ? $"LUT Hub · \"{activeLook.ConvertedFromPreset}\""
                : $"GPU-Baked · \"{activeLook.ConvertedFromPreset}\"";
            float convMaxW = MathF.Max(100f, ImGui.GetContentRegionAvail().X);
            ImGui.TextColored(StudioTheme.AdaptText(StudioTheme.AccentColor), StudioTheme.TruncateTextWithEllipsis(convLine, convMaxW));
            if (ImGui.IsItemHovered())
            {
                string fullNote = !string.IsNullOrWhiteSpace(activeLook.ConvertedNote)
                    ? activeLook.ConvertedNote
                    : $"Source: \"{activeLook.ConvertedFromPreset}\"";
                ImGui.SetTooltip($"{fullNote}\nSaved as a native Lumia Color Preset — edit any slider freely or keep source attribution when sharing.");
            }
        }

        if (!string.IsNullOrWhiteSpace(activeLook.BaseLutPngBase64))
        {
            float clearW = ImGui.CalcTextSize("Clear LUT").X + ImGui.GetStyle().FramePadding.X * 2f;
            float lutSliderW = MathF.Max(120f, ImGui.GetContentRegionAvail().X - clearW - 6f);
            float lutStrPct = look.BaseLutStrength * 100f;
            ImGui.SetNextItemWidth(lutSliderW);
            if (SliderWithUndo("##baseLutStr", ref lutStrPct, 0f, 100f, "Base 3D LUT: %.0f%%", 100f))
                look.BaseLutStrength = Math.Clamp(lutStrPct * 0.01f, 0f, 1f);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Controls the strength of the embedded 32³ Base 3D LUT (from LUT Hub or Composer GPU Live-Bake).\nAll Lumia color sliders below layer cleanly on top of this Base LUT. Right-click to reset to 100%.");

            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Clear LUT##clr_base_lut"))
            {
                _state.PushUndo();
                look.BaseLutPngBase64 = string.Empty;
                look.BaseLutStrength = 1.0f;
                _statusToast = "Cleared Base 3D LUT from current look.";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Remove the embedded 3D LUT from the current look (undoable via Undo).");
        }

        ImGui.Separator();
    }

    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt, float? rightClickResetVal = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = StudioTheme.SliderFloatGlass(label, ref val, min, max, fmt, flags: flags);
        if (ImGui.IsItemActivated()) _state.PushUndo();

        if (rightClickResetVal.HasValue && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(rightClickResetVal.Value, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool SliderIntWithUndo(string label, ref int val, int min, int max, int? rightClickResetVal = null)
    {
        bool changed = StudioTheme.SliderIntGlass(label, ref val, min, max);
        if (ImGui.IsItemActivated()) _state.PushUndo();

        if (rightClickResetVal.HasValue && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            int resetVal = Math.Clamp(rightClickResetVal.Value, min, max);
            if (val != resetVal)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool DragFloatWithUndo(string label, ref float val, float speed, float min, float max, string fmt = "%+.2f", float defaultVal = 0f)
    {
        bool changed = ImGui.DragFloat(label, ref val, speed, min, max, fmt);
        if (ImGui.IsItemActivated()) _state.PushUndo();

        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(defaultVal, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool DragFloat3WithUndo(string label, ref Vector3 val, float speed, float min, float max, string fmt = "%.3f")
    {
        bool changed = ImGui.DragFloat3(label, ref val, speed, min, max, fmt);
        if (ImGui.IsItemActivated()) _state.PushUndo();
        return changed;
    }

    private bool ColorEdit3WithUndo(string label, ref Vector3 val)
    {
        bool changed = ImGui.ColorEdit3(label, ref val);
        if (ImGui.IsItemActivated()) _state.PushUndo();
        return changed;
    }
}
