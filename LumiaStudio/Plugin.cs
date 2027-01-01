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

public sealed partial class Plugin : IDalamudPlugin
{
    public string Name => "Lumia Studio";

    private const string CmdStudio = "/lumia";
    private const string CmdAlt    = "/lumiastudio";
    private const string CmdLight  = "/llight";
    private const string CmdColor  = "/lcolor";
    private const string CmdGrade  = "/lgrade";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly ITargetManager _targetManager;
    private readonly IClientState _clientState;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;

    // Shared 3D Camera & Target Tracker (1x/frame for all 5 channels!)
    private readonly SharedCameraTracker _cam = new();

    // 5-Channel Bridge IPCs + Companion IES Photometric Manager + Auto-Loaded Embedded Bridge & Opt-In Shader Installer
    private readonly BridgeIpc? _lightIpc;
    private readonly ColorBridgeIpc? _colorIpc;
    private readonly ColorLutBridgeIpc? _colorLutIpc;
    private readonly ColorLutLiveBakeIpc? _colorLutBakeIpc;
    private readonly LiveHistogramBridgeIpc? _liveHistogramIpc;
    private readonly OpticsBridgeIpc? _opticsIpc;
    private readonly SsgiBridgeIpc? _ssgiIpc;
    private readonly GodRaysBridgeIpc? _godRaysIpc;
    private readonly VerticalPreviewBridgeIpc? _vertPrevIpc;
    private readonly StageDepthBridgeIpc? _stageDepthIpc;
    private readonly ParticlesBridgeIpc? _particlesIpc;
    private readonly EngineV2BridgeIpc? _engineV2Ipc;
    private readonly HdrExrBridgeIpc? _hdrExrIpc;
    private readonly ReShadeComposerIpc? _composerIpc;
    private readonly StackedDofController? _stackedDof;
    private readonly LongExposureController _longExposure = new();
    private readonly GposeTimeLapseDriver _timeLapseDriver = new();
    private readonly IesProfileManager? _iesManager;
    private readonly EmbeddedBridgeLoader? _bridgeLoader;
    private readonly ShaderInstaller? _shaderInstaller;
    private readonly List<string> _registeredCommands = [];
    private bool _eventsSubscribed;
    private bool _disposed;
    private long _lastUpdateErrorLogMs;
    private long _lastDrawErrorLogMs;

    // Unified States
    private readonly StudioState _studioState = new();
    private readonly SsgiState _ssgiState = new();
    private readonly GodRaysState _godRaysState = new();
    private readonly ColorState _colorState = new();
    private readonly CameraCatalog _cameraCatalog = new();
    private readonly StageDepthState _stageDepthState;
    private readonly ParticlesState _particlesState = new();

    // Persistent Config & Settings View
    private readonly StudioConfig _config;
    private readonly SettingsView _settingsView = new();
    private readonly WelcomePopupView _welcomePopup = new();
    private readonly ThemeBuilderView _themeBuilder = new();
    private bool _themeBuilderOpen = false;
    private readonly PresetProfileWindow _presetProfileWindow = new();
    private readonly VerticalPreviewerOverlay _verticalPreviewer;
    private readonly CameraViewfinderOverlay _cameraViewfinder;
    private readonly StickerOverlay _stickerOverlay;
    private readonly LiveHistogramOverlay _liveHistogramOverlay = new();
    private readonly string _configRoot;
    private readonly string _lightPresetDir;
    private readonly string _colorPresetDir;

    // Modular Workspaces
    private readonly LightingView _lightingView;
    private readonly ColorView _colorView;
    private readonly StageView _stageView;
    private readonly PresetComposerView _composerView = new();

    // Full-Scene Presets
    private readonly string _scenePresetDir;
    private string _newSceneName = string.Empty;
    private string _sceneSearch = string.Empty;
    private string _lastLoadedSceneName = string.Empty;
    private string _sceneToast = string.Empty;
    private string[] _sceneFiles = [];
    private UserPresetSnapshot _sceneStore = UserPresetSnapshot.Empty;
    private string _selectedSceneGroup = string.Empty;
    private string _newSceneGroup = string.Empty;
    private string _moveSceneNewGroup = string.Empty;
    private readonly HashSet<string> _collapsedSceneGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly PresetSelectionState _sceneSelection = new();

    // Live UI & Bridge Status
    private bool _startupConfigApplied = false;
    private bool _windowOpen = false;
    private bool _miniBarOpen = false;
    private bool _welcomePopupOpen = false;
    private int _workspaceMode = 0; // 0 = Studio Hub, 1 = Lighting & GI, 2 = Camera & Color, 3 = Settings
    private int _hubSubTab = 0;     // 0 = Full Scene Presets, 1 = User Guide, 2 = Patch Notes
    private bool _popoutLighting = false;
    private bool _popoutColor = false;
    private bool _popoutStage = false;
    private bool _holdCompareOriginal = false;
    private bool _wasInGpose = false;
    private bool _prevLightOn, _prevSsgiOn, _prevGodRaysOn, _prevColorOn, _prevDofOn;
    private float _lastEffectiveFocalMm = 50f;
    private Vector2 _lastEffectiveFocusUV = new(0.5f, 0.45f);

    private ShaderConnectionStatus _lightStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _colorStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _opticsStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _ssgiStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _godRaysStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _vertPrevStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _stageDepthStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _particlesStatus = ShaderConnectionStatus.BridgeNotInstalled;

    private uint _lightEnableReqSeq = 0;
    private uint _colorEnableReqSeq = 0;
    private uint _opticsEnableReqSeq = 0;
    private uint _ssgiEnableReqSeq = 0;
    private uint _godRaysEnableReqSeq = 0;
    private uint _vertPrevEnableReqSeq = 0;
    private uint _stageDepthEnableReqSeq = 0;
    private uint _particlesEnableReqSeq = 0;

    // 1-Click ReShade/GShade Reload state (Bridge v1.0.0+ full, v1.3.2+ Smart Fast Reload)
    private uint _reshadeReloadSeqCounter = 0;
    private uint _reshadeReloadReqSeq = 0;
    private bool _reshadeReloadPending = false;
    private uint _reshadeReloadBaseline = 0;
    private long _reshadeReloadCooldownUntilMs = 0;
    private long _reshadeReloadDeadlineMs = 0;
    private long _reshadeReloadNoticeUntilMs = 0;
    private string _reshadeReloadNotice = string.Empty;
    private bool _shaderUpdateBannerDismissed = false;
    private bool _devSimulateShaderUpdate = false;
    private MixMatchConflictFlags _dismissedConflictFlags = MixMatchConflictFlags.None;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IClientState clientState,
        IChatGui chatGui,
        IKeyState keyState,
        ISigScanner sigScanner,
        IGameInteropProvider gameInterop,
        ITextureProvider textureProvider,
        IPluginLog pluginLog)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _objectTable = objectTable;
        _targetManager = targetManager;
        _clientState = clientState;
        _chatGui = chatGui;
        _log = pluginLog;

        try
        {
            _config = _pluginInterface.GetPluginConfig() as StudioConfig ?? new StudioConfig();
            if (_config.ViewfinderLiveComments == null)
            {
                _config.ViewfinderLiveComments = LiveChatEntry.CreateDefaults();
            }
            else if (_config.ViewfinderLiveComments.Count > 10)
            {
                // Auto-heal configs inflated by Newtonsoft.Json list-append on previous reloads
                var dedup = new List<LiveChatEntry>(10);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in _config.ViewfinderLiveComments)
                {
                    if (entry == null) continue;
                    string key = $"{entry.Username}\u001F{entry.Message}";
                    if (seen.Add(key))
                    {
                        dedup.Add(entry);
                        if (dedup.Count >= 10) break;
                    }
                }
                _config.ViewfinderLiveComments = dedup;
                _pluginInterface.SavePluginConfig(_config);
            }

            _configRoot     = _pluginInterface.ConfigDirectory.FullName;
            _lightPresetDir = Path.Combine(_configRoot, "Presets");
            _colorPresetDir = Path.Combine(_configRoot, "ColorPresets");
            _scenePresetDir = Path.Combine(_configRoot, "FullScenePresets");
            Directory.CreateDirectory(_lightPresetDir);
            Directory.CreateDirectory(_colorPresetDir);
            Directory.CreateDirectory(_scenePresetDir);
            RefreshScenePresetList();

            BridgeAbiContract.VerifyAll();

            _lightIpc   = new BridgeIpc();
            _colorIpc   = new ColorBridgeIpc();
            _colorLutIpc = new ColorLutBridgeIpc();
            _colorLutBakeIpc = new ColorLutLiveBakeIpc();
            _liveHistogramIpc = new LiveHistogramBridgeIpc();
            _opticsIpc  = new OpticsBridgeIpc();
            _ssgiIpc    = new SsgiBridgeIpc();
            _godRaysIpc = new GodRaysBridgeIpc();
            _vertPrevIpc = new VerticalPreviewBridgeIpc();
            _stageDepthIpc = new StageDepthBridgeIpc();
            _particlesIpc = new ParticlesBridgeIpc();
            _engineV2Ipc = new EngineV2BridgeIpc(_configRoot);
            _hdrExrIpc = new HdrExrBridgeIpc(Path.Combine(_configRoot, "RAW_EXR"));
            _hdrExrIpc.OnChatNotify = (ok, msg) =>
            {
                if (ok) _chatGui.Print($"[Lumia Studio] {msg}");
                else _chatGui.PrintError($"[Lumia Studio] {msg}");
            };
            _composerIpc = new ReShadeComposerIpc();
            _stackedDof = new StackedDofController(sigScanner, gameInterop, pluginLog);
            _iesManager = new IesProfileManager(Path.Combine(_configRoot, "IESProfiles"));

            // Auto-load bundled ReShade bridge from plugin folder (shadow-copied to pluginConfigs\...\bridge_cache\)
            string pluginDir = _pluginInterface.AssemblyLocation.DirectoryName
                            ?? Path.GetDirectoryName(typeof(Plugin).Assembly.Location)
                            ?? AppContext.BaseDirectory;
            _bridgeLoader = new EmbeddedBridgeLoader(pluginDir, _configRoot);
            _bridgeLoader.Initialize();
            _log.Info($"Bridge loader state: {_bridgeLoader.State} ({_bridgeLoader.DetailMessage})");
            _shaderInstaller = new ShaderInstaller(pluginDir, _configRoot, _bridgeLoader.ReShadeBasePath);
            _verticalPreviewer = new VerticalPreviewerOverlay(_bridgeLoader.ReShadeBasePath);
            _cameraViewfinder = new CameraViewfinderOverlay(_bridgeLoader.ReShadeBasePath, _configRoot, textureProvider);
            _stickerOverlay = new StickerOverlay(pluginDir, _configRoot, textureProvider);
            _stickerOverlay.MigrateLegacyIfNeeded(_config, SaveConfig);
            _verticalPreviewer.SetOnAutoCroppedScreenshot(path => _cameraViewfinder.OnAutoCroppedScreenshot(path));
            _stageDepthState = new StageDepthState(pluginDir, _configRoot);
            _particlesState.InitializeSpriteLibrary(pluginDir, _configRoot);

            _lightingView = new LightingView(_studioState, _ssgiState, _godRaysState, _cam, _clientState, _targetManager, _objectTable, _lightPresetDir, _iesManager, keyState, _config, SaveConfig, _presetProfileWindow);
            _colorView    = new ColorView(
                _colorState, _cameraCatalog, _cam, _clientState, _colorPresetDir,
                _stackedDof, _config, SaveConfig, _presetProfileWindow,
                _longExposure, _timeLapseDriver, _engineV2Ipc, _hdrExrIpc,
                () => TriggerHdrExrCapture(notifyChat: false),
                () => _verticalPreviewer?.DetectedScreenshotDir ?? string.Empty);
            _stageView    = new StageView(textureProvider);
            StudioTheme.InitializeOrnamentTextures(_configRoot, textureProvider);

            ApplyConfigOnStartup();
            RegisterCommands();
            ApplyRuntimeUiSettings();

            _wasInGpose = _clientState.IsGPosing;
            _framework.Update += OnFrameworkUpdate;
            _pluginInterface.UiBuilder.Draw += OnDrawUi;
            _pluginInterface.UiBuilder.OpenMainUi += OnOpenUi;
            _pluginInterface.UiBuilder.OpenConfigUi += OnOpenConfigUi;
            _eventsSubscribed = true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Lumia Studio failed during initialization; cleaning up partial resources.");
            Dispose();
            throw;
        }
    }

    private void SaveConfig()
    {
        try { _pluginInterface.SavePluginConfig(_config); }
        catch (Exception ex) { _log.Warning(ex, "Failed to save StudioConfig."); }
    }

    private void ApplyRuntimeUiSettings()
    {
        _pluginInterface.UiBuilder.DisableGposeUiHide = _config.KeepVisibleInGpose;
        _pluginInterface.UiBuilder.DisableUserUiHide  = !_config.HideWithGameUi;
    }

    private void ApplyModuleDefaultsNow()
    {
        _ssgiState.GposeOnly = _config.DefaultSsgiGposeOnly;
        _godRaysState.GposeOnly = _config.DefaultGodRaysGposeOnly;
        _colorState.DoFGposeOnly = _config.DefaultDofGposeOnly;
        _colorState.RestrictToGposeOnly = _config.DefaultColorGposeOnly;
        _studioState.SpawnAnchorMode = Math.Clamp(_config.DefaultSpawnAnchorMode, 0, 2);
        _colorState.AutoSyncLensWithCamera = _config.DefaultAutoSyncLens;
        if (_stackedDof != null)
            _stackedDof.AutoRestackOnUpscale = _config.AutoRestackOnUpscale;
        PersistModuleStatesIfChanged();
    }

    private void ApplyConfigOnStartup()
    {
        _workspaceMode = _config.StartupWorkspace switch
        {
            1 => 1,
            2 => 2,
            3 => Math.Clamp(_config.LastWorkspaceMode, 0, 2),
            _ => 0,
        };

        _studioState.SpawnAnchorMode = Math.Clamp(_config.DefaultSpawnAnchorMode, 0, 2);
        _colorState.AutoSyncLensWithCamera = _config.DefaultAutoSyncLens;
        if (_stackedDof != null)
            _stackedDof.AutoRestackOnUpscale = _config.AutoRestackOnUpscale;

        if (_config.RememberModuleStates)
        {
            _studioState.BridgeActive       = _config.SavedLightActive;
            _ssgiState.Enabled              = _config.SavedSsgiEnabled;
            _ssgiState.GposeOnly            = _config.SavedSsgiGposeOnly;
            _godRaysState.Enabled           = _config.SavedGodRaysEnabled;
            _godRaysState.GposeOnly         = _config.SavedGodRaysGposeOnly;
            _colorState.GradingEnabled      = _config.SavedColorEnabled;
            _colorState.RestrictToGposeOnly = _config.SavedColorGposeOnly;
            _colorState.DoFEnabled          = _config.SavedDofEnabled;
            _colorState.DoFGposeOnly        = _config.SavedDofGposeOnly;
        }
        else
        {
            _ssgiState.GposeOnly            = _config.DefaultSsgiGposeOnly;
            _godRaysState.GposeOnly         = _config.DefaultGodRaysGposeOnly;
            _colorState.DoFGposeOnly        = _config.DefaultDofGposeOnly;
            _colorState.RestrictToGposeOnly = _config.DefaultColorGposeOnly;
        }

        if (!string.IsNullOrWhiteSpace(_config.AutoLoadGameplayPreset) &&
            SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{_config.AutoLoadGameplayPreset}.json", out string autoPath) &&
            File.Exists(autoPath))
        {
            LoadFullScenePreset(autoPath);
        }

        _prevLightOn   = _studioState.BridgeActive;
        _prevSsgiOn    = _ssgiState.Enabled;
        _prevGodRaysOn = _godRaysState.Enabled;
        _prevColorOn   = _colorState.GradingEnabled;
        _prevDofOn     = _colorState.DoFEnabled;
        _startupConfigApplied = true;
    }

    private void PersistModuleStatesIfChanged()
    {
        if (!_config.RememberModuleStates) return;

        bool changed =
            _config.SavedLightActive        != _studioState.BridgeActive ||
            _config.SavedSsgiEnabled        != _ssgiState.Enabled ||
            _config.SavedSsgiGposeOnly      != _ssgiState.GposeOnly ||
            _config.SavedGodRaysEnabled     != _godRaysState.Enabled ||
            _config.SavedGodRaysGposeOnly   != _godRaysState.GposeOnly ||
            _config.SavedColorEnabled       != _colorState.GradingEnabled ||
            _config.SavedColorGposeOnly     != _colorState.RestrictToGposeOnly ||
            _config.SavedDofEnabled         != _colorState.DoFEnabled ||
            _config.SavedDofGposeOnly       != _colorState.DoFGposeOnly;

        if (!changed) return;

        _config.SavedLightActive        = _studioState.BridgeActive;
        _config.SavedSsgiEnabled        = _ssgiState.Enabled;
        _config.SavedSsgiGposeOnly      = _ssgiState.GposeOnly;
        _config.SavedGodRaysEnabled     = _godRaysState.Enabled;
        _config.SavedGodRaysGposeOnly   = _godRaysState.GposeOnly;
        _config.SavedColorEnabled       = _colorState.GradingEnabled;
        _config.SavedColorGposeOnly     = _colorState.RestrictToGposeOnly;
        _config.SavedDofEnabled         = _colorState.DoFEnabled;
        _config.SavedDofGposeOnly       = _colorState.DoFGposeOnly;
        SaveConfig();
    }

    private void TryRegisterCommand(string command, CommandInfo info)
    {
        try
        {
            if (_commandManager.AddHandler(command, info))
                _registeredCommands.Add(command);
            else
                _log.Warning($"Could not register command '{command}' (already registered by another plugin).");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, $"Exception while registering command '{command}'.");
        }
    }

    private void OpenWelcomePopup()
    {
        if (_shaderInstaller != null)
        {
            if (!string.IsNullOrWhiteSpace(_shaderInstaller.DetectedTargetDir))
                _shaderInstaller.RefreshStatuses(_shaderInstaller.DetectedTargetDir);
            if (!string.IsNullOrWhiteSpace(_shaderInstaller.DetectedPresetDir))
                _shaderInstaller.RefreshPresetStatuses(_shaderInstaller.DetectedPresetDir);
        }
        _welcomePopup.ResetToStart();
        _welcomePopupOpen = true;
    }

    private void HandleMainCommand(string args)
    {
        string sub = args.Trim();
        if (sub.Equals("welcome", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("setup", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("wizard", StringComparison.OrdinalIgnoreCase))
        {
            OpenWelcomePopup();
            return;
        }
        if (sub.Equals("patchglow", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("glow", StringComparison.OrdinalIgnoreCase))
        {
            _config.LastSeenPatchNotesVersion = string.Empty;
            SaveConfig();
            if (_hubSubTab == 2) _hubSubTab = 0;
            _windowOpen = true;
            return;
        }
        if (sub.Equals("shaderupdate", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("fxupdate", StringComparison.OrdinalIgnoreCase))
        {
            _devSimulateShaderUpdate = !_devSimulateShaderUpdate;
            _shaderUpdateBannerDismissed = false;
            _windowOpen = true;
            return;
        }
        if (sub.Equals("themebuilder", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("theme", StringComparison.OrdinalIgnoreCase))
        {
            _themeBuilderOpen = !_themeBuilderOpen;
            if (!_themeBuilderOpen)
                _themeBuilder.ClearPreview();
            return;
        }
        if (sub.Equals("exr", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("raw", StringComparison.OrdinalIgnoreCase))
        {
            string res = TriggerHdrExrCapture(notifyChat: true);
            if (_hdrExrIpc == null || !_hdrExrIpc.IsCapturePending)
                _chatGui.PrintError($"[Lumia Studio] {res}");
            return;
        }
        if (sub.Equals("mini", StringComparison.OrdinalIgnoreCase) ||
            sub.Equals("minibar", StringComparison.OrdinalIgnoreCase))
        {
            if (_miniBarOpen)
            {
                _windowMorph.Cancel();
                _miniBarOpen = false;
            }
            else
            {
                TransitionToMiniBar();
            }
            return;
        }
        if (!_config.HasSeenWelcomePopup && !_windowOpen)
        {
            if (_welcomePopupOpen)
                _welcomePopupOpen = false;
            else
                OpenWelcomePopup();
            return;
        }
        if (_windowOpen)
        {
            _windowMorph.Cancel();
            _windowOpen = false;
        }
        else
        {
            TransitionToMainWindow();
        }
    }

    private string TriggerHdrExrCapture(bool notifyChat)
    {
        if (!_config.EnableExperimentalFeatures)
            return "Enable 'Experimental Features' in Settings -> General & UI first to use 16-bit RAW EXR export.";
        if (_hdrExrIpc == null)
            return "RAW EXR exporter is unavailable.";
        if (!_config.EnablePreTonemapHdr)
            return "Enable 'Native Pre-Tonemap Linear HDR' in Settings -> Engine v2.0 first to capture 16-bit RAW EXR.";
        if (_engineV2Ipc == null || !_engineV2Ipc.IsBridgeAlive)
            return "ReShade Bridge is not connected yet.";
        if (_engineV2Ipc.PreTonemapState != EngineV2FeatureState.Active)
            return "Pre-Tonemap HDR buffer is not active yet (enter an active 3D scene first).";

        string outDir = _hdrExrIpc.ResolveOutputDirectory(
            _config.HdrExrOutputDir,
            _verticalPreviewer?.DetectedScreenshotDir);
        _hdrExrIpc.RequestCapture(outDir, notifyChat, out string msg);
        return msg;
    }

    private void RegisterCommands()
    {
        TryRegisterCommand(CmdStudio, new CommandInfo((_, args) => HandleMainCommand(args))
        {
            HelpMessage = "Open Lumia Studio ('/lumia setup' Wizard, '/lumia mini' Mini Bar, '/lumia exr' Capture 16-bit RAW HDR)."
        });
        TryRegisterCommand(CmdAlt, new CommandInfo((_, args) => HandleMainCommand(args))
        {
            HelpMessage = "Open Lumia Studio."
        });
        TryRegisterCommand(CmdLight, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 1) { _windowMorph.Cancel(); _windowOpen = false; }
            else TransitionToMainWindow(targetWorkspace: 1);
        })
        {
            HelpMessage = "Open Lumia Studio directly in Lighting & GI mode."
        });
        TryRegisterCommand(CmdColor, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) { _windowMorph.Cancel(); _windowOpen = false; }
            else TransitionToMainWindow(targetWorkspace: 2);
        })
        {
            HelpMessage = "Open Lumia Studio directly in Camera & Color mode."
        });
        TryRegisterCommand(CmdGrade, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) { _windowMorph.Cancel(); _windowOpen = false; }
            else TransitionToMainWindow(targetWorkspace: 2);
        })
        {
            HelpMessage = "Open Lumia Studio directly in Camera & Color mode."
        });
    }

    private void OnOpenUi()
    {
        if (!_config.HasSeenWelcomePopup && !_windowOpen)
        {
            OpenWelcomePopup();
            return;
        }
        TransitionToMainWindow();
    }
    private void OnOpenConfigUi()
    {
        _workspaceMode = 3;
        _windowOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _themeBuilder.ClearPreview(); } catch { }

        static void SafeDispose(IDisposable? d) { try { d?.Dispose(); } catch { } }

        try
        {
            if (_config != null && _startupConfigApplied)
            {
                PersistModuleStatesIfChanged();
                SaveConfig();
            }
        }
        catch { }

        if (_eventsSubscribed)
        {
            try
            {
                _pluginInterface.UiBuilder.DisableGposeUiHide = false;
                _pluginInterface.UiBuilder.DisableUserUiHide = false;
                _pluginInterface.UiBuilder.Draw -= OnDrawUi;
                _pluginInterface.UiBuilder.OpenMainUi -= OnOpenUi;
                _pluginInterface.UiBuilder.OpenConfigUi -= OnOpenConfigUi;
                _framework.Update -= OnFrameworkUpdate;
            }
            catch { }
            _eventsSubscribed = false;
        }

        foreach (string cmd in _registeredCommands)
        {
            try { _commandManager.RemoveHandler(cmd); } catch { }
        }
        _registeredCommands.Clear();

        SafeDispose(_cameraViewfinder);
        StudioTheme.ClearOrnamentTextureCache();
        SafeDispose(_verticalPreviewer);
        SafeDispose(_bridgeLoader);
        SafeDispose(_iesManager);
        SafeDispose(_timeLapseDriver);
        SafeDispose(_stackedDof);
        SafeDispose(_composerView);
        SafeDispose(_composerIpc);
        SafeDispose(_hdrExrIpc);
        SafeDispose(_engineV2Ipc);
        SafeDispose(_particlesIpc);
        SafeDispose(_stageDepthIpc);
        SafeDispose(_vertPrevIpc);
        SafeDispose(_godRaysIpc);
        SafeDispose(_ssgiIpc);
        SafeDispose(_opticsIpc);
        SafeDispose(_liveHistogramIpc);
        SafeDispose(_colorLutBakeIpc);
        SafeDispose(_colorLutIpc);
        SafeDispose(_colorIpc);
        SafeDispose(_lightIpc);
    }
}
