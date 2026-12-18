using System.Numerics;

namespace LumiaStudio;

/// <summary>
/// Undo/Redo history stack for the Stage &amp; Framing workspace
/// (Stage Depth, 3D Particles, Viewfinder, Stickers, and Vertical Preview).
/// </summary>
public sealed class StageHistory
{
    private const int MaxEntries = 40;

    private readonly List<Snapshot> _undo = new(MaxEntries);
    private readonly List<Snapshot> _redo = new(MaxEntries);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    public void PushSnapshot(StageDepthState stage, ParticlesState particles, StudioConfig cfg)
    {
        var snap = Capture(stage, particles, cfg);
        if (_undo.Count > 0 && SnapshotsEqual(_undo[^1], snap))
            return;

        if (_undo.Count >= MaxEntries)
            _undo.RemoveAt(0);
        _undo.Add(snap);
        _redo.Clear();
    }

    public bool Undo(StageDepthState stage, ParticlesState particles, StudioConfig cfg)
    {
        if (_undo.Count == 0)
            return false;

        var current = Capture(stage, particles, cfg);
        if (_redo.Count >= MaxEntries)
            _redo.RemoveAt(0);
        _redo.Add(current);

        var target = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(target, stage, particles, cfg);
        return true;
    }

    public bool Redo(StageDepthState stage, ParticlesState particles, StudioConfig cfg)
    {
        if (_redo.Count == 0)
            return false;

        var current = Capture(stage, particles, cfg);
        if (_undo.Count >= MaxEntries)
            _undo.RemoveAt(0);
        _undo.Add(current);

        var target = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Restore(target, stage, particles, cfg);
        return true;
    }

    private sealed class Snapshot
    {
        // Stage Depth
        public bool SdEnabled;
        public bool SdGposeOnly;
        public int SdBackdropMode;
        public float SdDepthPlane;
        public float SdDepthFeather;
        public bool SdInvertMask;
        public bool SdDebugMask;
        public int SdFitMode;
        public float SdScale;
        public float SdOffsetX;
        public float SdOffsetY;
        public float SdRotationDeg;
        public bool SdFollowVerticalRoll;
        public float SdOpacity;
        public float SdExposure;
        public float SdBlurRadius;
        public float SdBokehHighlight;
        public float SdLightWrapStrength;
        public float SdLightWrapRadius;
        public float SdVignette;
        public int SdBlendMode;
        public Vector3 SdSolidColor;
        public float SdSolidGradient;
        public string SdSelectedImagePath = string.Empty;

        // 3D Particles
        public bool PtEnabled;
        public bool PtGposeOnly;
        public bool PtUsePngSprite;
        public int PtParticleType;
        public float PtDensity;
        public float PtSize;
        public float PtSpeed;
        public float PtWindX;
        public float PtOpacity;
        public float PtGlow;
        public bool PtAdditiveBlend;
        public bool PtDepthOcclude;
        public bool PtSyncWithOpticsDof;
        public float PtDepthNear;
        public float PtDepthFar;
        public float PtDepthSoftness;
        public float PtForegroundBokeh;
        public float PtBackgroundBokeh;
        public Vector3 PtTintColor;
        public float PtColorVariation;
        public string PtSelectedSpritePath = string.Empty;
        public bool PtFreezeTime;
        public float PtFrozenTimeSec;
        public float PtSeedOffset;

        // Viewfinder
        public bool VfEnabled;
        public bool VfGposeOnly;
        public int VfStyle;
        public int VfMode;
        public float VfOpacity;
        public float VfScale;
        public bool VfShowGrid;
        public bool VfShowHorizon;
        public bool VfShowTelemetry;
        public bool VfShowDateStamp;
        public bool VfCinemaMatte;
        public string VfCustomCameraLabel = string.Empty;
        public string VfLiveViewers = "1.4K";
        public string VfLiveLikes = "12.4K";
        public string VfLiveAvatarFile = string.Empty;
        public int VfLiveMaxComments = 6;
        public List<LiveChatEntry> VfLiveComments = [];
        public string VfSocialCaption = string.Empty;
        public string VfSocialAudio = string.Empty;
        public string VfSocialComments = "1,747";
        public string VfSocialBookmarks = "90.1K";
        public string VfSocialShares = "85.8K";

        // Stickers
        public bool StEnabled;
        public bool StGposeOnly;
        public bool StAboveViewfinder;
        public bool StStampToScreenshot;
        public List<StickerLayerConfig> StLayers = [];

        // Vertical Preview
        public bool VpEnabled;
        public bool VpGposeOnly;
        public int VpRotationMode;
        public int VpAspectMode;
        public float VpCustomAspect;
        public float VpScale;
        public float VpMaskOpacity;
        public float VpBorderOpacity;
        public float VpOffsetX;
        public int VpGuideMode;
        public int VpGuideScope;
        public float VpGuideOpacity;
    }

    private static Snapshot Capture(StageDepthState stage, ParticlesState particles, StudioConfig cfg)
    {
        var layers = new List<StickerLayerConfig>(cfg.StickerLayers?.Count ?? 0);
        if (cfg.StickerLayers != null)
        {
            foreach (var l in cfg.StickerLayers)
                layers.Add(l.Clone());
        }

        return new Snapshot
        {
            SdEnabled = stage.Enabled,
            SdGposeOnly = stage.GposeOnly,
            SdBackdropMode = stage.BackdropMode,
            SdDepthPlane = stage.DepthPlane,
            SdDepthFeather = stage.DepthFeather,
            SdInvertMask = stage.InvertMask,
            SdDebugMask = stage.DebugMask,
            SdFitMode = stage.FitMode,
            SdScale = stage.Scale,
            SdOffsetX = stage.OffsetX,
            SdOffsetY = stage.OffsetY,
            SdRotationDeg = stage.RotationDeg,
            SdFollowVerticalRoll = stage.FollowVerticalRoll,
            SdOpacity = stage.Opacity,
            SdExposure = stage.Exposure,
            SdBlurRadius = stage.BlurRadius,
            SdBokehHighlight = stage.BokehHighlight,
            SdLightWrapStrength = stage.LightWrapStrength,
            SdLightWrapRadius = stage.LightWrapRadius,
            SdVignette = stage.Vignette,
            SdBlendMode = stage.BlendMode,
            SdSolidColor = stage.SolidColor,
            SdSolidGradient = stage.SolidGradient,
            SdSelectedImagePath = stage.SelectedImagePath,

            PtEnabled = particles.Enabled,
            PtGposeOnly = particles.GposeOnly,
            PtUsePngSprite = particles.UsePngSprite,
            PtParticleType = particles.ParticleType,
            PtDensity = particles.Density,
            PtSize = particles.Size,
            PtSpeed = particles.Speed,
            PtWindX = particles.WindX,
            PtOpacity = particles.Opacity,
            PtGlow = particles.Glow,
            PtAdditiveBlend = particles.AdditiveBlend,
            PtDepthOcclude = particles.DepthOcclude,
            PtSyncWithOpticsDof = particles.SyncWithOpticsDof,
            PtDepthNear = particles.DepthNear,
            PtDepthFar = particles.DepthFar,
            PtDepthSoftness = particles.DepthSoftness,
            PtForegroundBokeh = particles.ForegroundBokeh,
            PtBackgroundBokeh = particles.BackgroundBokeh,
            PtTintColor = particles.TintColor,
            PtColorVariation = particles.ColorVariation,
            PtSelectedSpritePath = particles.SelectedSpritePath,
            PtFreezeTime = particles.FreezeTime,
            PtFrozenTimeSec = particles.FrozenTimeSec,
            PtSeedOffset = particles.SeedOffset,

            VfEnabled = cfg.ViewfinderEnabled,
            VfGposeOnly = cfg.ViewfinderGposeOnly,
            VfStyle = cfg.ViewfinderStyle,
            VfMode = cfg.ViewfinderMode,
            VfOpacity = cfg.ViewfinderOpacity,
            VfScale = cfg.ViewfinderScale,
            VfShowGrid = cfg.ViewfinderShowGrid,
            VfShowHorizon = cfg.ViewfinderShowHorizon,
            VfShowTelemetry = cfg.ViewfinderShowTelemetry,
            VfShowDateStamp = cfg.ViewfinderShowDateStamp,
            VfCinemaMatte = cfg.ViewfinderCinemaMatte,
            VfCustomCameraLabel = cfg.ViewfinderCustomCameraLabel ?? string.Empty,
            VfLiveViewers = cfg.ViewfinderLiveViewers ?? "1.4K",
            VfLiveLikes = cfg.ViewfinderLiveLikes ?? "12.4K",
            VfLiveAvatarFile = cfg.ViewfinderLiveAvatarFile ?? string.Empty,
            VfLiveMaxComments = cfg.ViewfinderLiveMaxComments,
            VfLiveComments = (cfg.ViewfinderLiveComments ?? []).Select(c => c.Clone()).ToList(),
            VfSocialCaption = cfg.ViewfinderSocialCaption ?? string.Empty,
            VfSocialAudio = cfg.ViewfinderSocialAudio ?? string.Empty,
            VfSocialComments = cfg.ViewfinderSocialComments ?? "1,747",
            VfSocialBookmarks = cfg.ViewfinderSocialBookmarks ?? "90.1K",
            VfSocialShares = cfg.ViewfinderSocialShares ?? "85.8K",

            StEnabled = cfg.StickersEnabled,
            StGposeOnly = cfg.StickersGposeOnly,
            StAboveViewfinder = cfg.StickersAboveViewfinder,
            StStampToScreenshot = cfg.StickersStampToScreenshot,
            StLayers = layers,

            VpEnabled = cfg.VerticalPreviewEnabled,
            VpGposeOnly = cfg.VerticalPreviewGposeOnly,
            VpRotationMode = cfg.VerticalPreviewRotationMode,
            VpAspectMode = cfg.VerticalPreviewAspectMode,
            VpCustomAspect = cfg.VerticalPreviewCustomAspect,
            VpScale = cfg.VerticalPreviewScale,
            VpMaskOpacity = cfg.VerticalPreviewMaskOpacity,
            VpBorderOpacity = cfg.VerticalPreviewBorderOpacity,
            VpOffsetX = cfg.VerticalPreviewOffsetX,
            VpGuideMode = cfg.VerticalPreviewGuideMode,
            VpGuideScope = cfg.VerticalPreviewGuideScope,
            VpGuideOpacity = cfg.VerticalPreviewGuideOpacity,
        };
    }

    private static void Restore(Snapshot s, StageDepthState stage, ParticlesState particles, StudioConfig cfg)
    {
        stage.Enabled = s.SdEnabled;
        stage.GposeOnly = s.SdGposeOnly;
        stage.BackdropMode = s.SdBackdropMode;
        stage.DepthPlane = s.SdDepthPlane;
        stage.DepthFeather = s.SdDepthFeather;
        stage.InvertMask = s.SdInvertMask;
        stage.DebugMask = s.SdDebugMask;
        stage.FitMode = s.SdFitMode;
        stage.Scale = s.SdScale;
        stage.OffsetX = s.SdOffsetX;
        stage.OffsetY = s.SdOffsetY;
        stage.RotationDeg = s.SdRotationDeg;
        stage.FollowVerticalRoll = s.SdFollowVerticalRoll;
        stage.Opacity = s.SdOpacity;
        stage.Exposure = s.SdExposure;
        stage.BlurRadius = s.SdBlurRadius;
        stage.BokehHighlight = s.SdBokehHighlight;
        stage.LightWrapStrength = s.SdLightWrapStrength;
        stage.LightWrapRadius = s.SdLightWrapRadius;
        stage.Vignette = s.SdVignette;
        stage.BlendMode = s.SdBlendMode;
        stage.SolidColor = s.SdSolidColor;
        stage.SolidGradient = s.SdSolidGradient;
        if (!string.Equals(stage.SelectedImagePath, s.SdSelectedImagePath, StringComparison.OrdinalIgnoreCase))
            stage.SelectImage(s.SdSelectedImagePath);

        particles.Enabled = s.PtEnabled;
        particles.GposeOnly = s.PtGposeOnly;
        particles.UsePngSprite = s.PtUsePngSprite;
        particles.ParticleType = s.PtParticleType;
        particles.Density = s.PtDensity;
        particles.Size = s.PtSize;
        particles.Speed = s.PtSpeed;
        particles.WindX = s.PtWindX;
        particles.Opacity = s.PtOpacity;
        particles.Glow = s.PtGlow;
        particles.AdditiveBlend = s.PtAdditiveBlend;
        particles.DepthOcclude = s.PtDepthOcclude;
        particles.SyncWithOpticsDof = s.PtSyncWithOpticsDof;
        particles.DepthNear = s.PtDepthNear;
        particles.DepthFar = s.PtDepthFar;
        particles.DepthSoftness = s.PtDepthSoftness;
        particles.ForegroundBokeh = s.PtForegroundBokeh;
        particles.BackgroundBokeh = s.PtBackgroundBokeh;
        particles.TintColor = s.PtTintColor;
        particles.ColorVariation = s.PtColorVariation;
        if (!string.Equals(particles.SelectedSpritePath, s.PtSelectedSpritePath, StringComparison.OrdinalIgnoreCase))
            particles.SelectSprite(s.PtSelectedSpritePath);
        particles.FreezeTime = s.PtFreezeTime;
        particles.FrozenTimeSec = s.PtFrozenTimeSec;
        particles.SeedOffset = s.PtSeedOffset;

        cfg.ViewfinderEnabled = s.VfEnabled;
        cfg.ViewfinderGposeOnly = s.VfGposeOnly;
        cfg.ViewfinderStyle = s.VfStyle;
        cfg.ViewfinderMode = s.VfMode;
        cfg.ViewfinderOpacity = s.VfOpacity;
        cfg.ViewfinderScale = s.VfScale;
        cfg.ViewfinderShowGrid = s.VfShowGrid;
        cfg.ViewfinderShowHorizon = s.VfShowHorizon;
        cfg.ViewfinderShowTelemetry = s.VfShowTelemetry;
        cfg.ViewfinderShowDateStamp = s.VfShowDateStamp;
        cfg.ViewfinderCinemaMatte = s.VfCinemaMatte;
        cfg.ViewfinderCustomCameraLabel = s.VfCustomCameraLabel;
        cfg.ViewfinderLiveViewers = s.VfLiveViewers;
        cfg.ViewfinderLiveLikes = s.VfLiveLikes;
        cfg.ViewfinderLiveAvatarFile = s.VfLiveAvatarFile;
        cfg.ViewfinderLiveMaxComments = s.VfLiveMaxComments;
        cfg.ViewfinderLiveComments = s.VfLiveComments.Select(c => c.Clone()).ToList();
        cfg.ViewfinderSocialCaption = s.VfSocialCaption;
        cfg.ViewfinderSocialAudio = s.VfSocialAudio;
        cfg.ViewfinderSocialComments = s.VfSocialComments;
        cfg.ViewfinderSocialBookmarks = s.VfSocialBookmarks;
        cfg.ViewfinderSocialShares = s.VfSocialShares;

        cfg.StickersEnabled = s.StEnabled;
        cfg.StickersGposeOnly = s.StGposeOnly;
        cfg.StickersAboveViewfinder = s.StAboveViewfinder;
        cfg.StickersStampToScreenshot = s.StStampToScreenshot;
        cfg.StickerLayers = s.StLayers.Select(l => l.Clone()).ToList();

        cfg.VerticalPreviewEnabled = s.VpEnabled;
        cfg.VerticalPreviewGposeOnly = s.VpGposeOnly;
        cfg.VerticalPreviewRotationMode = s.VpRotationMode;
        cfg.VerticalPreviewAspectMode = s.VpAspectMode;
        cfg.VerticalPreviewCustomAspect = s.VpCustomAspect;
        cfg.VerticalPreviewScale = s.VpScale;
        cfg.VerticalPreviewMaskOpacity = s.VpMaskOpacity;
        cfg.VerticalPreviewBorderOpacity = s.VpBorderOpacity;
        cfg.VerticalPreviewOffsetX = s.VpOffsetX;
        cfg.VerticalPreviewGuideMode = s.VpGuideMode;
        cfg.VerticalPreviewGuideScope = s.VpGuideScope;
        cfg.VerticalPreviewGuideOpacity = s.VpGuideOpacity;
    }

    private static bool SnapshotsEqual(Snapshot a, Snapshot b)
    {
        if (a.SdEnabled != b.SdEnabled || a.SdGposeOnly != b.SdGposeOnly || a.SdBackdropMode != b.SdBackdropMode ||
            a.SdDepthPlane != b.SdDepthPlane || a.SdDepthFeather != b.SdDepthFeather ||
            a.SdInvertMask != b.SdInvertMask || a.SdDebugMask != b.SdDebugMask ||
            a.SdFitMode != b.SdFitMode || a.SdScale != b.SdScale ||
            a.SdOffsetX != b.SdOffsetX || a.SdOffsetY != b.SdOffsetY ||
            a.SdRotationDeg != b.SdRotationDeg || a.SdFollowVerticalRoll != b.SdFollowVerticalRoll ||
            a.SdOpacity != b.SdOpacity || a.SdExposure != b.SdExposure ||
            a.SdBlurRadius != b.SdBlurRadius || a.SdBokehHighlight != b.SdBokehHighlight ||
            a.SdLightWrapStrength != b.SdLightWrapStrength || a.SdLightWrapRadius != b.SdLightWrapRadius ||
            a.SdVignette != b.SdVignette ||
            a.SdBlendMode != b.SdBlendMode || a.SdSolidColor != b.SdSolidColor ||
            a.SdSolidGradient != b.SdSolidGradient ||
            !string.Equals(a.SdSelectedImagePath, b.SdSelectedImagePath, StringComparison.OrdinalIgnoreCase))
            return false;

        if (a.PtEnabled != b.PtEnabled || a.PtGposeOnly != b.PtGposeOnly || a.PtUsePngSprite != b.PtUsePngSprite ||
            a.PtParticleType != b.PtParticleType || a.PtDensity != b.PtDensity || a.PtSize != b.PtSize ||
            a.PtSpeed != b.PtSpeed || a.PtWindX != b.PtWindX || a.PtOpacity != b.PtOpacity ||
            a.PtGlow != b.PtGlow || a.PtAdditiveBlend != b.PtAdditiveBlend ||
            a.PtDepthOcclude != b.PtDepthOcclude || a.PtSyncWithOpticsDof != b.PtSyncWithOpticsDof ||
            a.PtDepthNear != b.PtDepthNear || a.PtDepthFar != b.PtDepthFar ||
            a.PtDepthSoftness != b.PtDepthSoftness || a.PtForegroundBokeh != b.PtForegroundBokeh ||
            a.PtBackgroundBokeh != b.PtBackgroundBokeh || a.PtTintColor != b.PtTintColor ||
            a.PtColorVariation != b.PtColorVariation ||
            !string.Equals(a.PtSelectedSpritePath, b.PtSelectedSpritePath, StringComparison.OrdinalIgnoreCase) ||
            a.PtFreezeTime != b.PtFreezeTime || a.PtFrozenTimeSec != b.PtFrozenTimeSec || a.PtSeedOffset != b.PtSeedOffset)
            return false;

        if (a.VfEnabled != b.VfEnabled || a.VfGposeOnly != b.VfGposeOnly || a.VfStyle != b.VfStyle ||
            a.VfMode != b.VfMode ||
            a.VfOpacity != b.VfOpacity || a.VfScale != b.VfScale || a.VfShowGrid != b.VfShowGrid ||
            a.VfShowHorizon != b.VfShowHorizon || a.VfShowTelemetry != b.VfShowTelemetry ||
            a.VfShowDateStamp != b.VfShowDateStamp || a.VfCinemaMatte != b.VfCinemaMatte ||
            !string.Equals(a.VfCustomCameraLabel, b.VfCustomCameraLabel, StringComparison.Ordinal) ||
            !string.Equals(a.VfLiveViewers, b.VfLiveViewers, StringComparison.Ordinal) ||
            !string.Equals(a.VfLiveLikes, b.VfLiveLikes, StringComparison.Ordinal) ||
            !string.Equals(a.VfLiveAvatarFile, b.VfLiveAvatarFile, StringComparison.OrdinalIgnoreCase) ||
            a.VfLiveMaxComments != b.VfLiveMaxComments ||
            a.VfLiveComments.Count != b.VfLiveComments.Count ||
            !string.Equals(a.VfSocialCaption, b.VfSocialCaption, StringComparison.Ordinal) ||
            !string.Equals(a.VfSocialAudio, b.VfSocialAudio, StringComparison.Ordinal) ||
            !string.Equals(a.VfSocialComments, b.VfSocialComments, StringComparison.Ordinal) ||
            !string.Equals(a.VfSocialBookmarks, b.VfSocialBookmarks, StringComparison.Ordinal) ||
            !string.Equals(a.VfSocialShares, b.VfSocialShares, StringComparison.Ordinal))
            return false;

        for (int i = 0; i < a.VfLiveComments.Count; i++)
        {
            if (!string.Equals(a.VfLiveComments[i].Username, b.VfLiveComments[i].Username, StringComparison.Ordinal) ||
                !string.Equals(a.VfLiveComments[i].Message, b.VfLiveComments[i].Message, StringComparison.Ordinal))
                return false;
        }

        if (a.StEnabled != b.StEnabled || a.StGposeOnly != b.StGposeOnly ||
            a.StAboveViewfinder != b.StAboveViewfinder || a.StStampToScreenshot != b.StStampToScreenshot ||
            a.StLayers.Count != b.StLayers.Count)
            return false;

        for (int i = 0; i < a.StLayers.Count; i++)
        {
            var la = a.StLayers[i];
            var lb = b.StLayers[i];
            if (la.Enabled != lb.Enabled ||
                !string.Equals(la.FileName, lb.FileName, StringComparison.OrdinalIgnoreCase) ||
                la.PosX != lb.PosX || la.PosY != lb.PosY ||
                la.Scale != lb.Scale || la.Opacity != lb.Opacity || la.RotationDeg != lb.RotationDeg)
                return false;
        }

        if (a.VpEnabled != b.VpEnabled || a.VpGposeOnly != b.VpGposeOnly ||
            a.VpRotationMode != b.VpRotationMode || a.VpAspectMode != b.VpAspectMode ||
            a.VpCustomAspect != b.VpCustomAspect || a.VpScale != b.VpScale ||
            a.VpMaskOpacity != b.VpMaskOpacity || a.VpBorderOpacity != b.VpBorderOpacity ||
            a.VpOffsetX != b.VpOffsetX || a.VpGuideMode != b.VpGuideMode ||
            a.VpGuideScope != b.VpGuideScope || a.VpGuideOpacity != b.VpGuideOpacity)
            return false;

        return true;
    }
}
