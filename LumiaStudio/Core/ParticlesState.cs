using System.Numerics;

namespace LumiaStudio;

/// <summary>
/// Runtime state & curated presets for Lumia 3D Depth-Aware Particles (Channel 9).
/// Supports GPose Time Freeze + Time/Seed Scrubbing so photographers can freeze
/// sakura petals, snowflakes, fireflies, or sparkles at the exact composition frame.
/// </summary>
public sealed class ParticlesState
{
    public static readonly string[] TypeNames =
    [
        "Sakura Petals",
        "Soft Snow",
        "Fireflies / Golden Embers",
        "Magical Sparkles (Stardust)",
        "Cinematic Dust Motes",
        "Dreamy Rain",
    ];

    public bool Enabled { get; set; } = false;
    public bool GposeOnly { get; set; } = true;

    // Source Mode: false = Procedural Shapes (0..5), true = Custom Transparent PNG Sprite (HS_PARTICLE_TEX)
    public bool UsePngSprite { get; set; } = true;
    public int ParticleType { get; set; } = 0; // 0..5 (used in Procedural mode)
    public float Density { get; set; } = 0.56f;
    public float Size { get; set; } = 1.05f;
    public float Speed { get; set; } = 0.80f;
    public float WindX { get; set; } = 0.25f;

    public float Opacity { get; set; } = 0.92f;
    public float Glow { get; set; } = 0.20f;
    public bool AdditiveBlend { get; set; } = false;

    // 3D Depth Occlusion & Optical DoF Bokeh Sync
    public bool DepthOcclude { get; set; } = true;
    public bool SyncWithOpticsDof { get; set; } = true;
    public float DepthNear { get; set; } = 0.0012f;
    public float DepthFar { get; set; } = 0.0140f;
    public float DepthSoftness { get; set; } = 0.00018f;
    public float ForegroundBokeh { get; set; } = 0.85f;
    public float BackgroundBokeh { get; set; } = 0.65f;

    // Color & Variation
    public Vector3 TintColor { get; set; } = new(1.00f, 1.00f, 1.00f);
    public float ColorVariation { get; set; } = 0.45f;

    // Custom PNG Sprite Library
    public string SpriteDirectory { get; private set; } = string.Empty;
    public List<string> AvailableSprites { get; } = [];
    public string SelectedSpritePath { get; private set; } = string.Empty;
    public uint ImageSequence { get; private set; } = 1;

    // GPose Time Freeze & Composition Scrubbing
    public bool FreezeTime { get; set; } = false;
    public float FrozenTimeSec { get; set; } = 12.0f;
    public float SeedOffset { get; set; } = 0.0f;

    private readonly long _startMs = Environment.TickCount64;
    private float _lastLiveTimeSec = 0f;

    public void InitializeSpriteLibrary(string pluginDir, string configRoot)
    {
        SpriteDirectory = Path.Combine(configRoot, "ParticleSprites");
        try
        {
            Directory.CreateDirectory(SpriteDirectory);
            string bundledDir = Path.Combine(pluginDir, "BundledParticleSprites");
            if (Directory.Exists(bundledDir))
            {
                foreach (string src in Directory.EnumerateFiles(bundledDir, "*.png"))
                {
                    try
                    {
                        string dst = Path.Combine(SpriteDirectory, Path.GetFileName(src));
                        if (!File.Exists(dst))
                            File.Copy(src, dst, overwrite: false);
                    }
                    catch { }
                }
            }

            RefreshSpriteList();
            if (AvailableSprites.Count > 0 && string.IsNullOrEmpty(SelectedSpritePath))
                SelectSprite(AvailableSprites[0]);
        }
        catch { }
    }

    public void RefreshSpriteList()
    {
        AvailableSprites.Clear();
        if (string.IsNullOrWhiteSpace(SpriteDirectory) || !Directory.Exists(SpriteDirectory))
            return;

        try
        {
            var files = Directory.EnumerateFiles(SpriteDirectory)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f);
                    return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

            AvailableSprites.AddRange(files);
        }
        catch { }
    }

    public void SelectSprite(string fullPath)
    {
        string trimmed = fullPath?.Trim() ?? string.Empty;
        if (string.Equals(SelectedSpritePath, trimmed, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(trimmed))
            return;

        SelectedSpritePath = trimmed;
        ImageSequence++;
        if (ImageSequence == 0) ImageSequence = 1;
    }

    public float GetEffectiveTimeSec()
    {
        if (FreezeTime)
            return FrozenTimeSec;

        _lastLiveTimeSec = (Environment.TickCount64 - _startMs) * 0.001f;
        return _lastLiveTimeSec;
    }

    public void SetFreeze(bool freeze)
    {
        if (freeze && !FreezeTime)
            FrozenTimeSec = _lastLiveTimeSec;
        FreezeTime = freeze;
    }

    public void ApplyPresetForType(int type)
    {
        ParticleType = Math.Clamp(type, 0, TypeNames.Length - 1);
        switch (ParticleType)
        {
            case 0: // Sakura Petals
                Density = 0.58f; Size = 1.05f; Speed = 0.80f; WindX = 0.35f;
                Opacity = 0.90f; Glow = 0.25f; AdditiveBlend = false;
                TintColor = new Vector3(1.00f, 0.76f, 0.86f); ColorVariation = 0.80f;
                ForegroundBokeh = 0.75f;
                break;
            case 1: // Soft Snow
                Density = 0.68f; Size = 0.95f; Speed = 0.75f; WindX = 0.18f;
                Opacity = 0.86f; Glow = 0.30f; AdditiveBlend = false;
                TintColor = new Vector3(0.95f, 0.97f, 1.00f); ColorVariation = 0.45f;
                ForegroundBokeh = 0.85f;
                break;
            case 2: // Fireflies / Embers
                Density = 0.52f; Size = 0.90f; Speed = 0.65f; WindX = 0.12f;
                Opacity = 0.92f; Glow = 1.25f; AdditiveBlend = true;
                TintColor = new Vector3(1.00f, 0.68f, 0.26f); ColorVariation = 0.85f;
                ForegroundBokeh = 0.65f;
                break;
            case 3: // Magical Sparkles
                Density = 0.56f; Size = 1.00f; Speed = 0.55f; WindX = 0.05f;
                Opacity = 0.92f; Glow = 1.35f; AdditiveBlend = true;
                TintColor = new Vector3(0.84f, 0.94f, 1.00f); ColorVariation = 0.75f;
                ForegroundBokeh = 0.40f;
                break;
            case 4: // Cinematic Dust Motes
                Density = 0.60f; Size = 0.75f; Speed = 0.35f; WindX = 0.08f;
                Opacity = 0.55f; Glow = 0.45f; AdditiveBlend = true;
                TintColor = new Vector3(1.00f, 0.94f, 0.84f); ColorVariation = 0.60f;
                ForegroundBokeh = 0.90f;
                break;
            case 5: // Dreamy Rain
                Density = 0.74f; Size = 1.10f; Speed = 1.15f; WindX = 0.28f;
                Opacity = 0.62f; Glow = 0.35f; AdditiveBlend = true;
                TintColor = new Vector3(0.82f, 0.90f, 1.00f); ColorVariation = 0.40f;
                ForegroundBokeh = 0.35f;
                break;
        }
    }

    public void SnapDepthAroundSubject(SharedCameraTracker cam)
    {
        if (!cam.HasCamera)
            return;

        float distMeters = cam.HasTargetTrack
            ? cam.TrackedDistanceMeters
            : Vector3.Distance(cam.CamPos, cam.CamLookAt);

        // Span layers from just in front of the lens to well behind the subject
        float nearM = Math.Clamp(distMeters * 0.35f, 0.20f, 30f);
        float farM  = Math.Clamp(distMeters + 8.0f, nearM + 2.0f, 300f);
        DepthNear = Math.Clamp(nearM / 1000f, 0.0002f, 0.5f);
        DepthFar  = Math.Clamp(farM  / 1000f, DepthNear + 0.005f, 0.95f);
    }
}
