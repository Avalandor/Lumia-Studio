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
    private readonly StudioState _studio;
    private readonly SsgiState _ssgi;
    private readonly GodRaysState _godRays;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly string _presetDir;
    private readonly IesProfileManager _iesManager;
    private readonly IKeyState _keyState;
    private readonly StudioConfig? _config;
    private readonly Action? _saveConfig;
    private readonly PresetProfileWindow? _profileWindow;
    private readonly LightingHistory _history = new();
    private bool _wasDelKeyDown = false;
    private int  _lastDelCheckFrame = -1;

    private int _activeTab = 0; // 0=Lights, 1=Darkroom/Material, 2=Shadows, 3=SSGI/AO, 4=GodRays, 5=Presets
    private string _newPresetName = string.Empty;
    private string _presetStatus = string.Empty;
    private UserPresetSnapshot _presetStore = UserPresetSnapshot.Empty;
    private string _selectedPresetGroup = string.Empty;
    private string _newPresetGroup = string.Empty;
    private string _movePresetNewGroup = string.Empty;
    private string _presetSearch = string.Empty;
    private readonly HashSet<string> _collapsedPresetGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly PresetSelectionState _presetSelection = new();
    private bool _wasGizmoUsing = false;
    private bool _wasGodRaysGizmoUsing = false;
    private Vector3 _dragPivot = Vector3.Zero;
    private Matrix4x4 _dragModel = Matrix4x4.Identity;
    private Quaternion _dragStartBasisQ = Quaternion.Identity;
    private bool _gizmoLocalSpace = false; // false=World, true=Local
    private readonly List<(int Idx, Vector3 Pos, Vector3 Tgt, Vector3 Mid, float Size, float PlaneH, float SpotAng, Vector3 Euler)> _dragSnapshots = [];
    private readonly TransformWidget _transformWidget = new();
    private Vector3 _groupEulerDeg = Vector3.Zero;
    private Vector3 _groupDragEuler = Vector3.Zero;
    private Vector3 _groupScale3 = Vector3.One;

    private static readonly string[] LightTypes =
        ["Softbox (Area)", "Spotlight (Cone)", "Point Light", "Directional (Sun)", "Tube Light (LED Bar)", "Ring Light (Halo)", "Spline Light (3D Curve)", "Plane Light (Rect)", "IES Light (Photometric)", "Spiral Light (3D Helix)", "Sphere Light (Neon Orb)"];
    private static readonly string[] LightTypeBadges = ["SOFT", "SPOT", "PNT", "SUN", "TUBE", "RING", "SPLN", "PLN", "IES", "SPIR", "ORB"];
    private static readonly string[] GoboTypes =
    [
        "None",
        "Window Blinds",
        "Vertical Slats",
        "Studio Ring",
        "Window Pane (Cross)",
        "Cathedral Arch",
        "Dappled Foliage",
        "Palm Fronds",
        "Diamond Lattice",
        "Perforated Dots",
        "Radial Sunburst",
        "Stained Glass (Color)",
        "Disco Ball (Prism)",
    ];
    private static readonly string[] SplineShapeTypes = ["Smooth Arch (Bezier)", "S-Curve Wave", "Closed Halo Loop"];
    private static readonly string[] SpiralStyleTypes = ["Single Helix", "Double Helix (DNA)", "Tapered Vortex", "Spindle Coil", "Flat Spiral (Portal)"];
    private static readonly string[] SphereStyleTypes = ["Solid Neon", "Hollow Rim (Plasma)", "Soft Frosted (Moon)", "Disco Mirror Ball (360°)"];
    private static readonly string[] SpawnAnchorModes =
        ["Camera Focus (Brio/Ktisis)", "Selected Target (GPose)", "Local Player"];
    private static readonly string[] LightDebugViews =
    [
        "Final Studio Output",
        "Studio Light Contribution Only",
        "Shadow Buffer (Lights 1-3 RGB)",
        "Reconstructed Normals",
        "Before / After Split Screen",
        "Progressive Shadow Convergence",
        "G-Buffer RT0 Inspector (RGB | Alpha)",
        "G-Buffer RT1 Inspector (RGB | Alpha)",
        "G-Buffer RT2 Inspector (RGB | Alpha)",
    ];
    private static readonly string[] SsgiQualityModes =
        ["Auto (GPose Ultra / Gameplay Fast)", "Manual Custom Sliders"];
    private static readonly string[] SsgiDebugViews =
    [
        "Normal Output",
        "Indirect GI Bounce Only",
        "AO Visibility Only",
        "Combined Lighting (GI + AO)",
        "Reconstructed Normals",
        "Before / After Split Screen",
        "Temporal History Confidence",
    ];
    private static readonly string[] GodRaysSourceModes =
        ["Directional Angle (Parallel)", "Screen Source (2D Pad + Drag)", "3D World Source (3D Gizmo)", "Link Studio Light"];
    private static readonly string[] GodRaysDebugViews =
        ["Normal Output", "Bright Pass Mask", "Rays Only"];
    private static readonly Vector4[] GizmoPalette =
    [
        new(1.00f, 0.78f, 0.15f, 1f), // Gold
        new(0.15f, 0.85f, 1.00f, 1f), // Cyan
        new(1.00f, 0.25f, 0.85f, 1f), // Magenta
        new(0.35f, 1.00f, 0.40f, 1f), // Lime
        new(1.00f, 0.48f, 0.15f, 1f), // Orange
        new(0.62f, 0.40f, 1.00f, 1f), // Violet
        new(0.20f, 1.00f, 0.80f, 1f), // Mint
        new(1.00f, 0.35f, 0.45f, 1f), // Coral
        new(0.95f, 0.92f, 0.35f, 1f), // Lemon
        new(0.45f, 0.72f, 1.00f, 1f), // Sky
        new(1.00f, 0.60f, 0.80f, 1f), // Rose
        new(0.65f, 1.00f, 0.55f, 1f), // Pistachio
    ];

    public LightingView(
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        SharedCameraTracker cam,
        IClientState clientState,
        ITargetManager targetManager,
        IObjectTable objectTable,
        string presetDir,
        IesProfileManager iesManager,
        IKeyState keyState,
        StudioConfig? config = null,
        Action? saveConfig = null,
        PresetProfileWindow? profileWindow = null)
    {
        _studio = studio;
        _ssgi = ssgi;
        _godRays = godRays;
        _cam = cam;
        _clientState = clientState;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _presetDir = presetDir;
        _iesManager = iesManager;
        _keyState = keyState;
        _config = config;
        _saveConfig = saveConfig;
        _profileWindow = profileWindow;
        RefreshPresetList();
    }

    private bool IsAltHeld()   => ImGui.GetIO().KeyAlt   || _keyState[VirtualKey.MENU];
    private bool IsShiftHeld() => ImGui.GetIO().KeyShift || _keyState[VirtualKey.SHIFT];

    private bool PollDeleteJustPressed()
    {
        int f = ImGui.GetFrameCount();
        if (f == _lastDelCheckFrame) return false;
        _lastDelCheckFrame = f;

        bool delDown = _keyState[VirtualKey.DELETE] || ImGui.IsKeyDown(ImGuiKey.Delete);
        bool justPressed = delDown && !_wasDelKeyDown;
        _wasDelKeyDown = delDown;
        return justPressed;
    }

    private void PushUndo() => _history.PushUndo(_studio, _ssgi, _godRays);

    public StudioIconButtons.ToggleVisualState GetLightVisualState()
    {
        if (!_studio.BridgeActive) return StudioIconButtons.ToggleVisualState.Off;
        if (!_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public StudioIconButtons.ToggleVisualState GetSsgiVisualState()
    {
        if (!_ssgi.Enabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_ssgi.GposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public StudioIconButtons.ToggleVisualState GetGodRaysVisualState()
    {
        if (!_godRays.Enabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_godRays.GposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public void DrawWorkspace(
        Action<Vector2> drawVerticalPreviewTool,
        ShaderConnectionStatus godRaysStatus = ShaderConnectionStatus.ShaderEnabled,
        bool godRaysHasUniforms = true,
        Action<Vector2>? drawPopoutTool = null,
        bool globalSnap45 = false,
        Action<Vector2>? drawViewfinderTool = null,
        Action<Vector2>? drawCompareTool = null)
    {
        _transformWidget.Snap45Enabled = globalSnap45;
        DrawStickyHeader(drawVerticalPreviewTool, drawPopoutTool, drawViewfinderTool, drawCompareTool);

        int prevTab = _activeTab;
        _activeTab = StudioIconButtons.DrawLightingTabBar(_activeTab);
        ImGui.Spacing();

        if (StudioTheme.BeginScrollChild("##LightingTabScrollContent", Vector2.Zero))
        {
            if (_activeTab != prevTab)
                ImGui.SetScrollY(0f);

            switch (_activeTab)
            {
                case 0: DrawLightsTab(); break;
                case 1: DrawDarkroomMaterialTab(); break;
                case 2: DrawShadowsTab(); break;
                case 3: DrawSsgiTab(); break;
                case 4: DrawGodRaysTab(godRaysStatus, godRaysHasUniforms); break;
                case 5: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action<Vector2> drawVerticalPreviewTool, Action<Vector2>? drawPopoutTool, Action<Vector2>? drawViewfinderTool, Action<Vector2>? drawCompareTool)
    {
        Vector2 iconSize = new(40f, 34f);
        float rowStartY = ImGui.GetCursorPosY();
        float centerOffsetY = MathF.Max(0f, (iconSize.Y - ImGui.GetFrameHeight()) * 0.5f);

        var lightState = GetLightVisualState();
        string lightTip = lightState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Studio Lighting: ON (LIVE GPose)\nClick to disable (0% GPU Passthrough).",
            StudioIconButtons.ToggleVisualState.Standby => "Studio Lighting: STANDBY (GPose Only)\nEnter /gpose to render 8-Light Studio Lighting.",
            _                                           => "Studio Lighting: OFF\nClick to enable 8-Light GPose Studio Lighting.",
        };
        if (StudioIconButtons.DrawLightToggleButton("##top_light_toggle", lightState, iconSize, lightTip))
        {
            _studio.BridgeActive = !_studio.BridgeActive;
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var ssgiState = GetSsgiVisualState();
        string ssgiTip = ssgiState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "SSGI & AO Engine: ON (LIVE)\nLive-FOV & Motion-Aware Global Illumination.\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "SSGI & AO Engine: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "SSGI & AO Engine: OFF\nClick to enable Live-FOV Global Illumination & AO.",
        };
        if (StudioIconButtons.DrawSsgiToggleButton("##top_ssgi_toggle", ssgiState, iconSize, ssgiTip))
            _ssgi.Enabled = !_ssgi.Enabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var raysState = GetGodRaysVisualState();
        string raysTip = raysState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "GodRays Engine: ON (LIVE)\n3D-Tracked Volumetric Light Shafts.\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "GodRays Engine: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "GodRays Engine: OFF\nClick to enable 3D-Tracked Volumetric GodRays.",
        };
        if (StudioIconButtons.DrawGodRaysToggleButton("##top_godrays_toggle", raysState, iconSize, raysTip))
            _godRays.Enabled = !_godRays.Enabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);
        if (StudioIconButtons.DrawPhotoModeToggleButton("##top_photomode", _studio.PhotoModeHideGizmos, new Vector2(34f, 34f),
            _studio.PhotoModeHideGizmos ? "Photo Mode: ON (All 3D Gizmos Hidden for Screenshot)\nClick to show gizmos."
                                        : "Photo Mode: OFF (3D Light Gizmos Visible)\nClick to hide gizmos cleanly for screenshot."))
            _studio.PhotoModeHideGizmos = !_studio.PhotoModeHideGizmos;

        float ctrlY = rowStartY + centerOffsetY;
        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        bool ssgiGpose = _ssgi.GposeOnly;
        if (ImGui.Checkbox("SSGI GPose", ref ssgiGpose))
            _ssgi.GposeOnly = ssgiGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict SSGI to GPose only (0% FPS cost in Gameplay).\nUncheck to run SSGI in Gameplay too.");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        string lightStatusText;
        Vector4? lightStatusCol;
        if (lightState == StudioIconButtons.ToggleVisualState.Active || ssgiState == StudioIconButtons.ToggleVisualState.Active || raysState == StudioIconButtons.ToggleVisualState.Active)
        {
            lightStatusText = _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE";
            lightStatusCol = StudioTheme.StatusGreen;
        }
        else if (lightState == StudioIconButtons.ToggleVisualState.Standby || ssgiState == StudioIconButtons.ToggleVisualState.Standby || raysState == StudioIconButtons.ToggleVisualState.Standby)
        {
            lightStatusText = "STANDBY";
            lightStatusCol = StudioTheme.StatusAmber;
        }
        else
        {
            lightStatusText = "OFF";
            lightStatusCol = null;
        }
        float badgeTargetX = ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(lightStatusText).X;
        if (badgeTargetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(badgeTargetX);
        if (lightStatusCol.HasValue)
            ImGui.TextColored(lightStatusCol.Value, lightStatusText);
        else
            ImGui.TextDisabled(lightStatusText);

        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Studio Vector Utility Toolbar (Undo / Redo | Align to Camera | ... Reset All)
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##ltb_undo", _history.CanUndo, toolSize,
            _history.CanUndo ? "Undo last Lighting & GI edit" : "Undo (nothing to undo)"))
            _history.Undo(_studio, _ssgi, _godRays);

        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##ltb_redo", _history.CanRedo, toolSize,
            _history.CanRedo ? "Redo last Lighting & GI edit" : "Redo (nothing to redo)"))
            _history.Redo(_studio, _ssgi, _godRays);

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        if (StudioIconButtons.DrawAlignToCameraButton("##ltb_align", _studio.Lights.Count > 0, toolSize,
            "Align Existing Rig to Active Camera PoV\nRotates & re-centers your lights to face the current camera (ideal after switching to Ktisis Camera #2!)."))
            AlignExistingRigToLiveCamera();

        // Far-right: [Viewfinder] [Vertical] + [Eye] [Popout] [Reset] (Eye/Popout/Reset locked to rightmost 3 slots across all workspaces)
        ImGui.SameLine(0, 8);
        int rightBtnCount = 2 + (drawCompareTool != null ? 1 : 0) + (drawPopoutTool != null ? 1 : 0) + (drawViewfinderTool != null ? 1 : 0);
        float rightGroupW = toolSize.X * rightBtnCount + 4f * (rightBtnCount - 1);
        float curRightX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - rightGroupW);
        if (drawViewfinderTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawViewfinderTool(toolSize);
            curRightX += toolSize.X + 4f;
        }
        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        drawVerticalPreviewTool(toolSize);
        curRightX += toolSize.X + 4f;
        if (drawCompareTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawCompareTool(toolSize);
            curRightX += toolSize.X + 4f;
        }
        if (drawPopoutTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawPopoutTool(toolSize);
            curRightX += toolSize.X + 4f;
        }

        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        if (StudioIconButtons.DrawToolResetButton("##ltb_reset", toolSize,
            "Reset Lighting Material, Shadows, SSGI & GodRays to Defaults\n(Undoable via Undo button)"))
        {
            PushUndo();
            _studio.MasterExposureEV = 0.0f;
            _studio.DarkroomEnabled = false;
            _studio.SceneDimming = 0.45f;
            _studio.BackdropDimming = 0.25f;
            _studio.ResetMaterialDefaults();
            _studio.ResetShadowDefaults();
            _ssgi.ResetDefaults();
            _godRays.ResetDefaults();
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Full-width Master Studio Exposure EV slider (Right-click to reset to 0.00 EV)
        float exp = _studio.MasterExposureEV;
        ImGui.SetNextItemWidth(-1);
        if (SliderWithUndo("##studioMasterEV", ref exp, -3.0f, 3.0f, "Studio Light Exposure: %+.2f EV", 0.0f))
            _studio.MasterExposureEV = exp;

        int activeShadows = 0;
        for (int s = 0; s < _studio.Lights.Count; s++)
            if (_studio.IsLightEffectivelyEnabled(_studio.Lights[s]) && _studio.Lights[s].CastShadow)
                activeShadows++;
        int usedShadowSlots = Math.Min(activeShadows, BridgeIpc.MaxShadowSlots);
        string gposeNote = _clientState.IsGPosing
            ? $"Lights: {_studio.Lights.Count}/{StudioState.MaxLights}  |  Shadows: {usedShadowSlots}/{BridgeIpc.MaxShadowSlots}"
            : "Lights: GPose Standby";
        string ssgiMode = _ssgi.Settings.QualityMode == 0 ? (_clientState.IsGPosing ? "Auto (Ultra)" : "Auto (Fast)") : $"{_ssgi.Settings.SliceCount}x{_ssgi.Settings.StepsPerDirection}";
        ImGui.TextDisabled($"{gposeNote}  |  FOV: {_cam.FovDeg:F1}°  |  SSGI: {ssgiMode}");
        ImGui.Separator();
    }

    private bool TryProjectWorldToScreen(Vector3 worldPos, Vector2 vpPos, Vector2 vpSize, out Vector2 screenPos)
    {
        var v = _cam.WorldToShaderView(worldPos);
        if (v.Z <= 0.12f)
        {
            screenPos = Vector2.Zero;
            return false;
        }
        float tanHalf = MathF.Tan(_cam.FovRad * 0.5f);
        float aspect = MathF.Max(_cam.Aspect, 0.1f);
        float ndcX =  v.X / (aspect * tanHalf * v.Z);
        float ndcY = -v.Y / (tanHalf * v.Z);
        screenPos = new Vector2(
            vpPos.X + (ndcX * 0.5f + 0.5f) * vpSize.X,
            vpPos.Y + (ndcY * 0.5f + 0.5f) * vpSize.Y);
        return screenPos.X >= vpPos.X - 32f && screenPos.X <= vpPos.X + vpSize.X + 32f
            && screenPos.Y >= vpPos.Y - 32f && screenPos.Y <= vpPos.Y + vpSize.Y + 32f;
    }

    public void DrawViewportImGuizmo(float gizmoScale = 1.0f, bool suppressed = false, bool onLightingWorkspace = false, bool globalSnap45 = false)
    {
        _transformWidget.Snap45Enabled = globalSnap45;
        // Optional GodRays interactive viewport handles (2D Screen Drag or 3D Move ImGuizmo)
        // Strictly active only while Studio window is open on Lighting & GI -> GodRays tab, and hidden in Photo Mode!
        if (onLightingWorkspace && _activeTab == 4 && !_studio.PhotoModeHideGizmos &&
            _godRays.Enabled && (!_godRays.GposeOnly || _clientState.IsGPosing) &&
            _godRays.Settings.ShowViewportHandle &&
            (_godRays.Settings.SourceMode == 1 || _godRays.Settings.SourceMode == 2))
        {
            if (DrawGodRaysViewportHandle(gizmoScale))
                return;
        }
        else
        {
            _wasGodRaysGizmoUsing = false;
        }

        if (suppressed || !_clientState.IsGPosing || !_studio.BridgeActive || _studio.PhotoModeHideGizmos || !_studio.ShowViewportGizmo || !_cam.HasCamera)
        {
            if (!_clientState.IsGPosing || !_studio.BridgeActive)
                _wasDelKeyDown = _keyState[VirtualKey.DELETE];
            _wasGizmoUsing = false;
            return;
        }
        if (_studio.Lights.Count == 0)
        {
            _wasDelKeyDown = _keyState[VirtualKey.DELETE];
            _wasGizmoUsing = false;
            return;
        }

        // Delete key shortcut via Dalamud IKeyState (works even when Studio UI is collapsed & viewport has focus!)
        bool delPressed = PollDeleteJustPressed();
        if (delPressed && !_wasGizmoUsing && !ImGui.GetIO().WantTextInput && !ImGui.IsAnyItemActive())
        {
            PushUndo();
            _studio.DeleteSelectedLights();
            if (_studio.Lights.Count == 0)
            {
                _wasGizmoUsing = false;
                return;
            }
        }

        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f) return;

        var dl = ImGui.GetBackgroundDrawList();
        ImGuizmo.BeginFrame();
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.SetGizmoSizeClipSpace(0.14f * Math.Clamp(gizmoScale, 0.50f, 1.75f));
        ImGuizmo.SetDrawlist(dl);
        ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

        var view = new Matrix4x4(
            _cam.CamRight.X, _cam.CamUp.X, -_cam.CamForward.X, 0f,
            _cam.CamRight.Y, _cam.CamUp.Y, -_cam.CamForward.Y, 0f,
            _cam.CamRight.Z, _cam.CamUp.Z, -_cam.CamForward.Z, 0f,
            -Vector3.Dot(_cam.CamPos, _cam.CamRight),
            -Vector3.Dot(_cam.CamPos, _cam.CamUp),
            Vector3.Dot(_cam.CamPos, _cam.CamForward),
            1f);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(_cam.FovRad, _cam.Aspect, MathF.Max(_cam.NearPlane, 0.05f), 1000f);

        // --------------------------------------------------------------------
        //  0. 3D LIGHT WIREFRAME GIZMOS (CPU IMGUI BACKGROUND DRAWLIST — 0% GPU COST)
        // --------------------------------------------------------------------
        DrawViewportLightWireframes(dl, vp.Pos, vp.Size);

        // --------------------------------------------------------------------
        //  1. ON-SCREEN DIRECT LIGHT BADGES & CLICK-TO-SELECT (REAL IMGUI HIT TARGETS)
        // --------------------------------------------------------------------
        // Pre-compute active gizmo screen center so click overlays never steal clicks from ImGuizmo handles!
        var selectedPre = _studio.GetEffectiveSelectedIndices();
        Vector2 activeGizmoScreen = new(-9999f, -9999f);
        if (selectedPre.Count > 0)
        {
            bool preWhole = _studio.GizmoWholeObject || selectedPre.Count > 1;
            Vector3 gPivot;
            if (!preWhole)
            {
                var l0 = _studio.Lights[selectedPre[0]];
                int hm = (l0.Type == 6) ? Math.Clamp(_studio.GizmoHandleMode, 0, 2)
                       : ((l0.Type == 1 || l0.Type == 3 || l0.Type == 4 || l0.Type == 5 || l0.Type == 7 || l0.Type == 8 || l0.Type == 9) && _studio.GizmoHandleMode == 1 ? 1 : 0);
                gPivot = hm == 1 ? l0.WorldTarget : (hm == 2 ? l0.WorldMid : l0.WorldPos);
            }
            else
            {
                Vector3 s = Vector3.Zero;
                foreach (int gi in selectedPre) s += StudioState.GetLightPivot(_studio.Lights[gi]);
                gPivot = s / selectedPre.Count;
            }
            if (TryProjectWorldToScreen(gPivot, vp.Pos, vp.Size, out var gsp))
                activeGizmoScreen = gsp;
        }

        const ImGuiWindowFlags pickFlags =
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing;

        bool canSpawnPickers = !_wasGizmoUsing && !ImGuizmo.IsUsing() && !ImGuizmo.IsOver();

        // Draw & click-enable sub-handles (P0/P1/P2, A/B, +) of primary selected light
        if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count && selectedPre.Count == 1)
        {
            var selL = _studio.Lights[_studio.SelectedLightIndex];
            if (_studio.IsLightEffectivelyEnabled(selL) && (selL.Type == 1 || selL.Type == 3 || (selL.Type >= 4 && selL.Type <= 9)))
            {
                var subPts = new List<(int Handle, Vector3 World, string Tag)>();
                if (selL.Type == 4 || selL.Type == 9)
                {
                    subPts.Add((0, selL.WorldPos, selL.Type == 9 ? (selL.Gobo == 4 ? "Center" : "Base") : "A"));
                    subPts.Add((1, selL.WorldTarget, selL.Type == 9 ? (selL.Gobo == 4 ? "Aim" : "Top") : "B"));
                }
                else if (selL.Type == 6)
                {
                    subPts.Add((0, selL.WorldPos, "P0"));
                    subPts.Add((2, selL.WorldMid, "P1"));
                    subPts.Add((1, selL.WorldTarget, "P2"));
                }
                else
                {
                    subPts.Add((1, selL.WorldTarget, "+"));
                }

                foreach (var (hMode, wPt, tag) in subPts)
                {
                    if (!TryProjectWorldToScreen(wPt, vp.Pos, vp.Size, out var sp)) continue;
                    bool isActivePt = !_studio.GizmoWholeObject && _studio.GizmoHandleMode == hMode;
                    bool isHov = false;

                    // Spawn real transparent 22x22 click window when not overlapping active ImGuizmo pivot
                    if (canSpawnPickers && Vector2.Distance(sp, activeGizmoScreen) > 22f)
                    {
                        ImGui.SetNextWindowPos(sp - new Vector2(11f, 11f), ImGuiCond.Always);
                        ImGui.SetNextWindowSize(new Vector2(22f, 22f), ImGuiCond.Always);
                        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                        if (ImGui.Begin($"##hs_sub_{_studio.SelectedLightIndex}_{hMode}", pickFlags))
                        {
                            if (ImGui.InvisibleButton($"##btn_sub_{hMode}", new Vector2(22f, 22f)))
                            {
                                _studio.SelectSingleLight(_studio.SelectedLightIndex);
                                _studio.GizmoWholeObject = false;
                                _studio.GizmoHandleMode = hMode;
                                _studio.GizmoOperationMode = 0;
                            }
                            isHov = ImGui.IsItemHovered();
                            if (isHov) ImGui.SetTooltip($"{selL.Name} — Point {tag}\nClick to drag this control point.");
                        }
                        ImGui.End();
                        ImGui.PopStyleVar(2);
                    }

                    float r = isActivePt ? 8.5f : (isHov ? 8.5f : 6.8f);
                    uint fill = ImGui.ColorConvertFloat4ToU32(isActivePt ? new Vector4(0.95f, 0.56f, 1.00f, 0.95f) : new Vector4(0.14f, 0.16f, 0.22f, 0.90f));
                    uint rim  = ImGui.ColorConvertFloat4ToU32(isHov || isActivePt ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.85f, 0.65f, 1.00f, 0.88f));
                    dl.AddCircleFilled(sp, r, fill, 16);
                    dl.AddCircle(sp, r, rim, 16, isActivePt ? 1.8f : 1.3f);
                    var ts = ImGui.CalcTextSize(tag);
                    dl.AddText(sp - ts * 0.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.96f)), tag);
                }
            }
        }

        // Draw & click-enable numbered light pivot badges (1..20) for all enabled lights
        for (int i = 0; i < _studio.Lights.Count; i++)
        {
            var l = _studio.Lights[i];
            if (!_studio.IsLightEffectivelyEnabled(l)) continue;

            Vector3 pivotW = StudioState.GetLightPivot(l);
            if (!TryProjectWorldToScreen(pivotW, vp.Pos, vp.Size, out var sp)) continue;

            bool isSel = _studio.IsLightSelected(i);
            bool isPrimary = _studio.SelectedLightIndex == i;
            bool isHov = false;

            // Spawn real transparent 26x26 click target (never stolen by Ktisis/Brio or FFXIV!)
            bool overlapGizmo = isPrimary && _studio.GizmoWholeObject && Vector2.Distance(sp, activeGizmoScreen) < 20f;
            if (canSpawnPickers && !overlapGizmo)
            {
                ImGui.SetNextWindowPos(sp - new Vector2(13f, 13f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(26f, 26f), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                if (ImGui.Begin($"##hs_lgt_{i}", pickFlags))
                {
                    if (ImGui.InvisibleButton($"##btn_lgt_{i}", new Vector2(26f, 26f)))
                    {
                        if (IsAltHeld() && _studio.Lights.Count < StudioState.MaxLights)
                        {
                            PushUndo();
                            _studio.DuplicateLight(i);
                            _studio.GizmoWholeObject = true;
                        }
                        else if (IsShiftHeld())
                            _studio.ToggleMultiSelectLight(i);
                        else
                        {
                            _studio.SelectSingleLight(i);
                            _studio.GizmoWholeObject = true;
                        }
                    }
                    isHov = ImGui.IsItemHovered();
                    if (isHov) ImGui.SetTooltip($"{i + 1}: {l.Name}\nClick: Select | Shift+Click: Group | Alt+Click: Duplicate | Del: Delete\nTip: Hold Alt + Drag 3D Gizmo to duplicate in-place!");
                }
                ImGui.End();
                ImGui.PopStyleVar(2);
            }

            var pCol = GizmoPalette[i % GizmoPalette.Length];
            float rad = isPrimary ? 11.5f : (isSel ? 10.5f : (isHov ? 11.0f : 9.2f));
            if (isSel || isHov)
                dl.AddCircleFilled(sp, rad + 4.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(pCol.X, pCol.Y, pCol.Z, 0.28f)), 20);

            dl.AddCircleFilled(sp, rad, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.09f, 0.13f, isSel ? 0.92f : 0.80f)), 20);
            dl.AddCircle(sp, rad, ImGui.ColorConvertFloat4ToU32(isHov ? new Vector4(1f, 1f, 1f, 1f) : pCol), 20, isSel ? 2.2f : 1.5f);

            string numStr = (i + 1).ToString();
            var ns = ImGui.CalcTextSize(numStr);
            dl.AddText(sp - ns * 0.5f, ImGui.ColorConvertFloat4ToU32(isSel ? new Vector4(1f, 1f, 1f, 1f) : pCol), numStr);
        }

        // --------------------------------------------------------------------
        //  2. 3D IMGUIZMO MANIPULATOR (MOVE / ROTATE / SCALE — OBJECT OR POINT)
        // --------------------------------------------------------------------
        var selectedList = _studio.GetEffectiveSelectedIndices();
        if (selectedList.Count == 0)
        {
            _wasGizmoUsing = false;
            return;
        }

        bool isGroupOrWhole = _studio.GizmoWholeObject || selectedList.Count > 1;
        int opMode = isGroupOrWhole ? Math.Clamp(_studio.GizmoOperationMode, 0, 2) : 0;
        var gzOp = opMode switch
        {
            1 => ImGuizmoOperation.Rotate,
            2 => ImGuizmoOperation.Scale,
            _ => ImGuizmoOperation.Translate,
        };

        int singleHandleMode = 0;
        Vector3 livePivot;
        if (!isGroupOrWhole)
        {
            var l = _studio.Lights[selectedList[0]];
            singleHandleMode = ResolveHandleMode(l);
            livePivot = singleHandleMode switch
            {
                1 => l.WorldTarget,
                2 => l.WorldMid,
                _ => l.WorldPos,
            };
        }
        else
        {
            Vector3 sum = Vector3.Zero;
            foreach (int idx in selectedList)
                sum += StudioState.GetLightPivot(_studio.Lights[idx]);
            livePivot = sum / selectedList.Count;
        }

        Quaternion localBasisQ = (_gizmoLocalSpace && selectedList.Count > 0)
            ? StudioState.ComputeLightWorldRotation(_studio.Lights[selectedList[0]])
            : Quaternion.Identity;

        if (!_wasGizmoUsing)
            _dragModel = Matrix4x4.CreateFromQuaternion(localBasisQ) * Matrix4x4.CreateTranslation(livePivot);

        if (isGroupOrWhole && IsAltHeld() && !_wasGizmoUsing && _studio.Lights.Count + selectedList.Count <= StudioState.MaxLights
            && TryProjectWorldToScreen(livePivot, vp.Pos, vp.Size, out var altSp))
        {
            const string altTag = "ALT + Drag: Duplicate";
            var ts = ImGui.CalcTextSize(altTag);
            var pillMin = new Vector2(altSp.X - ts.X * 0.5f - 6f, altSp.Y + 18f);
            var pillMax = new Vector2(altSp.X + ts.X * 0.5f + 6f, altSp.Y + 18f + ts.Y + 4f);
            dl.AddRectFilled(pillMin, pillMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.10f, 0.14f, 0.88f)), 4f);
            dl.AddRect(pillMin, pillMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.78f, 0.25f, 0.90f)), 4f, ImDrawFlags.None, 1.1f);
            dl.AddText(new Vector2(pillMin.X + 6f, pillMin.Y + 2f), ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.45f, 1f)), altTag);
        }

        int gzId = 4200 + selectedList[0] * 12 + (isGroupOrWhole ? 8 : singleHandleMode) + opMode;
        ImGuizmo.SetID(gzId);
        var gzMode = _gizmoLocalSpace ? ImGuizmoMode.Local : ImGuizmoMode.World;
        bool manipulated = ImGuizmo.Manipulate(ref view, ref proj, gzOp, gzMode, ref _dragModel);
        bool isUsing = ImGuizmo.IsUsing();

        if (isUsing && !_wasGizmoUsing)
        {
            PushUndo();
            if (isGroupOrWhole && IsAltHeld())
                _studio.DuplicateInPlaceForDrag(selectedList);

            _dragPivot = livePivot;
            _dragStartBasisQ = localBasisQ;
            _groupDragEuler = _groupEulerDeg;
            _dragSnapshots.Clear();
            foreach (int idx in selectedList)
            {
                var sl = _studio.Lights[idx];
                Vector3 startEuler = StudioState.HasDirectionalOrientation(sl)
                    ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(sl))
                    : sl.GizmoEulerDeg;
                _dragSnapshots.Add((idx, sl.WorldPos, sl.WorldTarget, sl.WorldMid, sl.Size, sl.PlaneHeight, sl.SpotAngle, startEuler));
            }
        }
        _wasGizmoUsing = isUsing;

        if (manipulated && _dragSnapshots.Count > 0)
        {
            if (!isGroupOrWhole && _dragSnapshots.Count == 1)
            {
                var l = _studio.Lights[_dragSnapshots[0].Idx];
                var newPos = _dragModel.Translation;
                if (singleHandleMode == 1) l.WorldTarget = newPos;
                else if (singleHandleMode == 2) l.WorldMid = newPos;
                else l.WorldPos = newPos;
            }
            else if (opMode == 0) // Translate whole light / group uniformly
            {
                Vector3 delta = _dragModel.Translation - _dragPivot;
                foreach (var snap in _dragSnapshots)
                {
                    if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                    var l = _studio.Lights[snap.Idx];
                    l.WorldPos    = snap.Pos + delta;
                    l.WorldTarget = snap.Tgt + delta;
                    l.WorldMid    = snap.Mid + delta;
                }
            }
            else if (opMode == 1) // Rotate whole light / group around pivot (supports World/Local + 45° snap!)
            {
                Quaternion curQ = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(_dragModel));
                Quaternion dragRotDelta = Quaternion.Normalize(curQ * Quaternion.Inverse(_dragStartBasisQ));
                bool snap45 = _transformWidget.IsSnap45Active;

                if (_dragSnapshots.Count == 1)
                {
                    var snap = _dragSnapshots[0];
                    if (snap.Idx >= 0 && snap.Idx < _studio.Lights.Count)
                    {
                        var l = _studio.Lights[snap.Idx];
                        Quaternion effDelta = dragRotDelta;
                        if (snap45)
                        {
                            Quaternion startQ = TransformWidget.EulerDegToQuat(snap.Euler);
                            Vector3 rawEuler  = TransformWidget.QuatToEulerDeg(Quaternion.Normalize(dragRotDelta * startQ));
                            Vector3 snapEuler = TransformWidget.SnapChangedAxes45(snap.Euler, rawEuler);
                            effDelta = Quaternion.Normalize(TransformWidget.EulerDegToQuat(snapEuler) * Quaternion.Inverse(startQ));
                        }

                        l.WorldPos    = _dragPivot + Vector3.Transform(snap.Pos - _dragPivot, effDelta);
                        l.WorldTarget = _dragPivot + Vector3.Transform(snap.Tgt - _dragPivot, effDelta);
                        l.WorldMid    = _dragPivot + Vector3.Transform(snap.Mid - _dragPivot, effDelta);
                        if (l.Type == 7)
                        {
                            StudioState.GetPlaneWorldBasis(snap.Pos, snap.Tgt, snap.SpotAng, out var oldU, out _);
                            var newU = Vector3.Transform(oldU, effDelta);
                            l.SpotAngle = StudioState.ComputePlaneRollDeg(l.WorldPos, l.WorldTarget, newU);
                        }
                        l.GizmoEulerDeg = StudioState.HasDirectionalOrientation(l)
                            ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(l))
                            : TransformWidget.QuatToEulerDeg(Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(snap.Euler)));
                    }
                }
                else
                {
                    Quaternion effDelta = dragRotDelta;
                    if (snap45)
                    {
                        Vector3 dEuler = TransformWidget.QuatToEulerDeg(dragRotDelta);
                        Vector3 snappedDelta = new(
                            TransformWidget.SnapAngle45(dEuler.X),
                            TransformWidget.SnapAngle45(dEuler.Y),
                            TransformWidget.SnapAngle45(dEuler.Z));
                        effDelta = TransformWidget.EulerDegToQuat(snappedDelta);
                    }

                    foreach (var snap in _dragSnapshots)
                    {
                        if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                        var l = _studio.Lights[snap.Idx];
                        l.WorldPos    = _dragPivot + Vector3.Transform(snap.Pos - _dragPivot, effDelta);
                        l.WorldTarget = _dragPivot + Vector3.Transform(snap.Tgt - _dragPivot, effDelta);
                        l.WorldMid    = _dragPivot + Vector3.Transform(snap.Mid - _dragPivot, effDelta);
                        if (l.Type == 7)
                        {
                            StudioState.GetPlaneWorldBasis(snap.Pos, snap.Tgt, snap.SpotAng, out var oldU, out _);
                            var newU = Vector3.Transform(oldU, effDelta);
                            l.SpotAngle = StudioState.ComputePlaneRollDeg(l.WorldPos, l.WorldTarget, newU);
                        }
                        l.GizmoEulerDeg = StudioState.HasDirectionalOrientation(l)
                            ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(l))
                            : TransformWidget.QuatToEulerDeg(Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(snap.Euler)));
                    }
                    _groupEulerDeg = TransformWidget.QuatToEulerDeg(
                        Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(_groupDragEuler)));
                }
            }
            else // Scale whole light / group
            {
                float sx = new Vector3(_dragModel.M11, _dragModel.M12, _dragModel.M13).Length();
                float sy = new Vector3(_dragModel.M21, _dragModel.M22, _dragModel.M23).Length();
                float sz = new Vector3(_dragModel.M31, _dragModel.M32, _dragModel.M33).Length();
                int movedAxes = (MathF.Abs(sx - 1f) > 1e-3f ? 1 : 0)
                              + (MathF.Abs(sy - 1f) > 1e-3f ? 1 : 0)
                              + (MathF.Abs(sz - 1f) > 1e-3f ? 1 : 0);
                float uScale = movedAxes == 1 ? (sx * sy * sz) : MathF.Cbrt(MathF.Max(sx * sy * sz, 1e-5f));
                uScale = Math.Clamp(uScale, 0.08f, 8.0f);

                foreach (var snap in _dragSnapshots)
                {
                    if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                    var l = _studio.Lights[snap.Idx];
                    if (_dragSnapshots.Count == 1 && (l.Type == 4 || l.Type == 6 || l.Type == 9))
                    {
                        // Stretch/scale Tube length or Spline curve geometry directly in 3D!
                        l.WorldPos    = Vector3.Transform(snap.Pos - _dragPivot, _dragModel);
                        l.WorldTarget = Vector3.Transform(snap.Tgt - _dragPivot, _dragModel);
                        l.WorldMid    = Vector3.Transform(snap.Mid - _dragPivot, _dragModel);
                    }
                    else if (_dragSnapshots.Count == 1 && l.Type == 7)
                    {
                        l.Size        = Math.Clamp(snap.Size * sx, 0.12f, 6.00f);
                        l.PlaneHeight = Math.Clamp(snap.PlaneH * sy, 0.12f, 6.00f);
                    }
                    else if (_dragSnapshots.Count == 1)
                    {
                        float minSz = l.Type == 5 ? 0.15f : (l.Type == 10 ? 0.03f : 0.05f);
                        float maxSz = (l.Type == 5 || l.Type == 10) ? 2.50f : 4.00f;
                        l.Size = Math.Clamp(snap.Size * uScale, minSz, maxSz);
                    }
                    else
                    {
                        // Multi-select group scale: expand/contract entire rig around shared center + scale emitters
                        l.WorldPos    = Vector3.Transform(snap.Pos - _dragPivot, _dragModel);
                        l.WorldTarget = Vector3.Transform(snap.Tgt - _dragPivot, _dragModel);
                        l.WorldMid    = Vector3.Transform(snap.Mid - _dragPivot, _dragModel);
                        if (l.Type != 4 && l.Type != 6)
                            l.Size = Math.Clamp(snap.Size * uScale, l.Type == 5 ? 0.15f : (l.Type == 10 ? 0.03f : 0.05f), (l.Type == 5 || l.Type == 10) ? 2.50f : 4.00f);
                    }
                }
            }
        }
    }

    private int ResolveHandleMode(StudioLight l)
    {
        if (l.Type == 6)
            return Math.Clamp(_studio.GizmoHandleMode, 0, 2);
        return (l.Type != 0 && l.Type != 2 && l.Type != 10 && _studio.GizmoHandleMode == 1) ? 1 : 0;
    }

    private void SpawnNewLight(int lightType)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var chestPos, out var forward))
        {
            PushUndo();
            _studio.SpawnLight(lightType, chestPos, forward);
        }
    }

    // Undo-aware slider/drag helpers (optional right-click reset where sensible)
    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt, float? rightClickResetVal = null)
    {
        bool changed = StudioTheme.SliderFloatGlass(label, ref val, min, max, fmt);
        if (ImGui.IsItemActivated()) PushUndo();

        if (rightClickResetVal.HasValue && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(rightClickResetVal.Value, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool SliderIntWithUndo(string label, ref int val, int min, int max)
    {
        bool changed = StudioTheme.SliderIntGlass(label, ref val, min, max);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }

    private bool DragFloat3WithUndo(string label, ref Vector3 val, float speed)
    {
        bool changed = ImGui.DragFloat3(label, ref val, speed);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }

    private bool ColorEdit3WithUndo(string label, ref Vector3 val)
    {
        bool changed = ImGui.ColorEdit3(label, ref val);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }
}
