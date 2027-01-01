using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Unified Studio Settings &amp; Preferences Workspace (Opsi 1 — Modern Glass Cards).
/// Organizes ReShade Bridge setup, Core Shaders 2x4 grid, Master Preset, Automation,
/// Appearance/Themes/Ornaments, Engine v2.0 Feature Cards, and Live 8-Channel Diagnostics.
/// </summary>
public sealed partial class SettingsView
{
    private static readonly string[] StartupWorkspaceOptions =
    [
        "Studio Hub (Dashboard)",
        "Lighting & GI",
        "Camera & Color",
        "Remember Last Opened",
    ];

    private static readonly string[] SpawnAnchorOptions =
    [
        "Camera Focus (Default)",
        "Selected Target",
        "Local Player Character",
    ];

    private double _confirmResetUntil;
    private string _toast = string.Empty;
    private string _shaderTargetDir = string.Empty;
    private bool _shaderTargetInit;
    private string _presetTargetDir = string.Empty;
    private bool _presetTargetInit;
    private bool _forceOverwriteModified;
    private string _lastReloadNoteShown = string.Empty;
    private int _activeSubTab; // 0=Setup & Shaders, 1=General & UI, 2=Engine v2.0, 3=Diagnostics & System
    private bool _prevNeedsSetupAttention;
    private int _themeTab = -1; // 0=Dark, 1=Light, 2=My Themes (-1 = auto-select active theme category)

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
        Action<CustomThemeDto>? openThemeBuilderEdit = null,
        HdrExrBridgeIpc? hdrExrIpc = null,
        Func<string>? captureHdrExr = null)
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

        // Unified Settings Header Strip: summary on left + quick Setup Wizard pill on right
        string tabLabel = SubTabNames[Math.Clamp(_activeSubTab, 0, SubTabNames.Length - 1)];
        int syncedFx = shaderInstaller.Statuses.Count(s => s.State == ShaderInstallState.UpToDate);
        int totalFx = Math.Max(1, shaderInstaller.Statuses.Count);

        float hdrRowY = ImGui.GetCursorPosY();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled($"Tab: {tabLabel}  |  Core Shaders: {syncedFx}/{totalFx}");

        if (openWelcomePopup != null)
        {
            const string wizLabel = "Setup Wizard";
            float wizW = ImGui.CalcTextSize(wizLabel).X + 20f;
            float rightX = ImGui.GetWindowContentRegionMax().X - wizW;
            ImGui.SameLine(0, 8f);
            if (rightX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(rightX);
            ImGui.SetCursorPosY(hdrRowY);
            if (StudioTheme.DrawOptionPill("##settings_hdr_wizard", wizLabel, new Vector2(wizW, 21f), false, StudioTheme.AccentSettings,
                "Open the 4-step First-Time Setup Wizard (/lumia setup)."))
            {
                openWelcomePopup();
            }
        }

        ImGui.Separator();

        // 4-Icon Vector Tab Bar (aligned cleanly above scroll content, matching Lighting / Color / Stage)
        _activeSubTab = StudioIconButtons.DrawSettingsTabBar(_activeSubTab, needsSetupAttention);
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

        switch (_activeSubTab)
        {
            case 0:
                DrawSetupAndShadersTab(
                    bridgeLoader,
                    shaderInstaller,
                    bridgeVersion,
                    reloadReshade,
                    canReloadReshade,
                    isReloadingReshade,
                    hdrCyan,
                    colGreen,
                    colAmber,
                    colRed);
                break;

            case 1:
                DrawGeneralAndUiTab(
                    cfg,
                    applyRuntimeUiSettings,
                    applyModuleDefaultsNow,
                    sceneFiles,
                    scenePresetDir,
                    openThemeBuilderNew,
                    openThemeBuilderEdit,
                    hdrCyan,
                    hdrMint,
                    ref dirty);
                break;

            case 2:
                DrawEngineV2Tab(
                    cfg,
                    engineV2Ipc,
                    hdrExrIpc,
                    captureHdrExr,
                    verticalPreviewer.DetectedScreenshotDir,
                    hdrCyan,
                    colGreen,
                    colAmber,
                    colRed,
                    ref dirty);
                break;

            default:
                DrawDiagnosticsAndSystemTab(
                    cfg,
                    saveConfig,
                    applyRuntimeUiSettings,
                    applyModuleDefaultsNow,
                    enableAllShaders,
                    cam,
                    bridgeVersion,
                    lightStatus,
                    colorStatus,
                    opticsStatus,
                    ssgiStatus,
                    godRaysStatus,
                    godRaysHasUniforms,
                    vertPrevStatus,
                    stageDepthStatus,
                    particlesStatus,
                    engineV2Ipc,
                    buildSupportReport,
                    openWelcomePopup,
                    configRoot,
                    scenePresetDir,
                    lightPresetDir,
                    colorPresetDir,
                    hdrCyan,
                    hdrAmber,
                    colGreen,
                    colAmber,
                    colRed);
                break;
        }

        if (!string.IsNullOrEmpty(_toast))
        {
            ImGui.Spacing();
            DrawSettingsCard("Status", hdrCyan, null, default, _ =>
            {
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.45f, 0.88f, 1f, 1f)));
                ImGui.TextUnformatted(_toast);
                ImGui.PopStyleColor();
            });
        }

        if (dirty)
            saveConfig();

        ImGui.EndChild();
    }

    // ========================================================================
    //  SUB-TAB 0: SETUP & SHADERS (BRIDGE + 2x4 SHADER GRID + MASTER PRESET)
    // ========================================================================
    private void DrawSetupAndShadersTab(
        EmbeddedBridgeLoader bridgeLoader,
        ShaderInstaller shaderInstaller,
        uint bridgeVersion,
        Func<bool, string> reloadReshade,
        bool canReloadReshade,
        bool isReloadingReshade,
        Vector4 hdrCyan,
        Vector4 colGreen,
        Vector4 colAmber,
        Vector4 colRed)
    {
        // Card 1: ReShade 6 Bridge Connection
        (string bPill, Vector4 bCol, string bDesc) = bridgeLoader.State switch
        {
            BridgeHostState.Ready                   => ($"Active · {EmbeddedBridgeLoader.FormatVersion(bridgeLoader.EmbeddedBridgeVersion)}", colGreen, "Auto-loaded from plugin folder — zero manual DLL copying required."),
            BridgeHostState.UsingLegacyManualBridge => ("Legacy Manual", colAmber, "Connected via manual Bridge in your FFXIV game folder."),
            BridgeHostState.NoReShade               => ("Not Detected", colRed, "Requires ReShade 6.0+ with Full Add-on Support installed."),
            BridgeHostState.NoAddonSupport          => ("No Add-on API", colRed, "ReShade detected without Full Add-on Support (or version < 6.0)."),
            BridgeHostState.GShadeIncompatible      => ("GShade Blocked", colRed, "GShade add-on API is disabled/incompatible — ReShade 6.0+ recommended."),
            BridgeHostState.BundledBinaryMissing    => ("Binary Missing", colAmber, "LumiaStudioBridge.addon64 missing next to plugin DLL — please reinstall."),
            _                                       => ("Load Failed", colRed, "ReShade Bridge could not initialize."),
        };

        DrawSettingsCard("ReShade 6 Bridge Connection", hdrCyan, bPill, bCol, _ =>
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
            ImGui.TextUnformatted(string.IsNullOrEmpty(bridgeLoader.DetailMessage) ? bDesc : bridgeLoader.DetailMessage);
            ImGui.PopStyleColor();
        });

        ImGui.Spacing();

        // Card 2: Core Studio Shaders (2x4 Grid)
        int synced = shaderInstaller.Statuses.Count(s => s.State == ShaderInstallState.UpToDate);
        int total = Math.Max(1, shaderInstaller.Statuses.Count);
        bool allOk = synced == total && !shaderInstaller.AnyMissingOrOutdated && !shaderInstaller.HasDuplicateOrMisplaced;
        string shPill = !shaderInstaller.HasBundledShaders
            ? "No Bundle"
            : (allOk ? $"{synced}/{total} Up-to-Date" : $"{synced}/{total} Synced");
        Vector4 shPillCol = !shaderInstaller.HasBundledShaders ? colAmber : (allOk ? colGreen : colAmber);

        DrawSettingsCard("Core Studio Shaders (Opt-In · Zero Auto-Overwrite)", hdrCyan, shPill, shPillCol, innerW =>
        {
            if (!shaderInstaller.HasBundledShaders)
            {
                ImGui.TextDisabled("BundledShaders\\ folder is not present in this build.");
                return;
            }

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextUnformatted($"Path Source: {shaderInstaller.DetectionSource}");
            ImGui.PopStyleColor();

            if (shaderInstaller.CandidateDirs.Count > 1)
            {
                int candIdx = shaderInstaller.CandidateDirs.FindIndex(d => d.Equals(_shaderTargetDir, StringComparison.OrdinalIgnoreCase));
                if (candIdx < 0) candIdx = 0;
                string[] cands = shaderInstaller.CandidateDirs.ToArray();
                ImGui.SetNextItemWidth(MathF.Max(180f, innerW - 102f));
                if (ImGui.Combo("Detected Paths##sh_cands", ref candIdx, cands, cands.Length))
                {
                    _shaderTargetDir = cands[candIdx];
                    shaderInstaller.RefreshStatuses(_shaderTargetDir);
                }
            }

            // Compact destination row: InputText + Re-Scan + Open Folder
            const float rescanW = 68f;
            const float openW = 58f;
            ImGui.SetNextItemWidth(MathF.Max(140f, innerW - rescanW - openW - 12f));
            if (ImGui.InputText("##sh_dest_input", ref _shaderTargetDir, 512))
                shaderInstaller.RefreshStatuses(_shaderTargetDir);
            if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(_shaderTargetDir))
                ImGui.SetTooltip($"Destination Folder:\n{_shaderTargetDir}");

            ImGui.SameLine(0, 6f);
            if (ImGui.Button("Re-Scan##sh_rescan", new Vector2(rescanW, 0f)))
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

            ImGui.SameLine(0, 6f);
            if (ImGui.Button("Folder##sh_open_dir", new Vector2(openW, 0f)))
                OpenFolder(_shaderTargetDir, createIfMissing: false);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open destination shader folder in Explorer.");

            ImGui.Spacing();

            // 2x4 Frosted Sub-Card Grid for all 8 core shaders
            const float cellGap = 6f;
            float cellW = MathF.Max(120f, MathF.Floor((innerW - cellGap) * 0.5f));
            const float cellH = 26f;

            for (int i = 0; i < shaderInstaller.Statuses.Count; i++)
            {
                var st = shaderInstaller.Statuses[i];
                if (i % 2 == 1)
                    ImGui.SameLine(0, cellGap);

                string shortName = ShortShaderDisplayName(st.FileName);
                (string shortTag, Vector4 tagCol) = st.State switch
                {
                    ShaderInstallState.UpToDate        => (!string.IsNullOrEmpty(st.BundledVersion) ? st.BundledVersion : "Ready", colGreen),
                    ShaderInstallState.UpdateAvailable => ("Update", hdrCyan),
                    ShaderInstallState.UserModified    => ("Modified", colAmber),
                    _                                  => ("Missing", colRed),
                };

                string tipDetail = st.State switch
                {
                    ShaderInstallState.UpToDate        => $"{st.FileName}\nStatus: Up-to-date ({st.BundledVersion})",
                    ShaderInstallState.UpdateAvailable => $"{st.FileName}\nStatus: Update available ({(string.IsNullOrEmpty(st.InstalledVersion) ? "legacy" : st.InstalledVersion)} -> {st.BundledVersion})",
                    ShaderInstallState.UserModified    => $"{st.FileName}\nStatus: Locally modified (protected unless Force Overwrite is checked)\nInstalled: {st.InstalledVersion} | Bundled: {st.BundledVersion}",
                    _                                  => $"{st.FileName}\nStatus: Missing (bundled {st.BundledVersion})",
                };

                DrawSubStatusTile($"##sh_tile_{i}", shortName, shortTag, tagCol, new Vector2(cellW, cellH), tipDetail);
            }

            // GShade / Duplicate safety warnings
            bool isForbiddenGShade = ShaderInstaller.IsManagedGShadePath(_shaderTargetDir);
            if (isForbiddenGShade)
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, colRed);
                ImGui.TextUnformatted("Blocked: Custom shaders must NOT be installed into gshade-shaders. Choose 'GShade Custom Shaders\\Shaders' or 'reshade-shaders\\Shaders'.");
                ImGui.PopStyleColor();
            }

            if (shaderInstaller.MisplacedGShadeDirs.Count > 0)
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, colRed);
                ImGui.TextUnformatted("Warning: Lumia .fx files found inside GShade's managed 'gshade-shaders' folder (causes duplicate shaders / black screen). Remove them from:");
                ImGui.PopStyleColor();
                for (int i = 0; i < shaderInstaller.MisplacedGShadeDirs.Count; i++)
                {
                    string badDir = shaderInstaller.MisplacedGShadeDirs[i];
                    ImGui.TextColored(colAmber, $"• {StudioTheme.TruncateTextWithEllipsis(badDir, innerW - 64f)}");
                    ImGui.SameLine(0, 6);
                    if (ImGui.SmallButton($"Open##bad_gs_{i}"))
                        OpenFolder(badDir, createIfMissing: false);
                }
            }
            else if (shaderInstaller.DuplicateShaderWarnings.Count > 0)
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, colAmber);
                ImGui.TextUnformatted($"Warning: Duplicate Lumia shaders detected ({string.Join(", ", shaderInstaller.DuplicateShaderWarnings)}). Keep only 1 copy per .fx file:");
                ImGui.PopStyleColor();
                for (int i = 0; i < shaderInstaller.DuplicateExtraDirs.Count; i++)
                {
                    string dupDir = shaderInstaller.DuplicateExtraDirs[i];
                    ImGui.TextUnformatted($"• {StudioTheme.TruncateTextWithEllipsis(dupDir, innerW - 64f)}");
                    ImGui.SameLine(0, 6);
                    if (ImGui.SmallButton($"Open##dup_dir_{i}"))
                        OpenFolder(dupDir, createIfMissing: false);
                }
            }

            ImGui.Spacing();
            ImGui.Checkbox("Force overwrite locally modified files##sh_force", ref _forceOverwriteModified);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Unchecked (Default): files you edited manually are NEVER overwritten.\nChecked: replaces all core shaders / base presets with the version shipped in this plugin.");

            ImGui.Spacing();
            ImGui.BeginDisabled(isForbiddenGShade);
            if (DrawAccentButton("Install / Update Shaders##sh_install", hdrCyan))
            {
                var res = shaderInstaller.InstallOrUpdate(_shaderTargetDir, _forceOverwriteModified);
                _toast = res.Message;
            }
            ImGui.EndDisabled();

            ImGui.SameLine(0, 6f);
            bool bridgeSupportsReload = bridgeVersion >= 10000u;
            ImGui.BeginDisabled(!canReloadReshade || isReloadingReshade);
            bool reloadClicked = ImGui.Button(isReloadingReshade ? "Reloading...##sh_reload" : "Reload ReShade##sh_reload");
            bool reloadHov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
            ImGui.EndDisabled();
            if (reloadHov)
            {
                ImGui.SetTooltip(isReloadingReshade
                    ? "Reloading ReShade / GShade effects..."
                    : !bridgeSupportsReload
                        ? $"Requires Bridge v1.0.0+ (currently {EmbeddedBridgeLoader.FormatVersion(bridgeVersion)}).\nRestart FFXIV once to activate 1-click ReShade reload."
                        : !canReloadReshade
                            ? "Cooldown active — please wait a moment before reloading again."
                            : "Click: Smart Fast Reload (recompiles only Lumia shaders, keeping other shaders cached)\nShift+Click: Full Reload all ReShade / GShade shaders");
            }
            if (reloadClicked)
                _toast = reloadReshade(ImGui.GetIO().KeyShift);

            ImGui.SameLine(0, 6f);
            if (ImGui.Button("Bundled Folder##sh_bundled"))
                OpenFolder(shaderInstaller.BundledDir, createIfMissing: false);
        });

        // Card 3: Master Base ReShade Preset
        if (shaderInstaller.HasBundledPresets)
        {
            ImGui.Spacing();
            var firstPreset = shaderInstaller.PresetStatuses.Count > 0 ? shaderInstaller.PresetStatuses[0] : null;
            (string pPill, Vector4 pCol) = firstPreset?.State switch
            {
                ShaderInstallState.UpToDate        => ("Up-to-Date", colGreen),
                ShaderInstallState.UpdateAvailable => ("Update Available", hdrCyan),
                ShaderInstallState.UserModified    => ("Modified (Protected)", colAmber),
                _                                  => ("Not Installed", colAmber),
            };

            DrawSettingsCard("Master Base Preset (LumiaStudio_Master.ini)", hdrCyan, pPill, pCol, innerW =>
            {
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
                ImGui.TextUnformatted($"Preset Source: {shaderInstaller.PresetDetectionSource}");
                ImGui.PopStyleColor();

                if (shaderInstaller.CandidatePresetDirs.Count > 1)
                {
                    int pIdx = shaderInstaller.CandidatePresetDirs.FindIndex(d => d.Equals(_presetTargetDir, StringComparison.OrdinalIgnoreCase));
                    if (pIdx < 0) pIdx = 0;
                    string[] pCands = shaderInstaller.CandidatePresetDirs.ToArray();
                    ImGui.SetNextItemWidth(MathF.Max(180f, innerW - 102f));
                    if (ImGui.Combo("Preset Paths##pr_cands", ref pIdx, pCands, pCands.Length))
                    {
                        _presetTargetDir = pCands[pIdx];
                        shaderInstaller.RefreshPresetStatuses(_presetTargetDir);
                    }
                }

                const float openW = 58f;
                ImGui.SetNextItemWidth(MathF.Max(160f, innerW - openW - 6f));
                if (ImGui.InputText("##pr_dest_input", ref _presetTargetDir, 512))
                    shaderInstaller.RefreshPresetStatuses(_presetTargetDir);
                if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(_presetTargetDir))
                    ImGui.SetTooltip($"Preset Destination:\n{_presetTargetDir}");

                ImGui.SameLine(0, 6f);
                if (ImGui.Button("Folder##pr_open_dir", new Vector2(openW, 0f)))
                    OpenFolder(_presetTargetDir, createIfMissing: false);

                ImGui.Spacing();
                bool isForbiddenPresetGShade = ShaderInstaller.IsManagedGShadePath(_presetTargetDir);
                ImGui.BeginDisabled(isForbiddenPresetGShade);
                bool instPresetClicked = DrawAccentButton("Install / Update Master Preset##pr_install", hdrCyan);
                bool instPresetHov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
                ImGui.EndDisabled();
                if (instPresetHov)
                    ImGui.SetTooltip("Copies LumiaStudio_Master.ini with all 8 core shaders pre-arranged in the optimal ReShade pipeline order for GPose & Gameplay.");
                if (instPresetClicked)
                {
                    var res = shaderInstaller.InstallOrUpdatePresets(_presetTargetDir, _forceOverwriteModified);
                    _toast = res.Message;
                }

                ImGui.SameLine(0, 6f);
                if (ImGui.Button("Bundled Presets##pr_bundled"))
                    OpenFolder(shaderInstaller.BundledPresetDir, createIfMissing: false);
            });
        }
    }

    // ========================================================================
    //  SUB-TAB 2: ENGINE v2.0 (3 INDIVIDUAL FEATURE CARDS WITH LIVE PILLS)
    // ========================================================================
    private void DrawEngineV2Tab(
        StudioConfig cfg,
        EngineV2BridgeIpc? engineV2Ipc,
        HdrExrBridgeIpc? hdrExrIpc,
        Func<string>? captureHdrExr,
        string detectedScreenshotDir,
        Vector4 hdrCyan,
        Vector4 colGreen,
        Vector4 colAmber,
        Vector4 colRed,
        ref bool dirty)
    {
        if (engineV2Ipc == null)
        {
            DrawSettingsCard("Lumia Engine v2.0", hdrCyan, "Unavailable", colAmber, _ =>
            {
                ImGui.TextDisabled("Lumia Engine v2.0 channel is unavailable.");
            });
            return;
        }

        bool localDirty = dirty;

        // Pipeline Header Card
        string engPill = engineV2Ipc.IsBridgeAlive
            ? $"READY · {engineV2Ipc.SwapchainWidth}x{engineV2Ipc.SwapchainHeight} {EngineV2BridgeIpc.FormatDxgiName(engineV2Ipc.SwapchainFormat)}"
            : "Waiting for Bridge v1.0.0+";
        DrawSettingsCard("Lumia Engine v2.0 Pipeline", hdrCyan, engPill, engineV2Ipc.IsBridgeAlive ? colGreen : colAmber, _ =>
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
            ImGui.TextUnformatted("Native DX11 render-pass hooks built directly into Lumia Bridge — toggle only the features you want (0 VRAM when OFF).");
            ImGui.PopStyleColor();
        });

        ImGui.Spacing();

        // Feature Card 1: Native Pre-UI Rendering
        (string preUiPill, Vector4 preUiCol) = FormatEngineFeaturePill(engineV2Ipc.PreUiState, cfg.EnableNativePreUi, colGreen, colAmber, colRed);
        DrawSettingsCard("Native Pre-UI Rendering", hdrCyan, preUiPill, preUiCol, _ =>
        {
            bool preUi = cfg.EnableNativePreUi;
            if (ImGui.Checkbox("Enable Native Pre-UI (Replaces FFKeepUI / REST)##eng_preui", ref preUi))
            {
                cfg.EnableNativePreUi = preUi;
                if (!cfg.CompanionMode)
                    cfg.SavedAllInOneNativePreUi = preUi;
                localDirty = true;
                _toast = preUi
                    ? "Native Pre-UI enabled — disable FFKeepUI/FFRestoreUI in ReShade for clean UI."
                    : "Native Pre-UI disabled — returned to standard Present mode.";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Executes all ReShade effects cleanly BEFORE FFXIV draws nameplates and 2D HUD, with automatic safe fallback on title/loading screens.");

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextUnformatted("Keeps FFXIV hotbars, chat, and nameplates crisp and untinted without needing KeepUI/UIMask shaders.");
            ImGui.PopStyleColor();

            if (engineV2Ipc.PreUiState == EngineV2FeatureState.ActiveKeepUiConflict)
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, colAmber);
                ImGui.TextUnformatted("Tip: Native Pre-UI is active! Turn off FFKeepUI & FFRestoreUI in ReShade so they don't copy/overwrite your UI unnecessarily.");
                ImGui.PopStyleColor();
            }
        });

        ImGui.Spacing();

        // Feature Card 2: Native G-Buffer PBR
        (string gbPill, Vector4 gbCol) = FormatEngineFeaturePill(engineV2Ipc.GBufferState, cfg.EnableGBufferCapture, colGreen, colAmber, colRed);
        DrawSettingsCard("Native G-Buffer PBR Capture", hdrCyan, gbPill, gbCol, innerW =>
        {
            bool gbCap = cfg.EnableGBufferCapture;
            if (ImGui.Checkbox("Enable Native G-Buffer PBR (Real Normals, Material & Albedo)##eng_gb", ref gbCap))
            {
                cfg.EnableGBufferCapture = gbCap;
                localDirty = true;
                _toast = gbCap
                    ? "Native G-Buffer PBR enabled — StudioLight & SSGI now use FFXIV's true normals, roughness, skin mask & albedo!"
                    : "Native G-Buffer PBR disabled — returned to standard depth normals (0 VRAM overhead).";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Feeds FFXIV's true G-Buffer Normals, Roughness, Skin SSS Mask, and Unlit Albedo directly into StudioLight & SSGI.");

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextUnformatted("Eliminates depth-normal artifacts on faces & hair and unlocks per-pixel specular highlights on eyes and metal.");
            ImGui.PopStyleColor();

            if (cfg.EnableGBufferCapture)
            {
                ImGui.Spacing();
                int mrtSrc = cfg.GBufferUseSecondaryMrt ? 1 : 0;
                ImGui.SetNextItemWidth(MathF.Min(280f, innerW - 125f));
                if (ImGui.Combo("G-Buffer MRT Source##eng_mrt", ref mrtSrc, "Primary MRT (#1 — Main World/Opaque)\0Secondary MRT (#2 — Overlay/Detail)\0"))
                {
                    cfg.GBufferUseSecondaryMrt = (mrtSrc == 1);
                    localDirty = true;
                }
            }
        });

        ImGui.Spacing();

        // Feature Card 3: Native Pre-Tonemap Linear HDR
        (string hdrPill, Vector4 hdrCol) = FormatEngineFeaturePill(engineV2Ipc.PreTonemapState, cfg.EnablePreTonemapHdr, colGreen, colAmber, colRed);
        DrawSettingsCard("Native Pre-Tonemap Linear HDR", hdrCyan, hdrPill, hdrCol, innerW =>
        {
            bool hdrCap = cfg.EnablePreTonemapHdr;
            if (ImGui.Checkbox("Enable Pre-Tonemap HDR (True HDR Bokeh & Highlight Recovery)##eng_hdr", ref hdrCap))
            {
                cfg.EnablePreTonemapHdr = hdrCap;
                if (!hdrCap) engineV2Ipc.HdrInspectorMode = 0;
                localDirty = true;
                _toast = hdrCap
                    ? "Native Pre-Tonemap HDR enabled — OpticsDOF & ColorStudio now receive true >1.0 linear HDR headroom!"
                    : "Native Pre-Tonemap HDR disabled — returned to standard SDR path (0 VRAM overhead).";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Captures FFXIV's linear floating-point HDR scene buffer BEFORE FFXIV's SDR tonemapper clips >1.0 highlights.");

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextUnformatted("Unlocks glowing physical HDR bokeh orbs in OpticsDOF plus true Highlight Recovery & HDR Halation in ColorStudio.");
            ImGui.PopStyleColor();

            if (cfg.EnablePreTonemapHdr)
            {
                ImGui.Spacing();
                float comboW = MathF.Min(285f, MathF.Max(150f, innerW - 125f));

                int hdrSrc = cfg.HdrUsePostVfxCapture ? 1 : 0;
                ImGui.SetNextItemWidth(comboW);
                if (ImGui.Combo("HDR Capture Point##eng_hdrsrc", ref hdrSrc, "Scene HDR w/ Depth (Cleanest Pre-Bloom)\0Last Scene-Res Float RT (Post-VFX)\0"))
                {
                    cfg.HdrUsePostVfxCapture = (hdrSrc == 1);
                    localDirty = true;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Scene HDR w/ Depth: captures right after opaque lighting, sky, water & VFX finish (rejects 1/2-res bloom).\nLast Scene-Res Float RT: also includes full-res post-VFX float combine pass before tonemapping.");

                int insp = engineV2Ipc.HdrInspectorMode;
                ImGui.SetNextItemWidth(comboW);
                if (ImGui.Combo("Live HDR Inspector##eng_hdrinsp", ref insp, "Off (Normal Render)\0HDR Heatmap (>1.0 Cyan / >2.0 Gold / >4.0 Magenta)\0Raw Linear HDR Preview (AgX)\0"))
                {
                    engineV2Ipc.HdrInspectorMode = insp;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Visualizes live >1.0 linear HDR headroom inside Lumia_ColorStudio.fx (resets automatically on restart).");

                if (cfg.EnableExperimentalFeatures && hdrExrIpc != null && captureHdrExr != null)
                {
                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    ImGui.PushStyleColor(ImGuiCol.Text, hdrCyan);
                    ImGui.TextUnformatted("16-Bit RAW OpenEXR (.exr) Export [Experimental]");
                    ImGui.PopStyleColor();

                    string effectiveOutDir = hdrExrIpc.ResolveOutputDirectory(cfg.HdrExrOutputDir, detectedScreenshotDir);
                    string exrDir = cfg.HdrExrOutputDir;
                    ImGui.SetNextItemWidth(MathF.Max(150f, innerW - 145f));
                    if (ImGui.InputTextWithHint("##eng_exr_dir", effectiveOutDir, ref exrDir, 240))
                    {
                        cfg.HdrExrOutputDir = exrDir;
                        localDirty = true;
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Destination folder for 16-bit RAW .exr captures.\nLeave blank to use auto-detected <Screenshots>\\RAW_EXR.");

                    ImGui.SameLine(0, 6f);
                    if (ImGui.Button("Open Folder##eng_exr_open"))
                        OpenFolder(effectiveOutDir, createIfMissing: true);

                    bool canExportExr = engineV2Ipc.PreTonemapState == EngineV2FeatureState.Active && !hdrExrIpc.IsCapturePending;
                    ImGui.BeginDisabled(!canExportExr);
                    string capLbl = hdrExrIpc.IsCapturePending
                        ? "Writing 16-Bit RAW EXR..."
                        : "Capture 16-Bit RAW (.exr)##eng_exr_cap";
                    if (ImGui.Button(capLbl))
                        _toast = captureHdrExr();
                    ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Exports FFXIV's unclipped Pre-Tonemap linear HDR frame (16-bit half-float OpenEXR, zero UI) ready for Lightroom, Photoshop, DaVinci Resolve or Blender.\nChat command / macro: /lumia exr");

                    ImGui.SameLine(0, 8f);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled("Macro: /lumia exr");

                    if (!string.IsNullOrEmpty(hdrExrIpc.LastStatus))
                    {
                        Vector4 stCol = hdrExrIpc.IsCapturePending
                            ? colAmber
                            : (hdrExrIpc.LastCaptureSucceeded ? colGreen : colRed);
                        ImGui.PushStyleColor(ImGuiCol.Text, stCol);
                        ImGui.TextWrapped(hdrExrIpc.LastStatus);
                        ImGui.PopStyleColor();
                    }
                }
            }
        });

        dirty = localDirty;
    }

    // ========================================================================
    //  SUB-TAB 3: DIAGNOSTICS, QUICK FOLDERS & MAINTENANCE (4 GLASS CARDS)
    // ========================================================================
    private void DrawDiagnosticsAndSystemTab(
        StudioConfig cfg,
        Action saveConfig,
        Action applyRuntimeUiSettings,
        Action applyModuleDefaultsNow,
        Action enableAllShaders,
        SharedCameraTracker cam,
        uint bridgeVersion,
        ShaderConnectionStatus lightStatus,
        ColorConnectionStatus colorStatus,
        ColorConnectionStatus opticsStatus,
        ShaderConnectionStatus ssgiStatus,
        ShaderConnectionStatus godRaysStatus,
        bool godRaysHasUniforms,
        ShaderConnectionStatus vertPrevStatus,
        ShaderConnectionStatus stageDepthStatus,
        ShaderConnectionStatus particlesStatus,
        EngineV2BridgeIpc? engineV2Ipc,
        Func<string, string>? buildSupportReport,
        Action? openWelcomePopup,
        string configRoot,
        string scenePresetDir,
        string lightPresetDir,
        string colorPresetDir,
        Vector4 hdrCyan,
        Vector4 hdrAmber,
        Vector4 colGreen,
        Vector4 colAmber,
        Vector4 colRed)
    {
        // Card 1: Live 8-Channel Telemetry (2x4 Grid)
        string brPill = bridgeVersion > 0
            ? $"Bridge v{bridgeVersion / 10000}.{(bridgeVersion / 100) % 100}.{bridgeVersion % 100}"
            : "Bridge Offline";
        DrawSettingsCard("Live 8-Channel Bridge Telemetry", hdrCyan, brPill, bridgeVersion > 0 ? colGreen : colRed, innerW =>
        {
            const float cellGap = 6f;
            float cellW = MathF.Max(120f, MathF.Floor((innerW - cellGap) * 0.5f));
            const float cellH = 26f;

            bool raysOld = godRaysStatus is ShaderConnectionStatus.ShaderEnabled or ShaderConnectionStatus.ShaderDisabled && !godRaysHasUniforms;

            DrawSubStatusTile("##diag_ch1", "Ch 1 · StudioLight", ShortLightTag(lightStatus), GetLightStatusColor(lightStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 1 StudioLight: {FormatLightStatus(lightStatus)}");
            ImGui.SameLine(0, cellGap);
            DrawSubStatusTile("##diag_ch2", "Ch 2 · ColorStudio", ShortColorTag(colorStatus), GetColorStatusColor(colorStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 2 ColorStudio: {FormatColorStatus(colorStatus)}");

            DrawSubStatusTile("##diag_ch3", "Ch 3 · OpticsDOF", ShortColorTag(opticsStatus), GetColorStatusColor(opticsStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 3 OpticsDOF: {FormatColorStatus(opticsStatus)}");
            ImGui.SameLine(0, cellGap);
            DrawSubStatusTile("##diag_ch4", "Ch 4 · SSGI", ShortLightTag(ssgiStatus), GetLightStatusColor(ssgiStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 4 SSGI: {FormatLightStatus(ssgiStatus)}");

            DrawSubStatusTile("##diag_ch5", "Ch 5 · GodRays", raysOld ? "Outdated" : ShortLightTag(godRaysStatus), raysOld ? colAmber : GetLightStatusColor(godRaysStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), raysOld ? "Ch 5 GodRays: Outdated FX (Update & Reload ReShade)" : $"Ch 5 GodRays: {FormatLightStatus(godRaysStatus)}");
            ImGui.SameLine(0, cellGap);
            DrawSubStatusTile("##diag_ch6", "Ch 6 · VertPreview", ShortLightTag(vertPrevStatus), GetLightStatusColor(vertPrevStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 6 VerticalPreview: {FormatLightStatus(vertPrevStatus)}");

            DrawSubStatusTile("##diag_ch7", "Ch 7 · StageDepth", ShortLightTag(stageDepthStatus), GetLightStatusColor(stageDepthStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 7 StageDepth: {FormatLightStatus(stageDepthStatus)}");
            ImGui.SameLine(0, cellGap);
            DrawSubStatusTile("##diag_ch9", "Ch 9 · Particles", ShortLightTag(particlesStatus), GetLightStatusColor(particlesStatus, colGreen, colAmber, colRed), new Vector2(cellW, cellH), $"Ch 9 3D Particles: {FormatLightStatus(particlesStatus)}");

            ImGui.Spacing();
            if (DrawAccentButton("1-Click Enable All Lumia Shaders##diag_en_all", hdrCyan))
            {
                enableAllShaders();
                _toast = "Sent 1-Click Enable signal to all Bridge channels.";
            }
        });

        ImGui.Spacing();

        // Card 2: Live Camera & Support Tools
        string camPill = cam.HasCamera ? $"FOV {cam.FovDeg:F1}° · Live" : "Waiting";
        DrawSettingsCard("Live Camera & Support Tools", hdrCyan, camPill, cam.HasCamera ? colGreen : colAmber, _ =>
        {
            if (cam.HasCamera)
            {
                float cleanRoll = MathF.Abs(cam.RollDeg) < 0.05f ? 0f : cam.RollDeg;
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
                ImGui.TextUnformatted($"Camera: {cam.BasisSource}  |  FOV: {cam.FovDeg:F1}°  |  Roll: {cleanRoll:F1}°");
                string trackInfo = cam.HasTargetTrack
                    ? $"{cam.TrackedSubjectName} ({(cam.TrackedUsingHeadBone ? "3D Head Bone j_kao" : "Actor Fallback")}, {cam.TrackedDistanceMeters:F2}m)"
                    : "No target locked";
                ImGui.TextUnformatted($"3D Eye-AF Tracker: {trackInfo}");
                ImGui.PopStyleColor();
            }
            else
            {
                ImGui.TextDisabled("Waiting for active FFXIV scene camera...");
            }

            ImGui.Spacing();

            if (StudioTheme.DrawDiscordPillButton(
                "##diag_discord",
                "Join Discord Community",
                24f,
                "Open Lumia Studio Community Discord in your browser.",
                solid: true))
            {
                if (!SafeShellHelper.TryOpenExternalUrl(SafeShellHelper.LumiaDiscordInviteUrl, out string urlErr))
                    _toast = $"Could not open Discord link: {urlErr}";
            }

            if (openWelcomePopup != null)
            {
                ImGui.SameLine(0, 6f);
                if (DrawAccentButton("Setup Wizard##diag_wiz", hdrCyan))
                    openWelcomePopup();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Open the 4-step First-Time Setup Wizard (/lumia setup or /lumia welcome).");
            }
            if (buildSupportReport != null)
            {
                ImGui.SameLine(0, 6f);
                if (ImGui.Button("Copy Support Report##diag_rep"))
                {
                    ImGui.SetClipboardText(buildSupportReport(_shaderTargetDir));
                    _toast = "Copied privacy-safe Support Report to clipboard (ready for Discord / GitHub).";
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Copies a clean diagnostic summary (versions, 8-channel statuses, Engine v2, & IPC errors)\nwith your Windows username and character names automatically redacted.");
            }

            if (engineV2Ipc != null)
            {
                ImGui.Spacing();
                bool canCapture = engineV2Ipc.IsBridgeAlive && !engineV2Ipc.IsCapturePending;
                ImGui.BeginDisabled(!canCapture);
                if (ImGui.Button(engineV2Ipc.IsCapturePending ? "Capturing Next Frame...##diag_cap" : "Capture 1-Frame Render Pass Map##diag_cap"))
                    _toast = engineV2Ipc.RequestFramePassCapture();
                ImGui.EndDisabled();

                ImGui.SameLine(0, 6f);
                if (ImGui.Button("Diagnostics Folder##diag_dir"))
                    OpenFolder(engineV2Ipc.DiagnosticsDir);

                if (!string.IsNullOrEmpty(engineV2Ipc.LastCaptureSummary))
                {
                    ImGui.Spacing();
                    ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(new Vector4(0.65f, 0.90f, 1.00f, 1.0f)));
                    ImGui.TextUnformatted(engineV2Ipc.LastCaptureSummary);
                    ImGui.PopStyleColor();
                }
            }
        });

        ImGui.Spacing();

        // Card 3: Quick Preset & Config Folders (equal-width 4-button grid)
        DrawSettingsCard("Quick Preset & Config Folders", hdrAmber, null, default, innerW =>
        {
            const float gap = 6f;
            float btnW = MathF.Max(70f, MathF.Floor((innerW - gap * 3f) / 4f));
            Vector2 bsz = new(btnW, 25f);
            if (ImGui.Button("Full Scenes##fld_scene", bsz)) OpenFolder(scenePresetDir);
            ImGui.SameLine(0, gap);
            if (ImGui.Button("Lighting##fld_light", bsz)) OpenFolder(lightPresetDir);
            ImGui.SameLine(0, gap);
            if (ImGui.Button("Color##fld_color", bsz)) OpenFolder(colorPresetDir);
            ImGui.SameLine(0, gap);
            if (ImGui.Button("Config Root##fld_cfg", bsz)) OpenFolder(configRoot);
        });

        ImGui.Spacing();

        // Card 4: Maintenance & Factory Reset
        DrawSettingsCard("Maintenance & Factory Reset", colRed, null, default, _ =>
        {
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextUnformatted("Resets Studio automation, window appearance, gizmo scale, and default module guards to factory defaults.");
            ImGui.PopStyleColor();
            ImGui.Spacing();

            double now = ImGui.GetTime();
            if (now < _confirmResetUntil)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.18f, 0.18f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.24f, 0.24f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1f));
                bool confirm = ImGui.Button("Confirm Reset Settings to Defaults?##diag_reset_ok");
                ImGui.PopStyleColor(3);
                if (confirm)
                {
                    cfg.ResetToDefaults();
                    applyRuntimeUiSettings();
                    applyModuleDefaultsNow();
                    saveConfig();
                    _confirmResetUntil = 0;
                    _toast = "All Studio settings reset to factory defaults.";
                }
                ImGui.SameLine(0, 8f);
                if (ImGui.Button("Cancel##diag_reset_cancel")) _confirmResetUntil = 0;
            }
            else
            {
                if (ImGui.Button("Reset Settings to Factory Defaults##diag_reset_arm"))
                    _confirmResetUntil = now + 5.0;
            }
        });
    }

    // ========================================================================
    //  SHARED MODERN GLASS CARD PRIMITIVES (CONSISTENT WITH HUB & WIZARD)
    // ========================================================================
    private static void DrawSettingsCard(
        string title,
        Vector4 titleAccent,
        string? rightPillText,
        Vector4 rightPillCol,
        Action<float> drawContent)
    {
        float availW = MathF.Max(220f, ImGui.GetContentRegionAvail().X - 2f);
        const float padX = 12f;
        const float padY = 10f;
        float innerW = MathF.Max(160f, availW - padX * 2f);
        Vector2 startScreen = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(startScreen + new Vector2(padX, padY));
        ImGui.BeginGroup();
        float wrapLocalX = (startScreen.X + availW - padX) - ImGui.GetWindowPos().X;
        ImGui.PushTextWrapPos(MathF.Max(80f, wrapLocalX));

        // Card header row: Title on left + optional Status Pill on right
        float hdrY = ImGui.GetCursorScreenPos().Y;
        float titleMaxW = innerW;
        if (!string.IsNullOrEmpty(rightPillText))
        {
            float pillW = ImGui.CalcTextSize(rightPillText).X + 16f;
            titleMaxW = MathF.Max(80f, innerW - pillW - 10f);
            ImGui.TextColored(titleAccent, StudioTheme.TruncateTextWithEllipsis(title, titleMaxW));

            ImGui.SetCursorScreenPos(new Vector2(startScreen.X + padX + innerW - pillW, hdrY - 1f));
            StudioTheme.DrawVersionPill(rightPillText, rightPillCol);
            ImGui.SetCursorScreenPos(new Vector2(startScreen.X + padX, hdrY + MathF.Max(20f, ImGui.GetTextLineHeight()) + 5f));
        }
        else
        {
            ImGui.TextColored(titleAccent, StudioTheme.TruncateTextWithEllipsis(title, titleMaxW));
            ImGui.Spacing();
        }

        drawContent(innerW);

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        float contentMaxY = ImGui.GetItemRectMax().Y;
        Vector2 cardMax = new(startScreen.X + availW, MathF.Max(startScreen.Y + padY * 2f + 18f, contentMaxY + padY));

        dl.ChannelsSetCurrent(0);
        StudioTheme.DrawGlassCardBackground(dl, startScreen, cardMax, titleAccent, 8f, active: false, hovered: false);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(startScreen.X, cardMax.Y));
        ImGui.Dummy(new Vector2(availW, 2f));
    }

    private static void DrawSubStatusTile(string id, string label, string statusText, Vector4 statusCol, Vector2 size, string tooltip)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = p0 + size;
        var dl = ImGui.GetWindowDrawList();

        ImGui.Dummy(size);
        bool hov = ImGui.IsItemHovered();

        var pal = StudioTheme.ActivePalette;
        bool light = StudioTheme.IsLightTheme;
        uint bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(pal.FrameBg.X, pal.FrameBg.Y, pal.FrameBg.Z, light ? (hov ? 0.82f : 0.62f) : (hov ? 0.72f : 0.52f)));
        uint bdCol = ImGui.ColorConvertFloat4ToU32(hov
            ? new Vector4(statusCol.X, statusCol.Y, statusCol.Z, 0.70f)
            : new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, light ? 0.35f : 0.28f));

        dl.AddRectFilled(p0, p1, bgCol, 5f);
        dl.AddRect(p0, p1, bdCol, 5f, ImDrawFlags.None, 1f);

        // Status indicator dot on left
        Vector2 dotC = new(p0.X + 9f, p0.Y + size.Y * 0.5f);
        dl.AddCircleFilled(dotC, 3.0f, ImGui.ColorConvertFloat4ToU32(statusCol), 10);

        Vector2 stSz = ImGui.CalcTextSize(statusText);
        float rightEdge = p1.X - 7f;
        float textLeft = p0.X + 16f;
        float maxLabelW = MathF.Max(36f, (rightEdge - stSz.X - 6f) - textLeft);
        string truncLbl = StudioTheme.TruncateTextWithEllipsis(label, maxLabelW);
        Vector2 lblSz = ImGui.CalcTextSize(truncLbl);

        dl.AddText(new Vector2(textLeft, p0.Y + (size.Y - lblSz.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(pal.Text), truncLbl);
        dl.AddText(new Vector2(rightEdge - stSz.X, p0.Y + (size.Y - stSz.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(statusCol), statusText);

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
    }

    private static bool DrawAccentButton(string label, Vector4 accent)
    {
        bool light = StudioTheme.IsLightTheme;
        Vector4 bg = light ? accent : new Vector4(accent.X * 0.76f, accent.Y * 0.76f, accent.Z * 0.86f, 0.94f);
        Vector4 bgHov = new(MathF.Min(1f, bg.X * 1.12f), MathF.Min(1f, bg.Y * 1.12f), MathF.Min(1f, bg.Z * 1.12f), 1f);
        Vector4 bgAct = new(bg.X * 0.86f, bg.Y * 0.86f, bg.Z * 0.86f, 1f);
        Vector4 txt = light ? Vector4.One : new Vector4(0.05f, 0.08f, 0.12f, 1f);

        ImGui.PushStyleColor(ImGuiCol.Button, bg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, bgHov);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, bgAct);
        ImGui.PushStyleColor(ImGuiCol.Text, txt);
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    private static (string Label, Vector4 Color) FormatEngineFeaturePill(
        EngineV2FeatureState state,
        bool enabledInConfig,
        Vector4 colGreen,
        Vector4 colAmber,
        Vector4 colRed) => state switch
    {
        EngineV2FeatureState.Active               => ("Active", colGreen),
        EngineV2FeatureState.ActiveKeepUiConflict => ("Active (KeepUI Conflict)", colAmber),
        EngineV2FeatureState.FallbackV1           => ("Fallback", colRed),
        _                                         => (enabledInConfig ? "Standby" : "Off (0 VRAM)", enabledInConfig ? colAmber : StudioTheme.UiTextMuted),
    };

    private static string ShortShaderDisplayName(string fileName)
    {
        string s = Path.GetFileNameWithoutExtension(fileName);
        if (s.StartsWith("Lumia_", StringComparison.OrdinalIgnoreCase))
            s = s["Lumia_".Length..];
        return s.Replace("_Studio", string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static string ShortLightTag(ShaderConnectionStatus s) => s switch
    {
        ShaderConnectionStatus.ShaderEnabled      => "Ready",
        ShaderConnectionStatus.ShaderDisabled     => "OFF",
        ShaderConnectionStatus.ReshadeEffectsOff  => "Paused",
        ShaderConnectionStatus.ShaderNotInstalled => "Missing",
        _                                         => "Offline",
    };

    private static string ShortColorTag(ColorConnectionStatus s) => s switch
    {
        ColorConnectionStatus.ConnectedAndEnabled => "Ready",
        ColorConnectionStatus.ShaderDisabled      => "OFF",
        ColorConnectionStatus.ReShadeEffectsOff   => "Paused",
        ColorConnectionStatus.ShaderNotFound      => "Missing",
        _                                         => "Offline",
    };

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
