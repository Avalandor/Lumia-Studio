using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LumiaStudio.Optics;
using LumiaStudio.UI;


namespace LumiaStudio;

public sealed partial class Plugin
{
    // ========================================================================
    //  UNIFIED STUDIO UI SHELL (HUB + PERSISTENT MODE SWITCHER)
    // ========================================================================
    private void OnDrawUi()
    {
        if (_disposed || _bridgeLoader == null || _shaderInstaller == null ||
            _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        // Fallback ImGui Vertical Previewer overlay (only draws when Lumia_VerticalPreview.fx is NOT live;
        // when the GPU shader IS live, it renders true 90° rotated video + native enabled_in_screenshot = false)
        try
        {
            bool gpuVertPrevLive = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled && (_vertPrevIpc?.HasUniforms ?? false);
            _verticalPreviewer.DrawFallbackOverlay(_config, _clientState.IsGPosing, false, gpuVertPrevLive);
            _cameraViewfinder.DrawLiveOverlay(_config, _cam, _colorState, _verticalPreviewer, _stickerOverlay, _clientState.IsGPosing, _lastEffectiveFocalMm, _lastEffectiveFocusUV);
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }

        // Draw 3D ImGuizmo when active in GPose
        try
        {
            bool lightingVisible = (_windowOpen && _workspaceMode == 1 && !_popoutLighting) || _popoutLighting;
            bool hideGizmoForTab = _config.AutoHideGizmosOutsideLighting && !lightingVisible;
            _lightingView.DrawViewportImGuizmo(_config.GizmoScale, hideGizmoForTab, lightingVisible, _config.SnapRotation45);
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }

        _holdCompareOriginal = false;
        if (_windowOpen)
        {
            using var theme = StudioTheme.Push(_workspaceMode, _config.WindowBgAlpha);

            ImGui.SetNextWindowSizeConstraints(new Vector2(460, 420), new Vector2(1400, 1400));
            ImGui.SetNextWindowSize(new Vector2(580, 790), ImGuiCond.FirstUseEver);
            var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            bool open = ImGui.Begin("Lumia Studio v1.1.0###LumiaStudio", ref _windowOpen, winFlags);
            try
            {
                if (open)
                {
                    StudioTheme.DrawWindowGlassChrome(_workspaceMode);

                    // Persistent Top Mode Switcher (always locked at very top!)
                    bool lightLive = _lightingView.GetLightVisualState()   == StudioIconButtons.ToggleVisualState.Active
                                  || _lightingView.GetSsgiVisualState()    == StudioIconButtons.ToggleVisualState.Active
                                  || _lightingView.GetGodRaysVisualState() == StudioIconButtons.ToggleVisualState.Active;
                    bool colorLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                                  || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;
                    bool stageLive = _stageDepthState.Enabled || _particlesState.Enabled || _config.ViewfinderEnabled || _config.StickersEnabled || _config.VerticalPreviewEnabled;

                    int prevMode = _workspaceMode;
                    _workspaceMode = StudioIconButtons.DrawWorkspaceSwitcher(_workspaceMode, lightLive, colorLive, stageLive);
                    if (_workspaceMode != prevMode && _workspaceMode <= 2)
                    {
                        _config.LastWorkspaceMode = _workspaceMode;
                        if (_config.StartupWorkspace == 3) SaveConfig();
                    }
                    ImGui.Spacing();

                    switch (_workspaceMode)
                    {
                        case 0:
                            DrawStudioHub();
                            break;
                        case 1:
                            if (_popoutLighting)
                            {
                                DrawPoppedOutPlaceholder("Lighting & GI", () => _popoutLighting = false);
                            }
                            else
                            {
                                _lightingView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    DrawVerticalPreviewToolbarButton,
                                    _godRaysStatus,
                                    _godRaysIpc.HasUniforms,
                                    s => DrawPopoutToolbarButton("##pop_light_dock", false, s, () => _popoutLighting = true),
                                    _config.SnapRotation45,
                                    DrawViewfinderToolbarButton,
                                    s => DrawCompareToolbarButton("##cmp_light_dock", s));
                            }
                            break;
                        case 2:
                            if (_popoutColor)
                            {
                                DrawPoppedOutPlaceholder("Camera & Color", () => _popoutColor = false);
                            }
                            else
                            {
                                _colorView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    DrawVerticalPreviewToolbarButton,
                                    _lastEffectiveFocalMm,
                                    s => DrawPopoutToolbarButton("##pop_color_dock", false, s, () => _popoutColor = true),
                                    DrawViewfinderToolbarButton,
                                    s => DrawCompareToolbarButton("##cmp_color_dock", s));
                            }
                            break;
                        case 3:
                            uint bridgeVer = GetActiveBridgeVersion();
                            long nowSettingsMs = Environment.TickCount64;
                            bool canReloadNow = bridgeVer >= 10000u && nowSettingsMs >= _reshadeReloadCooldownUntilMs;
                            string reloadNote = nowSettingsMs < _reshadeReloadNoticeUntilMs ? _reshadeReloadNotice : string.Empty;
                            _settingsView.DrawWorkspace(
                                _config,
                                SaveConfig,
                                ApplyRuntimeUiSettings,
                                ApplyModuleDefaultsNow,
                                DrawUnifiedBridgeStatusBar,
                                () =>
                                {
                                    _lightEnableReqSeq++;
                                    _colorEnableReqSeq++;
                                    _opticsEnableReqSeq++;
                                    _ssgiEnableReqSeq++;
                                    _godRaysEnableReqSeq++;
                                },
                                TriggerReshadeReload,
                                canReloadNow,
                                _reshadeReloadPending,
                                reloadNote,
                                _cam,
                                _bridgeLoader,
                                _shaderInstaller,
                                _verticalPreviewer,
                                bridgeVer,
                                _lightStatus,
                                _colorStatus,
                                _opticsStatus,
                                _ssgiStatus,
                                _godRaysStatus,
                                _godRaysIpc.HasUniforms,
                                _vertPrevStatus,
                                () => _vertPrevEnableReqSeq++,
                                _sceneFiles,
                                _configRoot,
                                _scenePresetDir,
                                _lightPresetDir,
                                _colorPresetDir,
                                _engineV2Ipc,
                                _cameraViewfinder,
                                _clientState.IsGPosing,
                                _stageDepthStatus,
                                _particlesStatus,
                                BuildSupportReport,
                                OpenWelcomePopup);
                            break;
                        case 4:
                            if (_popoutStage)
                            {
                                DrawPoppedOutPlaceholder("Stage & Framing", () => _popoutStage = false);
                            }
                            else
                            {
                                _stageView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    _stageDepthState,
                                    _stageDepthStatus,
                                    _stageDepthIpc,
                                    () => _stageDepthEnableReqSeq++,
                                    _particlesState,
                                    _particlesStatus,
                                    () => _particlesEnableReqSeq++,
                                    _cameraViewfinder,
                                    _stickerOverlay,
                                    _verticalPreviewer,
                                    _vertPrevStatus,
                                    () => _vertPrevEnableReqSeq++,
                                    GetActiveBridgeVersion(),
                                    _bridgeLoader.ReShadeBasePath,
                                    _config,
                                    SaveConfig,
                                    _cam,
                                    _clientState.IsGPosing,
                                    () => _workspaceMode = 3,
                                    s => DrawPopoutToolbarButton("##pop_stage_dock", false, s, () => _popoutStage = true),
                                    s => DrawCompareToolbarButton("##cmp_stage_dock", s));
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                LogDrawException(ex);
            }
            finally
            {
                ImGui.End();
            }
        }

        // Independent Pop-Out Module Windows (stay open even if main Hub window is closed!)
        if (_popoutLighting)
        {
            DrawPopoutModuleWindow(1, "Lighting & GI", ref _popoutLighting, new Vector2(540, 760), () =>
                _lightingView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    DrawVerticalPreviewToolbarButton,
                    _godRaysStatus,
                    _godRaysIpc.HasUniforms,
                    s => DrawPopoutToolbarButton("##pop_light_float", true, s, () => _popoutLighting = false),
                    _config.SnapRotation45,
                    DrawViewfinderToolbarButton,
                    s => DrawCompareToolbarButton("##cmp_light_float", s)));
        }

        if (_popoutColor)
        {
            DrawPopoutModuleWindow(2, "Camera & Color", ref _popoutColor, new Vector2(520, 740), () =>
                _colorView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    DrawVerticalPreviewToolbarButton,
                    _lastEffectiveFocalMm,
                    s => DrawPopoutToolbarButton("##pop_color_float", true, s, () => _popoutColor = false),
                    DrawViewfinderToolbarButton,
                    s => DrawCompareToolbarButton("##cmp_color_float", s)));
        }

        if (_popoutStage)
        {
            DrawPopoutModuleWindow(4, "Stage & Framing", ref _popoutStage, new Vector2(520, 740), () =>
                _stageView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    _stageDepthState,
                    _stageDepthStatus,
                    _stageDepthIpc,
                    () => _stageDepthEnableReqSeq++,
                    _particlesState,
                    _particlesStatus,
                    () => _particlesEnableReqSeq++,
                    _cameraViewfinder,
                    _stickerOverlay,
                    _verticalPreviewer,
                    _vertPrevStatus,
                    () => _vertPrevEnableReqSeq++,
                    GetActiveBridgeVersion(),
                    _bridgeLoader.ReShadeBasePath,
                    _config,
                    SaveConfig,
                    _cam,
                    _clientState.IsGPosing,
                    () => { _windowOpen = true; _workspaceMode = 3; },
                    s => DrawPopoutToolbarButton("##pop_stage_float", true, s, () => _popoutStage = false),
                    s => DrawCompareToolbarButton("##cmp_stage_float", s)));
        }

        // First-run Welcome & Quick Setup Popup (appears once after login; re-openable via /lumia welcome or Settings)
        if (_welcomePopupPending && _clientState.IsLoggedIn)
            OpenWelcomePopup();

        if (_welcomePopupOpen)
        {
            try
            {
                _welcomePopup.Draw(
                    ref _welcomePopupOpen,
                    _config,
                    _bridgeLoader,
                    _shaderInstaller,
                    GetActiveBridgeVersion(),
                    onOpenGuidedSetup: () =>
                    {
                        _workspaceMode = 3;
                        _windowOpen = true;
                    },
                    onOpenHub: () =>
                    {
                        _workspaceMode = 0;
                        _windowOpen = true;
                    },
                    onDismissed: () =>
                    {
                        if (!_config.HasSeenWelcomePopup)
                        {
                            _config.HasSeenWelcomePopup = true;
                            SaveConfig();
                        }
                    });
            }
            catch (Exception ex)
            {
                LogDrawException(ex);
            }
        }
    }

    private void DrawPopoutModuleWindow(int mode, string title, ref bool openFlag, Vector2 defaultSize, Action drawBody)
    {
        using var theme = StudioTheme.Push(mode, _config.WindowBgAlpha);
        ImGui.SetNextWindowSizeConstraints(new Vector2(420, 380), new Vector2(1400, 1400));
        ImGui.SetNextWindowSize(defaultSize, ImGuiCond.FirstUseEver);
        var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        bool open = ImGui.Begin($"Lumia — {title}###LumiaPopout_{mode}", ref openFlag, winFlags);
        try
        {
            if (open)
            {
                StudioTheme.DrawWindowGlassChrome(mode);
                drawBody();
            }
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }
        finally
        {
            ImGui.End();
        }
    }

    private static void DrawPopoutToolbarButton(string id, bool isPoppedOut, Vector2 size, Action onToggle)
    {
        string tip = isPoppedOut
            ? "Dock Back into Main Window\nReturns this module to the main Lumia Studio window."
            : "Pop Out to Separate Window\nOpens this module in its own floating window for multi-window editing.";
        if (StudioIconButtons.DrawToolPopoutButton(id, isPoppedOut, size, tip))
            onToggle();
    }

    private static void DrawPoppedOutPlaceholder(string moduleName, Action onDock)
    {
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.35f, 0.88f, 1.00f, 1f), $"{moduleName} is currently popped out in its own window.");
        ImGui.TextDisabled("You can work side-by-side with other modules (e.g. Lighting & GI + Camera & Color).");
        ImGui.Spacing();
        if (ImGui.Button($"Dock {moduleName} Back Here##dock_{moduleName}", new Vector2(220f, 30f)))
            onDock();
    }

    private void LogDrawException(Exception ex)
    {
        long nowMs = Environment.TickCount64;
        if (nowMs - _lastDrawErrorLogMs >= 5000)
        {
            _lastDrawErrorLogMs = nowMs;
            _log.Error(ex, "Unhandled exception in OnDrawUi.");
        }
    }

    // ========================================================================
    //  STUDIO HUB — CARD LAUNCHER + QUICK MODULE TOGGLES + FULL-SCENE PRESETS
    // ========================================================================
    private void DrawStudioHub()
    {
        DrawUnifiedBridgeStatusBar();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.BeginChild("##StudioHubScroll", Vector2.Zero, false))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 8f;
            float cardW = MathF.Max(136f, MathF.Floor((availW - gap * 2f) / 3f));
            const float cardH = 168f;

            bool inGpose = _clientState.IsGPosing;
            bool lightAnyLive = _lightingView.GetLightVisualState()   == StudioIconButtons.ToggleVisualState.Active
                             || _lightingView.GetSsgiVisualState()    == StudioIconButtons.ToggleVisualState.Active
                             || _lightingView.GetGodRaysVisualState() == StudioIconButtons.ToggleVisualState.Active;
            bool colorAnyLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                             || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;

            var stageDepthVis = !_stageDepthState.Enabled
                ? StudioIconButtons.ToggleVisualState.Off
                : ((!_stageDepthState.GposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby);
            var particlesVis = !_particlesState.Enabled
                ? StudioIconButtons.ToggleVisualState.Off
                : ((!_particlesState.GposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby);
            var viewfinderVis = !_config.ViewfinderEnabled
                ? StudioIconButtons.ToggleVisualState.Off
                : ((!_config.ViewfinderGposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby);
            var stickersVis = !_config.StickersEnabled
                ? StudioIconButtons.ToggleVisualState.Off
                : ((!_config.StickersGposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby);
            var vertPrevVis = !_config.VerticalPreviewEnabled
                ? StudioIconButtons.ToggleVisualState.Off
                : ((!_config.VerticalPreviewGposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby);
            bool stageAnyLive = stageDepthVis == StudioIconButtons.ToggleVisualState.Active
                             || particlesVis  == StudioIconButtons.ToggleVisualState.Active
                             || viewfinderVis == StudioIconButtons.ToggleVisualState.Active
                             || stickersVis   == StudioIconButtons.ToggleVisualState.Active
                             || vertPrevVis   == StudioIconButtons.ToggleVisualState.Active;

            const float hubIconH = 34f;

            // Card 1: Lighting & GI
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_lighting",
                new Vector2(cardW, cardH),
                0,
                "LIGHTING & GI",
                "World-Space Studio",
                string.Empty,
                string.Empty,
                lightAnyLive,
                new Vector4(1.00f, 0.78f, 0.28f, 1f)))
            {
                _workspaceMode = 1;
            }

            ImGui.Spacing();
            float lightBtnW = MathF.Floor((cardW - 8f) / 3f);
            Vector2 lightBtnSize = new(lightBtnW, hubIconH);

            var lightState = _lightingView.GetLightVisualState();
            string lightTip = lightState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Studio Lighting: ON (LIVE GPose)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Studio Lighting: STANDBY (GPose Only)\nEnter /gpose to render Studio Lights.",
                _                                           => "Studio Lighting: OFF\nClick to enable 20-Light Studio Lighting.",
            };
            if (StudioIconButtons.DrawLightToggleButton("##hub_tog_light", lightState, lightBtnSize, lightTip))
            {
                _studioState.BridgeActive = !_studioState.BridgeActive;
            }

            ImGui.SameLine(0, 4);
            var ssgiState = _lightingView.GetSsgiVisualState();
            string ssgiTip = ssgiState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "SSGI & AO: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "SSGI & AO: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "SSGI & AO: OFF\nClick to enable Live-FOV Global Illumination.",
            };
            if (StudioIconButtons.DrawSsgiToggleButton("##hub_tog_ssgi", ssgiState, lightBtnSize, ssgiTip))
                _ssgiState.Enabled = !_ssgiState.Enabled;

            ImGui.SameLine(0, 4);
            var raysState = _lightingView.GetGodRaysVisualState();
            string raysTip = raysState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "GodRays: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "GodRays: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "GodRays: OFF\nClick to enable Volumetric GodRays.",
            };
            if (StudioIconButtons.DrawGodRaysToggleButton("##hub_tog_rays", raysState, lightBtnSize, raysTip))
                _godRaysState.Enabled = !_godRaysState.Enabled;
            ImGui.EndGroup();

            ImGui.SameLine(0, gap);

            // Card 2: Camera & Color
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_color",
                new Vector2(cardW, cardH),
                1,
                "CAMERA & COLOR",
                "Color & Lens Optics",
                string.Empty,
                string.Empty,
                colorAnyLive,
                new Vector4(0.28f, 0.92f, 0.62f, 1f)))
            {
                _workspaceMode = 2;
            }

            ImGui.Spacing();
            float colorBtnW = MathF.Floor((cardW - 4f) * 0.5f);
            Vector2 colorBtnSize = new(colorBtnW, hubIconH);

            var colorState = _colorView.GetColorVisualState();
            string colorTip = colorState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Color Grading: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Color Grading: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "Color Grading: OFF\nClick to enable RGB Color Studio.",
            };
            if (StudioIconButtons.DrawRgbGradingButton("##hub_tog_color", colorState, colorBtnSize, colorTip))
                _colorState.GradingEnabled = !_colorState.GradingEnabled;

            ImGui.SameLine(0, 4);
            var dofState = _colorView.GetDofVisualState();
            string dofTip = dofState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Lens DoF & Eye-AF: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Lens DoF & Eye-AF: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "Lens DoF & Eye-AF: OFF\nClick to enable Camera Optics DoF.",
            };
            if (StudioIconButtons.DrawCameraDofButton("##hub_tog_dof", dofState, colorBtnSize, dofTip))
                _colorState.DoFEnabled = !_colorState.DoFEnabled;
            ImGui.EndGroup();

            ImGui.SameLine(0, gap);

            // Card 3: Stage & Framing
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_stage",
                new Vector2(cardW, cardH),
                2,
                "STAGE & FRAMING",
                "Backdrops & Particles",
                string.Empty,
                string.Empty,
                stageAnyLive,
                StudioTheme.AccentStage))
            {
                _workspaceMode = 4;
            }

            ImGui.Spacing();
            float stageBtnW = MathF.Floor((cardW - 12f) / 5f);
            Vector2 stageBtnSize = new(stageBtnW, hubIconH);

            string sdTip = stageDepthVis switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Stage Depth: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Stage Depth: STANDBY (GPose Only)\nEnter /gpose to render Stage Backdrops.",
                _                                           => "Stage Depth: OFF\nClick to enable Virtual Studio Backdrops.",
            };
            if (StudioIconButtons.DrawStageDepthToggleButton("##hub_tog_stage", stageDepthVis, stageBtnSize, sdTip))
            {
                _stageDepthState.Enabled = !_stageDepthState.Enabled;
                if (_stageDepthState.Enabled && _stageDepthStatus == ShaderConnectionStatus.ShaderDisabled)
                    _stageDepthEnableReqSeq++;
            }

            ImGui.SameLine(0, 3);
            string ptTip = particlesVis switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "3D Particles: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "3D Particles: STANDBY (GPose Only)\nEnter /gpose to render 3D Particles.",
                _                                           => "3D Particles: OFF\nClick to enable 3D Studio Particles.",
            };
            if (StudioIconButtons.DrawParticlesToggleButton("##hub_tog_particles", particlesVis, stageBtnSize, ptTip))
            {
                _particlesState.Enabled = !_particlesState.Enabled;
                if (_particlesState.Enabled && _particlesStatus == ShaderConnectionStatus.ShaderDisabled)
                    _particlesEnableReqSeq++;
            }

            ImGui.SameLine(0, 3);
            string vfTip = viewfinderVis switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Camera Viewfinder: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Camera Viewfinder: STANDBY (GPose Only)\nEnter /gpose to show Viewfinder.",
                _                                           => "Camera Viewfinder: OFF\nClick to enable live camera overlay.",
            };
            if (StudioIconButtons.DrawViewfinderToggleButton("##hub_tog_viewfinder", viewfinderVis, stageBtnSize, vfTip))
            {
                _config.ViewfinderEnabled = !_config.ViewfinderEnabled;
                SaveConfig();
            }

            ImGui.SameLine(0, 3);
            string stkTip = stickersVis switch
            {
                StudioIconButtons.ToggleVisualState.Active  => $"Stickers & Layers: ON ({_config.StickerLayers?.Count ?? 0} layers)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Stickers & Layers: STANDBY (GPose Only)\nEnter /gpose to show sticker layers.",
                _                                           => "Stickers & Layers: OFF\nClick to enable multi-layer PNG stickers.",
            };
            if (StudioIconButtons.DrawStickersToggleButton("##hub_tog_stickers", stickersVis, stageBtnSize, stkTip))
            {
                _config.StickersEnabled = !_config.StickersEnabled;
                SaveConfig();
            }

            ImGui.SameLine(0, 3);
            string vpTip = vertPrevVis switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Vertical Preview: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Vertical Preview: STANDBY (GPose Only)\nEnter /gpose for upright Vertical Preview.",
                _                                           => "Vertical Preview: OFF\nClick to enable 90 deg Vertical Previewer.",
            };
            if (StudioIconButtons.DrawVerticalToggleButton("##hub_tog_vert", vertPrevVis, stageBtnSize, vpTip))
            {
                _config.VerticalPreviewEnabled = !_config.VerticalPreviewEnabled;
                if (_config.VerticalPreviewEnabled && _vertPrevStatus == ShaderConnectionStatus.ShaderDisabled)
                    _vertPrevEnableReqSeq++;
                SaveConfig();
            }
            ImGui.EndGroup();

            if (_popoutLighting || _popoutColor || _popoutStage)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.35f, 0.88f, 1.00f, 1f), "Multi-Window Pop-Out Active:");
                ImGui.SameLine(0, 8);
                if (ImGui.SmallButton("Dock All Pop-Out Windows##hub_dock_all"))
                {
                    _popoutLighting = false;
                    _popoutColor = false;
                    _popoutStage = false;
                }
            }

            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // Hub Sub-Tabs: Full Scene Presets | User Guide | Patch Notes
            _hubSubTab = StudioIconButtons.DrawHubSubTabs(_hubSubTab);
            ImGui.Spacing();

            switch (_hubSubTab)
            {
                case 0: DrawHubFullScenePresets(availW); break;
                case 1: DrawHubUserGuide(); break;
                case 2: DrawHubPatchNotes(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawHubFullScenePresets(float availW)
    {
        ImGui.TextUnformatted("Save & Load Your Entire Studio Setup (Lights, GI, GodRays, Stage, Particles, DoF & Color):");
        ImGui.SetNextItemWidth(MathF.Max(180f, availW - 224f));
        bool enterSave = ImGui.InputTextWithHint("##fullSceneName", "Enter full scene preset name...", ref _newSceneName, 64, ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newSceneName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Scene") || (enterSave && canSave))
        {
            SaveFullScenePreset(_newSceneName);
            _newSceneName = string.Empty;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_scenePresetDir, createIfMissing: true, out string err))
                _sceneToast = $"Could not open folder: {err}";
        }

        // Clipboard Shareable Preset Code (LUMIA1:...) + Quick Update
        if (ImGui.SmallButton("Copy Scene Code##cp_scn"))
        {
            try
            {
                if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
                {
                    cPos = Vector3.Zero;
                    cFwd = Vector3.UnitZ;
                }
                string code = FullScenePresetDto.ExportToClipboardCode(
                    _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState);
                ImGui.SetClipboardText(code);
                _sceneToast = "Copied shareable Full-Scene code (LUMIA1:...) to clipboard!";
            }
            catch (Exception ex) { _sceneToast = $"Copy failed: {ex.Message}"; }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copies a compact LUMIA1:... code containing your entire studio setup to share on Discord.");

        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton("Paste Scene Code##ps_scn"))
        {
            try
            {
                string clip = ImGui.GetClipboardText() ?? string.Empty;
                if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
                {
                    cPos = Vector3.Zero;
                    cFwd = Vector3.UnitZ;
                }
                if (FullScenePresetDto.ImportFromClipboardCode(
                    clip, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState))
                {
                    _lastLoadedSceneName = string.Empty;
                    _sceneToast = "Imported Full-Scene preset from clipboard!";
                }
                else
                {
                    _sceneToast = "Clipboard does not contain a valid LUMIA1:... code.";
                }
            }
            catch (Exception ex) { _sceneToast = $"Paste failed: {ex.Message}"; }
        }

        if (!string.IsNullOrEmpty(_lastLoadedSceneName))
        {
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton($"Update '{_lastLoadedSceneName}'##upd_scn"))
                SaveFullScenePreset(_lastLoadedSceneName);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Overwrite '{_lastLoadedSceneName}.json' with your current studio setup.");
        }

        ImGui.Spacing();

        // Filter / Search Bar + Refresh
        float searchW = MathF.Max(140f, availW - 185f);
        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##fullSceneSearch", "Filter saved scenes...", ref _sceneSearch, 48);
        if (!string.IsNullOrEmpty(_sceneSearch))
        {
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("X##clr_scn_search"))
                _sceneSearch = string.Empty;
        }
        ImGui.SameLine(0, 8);
        ImGui.TextDisabled($"({_sceneFiles.Length})");
        ImGui.SameLine(0, 6);
        if (ImGui.SmallButton("Refresh##scn")) RefreshScenePresetList();

        if (ImGui.BeginChild("FullSceneListChild", new Vector2(0, MathF.Max(130f, ImGui.GetContentRegionAvail().Y - 36f)), true))
        {
            if (_sceneFiles.Length == 0)
            {
                ImGui.TextDisabled("No full scenes saved yet. Set up your studio and click Save Scene!");
            }
            else
            {
                string filter = _sceneSearch.Trim();
                int shown = 0;
                foreach (string file in _sceneFiles)
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (!string.IsNullOrEmpty(filter) && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    shown++;
                    bool isCurrent = !string.IsNullOrEmpty(_lastLoadedSceneName)
                                  && string.Equals(name, _lastLoadedSceneName, StringComparison.OrdinalIgnoreCase);

                    if (isCurrent)
                        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.32f, 0.94f, 0.62f, 1f));

                    string display = isCurrent ? $"* {name}" : name;
                    if (ImGui.Selectable($"{display}##scn_{name}", isCurrent, ImGuiSelectableFlags.AllowDoubleClick))
                    {
                        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                            LoadFullScenePreset(file);
                    }

                    if (isCurrent)
                        ImGui.PopStyleColor();

                    if (ImGui.BeginPopupContextItem($"scn_ctx_{name}"))
                    {
                        if (ImGui.MenuItem("Load Full Scene"))
                            LoadFullScenePreset(file);

                        if (ImGui.MenuItem("Overwrite with Current Setup"))
                            SaveFullScenePreset(name);

                        if (ImGui.MenuItem("Copy Share Code (LUMIA1)"))
                        {
                            try
                            {
                                if (SafeShellHelper.TryReadBoundedText(file, SafeShellHelper.MaxPresetJsonBytes, out string json))
                                {
                                    byte[] raw = System.Text.Encoding.UTF8.GetBytes(json);
                                    using var ms = new MemoryStream();
                                    using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                                        gz.Write(raw, 0, raw.Length);
                                    ImGui.SetClipboardText("LUMIA1:" + Convert.ToBase64String(ms.ToArray()));
                                    _sceneToast = $"Copied LUMIA1 share code for '{name}'!";
                                }
                            }
                            catch (Exception ex) { _sceneToast = $"Copy code failed: {ex.Message}"; }
                        }

                        ImGui.Separator();
                        if (ImGui.MenuItem("Delete Scene"))
                        {
                            try
                            {
                                File.Delete(file);
                                if (isCurrent) _lastLoadedSceneName = string.Empty;
                                RefreshScenePresetList();
                                _sceneToast = $"Deleted scene: {name}";
                            }
                            catch (Exception ex) { _sceneToast = ex.Message; }
                        }
                        ImGui.EndPopup();
                    }
                }

                if (shown == 0)
                    ImGui.TextDisabled($"No saved scenes match '{filter}'.");
            }
        }
        ImGui.EndChild();
        ImGui.TextDisabled("Double-click to load, or right-click to Load / Overwrite / Copy Share Code / Delete.");

        if (!string.IsNullOrEmpty(_sceneToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_sceneToast);
            ImGui.PopStyleColor();
        }
    }

    private static void DrawWrappedBullet(string text)
    {
        ImGui.Bullet();
        ImGui.TextWrapped(text);
    }

    private static void DrawHubUserGuide()
    {
        Vector4 hdrCyan   = new(0.38f, 0.86f, 1.00f, 1f);
        Vector4 hdrAmber  = new(1.00f, 0.80f, 0.30f, 1f);
        Vector4 hdrMint   = new(0.32f, 0.94f, 0.62f, 1f);
        Vector4 hdrViolet = StudioTheme.AccentStage;

        if (ImGui.BeginChild("HubUserGuideChild", Vector2.Zero, true))
        {
            if (StudioTheme.GlassCollapsingHeader("1. Getting Started, Privacy & Chat Commands", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGui.Indent(6f);
                DrawWrappedBullet("Privacy First: Lumia Studio runs 100% locally on your PC with zero tracking or background downloads. Every automated helper is optional, so you can always set up shaders, folders, or toggles manually.");
                DrawWrappedBullet("/lumia opens this Studio Hub (or returns to your last workspace). Use /lumia welcome anytime to re-open the First-Timer Welcome Guide.");
                DrawWrappedBullet("/llight jumps straight to Lighting & GI. /lcolor (or /lgrade) jumps straight to Camera, Optical DoF & Color Studio.");
                DrawWrappedBullet("One-Time Setup: Open Settings (Gear icon) -> Guided Shader Setup -> Install Core Shaders & Master Preset -> Reload ReShade, then select LumiaStudio_Master.ini in ReShade.");
                DrawWrappedBullet("Status Bar & Quick Toolbar: Hover the compact 'Shaders 8/8' pill in the status bar to inspect each effect (click when amber to 1-click enable). Use the Eye icon next to Pop-Out in any workspace to press-and-hold a clean preview of original FFXIV, and use Undo/Redo freely across Lighting, Color, and Stage & Framing.");
                ImGui.Unindent(6f);
                ImGui.Spacing();
            }

            if (StudioTheme.GlassCollapsingHeader("2. Lighting, Global Illumination & GodRays", hdrAmber, ImGuiTreeNodeFlags.None))
            {
                ImGui.Indent(6f);
                DrawWrappedBullet("20 Studio Lights: Place Softboxes, Spotlights (with Gobos), Point, Sun, Neon Tubes, Rings, Curved Splines, Plane Lights, and real .IES photometric lights around your character with up to 8 soft shadow slots.");
                DrawWrappedBullet("Camera-Relative Spawning: Keep Spawn Anchor on 'Camera Focus (Brio/Ktisis)' so new lights always face your current camera angle (works with Ktisis Camera #2).");
                DrawWrappedBullet("Moved your camera to another side? Click the crosshair 'Align to Camera' button to swing your entire lighting rig to match the new angle.");
                DrawWrappedBullet("3D Gizmo & Shortcuts: Use Move/Rotate/Scale gizmos directly in GPose, Shift+Click badges to group-select lights, Alt+Drag to duplicate instantly, and press the Eye icon (Photo Mode) to hide gizmos before taking a shot. Note: Alt+Drag may conflict with other plugins that also use the Alt key for live interactive controls; when that happens, use the Duplicate icon button in the Light Lister instead.");
                DrawWrappedBullet("Darkroom, SSGI & GodRays: Enable Studio Darkroom to dim ambient game lighting for dramatic portraits. Live-FOV SSGI adds natural bounce light without ghosting, and GodRays offers Compass Direction, 2D Screen Drag, 3D World Gizmo, or Link to Studio Light.");
                ImGui.Unindent(6f);
                ImGui.Spacing();
            }

            if (StudioTheme.GlassCollapsingHeader("3. Camera ISP, Optical DoF & Color Studio", hdrMint, ImGuiTreeNodeFlags.None))
            {
                ImGui.Indent(6f);
                DrawWrappedBullet("48 Built-In Looks: Picking a Camera ISP profile (Hasselblad, Leica, Sony, Fujifilm, Canon, Nikon, Kodak) updates color science only while keeping your lens blur untouched. Picking a Starter Look in Presets loads a complete curated mood.");
                DrawWrappedBullet("Stacked Optical DoF & 3D Eye-AF: Capture silky, halo-free multi-frame bokeh in GPose with automatic 3D face/eye tracking (works across all races, emotes, and Ktisis/Brio poses) plus Portrait Auto-Blur for crisp hair edges.");
                DrawWrappedBullet("HDR Bloom, Spectral CA & Subject Masking: Add soft 6-level HDR Bloom, realistic prism Chromatic Aberration, or isolate edits to your character or background only (including 1-click B&W Background).");
                DrawWrappedBullet("Fast Grading Controls: Right-click any Tone slider, Color Wheel, Vibrance/Sat, or Selective HSL band to reset cleanly to neutral (with full 40-step Undo/Redo). Left-click Split Wipe to cycle Off -> Vertical -> Horizontal -> Diagonal; right-click to turn Off.");
                ImGui.Unindent(6f);
                ImGui.Spacing();
            }

            if (StudioTheme.GlassCollapsingHeader("4. Stage & Framing (Backdrops, Particles, Viewfinder, Stickers & Vertical)", hdrViolet, ImGuiTreeNodeFlags.None))
            {
                ImGui.Indent(6f);
                DrawWrappedBullet("Stage Depth Backdrops: Choose from 10 bundled 1080p studio backdrops, Solid Studio Cyclorama colors, or drop your own PNG/JPG (up to 8K) into StageBackdrops for instant hot-swapping. Click 'Auto-Snap Behind Subject' to place the backdrop cleanly behind your character.");
                DrawWrappedBullet("Camera Roll Follow: Keep 'Auto-Rotate Backdrop with Camera Roll' checked so your backdrop rotates smoothly with Dutch angles and 90 deg vertical GPose shots without leaving empty edges.");
                DrawWrappedBullet("3D Particles: Add depth-occluded sakura petals, feathers, maple leaves, snowflakes, butterflies, hearts, or custom transparent PNGs. Enable 'Auto-Sync Bokeh with Optics DoF' for realistic foreground/background blur, and use 'Freeze Motion' + Frame Scrubbing to nail the exact GPose shot.");
                DrawWrappedBullet("Camera Viewfinder & Auto-ISO: Preview Mirrorless, Rangefinder, Cinema, Retro 35mm, iPhone, or Android Pro viewfinders with live focal length, aperture, shutter speed, and Auto-ISO, plus optional automatic stamping onto saved screenshots.");
                DrawWrappedBullet("Stickers & Multi-Layer PNGs: Stack multiple transparent PNG layers independently from Viewfinder, choose from 16 bundled presets (camera AF boxes, Polaroid & Art Deco frames, magazine headers, sparkles, sakura, badges, and watermarks) or add your own PNGs, reorder layers above or below the viewfinder, adjust position/scale/rotation/opacity, and burn them losslessly into saved screenshots.");
                DrawWrappedBullet("Vertical Previewer & Auto-Crop: Preview 90 deg upright portrait shots comfortably without tilting your head, and optionally auto-rotate & crop screenshots (9:16, 4:5, 1:1, etc.) into a safe Cropped subfolder.");
                ImGui.Unindent(6f);
                ImGui.Spacing();
            }

            if (StudioTheme.GlassCollapsingHeader("5. Presets, Performance & Troubleshooting", hdrCyan, ImGuiTreeNodeFlags.None))
            {
                ImGui.Indent(6f);
                DrawWrappedBullet("Zero Overhead When Off: Leave GPose-Only guards checked so heavy portrait effects stay at 0% GPU cost during normal gameplay and wake up automatically when you enter /gpose.");
                DrawWrappedBullet("Full-Scene Presets & Discord Sharing: Save Lights, GI, GodRays, Stage, Particles, DoF, and Color into one JSON preset, or click 'Copy Scene Code' to share a compact LUMIA1:... code on Discord.");
                DrawWrappedBullet("Native Pre-UI & Depth Buffer: Enable 'Native Pre-UI' in Settings so effects render cleanly behind game menus and HUD (no FFKeepUI/REST needed). If depth effects look flat, check your Depth selection in ReShade Add-ons -> Depth.");
                DrawWrappedBullet("Mix & Match Friendly: Combine Lumia Studio freely with third-party shaders. Recommended order (top to bottom): SSGI -> StudioLight -> GodRays -> StageDepth -> Particles -> OpticsDOF -> Bloom -> ColorStudio -> AA/Sharpen -> VerticalPreview.");
                DrawWrappedBullet("Need Help? Open Settings -> Bridge Diagnostics and click 'Copy Support Report' for a clean, privacy-safe summary ready to paste into Discord or GitHub.");
                ImGui.Unindent(6f);
                ImGui.Spacing();
            }
        }
        ImGui.EndChild();
    }

    private static void DrawHubPatchNotes()
    {
        Vector4 verCol = new(1.00f, 0.80f, 0.30f, 1f);
        Vector4 subCol = new(0.72f, 0.78f, 0.96f, 1f);

        if (ImGui.BeginChild("HubPatchNotesChild", Vector2.Zero, true))
        {
            ImGui.TextColored(verCol, "v1.1.1 - Optical Stack Particle Bokeh, Viewfinder Polish & Auto-Crop Safety");
            ImGui.Spacing();

            DrawWrappedBullet("Particles + Optical Stack Bokeh: Snowflakes, sakura petals, and custom particles now blur smoothly along with your background and foreground during Optical Stack captures, while particles near your character stay crisp and sharp. Particle motion also pauses automatically while stacking so you get silky bokeh with zero motion streaks.");
            DrawWrappedBullet("Cleaner, Easier-to-Read Camera Viewfinders: The iPhone Viewfinder now displays your real aspect ratio (16:9, 9:16, 4:5, 1:1, etc.) instead of a fixed 4:3 label, with larger, cleaner text and zoom pills. Android Pro, Cinema (with live resolution & Auto-ISO readout), Mirrorless, Rangefinder, and Retro 35mm also received readability and portrait-layout polish.");
            DrawWrappedBullet("Safer Manual Photo Rotation with Auto-Crop: Rotating a screenshot manually in Windows Photos or File Explorer while Vertical Mode is active will no longer trigger a second rotation or overwrite your finished Cropped / Viewfinder photo sideways.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.1.0 - Stage & Framing, Multi-Layer Stickers & Studio Polish");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "Lighting, GI & Atmosphere");
            DrawWrappedBullet("20 World-Space Studio Lights & Visible 3D Neon: Softbox, Spotlight (with Gobos), Point, Sun, Tube, Ring, Curved Spline, Plane Light, and real .IES import, with natural skin, hair, fabric, and metallic highlights plus 8 soft shadow slots.");
            DrawWrappedBullet("Live-FOV SSGI & Volumetric GodRays: Camera-synced natural bounce light with anti-ghosting and 4 intuitive GodRays placement modes, with 0% GPU cost when inactive.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Camera Science, Optical DoF & HDR Color");
            DrawWrappedBullet("GPose Stacked Optical DoF & Portrait Auto-Blur: Silky multi-frame physical bokeh with zero hair halos, luminous night bokeh, 3D Head-Bone Eye-AF, and automatic restacking when hotsampling to 4K/8K.");
            DrawWrappedBullet("True HDR Color Studio & 48 Starter Looks: 15 curated Dreamy, Natural & Gothic looks plus 33 iconic Camera ISP profiles, paired with 6-level HDR Bloom, Spectral Chromatic Aberration, Subject/Background Depth Masking (including 1-click B&W Background), Color Wheels, Selective HSL, and smooth Spline Curves.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Stage & Framing Workspace");
            DrawWrappedBullet("Stage Depth Backdrops: 10 bundled 1080p studio backdrops, Solid Studio Cyclorama colors, and instant custom image hot-swapping (up to 8K) with smooth Auto-Rotate following camera roll and resolution-consistent soft blur.");
            DrawWrappedBullet("3D Depth-Occluded Particles: Sakura petals, feathers, maple leaves, snowflakes, butterflies, heart bokeh, and custom transparent PNG sprites that pass naturally behind your character with Optical DoF bokeh sync and GPose Time Freeze.");
            DrawWrappedBullet("Standalone Stickers & Layers: Stack multiple transparent PNG stickers with 16 bundled presets (camera AF boxes, Polaroid & Art Deco frames, magazine headers, sparkles, sakura, badges, and watermarks), full position/scale/rotation/opacity controls, layer ordering above or below the viewfinder, and lossless screenshot burn-in.");
            DrawWrappedBullet("Camera Viewfinder & Live 90 deg Vertical Previewer: 6 authentic camera HUD styles with dynamic Auto-ISO and optional screenshot stamping, plus upright portrait previewing with lossless Auto-Rotate & Auto-Crop.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Studio Hub, Streamlined UI & Privacy");
            DrawWrappedBullet("Unified Workspace Layout: Consistent sticky headers, bottom-aligned icon tab bars, 40-step Undo/Redo, and an Eye icon (Hold to Preview Original FFXIV) across Lighting, Color, and Stage & Framing, paired with a compact 'Shaders 8/8' status pill.");
            DrawWrappedBullet("Clean Menus (Native Pre-UI) & Single Master Preset: Effects render cleanly underneath FFXIV menus and HUD automatically, with Guided Shader Setup, 1-click Smart Fast Reload, and one unified LumiaStudio_Master.ini preset for both GPose and Gameplay.");
            DrawWrappedBullet("3-Card Studio Hub, Welcome Guide & Safe Diagnostics: Quick-launch cards with one-click toggles (including Stickers under Stage & Framing), searchable Full-Scene Presets with Discord share codes (LUMIA1), a first-run Welcome Guide (/lumia welcome), and a privacy-safe 1-click Support Report in Settings.");
        }
        ImGui.EndChild();
    }

    // ========================================================================
    //  UNIFIED 5-CHANNEL BRIDGE STATUS BAR (UNIFORM STUDIO GREEN)
    // ========================================================================
    private void DrawUnifiedBridgeStatusBar()
    {
        if (_bridgeLoader == null || _shaderInstaller == null ||
            _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        bool bridgeFound = _lightStatus   != ShaderConnectionStatus.BridgeNotInstalled ||
                           _colorStatus   != ColorConnectionStatus.BridgeNotInstalled ||
                           _opticsStatus  != ColorConnectionStatus.BridgeNotInstalled ||
                           _ssgiStatus    != ShaderConnectionStatus.BridgeNotInstalled ||
                           _godRaysStatus != ShaderConnectionStatus.BridgeNotInstalled;

        if (!bridgeFound)
        {
            Vector4 warnCol = _bridgeLoader.State is BridgeHostState.Ready or BridgeHostState.UsingLegacyManualBridge
                ? new Vector4(1.00f, 0.78f, 0.22f, 1f)
                : new Vector4(1.00f, 0.38f, 0.38f, 1f);
            string diagLine = _bridgeLoader.State switch
            {
                BridgeHostState.NoReShade            => "● ReShade not detected — install ReShade 6.0+ (with full add-on support).",
                BridgeHostState.NoAddonSupport       => "● ReShade without Add-on Support (or < 6.0) — ReShade 6.0+ with add-on support required.",
                BridgeHostState.GShadeIncompatible   => "● GShade detected (add-on API disabled/incompatible) — ReShade 6.0+ recommended.",
                BridgeHostState.Ready                => "● Connecting to embedded ReShade Bridge...",
                BridgeHostState.UsingLegacyManualBridge => "● Connecting to legacy manual Bridge...",
                BridgeHostState.BundledBinaryMissing => "● Bundled Bridge missing next to DLL (copy LumiaStudioBridge.addon64 or reinstall).",
                _                                    => $"● Bridge not connected: {_bridgeLoader.DetailMessage}",
            };
            ImGui.PushStyleColor(ImGuiCol.Text, warnCol);
            ImGui.TextUnformatted(diagLine);
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(_bridgeLoader.DetailMessage))
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(_bridgeLoader.DetailMessage);
                ImGui.EndTooltip();
            }
            return;
        }

        bool effectsOff = _lightStatus   == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _colorStatus   == ColorConnectionStatus.ReShadeEffectsOff ||
                          _opticsStatus  == ColorConnectionStatus.ReShadeEffectsOff ||
                          _ssgiStatus    == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _godRaysStatus == ShaderConnectionStatus.ReshadeEffectsOff;
        if (effectsOff)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.65f, 0.20f, 1f), "● ReShade / GShade Global Effects: OFF");
            ImGui.SameLine();
            if (ImGui.SmallButton("Enable All"))
            {
                _lightEnableReqSeq++;
                _colorEnableReqSeq++;
                _opticsEnableReqSeq++;
                _ssgiEnableReqSeq++;
                _godRaysEnableReqSeq++;
            }
            return;
        }

        uint ver = GetActiveBridgeVersion();

        StudioTheme.DrawVersionPill($"v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}", StudioTheme.StatusGreen, "Embedded ReShade Bridge connected");
        if (_engineV2Ipc != null && _engineV2Ipc.IsBridgeAlive && _engineV2Ipc.SwapchainHeight > 1200u)
        {
            uint sh = _engineV2Ipc.SwapchainHeight;
            uint sw = _engineV2Ipc.SwapchainWidth;
            string resTag = sh >= 4000u ? "8K" : (sh >= 2800u ? "5K" : (sh >= 2000u ? "4K" : $"{sh}p"));
            ImGui.SameLine(0, 4);
            StudioTheme.DrawVersionPill(resTag, new Vector4(0.32f, 0.88f, 1.00f, 1f),
                $"Live Hotsample Resolution: {sw}x{sh}\n4K/8K resolution-independent DoF, SSGI & Color scaling active.");
        }
        if (_bridgeLoader.HasLegacyManualBridge)
        {
            ImGui.SameLine(0, 5);
            StudioTheme.DrawVersionPill("Manual", StudioTheme.StatusAmber, _bridgeLoader.DetailMessage);
        }
        ImGui.SameLine(0, 6); ImGui.TextDisabled("|"); ImGui.SameLine(0, 6);

        // Compact single-pill shader summary (all 8 core shaders; full breakdown on hover, 1-click enables disabled shaders)
        int ssgiSt  = _ssgiStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_ssgiStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int lightSt = _lightStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_lightStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        bool godRaysOldShader = _godRaysStatus is ShaderConnectionStatus.ShaderEnabled or ShaderConnectionStatus.ShaderDisabled
                             && !_godRaysIpc.HasUniforms;
        int raysSt  = godRaysOldShader ? 1 : (_godRaysStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_godRaysStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0));
        int dofSt   = _opticsStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_opticsStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0);
        int colorSt = _colorStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_colorStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0);
        int vertSt  = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_vertPrevStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int stageSt = _stageDepthStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_stageDepthStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);
        int fxSt    = _particlesStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_particlesStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0);

        int readyCount = (ssgiSt == 2 ? 1 : 0) + (lightSt == 2 ? 1 : 0) + (raysSt == 2 ? 1 : 0)
                       + (dofSt == 2 ? 1 : 0) + (colorSt == 2 ? 1 : 0) + (vertSt == 2 ? 1 : 0)
                       + (stageSt == 2 ? 1 : 0) + (fxSt == 2 ? 1 : 0);
        bool anyMissingShader = ssgiSt == 0 || lightSt == 0 || raysSt == 0 || dofSt == 0 || colorSt == 0 || vertSt == 0 || stageSt == 0 || fxSt == 0 || godRaysOldShader;
        int summaryLevel = readyCount == 8 ? 2 : (anyMissingShader && !godRaysOldShader ? 0 : 1);

        static string FmtSh(int st) => st == 2 ? "Ready" : (st == 1 ? "Disabled" : "Not Installed");
        string summaryTip =
            $"Lumia Core Shaders ({readyCount}/8 Ready):\n" +
            $"  Studio Light: {FmtSh(lightSt)}\n" +
            $"  Color Studio: {FmtSh(colorSt)}\n" +
            $"  Optics DoF: {FmtSh(dofSt)}\n" +
            $"  SSGI: {FmtSh(ssgiSt)}\n" +
            $"  God Rays: {(godRaysOldShader ? "Outdated (Update in Settings)" : FmtSh(raysSt))}\n" +
            $"  Vertical Preview: {FmtSh(vertSt)}\n" +
            $"  Stage Depth: {FmtSh(stageSt)}\n" +
            $"  3D Particles: {FmtSh(fxSt)}" +
            (summaryLevel == 1 && !godRaysOldShader ? "\n\nClick to enable all disabled shaders." : string.Empty);

        string summaryLabel = godRaysOldShader ? "Shaders: Update" : $"Shaders {readyCount}/8";
        StudioTheme.DrawStatusPill(summaryLabel, summaryLevel, summaryTip, () =>
        {
            if (ssgiSt == 1)  _ssgiEnableReqSeq++;
            if (lightSt == 1) _lightEnableReqSeq++;
            if (raysSt == 1 && !godRaysOldShader) _godRaysEnableReqSeq++;
            if (dofSt == 1)   _opticsEnableReqSeq++;
            if (colorSt == 1) _colorEnableReqSeq++;
            if (vertSt == 1)  _vertPrevEnableReqSeq++;
            if (stageSt == 1) _stageDepthEnableReqSeq++;
            if (fxSt == 1)    _particlesEnableReqSeq++;
        });

        if (anyMissingShader && _shaderInstaller.HasBundledShaders && _workspaceMode != 3)
        {
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton(godRaysOldShader ? "Update Shaders" : "Install Shaders"))
                _workspaceMode = 3;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open Settings -> Guided Shader Setup to install/update the core .fx shaders.");
        }

        // Compact 1-Click ReShade / GShade Reload pill button (Bridge v1.0.0+ full, v1.3.2+ Smart Fast Reload)
        long nowBarMs = Environment.TickCount64;
        bool barReloadSupported = ver >= 10000u;
        bool barFastReload = ver >= 10000u;
        bool barReloadEnabled = barReloadSupported && nowBarMs >= _reshadeReloadCooldownUntilMs;
        string barReloadTip = _reshadeReloadPending
            ? "Reloading ReShade / GShade effects..."
            : !barReloadSupported
                ? $"Reload ReShade requires Bridge v1.0.0+ (currently v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}).\nRestart FFXIV once to load the updated embedded Bridge."
                : !barReloadEnabled
                    ? "Cooldown active — please wait a moment before reloading again."
                    : barFastReload
                        ? "Click: Smart Fast Reload (Lumia shaders only — preserves cache for all other shaders)\nShift+Click: Full Reload all ReShade / GShade shaders"
                        : "Reload ReShade / GShade effects (Full Reload).\nTip: Restart FFXIV once to activate Bridge v1.3.2 Smart Fast Reload (< 2s).";

        ImGui.SameLine(0, 6);
        if (StudioTheme.DrawReloadPillButton("##reshade_reload_bar", barReloadEnabled, _reshadeReloadPending, barReloadTip))
            TriggerReshadeReload(ImGui.GetIO().KeyShift);

        if (nowBarMs < _reshadeReloadNoticeUntilMs && !string.IsNullOrEmpty(_reshadeReloadNotice))
        {
            ImGui.SameLine(0, 5);
            StudioTheme.DrawVersionPill("Reloaded", StudioTheme.StatusGreen, _reshadeReloadNotice);
        }
    }

    private void DrawVerticalPreviewToolbarButton(Vector2 toolSize)
    {
        if (_bridgeLoader == null)
            return;

        bool gpuReady = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled && (_vertPrevIpc?.HasUniforms ?? false);
        string modeNote = gpuReady
            ? "Live 90° GPU Preview (Auto-Hidden in Screenshots)"
            : $"ImGui Fallback (Auto-Hide Key: {_verticalPreviewer.FormatActiveHotkey(_config)})";
        string vpTip = _config.VerticalPreviewEnabled
            ? $"Vertical Previewer: ON\n{modeNote}\nLeft-Click: Turn OFF\nRight-Click: Rotation, Aspect Ratio & Guides"
            : $"Vertical Previewer: OFF\n{modeNote}\nLeft-Click: Turn ON (9:16 Upright Preview)\nRight-Click: Rotation, Aspect Ratio & Guides";

        if (StudioIconButtons.DrawToolVerticalPreviewButton("##tb_vert_preview", _config.VerticalPreviewEnabled, toolSize, vpTip, out bool vpRightClick))
        {
            _config.VerticalPreviewEnabled = !_config.VerticalPreviewEnabled;
            if (_config.VerticalPreviewEnabled && _vertPrevStatus == ShaderConnectionStatus.ShaderDisabled)
                _vertPrevEnableReqSeq++;
            SaveConfig();
        }
        if (vpRightClick)
            ImGui.OpenPopup("##VerticalPreviewerPopup");

        if (ImGui.BeginPopup("##VerticalPreviewerPopup"))
        {
            ImGui.TextColored(new Vector4(0.38f, 0.88f, 1.00f, 1f), "Vertical Previewer & Composition");
            ImGui.Separator();
            ImGui.Spacing();
            _verticalPreviewer.DrawControls(
                _config,
                SaveConfig,
                _bridgeLoader.ReShadeBasePath,
                _cam,
                _vertPrevStatus,
                GetActiveBridgeVersion(),
                () => _vertPrevEnableReqSeq++,
                () => { _workspaceMode = 3; ImGui.CloseCurrentPopup(); },
                compact: true);
            ImGui.EndPopup();
        }
    }

    private void DrawViewfinderToolbarButton(Vector2 toolSize)
    {
        if (_bridgeLoader == null)
            return;

        int styleIdx = Math.Clamp(_config.ViewfinderStyle, 0, ViewfinderRenderer.StyleNames.Length - 1);
        string styleLabel = ViewfinderRenderer.StyleNames[styleIdx];
        string stampNote = _config.ViewfinderStampToScreenshot
            ? (_cameraViewfinder.IsStamperWatching ? "Screenshot Burn-In: ARMED" : "Screenshot Burn-In: ON")
            : "Screenshot Burn-In: OFF (Live Preview Only)";
        string vfTip = _config.ViewfinderEnabled
            ? $"Camera Viewfinder: ON ({styleLabel})\n{stampNote}\nLeft-Click: Turn OFF\nRight-Click: Camera Style, Elements & Screenshot Burn-In"
            : $"Camera Viewfinder: OFF ({styleLabel})\n{stampNote}\nLeft-Click: Turn ON\nRight-Click: Camera Style, Elements & Screenshot Burn-In";

        if (StudioIconButtons.DrawToolViewfinderButton("##tb_viewfinder", _config.ViewfinderEnabled, toolSize, vfTip, out bool vfRightClick))
        {
            _config.ViewfinderEnabled = !_config.ViewfinderEnabled;
            SaveConfig();
        }
        if (vfRightClick)
            ImGui.OpenPopup("##CameraViewfinderPopup");

        if (ImGui.BeginPopup("##CameraViewfinderPopup"))
        {
            ImGui.TextColored(new Vector4(0.38f, 0.88f, 1.00f, 1f), "Camera Viewfinder & Screenshot Burn-In");
            ImGui.Separator();
            ImGui.Spacing();
            _cameraViewfinder.DrawControls(
                _config,
                SaveConfig,
                _clientState.IsGPosing,
                _bridgeLoader.ReShadeBasePath,
                compactPopup: true);
            ImGui.EndPopup();
        }
    }

    private uint GetActiveBridgeVersion() =>
        Math.Max(
            Math.Max(Math.Max(_lightIpc?.BridgeVersion ?? 0u, _colorIpc?.BridgeVersion ?? 0u),
                     Math.Max(_opticsIpc?.BridgeVersion ?? 0u, _ssgiIpc?.BridgeVersion ?? 0u)),
            Math.Max(_engineV2Ipc?.BridgeVersion ?? 0u,
                     Math.Max(_godRaysIpc?.BridgeVersion ?? 0u, _vertPrevIpc?.BridgeVersion ?? 0u)));

    private string TriggerReshadeReload(bool forceFull = false)
    {
        uint ver = GetActiveBridgeVersion();
        if (ver < 10000u)
            return "Reload ReShade requires Bridge v1.0.0+. Restart FFXIV once to load the updated embedded Bridge.";

        long nowMs = Environment.TickCount64;
        if (_reshadeReloadPending)
            return "ReShade reload already in progress...";
        if (nowMs < _reshadeReloadCooldownUntilMs)
        {
            double rem = (_reshadeReloadCooldownUntilMs - nowMs) / 1000.0;
            return $"Please wait {rem:0.0}s before reloading ReShade again.";
        }

        _reshadeReloadBaseline = _godRaysIpc?.ReloadCompletedCount ?? 0u;
        _reshadeReloadPending = true;
        _reshadeReloadCooldownUntilMs = nowMs + 2000;
        _reshadeReloadDeadlineMs = nowMs + (forceFull ? 8000 : 5000);

        _reshadeReloadSeqCounter = (_reshadeReloadSeqCounter % 65535u) + 1u;
        uint targetMask = 0xFFu;
        if (!forceFull && _shaderInstaller != null && _shaderInstaller.LastModifiedCoreMask != 0u)
        {
            targetMask = _shaderInstaller.LastModifiedCoreMask & 0xFFu;
            _shaderInstaller.ClearLastModifiedCoreMask();
        }

        _reshadeReloadReqSeq = _reshadeReloadSeqCounter
                             | ((targetMask & 0xFFu) << 16)
                             | (forceFull ? 0x01000000u : 0u);

        return (forceFull || ver < 10000u)
            ? "Full-reloading all ReShade / GShade shaders..."
            : "Fast-reloading Lumia core shaders...";
    }

    private void DrawCompareToolbarButton(string id, Vector2 toolSize)
    {
        if (StudioIconButtons.DrawToolHoldOriginalButton(
            id,
            _holdCompareOriginal,
            toolSize,
            "Hold to Preview Original FFXIV\nPress and hold left mouse button to temporarily bypass all active Lumia shaders."))
        {
            _holdCompareOriginal = true;
        }
    }

    private void SaveFullScenePreset(string rawName)
    {
        try
        {
            string safe = SafeShellHelper.SanitizePresetName(rawName, "Lumia_Scene");
            if (!SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{safe}.json", out string path))
            {
                _sceneToast = "Invalid scene preset name.";
                return;
            }
            if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                cPos = Vector3.Zero;
                cFwd = Vector3.UnitZ;
            }
            FullScenePresetDto.SaveToFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState);
            _lastLoadedSceneName = safe;
            RefreshScenePresetList();
            _sceneToast = $"Saved full scene: {safe}.json";
        }
        catch (Exception ex) { _sceneToast = $"Save error: {ex.Message}"; }
    }

    private void LoadFullScenePreset(string path)
    {
        if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
        {
            cPos = Vector3.Zero;
            cFwd = Vector3.UnitZ;
        }
        if (FullScenePresetDto.LoadFromFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState))
        {
            _lastLoadedSceneName = Path.GetFileNameWithoutExtension(path);
            _sceneToast = $"Loaded full scene: {_lastLoadedSceneName}";
        }
        else
            _sceneToast = "Failed to load full scene preset.";
    }

    private string BuildSupportReport(string shaderTargetDir)
    {
        uint bridgeVer = Math.Max(
            Math.Max(Math.Max(_lightIpc?.BridgeVersion ?? 0, _colorIpc?.BridgeVersion ?? 0), _opticsIpc?.BridgeVersion ?? 0),
            Math.Max(Math.Max(_ssgiIpc?.BridgeVersion ?? 0, _godRaysIpc?.BridgeVersion ?? 0),
                Math.Max(_vertPrevIpc?.BridgeVersion ?? 0, Math.Max(_stageDepthIpc?.BridgeVersion ?? 0, _particlesIpc?.BridgeVersion ?? 0))));
        string pluginVer = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        string bridgeVerFmt = bridgeVer > 0 ? EmbeddedBridgeLoader.FormatVersion(bridgeVer) : "Not Detected";

        int syncedShaders = _shaderInstaller?.Statuses.Count(s => s.State == ShaderInstallState.UpToDate) ?? 0;
        int totalShaders = _shaderInstaller?.Statuses.Count ?? ShaderInstaller.CoreShaderFiles.Length;

        var channels = new List<SupportChannelReport>
        {
            new("Ch1 StudioLight", _lightStatus.ToString(), _lightIpc?.IsReady ?? false, _lightIpc?.ErrorCount ?? 0, _lightIpc?.LastError),
            new("Ch2 ColorStudio", _colorStatus.ToString(), _colorIpc?.IsReady ?? false, _colorIpc?.ErrorCount ?? 0, _colorIpc?.LastError),
            new("Ch3 OpticsDOF",   _opticsStatus.ToString(), _opticsIpc?.IsReady ?? false, _opticsIpc?.ErrorCount ?? 0, _opticsIpc?.LastError),
            new("Ch4 SSGI",        _ssgiStatus.ToString(), _ssgiIpc?.IsReady ?? false, _ssgiIpc?.ErrorCount ?? 0, _ssgiIpc?.LastError),
            new("Ch5 GodRays",     _godRaysStatus.ToString(), _godRaysIpc?.IsReady ?? false, _godRaysIpc?.ErrorCount ?? 0, _godRaysIpc?.LastError),
            new("Ch6 VertPreview", _vertPrevStatus.ToString(), _vertPrevIpc?.IsReady ?? false, _vertPrevIpc?.ErrorCount ?? 0, _vertPrevIpc?.LastError),
            new("Ch7 StageDepth",  _stageDepthStatus.ToString(), _stageDepthIpc?.IsReady ?? false, _stageDepthIpc?.ErrorCount ?? 0, _stageDepthIpc?.LastError),
            new("Ch9 Particles",   _particlesStatus.ToString(), _particlesIpc?.IsReady ?? false, _particlesIpc?.ErrorCount ?? 0, _particlesIpc?.LastError),
        };

        var input = new SupportReportInput(
            PluginVersion: pluginVer,
            BridgeVersionFormatted: bridgeVerFmt,
            BridgeLoaderState: _bridgeLoader?.State.ToString() ?? "Unknown",
            BridgeLoaderDetail: _bridgeLoader?.DetailMessage ?? string.Empty,
            ReShadeBasePath: _bridgeLoader?.ReShadeBasePath,
            ShaderTargetDir: string.IsNullOrWhiteSpace(shaderTargetDir) ? _shaderInstaller?.DetectedTargetDir : shaderTargetDir,
            ShadersInstalled: syncedShaders,
            ShadersTotal: totalShaders,
            AnyMissingOrOutdated: _shaderInstaller?.AnyMissingOrOutdated ?? false,
            HasDuplicateOrMisplaced: _shaderInstaller?.HasDuplicateOrMisplaced ?? false,
            InGpose: _clientState.IsGPosing,
            HasCamera: _cam.HasCamera,
            CameraBasisSource: _cam.BasisSource,
            CameraFovDeg: _cam.FovDeg,
            CameraRollDeg: MathF.Abs(_cam.RollDeg) < 0.05f ? 0f : _cam.RollDeg,
            EngineV2Alive: _engineV2Ipc?.IsBridgeAlive ?? false,
            SwapchainWidth: _engineV2Ipc?.SwapchainWidth ?? 0,
            SwapchainHeight: _engineV2Ipc?.SwapchainHeight ?? 0,
            SwapchainFormat: _engineV2Ipc != null ? EngineV2BridgeIpc.FormatDxgiName(_engineV2Ipc.SwapchainFormat) : "Unknown",
            PreUiState: _engineV2Ipc != null ? EngineV2BridgeIpc.FormatFeatureState(_engineV2Ipc.PreUiState) : "N/A",
            GBufferState: _engineV2Ipc != null ? EngineV2BridgeIpc.FormatFeatureState(_engineV2Ipc.GBufferState) : "N/A",
            PreTonemapState: _engineV2Ipc != null ? EngineV2BridgeIpc.FormatFeatureState(_engineV2Ipc.PreTonemapState) : "N/A",
            Channels: channels);

        return SupportReportBuilder.Build(input);
    }

    private void RefreshScenePresetList()
    {
        try
        {
            _sceneFiles = Directory.Exists(_scenePresetDir)
                ? Directory.GetFiles(_scenePresetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
                : [];
        }
        catch { _sceneFiles = []; }
    }
}
