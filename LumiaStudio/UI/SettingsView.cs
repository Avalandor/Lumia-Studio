using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Dedicated Studio Settings workspace (Automation, UI & Gizmo, Defaults, Bridge Diagnostics & Maintenance).
/// </summary>
public sealed class SettingsView
{
    private static readonly string[] StartupWorkspaceOptions =
    [
        "Studio Hub (Default)",
        "Lighting & GI",
        "Camera & Color",
        "Remember Last Opened Tab",
    ];

    private static readonly string[] SpawnAnchorOptions =
    [
        "Camera Focus (Recommended for Brio/Ktisis)",
        "Selected Target",
        "Local Player",
    ];

    private double _confirmResetUntil = 0;
    private string _toast = string.Empty;
    private string _shaderTargetDir = string.Empty;
    private bool   _shaderTargetInit = false;
    private string _presetTargetDir = string.Empty;
    private bool   _presetTargetInit = false;
    private bool   _forceOverwriteModified = false;
    private string _lastReloadNoteShown = string.Empty;
    private bool   _prevNeedsSetupAttention = false;
    private int    _themeTab = -1; // -1=auto, 0=Dark, 1=Light, 2=My Themes

    public void OpenSetupTab() => _activeSubTab = 0;
    private int    _activeSubTab = 0; // 0=Setup & Shaders, 1=General & UI, 2=Engine v2.0, 3=Diagnostics & System

    private static readonly string[] SubTabNames =
    [
        "Setup & Shaders",
        "General & UI",
        "Engine v2.0",
        "Diagnostics & System",
    ];

    public void DrawWorkspace(
        StudioConfig cfg,
        Action saveConfig,
        Action applyRuntimeUiSettings,
        Action applyModuleDefaultsNow,
        Action drawUnifiedStatusBar,
        Action enableAllShaders,
        Func<bool, string> reloadReshade,
        bool canReloadReshade,
        bool isReloadingReshade,
        string reloadStatusNote,
        SharedCameraTracker cam,
        EmbeddedBridgeLoader bridgeLoader,
        ShaderInstaller shaderInstaller,
        VerticalPreviewerOverlay verticalPreviewer,
        uint bridgeVersion,
        ShaderConnectionStatus lightStatus,
        ColorConnectionStatus colorStatus,
        ColorConnectionStatus opticsStatus,
        ShaderConnectionStatus ssgiStatus,
        ShaderConnectionStatus godRaysStatus,
        bool godRaysHasUniforms,
        ShaderConnectionStatus vertPrevStatus,
        Action enableVertPrevShader,
        string[] sceneFiles,
        string configRoot,
        string scenePresetDir,
        string lightPresetDir,
        string colorPresetDir,
        EngineV2BridgeIpc? engineV2Ipc = null,
        CameraViewfinderOverlay? cameraViewfinder = null,
        bool inGpose = false,
        ShaderConnectionStatus stageDepthStatus = ShaderConnectionStatus.BridgeNotInstalled,
        ShaderConnectionStatus particlesStatus = ShaderConnectionStatus.BridgeNotInstalled,
        Func<string, string>? buildSupportReport = null,
        Action? openWelcomePopup = null,
        Action? openThemeBuilderNew = null,
        Action<CustomThemeDto>? openThemeBuilderEdit = null)
    {
        if (!_shaderTargetInit)
        {
            _shaderTargetDir = shaderInstaller.DetectedTargetDir;
            _shaderTargetInit = true;
        }
        if (!_presetTargetInit)
        {
            _presetTargetDir = shaderInstaller.DetectedPresetDir;
            _presetTargetInit = true;
        }

        if (!string.IsNullOrEmpty(reloadStatusNote) && reloadStatusNote != _lastReloadNoteShown)
        {
            _lastReloadNoteShown = reloadStatusNote;
            _toast = reloadStatusNote;
            if (!string.IsNullOrWhiteSpace(_shaderTargetDir))
                shaderInstaller.RefreshStatuses(_shaderTargetDir);
        }
        else if (string.IsNullOrEmpty(reloadStatusNote))
        {
            _lastReloadNoteShown = string.Empty;
        }

        bool needsSetupAttention = bridgeLoader.State != BridgeHostState.Ready
                                || shaderInstaller.AnyMissingOrOutdated
                                || shaderInstaller.HasDuplicateOrMisplaced;
        if (needsSetupAttention && !_prevNeedsSetupAttention)
            _activeSubTab = 0;
        _prevNeedsSetupAttention = needsSetupAttention;

        drawUnifiedStatusBar();
        ImGui.Spacing();

        string tabLabel = SubTabNames[Math.Clamp(_activeSubTab, 0, SubTabNames.Length - 1)];
        int syncedFx = shaderInstaller.Statuses.Count(s => s.State == ShaderInstallState.UpToDate);
        int totalFx  = Math.Max(1, shaderInstaller.Statuses.Count);
        ImGui.TextDisabled($"Tab: {tabLabel}  |  Core Shaders: {syncedFx}/{totalFx}");

        _activeSubTab = StudioIconButtons.DrawSettingsTabBar(_activeSubTab, needsSetupAttention);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (!StudioTheme.BeginScrollChild("##StudioSettingsScroll", Vector2.Zero))
        {
            ImGui.EndChild();
            return;
        }

        Vector4 hdrCyan  = StudioTheme.AccentSettings;
        Vector4 hdrAmber = StudioTheme.AccentLighting;
        Vector4 hdrMint  = StudioTheme.AccentColor;
        Vector4 colGreen = StudioTheme.StatusGreen;
        Vector4 colAmber = StudioTheme.StatusAmber;
        Vector4 colRed   = StudioTheme.StatusRed;
        bool dirty = false;

        // ====================================================================
        //  SUB-TAB 0: SETUP & SHADERS (BRIDGE + GUIDED SHADER & PRESET SETUP)
        // ====================================================================
        if (_activeSubTab == 0 && StudioTheme.GlassCollapsingHeader("ReShade Bridge & Guided Shader Setup", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            Vector4 colG = StudioTheme.StatusGreen;
            Vector4 colA = StudioTheme.StatusAmber;
            Vector4 colR = StudioTheme.StatusRed;

            ImGui.TextColored(hdrCyan, "Embedded Bridge Auto-Loader:");
            (string bLabel, Vector4 bCol) = bridgeLoader.State switch
            {
                BridgeHostState.Ready                   => ($"Active ({EmbeddedBridgeLoader.FormatVersion(bridgeLoader.EmbeddedBridgeVersion)} — auto-loaded from plugin folder)", colG),
                BridgeHostState.UsingLegacyManualBridge => ("Active via Legacy Manual Bridge in game\\", colA),
                BridgeHostState.NoReShade               => ("ReShade Not Detected", colR),
                BridgeHostState.NoAddonSupport          => ("ReShade Without Add-on Support (or < 6.0)", colR),
                BridgeHostState.GShadeIncompatible      => ("GShade Detected (Incompatible Add-on API)", colR),
                BridgeHostState.BundledBinaryMissing    => ("Bundled Bridge Binary Missing", colA),
                _                                       => ("Bridge Load Failed", colR),
            };
            ImGui.Bullet();
            ImGui.TextUnformatted("Status:");
            ImGui.SameLine(0, 6);
            DrawColoredStatus(bLabel, bCol);

            if (!string.IsNullOrEmpty(bridgeLoader.DetailMessage))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
                ImGui.PushTextWrapPos(0f);
                ImGui.TextUnformatted(bridgeLoader.DetailMessage);
                ImGui.PopTextWrapPos();
                ImGui.PopStyleColor();
            }

            ImGui.Spacing();
            ImGui.TextColored(hdrMint, "Opt-In Core Shaders Installer (Zero Auto-Overwrite):");

            if (!shaderInstaller.HasBundledShaders)
            {
                ImGui.TextDisabled("BundledShaders\\ folder not present in this build.");
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
                ImGui.TextUnformatted($"Path Source: {shaderInstaller.DetectionSource}");
                ImGui.PopStyleColor();

                if (shaderInstaller.CandidateDirs.Count > 1)
                {
                    int candIdx = shaderInstaller.CandidateDirs.FindIndex(d => d.Equals(_shaderTargetDir, StringComparison.OrdinalIgnoreCase));
                    if (candIdx < 0) candIdx = 0;
                    string[] cands = shaderInstaller.CandidateDirs.ToArray();
                    ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                    if (ImGui.Combo("Detected Paths", ref candIdx, cands, cands.Length))
                    {
                        _shaderTargetDir = cands[candIdx];
                        shaderInstaller.RefreshStatuses(_shaderTargetDir);
                    }
                }

                ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                if (ImGui.InputText("Destination", ref _shaderTargetDir, 512))
                    shaderInstaller.RefreshStatuses(_shaderTargetDir);

                ImGui.Spacing();
                Vector4 colVer = StudioTheme.IsLightTheme ? StudioTheme.AccentSettings : new Vector4(0.62f, 0.78f, 0.90f, 1f);
                Vector4 colDim = StudioTheme.UiTextMuted;
                foreach (var st in shaderInstaller.Statuses)
                {
                    (string tag, Vector4 tc) = st.State switch
                    {
                        ShaderInstallState.UpToDate        => ("Up-to-date", colG),
                        ShaderInstallState.UpdateAvailable => ("Update available", hdrCyan),
                        ShaderInstallState.UserModified    => ("Locally modified (protected)", colA),
                        _                                  => ("Missing", colR),
                    };

                    string verLabel = st.State switch
                    {
                        ShaderInstallState.UpToDate =>
                            !string.IsNullOrEmpty(st.BundledVersion) ? st.BundledVersion : st.InstalledVersion,
                        ShaderInstallState.UpdateAvailable =>
                            !string.IsNullOrEmpty(st.BundledVersion)
                                ? $"{(string.IsNullOrEmpty(st.InstalledVersion) ? "legacy" : st.InstalledVersion)} -> {st.BundledVersion}"
                                : st.InstalledVersion,
                        ShaderInstallState.Missing =>
                            !string.IsNullOrEmpty(st.BundledVersion) ? $"(bundled {st.BundledVersion})" : string.Empty,
                        ShaderInstallState.UserModified =>
                            (!string.IsNullOrEmpty(st.InstalledVersion), !string.IsNullOrEmpty(st.BundledVersion)) switch
                            {
                                (true, true)   => $"{st.InstalledVersion} (bundled {st.BundledVersion})",
                                (false, true)  => $"custom (bundled {st.BundledVersion})",
                                (true, false)  => st.InstalledVersion,
                                _              => string.Empty,
                            },
                        _ => string.Empty,
                    };

                    ImGui.Bullet();
                    ImGui.TextUnformatted(st.FileName);
                    if (!string.IsNullOrEmpty(verLabel))
                    {
                        ImGui.SameLine(0, 6);
                        DrawColoredStatus(verLabel, st.State == ShaderInstallState.UpToDate ? colVer : colDim);
                    }
                    ImGui.SameLine(0, 8);
                    DrawColoredStatus(tag, tc);
                }

                ImGui.Spacing();
                bool isForbiddenGShade = ShaderInstaller.IsManagedGShadePath(_shaderTargetDir);
                if (isForbiddenGShade)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, colR);
                    ImGui.TextWrapped("Blocked: Custom shaders must NOT be installed into gshade-shaders. Choose 'GShade Custom Shaders\\Shaders' or 'reshade-shaders\\Shaders'.");
                    ImGui.PopStyleColor();
                    ImGui.Spacing();
                }

                if (shaderInstaller.MisplacedGShadeDirs.Count > 0)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, colR);
                    ImGui.TextWrapped("Warning: Lumia .fx files were found inside GShade's managed 'gshade-shaders' folder (causes duplicate shaders / black screen). Please remove them from:");
                    ImGui.PopStyleColor();
                    for (int i = 0; i < shaderInstaller.MisplacedGShadeDirs.Count; i++)
                    {
                        string badDir = shaderInstaller.MisplacedGShadeDirs[i];
                        ImGui.Bullet();
                        ImGui.TextColored(colA, badDir);
                        ImGui.SameLine(0, 6);
                        if (ImGui.SmallButton($"Open##bad_gs_{i}"))
                            OpenFolder(badDir, createIfMissing: false);
                    }
                    ImGui.Spacing();
                }
                else if (shaderInstaller.DuplicateShaderWarnings.Count > 0)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, colA);
                    ImGui.TextWrapped($"Warning: Duplicate Lumia shaders detected in EffectSearchPaths ({string.Join(", ", shaderInstaller.DuplicateShaderWarnings)}). Keep only 1 copy per .fx file to prevent conflicts:");
                    ImGui.PopStyleColor();
                    for (int i = 0; i < shaderInstaller.DuplicateExtraDirs.Count; i++)
                    {
                        string dupDir = shaderInstaller.DuplicateExtraDirs[i];
                        ImGui.Bullet();
                        ImGui.TextUnformatted(dupDir);
                        ImGui.SameLine(0, 6);
                        if (ImGui.SmallButton($"Open##dup_dir_{i}"))
                            OpenFolder(dupDir, createIfMissing: false);
                    }
                    ImGui.Spacing();
                }

                ImGui.Checkbox("Force overwrite locally modified files", ref _forceOverwriteModified);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Unchecked (Default): files you edited manually are NEVER overwritten.\nChecked: replaces all 6 core shaders / base presets with the version shipped in this plugin.");

                ImGui.BeginDisabled(isForbiddenGShade);
                if (ImGui.Button("Install / Update Core Shaders"))
                {
                    var res = shaderInstaller.InstallOrUpdate(_shaderTargetDir, _forceOverwriteModified);
                    _toast = res.Message;
                }
                ImGui.EndDisabled();
                ImGui.SameLine(0, 6);
                bool bridgeSupportsReload = bridgeVersion >= 10000u;
                bool bridgeFastReload = bridgeVersion >= 10000u;
                ImGui.BeginDisabled(!canReloadReshade || isReloadingReshade);
                if (ImGui.Button(isReloadingReshade ? "Reloading..." : "Reload ReShade"))
                    _toast = reloadReshade(ImGui.GetIO().KeyShift);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    ImGui.SetTooltip(isReloadingReshade
                        ? "Reloading ReShade / GShade effects..."
                        : !bridgeSupportsReload
                            ? $"Requires Bridge v1.0.0+ (currently {EmbeddedBridgeLoader.FormatVersion(bridgeVersion)}).\nRestart FFXIV once to activate 1-click ReShade reload."
                            : !canReloadReshade
                                ? "Cooldown active — please wait a moment before reloading again."
                                : bridgeFastReload
                                    ? "Click: Smart Fast Reload (recompiles only Lumia shaders, keeping 100+ other shaders cached)\nShift+Click: Full Reload all ReShade / GShade shaders"
                                    : "Full Reload ReShade / GShade shaders.\nRestart FFXIV once to activate Bridge v1.3.2 Smart Fast Reload.");
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Re-Scan"))
                {
                    shaderInstaller.DetectSearchPaths(bridgeLoader.ReShadeBasePath);
                    if (string.IsNullOrWhiteSpace(_shaderTargetDir) || ShaderInstaller.IsManagedGShadePath(_shaderTargetDir))
                        _shaderTargetDir = shaderInstaller.DetectedTargetDir;
                    shaderInstaller.RefreshStatuses(_shaderTargetDir);

                    shaderInstaller.DetectPresetDirs(bridgeLoader.ReShadeBasePath);
                    if (string.IsNullOrWhiteSpace(_presetTargetDir) || ShaderInstaller.IsManagedGShadePath(_presetTargetDir))
                        _presetTargetDir = shaderInstaller.DetectedPresetDir;
                    shaderInstaller.RefreshPresetStatuses(_presetTargetDir);

                    _toast = "Re-scanned ReShade shader & preset folders.";
                }
                if (ImGui.Button("Open Target Folder"))
                    OpenFolder(_shaderTargetDir, createIfMissing: false);
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Open Bundled Shaders"))
                    OpenFolder(shaderInstaller.BundledDir, createIfMissing: false);
            }

            if (shaderInstaller.HasBundledPresets)
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
                ImGui.TextColored(hdrCyan, "Master Base ReShade Presets (Pre-Sorted Pipeline Order):");
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
                ImGui.TextUnformatted($"Preset Source: {shaderInstaller.PresetDetectionSource}");
                ImGui.PopStyleColor();

                if (shaderInstaller.CandidatePresetDirs.Count > 1)
                {
                    int pIdx = shaderInstaller.CandidatePresetDirs.FindIndex(d => d.Equals(_presetTargetDir, StringComparison.OrdinalIgnoreCase));
                    if (pIdx < 0) pIdx = 0;
                    string[] pCands = shaderInstaller.CandidatePresetDirs.ToArray();
                    ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                    if (ImGui.Combo("Preset Paths", ref pIdx, pCands, pCands.Length))
                    {
                        _presetTargetDir = pCands[pIdx];
                        shaderInstaller.RefreshPresetStatuses(_presetTargetDir);
                    }
                }

                ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                if (ImGui.InputText("Preset Folder", ref _presetTargetDir, 512))
                    shaderInstaller.RefreshPresetStatuses(_presetTargetDir);

                ImGui.Spacing();
                foreach (var pst in shaderInstaller.PresetStatuses)
                {
                    (string tag, Vector4 tc) = pst.State switch
                    {
                        ShaderInstallState.UpToDate        => ("Up-to-date", colG),
                        ShaderInstallState.UpdateAvailable => ("Update available", hdrCyan),
                        ShaderInstallState.UserModified    => ("Locally modified (protected)", colA),
                        _                                  => ("Missing", colR),
                    };
                    ImGui.Bullet();
                    ImGui.TextUnformatted(pst.FileName);
                    ImGui.SameLine(0, 8);
                    DrawColoredStatus(tag, tc);
                }

                ImGui.Spacing();
                bool isForbiddenPresetGShade = ShaderInstaller.IsManagedGShadePath(_presetTargetDir);
                ImGui.BeginDisabled(isForbiddenPresetGShade);
                if (ImGui.Button("Install / Update Master Preset"))
                {
                    var res = shaderInstaller.InstallOrUpdatePresets(_presetTargetDir, _forceOverwriteModified);
                    _toast = res.Message;
                }
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Copies LumiaStudio_Master.ini with all 8 core shaders pre-arranged in the optimal ReShade pipeline order for both GPose & Gameplay.");
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Open Preset Folder"))
                    OpenFolder(_presetTargetDir, createIfMissing: false);
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Open Bundled Presets"))
                    OpenFolder(shaderInstaller.BundledPresetDir, createIfMissing: false);
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  SUB-TAB 1: GENERAL & UI (AUTOMATION, INTERFACE & DEFAULT GUARDS)
        // ====================================================================
        if (_activeSubTab == 1)
        {
        if (StudioTheme.GlassCollapsingHeader("Startup & GPose Automation", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            bool autoOpen = cfg.AutoOpenInGpose;
            if (ImGui.Checkbox("Auto-Open Lumia Studio when entering /gpose", ref autoOpen))
            {
                cfg.AutoOpenInGpose = autoOpen;
                dirty = true;
            }

            bool autoClose = cfg.AutoCloseOnExitGpose;
            if (ImGui.Checkbox("Auto-Close Lumia Studio when exiting /gpose", ref autoClose))
            {
                cfg.AutoCloseOnExitGpose = autoClose;
                dirty = true;
            }

            bool rememberStates = cfg.RememberModuleStates;
            if (ImGui.Checkbox("Remember module ON/OFF & GPose-Only states across sessions", ref rememberStates))
            {
                cfg.RememberModuleStates = rememberStates;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Restores your Light, SSGI, DoF, and Color toggles automatically when you relaunch FFXIV.");

            ImGui.Spacing();
            int startWs = Math.Clamp(cfg.StartupWorkspace, 0, StartupWorkspaceOptions.Length - 1);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Startup Workspace", ref startWs, StartupWorkspaceOptions, StartupWorkspaceOptions.Length))
            {
                cfg.StartupWorkspace = startWs;
                dirty = true;
            }

            // Auto-Load Full-Scene Presets (Gameplay & GPose)
            string[] presetNames = BuildPresetComboList(sceneFiles, scenePresetDir);

            int gpIdx = FindPresetIndex(presetNames, cfg.AutoLoadGameplayPreset);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Auto-Load Full Scene (Startup)", ref gpIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGameplayPreset = gpIdx == 0 ? string.Empty : presetNames[gpIdx];
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset once when Lumia Studio starts.");

            int gposeIdx = FindPresetIndex(presetNames, cfg.AutoLoadGposePreset);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Auto-Load Full Scene (Enter GPose)", ref gposeIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGposePreset = gposeIdx == 0 ? string.Empty : presetNames[gposeIdx];
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset whenever you enter /gpose.");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  2. INTERFACE & 3D GIZMO
        // ====================================================================
        if (StudioTheme.GlassCollapsingHeader("Interface & 3D Gizmo", hdrMint, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            // --- Studio UI Color Theme (Categorized Dark / Light / My Themes Filter Tabs) ---
            float themeAvailW = MathF.Max(220f, ImGui.GetContentRegionAvail().X - 4f);
            var palettes = StudioTheme.Palettes;
            cfg.CustomThemes ??= [];
            int darkCount = 0;
            int lightCount = 0;
            for (int i = 0; i < palettes.Length; i++)
            {
                if (palettes[i].IsLight) lightCount++;
                else darkCount++;
            }
            int myCount = cfg.CustomThemes.Count;

            if (_themeTab < 0)
                _themeTab = StudioTheme.HasActiveCustomTheme ? 2 : (StudioTheme.ActivePalette.IsLight ? 1 : 0);

            // Header row: "Studio UI Theme" on left, [Dark (N)] [Light (M)] [My (K)] filter pills on right
            float hdrRowY = ImGui.GetCursorPosY();
            float hdrStartX = ImGui.GetCursorPosX();
            ImGui.SetCursorPosY(hdrRowY + 2f);
            ImGui.TextColored(StudioTheme.AccentSettings, "Studio UI Theme");

            string darkLbl  = $"Dark ({darkCount})";
            string lightLbl = $"Light ({lightCount})";
            string myLbl    = $"My Theme ({myCount})";
            float darkPillW  = MathF.Max(60f, ImGui.CalcTextSize(darkLbl).X + 16f);
            float lightPillW = MathF.Max(60f, ImGui.CalcTextSize(lightLbl).X + 16f);
            float myPillW    = MathF.Max(78f, ImGui.CalcTextSize(myLbl).X + 16f);
            const float fGap = 4f;
            float totalPillsW = darkPillW + lightPillW + myPillW + fGap * 2f;
            float rightTabsX = hdrStartX + themeAvailW - totalPillsW;
            if (rightTabsX > hdrStartX + 106f)
            {
                ImGui.SetCursorPos(new Vector2(rightTabsX, hdrRowY));
            }
            else
            {
                ImGui.SameLine(0, 6f);
                ImGui.SetCursorPosY(hdrRowY);
            }

            if (StudioTheme.DrawOptionPill("##theme_flt_dark", darkLbl, new Vector2(darkPillW, 21f), _themeTab == 0, StudioTheme.AccentSettings, "Show Dark Themes"))
                _themeTab = 0;
            ImGui.SameLine(0, fGap);
            if (StudioTheme.DrawOptionPill("##theme_flt_light", lightLbl, new Vector2(lightPillW, 21f), _themeTab == 1, StudioTheme.StatusAmber, "Show Light Themes"))
                _themeTab = 1;
            ImGui.SameLine(0, fGap);
            if (StudioTheme.DrawOptionPill("##theme_flt_my", myLbl, new Vector2(myPillW, 21f), _themeTab == 2, StudioTheme.StatusGreen, "Show your custom saved themes & Theme Builder"))
                _themeTab = 2;

            ImGui.SetCursorPos(new Vector2(hdrStartX, hdrRowY + 26f));

            const float swGap = 5f;
            if (_themeTab == 2)
            {
                // --- My Themes Tab (Opsi 2: 2-Col Action Cards with inline Edit & Delete + Share Code) ---
                if (cfg.CustomThemes.Count == 0)
                {
                    var emptyDl = ImGui.GetWindowDrawList();
                    Vector2 e0 = ImGui.GetCursorScreenPos();
                    const float emptyH = 74f;
                    Vector2 e1 = e0 + new Vector2(themeAvailW, emptyH);
                    var p = StudioTheme.ActivePalette;
                    emptyDl.AddRectFilled(e0, e1, ImGui.ColorConvertFloat4ToU32(new Vector4(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.45f)), 6f);
                    emptyDl.AddRect(e0, e1, ImGui.ColorConvertFloat4ToU32(new Vector4(p.Border.X, p.Border.Y, p.Border.Z, 0.40f)), 6f);

                    ImGui.SetCursorScreenPos(e0 + new Vector2(10f, 10f));
                    ImGui.TextDisabled("No custom themes yet — craft one from 2 colors or import a friend's share code!");

                    float halfActW = MathF.Floor((themeAvailW - 20f - swGap) * 0.5f);
                    ImGui.SetCursorScreenPos(e0 + new Vector2(10f, 38f));
                    if (StudioTheme.DrawOptionPill("##my_theme_new_empty", "+ Create Custom Theme", new Vector2(halfActW, 25f), true, StudioTheme.ActiveAccent, "Open Theme Builder to create a custom theme."))
                        openThemeBuilderNew?.Invoke();
                    ImGui.SameLine(0, swGap);
                    if (StudioTheme.DrawOptionPill("##my_theme_imp_empty", "Import Share Code", new Vector2(themeAvailW - 20f - halfActW - swGap, 25f), false, StudioTheme.ActiveAccent, "Import a LUMIATHEME1 share code or JSON from your clipboard."))
                    {
                        if (TryImportCustomThemeFromClipboard(cfg, out string impMsg))
                            dirty = true;
                        _toast = impMsg;
                    }
                    ImGui.SetCursorScreenPos(new Vector2(e0.X, e1.Y + 4f));
                    ImGui.Dummy(new Vector2(themeAvailW, 1f));
                }
                else
                {
                    const int myCols = 2;
                    const float myH = 30f;
                    bool myNeedsScroll = cfg.CustomThemes.Count > 6;
                    int deleteIdx = -1;

                    bool myGridOpen = !myNeedsScroll || ImGui.BeginChild("##ui_my_theme_scroll", new Vector2(themeAvailW, myH * 3f + swGap * 2f + 16f), true);
                    if (myGridOpen)
                    {
                        float myAvailW = myNeedsScroll ? MathF.Max(160f, ImGui.GetContentRegionAvail().X - 2f) : themeAvailW;
                        float cardW = MathF.Max(110f, MathF.Floor((myAvailW - swGap * (myCols - 1)) / myCols));
                        var myDl = ImGui.GetWindowDrawList();
                        for (int i = 0; i < cfg.CustomThemes.Count; i++)
                        {
                            var dto = cfg.CustomThemes[i];
                            var pal = StudioTheme.FromCustomDto(dto);
                            if (i % myCols != 0) ImGui.SameLine(0, swGap);

                            bool selected = StudioTheme.HasActiveCustomTheme
                                && string.Equals(cfg.ActiveCustomThemeName, dto.Name, StringComparison.OrdinalIgnoreCase);

                            Vector2 p0 = ImGui.GetCursorScreenPos();
                            Vector2 p1 = p0 + new Vector2(cardW, myH);

                            const float delW = 20f;
                            const float editW = 34f;
                            const float btnPad = 3f;
                            float mainW = MathF.Max(48f, cardW - editW - delW - btnPad * 3f);

                            bool clicked = ImGui.InvisibleButton($"##my_theme_{i}", new Vector2(mainW, myH));
                            bool hov = ImGui.IsItemHovered();
                            bool held = ImGui.IsItemActive();

                            StudioTheme.DrawGlassCardBackground(myDl, p0, p1, pal.AccentHub, 5.5f, selected, hov, held, respectUnifiedAccent: false);

                            // Mini split swatch preview
                            Vector2 s0 = p0 + new Vector2(6f, 8f);
                            Vector2 s1 = s0 + new Vector2(14f, 14f);
                            myDl.AddRectFilled(s0, s1, ImGui.ColorConvertFloat4ToU32(new Vector4(pal.WinBg.X, pal.WinBg.Y, pal.WinBg.Z, 1f)), 3.5f);
                            myDl.AddRectFilled(s0 + new Vector2(7f, 7f), s1, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 2.5f);
                            myDl.AddRect(s0, s1, ImGui.ColorConvertFloat4ToU32(pal.IsLight
                                ? new Vector4(0.12f, 0.18f, 0.29f, 0.30f)
                                : new Vector4(1f, 1f, 1f, 0.28f)), 3.5f);

                            Vector4 lblCol = selected ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.Text;
                            Vector2 ts = ImGui.CalcTextSize(pal.Name);
                            float txtX = s1.X + 6f;
                            myDl.PushClipRect(new Vector2(txtX, p0.Y), new Vector2(p0.X + mainW - 2f, p1.Y), true);
                            myDl.AddText(new Vector2(txtX, p0.Y + (myH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(lblCol), pal.Name);
                            myDl.PopClipRect();

                            if (hov)
                                ImGui.SetTooltip($"{pal.Name} ({(pal.IsLight ? "Light" : "Dark")} Custom)\nLeft-Click: Apply · Right-Click: Share / Edit / Delete");

                            if (clicked && !selected)
                            {
                                cfg.ActiveCustomThemeName = dto.Name;
                                StudioTheme.ApplyConfig(cfg);
                                dirty = true;
                            }

                            if (ImGui.BeginPopupContextItem($"##my_theme_ctx_{i}"))
                            {
                                if (ImGui.MenuItem("Edit in Theme Builder"))
                                    openThemeBuilderEdit?.Invoke(dto);
                                if (ImGui.MenuItem("Copy Share Code (Discord)"))
                                {
                                    ImGui.SetClipboardText(ThemeBuilderView.EncodeShareCode(dto));
                                    _toast = $"Copied share code for '{dto.Name}'.";
                                }
                                ImGui.Separator();
                                if (ImGui.MenuItem("Delete Theme"))
                                    deleteIdx = i;
                                ImGui.EndPopup();
                            }

                            // Inline Edit & Delete buttons on right edge of card
                            float btnY = p0.Y + (myH - 20f) * 0.5f;
                            ImGui.SetCursorScreenPos(new Vector2(p1.X - delW - editW - btnPad * 2f, btnY));
                            if (ImGui.SmallButton($"Edit##my_ed_{i}"))
                                openThemeBuilderEdit?.Invoke(dto);
                            if (ImGui.IsItemHovered())
                                ImGui.SetTooltip($"Edit '{dto.Name}' in Theme Builder");

                            ImGui.SetCursorScreenPos(new Vector2(p1.X - delW - btnPad, btnY));
                            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusRed);
                            if (ImGui.SmallButton($"X##my_del_{i}"))
                                deleteIdx = i;
                            ImGui.PopStyleColor();
                            if (ImGui.IsItemHovered())
                                ImGui.SetTooltip($"Delete '{dto.Name}'");

                            // Restore ImGui cursor to right edge of card for clean SameLine/next-row layout
                            ImGui.SetCursorScreenPos(p0);
                            ImGui.Dummy(new Vector2(cardW, myH));
                        }
                    }
                    if (myNeedsScroll) ImGui.EndChild();

                    if (deleteIdx >= 0 && deleteIdx < cfg.CustomThemes.Count)
                    {
                        string removedName = cfg.CustomThemes[deleteIdx].Name;
                        cfg.CustomThemes.RemoveAt(deleteIdx);
                        if (string.Equals(cfg.ActiveCustomThemeName, removedName, StringComparison.OrdinalIgnoreCase))
                            cfg.ActiveCustomThemeName = string.Empty;
                        StudioTheme.ApplyConfig(cfg);
                        dirty = true;
                        _toast = $"Deleted custom theme '{removedName}'.";
                    }

                    ImGui.Spacing();
                    float halfActW = MathF.Floor((themeAvailW - swGap) * 0.5f);
                    if (StudioTheme.DrawOptionPill("##my_theme_new", "+ Theme Builder", new Vector2(halfActW, 24f), StudioTheme.HasPreviewPalette, StudioTheme.ActiveAccent, "Open Theme Builder to create a new custom theme (/lumia themebuilder)."))
                        openThemeBuilderNew?.Invoke();
                    ImGui.SameLine(0, swGap);
                    if (StudioTheme.DrawOptionPill("##my_theme_imp", "Import Share Code", new Vector2(themeAvailW - halfActW - swGap, 24f), false, StudioTheme.ActiveAccent, "Import a LUMIATHEME1 share code or JSON from clipboard."))
                    {
                        if (TryImportCustomThemeFromClipboard(cfg, out string impMsg))
                            dirty = true;
                        _toast = impMsg;
                    }
                }
            }
            else
            {
                bool showLight = _themeTab == 1;
                const int cols = 3;
                const float swH = 26f;
                int filteredCount = showLight ? lightCount : darkCount;
                bool needsScroll = filteredCount > 9;

                bool gridOpen = !needsScroll || ImGui.BeginChild("##ui_theme_scroll", new Vector2(themeAvailW, swH * 3f + swGap * 2f + 16f), true);
                if (gridOpen)
                {
                    float gridAvailW = needsScroll ? MathF.Max(180f, ImGui.GetContentRegionAvail().X - 2f) : themeAvailW;
                    float swW = MathF.Max(72f, MathF.Floor((gridAvailW - swGap * (cols - 1)) / cols));
                    var gridDl = ImGui.GetWindowDrawList();
                    int shownIdx = 0;
                    for (int i = 0; i < palettes.Length; i++)
                    {
                        var pal = palettes[i];
                        if (pal.IsLight != showLight) continue;

                        if (shownIdx % cols != 0) ImGui.SameLine(0, swGap);
                        shownIdx++;

                        bool selected = !StudioTheme.HasActiveCustomTheme && cfg.UiThemeId == i;
                        Vector2 p0 = ImGui.GetCursorScreenPos();
                        Vector2 p1 = p0 + new Vector2(swW, swH);

                        bool clicked = ImGui.InvisibleButton($"##ui_theme_{i}", new Vector2(swW, swH));
                        bool hov = ImGui.IsItemHovered();
                        bool held = ImGui.IsItemActive();

                        StudioTheme.DrawGlassCardBackground(gridDl, p0, p1, pal.AccentHub, 5.5f, selected, hov, held, respectUnifiedAccent: false);

                        // Mini split swatch preview (surface + theme primary accent corner)
                        Vector2 s0 = p0 + new Vector2(5f, 6f);
                        Vector2 s1 = s0 + new Vector2(14f, 14f);
                        gridDl.AddRectFilled(s0, s1, ImGui.ColorConvertFloat4ToU32(new Vector4(pal.WinBg.X, pal.WinBg.Y, pal.WinBg.Z, 1f)), 3.5f);
                        gridDl.AddRectFilled(s0 + new Vector2(7f, 7f), s1, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 2.5f);
                        gridDl.AddRect(s0, s1, ImGui.ColorConvertFloat4ToU32(pal.IsLight
                            ? new Vector4(0.12f, 0.18f, 0.29f, 0.30f)
                            : new Vector4(1f, 1f, 1f, 0.28f)), 3.5f);

                        Vector4 lblCol = selected ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.Text;
                        Vector2 ts = ImGui.CalcTextSize(pal.Name);
                        float txtX = s1.X + 6f;
                        gridDl.PushClipRect(new Vector2(txtX, p0.Y), new Vector2(p1.X - 4f, p1.Y), true);
                        gridDl.AddText(new Vector2(txtX, p0.Y + (swH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(lblCol), pal.Name);
                        gridDl.PopClipRect();

                        if (hov)
                            ImGui.SetTooltip($"{pal.Name} ({(pal.IsLight ? "Light" : "Dark")})");

                        if (clicked && !selected)
                        {
                            cfg.ActiveCustomThemeName = string.Empty;
                            cfg.UiThemeId = i;
                            StudioTheme.ApplyConfig(cfg);
                            dirty = true;
                        }
                    }
                }
                if (needsScroll) ImGui.EndChild();
            }

            ImGui.Spacing();

            // Accent Mode Segmented Toggle: Per-Workspace vs Single Custom Accent
            var dl = ImGui.GetWindowDrawList();
            float segW = MathF.Floor((themeAvailW - swGap) * 0.5f);
            const float segH = 24f;
            for (int m = 0; m < 2; m++)
            {
                if (m == 1) ImGui.SameLine(0, swGap);
                bool isAct = (m == 0) ? !cfg.UiUseCustomAccent : cfg.UiUseCustomAccent;
                string segLabel = m == 0 ? "Per-Workspace Accent" : "Single Custom Accent";
                Vector2 sp0 = ImGui.GetCursorScreenPos();
                Vector2 sp1 = sp0 + new Vector2(segW, segH);

                bool clicked = ImGui.InvisibleButton($"##ui_acc_mode_{m}", new Vector2(segW, segH));
                bool hov = ImGui.IsItemHovered();
                bool held = ImGui.IsItemActive();

                StudioTheme.DrawGlassCardBackground(dl, sp0, sp1, StudioTheme.ActiveAccent, 5f, isAct, hov, held);
                Vector2 ts = ImGui.CalcTextSize(segLabel);
                Vector4 fg = isAct ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.TextDisabled;
                dl.AddText(sp0 + new Vector2((segW - ts.X) * 0.5f, (segH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(fg), segLabel);

                if (clicked && !isAct)
                {
                    cfg.UiUseCustomAccent = (m == 1);
                    StudioTheme.ApplyConfig(cfg);
                    dirty = true;
                }
            }

            if (cfg.UiUseCustomAccent)
            {
                ImGui.Spacing();
                var quickAccs = StudioTheme.QuickAccents;
                for (int q = 0; q < quickAccs.Length; q++)
                {
                    if (q > 0) ImGui.SameLine(0, 6f);
                    var qa = quickAccs[q];
                    Vector2 dp0 = ImGui.GetCursorScreenPos();
                    const float dotSz = 20f;
                    bool clicked = ImGui.InvisibleButton($"##ui_qacc_{q}", new Vector2(dotSz, dotSz));
                    bool hov = ImGui.IsItemHovered();
                    bool match = MathF.Abs(cfg.UiCustomAccentR - qa.Rgb.X) < 0.03f
                              && MathF.Abs(cfg.UiCustomAccentG - qa.Rgb.Y) < 0.03f
                              && MathF.Abs(cfg.UiCustomAccentB - qa.Rgb.Z) < 0.03f;
                    Vector2 c = dp0 + new Vector2(dotSz * 0.5f, dotSz * 0.5f);
                    dl.AddCircleFilled(c, 8.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(qa.Rgb.X, qa.Rgb.Y, qa.Rgb.Z, 1f)), 20);
                    if (match || hov)
                        dl.AddCircle(c, 9.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, match ? 0.95f : 0.55f)), 20, match ? 2.0f : 1.2f);
                    if (hov)
                        ImGui.SetTooltip(qa.Name);
                    if (clicked)
                    {
                        cfg.UiCustomAccentR = qa.Rgb.X;
                        cfg.UiCustomAccentG = qa.Rgb.Y;
                        cfg.UiCustomAccentB = qa.Rgb.Z;
                        StudioTheme.ApplyConfig(cfg);
                        dirty = true;
                    }
                }

                ImGui.SameLine(0, 10f);
                var customCol = new Vector3(cfg.UiCustomAccentR, cfg.UiCustomAccentG, cfg.UiCustomAccentB);
                ImGui.SetNextItemWidth(MathF.Max(110f, ImGui.GetContentRegionAvail().X - 4f));
                if (ImGui.ColorEdit3("##ui_custom_acc", ref customCol, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.PickerHueWheel))
                {
                    cfg.UiCustomAccentR = Math.Clamp(customCol.X, 0.05f, 1f);
                    cfg.UiCustomAccentG = Math.Clamp(customCol.Y, 0.05f, 1f);
                    cfg.UiCustomAccentB = Math.Clamp(customCol.Z, 0.05f, 1f);
                    StudioTheme.ApplyConfig(cfg);
                    dirty = true;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Pick any custom accent color for Lumia Studio.");
            }

            if (_themeTab != 2 && openThemeBuilderNew != null)
            {
                ImGui.Spacing();
                if (StudioTheme.DrawOptionPill("##open_theme_builder", "Customize in Theme Builder",
                    new Vector2(themeAvailW, 23f), StudioTheme.HasPreviewPalette, StudioTheme.ActiveAccent,
                    "Open the floating Theme Builder window to create or share your own UI theme (/lumia themebuilder)."))
                {
                    openThemeBuilderNew();
                }
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            StudioTheme.DrawOrnamentSettingsPanel(cfg, ref dirty, "settings");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            float bgPct = Math.Clamp(cfg.WindowBgAlpha, 0.35f, 1.00f) * 100f;
            ImGui.SetNextItemWidth(220f);
            if (StudioTheme.SliderFloatGlass("Window Opacity", ref bgPct, 35f, 100f, "%.0f%%", hdrMint))
            {
                cfg.WindowBgAlpha = Math.Clamp(bgPct / 100f, 0.35f, 1.00f);
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lower opacity makes it easier to frame your character behind the Studio window.");

            bool keepGpose = cfg.KeepVisibleInGpose;
            if (ImGui.Checkbox("Keep Studio visible inside GPose", ref keepGpose))
            {
                cfg.KeepVisibleInGpose = keepGpose;
                applyRuntimeUiSettings();
                dirty = true;
            }

            bool hideGameUi = cfg.HideWithGameUi;
            if (ImGui.Checkbox("Hide Studio when Game UI is hidden (Scroll Lock)", ref hideGameUi))
            {
                cfg.HideWithGameUi = hideGameUi;
                applyRuntimeUiSettings();
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Recommended ON: pressing Scroll Lock cleanly hides Lumia Studio for screenshots.");

            ImGui.Spacing();
            float gzScale = Math.Clamp(cfg.GizmoScale, 0.50f, 1.75f);
            ImGui.SetNextItemWidth(220f);
            if (StudioTheme.SliderFloatGlass("3D ImGuizmo Scale", ref gzScale, 0.50f, 1.75f, "%.2fx", hdrMint))
            {
                cfg.GizmoScale = gzScale;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Adjusts the screen size of 3D light move arrows (helpful for 1080p vs 1440p / 4K monitors).");

            bool autoHideGz = cfg.AutoHideGizmosOutsideLighting;
            if (ImGui.Checkbox("Auto-hide 3D Gizmos when outside Lighting & GI tab", ref autoHideGz))
            {
                cfg.AutoHideGizmosOutsideLighting = autoHideGz;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Keeps your viewport clean while grading in Camera & Color or browsing the Hub.");

            bool snap45 = cfg.SnapRotation45;
            if (ImGui.Checkbox("Snap 3D Rotation to 45° increments (Lighting & GI)", ref snap45))
            {
                cfg.SnapRotation45 = snap45;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Applies 45° rotation snapping globally to 3D ImGuizmo, Trackball, and numeric Rotation inputs in Lighting & GI.\n(Holding Ctrl always enables temporary 45° snap even when OFF.)");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  3. DEFAULT MODULE GUARDS & WORKFLOW
        // ====================================================================
        if (StudioTheme.GlassCollapsingHeader("Default Module Guards & Workflow", hdrMint, ImGuiTreeNodeFlags.None))
        {
            ImGui.Indent(6f);

            ImGui.TextColored(hdrMint, "Default GPose-Only Guards (0% Gameplay GPU Cost):");
            bool defSsgi = cfg.DefaultSsgiGposeOnly;
            if (ImGui.Checkbox("SSGI GPose-Only##def", ref defSsgi)) { cfg.DefaultSsgiGposeOnly = defSsgi; dirty = true; }
            ImGui.SameLine(0, 12);
            bool defGodRays = cfg.DefaultGodRaysGposeOnly;
            if (ImGui.Checkbox("GodRays GPose-Only##def", ref defGodRays)) { cfg.DefaultGodRaysGposeOnly = defGodRays; dirty = true; }
            ImGui.SameLine(0, 12);
            bool defDof = cfg.DefaultDofGposeOnly;
            if (ImGui.Checkbox("DoF GPose-Only##def", ref defDof)) { cfg.DefaultDofGposeOnly = defDof; dirty = true; }
            ImGui.SameLine(0, 12);
            bool defCol = cfg.DefaultColorGposeOnly;
            if (ImGui.Checkbox("Color GPose-Only##def", ref defCol)) { cfg.DefaultColorGposeOnly = defCol; dirty = true; }

            ImGui.Spacing();
            int spawnAnchor = Math.Clamp(cfg.DefaultSpawnAnchorMode, 0, SpawnAnchorOptions.Length - 1);
            ImGui.SetNextItemWidth(280f);
            if (ImGui.Combo("Default Light Spawn Anchor", ref spawnAnchor, SpawnAnchorOptions, SpawnAnchorOptions.Length))
            {
                cfg.DefaultSpawnAnchorMode = spawnAnchor;
                dirty = true;
            }

            bool defSyncLens = cfg.DefaultAutoSyncLens;
            if (ImGui.Checkbox("Auto-Sync Sensor & Lens when changing Camera ISP (Default)", ref defSyncLens))
            {
                cfg.DefaultAutoSyncLens = defSyncLens;
                dirty = true;
            }

            bool autoEnable = cfg.AutoEnableShadersOnToggle;
            if (ImGui.Checkbox("Auto-enable ReShade shader when toggling a module ON", ref autoEnable))
            {
                cfg.AutoEnableShadersOnToggle = autoEnable;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("If a Lumia shader is currently OFF in ReShade, turning its toggle ON here will auto-enable it via Bridge.");

            ImGui.Spacing();
            if (ImGui.Button("Apply These Defaults to Current Session"))
            {
                applyModuleDefaultsNow();
                _toast = "Applied default guards & spawn anchor to current session.";
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        ImGui.TextDisabled("Tip: Frame Overlay & Vertical Previewer settings now live in Stage & Framing.");
        }

        // ====================================================================
        //  SUB-TAB 2: ENGINE v2.0 (PRE-UI, G-BUFFER PBR & PRE-TONEMAP HDR)
        // ====================================================================
        if (_activeSubTab == 2)
        {
            if (engineV2Ipc == null)
            {
                ImGui.TextDisabled("Lumia Engine v2.0 channel is unavailable.");
            }
            else if (StudioTheme.GlassCollapsingHeader("Lumia Engine v2.0 (Pre-UI, G-Buffer PBR & HDR)", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGui.Indent(6f);

                ImGui.Bullet();
                ImGui.TextUnformatted("Ch 8 Lumia Engine:");
                ImGui.SameLine(0, 5);
                if (engineV2Ipc.IsBridgeAlive)
                    ImGui.TextColored(colGreen, $"READY ({engineV2Ipc.SwapchainWidth}x{engineV2Ipc.SwapchainHeight} {EngineV2BridgeIpc.FormatDxgiName(engineV2Ipc.SwapchainFormat)})");
                else
                    ImGui.TextColored(colAmber, "Waiting for Lumia Bridge v1.0.0+ (Restart FFXIV after update)");

                ImGui.Spacing();
                bool preUi = cfg.EnableNativePreUi;
                if (ImGui.Checkbox("Enable Native Pre-UI Rendering (No FFKeepUI / REST Needed)", ref preUi))
                {
                    cfg.EnableNativePreUi = preUi;
                    dirty = true;
                    _toast = preUi
                        ? "Native Pre-UI enabled — disable FFKeepUI/FFRestoreUI in ReShade for clean UI."
                        : "Native Pre-UI disabled — returned to standard Present mode.";
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Executes all ReShade effects cleanly BEFORE FFXIV draws nameplates and 2D HUD.\nEliminates the need for FFKeepUI / FFRestoreUI or REST, with automatic safe fallback on title/loading screens.");

                ImGui.Bullet();
                ImGui.TextUnformatted("Pre-UI Engine:");
                ImGui.SameLine(0, 5);
                Vector4 preUiCol = engineV2Ipc.PreUiState switch
                {
                    EngineV2FeatureState.Active               => colGreen,
                    EngineV2FeatureState.ActiveKeepUiConflict => colAmber,
                    EngineV2FeatureState.FallbackV1           => colRed,
                    _                                         => StudioTheme.UiTextSecondary,
                };
                ImGui.TextColored(preUiCol, EngineV2BridgeIpc.FormatFeatureState(engineV2Ipc.PreUiState));

                if (engineV2Ipc.PreUiState == EngineV2FeatureState.ActiveKeepUiConflict)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, colAmber);
                    ImGui.TextWrapped("Tip: Native Pre-UI is active! Turn off FFKeepUI & FFRestoreUI in ReShade's Home tab so they don't copy/overwrite your UI unnecessarily.");
                    ImGui.PopStyleColor();
                }

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                bool gbCap = cfg.EnableGBufferCapture;
                if (ImGui.Checkbox("Enable Native G-Buffer PBR (Real Normals, Material & Albedo)", ref gbCap))
                {
                    cfg.EnableGBufferCapture = gbCap;
                    dirty = true;
                    _toast = gbCap
                        ? "Native G-Buffer PBR enabled — StudioLight & SSGI now use FFXIV's true normals, roughness, skin mask & albedo!"
                        : "Native G-Buffer PBR disabled — returned to standard depth normals (0 VRAM overhead).";
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Feeds FFXIV's true G-Buffer Normals, Roughness, Skin SSS Mask, and Unlit Albedo directly into StudioLight & SSGI.\nEliminates depth-normal artifacts on faces/hair, enables per-pixel specular on eyes/metal, and auto-falls back cleanly if disabled.");

                if (cfg.EnableGBufferCapture)
                {
                    ImGui.Indent(16f);
                    int mrtSrc = cfg.GBufferUseSecondaryMrt ? 1 : 0;
                    ImGui.SetNextItemWidth(260f);
                    if (ImGui.Combo("G-Buffer MRT Source", ref mrtSrc, "Primary MRT (#1 — Main World/Opaque)\0Secondary MRT (#2 — Overlay/Detail)\0"))
                    {
                        cfg.GBufferUseSecondaryMrt = (mrtSrc == 1);
                        dirty = true;
                    }
                    ImGui.Unindent(16f);
                }

                ImGui.Bullet();
                ImGui.TextUnformatted("G-Buffer Engine:");
                ImGui.SameLine(0, 5);
                Vector4 gbCol = engineV2Ipc.GBufferState switch
                {
                    EngineV2FeatureState.Active     => colGreen,
                    EngineV2FeatureState.FallbackV1 => colRed,
                    _                               => StudioTheme.UiTextSecondary,
                };
                ImGui.TextColored(gbCol, EngineV2BridgeIpc.FormatFeatureState(engineV2Ipc.GBufferState));

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                bool hdrCap = cfg.EnablePreTonemapHdr;
                if (ImGui.Checkbox("Enable Native Pre-Tonemap HDR (True HDR Bokeh & Highlight Recovery)", ref hdrCap))
                {
                    cfg.EnablePreTonemapHdr = hdrCap;
                    if (!hdrCap) engineV2Ipc.HdrInspectorMode = 0;
                    dirty = true;
                    _toast = hdrCap
                        ? "Native Pre-Tonemap HDR enabled — OpticsDOF & ColorStudio now receive true >1.0 linear HDR headroom!"
                        : "Native Pre-Tonemap HDR disabled — returned to standard SDR path (0 VRAM overhead).";
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Captures FFXIV's linear floating-point HDR scene buffer (HS_HDR_SCENE) BEFORE FFXIV's SDR tonemapper clips >1.0 highlights.\nUnlocks glowing physical HDR bokeh orbs in OpticsDOF (Stacked & Real-Time), true Highlight Recovery & HDR Halation in ColorStudio, while keeping StudioLight/SSGI 100% preserved.");

                if (cfg.EnablePreTonemapHdr)
                {
                    ImGui.Indent(16f);
                    int hdrSrc = cfg.HdrUsePostVfxCapture ? 1 : 0;
                    ImGui.SetNextItemWidth(285f);
                    if (ImGui.Combo("HDR Capture Point", ref hdrSrc, "Scene HDR w/ Depth (Cleanest Pre-Bloom)\0Last Scene-Res Float RT (Post-VFX)\0"))
                    {
                        cfg.HdrUsePostVfxCapture = (hdrSrc == 1);
                        dirty = true;
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Scene HDR w/ Depth: captures right after opaque lighting, sky, water & VFX finish (strictly rejects 1/2-res bloom).\nLast Scene-Res Float RT: also includes any full-res post-VFX float combine pass before tonemapping.");

                    int insp = engineV2Ipc.HdrInspectorMode;
                    ImGui.SetNextItemWidth(285f);
                    if (ImGui.Combo("Live HDR Inspector", ref insp, "Off (Normal Render)\0HDR Heatmap (>1.0 Cyan / >2.0 Gold / >4.0 Magenta)\0Raw Linear HDR Preview (AgX)\0"))
                    {
                        engineV2Ipc.HdrInspectorMode = insp;
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Visualizes live >1.0 linear HDR headroom inside Lumia_ColorStudio.fx (resets automatically on restart).");
                    ImGui.Unindent(16f);
                }

                ImGui.Bullet();
                ImGui.TextUnformatted("Pre-Tonemap HDR:");
                ImGui.SameLine(0, 5);
                Vector4 hdrCol = engineV2Ipc.PreTonemapState switch
                {
                    EngineV2FeatureState.Active     => colGreen,
                    EngineV2FeatureState.FallbackV1 => colRed,
                    _                               => StudioTheme.UiTextSecondary,
                };
                ImGui.TextColored(hdrCol, EngineV2BridgeIpc.FormatFeatureState(engineV2Ipc.PreTonemapState));

                ImGui.Unindent(6f);
                ImGui.Spacing();
            }
        }

        // ====================================================================
        //  SUB-TAB 3: DIAGNOSTICS, QUICK FOLDERS & MAINTENANCE
        // ====================================================================
        if (_activeSubTab == 3)
        {
        if (StudioTheme.GlassCollapsingHeader("Bridge Diagnostics & Quick Folders", hdrAmber, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            ImGui.TextColored(hdrCyan, "Live 8-Channel Telemetry:");

            ImGui.Bullet();
            ImGui.TextUnformatted("Bridge Add-on:");
            ImGui.SameLine(0, 5);
            if (bridgeVersion > 0)
                ImGui.TextColored(colGreen, $"v{bridgeVersion / 10000}.{(bridgeVersion / 100) % 100}.{bridgeVersion % 100}");
            else
                ImGui.TextColored(colRed, "Not Detected");

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 1 StudioLight:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(lightStatus), GetLightStatusColor(lightStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 4 SSGI:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(ssgiStatus), GetLightStatusColor(ssgiStatus, colGreen, colAmber, colRed));

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 2 ColorStudio:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatColorStatus(colorStatus), GetColorStatusColor(colorStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 3 OpticsDOF:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatColorStatus(opticsStatus), GetColorStatusColor(opticsStatus, colGreen, colAmber, colRed));

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 5 GodRays:");
            ImGui.SameLine(0, 5);
            if (godRaysStatus is ShaderConnectionStatus.ShaderEnabled or ShaderConnectionStatus.ShaderDisabled && !godRaysHasUniforms)
                DrawColoredStatus("Outdated FX (Update & Reload ReShade)", colAmber);
            else
                DrawColoredStatus(FormatLightStatus(godRaysStatus), GetLightStatusColor(godRaysStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 6 VertPreview:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(vertPrevStatus), GetLightStatusColor(vertPrevStatus, colGreen, colAmber, colRed));

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 7 StageDepth:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(stageDepthStatus), GetLightStatusColor(stageDepthStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 9 Particles:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(particlesStatus), GetLightStatusColor(particlesStatus, colGreen, colAmber, colRed));

            if (cam.HasCamera)
            {
                float cleanRoll = MathF.Abs(cam.RollDeg) < 0.05f ? 0f : cam.RollDeg;
                ImGui.Bullet();
                ImGui.TextUnformatted("Camera:");
                ImGui.SameLine(0, 5);
                ImGui.TextColored(colGreen, $"Live ({cam.BasisSource})");
                ImGui.SameLine(0, 6);
                ImGui.TextUnformatted($"| FOV: {cam.FovDeg:F1}° | Roll: {cleanRoll:F1}°");

                string trackInfo = cam.HasTargetTrack
                    ? $"{cam.TrackedSubjectName} ({(cam.TrackedUsingHeadBone ? "3D Head Bone j_kao" : "Actor Fallback")}, {cam.TrackedDistanceMeters:F2}m)"
                    : "No target locked";
                ImGui.BulletText($"3D Eye-AF Tracker: {trackInfo}");
            }
            else
            {
                ImGui.BulletText("Camera: Waiting for active FFXIV scene camera...");
            }

            ImGui.Spacing();
            if (ImGui.Button("1-Click Enable All Lumia Shaders"))
            {
                enableAllShaders();
                _toast = "Sent 1-Click Enable signal to all Bridge channels.";
            }
            if (buildSupportReport != null)
            {
                ImGui.SameLine(0, 8);
                if (ImGui.Button("Copy Support Report"))
                {
                    ImGui.SetClipboardText(buildSupportReport(_shaderTargetDir));
                    _toast = "Copied privacy-safe Support Report to clipboard (ready for Discord / GitHub).";
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Copies a clean diagnostic summary (versions, 8-channel statuses, Engine v2, & IPC errors)\nwith your Windows username and character names automatically redacted.");
            }
            if (openWelcomePopup != null)
            {
                ImGui.SameLine(0, 8);
                if (ImGui.Button("Welcome Popup"))
                    openWelcomePopup();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Open the First-Run Welcome & Quick Setup window (also available via /lumia welcome).");
            }

            if (engineV2Ipc != null)
            {
                ImGui.Spacing();
                bool canCapture = engineV2Ipc.IsBridgeAlive && !engineV2Ipc.IsCapturePending;
                if (!canCapture) ImGui.BeginDisabled();
                if (ImGui.Button(engineV2Ipc.IsCapturePending ? "Capturing Next Frame..." : "Capture 1-Frame FFXIV Render Pass Map"))
                {
                    _toast = engineV2Ipc.RequestFramePassCapture();
                }
                if (!canCapture) ImGui.EndDisabled();

                ImGui.SameLine(0, 6);
                if (ImGui.Button("Open Diagnostics Folder"))
                    OpenFolder(engineV2Ipc.DiagnosticsDir);

                if (!string.IsNullOrEmpty(engineV2Ipc.LastCaptureSummary))
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.65f, 0.90f, 1.00f, 1.0f)));
                    ImGui.TextWrapped(engineV2Ipc.LastCaptureSummary);
                    ImGui.PopStyleColor();
                }
            }

            ImGui.Spacing();
            ImGui.TextColored(hdrAmber, "Quick Open Preset & Config Folders:");
            if (ImGui.Button("Full Scenes")) OpenFolder(scenePresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Lighting Presets")) OpenFolder(lightPresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Color Presets")) OpenFolder(colorPresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Config Root")) OpenFolder(configRoot);

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  5. MAINTENANCE
        // ====================================================================
        ImGui.Separator();
        ImGui.Spacing();

        double now = ImGui.GetTime();
        if (now < _confirmResetUntil)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.18f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.24f, 0.24f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1f));
            if (ImGui.Button("Confirm Reset Settings to Defaults?"))
            {
                cfg.ResetToDefaults();
                applyRuntimeUiSettings();
                applyModuleDefaultsNow();
                saveConfig();
                _confirmResetUntil = 0;
                _toast = "All Studio settings reset to factory defaults.";
            }
            ImGui.PopStyleColor(3);
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) _confirmResetUntil = 0;
        }
        else
        {
            if (ImGui.Button("Reset Settings to Factory Defaults"))
                _confirmResetUntil = now + 5.0;
        }
        }

        if (!string.IsNullOrEmpty(_toast))
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.45f, 0.88f, 1f, 1f)));
            ImGui.TextWrapped(_toast);
            ImGui.PopStyleColor();
        }

        if (dirty)
            saveConfig();

        ImGui.EndChild();
    }

    private static string[] BuildPresetComboList(string[] sceneFiles, string scenePresetDir)
    {
        var list = new string[sceneFiles.Length + 1];
        list[0] = "(None)";
        for (int i = 0; i < sceneFiles.Length; i++)
            list[i + 1] = UserPresetStore.GetRelativeKey(scenePresetDir, sceneFiles[i]);
        return list;
    }

    private static int FindPresetIndex(string[] list, string savedName)
    {
        if (string.IsNullOrWhiteSpace(savedName)) return 0;
        for (int i = 1; i < list.Length; i++)
        {
            if (string.Equals(list[i], savedName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 0;
    }

    private static void DrawColoredStatus(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private static Vector4 GetLightStatusColor(ShaderConnectionStatus s, Vector4 green, Vector4 amber, Vector4 red) => s switch
    {
        ShaderConnectionStatus.ShaderEnabled     => green,
        ShaderConnectionStatus.ShaderDisabled    => amber,
        ShaderConnectionStatus.ReshadeEffectsOff => amber,
        _                                        => red,
    };

    private static Vector4 GetColorStatusColor(ColorConnectionStatus s, Vector4 green, Vector4 amber, Vector4 red) => s switch
    {
        ColorConnectionStatus.ConnectedAndEnabled => green,
        ColorConnectionStatus.ShaderDisabled      => amber,
        ColorConnectionStatus.ReShadeEffectsOff   => amber,
        _                                         => red,
    };

    private static string FormatLightStatus(ShaderConnectionStatus s) => s switch
    {
        ShaderConnectionStatus.ShaderEnabled      => "ENABLED",
        ShaderConnectionStatus.ShaderDisabled     => "OFF (Click to Enable)",
        ShaderConnectionStatus.ReshadeEffectsOff  => "ReShade Global OFF",
        ShaderConnectionStatus.ShaderNotInstalled => "Not Loaded",
        _                                         => "Bridge Missing",
    };

    private static string FormatColorStatus(ColorConnectionStatus s) => s switch
    {
        ColorConnectionStatus.ConnectedAndEnabled => "ENABLED",
        ColorConnectionStatus.ShaderDisabled      => "OFF (Click to Enable)",
        ColorConnectionStatus.ReShadeEffectsOff   => "ReShade Global OFF",
        ColorConnectionStatus.ShaderNotFound      => "Not Loaded",
        _                                         => "Bridge Missing",
    };

    private void OpenFolder(string dir, bool createIfMissing = true)
    {
        if (!SafeShellHelper.TryOpenDirectory(dir, createIfMissing, out string err))
            _toast = $"Could not open folder: {err}";
    }

    private static bool TryImportCustomThemeFromClipboard(StudioConfig cfg, out string message)
    {
        string clip = ImGui.GetClipboardText() ?? string.Empty;
        if (!ThemeBuilderView.TryDecodeShareCode(clip, out var dto) || dto == null)
        {
            message = "Clipboard does not contain a valid LUMIATHEME1 share code or theme JSON.";
            return false;
        }

        cfg.CustomThemes ??= [];
        int idx = cfg.CustomThemes.FindIndex(t => string.Equals(t.Name, dto.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            cfg.CustomThemes[idx] = dto;
        else
            cfg.CustomThemes.Add(dto);

        cfg.ActiveCustomThemeName = dto.Name;
        StudioTheme.ApplyConfig(cfg);
        message = $"Imported & applied '{dto.Name}' to My Themes!";
        return true;
    }
}
