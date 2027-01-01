using Dalamud.Configuration;

namespace LumiaStudio;

/// <summary>
/// Persistent Dalamud configuration for Lumia Studio (auto-saved via SavePluginConfig).
/// Covers GPose automation, window opacity & UI hide behavior, 3D ImGuizmo scale,
/// module defaults, and remembered toggle states across game sessions.
/// </summary>
[Serializable]
public sealed class StudioConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // --- 1. Startup & GPose Automation ---
    public bool AutoOpenInGpose { get; set; } = false;
    public bool AutoCloseOnExitGpose { get; set; } = false;
    public int StartupWorkspace { get; set; } = 0; // 0 = Hub, 1 = Lighting & GI, 2 = Camera & Color, 3 = Remember Last
    public int LastWorkspaceMode { get; set; } = 0;
    public string AutoLoadGameplayPreset { get; set; } = string.Empty;
    public string AutoLoadGposePreset { get; set; } = string.Empty;
    public bool RememberModuleStates { get; set; } = true;

    // --- 2. Interface & 3D Gizmo ---
    public float WindowBgAlpha { get; set; } = 0.94f;
    public int UiThemeId { get; set; } = 0; // 0=Obsidian Glass, 1=Sakura Dusk, 2=Nordic Frost, 3=Leica Carbon, 4=Matcha Velvet, 5=Daylight Paper, 6=Eorzean Starlight, 7=Starlight Snow, 8=Everkeep Midnight, 9=Royal Sphene Pearl, 10=Living Memory Dusk, 11=Alexandrian Gold, 12=Sharlayan Aurora, 13=Labyrinthos Astral, 14=Sharlayan Marble, 15=Tuliyollal Sunlit, 16=Tuliyollal Sunset, 17=Solution Nine, 18=Elpis Blossom, 19=Gridania Meadow, 20=Ishgard Frost, 21=Kugane Silk, 22=Il Mheg Pastel
    public string ActiveCustomThemeName { get; set; } = string.Empty;
    public List<CustomThemeDto> CustomThemes { get; set; } = [];
    public bool UiUseCustomAccent { get; set; } = false;
    public float UiCustomAccentR { get; set; } = 1.00f;
    public float UiCustomAccentG { get; set; } = 0.52f;
    public float UiCustomAccentB { get; set; } = 0.75f;
    public int UiOrnamentMotif { get; set; } = 0; // 0=None, 1=Cat Paw, 2=Starlight, 3=Paw & Starlight, 4=Sakura Petal, 5=Custom PNG, 6=Sweet Heart, 7=Crescent Moon, 9=Aetheryte Crystal
    public int UiOrnamentStyle { get; set; } = 0; // 0=Corner Watermark, 1=Subtle Tiled Pattern, 2=Header & Card Accents
    public float UiOrnamentOpacity { get; set; } = 0.22f; // 0.05 .. 0.55
    public float UiOrnamentScale { get; set; } = 1.00f;   // 0.50 .. 1.80
    public bool UiOrnamentTintWithTheme { get; set; } = true;
    public string UiOrnamentCustomFile { get; set; } = string.Empty;
    public bool KeepVisibleInGpose { get; set; } = true;
    public bool HideWithGameUi { get; set; } = true; // Scroll Lock hides window cleanly for screenshots
    public float GizmoScale { get; set; } = 1.00f;   // 0.50 .. 1.75
    public bool AutoHideGizmosOutsideLighting { get; set; } = false;
    public bool SnapRotation45 { get; set; } = false; // Global 45-deg rotation snap (Lighting & GI)

    // --- 3. Default Module Guards & Behavior ---
    public bool DefaultSsgiGposeOnly { get; set; } = true;
    public bool DefaultGodRaysGposeOnly { get; set; } = true;
    public bool DefaultDofGposeOnly { get; set; } = true;
    public bool DefaultColorGposeOnly { get; set; } = false;
    public int DefaultSpawnAnchorMode { get; set; } = 0; // 0=Camera Focus, 1=Target, 2=Local Player
    public bool DefaultAutoSyncLens { get; set; } = false;
    public bool AutoEnableShadersOnToggle { get; set; } = false;

    // --- 4. Persisted Session Module States (used when RememberModuleStates == true) ---
    public bool SavedLightActive { get; set; } = false;
    public bool SavedSsgiEnabled { get; set; } = false;
    public bool SavedSsgiGposeOnly { get; set; } = true;
    public bool SavedGodRaysEnabled { get; set; } = false;
    public bool SavedGodRaysGposeOnly { get; set; } = true;
    public bool SavedColorEnabled { get; set; } = false;
    public bool SavedColorGposeOnly { get; set; } = false;
    public bool SavedDofEnabled { get; set; } = false;
    public bool SavedDofGposeOnly { get; set; } = true;

    // --- 5. Vertical Previewer & Composition Guide ---
    public bool VerticalPreviewEnabled { get; set; } = false;
    public bool VerticalPreviewGposeOnly { get; set; } = true;
    public int VerticalPreviewRotationMode { get; set; } = 0; // 0=Auto (Camera Roll), 1=+90 CW, 2=-90 CCW, 3=0 Crop Only
    public int VerticalPreviewAspectMode { get; set; } = 0;   // 0=Full Rotated / 9:16, 1=4:5, 2=2:3, 3=3:4, 4=1:1, 5=21:9, 6=Custom
    public float VerticalPreviewCustomAspect { get; set; } = 0.5625f;
    public float VerticalPreviewScale { get; set; } = 1.00f;  // 0.45 .. 1.00
    public float VerticalPreviewMaskOpacity { get; set; } = 0.35f; // Side dimming opacity (0 = GShade clear sides, 1 = solid black)
    public float VerticalPreviewBorderOpacity { get; set; } = 0.65f;
    public float VerticalPreviewOffsetX { get; set; } = 0.0f; // -1.0 .. +1.0
    public int VerticalPreviewGuideMode { get; set; } = 1;    // 0=None, 1=Rule of Thirds, 2=Golden Ratio, 3=Center Cross, 4=Diagonals, 5=Thirds+Center, 6=Safe Zone
    public int VerticalPreviewGuideScope { get; set; } = 1;   // 0=Inside Frame Only, 1=Full Screen Width (GShade Style)
    public float VerticalPreviewGuideOpacity { get; set; } = 0.45f;
    public bool VerticalPreviewAutoHideOnScreenshot { get; set; } = true;
    public int VerticalPreviewHideDurationMs { get; set; } = 800;
    public bool VerticalPreviewUseCustomKey { get; set; } = false;
    public int VerticalPreviewKeyVk { get; set; } = 0x6B; // VK_ADD (Numpad +)
    public bool VerticalPreviewKeyShift { get; set; } = true;
    public bool VerticalPreviewKeyCtrl { get; set; } = false;
    public bool VerticalPreviewKeyAlt { get; set; } = false;
    public bool VerticalPreviewAutoCrop { get; set; } = false;          // Opt-in lossless Auto-Rotate & Auto-Crop saved screenshots
    public bool VerticalPreviewAutoCropOverwrite { get; set; } = false; // false = safe Cropped\ subfolder, true = atomic overwrite
    public string VerticalPreviewScreenshotDir { get; set; } = string.Empty; // Empty = auto-detect from ReShade.ini / GShade.ini

    // --- 6. Engine v2.0 Features ---
    public bool EnableNativePreUi { get; set; } = false; // Renders ReShade before FFXIV Nameplates & HUD (replaces FFKeepUI)
    public bool EnableGBufferCapture { get; set; } = false; // Captures FFXIV G-Buffer RT0..RT2 (Phase 3A)
    public bool GBufferUseSecondaryMrt { get; set; } = false; // false = Primary MRT (#1), true = Secondary MRT (#2)
    public bool EnablePreTonemapHdr { get; set; } = false; // Captures FFXIV Linear HDR Float RT (Phase 4 HS_HDR_SCENE)
    public bool HdrUsePostVfxCapture { get; set; } = false; // false = Scene HDR w/ Depth, true = Last Scene-Res Float RT
    public string HdrExrOutputDir { get; set; } = string.Empty; // Empty = auto-detect <Screenshots>\RAW_EXR
    public bool AutoRestackOnUpscale { get; set; } = false; // Auto-triggers 4K/8K Optical Stack when XIVWindowResizer upscales in GPose

    // --- 7. Camera Viewfinder Overlay & Screenshot Stamper ---
    public bool ViewfinderEnabled { get; set; } = false;
    public bool ViewfinderGposeOnly { get; set; } = true;
    public int ViewfinderStyle { get; set; } = 0; // 0=Mirrorless..5=Android, 6=IG Live, 7=TT Live, 8=YT Live, 9=Twitch, 10=IG Reels, 11=TT FYP
    public int ViewfinderMode { get; set; } = 0;  // 0=Photo, 1=Video (REC), 2=Broadcast (LIVE)
    public float ViewfinderOpacity { get; set; } = 0.88f; // 0.20 .. 1.00
    public float ViewfinderScale { get; set; } = 1.00f;   // 0.65 .. 1.50
    public bool ViewfinderShowGrid { get; set; } = true;
    public bool ViewfinderShowFocusBox { get; set; } = false;
    public bool ViewfinderShowHorizon { get; set; } = true;
    public bool ViewfinderShowTelemetry { get; set; } = true;
    public bool ViewfinderShowDateStamp { get; set; } = false;
    public bool ViewfinderCinemaMatte { get; set; } = false;
    public bool ViewfinderStampToScreenshot { get; set; } = true;
    public bool ViewfinderStampOverwrite { get; set; } = false;
    public bool ViewfinderAutoHideLiveOnScreenshot { get; set; } = true;
    public string ViewfinderScreenshotDir { get; set; } = string.Empty;
    public string ViewfinderCustomCameraLabel { get; set; } = string.Empty;

    // --- 7A. Social Live Broadcast HUD (Instagram Live & TikTok Live) ---
    public string ViewfinderLiveViewers { get; set; } = "1.4K";
    public string ViewfinderLiveLikes { get; set; } = "12.4K";
    public string ViewfinderLiveAvatarFile { get; set; } = string.Empty; // Filename inside LiveAvatars\ (or full path)
    public float ViewfinderLiveAvatarCropZoom { get; set; } = 1.0f;      // 1.0 .. 4.0 circular avatar zoom
    public float ViewfinderLiveAvatarCropOffsetX { get; set; } = 0.0f;   // -0.5 .. +0.5 normalized horizontal pan
    public float ViewfinderLiveAvatarCropOffsetY { get; set; } = 0.0f;   // -0.5 .. +0.5 normalized vertical pan
    public int ViewfinderLiveMaxComments { get; set; } = 6; // 0 .. 10 visible chat lines
    // Keep null by default so Newtonsoft.Json does not append saved entries onto a pre-populated list on reload
    public List<LiveChatEntry>? ViewfinderLiveComments { get; set; }

    // --- 7A2. Social Feed Overlays (Instagram Reels & TikTok FYP) ---
    public string ViewfinderSocialCaption { get; set; } = "Golden hour vibes in Eorzea #ffxiv #gpose";
    public string ViewfinderSocialAudio { get; set; } = "Original Audio · Lumia Studio";
    public string ViewfinderSocialComments { get; set; } = "1,747";
    public string ViewfinderSocialBookmarks { get; set; } = "90.1K";
    public string ViewfinderSocialShares { get; set; } = "85.8K";

    // Legacy single-overlay fields kept for automatic one-time migration to StickerLayers
    public bool ViewfinderCustomPngEnabled { get; set; } = false;
    public string ViewfinderCustomPngFile { get; set; } = string.Empty;
    public float ViewfinderCustomPngPosX { get; set; } = 0.50f;
    public float ViewfinderCustomPngPosY { get; set; } = 0.50f;
    public float ViewfinderCustomPngScale { get; set; } = 0.25f;
    public float ViewfinderCustomPngOpacity { get; set; } = 1.00f;

    // --- 7B. Standalone Multi-Layer Stickers Module ---
    public bool StickersEnabled { get; set; } = false;
    public bool StickersGposeOnly { get; set; } = true;
    public bool StickersAboveViewfinder { get; set; } = true;
    public bool StickersStampToScreenshot { get; set; } = true;
    public List<StickerLayerConfig> StickerLayers { get; set; } = [];

    // --- 8. QoL Preferences (Favorites, Compact Mini Bar, Experimental & First-Run Welcome) ---
    public bool EnableExperimentalFeatures { get; set; } = false; // Opt-in: Long Exposure, Color Lab, Skin Retouching & 16-bit RAW EXR
    public int HistogramMode { get; set; } = 0;         // 0=RGB Overlay, 1=Luma Only, 2=RGB Split
    public bool HistogramLogScale { get; set; } = true; // true=Log/Sqrt perceptual scale, false=Linear
    public float HistogramOpacity { get; set; } = 0.90f;// 0.35 .. 1.00 floating window opacity
    public bool HistogramLocked { get; set; } = false;  // true=Click-through locked over GPose viewport
    public bool CompactBarMode { get; set; } = false;
    public bool HasSeenWelcomePopup { get; set; } = false;
    public string LastSeenPatchNotesVersion { get; set; } = string.Empty;
    public bool CompanionMode { get; set; } = false; // false = All-in-One, true = Companion (Mix & Match)
    public string LastCompanionPresetPath { get; set; } = string.Empty; // Remembers last external preset used in Companion Mode
    public bool? SavedAllInOneNativePreUi { get; set; } = null; // Remembers Native Pre-UI preference in All-in-One Studio mode
    public Dictionary<string, bool> CompanionPresetNativePreUi { get; set; } = new(StringComparer.OrdinalIgnoreCase); // Per-preset Native Pre-UI state in Companion Mode
    public List<string> FavoriteCameraProfiles { get; set; } = [];
    public List<string> FavoriteStarterLooks { get; set; } = [];
    public List<string> LutHubExternalDirs { get; set; } = [];
    public List<string> FavoriteLutPaths { get; set; } = [];
    public Dictionary<string, string> PresetGroupColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void ResetToDefaults()
    {
        AutoOpenInGpose = false;
        AutoCloseOnExitGpose = false;
        StartupWorkspace = 0;
        LastWorkspaceMode = 0;
        AutoLoadGameplayPreset = string.Empty;
        AutoLoadGposePreset = string.Empty;
        RememberModuleStates = true;

        WindowBgAlpha = 0.94f;
        UiThemeId = 0;
        ActiveCustomThemeName = string.Empty;
        UiUseCustomAccent = false;
        UiCustomAccentR = 1.00f;
        UiCustomAccentG = 0.52f;
        UiCustomAccentB = 0.75f;
        UiOrnamentMotif = 0;
        UiOrnamentStyle = 0;
        UiOrnamentOpacity = 0.22f;
        UiOrnamentScale = 1.00f;
        UiOrnamentTintWithTheme = true;
        UiOrnamentCustomFile = string.Empty;
        KeepVisibleInGpose = true;
        HideWithGameUi = true;
        GizmoScale = 1.00f;
        AutoHideGizmosOutsideLighting = false;
        SnapRotation45 = false;

        DefaultSsgiGposeOnly = true;
        DefaultGodRaysGposeOnly = true;
        DefaultDofGposeOnly = true;
        DefaultColorGposeOnly = false;
        DefaultSpawnAnchorMode = 0;
        DefaultAutoSyncLens = false;
        AutoEnableShadersOnToggle = false;
        HistogramMode = 0;
        HistogramLogScale = true;
        HistogramOpacity = 0.90f;
        HistogramLocked = false;

        VerticalPreviewEnabled = false;
        VerticalPreviewGposeOnly = true;
        VerticalPreviewRotationMode = 0;
        VerticalPreviewAspectMode = 0;
        VerticalPreviewCustomAspect = 0.5625f;
        VerticalPreviewScale = 1.00f;
        VerticalPreviewMaskOpacity = 0.35f;
        VerticalPreviewBorderOpacity = 0.65f;
        VerticalPreviewOffsetX = 0.0f;
        VerticalPreviewGuideMode = 1;
        VerticalPreviewGuideScope = 1;
        VerticalPreviewGuideOpacity = 0.45f;
        VerticalPreviewAutoHideOnScreenshot = true;
        VerticalPreviewHideDurationMs = 800;
        VerticalPreviewUseCustomKey = false;
        VerticalPreviewKeyVk = 0x6B;
        VerticalPreviewKeyShift = true;
        VerticalPreviewKeyCtrl = false;
        VerticalPreviewKeyAlt = false;
        VerticalPreviewAutoCrop = false;
        VerticalPreviewAutoCropOverwrite = false;
        VerticalPreviewScreenshotDir = string.Empty;

        EnableNativePreUi = false;
        EnableGBufferCapture = false;
        GBufferUseSecondaryMrt = false;
        EnablePreTonemapHdr = false;
        HdrUsePostVfxCapture = false;
        HdrExrOutputDir = string.Empty;
        AutoRestackOnUpscale = false;

        EnableExperimentalFeatures = false;
        CompanionMode = false;
        LastCompanionPresetPath = string.Empty;
        CompactBarMode = false;
        SavedAllInOneNativePreUi = null;
        CompanionPresetNativePreUi ??= new(StringComparer.OrdinalIgnoreCase);
        CompanionPresetNativePreUi.Clear();

        ViewfinderEnabled = false;
        ViewfinderGposeOnly = true;
        ViewfinderStyle = 0;
        ViewfinderMode = 0;
        ViewfinderOpacity = 0.88f;
        ViewfinderScale = 1.00f;
        ViewfinderShowGrid = true;
        ViewfinderShowFocusBox = false;
        ViewfinderShowHorizon = true;
        ViewfinderShowTelemetry = true;
        ViewfinderShowDateStamp = false;
        ViewfinderCinemaMatte = false;
        ViewfinderStampToScreenshot = true;
        ViewfinderStampOverwrite = false;
        ViewfinderAutoHideLiveOnScreenshot = true;
        ViewfinderScreenshotDir = string.Empty;
        ViewfinderCustomCameraLabel = string.Empty;
        ViewfinderLiveViewers = "1.4K";
        ViewfinderLiveLikes = "12.4K";
        ViewfinderLiveAvatarFile = string.Empty;
        ViewfinderLiveAvatarCropZoom = 1.0f;
        ViewfinderLiveAvatarCropOffsetX = 0.0f;
        ViewfinderLiveAvatarCropOffsetY = 0.0f;
        ViewfinderLiveMaxComments = 6;
        ViewfinderLiveComments = LiveChatEntry.CreateDefaults();
        ViewfinderSocialCaption = "Golden hour vibes in Eorzea #ffxiv #gpose";
        ViewfinderSocialAudio = "Original Audio · Lumia Studio";
        ViewfinderSocialComments = "1,747";
        ViewfinderSocialBookmarks = "90.1K";
        ViewfinderSocialShares = "85.8K";
        ViewfinderCustomPngEnabled = false;
        ViewfinderCustomPngFile = string.Empty;
        ViewfinderCustomPngPosX = 0.50f;
        ViewfinderCustomPngPosY = 0.50f;
        ViewfinderCustomPngScale = 0.25f;
        ViewfinderCustomPngOpacity = 1.00f;

        StickersEnabled = false;
        StickersGposeOnly = true;
        StickersAboveViewfinder = true;
        StickersStampToScreenshot = true;
        StickerLayers = [];
    }
}

[Serializable]
public sealed class StickerLayerConfig
{
    public bool Enabled { get; set; } = true;
    public string FileName { get; set; } = string.Empty;
    public float PosX { get; set; } = 0.50f;       // 0.0 .. 1.0
    public float PosY { get; set; } = 0.50f;       // 0.0 .. 1.0
    public float Scale { get; set; } = 0.28f;      // 0.04 .. 2.00 (fraction of frame height)
    public float Opacity { get; set; } = 1.00f;    // 0.05 .. 1.00
    public float RotationDeg { get; set; } = 0.0f; // -180 .. +180 (clockwise)

    public StickerLayerConfig Clone() => new()
    {
        Enabled = Enabled,
        FileName = FileName,
        PosX = PosX,
        PosY = PosY,
        Scale = Scale,
        Opacity = Opacity,
        RotationDeg = RotationDeg,
    };
}

[Serializable]
public sealed class CustomThemeDto
{
    public string Name { get; set; } = "My Theme";
    public bool IsLight { get; set; }
    public float[] WinBg { get; set; } = [0.055f, 0.060f, 0.090f];
    public float[] ChildBg { get; set; } = [0.085f, 0.095f, 0.140f];
    public float[] PopupBg { get; set; } = [0.070f, 0.078f, 0.115f];
    public float[] TitleBg { get; set; } = [0.045f, 0.050f, 0.075f];
    public float[] FrameBg { get; set; } = [0.115f, 0.128f, 0.190f];
    public float[] ButtonBg { get; set; } = [0.135f, 0.150f, 0.220f];
    public float[] CardTop { get; set; } = [0.110f, 0.122f, 0.180f];
    public float[] CardBot { get; set; } = [0.070f, 0.078f, 0.118f];
    public float[] Text { get; set; } = [0.950f, 0.960f, 0.985f, 1.00f];
    public float[] TextDisabled { get; set; } = [0.580f, 0.620f, 0.720f, 0.94f];
    public float[] Border { get; set; } = [0.640f, 0.740f, 1.000f, 0.25f];
    public float[] AccentHub { get; set; } = [0.640f, 0.740f, 1.000f, 1.00f];
    public float[] AccentLighting { get; set; } = [1.000f, 0.780f, 0.300f, 1.00f];
    public float[] AccentColor { get; set; } = [0.300f, 0.850f, 1.000f, 1.00f];
    public float[] AccentSettings { get; set; } = [0.640f, 0.740f, 1.000f, 1.00f];
    public float[] AccentStage { get; set; } = [0.350f, 0.920f, 0.680f, 1.00f];
    public float[] AccentComposer { get; set; } = [0.760f, 0.580f, 1.000f, 1.00f];
}
