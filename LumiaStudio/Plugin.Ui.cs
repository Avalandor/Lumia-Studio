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

        StudioTheme.ApplyConfig(_config);

        _holdCompareOriginal = false;
        if (_windowOpen)
        {
            using var theme = StudioTheme.Push(_workspaceMode, _config.WindowBgAlpha);

            ImGui.SetNextWindowSizeConstraints(new Vector2(460, 420), new Vector2(1400, 1400));
            ImGui.SetNextWindowSize(new Vector2(580, 790), ImGuiCond.FirstUseEver);
            var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            bool open = ImGui.Begin(MainWindowTitle, ref _windowOpen, winFlags);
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
                    bool hasShaderUpdate = HasPendingShaderUpdate();
                    bool composerEnabled = _config.CompanionMode;
                    if (!composerEnabled && _workspaceMode == 5)
                        _workspaceMode = 0;
                    bool composerLive = composerEnabled && (_composerIpc?.IsConnected ?? false);
                    _workspaceMode = StudioIconButtons.DrawWorkspaceSwitcher(_workspaceMode, lightLive, colorLive, stageLive, HasUnreadPatchNotes(), hasShaderUpdate, composerLive, composerEnabled);
                    if (_workspaceMode != prevMode)
                    {
                        if (_workspaceMode == 5)
                            _composerView.OnEnteredWorkspace(_composerIpc);
                        if (_workspaceMode <= 2)
                        {
                            _config.LastWorkspaceMode = _workspaceMode;
                            if (_config.StartupWorkspace == 3) SaveConfig();
                        }
                    }
                    if (hasShaderUpdate && !_shaderUpdateBannerDismissed && _workspaceMode != 3)
                        DrawShaderUpdateBanner();
                    DrawMixMatchConflictBanner();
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
                                OpenWelcomePopup,
                                () => { _themeBuilder.OpenForNew(); _themeBuilderOpen = true; },
                                dto => { _themeBuilder.OpenForEdit(dto); _themeBuilderOpen = true; });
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
                        case 5:
                            _composerView.DrawWorkspace(
                                _composerIpc,
                                _lightIpc,
                                _config,
                                _colorState,
                                _bridgeLoader.ReShadeBasePath,
                                SaveConfig,
                                comp => { if (comp) SwitchToCompanionMode(); else SwitchToAllInOneMode(); },
                                mode => _workspaceMode = mode,
                                DrawUnifiedBridgeStatusBar);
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
        _presetProfileWindow.Draw(_config.WindowBgAlpha);

        if (_themeBuilderOpen)
        {
            try { _themeBuilder.Draw(ref _themeBuilderOpen, _config, SaveConfig); }
            catch (Exception ex) { LogDrawException(ex); }
        }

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
        ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.35f, 0.88f, 1.00f, 1f)), $"{moduleName} is currently popped out in its own window.");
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

        if (StudioTheme.BeginScrollChild("##StudioHubScroll", Vector2.Zero))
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
                StudioTheme.AccentLighting))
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
                StudioTheme.AccentColor))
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
                ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.35f, 0.88f, 1.00f, 1f)), "Multi-Window Pop-Out Active:");
                ImGui.SameLine(0, 8);
                if (ImGui.SmallButton("Dock All Pop-Out Windows##hub_dock_all"))
                {
                    _popoutLighting = false;
                    _popoutColor = false;
                    _popoutStage = false;
                }
            }

            ImGui.Spacing();
            DrawHubStudioModeSwitch(availW);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // Hub Sub-Tabs: Full Scene Presets | User Guide | Patch Notes
            _hubSubTab = StudioIconButtons.DrawHubSubTabs(_hubSubTab, HasUnreadPatchNotes());
            if (_hubSubTab == 2 && HasUnreadPatchNotes())
            {
                _config.LastSeenPatchNotesVersion = GetCurrentPluginVersion();
                SaveConfig();
            }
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
        ImGui.TextUnformatted("Full-Scene Presets (Complete Studio Setup):");

        float btnSz = MathF.Max(PresetGroupUi.IconBtnSize, ImGui.GetFrameHeight());
        const float gap = 4f;
        float grpW = Math.Clamp(availW * 0.24f, 96f, 128f);

        // Row 1: [Group ▼] [Folder+] [Enter preset name...] [Save] [Open Folder]
        PresetGroupUi.DrawGroupSelectorInline(
            "scene", _scenePresetDir, _sceneStore.Groups,
            ref _selectedSceneGroup, ref _newSceneGroup,
            _config, SaveConfig, RefreshScenePresetList, s => _sceneToast = s, grpW);

        ImGui.SameLine(0, gap);
        float nameW = MathF.Max(110f, availW - grpW - btnSz * 3f - gap * 4f);
        ImGui.SetNextItemWidth(nameW);
        bool enterSave = ImGui.InputTextWithHint("##fullSceneName", "Enter full scene preset name...", ref _newSceneName, 64, ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine(0, gap);
        bool canSave = !string.IsNullOrWhiteSpace(_newSceneName);
        if (PresetGroupUi.DrawSaveIconButton("##saveScnBtn", canSave, "Save Full-Scene Preset\nSaves your current studio setup into the selected group.")
            || (enterSave && canSave))
        {
            SaveFullScenePreset(_newSceneName, _selectedSceneGroup);
            _newSceneName = string.Empty;
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawOpenFolderIconButton("##openScnDir", "Open Scene Presets Folder in Windows Explorer"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_scenePresetDir, createIfMissing: true, out string err))
                _sceneToast = $"Could not open folder: {err}";
        }

        // Row 2: [Filter...] [X] (N) [Copy Code] [Paste Code] [Update Active?] [Refresh] — exact pixel-flush right edge with Row 1
        bool hasActiveScene = !string.IsNullOrEmpty(_lastLoadedSceneName);
        int rightBtns = hasActiveScene ? 4 : 3;
        float countTxtW = ImGui.CalcTextSize($"({_sceneStore.Entries.Count})").X;
        float clearTotalW = string.IsNullOrEmpty(_sceneSearch)
            ? 0f
            : (3f + ImGui.CalcTextSize("X").X + ImGui.GetStyle().FramePadding.X * 2f);
        float rightBtnsW = rightBtns * btnSz + (rightBtns - 1) * gap;
        float searchW = MathF.Max(100f, availW - clearTotalW - 6f - countTxtW - 6f - rightBtnsW);
        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##fullSceneSearch", "Filter saved scenes or groups...", ref _sceneSearch, 48);
        if (!string.IsNullOrEmpty(_sceneSearch))
        {
            ImGui.SameLine(0, 3);
            if (ImGui.SmallButton("X##clr_scn_search"))
                _sceneSearch = string.Empty;
        }

        ImGui.SameLine(0, 6);
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled($"({_sceneStore.Entries.Count})");

        ImGui.SameLine(0, 6);
        if (PresetGroupUi.DrawCopyCodeIconButton("##cp_scn", "Copy Scene Share Code (LUMIA1:...)\nCopies your entire studio setup to clipboard for Discord sharing."))
        {
            try
            {
                if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
                {
                    cPos = Vector3.Zero;
                    cFwd = Vector3.UnitZ;
                }
                string code = FullScenePresetDto.ExportToClipboardCode(
                    _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState,
                    _config.ViewfinderEnabled, CaptureViewfinderPreset(),
                    _config.StickersEnabled, CaptureStickersPreset());
                ImGui.SetClipboardText(code);
                _sceneToast = "Copied shareable Full-Scene code (LUMIA1:...) to clipboard!";
            }
            catch (Exception ex) { _sceneToast = $"Copy failed: {ex.Message}"; }
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawPasteCodeIconButton("##ps_scn", "Paste Scene Share Code (LUMIA1:...)\nImports a Full-Scene preset from your clipboard."))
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
                    clip, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState,
                    ApplyViewfinderPreset, ApplyStickersPreset))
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

        if (hasActiveScene)
        {
            ImGui.SameLine(0, gap);
            if (PresetGroupUi.DrawUpdateActiveIconButton("##upd_scn", $"Update '{_lastLoadedSceneName}'\nOverwrite '{_lastLoadedSceneName}.json' with your current studio setup."))
                SaveFullScenePresetByKey(_lastLoadedSceneName);
        }

        ImGui.SameLine(0, gap);
        if (PresetGroupUi.DrawRefreshIconButton("##ref_scn", "Refresh Saved Scenes & Groups"))
            RefreshScenePresetList();

        PresetGroupUi.DrawSelectionStatusBar("scene", _sceneSelection);

        if (ImGui.BeginChild("FullSceneListChild", new Vector2(0, MathF.Max(120f, ImGui.GetContentRegionAvail().Y - 42f)), true))
        {
            string filter = _sceneSearch.Trim();
            bool hasFilter = filter.Length > 0;
            bool Matches(UserPresetEntry e) => !hasFilter
                || e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || e.Group.Contains(filter, StringComparison.OrdinalIgnoreCase);

            var visibleKeys = new List<string>();
            if (_sceneStore.Groups.Count == 0)
            {
                foreach (var e in _sceneStore.Entries)
                    if (Matches(e)) visibleKeys.Add(e.RelativeKey);
            }
            else
            {
                foreach (string grp in _sceneStore.Groups)
                {
                    if (_collapsedSceneGroups.Contains(grp)) continue;
                    foreach (var e in _sceneStore.Entries)
                        if (string.Equals(e.Group, grp, StringComparison.OrdinalIgnoreCase) && Matches(e))
                            visibleKeys.Add(e.RelativeKey);
                }
                if (!_collapsedSceneGroups.Contains("__ungrouped__"))
                {
                    foreach (var e in _sceneStore.Entries)
                        if (string.IsNullOrEmpty(e.Group) && Matches(e))
                            visibleKeys.Add(e.RelativeKey);
                }
            }

            void DrawSceneRow(UserPresetEntry entry, bool indented)
            {
                bool isCurrent = !string.IsNullOrEmpty(_lastLoadedSceneName)
                              && string.Equals(entry.RelativeKey, _lastLoadedSceneName, StringComparison.OrdinalIgnoreCase);
                bool isSelected = _sceneSelection.Contains(entry.RelativeKey);

                if (isCurrent)
                    ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusGreen);

                string prefix = indented ? "    " : string.Empty;
                string display = isCurrent ? $"{prefix}* {entry.Name}" : $"{prefix}{entry.Name}";
                if (ImGui.Selectable($"{display}##scn_{entry.RelativeKey}", isSelected, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        LoadFullScenePreset(entry.FullPath);
                    }
                    else
                    {
                        var io = ImGui.GetIO();
                        _sceneSelection.HandleClick(visibleKeys, entry.RelativeKey, io.KeyCtrl, io.KeyShift);
                    }
                }

                if (isCurrent)
                    ImGui.PopStyleColor();

                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _sceneSelection.EnsureContextSelection(entry.RelativeKey);

                if (ImGui.BeginPopupContextItem($"scn_ctx_{entry.RelativeKey}"))
                {
                    bool isBatch = _sceneSelection.Count > 1 && _sceneSelection.Contains(entry.RelativeKey);
                    if (isBatch)
                    {
                        var batch = _sceneSelection.GetSelectedEntries(_sceneStore.Entries);
                        ImGui.TextDisabled($"{batch.Count} scenes selected");
                        ImGui.Separator();

                        PresetGroupUi.DrawBatchMoveToGroupMenu(
                            "scene", _scenePresetDir, batch, _sceneStore.Groups,
                            ref _moveSceneNewGroup, _config,
                            moved =>
                            {
                                foreach (var (oldEntry, newPath) in moved)
                                {
                                    if (!string.IsNullOrEmpty(_lastLoadedSceneName) &&
                                        string.Equals(oldEntry.RelativeKey, _lastLoadedSceneName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        _lastLoadedSceneName = UserPresetStore.GetRelativeKey(_scenePresetDir, newPath);
                                    }
                                }
                                _sceneSelection.Clear();
                                RefreshScenePresetList();
                            },
                            s => _sceneToast = s);

                        ImGui.Separator();
                        if (ImGui.MenuItem($"Delete {batch.Count} Selected Scenes"))
                        {
                            int deleted = 0;
                            foreach (var item in batch)
                            {
                                try
                                {
                                    File.Delete(item.FullPath);
                                    deleted++;
                                    if (!string.IsNullOrEmpty(_lastLoadedSceneName) &&
                                        string.Equals(item.RelativeKey, _lastLoadedSceneName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        _lastLoadedSceneName = string.Empty;
                                    }
                                }
                                catch { }
                            }
                            _sceneSelection.Clear();
                            RefreshScenePresetList();
                            _sceneToast = $"Deleted {deleted} scene(s).";
                        }
                    }
                    else
                    {
                        if (ImGui.MenuItem("Load Full Scene"))
                            LoadFullScenePreset(entry.FullPath);

                        if (ImGui.MenuItem("View Preset Profile"))
                            _presetProfileWindow.OpenFullScene(entry, LoadFullScenePreset);

                        if (ImGui.MenuItem("Overwrite with Current Setup"))
                            SaveFullScenePreset(entry.Name, entry.Group);

                        if (ImGui.MenuItem("Copy Share Code (LUMIA1)"))
                        {
                            try
                            {
                                if (SafeShellHelper.TryReadBoundedText(entry.FullPath, SafeShellHelper.MaxPresetJsonBytes, out string json))
                                {
                                    byte[] raw = System.Text.Encoding.UTF8.GetBytes(json);
                                    using var ms = new MemoryStream();
                                    using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                                        gz.Write(raw, 0, raw.Length);
                                    ImGui.SetClipboardText("LUMIA1:" + Convert.ToBase64String(ms.ToArray()));
                                    _sceneToast = $"Copied LUMIA1 share code for '{entry.Name}'!";
                                }
                            }
                            catch (Exception ex) { _sceneToast = $"Copy code failed: {ex.Message}"; }
                        }

                        PresetGroupUi.DrawMoveToGroupMenu(
                            "scene", _scenePresetDir, entry, _sceneStore.Groups,
                            ref _moveSceneNewGroup, _config,
                            newPath =>
                            {
                                if (isCurrent)
                                    _lastLoadedSceneName = UserPresetStore.GetRelativeKey(_scenePresetDir, newPath);
                                _sceneSelection.Clear();
                                RefreshScenePresetList();
                            },
                            s => _sceneToast = s);

                        ImGui.Separator();
                        if (ImGui.MenuItem("Delete Scene"))
                        {
                            try
                            {
                                File.Delete(entry.FullPath);
                                if (isCurrent) _lastLoadedSceneName = string.Empty;
                                _sceneSelection.Clear();
                                RefreshScenePresetList();
                                _sceneToast = $"Deleted scene: {entry.Name}";
                            }
                            catch (Exception ex) { _sceneToast = ex.Message; }
                        }
                    }
                    ImGui.EndPopup();
                }
            }

            if (_sceneStore.Entries.Count == 0 && _sceneStore.Groups.Count == 0)
            {
                ImGui.TextDisabled("No full scenes saved yet. Set up your studio and click Save Scene!");
            }
            else if (_sceneStore.Groups.Count == 0)
            {
                int shown = 0;
                foreach (var entry in _sceneStore.Entries)
                {
                    if (!Matches(entry)) continue;
                    shown++;
                    DrawSceneRow(entry, indented: false);
                }
                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No saved scenes match '{filter}'.");
            }
            else
            {
                int shown = 0;
                foreach (string grp in _sceneStore.Groups)
                {
                    var items = _sceneStore.Entries
                        .Where(e => string.Equals(e.Group, grp, StringComparison.OrdinalIgnoreCase) && Matches(e))
                        .ToList();
                    if (hasFilter && items.Count == 0) continue;

                    bool open = PresetGroupUi.DrawCollapsibleGroupHeader(
                        "scene", _scenePresetDir, grp, items.Count, _collapsedSceneGroups,
                        _config, SaveConfig, RefreshScenePresetList, s => _sceneToast = s);
                    if (open)
                    {
                        foreach (var entry in items)
                        {
                            shown++;
                            DrawSceneRow(entry, indented: true);
                        }
                    }
                }

                var ungrouped = _sceneStore.Entries
                    .Where(e => string.IsNullOrEmpty(e.Group) && Matches(e))
                    .ToList();
                if (ungrouped.Count > 0)
                {
                    bool open = PresetGroupUi.DrawCollapsibleGroupHeader(
                        "scene", _scenePresetDir, string.Empty, ungrouped.Count, _collapsedSceneGroups,
                        _config, SaveConfig, RefreshScenePresetList, s => _sceneToast = s);
                    if (open)
                    {
                        foreach (var entry in ungrouped)
                        {
                            shown++;
                            DrawSceneRow(entry, indented: true);
                        }
                    }
                }

                if (shown == 0 && hasFilter)
                    ImGui.TextDisabled($"No saved scenes match '{filter}'.");
            }
        }
        ImGui.EndChild();
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextWrapped("Double-click to load · Ctrl/Shift+Click to multi-select · Right-click to Move / Delete or color a folder.");
        ImGui.PopStyleColor();

        if (!string.IsNullOrEmpty(_sceneToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.45f, 0.85f, 1f, 1f)));
            ImGui.TextWrapped(_sceneToast);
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
        Vector4 verCol = StudioTheme.AdaptText(new(1.00f, 0.80f, 0.30f, 1f));
        Vector4 subCol = StudioTheme.AccentHub;

        if (ImGui.BeginChild("HubPatchNotesChild", Vector2.Zero, true))
        {
            ImGui.TextColored(verCol, "v1.3.6 - New Year Update: Live Theme Builder & Stability Polish");
            ImGui.Spacing();
            ImGui.TextWrapped("I hope you had a great year! Thank you for all the love and support, and wishing you a wonderful new year ahead, full of fresh inspiration and amazing GPose shots.");
            ImGui.Spacing();

            DrawWrappedBullet("Live Theme Builder & My Theme Tab: Design your own Dark or Light UI themes in real time (/lumia themebuilder or Settings -> My Theme), generate a complete theme from just 2 colors with 5 mood styles (Balanced, Pastel, Contrast, Neon, Warm), check text readability live, and use 50-step Undo / Redo / Reset while experimenting.");
            DrawWrappedBullet("Save & Share Themes on Discord: Save your custom themes permanently under My Theme and share them with friends using compact LUMIATHEME1: share codes.");
            DrawWrappedBullet("Window Ornaments & Custom PNG Textures: Dress up the Lumia Studio window with 7 built-in motifs (Cat Paw, Starlight, Paw & Starlight, Sakura Petal, Sweet Heart, Crescent Moon, Aetheryte Crystal) or your own transparent PNGs from the ThemeTextures folder, with 3 layout styles (Corner Watermark, Subtle Tiled, Header & Corners), Opacity, Scale, and smart Theme Accent tinting.");
            DrawWrappedBullet("Light Theme & Stability Polish: Improved Light Mode readability in the Preset Profile Inspector and Engine v2.0 status panel, fixed theme grid scrollbar margins in Settings, and strengthened safety checks during plugin unload, theme code imports, and zone transitions.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.5 - Hotfix: Preset Explorer Dropdown & Light Mode Readability");
            ImGui.Spacing();

            DrawWrappedBullet("Steady Preset Explorer Dropdown: Fixed the Preset Composer dropdown flickering in width when the Lumia Studio window is resized wider.");
            DrawWrappedBullet("Clearer Folder Labels in Light Themes: Subfolder names inside Preset Explorer now adapt automatically for crisp readability across all Light themes.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.4 - Starlight & Performance Update");
            ImGui.Spacing();
            ImGui.TextWrapped("Merry Christmas & Happy Starlight Celebration! Thank you for capturing wonderful moments with Lumia Studio.");
            ImGui.Spacing();

            DrawWrappedBullet("Faster Studio Lighting: Lumia_StudioLight.fx now loads and compiles over 6x faster while running lighter and smoother during GPose sessions — 100% compatible with your existing presets.");
            DrawWrappedBullet("Crisper 3D Light Gizmos: 3D wireframe guides for all 11 light types are now sharper and more responsive with zero extra GPU overhead.");
            DrawWrappedBullet("17 New Studio UI Themes (23 Total): Added new Dark and Light palettes inspired by Starlight, Dawntrail, Sharlayan, and across Eorzea, paired with a compact Dark / Light theme picker in Settings.");
            DrawWrappedBullet("Complete Light Theme Polish: All studio tools, widgets, banners, welcome guide, and buttons now adapt cleanly to every Light and Dark theme with consistent colors and clear readability.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.3 - Daylight Paper Polish, Upgraded Shader Realism & Rock-Solid Stability");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "Refreshed Daylight Paper (Light Theme)");
            DrawWrappedBullet("Warm Porcelain Studio Look: Rebuilt Daylight Paper with crisp card depth, high-contrast ink icons, clean porcelain preset action buttons, readable gallery labels (Stage Backdrops, 3D Particles, and Stickers), high-contrast Optical Stack buttons, and a sharper GodRays compass and 2D pad.");
            DrawWrappedBullet("Smoother Surfaces & Custom Pastel Accents: Removed double-layered window translucency so background bright spots no longer wash out panels, and automatically deepened bright custom accents (like Sakura Pink or Mint) in light mode so tabs and sliders stay effortless to read.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Upgraded Lighting, GI, Color & Optics Quality");
            DrawWrappedBullet("More Natural Studio Lighting & Volumetric Beams: Smoother highlight rolloff on bright armor and skin, cleaner backlit volumetric beams, softer spotlight edges, and steadier reflections across every camera angle.");
            DrawWrappedBullet("Sharper, Faster SSGI & GodRays: Crisper indirect bounce light and contact shading, zero bright-highlight glitches, and lower idle GPU overhead when effects are turned off.");
            DrawWrappedBullet("Seamless 3D Particles, Stage Backdrops & 4K/8K Bokeh: Particles no longer clip along invisible grid edges and freeze completely at 0 speed; Stage Backdrops blend more cleanly along hair and edges; Optical DoF and Color Studio preserve crisp detail and accurate proportions across tall, ultrawide, and 9:16 portrait shots.");
            DrawWrappedBullet("Broader ReShade & GShade Compatibility: Fixed shader compile errors reported on certain ReShade and GShade setups so all 8 bundled shaders compile cleanly out of the box.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Preset Composer, Setup & Stability");
            DrawWrappedBullet("Crash-Free Plugin Unload & Reload: Fixed a rare crash that could happen when unloading, disabling, or updating Lumia Studio in Dalamud.");
            DrawWrappedBullet("Safer Preset Composer & Tidier Setup: Added automatic .bak backups for _Lumia.ini safe copies, smoother live slider tuning, smarter Auto-Sort ordering, and a cleaner Detected Paths dropdown that no longer floods with dozens of third-party shader subfolders.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.2 - Hotfix: Clean All-in-One <-> Companion Mode Switching");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "Seamless Mode Switching Guard");
            DrawWrappedBullet("Remember Your Companion Setup: Switching from Companion Mode back to All-in-One Studio now automatically saves your latest preset edits first — so shaders you turned off (like Bloom) stay off when you return to Companion Mode.");
            DrawWrappedBullet("Clean All-in-One Studio Pipeline: Returning to All-in-One Studio now automatically turns off leftover external shaders and keeps your 8 core Lumia modules neatly ordered at the top, even if GShade's auto-save had mixed your Master Preset.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.1 - Studio Color Themes, 12 World-Locked Gobos, Disco Mirror Ball & Composer Polish");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "Studio Color Themes & Light Mode");
            DrawWrappedBullet("6 Curated Studio Palettes + Custom Accents: Personalize Lumia Studio with Obsidian Glass, Sakura Dusk, Nordic Frost, Leica Carbon, Matcha Velvet, or Daylight Paper (warm light mode), and pick either per-workspace accents or one unified custom accent color.");
            DrawWrappedBullet("Smarter Master Preset Detection: Subfolders inside gshade-presets, reshade-presets, and Presets are now scanned automatically so your Master Preset stays detected even when organized into nested folders.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "3D Gobos, Disco Mirror Ball, IES Volumetric Beams & Solid Shadows");
            DrawWrappedBullet("12 World-Locked Procedural & RGB Gobos: Project Window Panes, Cathedral Arches, Dappled Foliage, Palm Fronds, Sunbursts, Jewel-Tone Stained Glass, and Disco Prisms onto surfaces and 3D volumetric fog shafts — locked to 3D world space so orbiting the camera never spins your pattern.");
            DrawWrappedBullet("360° Disco Mirror Ball & Stacked DoF Auto-Freeze: Switch Sphere Lights to Disco Mirror Ball (360°) for a spinning faceted mirror orb synced 1:1 with projected disco spots and rays, which automatically pause while capturing Stacked Optical DoF so multi-frame shots stay tack-sharp.");
            DrawWrappedBullet("10 Photometric IES Profiles, IES Volumetric Beams & Origin Glow: Added 4 new architectural IES curves, matched IES volumetric fog to exact polar shapes, added an opt-in Show Lamp Origin Glow toggle for Spot/IES bulbs, and upgraded cast shadows so torsos and legs stay solid on the floor.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Preset Composer Reliability");
            DrawWrappedBullet("1-Click MultiLUT & Dynamic Shader Controls: Toggling extra shader passes (like MultiLUT Pass 2/3) or changing bound LUT selectors now updates smoothly in a single click without snapping back or flickering, and duplicate technique names toggle at their exact stack position.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.3.0 - Preset Composer, Companion Mode & Profile Picture Cropper");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "New Preset Composer Workspace (Mix & Match Without Leaving Lumia)");
            DrawWrappedBullet("Full ReShade & GShade Control Inside Lumia Studio: Browse and switch presets with a folder-tree Preset Explorer, search hundreds of shaders smoothly, toggle techniques on/off, reorder shaders via Drag & Drop with a glowing placement guide, or jump any shader to Top / Bottom — all without ever opening the ReShade Home window.");
            DrawWrappedBullet("Live External Shader Sliders & 1-Click Performance Mode Fix: Inspect and tweak sliders, color pickers, dropdowns, and checkboxes for your favorite external shaders (LUT, Bloom, MXAO, Launchpad, and more) directly in Lumia Studio, complete with per-slider Reset, Save*, and a 1-click button to turn off ReShade Performance Mode when sliders are locked.");
            DrawWrappedBullet("Smart 3-Tier Auto-Sort, Quick Mix & 100-Step Undo/Redo: Automatically arrange active shaders, preset layers, and Lumia modules in optical order (Launchpad, Lighting, AO, Stage, AA, Optics DoF, Color/LUT, and Vertical Preview last), create non-destructive _Lumia.ini safe copies in one click, and step backward or forward up to 100 edits.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Seamless All-in-One vs Companion Mode Workflow");
            DrawWrappedBullet("Effortless Mode Switching: Stay in All-in-One Studio to automatically load Lumia's built-in Master Preset for a pure studio setup, or switch to Companion (Mix & Match) in the Hub to unlock Preset Composer, pause Lumia ColorStudio (0% GPU) so your external preset's colors stay untouched, and automatically restore your last external preset.");
            DrawWrappedBullet("Live Shader Conflict Guard & Two-Way FX Sync: Get gentle 1-click advisories if duplicate KeepUI, external DoF, or Vertical Preview shaders overlap, while the FX ON/OFF pill stays synced live with your ReShade Shift+F3 hotkey.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Profile Picture Cropper & Polish");
            DrawWrappedBullet("Interactive Circular Avatar Cropper: Frame your Live Broadcast & Social Overlay profile photo just like Instagram or Discord — drag to pan, scroll or slide to zoom up to 4x, and save your exact circular crop for both live GPose previews and lossless PNG screenshots.");
            DrawWrappedBullet("Reliability & Smoothness: Added Unicode preset folder support for Auto-Sort, ultra-smooth scrolling for 400+ shader stacks, and responsive top workspace tabs for compact studio windows.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.2.1 - 3D Volumetric Beams, Portrait Depth Control & Smarter Eye-AF");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "Studio Lighting & Portrait-Friendly GodRays");
            DrawWrappedBullet("3D Volumetric Beams & Tyndall Dust: Add real 3D volumetric light beams and floating dust to Point, Spot, Directional, IES, and Sphere Lights — place a spotlight behind or above your character for atmospheric backlit shafts that naturally wrap around their silhouette.");
            DrawWrappedBullet("Stronger Spotlight & IES Throw: Narrow spotlights now carry richer punch across 2-6 meter studio setups, and saved lighting presets now reliably preserve all light types (including Spiral & Sphere Lights) and Gobo styles.");
            DrawWrappedBullet("Portrait-Ready GodRays Controls: When shooting 9:16 vertical portraits with Vertical Previewer or a rolled camera, the GodRays 2D Pad automatically flips vertical, quick buttons (Top, Top-Left, Off-Top) match your upright framing, and the on-screen sun handle drags directly over your upright portrait.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Portrait Depth Control, Rotatable Streaks & Accurate Eye-AF");
            DrawWrappedBullet("iPhone-Style Portrait Depth Control (f/1.4 - f/16): Fine-tune background blur intensity right inside Portrait Auto-Blur using a natural per-stop aperture slider — works seamlessly in both Live Preview and GPose Optical Stack.");
            DrawWrappedBullet("Rotatable Anamorphic Streaks + Auto-Follow Roll: Angle your cinema lens flares anywhere from -90° to +90°, with Auto-Follow Camera Roll keeping flares naturally horizontal across upright 9:16 portraits and Dutch angles.");
            DrawWrappedBullet("Sharper, More Reliable 3D Eye-AF: Eye-AF now accounts for your character's true height across every race, stays locked on your character even during low-angle sky shots, and adds an Eye-AF Height Offset fine-tune slider for custom poses or heels.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Smoother Updates & Cleaner Settings");
            DrawWrappedBullet("1-Click Shader Update Banner & 4-Tab Settings: Whenever a plugin update includes newer bundled shaders, a gentle banner lets you refresh them in one click, alongside a tidier 4-tab Settings layout.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(verCol, "v1.2.0 - True PBR Studio Lighting, Cinema Optics, Social Overlays & Preset Groups");
            ImGui.Spacing();

            ImGui.TextColored(subCol, "True PBR Lighting, Neon Sphere Orb & New Spiral Shapes");
            DrawWrappedBullet("Upgraded True PBR Shading: Studio lights now balance skin, matte fabric, and metallic armor far more naturally — reducing plastic grazing glare on skin while giving gold, silver, and metal armor richer, true-to-material reflections.");
            DrawWrappedBullet("New Sphere Light (3D Neon Orb): Spawn glowing 360° neon orbs with 3 built-in styles (Solid Neon, Hollow Rim / Plasma, and Soft Frosted Moon), crisp circular eye catchlights, and accurate hair/body occlusion.");
            DrawWrappedBullet("Expanded Spiral Light Shapes: Added Spindle Coil (tapered energy barrel) and Flat Spiral / Portal (tilting 3D magic disc) alongside Single Helix, Double DNA, and Tapered Vortex.");
            DrawWrappedBullet("Depth-Aware Atmospheric Mist & Haze: Blend dreamy morning fog, warm golden haze, or gothic depth mist smoothly behind your character with sky protection and sun scatter.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Cinema Optics, Vintage Bokeh & 4-Season Starter Looks");
            DrawWrappedBullet("Black Pro-Mist & Anamorphic Streak: Add soft cinematic highlight bloom and wide blue/gold/neutral horizontal cinema flares with smooth, streak-free diffusion.");
            DrawWrappedBullet("Swirly Vintage Bokeh & Analog Light Leaks: Recreate classic Helios 44-2, Petzval, and soap-bubble bokeh swirl in Optical DoF, plus organic film Edge Burn, Golden Corner, and Crystal Prism light leaks.");
            DrawWrappedBullet("20 New 4-Season Starter Looks (68 Total) & Preset Groups: Explore curated Spring, Summer, Autumn, and Winter looks, organize your own Lighting, Color, and Full-Scene presets into custom colored folders, and inspect any saved preset's details before loading.");

            ImGui.Spacing();
            ImGui.TextColored(subCol, "Social Live & Feed Overlays, Stage Bokeh & Polish");
            DrawWrappedBullet("Social Live Broadcast & Feed Overlays: Renamed Viewfinder to Overlay and added Instagram Live, TikTok Live, YouTube Live, Twitch (with Viewer/Creator PoV, custom profile avatars, and up to 10 editable chat lines), plus 2025/2026 Instagram Reels and TikTok FYP overlays with crisp vector icons.");
            DrawWrappedBullet("Stage Depth Optical Bokeh & Edge Light Wrap: Backdrops now blur with circular lens bokeh highlights and gently wrap ambient backdrop light around your character's silhouette for seamless compositing.");
            DrawWrappedBullet("Camera-Matched Typography & UI Polish: Screenshot burn-in fonts now match each camera's personality, REC/LIVE modes adapt to real frame resolution, and compact icon toolbars streamline the Hub and Preset managers.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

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
            ImGui.TextColored(StudioTheme.StatusAmber, "● ReShade / GShade Global Effects: OFF");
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
        GetPendingShaderUpdates(out int outdatedFxCount, out int missingFxCount, out string pendingNames);
        bool anyOutdatedFx = outdatedFxCount > 0 || godRaysOldShader;
        bool anyMissingShader = ssgiSt == 0 || lightSt == 0 || raysSt == 0 || dofSt == 0 || colorSt == 0 || vertSt == 0 || stageSt == 0 || fxSt == 0 || missingFxCount > 0 || anyOutdatedFx;
        int summaryLevel = (readyCount == 8 && !anyOutdatedFx && missingFxCount == 0) ? 2 : (anyMissingShader && !anyOutdatedFx ? 0 : 1);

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
            (outdatedFxCount > 0 ? $"\n\nUpdate available ({outdatedFxCount}): {pendingNames}\nClick 'Update & Reload' to install the latest bundled shaders." : string.Empty) +
            (summaryLevel == 1 && !anyOutdatedFx ? "\n\nClick to enable all disabled shaders." : string.Empty);

        string summaryLabel = anyOutdatedFx
            ? (outdatedFxCount > 0 ? $"Shaders: {outdatedFxCount} Update{(outdatedFxCount == 1 ? "" : "s")}" : "Shaders: Update")
            : $"Shaders {readyCount}/8";
        StudioTheme.DrawStatusPill(summaryLabel, summaryLevel, summaryTip, () =>
        {
            if (anyOutdatedFx && _shaderInstaller.HasBundledShaders)
            {
                _shaderUpdateBannerDismissed = false;
                if (_workspaceMode != 3)
                    ExecuteOneClickShaderUpdateAndReload();
                return;
            }
            if (ssgiSt == 1)  _ssgiEnableReqSeq++;
            if (lightSt == 1) _lightEnableReqSeq++;
            if (raysSt == 1 && !godRaysOldShader) _godRaysEnableReqSeq++;
            if (dofSt == 1)   _opticsEnableReqSeq++;
            if (colorSt == 1) _colorEnableReqSeq++;
            if (vertSt == 1)  _vertPrevEnableReqSeq++;
            if (stageSt == 1) _stageDepthEnableReqSeq++;
            if (fxSt == 1)    _particlesEnableReqSeq++;
        });

        if (anyMissingShader && _shaderInstaller.HasBundledShaders && _workspaceMode != 3 && _shaderUpdateBannerDismissed)
        {
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton(anyOutdatedFx ? "Update & Reload" : "Install Shaders"))
            {
                if (anyOutdatedFx) ExecuteOneClickShaderUpdateAndReload();
                else _workspaceMode = 3;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Install/update the bundled core .fx shaders and Smart Fast Reload ReShade.");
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

    private bool HasPendingShaderUpdate()
    {
        if (_devSimulateShaderUpdate)
            return true;
        return _shaderInstaller != null && _shaderInstaller.HasBundledShaders && _shaderInstaller.AnyMissingOrOutdated;
    }

    private void GetPendingShaderUpdates(out int updateCount, out int missingCount, out string namesSummary)
    {
        if (_devSimulateShaderUpdate)
        {
            updateCount = 3;
            missingCount = 0;
            namesSummary = "StudioLight, ColorStudio, OpticsDOF (Dev Preview)";
            return;
        }

        updateCount = 0;
        missingCount = 0;
        namesSummary = string.Empty;
        if (_shaderInstaller == null)
            return;

        var names = new List<string>(8);
        foreach (var st in _shaderInstaller.Statuses)
        {
            if (st.State == ShaderInstallState.UpdateAvailable)
            {
                updateCount++;
                names.Add(FormatShortShaderName(st.FileName));
            }
            else if (st.State == ShaderInstallState.Missing)
            {
                missingCount++;
                names.Add(FormatShortShaderName(st.FileName));
            }
        }
        namesSummary = names.Count <= 3
            ? string.Join(", ", names)
            : $"{string.Join(", ", names.Take(3))} +{names.Count - 3} more";
    }

    private static string FormatShortShaderName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return string.Empty;
        string s = Path.GetFileNameWithoutExtension(fileName);
        if (s.StartsWith("Lumia_", StringComparison.OrdinalIgnoreCase))
            s = s[6..];
        return s.Replace("_Studio", string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private void ExecuteOneClickShaderUpdateAndReload()
    {
        if (_devSimulateShaderUpdate)
        {
            _devSimulateShaderUpdate = false;
            _shaderUpdateBannerDismissed = false;
            _reshadeReloadNotice = "Dev preview cleared (simulated shader update).";
            _reshadeReloadNoticeUntilMs = Environment.TickCount64 + 3500;
            return;
        }

        if (_shaderInstaller == null)
            return;

        string targetDir = _shaderInstaller.DetectedTargetDir;

        if (string.IsNullOrWhiteSpace(targetDir) || ShaderInstaller.IsManagedGShadePath(targetDir))
        {
            _workspaceMode = 3;
            return;
        }

        var res = _shaderInstaller.InstallOrUpdate(targetDir, forceOverwriteModified: false);
        if (res.Installed > 0 || res.Updated > 0)
        {
            TriggerReshadeReload(forceFull: false);
            _reshadeReloadNotice = $"Updated {res.Installed + res.Updated} shader(s) & triggered Smart Fast Reload.";
            _reshadeReloadNoticeUntilMs = Environment.TickCount64 + 5000;
        }
        else if (res.SkippedModified > 0)
        {
            _workspaceMode = 3;
        }
    }

    private void DrawHubStudioModeSwitch(float availW)
    {
        bool isComp = _config.CompanionMode;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        const float h = 28f;
        const float pad = 3f;
        float w = MathF.Max(240f, availW);
        float halfW = (w - pad * 3f) * 0.5f;

        var dl = ImGui.GetWindowDrawList();
        var pal = StudioTheme.ActivePalette;
        dl.AddRectFilled(p0, p0 + new Vector2(w, h), ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTrackBg), 7f);
        dl.AddRect(p0, p0 + new Vector2(w, h), ImGui.ColorConvertFloat4ToU32(new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, pal.IsLight ? 0.34f : 0.45f)), 7f, ImDrawFlags.None, 1f);

        Vector4 accent = isComp ? StudioTheme.AccentComposer : StudioTheme.AccentColor;
        Vector4 hoverTint = pal.IsLight ? new Vector4(0f, 0f, 0f, 0.05f) : new Vector4(1f, 1f, 1f, 0.06f);

        // Left button: All-in-One
        Vector2 b1Min = p0 + new Vector2(pad, pad);
        Vector2 b1Sz = new(halfW, h - pad * 2f);
        ImGui.SetCursorScreenPos(b1Min);
        if (ImGui.InvisibleButton("##hub_mode_all", b1Sz) && isComp)
        {
            SwitchToAllInOneMode();
        }
        bool hov1 = ImGui.IsItemHovered();
        if (!isComp)
        {
            dl.AddRectFilled(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, pal.IsLight ? 0.16f : 0.24f)), 5f);
            dl.AddRect(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.80f)), 5f);
        }
        else if (hov1)
        {
            dl.AddRectFilled(b1Min, b1Min + b1Sz, ImGui.ColorConvertFloat4ToU32(hoverTint), 5f);
        }
        const string lbl1 = "All-in-One Studio";
        Vector2 ts1 = ImGui.CalcTextSize(lbl1);
        dl.AddText(b1Min + new Vector2((b1Sz.X - ts1.X) * 0.5f, (b1Sz.Y - ts1.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(!isComp ? accent : StudioTheme.UiTextSecondary), lbl1);
        if (hov1)
            ImGui.SetTooltip("Full Lumia Studio mode: Automatically activates LumiaStudio_Master.ini with Lighting, ColorStudio, Optics DoF & Framing.");

        // Right button: Companion (Mix & Match)
        Vector2 b2Min = p0 + new Vector2(pad * 2f + halfW, pad);
        Vector2 b2Sz = new(halfW, h - pad * 2f);
        ImGui.SetCursorScreenPos(b2Min);
        if (ImGui.InvisibleButton("##hub_mode_comp", b2Sz) && !isComp)
        {
            SwitchToCompanionMode();
        }
        bool hov2 = ImGui.IsItemHovered();
        if (isComp)
        {
            dl.AddRectFilled(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, pal.IsLight ? 0.16f : 0.24f)), 5f);
            dl.AddRect(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.82f)), 5f);
        }
        else if (hov2)
        {
            dl.AddRectFilled(b2Min, b2Min + b2Sz, ImGui.ColorConvertFloat4ToU32(hoverTint), 5f);
        }
        const string lbl2 = "Companion (Mix & Match)";
        Vector2 ts2 = ImGui.CalcTextSize(lbl2);
        dl.AddText(b2Min + new Vector2((b2Sz.X - ts2.X) * 0.5f, (b2Sz.Y - ts2.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(isComp ? accent : StudioTheme.UiTextSecondary), lbl2);
        if (hov2)
            ImGui.SetTooltip("Mix & Match mode: Unlocks Preset Composer, pauses Lumia ColorStudio (0% GPU) so external preset colors stay 100% intact, and restores your last external preset.");

        ImGui.SetCursorScreenPos(p0 + new Vector2(0f, h + 6f));

        // Compact Obsidian Glass Strip for Preset Composer (unlocked in Companion Mode, disabled in All-in-One)
        Vector2 stripMin = ImGui.GetCursorScreenPos();
        const float stripH = 30f;
        Vector2 stripMax = stripMin + new Vector2(w, stripH);

        ImGui.BeginDisabled(!isComp);
        bool stripClicked = ImGui.InvisibleButton("##hub_composer_strip", new Vector2(w, stripH));
        bool stripHov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        bool stripHeld = ImGui.IsItemActive();
        ImGui.EndDisabled();

        Vector4 compAcc = isComp ? StudioTheme.AccentComposer : new Vector4(0.50f, 0.54f, 0.62f, 0.60f);
        StudioTheme.DrawGlassCardBackground(dl, stripMin, stripMax, compAcc, 7f, active: isComp, hovered: isComp && stripHov, held: isComp && stripHeld);

        // Stacked layers mini vector icon
        Vector2 ic = new(stripMin.X + 16f, stripMin.Y + stripH * 0.5f);
        uint uAcc = ImGui.ColorConvertFloat4ToU32(compAcc);
        dl.AddQuad(ic + new Vector2(0f, -4.8f), ic + new Vector2(5.0f, -2.1f), ic + new Vector2(0f, 0.5f), ic + new Vector2(-5.0f, -2.1f), uAcc, 1.3f);
        dl.AddLine(ic + new Vector2(-4.6f, 0.8f), ic + new Vector2(0f, 3.1f), uAcc, 1.25f);
        dl.AddLine(ic + new Vector2(0f, 3.1f), ic + new Vector2(4.6f, 0.8f), uAcc, 1.25f);
        dl.AddLine(ic + new Vector2(-4.6f, 3.1f), ic + new Vector2(0f, 5.2f), uAcc, 1.25f);
        dl.AddLine(ic + new Vector2(0f, 5.2f), ic + new Vector2(4.6f, 3.1f), uAcc, 1.25f);

        // Right-aligned "Open →" / "Locked" glass capsule
        string pillTxt = isComp ? "Open →" : "Locked";
        Vector2 pSz = ImGui.CalcTextSize(pillTxt);
        float pillW = pSz.X + 16f;
        Vector2 pm0 = new(stripMax.X - 7f - pillW, stripMin.Y + 5f);
        Vector2 pm1 = new(stripMax.X - 7f, stripMax.Y - 5f);

        const string titleTxt = "PRESET COMPOSER";
        string subTxt = isComp
            ? "— Companion · Mix & Sliders"
            : "— Switch to Companion to unlock";
        float cy = stripMin.Y + stripH * 0.5f;
        Vector2 tSz = ImGui.CalcTextSize(titleTxt);

        dl.PushClipRect(stripMin + new Vector2(26f, 2f), new Vector2(pm0.X - 6f, stripMax.Y - 2f), true);
        dl.AddText(new Vector2(stripMin.X + 28f, cy - tSz.Y * 0.5f), uAcc, titleTxt);
        dl.AddText(new Vector2(stripMin.X + 34f + tSz.X, cy - tSz.Y * 0.5f),
            ImGui.ColorConvertFloat4ToU32(isComp ? StudioTheme.UiTextSecondary : StudioTheme.UiTextMuted), subTxt);
        dl.PopClipRect();

        dl.AddRectFilled(pm0, pm1, ImGui.ColorConvertFloat4ToU32(new Vector4(compAcc.X, compAcc.Y, compAcc.Z, isComp && stripHov ? 0.28f : (isComp ? 0.16f : 0.08f))), 5f);
        dl.AddRect(pm0, pm1, ImGui.ColorConvertFloat4ToU32(new Vector4(compAcc.X, compAcc.Y, compAcc.Z, isComp ? 0.65f : 0.30f)), 5f);
        dl.AddText(pm0 + new Vector2((pillW - pSz.X) * 0.5f, ((pm1.Y - pm0.Y) - pSz.Y) * 0.5f), uAcc, pillTxt);

        if (stripHov)
            ImGui.SetTooltip(isComp
                ? "Open Preset Composer workspace — switch ReShade presets, drag & drop shaders, edit external shader sliders, and Auto-Sort without opening ReShade Home."
                : "Preset Composer is available in Companion (Mix & Match) mode.\nClick 'Companion (Mix & Match)' above to unlock.");

        if (isComp && stripClicked)
        {
            _composerView.OnEnteredWorkspace(_composerIpc);
            _workspaceMode = 5;
        }
    }

    private string FindMasterPresetIniPath()
    {
        const string masterFile = "LumiaStudio_Master.ini";
        if (_shaderInstaller != null)
        {
            if (!string.IsNullOrWhiteSpace(_shaderInstaller.DetectedPresetDir))
            {
                string p = Path.Combine(_shaderInstaller.DetectedPresetDir, masterFile);
                if (File.Exists(p)) return p;
            }
            foreach (string dir in _shaderInstaller.CandidatePresetDirs)
            {
                string p = Path.Combine(dir, masterFile);
                if (File.Exists(p)) return p;
            }
        }

        string basePath = _bridgeLoader?.ReShadeBasePath ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(basePath) && Directory.Exists(basePath))
        {
            string[] subs = ["reshade-presets", "gshade-presets", "Presets", ""];
            foreach (string sub in subs)
            {
                string p = string.IsNullOrEmpty(sub) ? Path.Combine(basePath, masterFile) : Path.Combine(basePath, sub, masterFile);
                if (File.Exists(p)) return p;
            }

            // Also search subfolders inside gshade-presets / reshade-presets / Presets (e.g. gshade-presets\Helesthetic\)
            var enumOpts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                MatchCasing = MatchCasing.CaseInsensitive,
            };
            string[] scanSubs = ["gshade-presets", "reshade-presets", "Presets"];
            foreach (string sub in scanSubs)
            {
                string root = Path.Combine(basePath, sub);
                if (!Directory.Exists(root)) continue;
                try
                {
                    string? found = Directory.EnumerateFiles(root, masterFile, enumOpts).FirstOrDefault();
                    if (!string.IsNullOrEmpty(found))
                        return found;
                }
                catch { }
            }
        }

        if (_shaderInstaller != null && !string.IsNullOrWhiteSpace(_shaderInstaller.BundledPresetDir))
        {
            string p = Path.Combine(_shaderInstaller.BundledPresetDir, masterFile);
            if (File.Exists(p)) return p;
        }

        return string.Empty;
    }

    private void SwitchToAllInOneMode()
    {
        _composerIpc?.PollSnapshot();
        string curPreset = _composerIpc?.CurrentPresetPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(curPreset) && !string.IsNullOrWhiteSpace(_bridgeLoader?.ReShadeBasePath))
            PresetComposer.TryDetectActivePresetPath(_bridgeLoader.ReShadeBasePath, out curPreset, out _);

        bool isExternalPreset = !string.IsNullOrWhiteSpace(curPreset)
            && File.Exists(curPreset)
            && !Path.GetFileName(curPreset).Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase);

        if (isExternalPreset)
        {
            _config.LastCompanionPresetPath = curPreset;
        }

        _config.CompanionMode = false;
        _colorState.GradingEnabled = true;
        if (_workspaceMode == 5)
            _workspaceMode = 0;

        string masterPath = FindMasterPresetIniPath();
        if (!string.IsNullOrWhiteSpace(masterPath))
            _composerIpc?.RequestSetPreset(masterPath, saveCurrentFirst: isExternalPreset, enforceLumiaOnly: true);

        SaveConfig();
    }

    private void SwitchToCompanionMode()
    {
        _config.CompanionMode = true;
        _colorState.GradingEnabled = false;

        _composerIpc?.PollSnapshot();
        string curPreset = _composerIpc?.CurrentPresetPath ?? string.Empty;
        bool isOnMaster = string.IsNullOrWhiteSpace(curPreset)
            || Path.GetFileName(curPreset).Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase);

        if (isOnMaster
            && !string.IsNullOrWhiteSpace(_config.LastCompanionPresetPath)
            && File.Exists(_config.LastCompanionPresetPath))
        {
            _composerIpc?.RequestSetPreset(_config.LastCompanionPresetPath);
        }

        SaveConfig();
    }

    private MixMatchConflictFlags GetActiveActionableConflicts()
    {
        if (_lightIpc == null)
            return MixMatchConflictFlags.None;

        MixMatchConflictFlags raw = _lightIpc.LiveConflicts;
        MixMatchConflictFlags active = MixMatchConflictFlags.None;

        if ((raw & MixMatchConflictFlags.ExternalKeepUi) != 0 && _config.EnableNativePreUi)
            active |= MixMatchConflictFlags.ExternalKeepUi;
        if ((raw & MixMatchConflictFlags.ExternalDof) != 0 && _colorState.DoFEnabled)
            active |= MixMatchConflictFlags.ExternalDof;
        if ((raw & MixMatchConflictFlags.ExternalVerticalPreview) != 0 && _config.VerticalPreviewEnabled)
            active |= MixMatchConflictFlags.ExternalVerticalPreview;
        if ((raw & MixMatchConflictFlags.ExternalColorAboveLumia) != 0 && _colorState.GradingEnabled && _config.EnablePreTonemapHdr)
            active |= MixMatchConflictFlags.ExternalColorAboveLumia;
        if ((raw & MixMatchConflictFlags.VerticalPreviewNotLast) != 0 && _config.VerticalPreviewEnabled)
            active |= MixMatchConflictFlags.VerticalPreviewNotLast;

        return active;
    }

    private void DrawMixMatchConflictBanner()
    {
        MixMatchConflictFlags conflicts = GetActiveActionableConflicts();
        if (conflicts == MixMatchConflictFlags.None)
        {
            _dismissedConflictFlags = MixMatchConflictFlags.None;
            return;
        }
        if ((conflicts & ~_dismissedConflictFlags) == MixMatchConflictFlags.None)
            return;

        // Pick the highest-priority active conflict to show cleanly in 1 compact row
        string msg;
        string btnLabel;
        Action fixAction;

        if ((conflicts & MixMatchConflictFlags.ExternalKeepUi) != 0)
        {
            msg = "KeepUI / UIMask is active alongside Native Pre-UI.";
            btnLabel = "Disable Pre-UI";
            fixAction = () => { _config.EnableNativePreUi = false; SaveConfig(); };
        }
        else if ((conflicts & MixMatchConflictFlags.ExternalDof) != 0)
        {
            msg = "External DoF (ADOF/CinematicDOF) active alongside Lumia DoF.";
            btnLabel = "Pause Lumia DoF";
            fixAction = () => { _colorState.DoFEnabled = false; };
        }
        else if ((conflicts & MixMatchConflictFlags.ExternalVerticalPreview) != 0)
        {
            msg = "External VerticalPreviewer is active alongside Lumia Vertical.";
            btnLabel = "Pause Lumia Vertical";
            fixAction = () => { _config.VerticalPreviewEnabled = false; SaveConfig(); };
        }
        else if ((conflicts & MixMatchConflictFlags.ExternalColorAboveLumia) != 0)
        {
            msg = "External LUT/Color above Lumia Color with Pre-Tonemap HDR ON.";
            btnLabel = "Companion Mode";
            fixAction = SwitchToCompanionMode;
        }
        else
        {
            msg = "Lumia VerticalPreview is not last in ReShade technique order.";
            btnLabel = "Preset Composer";
            fixAction = () => { if (!_config.CompanionMode) SwitchToCompanionMode(); _composerView.OnEnteredWorkspace(_composerIpc); _workspaceMode = 5; };
        }

        ImGui.Spacing();
        Vector2 p0 = ImGui.GetCursorScreenPos();
        float availW = MathF.Max(220f, ImGui.GetContentRegionAvail().X);
        const float bannerH = 30f;

        var dl = ImGui.GetWindowDrawList();
        Vector4 bannerBg = StudioTheme.IsLightTheme
            ? new Vector4(0.99f, 0.94f, 0.82f, 0.95f)
            : new Vector4(0.28f, 0.20f, 0.06f, 0.82f);
        Vector4 bannerBd = StudioTheme.IsLightTheme
            ? new Vector4(0.80f, 0.54f, 0.08f, 0.70f)
            : new Vector4(1.00f, 0.76f, 0.26f, 0.62f);
        dl.AddRectFilled(p0, p0 + new Vector2(availW, bannerH), ImGui.ColorConvertFloat4ToU32(bannerBg), 6f);
        dl.AddRect(p0, p0 + new Vector2(availW, bannerH), ImGui.ColorConvertFloat4ToU32(bannerBd), 6f, ImDrawFlags.None, 1f);

        float textY = p0.Y + (bannerH - ImGui.GetTextLineHeight()) * 0.5f;
        float btnY = p0.Y + (bannerH - ImGui.GetFrameHeight()) * 0.5f;

        float dismissW = 22f;
        float fixW = ImGui.CalcTextSize(btnLabel).X + 16f;
        float rightX = p0.X + availW - 6f;

        ImGui.SetCursorScreenPos(new Vector2(p0.X + 8f, textY));
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusAmber);
        ImGui.TextUnformatted($"! {msg}");
        ImGui.PopStyleColor();

        ImGui.SetCursorScreenPos(new Vector2(rightX - dismissW - 4f - fixW, btnY));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.76f, 0.48f, 0.08f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.88f, 0.58f, 0.14f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
        if (ImGui.SmallButton($"{btnLabel}##mm_fix"))
            fixAction();
        ImGui.PopStyleColor(3);

        ImGui.SetCursorScreenPos(new Vector2(rightX - dismissW, btnY));
        if (ImGui.SmallButton("X##mm_dismiss"))
            _dismissedConflictFlags = conflicts;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Dismiss until active shaders change.");

        ImGui.SetCursorScreenPos(new Vector2(p0.X, p0.Y + bannerH + 2f));
    }

    private void DrawShaderUpdateBanner()
    {
        GetPendingShaderUpdates(out int updateCount, out int missingCount, out string namesSummary);
        int totalPending = updateCount + missingCount;
        if (totalPending <= 0)
            return;

        ImGui.Spacing();
        float availW = ImGui.GetContentRegionAvail().X;
        const float bannerH = 40f;
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + new Vector2(availW, bannerH);
        var dl = ImGui.GetWindowDrawList();

        // Opsi 1: Soft Amber Frosted Glass Banner (adaptive Light / Dark contrast)
        bool isLight = StudioTheme.IsLightTheme;
        uint bgCol  = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.98f, 0.92f, 0.76f, 0.94f)
            : new Vector4(0.96f, 0.62f, 0.08f, 0.14f));
        uint brdCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.82f, 0.54f, 0.08f, 0.78f)
            : new Vector4(0.98f, 0.75f, 0.22f, 0.56f));
        uint triCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.86f, 0.52f, 0.04f, 1.00f)
            : new Vector4(1.00f, 0.78f, 0.24f, 0.96f));
        uint excCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(1.00f, 1.00f, 1.00f, 1.00f)
            : new Vector4(0.10f, 0.12f, 0.16f, 0.98f));
        dl.AddRectFilled(origin, maxPos, bgCol, 6f);
        dl.AddRect(origin, maxPos, brdCol, 6f, ImDrawFlags.None, 1.0f);

        // Crisp vector warning triangle on left
        Vector2 tc = new(origin.X + 16f, origin.Y + bannerH * 0.5f);
        dl.AddTriangleFilled(
            new Vector2(tc.X, tc.Y - 7.5f),
            new Vector2(tc.X - 7.5f, tc.Y + 6.5f),
            new Vector2(tc.X + 7.5f, tc.Y + 6.5f),
            triCol);
        dl.AddLine(new Vector2(tc.X, tc.Y - 3.2f), new Vector2(tc.X, tc.Y + 1.4f), excCol, 1.8f);
        dl.AddCircleFilled(new Vector2(tc.X, tc.Y + 4.1f), 1.1f, excCol, 8);

        string title = (updateCount > 0 && missingCount == 0)
            ? $"{updateCount} Shader{(updateCount == 1 ? "" : "s")} need update"
            : (missingCount > 0 && updateCount == 0)
                ? $"{missingCount} Core Shader{(missingCount == 1 ? "" : "s")} missing"
                : $"{totalPending} Shaders need install/update";

        string btnLabel = (missingCount > 0 && updateCount == 0) ? "Install & Reload" : "Update & Reload";
        float btnW = ImGui.CalcTextSize(btnLabel).X + 18f;
        float closeW = 20f;
        float rightAreaW = btnW + closeW + 14f;
        float textMaxX = maxPos.X - rightAreaW - 8f;

        uint titleCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.46f, 0.25f, 0.02f, 1.00f)
            : new Vector4(1.00f, 0.88f, 0.56f, 1.00f));
        uint subCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.42f, 0.30f, 0.12f, 0.92f)
            : new Vector4(0.96f, 0.90f, 0.76f, 0.78f));

        dl.PushClipRect(new Vector2(origin.X + 28f, origin.Y + 2f), new Vector2(MathF.Max(origin.X + 60f, textMaxX), maxPos.Y - 2f), true);
        dl.AddText(new Vector2(origin.X + 30f, origin.Y + 5f), titleCol, title);
        dl.AddText(new Vector2(origin.X + 30f, origin.Y + 21f), subCol, namesSummary);
        dl.PopClipRect();

        // Action buttons pinned cleanly on the right
        float btnY = origin.Y + (bannerH - 22f) * 0.5f;
        ImGui.SetCursorScreenPos(new Vector2(maxPos.X - rightAreaW + 2f, btnY));
        ImGui.PushStyleColor(ImGuiCol.Button,        isLight ? new Vector4(0.80f, 0.48f, 0.06f, 0.96f) : new Vector4(0.92f, 0.58f, 0.08f, 0.34f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, isLight ? new Vector4(0.88f, 0.56f, 0.10f, 1.00f) : new Vector4(0.98f, 0.68f, 0.14f, 0.52f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  isLight ? new Vector4(0.70f, 0.40f, 0.04f, 1.00f) : new Vector4(0.86f, 0.52f, 0.06f, 0.65f));
        ImGui.PushStyleColor(ImGuiCol.Border,        isLight ? new Vector4(0.68f, 0.38f, 0.04f, 0.85f) : new Vector4(1.00f, 0.78f, 0.24f, 0.75f));
        ImGui.PushStyleColor(ImGuiCol.Text,          isLight ? new Vector4(1.00f, 1.00f, 1.00f, 1.00f) : new Vector4(1.00f, 0.95f, 0.82f, 1.00f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1.0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4.0f);
        if (ImGui.Button($"{btnLabel}##fx_upd_banner", new Vector2(btnW, 22f)))
            ExecuteOneClickShaderUpdateAndReload();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Install/update bundled shaders ({namesSummary}) and run Smart Fast Reload.");
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(5);

        ImGui.SetCursorScreenPos(new Vector2(maxPos.X - closeW - 4f, btnY));
        ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, isLight ? new Vector4(0.80f, 0.48f, 0.06f, 0.18f) : new Vector4(1f, 0.80f, 0.30f, 0.20f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  isLight ? new Vector4(0.80f, 0.48f, 0.06f, 0.30f) : new Vector4(1f, 0.80f, 0.30f, 0.32f));
        ImGui.PushStyleColor(ImGuiCol.Text,          isLight ? new Vector4(0.48f, 0.28f, 0.04f, 0.88f) : new Vector4(1f, 0.88f, 0.60f, 0.78f));
        if (ImGui.Button("x##fx_upd_dismiss", new Vector2(closeW, 22f)))
            _shaderUpdateBannerDismissed = true;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Dismiss banner for this session (you can still update anytime in Settings).");
        ImGui.PopStyleColor(4);

        // Advance cursor cleanly past the banner
        ImGui.SetCursorScreenPos(new Vector2(origin.X, maxPos.Y));
        ImGui.Dummy(new Vector2(availW, 1f));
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
            ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.38f, 0.88f, 1.00f, 1f)), "Vertical Previewer & Composition");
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
            ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.38f, 0.88f, 1.00f, 1f)), "Camera Viewfinder & Screenshot Burn-In");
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

    private void SaveFullScenePresetByKey(string relativeKey)
    {
        int slash = relativeKey.LastIndexOf('/');
        if (slash > 0)
            SaveFullScenePreset(relativeKey[(slash + 1)..], relativeKey[..slash]);
        else
            SaveFullScenePreset(relativeKey, null);
    }

    private void SaveFullScenePreset(string rawName, string? groupName = null)
    {
        try
        {
            if (!UserPresetStore.TryResolveSavePath(_scenePresetDir, groupName, rawName, "Lumia_Scene",
                out string path, out string safeGroup, out string safeName))
            {
                _sceneToast = "Invalid scene preset or group name.";
                return;
            }
            if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                cPos = Vector3.Zero;
                cFwd = Vector3.UnitZ;
            }
            FullScenePresetDto.SaveToFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState,
                _config.ViewfinderEnabled, CaptureViewfinderPreset(),
                _config.StickersEnabled, CaptureStickersPreset());
            _lastLoadedSceneName = string.IsNullOrEmpty(safeGroup) ? safeName : $"{safeGroup}/{safeName}";
            RefreshScenePresetList();
            _sceneToast = $"Saved full scene: {_lastLoadedSceneName}.json";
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
        if (FullScenePresetDto.LoadFromFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd, _stageDepthState, _particlesState,
            ApplyViewfinderPreset, ApplyStickersPreset))
        {
            _lastLoadedSceneName = UserPresetStore.GetRelativeKey(_scenePresetDir, path);
            _sceneToast = $"Loaded full scene: {_lastLoadedSceneName}";
        }
        else
            _sceneToast = "Failed to load full scene preset.";
    }

    private ViewfinderPresetDto CaptureViewfinderPreset() => new()
    {
        GposeOnly = _config.ViewfinderGposeOnly,
        Style = _config.ViewfinderStyle,
        CaptureMode = _config.ViewfinderMode,
        Opacity = _config.ViewfinderOpacity,
        Scale = _config.ViewfinderScale,
        ShowGrid = _config.ViewfinderShowGrid,
        ShowFocusBox = _config.ViewfinderShowFocusBox,
        ShowHorizon = _config.ViewfinderShowHorizon,
        ShowTelemetry = _config.ViewfinderShowTelemetry,
        ShowDateStamp = _config.ViewfinderShowDateStamp,
        CinemaMatte = _config.ViewfinderCinemaMatte,
        CustomCameraLabel = _config.ViewfinderCustomCameraLabel,
        LiveViewers = _config.ViewfinderLiveViewers,
        LiveLikes = _config.ViewfinderLiveLikes,
        LiveAvatarFile = _config.ViewfinderLiveAvatarFile,
        LiveAvatarCropZoom = _config.ViewfinderLiveAvatarCropZoom,
        LiveAvatarCropOffsetX = _config.ViewfinderLiveAvatarCropOffsetX,
        LiveAvatarCropOffsetY = _config.ViewfinderLiveAvatarCropOffsetY,
        LiveMaxComments = _config.ViewfinderLiveMaxComments,
        LiveComments = (_config.ViewfinderLiveComments ?? []).Take(10).Select(c => c.Clone()).ToList(),
        SocialCaption = _config.ViewfinderSocialCaption,
        SocialAudio = _config.ViewfinderSocialAudio,
        SocialComments = _config.ViewfinderSocialComments,
        SocialBookmarks = _config.ViewfinderSocialBookmarks,
        SocialShares = _config.ViewfinderSocialShares,
    };

    private void ApplyViewfinderPreset(bool enabled, ViewfinderPresetDto v)
    {
        _config.ViewfinderEnabled = enabled;
        _config.ViewfinderGposeOnly = v.GposeOnly;
        _config.ViewfinderStyle = v.Style;
        _config.ViewfinderMode = v.CaptureMode;
        _config.ViewfinderOpacity = v.Opacity;
        _config.ViewfinderScale = v.Scale;
        _config.ViewfinderShowGrid = v.ShowGrid;
        _config.ViewfinderShowFocusBox = v.ShowFocusBox;
        _config.ViewfinderShowHorizon = v.ShowHorizon;
        _config.ViewfinderShowTelemetry = v.ShowTelemetry;
        _config.ViewfinderShowDateStamp = v.ShowDateStamp;
        _config.ViewfinderCinemaMatte = v.CinemaMatte;
        _config.ViewfinderCustomCameraLabel = v.CustomCameraLabel;
        _config.ViewfinderLiveViewers = v.LiveViewers;
        _config.ViewfinderLiveLikes = v.LiveLikes;
        _config.ViewfinderLiveAvatarFile = v.LiveAvatarFile;
        _config.ViewfinderLiveAvatarCropZoom = v.LiveAvatarCropZoom;
        _config.ViewfinderLiveAvatarCropOffsetX = v.LiveAvatarCropOffsetX;
        _config.ViewfinderLiveAvatarCropOffsetY = v.LiveAvatarCropOffsetY;
        _config.ViewfinderLiveMaxComments = v.LiveMaxComments;
        if (v.LiveComments != null)
            _config.ViewfinderLiveComments = v.LiveComments.Take(10).Select(c => c.Clone()).ToList();
        _config.ViewfinderSocialCaption = v.SocialCaption;
        _config.ViewfinderSocialAudio = v.SocialAudio;
        _config.ViewfinderSocialComments = v.SocialComments;
        _config.ViewfinderSocialBookmarks = v.SocialBookmarks;
        _config.ViewfinderSocialShares = v.SocialShares;
        SaveConfig();
    }

    private StickersPresetDto CaptureStickersPreset() => new()
    {
        GposeOnly = _config.StickersGposeOnly,
        AboveViewfinder = _config.StickersAboveViewfinder,
        Layers = (_config.StickerLayers ?? []).Select(l => new StickerLayerPresetDto
        {
            Enabled = l.Enabled,
            FileName = l.FileName,
            PosX = l.PosX,
            PosY = l.PosY,
            Scale = l.Scale,
            Opacity = l.Opacity,
            RotationDeg = l.RotationDeg,
        }).ToList(),
    };

    private void ApplyStickersPreset(bool enabled, StickersPresetDto s)
    {
        _config.StickersEnabled = enabled;
        _config.StickersGposeOnly = s.GposeOnly;
        _config.StickersAboveViewfinder = s.AboveViewfinder;
        _config.StickerLayers = s.Layers.Select(l => new StickerLayerConfig
        {
            Enabled = l.Enabled,
            FileName = l.FileName,
            PosX = l.PosX,
            PosY = l.PosY,
            Scale = l.Scale,
            Opacity = l.Opacity,
            RotationDeg = l.RotationDeg,
        }).ToList();
        SaveConfig();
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

    private static readonly string MainWindowTitle = $"Lumia Studio v{GetCurrentPluginVersion()}###LumiaStudio";

    private static string GetCurrentPluginVersion()
        => typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private bool HasUnreadPatchNotes()
        => !string.Equals(_config.LastSeenPatchNotesVersion, GetCurrentPluginVersion(), StringComparison.OrdinalIgnoreCase);

    private void RefreshScenePresetList()
    {
        _sceneStore = UserPresetStore.Scan(_scenePresetDir);
        _sceneFiles = _sceneStore.Entries.Select(e => e.FullPath).ToArray();
        _sceneSelection.Prune(_sceneStore.Entries.Select(e => e.RelativeKey));
    }
}
