using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using LumiaStudio.Optics;
using LumiaStudio.UI;
using Newtonsoft.Json;

namespace LumiaStudio;

public sealed class ColorView
{
    private readonly ColorState _state;
    private readonly CameraCatalog _cameraCatalog;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly CurveEditorWidget _curveEditor = new();
    private readonly string _presetDir;
    private readonly StackedDofController? _stackedDof;

    private int _activeTab = 0; // 0=Camera, 1=Lens/DoF, 2=Tone, 3=Wheels/HSL, 4=Curves, 5=Presets
    private int _activeCurveChannel = 0;
    private bool _keepCameraOnColorGrade = false;
    private string _newPresetName = string.Empty;
    private string _statusToast = string.Empty;
    private string[] _presetFiles = [];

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
        StackedDofController? stackedDof = null)
    {
        _state = state;
        _cameraCatalog = cameraCatalog;
        _cam = cam;
        _clientState = clientState;
        _presetDir = presetDir;
        _stackedDof = stackedDof;
        RefreshPresetList();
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

    public void DrawWorkspace(Action drawUnifiedStatusBar, Action<Vector2> drawVerticalPreviewTool, float effectiveFocalMm, Action<Vector2>? drawPopoutTool = null)
    {
        DrawStickyHeader(drawUnifiedStatusBar, drawVerticalPreviewTool, effectiveFocalMm, drawPopoutTool);

        int prevTab = _activeTab;
        _activeTab = StudioIconButtons.DrawStudioTabBar(_activeTab);
        ImGui.Spacing();

        if (ImGui.BeginChild("##ColorTabScrollContent", Vector2.Zero, false))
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
                case 5: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action drawUnifiedStatusBar, Action<Vector2> drawVerticalPreviewTool, float effectiveFocalMm, Action<Vector2>? drawPopoutTool)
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
        if (colorState == StudioIconButtons.ToggleVisualState.Active || dofState == StudioIconButtons.ToggleVisualState.Active)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else if (colorState == StudioIconButtons.ToggleVisualState.Standby || dofState == StudioIconButtons.ToggleVisualState.Standby)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY");
        else
            ImGui.TextDisabled("OFF");

        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Studio Vector Utility Toolbar
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##tb_undo", _state.CanUndo, toolSize,
            _state.CanUndo ? "Undo last edit" : "Undo (nothing to undo)"))
            _state.Undo();

        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##tb_redo", _state.CanRedo, toolSize,
            _state.CanRedo ? "Redo last edit" : "Redo (nothing to redo)"))
            _state.Redo();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        bool hasB = _state.SnapshotB != null;
        if (StudioIconButtons.DrawToolStoreBButton("##tb_storeb", hasB, toolSize,
            hasB ? "Store Snapshot B (Slot B populated)\nClick to overwrite Slot B."
                 : "Store Snapshot B\nCapture current look for A/B comparison."))
            _state.CaptureSnapshotB();

        ImGui.SameLine(0, 4);
        bool viewingB = _state.ViewingSnapshotB;
        if (StudioIconButtons.DrawToolCompareABButton("##tb_ab", viewingB, hasB, toolSize,
            viewingB ? "A / B Compare: VIEWING SLOT B\nClick to return to live Look A."
                     : "A / B Compare: Viewing Look A\nClick to toggle Snapshot B."))
            _state.SwapWithSnapshotB();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        int splitIdx = Math.Clamp(_state.SplitMode, 0, SplitModes.Length - 1);
        string splitTip = $"Before / After Split-Screen: {SplitModes[splitIdx]}\nLeft-click: cycle Off / Vertical / Horizontal / Diagonal\nRight-click: turn Off.";
        if (StudioIconButtons.DrawToolSplitWipeButton("##tb_split", splitIdx, toolSize, splitTip, out bool splitReset))
            _state.SplitMode = (_state.SplitMode + 1) % SplitModes.Length;
        else if (splitReset)
            _state.SplitMode = 0;

        ImGui.SameLine(0, 4);
        bool clip = _state.ShowClipping;
        if (StudioIconButtons.DrawToolClipWarningButton("##tb_clip", clip, toolSize,
            clip ? "Clipping Warning: ON\nRed = Clipped Whites, Blue = Crushed Blacks."
                 : "Clipping Warning: OFF\nHighlight clipped whites (Red) and crushed blacks (Blue)."))
            _state.ShowClipping = !clip;

        float badgeTextY = row2Y + MathF.Max(0f, (toolSize.Y - ImGui.GetTextLineHeight()) * 0.5f);
        if (viewingB)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.28f, 1f), "VIEWING B");
        }
        else if (_state.SplitMode > 0)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(0.32f, 0.88f, 1.00f, 1f), $"SPLIT: {SplitModes[splitIdx].ToUpperInvariant()}");
        }
        else if (_state.ShowClipping)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(1.00f, 0.44f, 0.36f, 1f), "CLIPPING");
        }

        ImGui.SameLine(0, 8);
        int rightBtnCount = drawPopoutTool != null ? 3 : 2;
        float rightGroupW = toolSize.X * rightBtnCount + 4f * (rightBtnCount - 1);
        float curRightX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - rightGroupW);
        if (drawPopoutTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawPopoutTool(toolSize);
            curRightX += toolSize.X + 4f;
        }
        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        drawVerticalPreviewTool(toolSize);

        float resetX = curRightX + toolSize.X + 4f;
        ImGui.SetCursorPos(new Vector2(resetX, row2Y));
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

        drawUnifiedStatusBar();

        // Sensor & Lens Readout
        var activeLook = _state.ActiveLook;
        var cam = activeLook.Camera;
        var aOpt = activeLook.Optics;

        ImGui.TextDisabled("Sensor:");
        ImGui.SameLine();
        if (activeLook.ProfileStrength <= 0.001f || string.Equals(cam.Brand, "Neutral", StringComparison.OrdinalIgnoreCase))
            ImGui.TextDisabled($"[{cam.Brand}] {cam.Name}");
        else
            ImGui.TextColored(new Vector4(1.00f, 0.86f, 0.36f, 1f), $"[{cam.Brand}] {cam.Name} ({activeLook.ProfileStrength * 100f:F0}%)");

        ImGui.TextDisabled($"Lens: {aOpt.LensLabel} ({aOpt.SensorWidth:F1}mm)  |  DoF:");
        ImGui.SameLine();
        if (_state.DoFEnabled && (!_state.DoFGposeOnly || _clientState.IsGPosing))
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), $"ON ({effectiveFocalMm:F0}mm f/{aOpt.FNumber:F1})");
        else if (_state.DoFEnabled && _state.DoFGposeOnly)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY (GPose)");
        else
            ImGui.TextDisabled("OFF");

        ImGui.Separator();
    }

    // ========================================================================
    //  TAB 1 — CAMERA ISP (NO RIGHT-CLICK RESET)
    // ========================================================================
    private void DrawCameraTab()
    {
        var look = _state.Current;
        var cam = look.Camera;

        ImGui.SetNextItemWidth(-1);
        string comboPreview = $"[{cam.Brand}] {cam.Name}";
        if (ImGui.BeginCombo("##cameraProfileDropdown", comboPreview, ImGuiComboFlags.HeightLarge))
        {
            Vector4 yellowHeader = new(1.00f, 0.85f, 0.25f, 1f);
            foreach (string brand in _cameraCatalog.Brands)
            {
                var brandProfiles = _cameraCatalog.Profiles
                    .Where(p => string.Equals(p.Brand, brand, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (brandProfiles.Count == 0) continue;

                ImGui.TextColored(yellowHeader, "=========");
                ImGui.TextColored(yellowHeader, brand.ToUpperInvariant());
                ImGui.TextColored(yellowHeader, "=========");

                foreach (var prof in brandProfiles)
                {
                    bool isSel = string.Equals(look.CameraProfileId, prof.Id, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"  {prof.Name}##cam_{prof.Id}", isSel))
                        _state.ApplyCameraProfile(prof);
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(prof.Description))
                        ImGui.SetTooltip($"[{prof.Brand}] {prof.Name}\n{prof.Description}");
                }
                ImGui.Spacing();
            }
            ImGui.EndCombo();
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        float pStr = look.ProfileStrength;
        if (SliderWithUndo("Camera Profile Intensity", ref pStr, 0f, 1f, "%.2f")) look.ProfileStrength = pStr;

        if (ImGui.CollapsingHeader("Optical Lens Character (Linear Space)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float mc = cam.MicroContrast;
            if (SliderWithUndo("8-Tap Micro-Contrast (3D Pop)", ref mc, 0f, 1f, "%.2f")) cam.MicroContrast = mc;
            float vig = cam.VignetteStrength;
            if (SliderWithUndo("Linear Cos^4 Vignette", ref vig, 0f, 1f, "%.2f")) cam.VignetteStrength = vig;
            float vigR = cam.VignetteRadius;
            if (SliderWithUndo("Vignette Radius", ref vigR, 0.35f, 1.50f, "%.2f")) cam.VignetteRadius = vigR;
            float hal = cam.HalationStrength;
            if (SliderWithUndo("12-Tap Optical Halation", ref hal, 0f, 1f, "%.2f", 0f)) cam.HalationStrength = hal;

            ImGui.BeginDisabled(cam.HalationStrength <= 0.001f);
            float ht = cam.HalationThreshold;
            if (SliderWithUndo("Halation Threshold", ref ht, 0.40f, 1.00f, "%.2f")) cam.HalationThreshold = ht;
            float hr = cam.HalationRadius;
            if (SliderWithUndo("Halation Radius", ref hr, 0.40f, 2.50f, "%.2f")) cam.HalationRadius = hr;
            Vector3 hTint = cam.HalationTint;
            if (ColorEdit3WithUndo("Halation Tint", ref hTint)) cam.HalationTint = hTint;
            ImGui.EndDisabled();
        }

        if (ImGui.CollapsingHeader("Solaris-Class HDR Bloom (6-Mip Pyramid)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextDisabled("Quick Solaris Presets:");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Off##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0f;
                look.BloomShowOnly = false;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Subtle Cinema##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.28f;
                look.BloomThreshold = 0.52f;
                look.BloomExposure = 0.25f;
                look.BloomRadius = 0.90f;
                look.BloomSaturation = 1.10f;
                look.BloomSoftKnee = 0.70f;
                look.BloomBlendMode = 0;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.0f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Solaris Dreamy##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.55f;
                look.BloomThreshold = 0.12f;
                look.BloomExposure = 0.45f;
                look.BloomRadius = 1.45f;
                look.BloomSaturation = 1.18f;
                look.BloomSoftKnee = 0.85f;
                look.BloomBlendMode = 1;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.10f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Golden Haze##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.62f;
                look.BloomThreshold = 0.22f;
                look.BloomExposure = 0.55f;
                look.BloomRadius = 1.55f;
                look.BloomSaturation = 1.30f;
                look.BloomSoftKnee = 0.80f;
                look.BloomBlendMode = 1;
                look.BloomTint = new Vector3(1.00f, 0.88f, 0.72f);
                look.BloomHdrBoost = 1.15f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Neon Glow##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.68f;
                look.BloomThreshold = 0.45f;
                look.BloomExposure = 0.80f;
                look.BloomRadius = 1.15f;
                look.BloomSaturation = 1.45f;
                look.BloomSoftKnee = 0.60f;
                look.BloomBlendMode = 0;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.35f;
            }

            float bInt = look.BloomIntensity;
            if (SliderWithUndo("Bloom Intensity", ref bInt, 0f, 2.0f, "%.2f", 0f)) look.BloomIntensity = bInt;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("6-Mip HDR Pyramidal Bloom (runs in linear Pre-Tonemap space using Native HDR when active).\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(look.BloomIntensity <= 0.001f);
            int bMode = look.BloomBlendMode;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Bloom Blend Mode", ref bMode, BloomBlendModes, BloomBlendModes.Length))
            {
                _state.PushUndo();
                look.BloomBlendMode = bMode;
            }

            float bRad = look.BloomRadius;
            if (SliderWithUndo("Bloom Radius / Spread", ref bRad, 0.15f, 2.0f, "%.2f", 1.05f)) look.BloomRadius = bRad;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Controls multi-octave spread from tight specular sparkle to wide dreamy Solaris atmosphere.");

            float bExp = look.BloomExposure;
            if (SliderWithUndo("HDR Exposure (EV)", ref bExp, -2.0f, 2.5f, "%+.2f EV", 0f)) look.BloomExposure = bExp;

            float bThr = look.BloomThreshold;
            if (SliderWithUndo("Highlight Threshold", ref bThr, 0.0f, 1.25f, "%.2f", 0.35f)) look.BloomThreshold = bThr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0.00 = Dreamy full-scene Solaris atmosphere.\n0.40 - 0.85 = Clean cinema highlight bloom.");

            float bKnee = look.BloomSoftKnee;
            if (SliderWithUndo("Threshold Soft Knee", ref bKnee, 0.0f, 1.0f, "%.2f", 0.65f)) look.BloomSoftKnee = bKnee;

            float bSat = look.BloomSaturation;
            if (SliderWithUndo("Bloom Saturation", ref bSat, 0.0f, 2.0f, "%.2f", 1.15f)) look.BloomSaturation = bSat;

            float bHdr = look.BloomHdrBoost;
            if (SliderWithUndo("HDR Headroom Boost", ref bHdr, 0.0f, 2.0f, "%.2f", 1.0f)) look.BloomHdrBoost = bHdr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Controls strength of Native Pre-Tonemap HDR peaks (or Inverse-Reinhard lift in SDR mode).");

            Vector3 bTint = look.BloomTint;
            if (ColorEdit3WithUndo("Bloom Tint", ref bTint)) look.BloomTint = bTint;

            bool showOnly = look.BloomShowOnly;
            if (ImGui.Checkbox("Show Bloom Buffer Only (Debug Preview)", ref showOnly))
                look.BloomShowOnly = showOnly;
            ImGui.EndDisabled();
        }

        if (ImGui.CollapsingHeader("Spectral Chromatic Aberration (Optical Prism)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float caStr = look.CaStrength;
            if (SliderWithUndo("Chromatic Aberration", ref caStr, -1.0f, 1.0f, "%+.2f", 0f)) look.CaStrength = caStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lateral optical lens color dispersion.\nPositive = Red outward / Blue inward; Negative = Inverted prism.\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(MathF.Abs(look.CaStrength) <= 0.001f);
            int caMode = look.CaMode;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Dispersion Style", ref caMode, CaModes, CaModes.Length))
            {
                _state.PushUndo();
                look.CaMode = caMode;
            }

            float caFall = look.CaEdgeFalloff;
            if (SliderWithUndo("Center Safe Zone (Edge Falloff)", ref caFall, 0.0f, 1.0f, "%.2f", 0.20f)) look.CaEdgeFalloff = caFall;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0.00 = Full-frame uniform dispersion (great for 9:16 vertical portraits).\nHigher values keep the center sharp while fringes appear near frame edges.");

            float caSat = look.CaFringeSat;
            if (SliderWithUndo("Fringe Intensity / Saturation", ref caSat, 0.5f, 2.0f, "%.2f", 1.0f)) look.CaFringeSat = caSat;

            if (ImGui.SmallButton("Reset Chromatic Aberration"))
            {
                _state.PushUndo();
                look.CaStrength = 0f;
                look.CaMode = 0;
                look.CaEdgeFalloff = 0.20f;
                look.CaFringeSat = 1.0f;
            }
            ImGui.EndDisabled();
        }

        if (ImGui.CollapsingHeader("Sensor Color Science & Tone Tuning (Data-Driven ISP)"))
        {
            float dens = cam.ColorDensity;
            if (SliderWithUndo("16-Bit Color Density (Sky/Foliage)", ref dens, 0f, 1f, "%.2f")) cam.ColorDensity = dens;
            float skin = cam.SkinProtect;
            if (SliderWithUndo("Skin Protect / Warmth", ref skin, 0f, 1f, "%.2f")) cam.SkinProtect = skin;
            float csat = cam.CamSatScale;
            if (SliderWithUndo("Sensor Saturation Scale", ref csat, 0f, 1.5f, "%.2f")) cam.CamSatScale = csat;
            float knee = cam.KneeStart;
            if (SliderWithUndo("Highlight Knee Start", ref knee, 0.30f, 0.90f, "%.2f")) cam.KneeStart = knee;
            float roll = cam.RollOffStrength;
            if (SliderWithUndo("Highlight Roll-Off", ref roll, 0f, 1f, "%.2f")) cam.RollOffStrength = roll;
            float hdes = cam.HighlightDesat;
            if (SliderWithUndo("Highlight Desaturation", ref hdes, 0f, 1f, "%.2f")) cam.HighlightDesat = hdes;
            float toe = cam.ShadowToe;
            if (SliderWithUndo("Shadow Toe / Matte Lift", ref toe, -0.20f, 0.30f, "%+.3f")) cam.ShadowToe = toe;
            float bw = cam.BWStrength;
            if (SliderWithUndo("Monochrome B&W Strength", ref bw, 0f, 1f, "%.2f", 0f)) cam.BWStrength = bw;

            ImGui.BeginDisabled(cam.BWStrength <= 0.001f);
            Vector3 bwMix = cam.BWMix;
            if (DragFloat3WithUndo("B&W Channel Mix (R, G, B)", ref bwMix, 0.01f, 0f, 1f)) cam.BWMix = bwMix;
            ImGui.EndDisabled();

            if (ImGui.TreeNode("3x3 Sensor Color Matrix (Advanced)"))
            {
                Vector3 r0 = cam.MatrixRow0, r1 = cam.MatrixRow1, r2 = cam.MatrixRow2;
                if (DragFloat3WithUndo("Red Row", ref r0, 0.005f, -0.5f, 1.5f)) cam.MatrixRow0 = r0;
                if (DragFloat3WithUndo("Green Row", ref r1, 0.005f, -0.5f, 1.5f)) cam.MatrixRow1 = r1;
                if (DragFloat3WithUndo("Blue Row", ref r2, 0.005f, -0.5f, 1.5f)) cam.MatrixRow2 = r2;
                ImGui.TreePop();
            }
        }

        ImGui.PopItemWidth();
        if (!string.IsNullOrEmpty(_statusToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_statusToast);
            ImGui.PopStyleColor();
        }
    }

    // ========================================================================
    //  TAB 2 — LENS OPTICS & 3D TARGET EYE-AF DOF (NO RIGHT-CLICK RESET)
    // ========================================================================
    private void DrawLensDofTab(float effectiveFocalMm)
    {
        var opt = _state.Current.Optics;

        float syncRowY = ImGui.GetCursorPosY();
        float syncRightX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        Vector2 syncRstSize = new(26f, 22f);

        bool autoSync = _state.AutoSyncLensWithCamera;
        if (ImGui.Checkbox("Auto-Sync Sensor & Lens on Camera Change", ref autoSync))
            _state.AutoSyncLensWithCamera = autoSync;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("OFF (Default): Switching Camera ISP keeps your current Lens & DoF unchanged.\nStarter Looks in Presets always apply their signature Lens & DoF.");

        ImGui.SameLine(0, 8);
        float rstLensX = MathF.Max(ImGui.GetCursorPosX(), syncRightX - syncRstSize.X);
        ImGui.SetCursorPos(new Vector2(rstLensX, syncRowY));
        if (StudioIconButtons.DrawToolResetButton("##dof_rst_lens", syncRstSize,
            "Reset Sensor & Lens to Current Camera's Signature Lens\n(Undoable via Undo button)"))
            _state.ResetOpticsToCurrentCamera();

        ImGui.SetCursorPosY(syncRowY + MathF.Max(ImGui.GetFrameHeight(), syncRstSize.Y) + 4f);

        ImGui.Separator();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (_stackedDof != null && ImGui.CollapsingHeader("GPose Optical Stack (True Physical Bokeh — 0% Hair Halo)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool inGpose = _clientState.IsGPosing;
            bool isBusy = _stackedDof.Phase != OpticalStackPhase.Idle;

            int fIdx = _stackedDof.SelectedFramesIndex;
            if (isBusy) ImGui.BeginDisabled();
            if (ImGui.Combo("Stack Samples", ref fIdx, "32 Frames (Fast)\064 Frames (Balanced)\0128 Frames (Ultra Smooth)\0256 Frames (Cinema Still)\0"))
                _stackedDof.SelectedFramesIndex = Math.Clamp(fIdx, 0, StackedDofController.FrameCountPresets.Length - 1);
            if (isBusy) ImGui.EndDisabled();

            if (!isBusy)
            {
                bool canStart = inGpose && _state.DoFEnabled;
                if (!canStart) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.52f, 0.42f, 0.92f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.66f, 0.54f, 1.00f));
                if (ImGui.Button("Capture Optical Stack (Freeze Pose First)"))
                    _stackedDof.RequestCapture();
                ImGui.PopStyleColor(2);
                if (!canStart) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Steps the GPose camera microscopically across your physical lens aperture and accumulates frames in linear RGBA16F (50% less 4K/8K VRAM).\nProduces 100% real optical bokeh with ZERO hair/transparency haloing.\nRequires: GPose active, Lens DoF ON, and pose/motion frozen.");
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.66f, 0.22f, 0.22f, 0.95f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.80f, 0.28f, 0.28f, 1.00f));
                if (ImGui.Button(_stackedDof.Phase == OpticalStackPhase.Hold ? "Clear Held Stack (Resume Live)" : "Cancel Optical Stack"))
                    _stackedDof.StopAndClear("Cleared.");
                ImGui.PopStyleColor(2);
            }

            bool autoRestack = _stackedDof.AutoRestackOnUpscale;
            if (ImGui.Checkbox("Auto-Stack on 4K/8K Upscale (XIVWindowResizer)", ref autoRestack))
                _stackedDof.AutoRestackOnUpscale = autoRestack;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("When you upscale GPose (e.g. 1.00x -> 2.00x 4K in XIVWindowResizer), waits for ReShade resize to settle then automatically runs Optical Stack.\nResizing back down to 1.00x automatically clears the held stack and resumes live preview!");

            if (_stackedDof.Phase is OpticalStackPhase.WarmUp or OpticalStackPhase.Run or OpticalStackPhase.Tail)
            {
                ImGui.ProgressBar(_stackedDof.Progress01, new Vector2(-1f, 0f),
                    $"{_stackedDof.CapturedFrames} / {_stackedDof.TargetFrames} frames");
            }

            if (!string.IsNullOrEmpty(_stackedDof.StatusMessage))
            {
                Vector4 msgCol = _stackedDof.Phase == OpticalStackPhase.Hold
                    ? new Vector4(0.32f, 0.96f, 0.62f, 1f)
                    : (_stackedDof.Phase == OpticalStackPhase.Idle
                        ? new Vector4(1.00f, 0.78f, 0.30f, 1f)
                        : new Vector4(0.45f, 0.88f, 1.00f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, msgCol);
                ImGui.TextWrapped(_stackedDof.StatusMessage);
                ImGui.PopStyleColor();
            }

            ImGui.TextDisabled($"Camera Hook: {_stackedDof.HookStatus}");
        }

        if (ImGui.CollapsingHeader("Focus & 3D Target Eye-AF", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int fm = opt.FocusMode;
            if (ImGui.Combo("Focus Mode", ref fm, FocusModes, FocusModes.Length)) { _state.PushUndo(); opt.FocusMode = fm; }

            if (opt.FocusMode == 0)
            {
                if (_cam.HasTargetTrack)
                {
                    string modeTag = _cam.TrackedUsingHeadBone ? "3D Head Bone" : "Height Offset";
                    ImGui.TextColored(new Vector4(0.35f, 0.92f, 0.62f, 1f),
                        $"Tracking: {_cam.TrackedSubjectName} [{modeTag}] ({_cam.TrackedDistanceMeters:F2}m) @ UV ({_cam.TrackedScreenUV.X:F2}, {_cam.TrackedScreenUV.Y:F2})");
                }
                else
                {
                    ImGui.TextColored(new Vector4(1.00f, 0.75f, 0.30f, 1f),
                        "Target off-screen or unavailable — falling back to Screen Point AF.");
                }

                if (!_cam.TrackedUsingHeadBone)
                {
                    float headY = opt.TargetHeadOffsetY;
                    if (SliderWithUndo("Fallback Face Height (m)", ref headY, 0.20f, 2.20f, "%.2f m")) opt.TargetHeadOffsetY = headY;
                }
            }
            else if (opt.FocusMode == 1)
            {
                float fx = opt.FocusPointX;
                if (SliderWithUndo("Focus Point X", ref fx, 0.0f, 1.0f, "%.3f")) opt.FocusPointX = fx;
                float fy = opt.FocusPointY;
                if (SliderWithUndo("Focus Point Y", ref fy, 0.0f, 1.0f, "%.3f")) opt.FocusPointY = fy;
            }
            else
            {
                float md = opt.ManualFocusMeters;
                if (SliderWithUndo("Manual Focus Distance (m)", ref md, 0.30f, 150.0f, "%.2f m")) opt.ManualFocusMeters = md;
            }

            if (opt.FocusMode != 2)
            {
                int afm = opt.AutoFocusMetering;
                if (ImGui.Combo("AF Metering Mode", ref afm, AfMeteringModes, AfMeteringModes.Length)) { _state.PushUndo(); opt.AutoFocusMetering = afm; }
                float afr = opt.AutoFocusRadius;
                if (SliderWithUndo("AF Zone Radius", ref afr, 0.002f, 0.060f, "%.3f")) opt.AutoFocusRadius = afr;
                float fspd = opt.FocusSpeed;
                if (SliderWithUndo("Focus Pull Speed", ref fspd, 0.5f, 20.0f, "%.1f")) opt.FocusSpeed = fspd;
            }
        }

        if (ImGui.CollapsingHeader("Portrait Auto-Blur (Keep Entire Subject Sharp)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool pOn = opt.PortraitAutoBlur;
            if (ImGui.Checkbox("Enable Portrait Auto-Blur (Subject Safe Zone + Max BG Blur)", ref pOn))
            {
                _state.PushUndo();
                opt.PortraitAutoBlur = pOn;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Smartphone-style Portrait Mode using FFXIV's true 32-bit 3D depth:\nKeeps your ENTIRE character (face, hair, hands, outfit, weapon) 100% sharp while melting the background to full Max Blur.\nTip: Switch Debug View to 'CoC Depth Map' — Green = Sharp Subject, Blue = Max Background Blur!");

            if (opt.PortraitAutoBlur)
            {
                ImGui.Indent(10f);
                float sz = opt.PortraitSubjectZone;
                if (SliderWithUndo("Subject Sharp Zone (m)", ref sz, 0.15f, 5.00f, "%.2f m", 0.75f))
                    opt.PortraitSubjectZone = sz;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Depth thickness kept 100% razor-sharp around your character (~0.60-0.90m for solo portrait, ~1.50-2.50m for duo/group).");

                float bf = opt.PortraitBgFalloff;
                if (SliderWithUndo("Background Falloff (m)", ref bf, 0.10f, 4.00f, "%.2f m", 0.65f))
                    opt.PortraitBgFalloff = bf;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Distance behind the subject over which the background smoothly ramps to full Max Blur.\nLower = punchier separation; Higher = gentler floor/ground gradient.");

                bool bFg = opt.PortraitBlurForeground;
                if (ImGui.Checkbox("Also Blur Near Foreground", ref bFg)) { _state.PushUndo(); opt.PortraitBlurForeground = bFg; }
                ImGui.SameLine(0, 12);
                bool aStk = opt.PortraitApplyToStack;
                if (ImGui.Checkbox("Keep Subject Sharp in Optical Stack", ref aStk)) { _state.PushUndo(); opt.PortraitApplyToStack = aStk; }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("During Stacked Optical DoF, automatically drives the physical stack aperture from Max Blur (ignoring f-number) for full creamy background bokeh while keeping your entire character pin-sharp & 0%-halo on outer hair tips.");
                ImGui.Unindent(10f);
            }
        }

        if (ImGui.CollapsingHeader("Camera Sensor & Lens Optics", ImGuiTreeNodeFlags.DefaultOpen))
        {
            Vector2 sensBtn = new(30f, 24f);
            float sBaseX = ImGui.GetCursorPosX();
            float sRowY  = ImGui.GetCursorPosY();
            float sTextY = sRowY + MathF.Max(0f, (sensBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
            float sIconX = sBaseX + 98f; // Fixed column X so icons NEVER shift when changing format!

            ImGui.SetCursorPos(new Vector2(sBaseX, sTextY));
            ImGui.TextDisabled("Sensor Format:");

            ImGui.SameLine();
            ImGui.SetCursorPos(new Vector2(sIconX, sRowY));
            if (StudioIconButtons.DrawSensorFormatButton("##sens_mf", 0, opt.SensorWidth >= 48.0f, sensBtn,
                "Medium Format (53.7mm)\nUltra-shallow creamy Hasselblad X2D / GFX depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 53.7f; }

            ImGui.SameLine(0, 4); ImGui.SetCursorPosY(sRowY);
            if (StudioIconButtons.DrawSensorFormatButton("##sens_ff", 1, opt.SensorWidth >= 31.0f && opt.SensorWidth < 48.0f, sensBtn,
                "Full Frame 35mm (36.0mm)\nClassic Leica / Sony / Canon / Nikon full-frame depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 36.0f; }

            ImGui.SameLine(0, 4); ImGui.SetCursorPosY(sRowY);
            if (StudioIconButtons.DrawSensorFormatButton("##sens_apsc", 2, opt.SensorWidth < 31.0f, sensBtn,
                "APS-C Crop (23.5mm)\nClassic Fujifilm X-Trans / cinema Super35 depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 23.5f; }

            // Show active format name cleanly to the RIGHT of the fixed icons
            ImGui.SameLine(0, 10); ImGui.SetCursorPosY(sTextY);
            Vector4 fmtCol = opt.SensorWidth >= 48.0f
                ? new(1.00f, 0.80f, 0.30f, 1f)
                : (opt.SensorWidth >= 31.0f ? new(0.28f, 0.88f, 1.00f, 1f) : new(0.32f, 0.94f, 0.62f, 1f));
            ImGui.TextColored(fmtCol, opt.SensorFormatLabel);

            ImGui.SetCursorPos(new Vector2(sBaseX, sRowY + sensBtn.Y + 6f));

            float sw = opt.SensorWidth;
            if (SliderWithUndo("Sensor Width (mm)", ref sw, 8.0f, 70.0f, "%.1f mm")) opt.SensorWidth = sw;

            bool syncFov = opt.SyncFocalLengthToCamera;
            if (ImGui.Checkbox("Sync Focal Length to Live GPose Zoom / FOV", ref syncFov)) { _state.PushUndo(); opt.SyncFocalLengthToCamera = syncFov; }

            if (opt.SyncFocalLengthToCamera && _cam.HasCamera)
                ImGui.TextColored(new Vector4(0.45f, 0.85f, 1.0f, 1f), $"Live Camera FOV: {_cam.FovDeg:F1}°  ->  Effective Focal Length: {effectiveFocalMm:F1} mm");
            else
            {
                float fl = opt.FocalLength;
                if (SliderWithUndo("Focal Length (mm)", ref fl, 14.0f, 200.0f, "%.0f mm")) opt.FocalLength = fl;
            }

            float fn = opt.FNumber;
            if (SliderWithUndo("Aperture (f-stop)", ref fn, 0.95f, 16.0f, "f/%.2f")) opt.FNumber = fn;
            float bs = opt.BlurScale;
            if (SliderWithUndo("Blur Strength Multiplier", ref bs, 0.05f, 1.50f, "%.2f")) opt.BlurScale = bs;
            float mb = opt.MaxBlur;
            if (SliderWithUndo("Max Blur Radius (px)", ref mb, 6.0f, 72.0f, "%.0f px")) opt.MaxBlur = mb;
            float fmDist = opt.FarMeters;
            if (SliderWithUndo("Depth Scale (Far Meters)", ref fmDist, 20.0f, 500.0f, "%.0f m")) opt.FarMeters = fmDist;
        }

        if (ImGui.CollapsingHeader("Bokeh Geometry & Vintage Character"))
        {
            int bl = opt.Blades;
            if (SliderIntWithUndo("Aperture Blades (0 = Round)", ref bl, 0, 12)) opt.Blades = bl;
            float bc = opt.BladeCurvature;
            if (SliderWithUndo("Blade Roundness", ref bc, 0.0f, 1.0f, "%.2f")) opt.BladeCurvature = bc;
            float br = opt.BladeRotation;
            if (SliderWithUndo("Blade Rotation (deg)", ref br, 0.0f, 360.0f, "%.0f°")) opt.BladeRotation = br;
            float ana = opt.AnamorphicRatio;
            if (SliderWithUndo("Anamorphic Squeeze", ref ana, 1.0f, 2.2f, "%.2fx")) opt.AnamorphicRatio = ana;
            float hlb = opt.HighlightBoost;
            if (SliderWithUndo("Bokeh Highlight Boost", ref hlb, 0.0f, 25.0f, "%.1f")) opt.HighlightBoost = hlb;
            float hlt = opt.HighlightThreshold;
            if (SliderWithUndo("Highlight Threshold", ref hlt, 0.10f, 1.0f, "%.2f")) opt.HighlightThreshold = hlt;
            float eb = opt.EdgeBright;
            if (SliderWithUndo("Bokeh Edge Ring (Spherical)", ref eb, 0.0f, 1.0f, "%.2f")) opt.EdgeBright = eb;
            float ce = opt.CatEye;
            if (SliderWithUndo("Cat-Eye Vignetting", ref ce, 0.0f, 1.0f, "%.2f")) opt.CatEye = ce;
            float ca = opt.ChromaticAberration;
            if (SliderWithUndo("Longitudinal CA (LoCA)", ref ca, 0.0f, 0.60f, "%.2f")) opt.ChromaticAberration = ca;
        }

        if (ImGui.CollapsingHeader("Quality & Focus Diagnostics"))
        {
            int smp = opt.Samples;
            if (SliderIntWithUndo("Bokeh Samples", ref smp, 24, 192)) opt.Samples = smp;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("56-96: Balanced daily GPose preview.\n128-192: Ultra-smooth large bokeh for final screenshots (higher GPU cost).");
            bool jit = opt.UseJitter;
            if (ImGui.Checkbox("IGN Spiral Jitter", ref jit)) opt.UseJitter = jit;
            ImGui.SameLine();
            bool pf = opt.EnablePostFilter;
            if (ImGui.Checkbox("4-Tap Tent Post-Filter", ref pf)) opt.EnablePostFilter = pf;
            int dbg = _state.DoFDebugMode;
            if (ImGui.Combo("DoF Debug View", ref dbg, DofDebugModes, DofDebugModes.Length)) _state.DoFDebugMode = dbg;
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 3 — TONE & FINISH (RIGHT-CLICK RESET ENABLED)
    // ========================================================================
    private void DrawToneTab()
    {
        var look = _state.Current;
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (ImGui.CollapsingHeader("White Balance & Exposure", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Temperature;
            if (SliderWithUndo("Temperature (Cool <-> Warm)", ref v, -1f, 1f, "%+.3f", 0f)) look.Temperature = v;
            v = look.Tint;
            if (SliderWithUndo("Tint (Green <-> Magenta)", ref v, -1f, 1f, "%+.3f", 0f)) look.Tint = v;
            v = look.Exposure;
            if (SliderWithUndo("Exposure (EV)", ref v, -3f, 3f, "%+.2f EV", 0f)) look.Exposure = v;
            v = look.Contrast;
            if (SliderWithUndo("Contrast (Pivot)", ref v, -1f, 1f, "%+.2f", 0f)) look.Contrast = v;
            v = look.ContrastPivot;
            if (SliderWithUndo("Contrast Pivot", ref v, 0.05f, 0.85f, "%.3f", 0.435f)) look.ContrastPivot = v;
        }

        if (ImGui.CollapsingHeader("Lightroom Tone Zones", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Highlights;
            if (SliderWithUndo("Highlights", ref v, -1f, 1f, "%+.2f", 0f)) look.Highlights = v;
            v = look.Shadows;
            if (SliderWithUndo("Shadows", ref v, -1f, 1f, "%+.2f", 0f)) look.Shadows = v;
            v = look.Whites;
            if (SliderWithUndo("Whites", ref v, -1f, 1f, "%+.2f", 0f)) look.Whites = v;
            v = look.Blacks;
            if (SliderWithUndo("Blacks (Crush / Matte)", ref v, -1f, 1f, "%+.2f", 0f)) look.Blacks = v;
        }

        if (ImGui.CollapsingHeader("Local Contrast (Half-Res Bilateral Clarity)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Clarity;
            if (SliderWithUndo("Clarity Strength", ref v, -1f, 1f, "%+.2f", 0f)) look.Clarity = v;
            v = look.ClarityRadius;
            if (SliderWithUndo("Clarity Radius", ref v, 0.5f, 4.0f, "%.2f", 1.75f)) look.ClarityRadius = v;
            v = look.ClarityEdgeProtect;
            if (SliderWithUndo("Anti-Halo Edge Protect", ref v, 0f, 1f, "%.2f", 0.65f)) look.ClarityEdgeProtect = v;
        }

        if (ImGui.CollapsingHeader("Filmic Tonemap & Soft Light Pop", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int tm = look.TonemapMode;
            if (ImGui.Combo("Filmic Tonemapper", ref tm, TonemapModes, TonemapModes.Length)) { _state.PushUndo(); look.TonemapMode = tm; }
            ImGui.BeginDisabled(look.TonemapMode == 0);
            float tb = look.TonemapBlend;
            if (SliderWithUndo("Tonemap Blend", ref tb, 0f, 1f, "%.2f", 1.0f)) look.TonemapBlend = tb;
            ImGui.EndDisabled();

            float sl = look.SoftLightOpacity;
            if (SliderWithUndo("Photoshop Soft Light Pop", ref sl, 0f, 1f, "%.2f", 0f)) look.SoftLightOpacity = sl;
            ImGui.BeginDisabled(look.SoftLightOpacity <= 0.001f);
            float s1 = look.SoftLightShadowProtect;
            if (SliderWithUndo("Soft Light Shadow Protect", ref s1, 0f, 1f, "%.2f", 0f)) look.SoftLightShadowProtect = s1;
            float s2 = look.SoftLightHighlightProtect;
            if (SliderWithUndo("Soft Light Highlight Protect", ref s2, 0f, 1f, "%.2f", 0f)) look.SoftLightHighlightProtect = s2;
            float s3 = look.SoftLightChromaControl;
            if (SliderWithUndo("Soft Light Color Boost", ref s3, 0f, 1f, "%.2f", 1.0f)) look.SoftLightChromaControl = s3;
            ImGui.EndDisabled();

            bool dither = look.EnableDithering;
            if (ImGui.Checkbox("8-Bit Triangular IGN Dithering (Anti-Banding)", ref dither)) look.EnableDithering = dither;
        }

        if (ImGui.CollapsingHeader("Object / Subject Masking (Color Pop & Isolated Grading)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int mm = look.MaskMode;
            if (ImGui.Combo("Mask Target", ref mm, "Off (Full Frame)\0Subject Only (Character)\0Background Only\0"))
            {
                _state.PushUndo();
                look.MaskMode = mm;
                if (mm == 0) look.MaskShowOverlay = false;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Isolate color grading to just your character or just the background.\nIn 'Subject Only' mode you can also turn the background pure B&W or dim it independently!");

            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("1-Click B&W BG"))
            {
                _state.PushUndo();
                look.MaskMode = 1;
                look.MaskAutoTrack = true;
                look.MaskBgSaturation = -1.0f;
                _state.GradingEnabled = true;
                _statusToast = "Applied 1-Click Subject Color Pop (B&W Background)";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Instantly sets Subject Only + Background Saturation -100% (Pure B&W background while keeping your character in full color).");

            if (look.MaskMode > 0)
            {
                bool autoTrk = look.MaskAutoTrack;
                if (ImGui.Checkbox("Auto-Track Character Depth (3D Target Lock)", ref autoTrk))
                {
                    _state.PushUndo();
                    look.MaskAutoTrack = autoTrk;
                }
                if (look.MaskAutoTrack && _cam.HasTargetTrack)
                {
                    ImGui.SameLine(0, 8);
                    ImGui.TextColored(new Vector4(0.32f, 0.94f, 0.62f, 1f), $"Locked: {_cam.TrackedDistanceMeters:F2} m");
                }
                else if (!look.MaskAutoTrack)
                {
                    float md = look.MaskManualDepth;
                    if (SliderWithUndo("Manual Object Depth (m)", ref md, 0.25f, 40.0f, "%.2f m", 3.0f)) look.MaskManualDepth = md;
                }

                float mz = look.MaskZoneMeters;
                if (SliderWithUndo("Subject Depth Zone (m)", ref mz, 0.20f, 15.0f, "%.2f m", 1.20f)) look.MaskZoneMeters = mz;
                float mf = look.MaskFeatherMeters;
                if (SliderWithUndo("Mask Edge Feather (m)", ref mf, 0.02f, 4.0f, "%.2f m", 0.35f)) look.MaskFeatherMeters = mf;

                if (look.MaskMode == 1)
                {
                    float bgSatPct = look.MaskBgSaturation * 100f;
                    if (SliderWithUndo("Background Saturation", ref bgSatPct, -100f, 50f, "%+.0f%% (-100%% = B&W)", 0f))
                        look.MaskBgSaturation = bgSatPct / 100f;

                    float bgEv = look.MaskBgExposureEV;
                    if (SliderWithUndo("Background Exposure", ref bgEv, -2.5f, 1.0f, "%+.2f EV", 0f))
                        look.MaskBgExposureEV = bgEv;
                }

                bool showOv = look.MaskShowOverlay;
                if (ImGui.Checkbox("Show Mask Overlay (Preview Affected Area)", ref showOv))
                    look.MaskShowOverlay = showOv;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Highlights the masked area in translucent pink while adjusting Depth Zone & Feather (never saved to presets).");
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 4 — COLOR WHEELS & 6-BAND SELECTIVE HSL (RIGHT-CLICK RESET ENABLED)
    // ========================================================================
    private void DrawWheelsAndHslTab()
    {
        var look = _state.Current;

        if (ImGui.CollapsingHeader("3-Way Color Wheels (Lift / Gamma / Gain)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float ws = look.WheelsStrength;
            if (SliderWithUndo("Wheels Sensitivity", ref ws, 0f, 1f, "%.2f", 0.35f)) look.WheelsStrength = ws;

            float availW = ImGui.GetContentRegionAvail().X;
            float wheelR = Math.Clamp((availW - 36f) / 6f, 52f, 76f);

            Vector3 lift = look.LiftColor;
            if (ColorWheelWidget.Draw("lift", "Lift (Shadows)", ref lift, wheelR, _state.PushUndo)) look.LiftColor = lift;
            ImGui.SameLine(0, 14);
            Vector3 gamma = look.GammaColor;
            if (ColorWheelWidget.Draw("gamma", "Gamma (Mids)", ref gamma, wheelR, _state.PushUndo)) look.GammaColor = gamma;
            ImGui.SameLine(0, 14);
            Vector3 gain = look.GainColor;
            if (ColorWheelWidget.Draw("gain", "Gain (Highlights)", ref gain, wheelR, _state.PushUndo)) look.GainColor = gain;

            if (ImGui.SmallButton("Reset All Wheels"))
            {
                _state.PushUndo();
                look.LiftColor = new Vector3(0.5f);
                look.GammaColor = new Vector3(0.5f);
                look.GainColor = new Vector3(0.5f);
            }
        }

        if (ImGui.CollapsingHeader("Oklab Vibrance & Saturation", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Vibrance;
            if (SliderWithUndo("Vibrance (Skin-Tone Safe)", ref v, -1f, 1f, "%+.2f", 0f)) look.Vibrance = v;
            v = look.Saturation;
            if (SliderWithUndo("Saturation (Oklab)", ref v, -1f, 1f, "%+.2f", 0f)) look.Saturation = v;
        }

        if (ImGui.CollapsingHeader("6-Band Selective HSL", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool enHsl = look.EnableUserHSL;
            if (ImGui.Checkbox("Enable 6-Band Selective HSL", ref enHsl)) { _state.PushUndo(); look.EnableUserHSL = enHsl; }
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset HSL"))
            {
                _state.PushUndo();
                for (int i = 0; i < 6; i++) look.UserHSL[i] = Vector3.Zero;
            }

            if (look.EnableUserHSL)
            {
                const float labelColW = 132f;
                const float gap = 4f;
                float availCells = MathF.Max(150f, ImGui.GetContentRegionAvail().X - labelColW);
                float cellW = MathF.Floor((availCells - gap * 2f) / 3f);

                ImGui.TextDisabled("Color Band");
                ImGui.SameLine(labelColW + 8f); ImGui.TextDisabled("Hue");
                ImGui.SameLine(labelColW + 8f + cellW + gap); ImGui.TextDisabled("Saturation");
                ImGui.SameLine(labelColW + 8f + (cellW + gap) * 2f); ImGui.TextDisabled("Luminance");

                for (int i = 0; i < 6; i++)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.PushStyleColor(ImGuiCol.Text, HslBandColors[i]);
                    ImGui.TextUnformatted(HslBandNames[i]);
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"{HslBandNames[i]} — Right-click label to reset entire band to 0.");
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && look.UserHSL[i] != Vector3.Zero)
                        {
                            _state.PushUndo();
                            look.UserHSL[i] = Vector3.Zero;
                        }
                    }

                    Vector3 hsl = look.UserHSL[i];
                    bool bandChanged = false;

                    ImGui.SameLine(labelColW + 8f);
                    ImGui.SetNextItemWidth(cellW);
                    float h = hsl.X;
                    if (DragFloatWithUndo($"##hsl_h_{i}", ref h, 0.008f, -1f, 1f, "%+.2f")) { hsl.X = h; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float s = hsl.Y;
                    if (DragFloatWithUndo($"##hsl_s_{i}", ref s, 0.008f, -1f, 1f, "%+.2f")) { hsl.Y = s; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float l = hsl.Z;
                    if (DragFloatWithUndo($"##hsl_l_{i}", ref l, 0.008f, -1f, 1f, "%+.2f")) { hsl.Z = l; bandChanged = true; }

                    if (bandChanged) look.UserHSL[i] = hsl;
                }
                ImGui.TextDisabled("Tip: Right-click any Hue/Sat/Luma cell (or band name) to reset to 0.");
            }
        }
    }

    // ========================================================================
    //  TAB 5 — INTERACTIVE SPLINE CURVES
    // ========================================================================
    private void DrawCurvesTab()
    {
        var look = _state.Current;

        int cm = look.CurveMode;
        if (ImGui.Combo("Active Channels", ref cm, CurveModes, CurveModes.Length)) { _state.PushUndo(); look.CurveMode = cm; }
        int mb = look.MasterBlendMode;
        if (ImGui.Combo("Master Blend Mode", ref mb, MasterBlendModes, MasterBlendModes.Length)) { _state.PushUndo(); look.MasterBlendMode = mb; }

        ImGui.Spacing();
        string[] chTips =
        [
            "Master (Luma) Curve\nAdjust overall brightness & S-curve contrast.",
            "Red Channel Curve\nShift Shadows/Midtones/Highlights Red <-> Cyan.",
            "Green Channel Curve\nShift Shadows/Midtones/Highlights Green <-> Magenta.",
            "Blue Channel Curve\nShift Shadows/Midtones/Highlights Blue <-> Yellow.",
        ];

        Vector2 cBtn  = new(28f, 24f);
        float cBaseX  = ImGui.GetCursorPosX();
        float cRowY   = ImGui.GetCursorPosY();
        float cRightX = cBaseX + Math.Clamp(ImGui.GetContentRegionAvail().X, 260f, 460f);

        for (int c = 0; c < 4; c++)
        {
            if (c > 0) { ImGui.SameLine(0, 4); ImGui.SetCursorPosY(cRowY); }
            if (StudioIconButtons.DrawCurveChannelButton($"##crv_ch_{c}", c, _activeCurveChannel == c, cBtn, chTips[c]))
                _activeCurveChannel = c;
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(cRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, cBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + cBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }

        string activeName = _activeCurveChannel switch { 1 => "Red", 2 => "Green", 3 => "Blue", _ => "Master (Luma)" };
        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(cRowY);
        if (StudioIconButtons.DrawCurveResetChannelButton("##crv_rst_ch", _activeCurveChannel, cBtn,
            $"Reset {activeName} Curve to Linear\n(Undoable via Undo button)"))
        {
            _state.PushUndo();
            var fresh = SplineMath.CreateIdentityPoints();
            switch (_activeCurveChannel)
            {
                case 0: look.MasterCurve = fresh; break;
                case 1: look.RedCurve = fresh; break;
                case 2: look.GreenCurve = fresh; break;
                case 3: look.BlueCurve = fresh; break;
            }
            _state.RebakeCurves();
        }

        // Far-right isolated Reset All Curves button aligned with canvas right edge
        ImGui.SameLine(0, 8);
        float rstAllX = MathF.Max(ImGui.GetCursorPosX(), cRightX - cBtn.X);
        ImGui.SetCursorPos(new Vector2(rstAllX, cRowY));
        if (StudioIconButtons.DrawCurveResetAllButton("##crv_rst_all", cBtn,
            "Reset ALL 4 Curves (Master, Red, Green, Blue)\n(Undoable via Undo button)"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateIdentityPoints();
            look.RedCurve = SplineMath.CreateIdentityPoints();
            look.GreenCurve = SplineMath.CreateIdentityPoints();
            look.BlueCurve = SplineMath.CreateIdentityPoints();
            _state.RebakeCurves();
        }

        ImGui.SetCursorPos(new Vector2(cBaseX, cRowY + cBtn.Y + 8f));
        float canvasW = Math.Clamp(ImGui.GetContentRegionAvail().X, 260f, 460f);
        if (_curveEditor.Draw(_state, _activeCurveChannel, canvasW, 250f))
            _state.RebakeCurves();

        ImGui.TextDisabled("Quick Curve Shapes:");
        ImGui.SameLine();
        if (ImGui.SmallButton("S-Curve"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.35f, 0f, 0f, -0.08f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Matte Film"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0.05f, 0.18f, -0.15f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.04f, 0.04f, 0.05f);
            look.GreenCurve = SplineMath.CreateParametricRgb(-0.04f, 0.0f, 0.0f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.05f, -0.04f, -0.10f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Teal & Orange"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0f, 0f, 0f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.20f, 0.10f, 0.25f);
            look.GreenCurve = SplineMath.CreateParametricRgb(0.05f, 0.0f, -0.08f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.30f, -0.10f, -0.35f);
            _state.RebakeCurves();
        }
    }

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
            bool isNone = string.Equals(activeStarter, "None", StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable("None (Reset to Neutral)##cg_none", isNone))
            {
                _state.ResetAll();
                _statusToast = "Applied look: None (Neutral)";
            }
            if (isNone) ImGui.SetItemDefaultFocus();
            ImGui.Spacing();

            foreach (string brand in StarterLooks.ColorGradeBrandOrder)
            {
                Vector4 hdrCol = brand switch
                {
                    "Dreamy"  => new Vector4(0.98f, 0.72f, 0.92f, 1f),
                    "Natural" => new Vector4(0.45f, 0.92f, 0.65f, 1f),
                    "Gothic"  => new Vector4(0.76f, 0.56f, 1.00f, 1f),
                    _         => new Vector4(1.00f, 0.85f, 0.25f, 1f),
                };
                ImGui.TextColored(hdrCol, "=========");
                ImGui.TextColored(hdrCol, $"{brand.ToUpperInvariant()} (5)");
                ImGui.TextColored(hdrCol, "=========");

                foreach (var recipe in StarterLooks.All)
                {
                    if (!string.Equals(recipe.Brand, brand, StringComparison.OrdinalIgnoreCase)) continue;

                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    if (ImGui.Selectable($"  {recipe.Name}##cg_{recipe.Brand}_{recipe.Name}", isSel))
                    {
                        var snap = recipe.BuildSnapshot(_cameraCatalog, _keepCameraOnColorGrade ? _state.Current : null);
                        snap.Optics = _state.Current.Optics.Clone(); // Never alter Lens DoF when picking a Color Grade Look
                        _state.LoadSnapshot(snap);
                        _state.GradingEnabled = true;
                        _statusToast = _keepCameraOnColorGrade
                            ? $"Applied color grade (kept Camera ISP): {display}"
                            : $"Applied color grade look: {display}";
                    }
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(recipe.Description))
                        ImGui.SetTooltip($"{display}\n{recipe.Description}");
                }
                ImGui.Spacing();
            }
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
            Vector4 yellowHeader = new(1.00f, 0.85f, 0.25f, 1f);

            bool isNone = string.Equals(activeStarter, "None", StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable("None (Reset to Neutral)##cam_none", isNone))
            {
                _state.ResetAll();
                _statusToast = "Applied look: None (Neutral)";
            }
            if (isNone) ImGui.SetItemDefaultFocus();
            ImGui.Spacing();

            foreach (string brand in StarterLooks.CameraBrandOrder)
            {
                ImGui.TextColored(yellowHeader, "=========");
                ImGui.TextColored(yellowHeader, brand.ToUpperInvariant());
                ImGui.TextColored(yellowHeader, "=========");

                foreach (var recipe in StarterLooks.All)
                {
                    if (!string.Equals(recipe.Brand, brand, StringComparison.OrdinalIgnoreCase)) continue;

                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    if (ImGui.Selectable($"  {recipe.Name}##cam_{recipe.Brand}_{recipe.Name}", isSel))
                    {
                        var snap = recipe.BuildSnapshot(_cameraCatalog);
                        snap.Optics = _state.Current.Optics.Clone();
                        OpticsPresetCatalog.ApplyLensToExisting(snap.Optics, recipe.CameraId);
                        _state.LoadSnapshot(snap);
                        _state.GradingEnabled = true;
                        _statusToast = $"Applied camera look: {display}";
                    }
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(recipe.Description))
                        ImGui.SetTooltip($"{display}\n{recipe.Description}");
                }
                ImGui.Spacing();
            }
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

    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt, float? rightClickResetVal = null)
    {
        bool changed = StudioTheme.SliderFloatGlass(label, ref val, min, max, fmt);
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
