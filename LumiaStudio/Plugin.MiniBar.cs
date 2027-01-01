using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class Plugin
{
    // ========================================================================
    //  SPATIAL GLASS MORPH TRANSITION (MAIN WINDOW <-> FLOATING MINI BAR)
    //  Option 1: 240 ms EaseInOutCubic frosted-glass morph shell (zero reflow!)
    // ========================================================================
    private readonly WindowMorphState _windowMorph = new();
    private long _lastMorphTimestamp;
    private bool _hasMainWinRect;
    private MorphWindowRect _lastMainWinRect;
    private bool _hasMiniBarRect;
    private MorphWindowRect _lastMiniBarRect;

    private MorphWindowRect GetFallbackMainWinRect()
    {
        var vp = ImGui.GetMainViewport();
        Vector2 sz = new(580f, 790f);
        Vector2 pos = new(vp.Pos.X + (vp.Size.X - sz.X) * 0.5f, vp.Pos.Y + MathF.Max(40f, (vp.Size.Y - sz.Y) * 0.5f));
        return new MorphWindowRect(pos, sz, 8f);
    }

    private MorphWindowRect GetFallbackMiniBarRect()
    {
        var vp = ImGui.GetMainViewport();
        Vector2 sz = new(590f, 70f);
        Vector2 pos = new(vp.Pos.X + (vp.Size.X - sz.X) * 0.5f, vp.Pos.Y + 42f);
        return new MorphWindowRect(pos, sz, 11f);
    }

    private void TransitionToMiniBar()
    {
        bool shouldMorph = (_windowOpen && !_miniBarOpen) || _windowMorph.IsActive;
        _miniBarOpen = true;
        _windowOpen = false;
        if (shouldMorph)
        {
            MorphWindowRect src = _hasMainWinRect ? _lastMainWinRect : GetFallbackMainWinRect();
            MorphWindowRect dst = _hasMiniBarRect ? _lastMiniBarRect : GetFallbackMiniBarRect();
            _windowMorph.Start(WindowMorphDirection.MainToMini, src, dst, destinationRectPending: !_hasMiniBarRect);
            _lastMorphTimestamp = Stopwatch.GetTimestamp();
        }
        else
        {
            _windowMorph.Cancel();
        }
    }

    private void TransitionToMainWindow(int? targetWorkspace = null)
    {
        if (targetWorkspace.HasValue)
        {
            _workspaceMode = targetWorkspace.Value;
            if (_workspaceMode == 5)
                _composerView.OnEnteredWorkspace(_composerIpc);
        }

        bool shouldMorph = (_miniBarOpen && !_windowOpen) || _windowMorph.IsActive;
        _windowOpen = true;
        _miniBarOpen = false;
        if (shouldMorph)
        {
            MorphWindowRect src = _hasMiniBarRect ? _lastMiniBarRect : GetFallbackMiniBarRect();
            MorphWindowRect dst = _hasMainWinRect ? _lastMainWinRect : GetFallbackMainWinRect();
            _windowMorph.Start(WindowMorphDirection.MiniToMain, src, dst, destinationRectPending: !_hasMainWinRect);
            _lastMorphTimestamp = Stopwatch.GetTimestamp();
        }
        else
        {
            _windowMorph.Cancel();
        }
    }

    private void AdvanceWindowMorph()
    {
        long now = Stopwatch.GetTimestamp();
        double dt = _lastMorphTimestamp > 0
            ? (double)(now - _lastMorphTimestamp) / Stopwatch.Frequency
            : 0.0;
        _lastMorphTimestamp = now;

        if (_windowMorph.IsActive)
            _windowMorph.Advance(dt);
    }

    private void DrawWindowMorphShell()
    {
        if (!_windowMorph.IsActive)
            return;

        float shellAlpha = _windowMorph.GetShellAlpha();
        if (shellAlpha <= 0.005f)
            return;

        MorphWindowRect cur = _windowMorph.GetCurrentShellRect();
        Vector2 p0 = cur.Pos;
        Vector2 p1 = cur.Pos + cur.Size;
        float r = MathF.Max(2f, cur.Rounding);

        var dl = ImGui.GetForegroundDrawList();
        var pal = StudioTheme.ActivePalette;
        int accentMode = _windowMorph.Direction == WindowMorphDirection.MainToMini
            ? (_config.CompanionMode ? 5 : _workspaceMode)
            : _workspaceMode;
        Vector4 acc = StudioTheme.GetWorkspaceAccent(accentMode);

        // Soft layered drop shadow behind the morphing glass card
        float shadowAlpha = (pal.IsLight ? 0.18f : 0.34f) * shellAlpha;
        dl.AddRectFilled(
            p0 + new Vector2(-2f, 4f),
            p1 + new Vector2(2f, 10f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, shadowAlpha * 0.55f)),
            r + 3f);
        dl.AddRectFilled(
            p0 + new Vector2(0f, 2f),
            p1 + new Vector2(0f, 5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, shadowAlpha)),
            r + 1f);

        // Frosted glass body matching active Dark/Light theme and user WindowBgAlpha
        float bgAlpha = Math.Clamp(_config.WindowBgAlpha, 0.72f, 0.98f) * shellAlpha;
        Vector3 bg = pal.WinBg;
        dl.AddRectFilled(
            p0,
            p1,
            ImGui.ColorConvertFloat4ToU32(new Vector4(bg.X, bg.Y, bg.Z, bgAlpha)),
            r);

        // Subtle ambient accent wash across top strip (clipped cleanly inside rounded bounds)
        float washH = MathF.Min(cur.Size.Y * 0.45f, 54f);
        if (washH > 6f)
        {
            uint topTint = ImGui.ColorConvertFloat4ToU32(new Vector4(acc.X, acc.Y, acc.Z, (pal.IsLight ? 0.14f : 0.16f) * shellAlpha));
            uint botTint = ImGui.ColorConvertFloat4ToU32(new Vector4(acc.X, acc.Y, acc.Z, 0f));
            dl.PushClipRect(p0 + new Vector2(1f, 1f), p1 - new Vector2(1f, 1f), true);
            dl.AddRectFilledMultiColor(
                p0 + new Vector2(1f, 1f),
                new Vector2(p1.X - 1f, p0.Y + washH),
                topTint, topTint, botTint, botTint);
            dl.PopClipRect();
        }

        // Crisp 1px top specular glass highlight
        float specPad = MathF.Min(r + 2f, cur.Size.X * 0.25f);
        dl.AddLine(
            new Vector2(p0.X + specPad, p0.Y + 1.5f),
            new Vector2(p1.X - specPad, p0.Y + 1.5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, (pal.IsLight ? 0.65f : 0.24f) * shellAlpha)),
            1.0f);

        // Soft outer accent halo + crisp glowing border
        dl.AddRect(
            p0 - new Vector2(1f, 1f),
            p1 + new Vector2(1f, 1f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(acc.X, acc.Y, acc.Z, (pal.IsLight ? 0.22f : 0.26f) * shellAlpha)),
            r + 1f,
            ImDrawFlags.None,
            3.0f);
        dl.AddRect(
            p0,
            p1,
            ImGui.ColorConvertFloat4ToU32(new Vector4(acc.X, acc.Y, acc.Z, (pal.IsLight ? 0.78f : 0.85f) * shellAlpha)),
            r,
            ImDrawFlags.None,
            1.5f);
    }

    // ========================================================================
    //  FLOATING MINI BAR (OPTION 3 — FRAMELESS SPLIT-ROW GLASS CAPSULE)
    //  Row 1: Drag Grip · All Module Toggles · Shaders & Bridge Pills · Expand/Close
    //  Row 2: Studio <-> Companion Mode Switch · Quick Preset Composer (< / Dropdown / >) · Reload
    // ========================================================================
    private void DrawMiniBarWindow(float alphaOverride = 1f, bool suppressInputs = false, bool isMorphProxy = false)
    {
        using var theme = StudioTheme.Push(_config.CompanionMode ? 5 : 0, _config.WindowBgAlpha);

        var vp = ImGui.GetMainViewport();
        Vector2 defaultPos = new(vp.Pos.X + (vp.Size.X - 580f) * 0.5f, vp.Pos.Y + 42f);
        ImGui.SetNextWindowPos(defaultPos, ImGuiCond.FirstUseEver);

        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(alphaOverride, 0f, 1f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 11f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.0f);

        var flags = ImGuiWindowFlags.NoTitleBar
                  | ImGuiWindowFlags.NoResize
                  | ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoScrollbar
                  | ImGuiWindowFlags.NoScrollWithMouse;
        if (suppressInputs)
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus;

        bool dummyOpen = true;
        bool open = isMorphProxy
            ? ImGui.Begin("###LumiaStudioMiniBar", ref dummyOpen, flags)
            : ImGui.Begin("###LumiaStudioMiniBar", ref _miniBarOpen, flags);
        try
        {
            if (open)
            {
                StudioTheme.DrawWindowGlassChrome(_config.CompanionMode ? 5 : 0);

                // Clamp window inside viewport if resolution changed
                Vector2 winPos = ImGui.GetWindowPos();
                Vector2 winSize = ImGui.GetWindowSize();
                float clampedX = Math.Clamp(winPos.X, vp.Pos.X + 4f, MathF.Max(vp.Pos.X + 4f, vp.Pos.X + vp.Size.X - winSize.X - 4f));
                float clampedY = Math.Clamp(winPos.Y, vp.Pos.Y + 4f, MathF.Max(vp.Pos.Y + 4f, vp.Pos.Y + vp.Size.Y - winSize.Y - 4f));
                if (MathF.Abs(clampedX - winPos.X) > 1f || MathF.Abs(clampedY - winPos.Y) > 1f)
                {
                    winPos = new Vector2(clampedX, clampedY);
                    ImGui.SetWindowPos(winPos, ImGuiCond.Always);
                }

                if (winSize.X > 40f && winSize.Y > 20f)
                {
                    _lastMiniBarRect = new MorphWindowRect(winPos, winSize, 11f);
                    _hasMiniBarRect = true;
                    if (_windowMorph.IsActive && _windowMorph.Direction == WindowMorphDirection.MainToMini && _windowMorph.DestinationRectPending)
                        _windowMorph.RefineDestination(_lastMiniBarRect);
                }

                var dl = ImGui.GetWindowDrawList();
                var pal = StudioTheme.ActivePalette;
                uint divCol = ImGui.ColorConvertFloat4ToU32(new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, pal.IsLight ? 0.34f : 0.32f));
                Vector2 btnSize = new(24f, 24f);

                // ------------------------------------------------------------
                //  ROW 1: Drag Grip · All 11 Module Toggles · Status Pills · Expand & Close
                // ------------------------------------------------------------
                float row1StartX = ImGui.GetCursorScreenPos().X;
                DrawMiniBarDragGrip(dl, pal);
                ImGui.SameLine(0, 6);

                // Group 1: Lighting & GI (3)
                var lightState = _lightingView.GetLightVisualState();
                if (StudioIconButtons.DrawLightToggleButton("##mb_tog_light", lightState, btnSize,
                    lightState == StudioIconButtons.ToggleVisualState.Active ? "Studio Lighting: ON\nClick to disable." : "Studio Lighting: OFF\nClick to enable."))
                    _studioState.BridgeActive = !_studioState.BridgeActive;

                ImGui.SameLine(0, 3);
                var ssgiState = _lightingView.GetSsgiVisualState();
                if (StudioIconButtons.DrawSsgiToggleButton("##mb_tog_ssgi", ssgiState, btnSize,
                    ssgiState == StudioIconButtons.ToggleVisualState.Active ? "SSGI & AO: ON\nClick to disable." : "SSGI & AO: OFF\nClick to enable."))
                    _ssgiState.Enabled = !_ssgiState.Enabled;

                ImGui.SameLine(0, 3);
                var raysState = _lightingView.GetGodRaysVisualState();
                if (StudioIconButtons.DrawGodRaysToggleButton("##mb_tog_rays", raysState, btnSize,
                    raysState == StudioIconButtons.ToggleVisualState.Active ? "GodRays: ON\nClick to disable." : "GodRays: OFF\nClick to enable."))
                    _godRaysState.Enabled = !_godRaysState.Enabled;

                DrawMiniBarInlineDivider(dl, divCol);

                // Group 2: Camera & Color (2)
                var colorState = _colorView.GetColorVisualState();
                if (StudioIconButtons.DrawRgbGradingButton("##mb_tog_color", colorState, btnSize,
                    colorState == StudioIconButtons.ToggleVisualState.Active ? "Color Studio: ON\nClick to disable." : "Color Studio: OFF\nClick to enable."))
                    _colorState.GradingEnabled = !_colorState.GradingEnabled;

                ImGui.SameLine(0, 3);
                var dofState = _colorView.GetDofVisualState();
                if (StudioIconButtons.DrawCameraDofButton("##mb_tog_dof", dofState, btnSize,
                    dofState == StudioIconButtons.ToggleVisualState.Active ? "Optics DoF: ON\nClick to disable." : "Optics DoF: OFF\nClick to enable."))
                    _colorState.DoFEnabled = !_colorState.DoFEnabled;

                ImGui.SameLine(0, 3);
                DrawHistogramToolbarButton("##mb_tog_hist", btnSize);

                DrawMiniBarInlineDivider(dl, divCol);

                // Group 3: Stage & Framing (5)
                bool inGpose = _clientState.IsGPosing;
                var stageDepthVis = !_stageDepthState.Enabled ? StudioIconButtons.ToggleVisualState.Off
                    : (_stageDepthState.GposeOnly && !inGpose ? StudioIconButtons.ToggleVisualState.Standby : StudioIconButtons.ToggleVisualState.Active);
                if (StudioIconButtons.DrawStageDepthToggleButton("##mb_tog_stage", stageDepthVis, btnSize,
                    stageDepthVis == StudioIconButtons.ToggleVisualState.Active ? "Stage Depth: ON\nClick to disable." : "Stage Depth: OFF\nClick to enable."))
                {
                    _stageDepthState.Enabled = !_stageDepthState.Enabled;
                    if (_stageDepthState.Enabled && _stageDepthStatus == ShaderConnectionStatus.ShaderDisabled)
                        _stageDepthEnableReqSeq++;
                }

                ImGui.SameLine(0, 3);
                var particlesVis = !_particlesState.Enabled ? StudioIconButtons.ToggleVisualState.Off
                    : (_particlesState.GposeOnly && !inGpose ? StudioIconButtons.ToggleVisualState.Standby : StudioIconButtons.ToggleVisualState.Active);
                if (StudioIconButtons.DrawParticlesToggleButton("##mb_tog_particles", particlesVis, btnSize,
                    particlesVis == StudioIconButtons.ToggleVisualState.Active ? "3D Particles: ON\nClick to disable." : "3D Particles: OFF\nClick to enable."))
                {
                    _particlesState.Enabled = !_particlesState.Enabled;
                    if (_particlesState.Enabled && _particlesStatus == ShaderConnectionStatus.ShaderDisabled)
                        _particlesEnableReqSeq++;
                }

                ImGui.SameLine(0, 3);
                var viewfinderVis = !_config.ViewfinderEnabled ? StudioIconButtons.ToggleVisualState.Off
                    : (_config.ViewfinderGposeOnly && !inGpose ? StudioIconButtons.ToggleVisualState.Standby : StudioIconButtons.ToggleVisualState.Active);
                if (StudioIconButtons.DrawViewfinderToggleButton("##mb_tog_vf", viewfinderVis, btnSize,
                    viewfinderVis == StudioIconButtons.ToggleVisualState.Active ? "Camera Viewfinder: ON\nClick to disable." : "Camera Viewfinder: OFF\nClick to enable."))
                {
                    _config.ViewfinderEnabled = !_config.ViewfinderEnabled;
                    SaveConfig();
                }

                ImGui.SameLine(0, 3);
                var stickersVis = !_config.StickersEnabled ? StudioIconButtons.ToggleVisualState.Off
                    : (_config.StickersGposeOnly && !inGpose ? StudioIconButtons.ToggleVisualState.Standby : StudioIconButtons.ToggleVisualState.Active);
                if (StudioIconButtons.DrawStickersToggleButton("##mb_tog_stk", stickersVis, btnSize,
                    stickersVis == StudioIconButtons.ToggleVisualState.Active ? "Stickers & Layers: ON\nClick to disable." : "Stickers & Layers: OFF\nClick to enable."))
                {
                    _config.StickersEnabled = !_config.StickersEnabled;
                    SaveConfig();
                }

                ImGui.SameLine(0, 3);
                var vertPrevVis = !_config.VerticalPreviewEnabled ? StudioIconButtons.ToggleVisualState.Off
                    : (_config.VerticalPreviewGposeOnly && !inGpose ? StudioIconButtons.ToggleVisualState.Standby : StudioIconButtons.ToggleVisualState.Active);
                if (StudioIconButtons.DrawVerticalToggleButton("##mb_tog_vert", vertPrevVis, btnSize,
                    vertPrevVis == StudioIconButtons.ToggleVisualState.Active ? "Vertical 9:16 Preview: ON\nClick to disable." : "Vertical 9:16 Preview: OFF\nClick to enable."))
                {
                    _config.VerticalPreviewEnabled = !_config.VerticalPreviewEnabled;
                    if (_config.VerticalPreviewEnabled && _vertPrevStatus == ShaderConnectionStatus.ShaderDisabled)
                        _vertPrevEnableReqSeq++;
                    SaveConfig();
                }

                DrawMiniBarInlineDivider(dl, divCol);

                // Shaders & Bridge Status Pills
                DrawMiniBarStatusPills();

                ImGui.SameLine(0, 6);
                if (DrawMiniBarExpandButton("##mb_expand", btnSize))
                {
                    TransitionToMainWindow();
                }

                ImGui.SameLine(0, 3);
                if (DrawMiniBarCloseButton("##mb_close", new Vector2(20f, 24f)))
                {
                    _windowMorph.Cancel();
                    _miniBarOpen = false;
                }

                float row1Width = MathF.Max(480f, ImGui.GetItemRectMax().X - row1StartX);

                // Thin separator between Row 1 and Row 2
                ImGui.Dummy(new Vector2(0f, 2f));
                Vector2 sepP = ImGui.GetCursorScreenPos();
                dl.AddLine(sepP, new Vector2(sepP.X + row1Width, sepP.Y), divCol, 1f);
                ImGui.Dummy(new Vector2(0f, 4f));

                // ------------------------------------------------------------
                //  ROW 2: Mode Switch (Studio | Companion) · Quick Preset Composer · Conflict Pill · Reload (Right-Aligned)
                // ------------------------------------------------------------
                const float modeSwitchW = 148f;
                const float reloadBtnW  = 26f;
                const float rowGap      = 6f;

                var conflicts = CollectActiveMiniBarConflicts();
                string conflictLabel = conflicts.Count == 0
                    ? "Clean"
                    : (conflicts.Count == 1 ? "! Conflict" : $"! {conflicts.Count} Conflicts");
                float conflictPillW = ImGui.CalcTextSize(conflictLabel).X + (conflicts.Count == 0 ? 22f : 16f);
                float rightBlockW = reloadBtnW + conflictPillW + rowGap;

                DrawMiniBarModeSwitch(modeSwitchW, 24f);

                ImGui.SameLine(0, rowGap);
                float presetBarW = MathF.Max(150f, row1Width - modeSwitchW - rightBlockW - rowGap * 2f);
                _composerView.DrawMiniBarPresetSelector(_composerIpc, _config, _bridgeLoader?.ReShadeBasePath ?? string.Empty, presetBarW, SaveConfig);

                ImGui.SameLine(0, rowGap);
                DrawMiniBarConflictPill(conflictLabel, conflictPillW, conflicts);

                // Pin Reload button flush to the right edge of Row 1
                ImGui.SameLine(0, rowGap);
                float reloadTargetX = row1StartX + row1Width - reloadBtnW;
                if (reloadTargetX > ImGui.GetCursorScreenPos().X)
                    ImGui.SetCursorScreenPos(new Vector2(reloadTargetX, ImGui.GetCursorScreenPos().Y));

                uint ver = GetActiveBridgeVersion();
                long nowMs = Environment.TickCount64;
                bool reloadSupported = ver >= 10000u;
                bool reloadEnabled = reloadSupported && nowMs >= _reshadeReloadCooldownUntilMs;
                string reloadTip = _reshadeReloadPending
                    ? "Reloading ReShade / GShade effects..."
                    : !reloadSupported
                        ? "Requires ReShade 6 Bridge connection."
                        : "Click: Smart Fast Reload (Lumia shaders only)\nShift+Click: Full Reload all ReShade / GShade shaders";
                if (StudioTheme.DrawReloadPillButton("##mb_reload", reloadEnabled, _reshadeReloadPending, reloadTip))
                    TriggerReshadeReload(ImGui.GetIO().KeyShift);
            }
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(4);
        }
    }

    private readonly record struct MiniBarConflictItem(MixMatchConflictFlags Flag, string Message, string FixLabel);
    private readonly List<MiniBarConflictItem> _miniBarConflicts = new(5);
    private static readonly string[] MiniBarShaderCountLabels =
        ["Shaders 0/8", "Shaders 1/8", "Shaders 2/8", "Shaders 3/8", "Shaders 4/8", "Shaders 5/8", "Shaders 6/8", "Shaders 7/8", "Shaders 8/8"];
    private uint _miniBarCachedBridgeVer = uint.MaxValue;
    private string _miniBarCachedBridgeLabel = "Bridge v0.0.0";

    private List<MiniBarConflictItem> CollectActiveMiniBarConflicts()
    {
        var list = _miniBarConflicts;
        list.Clear();
        MixMatchConflictFlags conflicts = GetActiveActionableConflicts();
        if (conflicts == MixMatchConflictFlags.None)
            return list;

        if ((conflicts & MixMatchConflictFlags.ExternalKeepUi) != 0)
            list.Add(new(MixMatchConflictFlags.ExternalKeepUi, "KeepUI / UIMask active alongside Native Pre-UI.", "Disable Pre-UI"));
        if ((conflicts & MixMatchConflictFlags.ExternalDof) != 0)
            list.Add(new(MixMatchConflictFlags.ExternalDof, "External DoF (ADOF / CinematicDOF) active alongside Lumia DoF.", "Pause Lumia DoF"));
        if ((conflicts & MixMatchConflictFlags.ExternalVerticalPreview) != 0)
            list.Add(new(MixMatchConflictFlags.ExternalVerticalPreview, "External VerticalPreviewer active alongside Lumia Vertical.", "Pause Lumia Vertical"));
        if ((conflicts & MixMatchConflictFlags.ExternalColorAboveLumia) != 0)
            list.Add(new(MixMatchConflictFlags.ExternalColorAboveLumia, "External LUT / Color above Lumia Color with Pre-Tonemap HDR ON.", "Companion Mode"));
        if ((conflicts & MixMatchConflictFlags.VerticalPreviewNotLast) != 0)
            list.Add(new(MixMatchConflictFlags.VerticalPreviewNotLast, "Lumia VerticalPreview is not last in ReShade technique order.", "Preset Composer"));

        return list;
    }

    private void ExecuteMiniBarConflictFix(MixMatchConflictFlags flag)
    {
        switch (flag)
        {
            case MixMatchConflictFlags.ExternalKeepUi:
                DisableNativePreUiForConflict();
                break;
            case MixMatchConflictFlags.ExternalDof:
                _colorState.DoFEnabled = false;
                break;
            case MixMatchConflictFlags.ExternalVerticalPreview:
                _config.VerticalPreviewEnabled = false;
                SaveConfig();
                break;
            case MixMatchConflictFlags.ExternalColorAboveLumia:
                SwitchToCompanionMode();
                break;
            case MixMatchConflictFlags.VerticalPreviewNotLast:
                if (!_config.CompanionMode) SwitchToCompanionMode();
                TransitionToMainWindow(targetWorkspace: 5);
                break;
        }
    }

    private void DrawMiniBarConflictPill(string label, float pillW, List<MiniBarConflictItem> conflicts)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 size = new(pillW, 24f);
        bool hasConflicts = conflicts.Count > 0;
        bool clicked = ImGui.InvisibleButton("##mb_conflict_pill", size);
        bool hov = ImGui.IsItemHovered();

        var dl = ImGui.GetWindowDrawList();
        bool isLight = StudioTheme.IsLightTheme;

        if (!hasConflicts)
        {
            Vector4 green = StudioTheme.StatusGreen;
            Vector4 gBg = isLight
                ? new Vector4(green.X, green.Y, green.Z, hov ? 0.16f : 0.11f)
                : new Vector4(green.X, green.Y, green.Z, hov ? 0.20f : 0.13f);
            Vector4 gBd = new(green.X, green.Y, green.Z, hov ? 0.62f : 0.42f);

            dl.AddRectFilled(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(gBg), 6f);
            dl.AddRect(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(gBd), 6f, ImDrawFlags.None, 1f);

            float dotX = p0.X + 8.5f;
            float midY = p0.Y + size.Y * 0.5f;
            dl.AddCircleFilled(new Vector2(dotX, midY), 3.0f, ImGui.ColorConvertFloat4ToU32(green));

            Vector2 gSz = ImGui.CalcTextSize(label);
            dl.AddText(new Vector2(dotX + 6.5f, p0.Y + (size.Y - gSz.Y) * 0.5f),
                ImGui.ColorConvertFloat4ToU32(green), label);

            if (hov)
                ImGui.SetTooltip("No conflict detected.");
            return;
        }

        Vector4 amber = StudioTheme.StatusAmber;
        Vector4 bg = isLight
            ? new Vector4(0.99f, 0.92f, 0.76f, hov ? 1.00f : 0.94f)
            : new Vector4(0.32f, 0.22f, 0.05f, hov ? 0.96f : 0.84f);
        Vector4 brd = new(amber.X, amber.Y, amber.Z, hov ? 0.92f : 0.68f);

        dl.AddRectFilled(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(bg), 6f);
        dl.AddRect(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(brd), 6f, ImDrawFlags.None, 1f);

        Vector2 tSz = ImGui.CalcTextSize(label);
        dl.AddText(new Vector2(p0.X + (size.X - tSz.X) * 0.5f, p0.Y + (size.Y - tSz.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(amber), label);

        if (hov)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(conflicts.Count == 1 ? "Active Mix & Match Conflict:" : $"Active Mix & Match Conflicts ({conflicts.Count}):");
            foreach (var c in conflicts)
                sb.Append("  • ").AppendLine(c.Message);
            sb.AppendLine();
            sb.Append(conflicts.Count == 1
                ? $"Click to fix ({conflicts[0].FixLabel})."
                : "Click to view & fix individual conflicts or Fix All.");
            ImGui.SetTooltip(sb.ToString());
        }

        if (clicked)
        {
            if (conflicts.Count == 1)
                ExecuteMiniBarConflictFix(conflicts[0].Flag);
            else
                ImGui.OpenPopup("##mb_conflicts_popup");
        }

        if (ImGui.BeginPopup("##mb_conflicts_popup"))
        {
            ImGui.TextColored(amber, $"Mix & Match Conflicts ({conflicts.Count})");
            ImGui.Separator();
            ImGui.Spacing();

            for (int i = 0; i < conflicts.Count; i++)
            {
                var c = conflicts[i];
                ImGui.TextUnformatted($"• {c.Message}");
                ImGui.SameLine(0, 10f);
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.76f, 0.48f, 0.08f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.88f, 0.58f, 0.14f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                if (ImGui.SmallButton($"{c.FixLabel}##mb_cfix_{i}"))
                {
                    ExecuteMiniBarConflictFix(c.Flag);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.PopStyleColor(3);
            }

            if (conflicts.Count > 1)
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.14f, 0.52f, 0.36f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.18f, 0.64f, 0.44f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                if (ImGui.Button($"Fix All ({conflicts.Count})##mb_cfix_all", new Vector2(-1f, 24f)))
                {
                    for (int i = 0; i < conflicts.Count; i++)
                        ExecuteMiniBarConflictFix(conflicts[i].Flag);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.PopStyleColor(3);
            }

            ImGui.EndPopup();
        }
    }

    private static void DrawMiniBarDragGrip(ImDrawListPtr dl, StudioTheme.StudioPalette pal)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(8f, 24f));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Drag anywhere on the Mini Bar to move it.\nUse /lumia mini to toggle anytime.");

        uint dotCol = ImGui.ColorConvertFloat4ToU32(new Vector4(pal.TextDisabled.X, pal.TextDisabled.Y, pal.TextDisabled.Z, 0.72f));
        for (int row = 0; row < 3; row++)
        {
            float y = p0.Y + 6f + row * 6f;
            dl.AddCircleFilled(new Vector2(p0.X + 2f, y), 1.3f, dotCol);
            dl.AddCircleFilled(new Vector2(p0.X + 6.5f, y), 1.3f, dotCol);
        }
    }

    private static void DrawMiniBarInlineDivider(ImDrawListPtr dl, uint divCol)
    {
        ImGui.SameLine(0, 5);
        Vector2 p = ImGui.GetCursorScreenPos();
        dl.AddLine(new Vector2(p.X, p.Y + 4f), new Vector2(p.X, p.Y + 20f), divCol, 1f);
        ImGui.Dummy(new Vector2(1f, 24f));
        ImGui.SameLine(0, 5);
    }

    private void DrawMiniBarStatusPills()
    {
        bool bridgeReady = _lightStatus != ShaderConnectionStatus.BridgeNotInstalled
                        || _colorStatus != ColorConnectionStatus.BridgeNotInstalled
                        || _ssgiStatus != ShaderConnectionStatus.BridgeNotInstalled
                        || _godRaysStatus != ShaderConnectionStatus.BridgeNotInstalled;

        // 1. Shaders summary pill (identical logic to Hub status bar, including ReShade FX Paused detection)
        bool reshadeEffectsPaused =
               _lightStatus      == ShaderConnectionStatus.ReshadeEffectsOff
            || _ssgiStatus       == ShaderConnectionStatus.ReshadeEffectsOff
            || _godRaysStatus    == ShaderConnectionStatus.ReshadeEffectsOff
            || _vertPrevStatus   == ShaderConnectionStatus.ReshadeEffectsOff
            || _stageDepthStatus == ShaderConnectionStatus.ReshadeEffectsOff
            || _particlesStatus  == ShaderConnectionStatus.ReshadeEffectsOff
            || _colorStatus      == ColorConnectionStatus.ReShadeEffectsOff
            || _opticsStatus     == ColorConnectionStatus.ReShadeEffectsOff;

        int ssgiSt  = _ssgiStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_ssgiStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int lightSt = _lightStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_lightStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        bool godRaysOldShader = _godRaysStatus is ShaderConnectionStatus.ShaderEnabled or ShaderConnectionStatus.ShaderDisabled
                             && !(_godRaysIpc?.HasUniforms ?? false);
        int raysSt  = godRaysOldShader ? 1 : (_godRaysStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_godRaysStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0));
        int dofSt   = _opticsStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_opticsStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0);
        int colorSt = _colorStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_colorStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0);
        int vertSt  = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_vertPrevStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int stageSt = _stageDepthStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_stageDepthStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int fxSt    = _particlesStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_particlesStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);

        int readyCount = (ssgiSt == 2 ? 1 : 0) + (lightSt == 2 ? 1 : 0) + (raysSt == 2 ? 1 : 0)
                       + (dofSt == 2 ? 1 : 0) + (colorSt == 2 ? 1 : 0) + (vertSt == 2 ? 1 : 0)
                       + (stageSt == 2 ? 1 : 0) + (fxSt == 2 ? 1 : 0);
        GetPendingShaderUpdates(out int outdatedFxCount, out int missingFxCount, out string pendingNames);
        bool anyOutdatedFx = outdatedFxCount > 0 || godRaysOldShader;
        bool anyMissingShader = !reshadeEffectsPaused && (ssgiSt == 0 || lightSt == 0 || raysSt == 0 || dofSt == 0 || colorSt == 0 || vertSt == 0 || stageSt == 0 || fxSt == 0 || missingFxCount > 0 || anyOutdatedFx);
        int summaryLevel = !bridgeReady
            ? 0
            : (reshadeEffectsPaused ? 1 : ((readyCount == 8 && !anyOutdatedFx && missingFxCount == 0) ? 2 : (anyMissingShader && !anyOutdatedFx ? 0 : 1)));

        static string FmtSh(int st) => st == 2 ? "Ready" : (st == 1 ? "Disabled" : "Not Installed");

        string shaderLabel = reshadeEffectsPaused
            ? "FX Paused"
            : (anyOutdatedFx ? $"Update ({Math.Max(1, outdatedFxCount)})" : MiniBarShaderCountLabels[Math.Clamp(readyCount, 0, 8)]);
        bool isCompilingShaders = _reshadeReloadPending || _composerView.IsCompilingShaders(_composerIpc);
        if (isCompilingShaders)
        {
            StudioTheme.DrawCompilingPill("Compiling Shaders...", "ReShade is compiling shaders — effects will resume automatically once finished.");
        }
        else
        {
            bool shaderClicked = StudioTheme.DrawStatusPillInteractive(
                shaderLabel, summaryLevel, clickable: summaryLevel == 1, out bool shaderHov, "##mb_pill_shaders",
                appendStateSuffix: !reshadeEffectsPaused && !anyOutdatedFx);

            if (shaderHov)
            {
                string shaderDesc = reshadeEffectsPaused
                    ? "ReShade Effects are globally paused.\nAll installed Lumia shaders are temporarily bypassed.\n\nClick this pill (or use your ReShade Effects Toggle hotkey) to resume."
                    : $"Lumia Core Shaders ({readyCount}/8 Ready):\n" +
                      $"  Studio Light: {FmtSh(lightSt)}\n" +
                      $"  Color Studio: {FmtSh(colorSt)}\n" +
                      $"  Optics DoF: {FmtSh(dofSt)}\n" +
                      $"  SSGI: {FmtSh(ssgiSt)}\n" +
                      $"  God Rays: {(godRaysOldShader ? "Outdated" : FmtSh(raysSt))}\n" +
                      $"  Vertical Preview: {FmtSh(vertSt)}\n" +
                      $"  Stage Depth: {FmtSh(stageSt)}\n" +
                      $"  3D Particles: {FmtSh(fxSt)}" +
                      (outdatedFxCount > 0 ? $"\n\nUpdate available ({outdatedFxCount}): {pendingNames}\nClick to update & Smart Fast Reload." : string.Empty) +
                      (summaryLevel == 1 && !anyOutdatedFx ? "\n\nClick to enable all disabled shaders." : string.Empty);

                string tip = summaryLevel switch
                {
                    2 => $"{shaderDesc}\nStatus: ENABLED & READY",
                    1 => $"{shaderDesc}\nStatus: Disabled in ReShade.\nClick to 1-Click Enable!",
                    _ => $"{shaderDesc}\nStatus: Shader not loaded in active ReShade preset.",
                };
                ImGui.SetTooltip(tip);
            }

            if (shaderClicked)
            {
                if (reshadeEffectsPaused)
                {
                    _composerIpc?.RequestSetEffectsState(true);
                    _lightEnableReqSeq++;
                }
                else if (anyOutdatedFx && (_shaderInstaller?.HasBundledShaders ?? false))
                {
                    ExecuteOneClickShaderUpdateAndReload();
                }
                else
                {
                    if (ssgiSt == 1)  _ssgiEnableReqSeq++;
                    if (lightSt == 1) _lightEnableReqSeq++;
                    if (raysSt == 1 && !godRaysOldShader) _godRaysEnableReqSeq++;
                    if (dofSt == 1)   _opticsEnableReqSeq++;
                    if (colorSt == 1) _colorEnableReqSeq++;
                    if (vertSt == 1)  _vertPrevEnableReqSeq++;
                    if (stageSt == 1) _stageDepthEnableReqSeq++;
                    if (fxSt == 1)    _particlesEnableReqSeq++;
                }
            }
        }

        ImGui.SameLine(0, 4);

        // 2. Bridge Status Pill (clickable when offline so clicking opens Settings directly)
        uint ver = GetActiveBridgeVersion();
        if (bridgeReady && ver != _miniBarCachedBridgeVer)
        {
            _miniBarCachedBridgeVer = ver;
            _miniBarCachedBridgeLabel = $"Bridge v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}";
        }
        string bridgeLabel = bridgeReady ? _miniBarCachedBridgeLabel : "Bridge Offline";
        bool bridgeClicked = StudioTheme.DrawStatusPillInteractive(
            bridgeLabel, bridgeReady ? 2 : 0, clickable: !bridgeReady, out bool bridgeHov, "##mb_pill_bridge",
            appendStateSuffix: false);

        if (bridgeHov)
        {
            string bridgeTip = bridgeReady
                ? $"Embedded ReShade 6 Bridge connected (v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}).\nStatus: ENABLED & READY"
                : $"{(_bridgeLoader?.DetailMessage ?? "ReShade 6 Bridge not connected.\nRequires ReShade 6.0+ with full add-on support.")}\nClick to open Settings.";
            ImGui.SetTooltip(bridgeTip);
        }

        if (bridgeClicked && !bridgeReady)
        {
            TransitionToMainWindow(targetWorkspace: 3);
        }
    }

    private void DrawMiniBarModeSwitch(float w, float h)
    {
        bool isComp = _config.CompanionMode;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        const float pad = 2f;
        float halfW = (w - pad * 3f) * 0.5f;

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        dl.AddRectFilled(p0, p0 + new Vector2(w, h), ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTrackBg), 6f);
        dl.AddRect(p0, p0 + new Vector2(w, h), ImGui.ColorConvertFloat4ToU32(new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, pal.IsLight ? 0.34f : 0.45f)), 6f);

        Vector4 accent = isComp ? StudioTheme.AccentComposer : StudioTheme.AccentColor;
        Vector4 hoverTint = pal.IsLight ? new Vector4(0f, 0f, 0f, 0.05f) : new Vector4(1f, 1f, 1f, 0.06f);

        // Left: Studio (All-in-One)
        Vector2 b1Min = p0 + new Vector2(pad, pad);
        Vector2 b1Sz = new(halfW, h - pad * 2f);
        ImGui.SetCursorScreenPos(b1Min);
        if (ImGui.InvisibleButton("##mb_mode_all", b1Sz) && isComp)
            SwitchToAllInOneMode();
        bool hov1 = ImGui.IsItemHovered();
        if (!isComp)
        {
            dl.AddRectFilled(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, pal.IsLight ? 0.16f : 0.24f)), 4.5f);
            dl.AddRect(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.80f)), 4.5f);
        }
        else if (hov1)
        {
            dl.AddRectFilled(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(hoverTint), 4.5f);
        }
        const string lbl1 = "Studio";
        Vector2 ts1 = ImGui.CalcTextSize(lbl1);
        dl.AddText(b1Min + new Vector2((b1Sz.X - ts1.X) * 0.5f, (b1Sz.Y - ts1.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(!isComp ? StudioTheme.AdaptText(accent) : StudioTheme.UiTextSecondary), lbl1);
        if (hov1)
            ImGui.SetTooltip("All-in-One Studio Mode:\nUses LumiaStudio_Master.ini with full Lighting, ColorStudio, Optics DoF & Framing.");

        // Right: Companion (Mix & Match)
        Vector2 b2Min = p0 + new Vector2(pad * 2f + halfW, pad);
        Vector2 b2Sz = new(halfW, h - pad * 2f);
        ImGui.SetCursorScreenPos(b2Min);
        if (ImGui.InvisibleButton("##mb_mode_comp", b2Sz) && !isComp)
            SwitchToCompanionMode();
        bool hov2 = ImGui.IsItemHovered();
        if (isComp)
        {
            dl.AddRectFilled(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, pal.IsLight ? 0.16f : 0.24f)), 4.5f);
            dl.AddRect(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.82f)), 4.5f);
        }
        else if (hov2)
        {
            dl.AddRectFilled(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(hoverTint), 4.5f);
        }
        const string lbl2 = "Companion";
        Vector2 ts2 = ImGui.CalcTextSize(lbl2);
        dl.AddText(b2Min + new Vector2((b2Sz.X - ts2.X) * 0.5f, (b2Sz.Y - ts2.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(isComp ? StudioTheme.AdaptText(accent) : StudioTheme.UiTextSecondary), lbl2);
        if (hov2)
            ImGui.SetTooltip("Companion (Mix & Match) Mode:\nUnlocks Quick Preset Composer (< / Dropdown / >) and pauses Lumia ColorStudio so external preset colors stay intact.");

        // Restore cursor to end of widget so SameLine works cleanly
        ImGui.SetCursorScreenPos(p0);
        ImGui.Dummy(new Vector2(w, h));
    }

    private static bool DrawMiniBarExpandButton(string id, Vector2 size)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        Vector4 acc = StudioTheme.AccentHub;
        StudioTheme.DrawGlassCardBackground(dl, p0, p0 + size, acc, 5f, active: false, hovered: hov, held: held);

        Vector2 c = p0 + size * 0.5f;
        uint col = ImGui.ColorConvertFloat4ToU32(hov ? StudioTheme.AdaptText(acc) : pal.Text);
        // Diagonal expand arrows (top-right & bottom-left)
        dl.AddLine(c + new Vector2(-4.5f, 4.5f), c + new Vector2(4.5f, -4.5f), col, 1.5f);
        dl.AddLine(c + new Vector2(1.0f, -4.5f), c + new Vector2(4.5f, -4.5f), col, 1.5f);
        dl.AddLine(c + new Vector2(4.5f, -4.5f), c + new Vector2(4.5f, -1.0f), col, 1.5f);
        dl.AddLine(c + new Vector2(-4.5f, 1.0f), c + new Vector2(-4.5f, 4.5f), col, 1.5f);
        dl.AddLine(c + new Vector2(-4.5f, 4.5f), c + new Vector2(-1.0f, 4.5f), col, 1.5f);

        if (hov)
            ImGui.SetTooltip("Expand back to full Lumia Studio Hub");
        return clicked;
    }

    private static bool DrawMiniBarCloseButton(string id, Vector2 size)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        if (hov)
            dl.AddRectFilled(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusRed.X, StudioTheme.StatusRed.Y, StudioTheme.StatusRed.Z, 0.18f)), 5f);

        Vector2 c = p0 + size * 0.5f;
        uint col = ImGui.ColorConvertFloat4ToU32(hov ? StudioTheme.StatusRed : pal.TextDisabled);
        dl.AddLine(c + new Vector2(-3.8f, -3.8f), c + new Vector2(3.8f, 3.8f), col, 1.6f);
        dl.AddLine(c + new Vector2(3.8f, -3.8f), c + new Vector2(-3.8f, 3.8f), col, 1.6f);

        if (hov)
            ImGui.SetTooltip("Hide Mini Bar (re-open anytime with /lumia mini)");
        return clicked;
    }

    private bool DrawMiniBarLaunchPill(string id)
    {
        const string label = "Mini";
        Vector2 tSz = ImGui.CalcTextSize(label);
        Vector2 size = new(tSz.X + 16f, 20f);
        Vector2 p0 = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        Vector4 acc = StudioTheme.AccentHub;
        StudioTheme.DrawGlassCardBackground(dl, p0, p0 + size, acc, 5f, active: _miniBarOpen, hovered: hov, held: held);

        uint col = ImGui.ColorConvertFloat4ToU32(hov || _miniBarOpen ? StudioTheme.AdaptText(acc) : pal.Text);
        dl.AddText(new Vector2(p0.X + (size.X - tSz.X) * 0.5f, p0.Y + (size.Y - tSz.Y) * 0.5f), col, label);

        if (hov)
            ImGui.SetTooltip("Switch to Floating Mini Bar (/lumia mini)\nCompact 2-row dock with all module toggles, status pills, Studio/Companion switch & Quick Preset Composer.");
        return clicked;
    }
}
