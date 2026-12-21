using System.IO.Compression;
using System.Numerics;
using System.Text;
using Newtonsoft.Json;

namespace LumiaStudio;

public sealed class StageDepthPresetDto
{
    public bool GposeOnly { get; set; } = true;
    public int BackdropMode { get; set; } = 0;
    public float DepthPlane { get; set; } = 0.045f;
    public float DepthFeather { get; set; } = 0.004f;
    public bool InvertMask { get; set; } = false;
    public int FitMode { get; set; } = 0;
    public float Scale { get; set; } = 1.0f;
    public float OffsetX { get; set; } = 0.0f;
    public float OffsetY { get; set; } = 0.0f;
    public float RotationDeg { get; set; } = 0.0f;
    public bool FollowVerticalRoll { get; set; } = true;
    public float Opacity { get; set; } = 1.0f;
    public float Exposure { get; set; } = 0.0f;
    public float BlurRadius { get; set; } = 0.0f;
    public float BokehHighlight { get; set; } = 0.35f;
    public float LightWrapStrength { get; set; } = 0.0f;
    public float LightWrapRadius { get; set; } = 0.35f;
    public float Vignette { get; set; } = 0.18f;
    public int BlendMode { get; set; } = 0;
    public Vector3 SolidColor { get; set; } = new(0.14f, 0.15f, 0.18f);
    public float SolidGradient { get; set; } = 0.35f;
    public string ImageFileName { get; set; } = string.Empty;

    public static StageDepthPresetDto FromState(StageDepthState s) => new()
    {
        GposeOnly = s.GposeOnly,
        BackdropMode = s.BackdropMode,
        DepthPlane = s.DepthPlane,
        DepthFeather = s.DepthFeather,
        InvertMask = s.InvertMask,
        FitMode = s.FitMode,
        Scale = s.Scale,
        OffsetX = s.OffsetX,
        OffsetY = s.OffsetY,
        RotationDeg = s.RotationDeg,
        FollowVerticalRoll = s.FollowVerticalRoll,
        Opacity = s.Opacity,
        Exposure = s.Exposure,
        BlurRadius = s.BlurRadius,
        BokehHighlight = s.BokehHighlight,
        LightWrapStrength = s.LightWrapStrength,
        LightWrapRadius = s.LightWrapRadius,
        Vignette = s.Vignette,
        BlendMode = s.BlendMode,
        SolidColor = s.SolidColor,
        SolidGradient = s.SolidGradient,
        ImageFileName = string.IsNullOrWhiteSpace(s.SelectedImagePath) ? string.Empty : Path.GetFileName(s.SelectedImagePath),
    };

    public void ApplyTo(StageDepthState s)
    {
        s.GposeOnly = GposeOnly;
        s.BackdropMode = Math.Clamp(BackdropMode, 0, 1);
        s.DepthPlane = Math.Clamp(DepthPlane, 0f, 1f);
        s.DepthFeather = Math.Clamp(DepthFeather, 0.00015f, 0.25f);
        s.InvertMask = InvertMask;
        s.FitMode = Math.Clamp(FitMode, 0, 2);
        s.Scale = Math.Clamp(Scale, 0.05f, 5f);
        s.OffsetX = Math.Clamp(OffsetX, -1f, 1f);
        s.OffsetY = Math.Clamp(OffsetY, -1f, 1f);
        s.RotationDeg = Math.Clamp(RotationDeg, -180f, 180f);
        s.FollowVerticalRoll = FollowVerticalRoll;
        s.Opacity = Math.Clamp(Opacity, 0f, 1f);
        s.Exposure = Math.Clamp(Exposure, -3f, 3f);
        s.BlurRadius = Math.Clamp(BlurRadius, 0f, 10f);
        s.BokehHighlight = Math.Clamp(BokehHighlight, 0f, 1f);
        s.LightWrapStrength = Math.Clamp(LightWrapStrength, 0f, 1f);
        s.LightWrapRadius = Math.Clamp(LightWrapRadius, 0f, 1f);
        s.Vignette = Math.Clamp(Vignette, 0f, 1f);
        s.BlendMode = Math.Clamp(BlendMode, 0, 4);
        s.SolidColor = new Vector3(
            Math.Clamp(SolidColor.X, 0f, 1f),
            Math.Clamp(SolidColor.Y, 0f, 1f),
            Math.Clamp(SolidColor.Z, 0f, 1f));
        s.SolidGradient = Math.Clamp(SolidGradient, 0f, 1f);

        if (!string.IsNullOrWhiteSpace(ImageFileName))
        {
            string safeName = Path.GetFileName(ImageFileName);
            string candidate = Path.Combine(s.BackdropDirectory, safeName);
            if (File.Exists(candidate))
                s.SelectImage(candidate);
        }
    }
}

public sealed class ParticlesPresetDto
{
    public bool GposeOnly { get; set; } = true;
    public bool UsePngSprite { get; set; } = true;
    public int ParticleType { get; set; } = 0;
    public float Density { get; set; } = 0.56f;
    public float Size { get; set; } = 1.05f;
    public float Speed { get; set; } = 0.80f;
    public float WindX { get; set; } = 0.25f;
    public float Opacity { get; set; } = 0.92f;
    public float Glow { get; set; } = 0.20f;
    public bool AdditiveBlend { get; set; } = false;
    public bool DepthOcclude { get; set; } = true;
    public bool SyncWithOpticsDof { get; set; } = true;
    public float DepthNear { get; set; } = 0.0012f;
    public float DepthFar { get; set; } = 0.0140f;
    public float DepthSoftness { get; set; } = 0.00018f;
    public float ForegroundBokeh { get; set; } = 0.85f;
    public float BackgroundBokeh { get; set; } = 0.65f;
    public Vector3 TintColor { get; set; } = new(1f, 1f, 1f);
    public float ColorVariation { get; set; } = 0.45f;
    public bool FreezeTime { get; set; } = false;
    public float FrozenTimeSec { get; set; } = 12.0f;
    public float SeedOffset { get; set; } = 0.0f;
    public string SpriteFileName { get; set; } = string.Empty;

    public static ParticlesPresetDto FromState(ParticlesState p) => new()
    {
        GposeOnly = p.GposeOnly,
        UsePngSprite = p.UsePngSprite,
        ParticleType = p.ParticleType,
        Density = p.Density,
        Size = p.Size,
        Speed = p.Speed,
        WindX = p.WindX,
        Opacity = p.Opacity,
        Glow = p.Glow,
        AdditiveBlend = p.AdditiveBlend,
        DepthOcclude = p.DepthOcclude,
        SyncWithOpticsDof = p.SyncWithOpticsDof,
        DepthNear = p.DepthNear,
        DepthFar = p.DepthFar,
        DepthSoftness = p.DepthSoftness,
        ForegroundBokeh = p.ForegroundBokeh,
        BackgroundBokeh = p.BackgroundBokeh,
        TintColor = p.TintColor,
        ColorVariation = p.ColorVariation,
        FreezeTime = p.FreezeTime,
        FrozenTimeSec = p.FrozenTimeSec,
        SeedOffset = p.SeedOffset,
        SpriteFileName = string.IsNullOrWhiteSpace(p.SelectedSpritePath) ? string.Empty : Path.GetFileName(p.SelectedSpritePath),
    };

    public void ApplyTo(ParticlesState p)
    {
        p.GposeOnly = GposeOnly;
        p.UsePngSprite = UsePngSprite;
        p.ParticleType = Math.Clamp(ParticleType, 0, 5);
        p.Density = Math.Clamp(Density, 0f, 1f);
        p.Size = Math.Clamp(Size, 0.25f, 3f);
        p.Speed = Math.Clamp(Speed, 0f, 4f);
        p.WindX = Math.Clamp(WindX, -2f, 2f);
        p.Opacity = Math.Clamp(Opacity, 0f, 1f);
        p.Glow = Math.Clamp(Glow, 0f, 2.5f);
        p.AdditiveBlend = AdditiveBlend;
        p.DepthOcclude = DepthOcclude;
        p.SyncWithOpticsDof = SyncWithOpticsDof;
        p.DepthNear = Math.Clamp(DepthNear, 0.0002f, 0.5f);
        p.DepthFar = Math.Clamp(DepthFar, 0.005f, 0.99f);
        p.DepthSoftness = Math.Clamp(DepthSoftness, 0.00005f, 0.02f);
        p.ForegroundBokeh = Math.Clamp(ForegroundBokeh, 0f, 1f);
        p.BackgroundBokeh = Math.Clamp(BackgroundBokeh, 0f, 1f);
        p.TintColor = new Vector3(
            Math.Clamp(TintColor.X, 0f, 1f),
            Math.Clamp(TintColor.Y, 0f, 1f),
            Math.Clamp(TintColor.Z, 0f, 1f));
        p.ColorVariation = Math.Clamp(ColorVariation, 0f, 1f);
        p.FreezeTime = FreezeTime;
        p.FrozenTimeSec = FrozenTimeSec;
        p.SeedOffset = Math.Clamp(SeedOffset, -100f, 100f);

        if (!string.IsNullOrWhiteSpace(SpriteFileName) && !string.IsNullOrWhiteSpace(p.SpriteDirectory))
        {
            string safeName = Path.GetFileName(SpriteFileName);
            string candidate = Path.Combine(p.SpriteDirectory, safeName);
            if (File.Exists(candidate))
                p.SelectSprite(candidate);
        }
    }
}

public sealed class ViewfinderPresetDto
{
    public bool GposeOnly { get; set; } = true;
    public int Style { get; set; } = 0; // 0=Mirrorless..5=Android, 6..9=Live Broadcast, 10=Instagram Reels, 11=TikTok FYP
    public int CaptureMode { get; set; } = 0; // 0=Photo, 1=Video (REC), 2=Broadcast (LIVE)
    public float Opacity { get; set; } = 0.88f;
    public float Scale { get; set; } = 1.00f;
    public bool ShowGrid { get; set; } = true;
    public bool ShowFocusBox { get; set; } = false;
    public bool ShowHorizon { get; set; } = true;
    public bool ShowTelemetry { get; set; } = true;
    public bool ShowDateStamp { get; set; } = false;
    public bool CinemaMatte { get; set; } = false;
    public string CustomCameraLabel { get; set; } = string.Empty;
    public string LiveViewers { get; set; } = "1.4K";
    public string LiveLikes { get; set; } = "12.4K";
    public string LiveAvatarFile { get; set; } = string.Empty;
    public float LiveAvatarCropZoom { get; set; } = 1.0f;
    public float LiveAvatarCropOffsetX { get; set; } = 0.0f;
    public float LiveAvatarCropOffsetY { get; set; } = 0.0f;
    public int LiveMaxComments { get; set; } = 6;
    public List<LiveChatEntry>? LiveComments { get; set; }
    public string SocialCaption { get; set; } = "Golden hour vibes in Eorzea #ffxiv #gpose";
    public string SocialAudio { get; set; } = "Original Audio · Lumia Studio";
    public string SocialComments { get; set; } = "1,747";
    public string SocialBookmarks { get; set; } = "90.1K";
    public string SocialShares { get; set; } = "85.8K";

    public ViewfinderPresetDto CloneSanitized() => new()
    {
        GposeOnly = GposeOnly,
        Style = Math.Clamp(Style, 0, 11),
        CaptureMode = Math.Clamp(CaptureMode, 0, 2),
        Opacity = Math.Clamp(Opacity, 0.20f, 1.00f),
        Scale = Math.Clamp(Scale, 0.65f, 1.50f),
        ShowGrid = ShowGrid,
        ShowFocusBox = ShowFocusBox,
        ShowHorizon = ShowHorizon,
        ShowTelemetry = ShowTelemetry,
        ShowDateStamp = ShowDateStamp,
        CinemaMatte = CinemaMatte,
        CustomCameraLabel = (CustomCameraLabel ?? string.Empty).Trim() is { Length: > 64 } lbl ? lbl[..64] : (CustomCameraLabel ?? string.Empty).Trim(),
        LiveViewers = string.IsNullOrWhiteSpace(LiveViewers) ? "1.4K" : LiveViewers.Trim(),
        LiveLikes = string.IsNullOrWhiteSpace(LiveLikes) ? "12.4K" : LiveLikes.Trim(),
        LiveAvatarFile = string.IsNullOrWhiteSpace(LiveAvatarFile) ? string.Empty : Path.GetFileName(LiveAvatarFile.Trim()),
        LiveAvatarCropZoom = float.IsFinite(LiveAvatarCropZoom) ? Math.Clamp(LiveAvatarCropZoom, 1.0f, 4.0f) : 1.0f,
        LiveAvatarCropOffsetX = float.IsFinite(LiveAvatarCropOffsetX) ? Math.Clamp(LiveAvatarCropOffsetX, -0.5f, 0.5f) : 0.0f,
        LiveAvatarCropOffsetY = float.IsFinite(LiveAvatarCropOffsetY) ? Math.Clamp(LiveAvatarCropOffsetY, -0.5f, 0.5f) : 0.0f,
        LiveMaxComments = Math.Clamp(LiveMaxComments, 0, 10),
        LiveComments = LiveComments?.Take(10).Select(c => (c ?? new LiveChatEntry()).Clone()).ToList(),
        SocialCaption = (SocialCaption ?? string.Empty).Trim() is { Length: > 160 } cap ? cap[..160] : (SocialCaption ?? string.Empty).Trim(),
        SocialAudio = (SocialAudio ?? string.Empty).Trim() is { Length: > 80 } aud ? aud[..80] : (SocialAudio ?? string.Empty).Trim(),
        SocialComments = string.IsNullOrWhiteSpace(SocialComments) ? "1,747" : SocialComments.Trim(),
        SocialBookmarks = string.IsNullOrWhiteSpace(SocialBookmarks) ? "90.1K" : SocialBookmarks.Trim(),
        SocialShares = string.IsNullOrWhiteSpace(SocialShares) ? "85.8K" : SocialShares.Trim(),
    };
}

public sealed class StickerLayerPresetDto
{
    public bool Enabled { get; set; } = true;
    public string FileName { get; set; } = string.Empty;
    public float PosX { get; set; } = 0.50f;
    public float PosY { get; set; } = 0.50f;
    public float Scale { get; set; } = 0.28f;
    public float Opacity { get; set; } = 1.00f;
    public float RotationDeg { get; set; } = 0.0f;

    public StickerLayerPresetDto CloneSanitized() => new()
    {
        Enabled = Enabled,
        FileName = string.IsNullOrWhiteSpace(FileName) ? string.Empty : Path.GetFileName(FileName.Trim()),
        PosX = Math.Clamp(PosX, 0f, 1f),
        PosY = Math.Clamp(PosY, 0f, 1f),
        Scale = Math.Clamp(Scale, 0.04f, 2.00f),
        Opacity = Math.Clamp(Opacity, 0.05f, 1.00f),
        RotationDeg = Math.Clamp(RotationDeg, -180f, 180f),
    };
}

public sealed class StickersPresetDto
{
    public bool GposeOnly { get; set; } = true;
    public bool AboveViewfinder { get; set; } = true;
    public List<StickerLayerPresetDto> Layers { get; set; } = [];

    public StickersPresetDto CloneSanitized() => new()
    {
        GposeOnly = GposeOnly,
        AboveViewfinder = AboveViewfinder,
        Layers = (Layers ?? [])
            .Take(32)
            .Select(l => (l ?? new StickerLayerPresetDto()).CloneSanitized())
            .ToList(),
    };
}

/// <summary>
/// Unified Full-Scene Preset DTO saving Lighting (20 character-relative lights, Darkroom, Material, Shadows),
/// SSGI & AO, GodRays, Camera ISP / Lens Optics DoF / Color Grading / Curves, Stage Depth, 3D Particles,
/// Camera Viewfinder, and Multi-Layer Stickers in a single JSON file or shareable clipboard code (LUMIA1:...).
/// </summary>
public sealed class FullScenePresetDto
{
    public const string SceneClipboardPrefix = "LUMIA1:";
    public const string ColorClipboardPrefix = "LUMIACG1:";
    private const int MaxClipboardDecodedBytes = 512 * 1024;

    public int FormatVersion { get; set; } = 5;
    public bool LightingEnabled { get; set; } = true;
    public bool SsgiEnabled { get; set; } = false;
    public bool GodRaysEnabled { get; set; } = false;
    public bool ColorEnabled { get; set; } = true;
    public bool DoFEnabled { get; set; } = false;
    public bool StageDepthEnabled { get; set; } = false;
    public bool ParticlesEnabled { get; set; } = false;
    public bool ViewfinderEnabled { get; set; } = false;
    public bool StickersEnabled { get; set; } = false;

    public StudioPresetDto? Lighting { get; set; }
    public SsgiSettings? Ssgi { get; set; }
    public GodRaysSettings? GodRays { get; set; }
    public ColorGradingSnapshot? Color { get; set; }
    public StageDepthPresetDto? StageDepth { get; set; }
    public ParticlesPresetDto? Particles { get; set; }
    public ViewfinderPresetDto? Viewfinder { get; set; }
    public StickersPresetDto? Stickers { get; set; }

    public static readonly JsonSerializerSettings JsonSettings = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Formatting = Formatting.Indented,
        MaxDepth = 32,
    };

    public static FullScenePresetDto Capture(
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth = null,
        ParticlesState? particles = null,
        bool viewfinderEnabled = false,
        ViewfinderPresetDto? viewfinder = null,
        bool stickersEnabled = false,
        StickersPresetDto? stickers = null) => new()
    {
        LightingEnabled   = studio.BridgeActive,
        SsgiEnabled       = ssgi.Enabled,
        GodRaysEnabled    = godRays.Enabled,
        ColorEnabled      = color.GradingEnabled,
        DoFEnabled        = color.DoFEnabled,
        StageDepthEnabled = stageDepth?.Enabled ?? false,
        ParticlesEnabled  = particles?.Enabled ?? false,
        ViewfinderEnabled = viewfinderEnabled,
        StickersEnabled   = stickersEnabled,
        Lighting          = studio.ExportPresetDto(anchorPos, anchorFwd),
        Ssgi              = ssgi.Settings.Clone(),
        GodRays           = godRays.Settings.Clone(),
        Color             = color.Current.DeepClone(),
        StageDepth        = stageDepth != null ? StageDepthPresetDto.FromState(stageDepth) : null,
        Particles         = particles != null ? ParticlesPresetDto.FromState(particles) : null,
        Viewfinder        = viewfinder?.CloneSanitized(),
        Stickers          = stickers?.CloneSanitized(),
    };

    public static void SaveToFile(
        string path,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth = null,
        ParticlesState? particles = null,
        bool viewfinderEnabled = false,
        ViewfinderPresetDto? viewfinder = null,
        bool stickersEnabled = false,
        StickersPresetDto? stickers = null)
    {
        var dto = Capture(studio, ssgi, godRays, color, anchorPos, anchorFwd, stageDepth, particles,
            viewfinderEnabled, viewfinder, stickersEnabled, stickers);

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(path, JsonConvert.SerializeObject(dto, JsonSettings));
    }

    public static bool LoadFromFile(
        string path,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth = null,
        ParticlesState? particles = null,
        Action<bool, ViewfinderPresetDto>? onApplyViewfinder = null,
        Action<bool, StickersPresetDto>? onApplyStickers = null)
    {
        try
        {
            if (!SafeShellHelper.TryReadBoundedText(path, SafeShellHelper.MaxPresetJsonBytes, out string json))
                return false;

            return ApplyJson(json, studio, ssgi, godRays, color, anchorPos, anchorFwd, stageDepth, particles,
                onApplyViewfinder, onApplyStickers);
        }
        catch
        {
            return false;
        }
    }

    public static string ExportToClipboardCode(
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth = null,
        ParticlesState? particles = null,
        bool viewfinderEnabled = false,
        ViewfinderPresetDto? viewfinder = null,
        bool stickersEnabled = false,
        StickersPresetDto? stickers = null)
    {
        var dto = Capture(studio, ssgi, godRays, color, anchorPos, anchorFwd, stageDepth, particles,
            viewfinderEnabled, viewfinder, stickersEnabled, stickers);
        string json = JsonConvert.SerializeObject(dto, Formatting.None, JsonSettings);
        return EncodeClipboardPayload(SceneClipboardPrefix, json);
    }

    public static bool ImportFromClipboardCode(
        string code,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth = null,
        ParticlesState? particles = null,
        Action<bool, ViewfinderPresetDto>? onApplyViewfinder = null,
        Action<bool, StickersPresetDto>? onApplyStickers = null)
    {
        if (!TryDecodeClipboardPayload(code, SceneClipboardPrefix, out string json))
            return false;
        return ApplyJson(json, studio, ssgi, godRays, color, anchorPos, anchorFwd, stageDepth, particles,
            onApplyViewfinder, onApplyStickers);
    }

    public static string ExportColorLookCode(ColorGradingSnapshot snap)
    {
        string json = JsonConvert.SerializeObject(snap, Formatting.None, JsonSettings);
        return EncodeClipboardPayload(ColorClipboardPrefix, json);
    }

    public static bool TryImportColorLookCode(string code, out ColorGradingSnapshot? snap)
    {
        snap = null;
        if (!TryDecodeClipboardPayload(code, ColorClipboardPrefix, out string json))
            return false;
        try
        {
            snap = JsonConvert.DeserializeObject<ColorGradingSnapshot>(json, JsonSettings);
            return snap != null;
        }
        catch
        {
            return false;
        }
    }

    private static string EncodeClipboardPayload(string prefix, string json)
    {
        byte[] raw = Encoding.UTF8.GetBytes(json);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return prefix + Convert.ToBase64String(ms.ToArray());
    }

    private static bool TryDecodeClipboardPayload(string? code, string prefix, out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(code))
            return false;
        string trimmed = code.Trim();
        if (!trimmed.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        try
        {
            byte[] compressed = Convert.FromBase64String(trimmed[prefix.Length..]);
            if (compressed.Length == 0 || compressed.Length > MaxClipboardDecodedBytes)
                return false;

            using var src = new MemoryStream(compressed);
            using var gz = new GZipStream(src, CompressionMode.Decompress);
            using var dst = new MemoryStream();
            byte[] buf = new byte[4096];
            int total = 0;
            int read;
            while ((read = gz.Read(buf, 0, buf.Length)) > 0)
            {
                total += read;
                if (total > MaxClipboardDecodedBytes)
                    return false;
                dst.Write(buf, 0, read);
            }
            json = Encoding.UTF8.GetString(dst.ToArray());
            return !string.IsNullOrWhiteSpace(json);
        }
        catch
        {
            return false;
        }
    }

    private static bool ApplyJson(
        string json,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd,
        StageDepthState? stageDepth,
        ParticlesState? particles,
        Action<bool, ViewfinderPresetDto>? onApplyViewfinder,
        Action<bool, StickersPresetDto>? onApplyStickers)
    {
        try
        {
            var dto = JsonConvert.DeserializeObject<FullScenePresetDto>(json, JsonSettings);
            if (dto == null) return false;

            if (dto.Lighting != null)
                studio.ImportPresetDto(dto.Lighting, anchorPos, anchorFwd);

            if (dto.Ssgi != null)
            {
                var s = dto.Ssgi.Clone();
                s.Sanitize();
                ssgi.Settings = s;
            }

            if (dto.GodRays != null)
            {
                var g = dto.GodRays.Clone();
                g.Sanitize();
                godRays.Settings = g;
            }

            if (dto.Color != null)
                color.LoadSnapshot(dto.Color);

            if (stageDepth != null && dto.StageDepth != null)
            {
                dto.StageDepth.ApplyTo(stageDepth);
                stageDepth.Enabled = dto.StageDepthEnabled;
            }

            if (particles != null && dto.Particles != null)
            {
                dto.Particles.ApplyTo(particles);
                particles.Enabled = dto.ParticlesEnabled;
            }

            if (onApplyViewfinder != null && dto.Viewfinder != null)
                onApplyViewfinder(dto.ViewfinderEnabled, dto.Viewfinder.CloneSanitized());

            if (onApplyStickers != null && dto.Stickers != null)
                onApplyStickers(dto.StickersEnabled, dto.Stickers.CloneSanitized());

            studio.BridgeActive  = dto.LightingEnabled;
            ssgi.Enabled         = dto.SsgiEnabled;
            godRays.Enabled      = dto.GodRaysEnabled;
            color.GradingEnabled = dto.ColorEnabled;
            color.DoFEnabled     = dto.DoFEnabled;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
