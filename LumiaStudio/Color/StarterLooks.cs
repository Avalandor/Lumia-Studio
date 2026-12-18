using System.Numerics;

namespace LumiaStudio;

public sealed class StarterLookRecipe
{
    public string CameraId { get; init; } = string.Empty;
    public string Brand { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    // Primary & Tone
    public float Temp { get; init; }
    public float Tint { get; init; }
    public float Exposure { get; init; }
    public float Contrast { get; init; }
    public float Highlights { get; init; }
    public float Shadows { get; init; }
    public float Whites { get; init; }
    public float Blacks { get; init; }
    public float Clarity { get; init; }

    // Color & Wheels
    public float Vibrance { get; init; }
    public float Saturation { get; init; }
    public float WheelsStrength { get; init; } = 0.35f;
    public Vector3 Lift { get; init; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 Gamma { get; init; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 Gain { get; init; } = new(0.5f, 0.5f, 0.5f);

    // Master & RGB Curve parameters
    public float CurveContrast { get; init; }
    public float CurveGamma { get; init; }
    public float CurveBlackFade { get; init; }
    public float CurveWhiteRoll { get; init; }
    public Vector3 RedRgb { get; init; } = Vector3.Zero;   // (Shadows, Midtones, Highlights)
    public Vector3 GreenRgb { get; init; } = Vector3.Zero;
    public Vector3 BlueRgb { get; init; } = Vector3.Zero;

    // Optional Camera ISP Strength Override & 6-Band Selective HSL
    public float? ProfileStrengthOverride { get; init; }
    public Vector3[]? UserHsl { get; init; } // 6 bands: [0]=Red/Skin, [1]=Yellow, [2]=Green, [3]=Cyan, [4]=Blue, [5]=Magenta

    // Finish
    public int TonemapMode { get; init; } = 0;
    public float TonemapBlend { get; init; } = 0.0f;
    public float SoftLightOpacity { get; init; } = 0.0f;

    public ColorGradingSnapshot BuildSnapshot(CameraCatalog catalog, ColorGradingSnapshot? preserveCameraFrom = null)
    {
        var cam = catalog.GetById(CameraId);
        bool keepCam = preserveCameraFrom != null;
        var snap = new ColorGradingSnapshot
        {
            ActiveStarterLook = $"[{Brand}] {Name}",
            MasterStrength = 1.0f,
            CameraProfileId = keepCam ? preserveCameraFrom!.CameraProfileId : cam.Id,
            Camera = keepCam ? preserveCameraFrom!.Camera.Clone() : cam.Clone(),
            ProfileStrength = keepCam ? preserveCameraFrom!.ProfileStrength : (ProfileStrengthOverride ?? cam.DefaultStrength),
            Optics = keepCam ? preserveCameraFrom!.Optics.Clone() : OpticsPresetCatalog.GetDefaultForCamera(cam.Id),

            Temperature = Temp,
            Tint = Tint,
            Exposure = Exposure,
            Contrast = Contrast,
            Highlights = Highlights,
            Shadows = Shadows,
            Whites = Whites,
            Blacks = Blacks,
            Clarity = Clarity,

            Vibrance = Vibrance,
            Saturation = Saturation,
            WheelsStrength = WheelsStrength,
            LiftColor = Lift,
            GammaColor = Gamma,
            GainColor = Gain,

            EnableUserHSL = UserHsl != null && UserHsl.Length == 6,
            UserHSL = UserHsl != null && UserHsl.Length == 6
                ? (Vector3[])UserHsl.Clone()
                : new Vector3[6],

            CurveMode = 2,
            MasterBlendMode = 2,
            MasterCurve = HasMasterCurve()
                ? SplineMath.CreateParametricMaster(CurveContrast, CurveGamma, CurveBlackFade, CurveWhiteRoll)
                : SplineMath.CreateIdentityPoints(),
            RedCurve = RedRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(RedRgb.X, RedRgb.Y, RedRgb.Z)
                : SplineMath.CreateIdentityPoints(),
            GreenCurve = GreenRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(GreenRgb.X, GreenRgb.Y, GreenRgb.Z)
                : SplineMath.CreateIdentityPoints(),
            BlueCurve = BlueRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(BlueRgb.X, BlueRgb.Y, BlueRgb.Z)
                : SplineMath.CreateIdentityPoints(),

            TonemapMode = TonemapMode,
            TonemapBlend = TonemapBlend,
            SoftLightOpacity = SoftLightOpacity,
            SoftLightShadowProtect = 0.25f,
            SoftLightHighlightProtect = 0.25f,
            EnableDithering = true,
        };

        return snap;
    }

    private bool HasMasterCurve() =>
        MathF.Abs(CurveContrast) > 1e-4f || MathF.Abs(CurveGamma) > 1e-4f ||
        MathF.Abs(CurveBlackFade) > 1e-4f || MathF.Abs(CurveWhiteRoll) > 1e-4f;
}

public static class StarterLooks
{
    public static readonly string[] ColorGradeBrandOrder =
    [
        "Dreamy", "Natural", "Gothic",
        "Spring", "Summer", "Autumn", "Winter"
    ];

    public static readonly string[] CameraBrandOrder =
    [
        "Hasselblad", "Leica", "Sony", "Fujifilm", "Canon", "Nikon", "Kodak"
    ];

    public static readonly string[] BrandOrder =
    [
        "Dreamy", "Natural", "Gothic",
        "Spring", "Summer", "Autumn", "Winter",
        "Hasselblad", "Leica", "Sony", "Fujifilm", "Canon", "Nikon", "Kodak"
    ];

    public static int ColorGradeCount => All.Count(r => ColorGradeBrandOrder.Contains(r.Brand, StringComparer.OrdinalIgnoreCase));
    public static int CameraLookCount => All.Count(r => CameraBrandOrder.Contains(r.Brand, StringComparer.OrdinalIgnoreCase));

    public static readonly IReadOnlyList<StarterLookRecipe> All =
    [
        // ====================================================================
        //  DREAMY (5) — Airy, Ethereal & Fairytale GPose Looks
        // ====================================================================
        new()
        {
            CameraId = "kodak_portra_400", Brand = "Dreamy",
            Name = "Pastel Peach & Cloud",
            Description = "Airy sunlit peach-cream atmosphere with lifted pastel shadows, luminous skin, and silky Soft Print highlights.",
            ProfileStrengthOverride = 0.72f,
            Temp = 0.06f, Tint = 0.04f, Exposure = 0.08f, Contrast = -0.04f,
            Highlights = -0.14f, Shadows = 0.16f, Whites = 0.04f, Blacks = 0.05f, Clarity = 0.04f,
            Vibrance = 0.08f, Saturation = -0.06f,
            WheelsStrength = 0.28f,
            Lift = new(0.51f, 0.50f, 0.53f), Gamma = new(0.52f, 0.50f, 0.49f), Gain = new(0.54f, 0.51f, 0.48f),
            CurveContrast = 0.06f, CurveGamma = 0.06f, CurveBlackFade = 0.12f, CurveWhiteRoll = -0.10f,
            RedRgb = new(0.01f, 0.02f, 0.04f), BlueRgb = new(0.04f, -0.01f, -0.04f),
            TonemapMode = 4, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "leica_eternal_soft", Brand = "Dreamy",
            Name = "Rose Quartz Fairytale",
            Description = "Delicate rose-champagne glow with romantic blush highlights, creamy skin tones, and feathery fairytale softness.",
            ProfileStrengthOverride = 0.75f,
            Temp = 0.04f, Tint = 0.09f, Exposure = 0.07f, Contrast = -0.05f,
            Highlights = -0.12f, Shadows = 0.15f, Blacks = 0.04f, Clarity = 0.03f,
            Vibrance = 0.06f, Saturation = -0.07f,
            WheelsStrength = 0.30f,
            Lift = new(0.52f, 0.49f, 0.52f), Gamma = new(0.52f, 0.50f, 0.51f), Gain = new(0.55f, 0.50f, 0.52f),
            CurveContrast = 0.05f, CurveGamma = 0.05f, CurveBlackFade = 0.13f, CurveWhiteRoll = -0.11f,
            RedRgb = new(0.02f, 0.03f, 0.05f), GreenRgb = new(-0.01f, -0.01f, -0.02f), BlueRgb = new(0.03f, 0.00f, 0.01f),
            TonemapMode = 4, TonemapBlend = 0.40f,
        },
        new()
        {
            CameraId = "fujifilm_eterna", Brand = "Dreamy",
            Name = "Ethereal Lavender Mist",
            Description = "Cool lilac-violet twilight mist with pearlescent alabaster highlights and gentle matte-pastel shadow roll-off.",
            ProfileStrengthOverride = 0.72f,
            Temp = -0.06f, Tint = 0.11f, Exposure = 0.05f, Contrast = -0.04f,
            Highlights = -0.14f, Shadows = 0.14f, Blacks = 0.06f, Clarity = 0.05f,
            Vibrance = 0.07f, Saturation = -0.08f,
            WheelsStrength = 0.32f,
            Lift = new(0.51f, 0.48f, 0.55f), Gamma = new(0.50f, 0.49f, 0.52f), Gain = new(0.52f, 0.51f, 0.54f),
            CurveContrast = 0.07f, CurveGamma = 0.04f, CurveBlackFade = 0.14f, CurveWhiteRoll = -0.10f,
            RedRgb = new(0.01f, 0.00f, 0.02f), BlueRgb = new(0.06f, 0.02f, 0.03f),
            UserHsl = [new(0.00f, -0.04f, 0.04f), new(-0.04f, -0.14f, 0.02f), new(0.06f, -0.22f, 0.02f), new(0.04f, -0.08f, 0.04f), new(0.06f, 0.06f, 0.04f), new(-0.02f, 0.12f, 0.06f)],
            TonemapMode = 4, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "kodak_gold_200", Brand = "Dreamy",
            Name = "Golden Gossamer Afternoon",
            Description = "Warm honey-gold daydream sunlight with soft milk-glass shadows, glowing amber rims, and nostalgic softness.",
            ProfileStrengthOverride = 0.74f,
            Temp = 0.12f, Tint = 0.03f, Exposure = 0.07f, Contrast = -0.03f,
            Highlights = -0.14f, Shadows = 0.14f, Whites = 0.03f, Blacks = 0.05f, Clarity = 0.06f,
            Vibrance = 0.09f, Saturation = -0.04f,
            WheelsStrength = 0.30f,
            Lift = new(0.52f, 0.50f, 0.48f), Gamma = new(0.52f, 0.51f, 0.48f), Gain = new(0.56f, 0.52f, 0.46f),
            CurveContrast = 0.08f, CurveGamma = 0.05f, CurveBlackFade = 0.11f, CurveWhiteRoll = -0.11f,
            RedRgb = new(0.02f, 0.04f, 0.07f), BlueRgb = new(0.01f, -0.03f, -0.08f),
            TonemapMode = 4, TonemapBlend = 0.32f,
        },
        new()
        {
            CameraId = "sony_pp11_scinetone", Brand = "Dreamy",
            Name = "Moonlit Pearl & Silk",
            Description = "Poetic silver-blue moonlight for night portraits: luminous pearl skin, dreamy cyan-indigo haze, and soft highlight veil.",
            ProfileStrengthOverride = 0.72f,
            Temp = -0.10f, Tint = 0.03f, Exposure = 0.04f, Contrast = -0.03f,
            Highlights = -0.12f, Shadows = 0.14f, Blacks = 0.05f, Clarity = 0.06f,
            Vibrance = 0.06f, Saturation = -0.09f,
            WheelsStrength = 0.32f,
            Lift = new(0.48f, 0.50f, 0.55f), Gamma = new(0.49f, 0.50f, 0.52f), Gain = new(0.51f, 0.52f, 0.55f),
            CurveContrast = 0.08f, CurveGamma = 0.03f, CurveBlackFade = 0.12f, CurveWhiteRoll = -0.10f,
            RedRgb = new(-0.02f, 0.00f, 0.02f), BlueRgb = new(0.07f, 0.03f, 0.04f),
            TonemapMode = 4, TonemapBlend = 0.36f,
        },

        // ====================================================================
        //  NATURAL (5) — True-to-Life, Skin-Safe GPose & Gameplay Looks
        // ====================================================================
        new()
        {
            CameraId = "nikon_expeed_neutral", Brand = "Natural",
            Name = "True Daylight Clean",
            Description = "Honest, zero-cast natural daylight with clean foliage, true sky blues, and crisp everyday clarity for GPose & Gameplay.",
            ProfileStrengthOverride = 0.80f,
            Exposure = 0.03f, Highlights = -0.06f, Shadows = 0.06f, Clarity = 0.18f,
            Vibrance = 0.08f, Saturation = 0.00f,
            CurveContrast = 0.12f, CurveGamma = 0.02f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.04f,
            TonemapMode = 3, TonemapBlend = 0.20f,
        },
        new()
        {
            CameraId = "canon_eos_portrait", Brand = "Natural",
            Name = "Soft Window Portrait",
            Description = "Gentle natural window-light warmth with flattering, true-to-life skin tones and smooth highlight roll-off.",
            ProfileStrengthOverride = 0.78f,
            Temp = 0.025f, Tint = 0.01f, Exposure = 0.05f,
            Highlights = -0.08f, Shadows = 0.09f, Clarity = 0.12f,
            Vibrance = 0.07f, Saturation = -0.01f,
            CurveContrast = 0.10f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
            RedRgb = new(0.00f, 0.01f, 0.02f), BlueRgb = new(0.01f, 0.00f, -0.02f),
        },
        new()
        {
            CameraId = "fujifilm_provia", Brand = "Natural",
            Name = "Morning Dew Botanical",
            Description = "Fresh outdoor morning clarity with lush, believable botanical greens, airy skies, and crisp micro-contrast.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.02f, Tint = 0.01f, Exposure = 0.04f,
            Highlights = -0.08f, Shadows = 0.08f, Clarity = 0.20f,
            Vibrance = 0.11f, Saturation = 0.01f,
            WheelsStrength = 0.22f,
            Lift = new(0.49f, 0.50f, 0.52f), Gamma = new(0.50f, 0.50f, 0.50f), Gain = new(0.51f, 0.51f, 0.49f),
            CurveContrast = 0.14f, CurveGamma = 0.02f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.05f,
            UserHsl = [new(0.00f, 0.00f, 0.00f), new(-0.03f, 0.04f, 0.02f), new(0.04f, 0.08f, -0.02f), new(0.00f, 0.06f, 0.02f), new(0.00f, 0.04f, -0.02f), new(0.00f, 0.00f, 0.00f)],
        },
        new()
        {
            CameraId = "hasselblad_x2d_golden", Brand = "Natural",
            Name = "Golden Hour Natural",
            Description = "Balanced late-afternoon sunlight that warms skin and highlights naturally without heavy artificial orange casts.",
            ProfileStrengthOverride = 0.72f,
            Temp = 0.065f, Tint = 0.01f, Exposure = 0.03f,
            Highlights = -0.10f, Shadows = 0.07f, Clarity = 0.16f,
            Vibrance = 0.09f, Saturation = 0.00f,
            WheelsStrength = 0.24f,
            Lift = new(0.50f, 0.50f, 0.51f), Gamma = new(0.51f, 0.50f, 0.49f), Gain = new(0.53f, 0.51f, 0.47f),
            CurveContrast = 0.14f, CurveGamma = 0.02f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
            TonemapMode = 1, TonemapBlend = 0.22f,
        },
        new()
        {
            CameraId = "hasselblad_x2d_portrait", Brand = "Natural",
            Name = "Nordic Neutral Studio",
            Description = "Pure editorial medium-format color fidelity with neutral whites, sculpted tonal depth, and zero color bias.",
            ProfileStrengthOverride = 0.82f,
            Temp = -0.01f, Exposure = 0.03f, Highlights = -0.06f, Shadows = 0.05f, Clarity = 0.22f,
            Vibrance = 0.05f, Saturation = -0.02f,
            CurveContrast = 0.14f, CurveGamma = 0.01f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
            TonemapMode = 1, TonemapBlend = 0.20f,
        },

        // ====================================================================
        //  GOTHIC (5) — Dark Fantasy, Dramatic Chiaroscuro & Cathedral Looks
        // ====================================================================
        new()
        {
            CameraId = "leica_sl3_contemporary", Brand = "Gothic",
            Name = "Cathedral Velvet Noir",
            Description = "Deep velvet charcoal blacks, sculpted ivory-silver highlights, and refined dark-editorial gothic desaturation.",
            ProfileStrengthOverride = 0.85f,
            Temp = -0.05f, Tint = 0.01f, Exposure = -0.08f, Contrast = 0.10f,
            Highlights = -0.10f, Shadows = -0.14f, Whites = 0.06f, Blacks = -0.08f, Clarity = 0.28f,
            Vibrance = -0.12f, Saturation = -0.26f,
            WheelsStrength = 0.34f,
            Lift = new(0.48f, 0.49f, 0.52f), Gamma = new(0.49f, 0.49f, 0.50f), Gain = new(0.51f, 0.51f, 0.52f),
            CurveContrast = 0.26f, CurveGamma = -0.05f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.05f,
            TonemapMode = 1, TonemapBlend = 0.40f, SoftLightOpacity = 0.14f,
        },
        new()
        {
            CameraId = "sony_creative_fl", Brand = "Gothic",
            Name = "Crimson Rose & Ash",
            Description = "Iconic dark-fantasy selective color: slate-ash surroundings and muted greens while deep crimson reds stay lush and vivid.",
            ProfileStrengthOverride = 0.82f,
            Temp = -0.04f, Tint = 0.02f, Exposure = -0.07f, Contrast = 0.08f,
            Highlights = -0.10f, Shadows = -0.12f, Blacks = -0.06f, Clarity = 0.26f,
            Vibrance = -0.06f, Saturation = -0.16f,
            WheelsStrength = 0.32f,
            Lift = new(0.48f, 0.49f, 0.52f), Gamma = new(0.50f, 0.49f, 0.50f), Gain = new(0.52f, 0.50f, 0.50f),
            CurveContrast = 0.24f, CurveGamma = -0.04f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
            UserHsl = [new(-0.02f, 0.26f, -0.04f), new(-0.06f, -0.35f, -0.04f), new(0.04f, -0.58f, -0.08f), new(0.02f, -0.45f, -0.06f), new(-0.02f, -0.32f, -0.06f), new(-0.04f, -0.10f, -0.04f)],
            TonemapMode = 1, TonemapBlend = 0.38f, SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "kodak_cinestill_800t", Brand = "Gothic",
            Name = "Moonlit Ishgard Slate",
            Description = "Cold steel-blue gothic stone atmosphere with deep indigo shadows, crisp frost highlights, and pale porcelain skin.",
            ProfileStrengthOverride = 0.78f,
            Temp = -0.14f, Tint = 0.00f, Exposure = -0.06f, Contrast = 0.08f,
            Highlights = -0.08f, Shadows = -0.10f, Whites = 0.04f, Blacks = -0.06f, Clarity = 0.26f,
            Vibrance = -0.08f, Saturation = -0.22f,
            WheelsStrength = 0.36f,
            Lift = new(0.46f, 0.49f, 0.56f), Gamma = new(0.48f, 0.49f, 0.53f), Gain = new(0.50f, 0.51f, 0.54f),
            CurveContrast = 0.24f, CurveGamma = -0.03f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
            RedRgb = new(-0.06f, -0.01f, 0.02f), BlueRgb = new(0.10f, 0.03f, 0.02f),
            TonemapMode = 1, TonemapBlend = 0.36f, SoftLightOpacity = 0.10f,
        },
        new()
        {
            CameraId = "leica_brass_vintage", Brand = "Gothic",
            Name = "Candlelit Baroque Amber",
            Description = "Old-master chiaroscuro oil-painting look: abyssal obsidian shadows illuminated by warm antique bronze candlelight.",
            ProfileStrengthOverride = 0.80f,
            Temp = 0.10f, Tint = 0.01f, Exposure = -0.10f, Contrast = 0.10f,
            Highlights = -0.12f, Shadows = -0.16f, Blacks = -0.08f, Clarity = 0.24f,
            Vibrance = -0.08f, Saturation = -0.20f,
            WheelsStrength = 0.36f,
            Lift = new(0.49f, 0.48f, 0.47f), Gamma = new(0.51f, 0.49f, 0.47f), Gain = new(0.56f, 0.51f, 0.44f),
            CurveContrast = 0.28f, CurveGamma = -0.06f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.02f, 0.03f, 0.08f), BlueRgb = new(0.02f, -0.04f, -0.10f),
            TonemapMode = 1, TonemapBlend = 0.42f, SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "sony_venice2_cinealta", Brand = "Gothic",
            Name = "Obsidian Violet Nocturne",
            Description = "Dark plum-violet midnight shadows, eerie silvery moonlight highlights, and dramatic gothic cinema contrast.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.08f, Tint = 0.09f, Exposure = -0.09f, Contrast = 0.09f,
            Highlights = -0.10f, Shadows = -0.13f, Blacks = -0.07f, Clarity = 0.25f,
            Vibrance = -0.06f, Saturation = -0.18f,
            WheelsStrength = 0.36f,
            Lift = new(0.50f, 0.46f, 0.56f), Gamma = new(0.50f, 0.48f, 0.52f), Gain = new(0.52f, 0.50f, 0.54f),
            CurveContrast = 0.26f, CurveGamma = -0.05f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.07f,
            RedRgb = new(0.02f, 0.00f, 0.02f), GreenRgb = new(-0.03f, -0.02f, -0.01f), BlueRgb = new(0.09f, 0.02f, 0.02f),
            UserHsl = [new(0.00f, -0.06f, 0.00f), new(-0.04f, -0.28f, -0.04f), new(0.06f, -0.45f, -0.08f), new(0.02f, -0.24f, -0.04f), new(0.04f, 0.04f, -0.04f), new(-0.02f, 0.16f, -0.02f)],
            TonemapMode = 1, TonemapBlend = 0.40f, SoftLightOpacity = 0.12f,
        },

        // ====================================================================
        //  SPRING (5) — Sakura Blossoms, Fresh Botanicals & Pastel Morning Light
        // ====================================================================
        new()
        {
            CameraId = "kodak_portra_400", Brand = "Spring",
            Name = "Sakura Breeze",
            Description = "Soft pink-cream sakura atmosphere with airy highlights, delicate blush skin tones, and gentle pastel spring haze.",
            ProfileStrengthOverride = 0.74f,
            Temp = 0.03f, Tint = 0.08f, Exposure = 0.07f, Contrast = -0.04f,
            Highlights = -0.12f, Shadows = 0.14f, Whites = 0.04f, Blacks = 0.04f, Clarity = 0.06f,
            Vibrance = 0.09f, Saturation = -0.05f,
            WheelsStrength = 0.28f,
            Lift = new(0.51f, 0.49f, 0.52f), Gamma = new(0.52f, 0.50f, 0.51f), Gain = new(0.55f, 0.50f, 0.52f),
            CurveContrast = 0.07f, CurveGamma = 0.05f, CurveBlackFade = 0.11f, CurveWhiteRoll = -0.10f,
            RedRgb = new(0.01f, 0.02f, 0.04f), BlueRgb = new(0.03f, 0.00f, 0.01f),
            UserHsl = [new(0.02f, 0.04f, 0.03f), new(-0.03f, -0.08f, 0.02f), new(0.05f, -0.06f, 0.03f), new(0.02f, 0.00f, 0.02f), new(0.02f, 0.04f, 0.02f), new(-0.03f, 0.18f, 0.06f)],
            TonemapMode = 4, TonemapBlend = 0.34f,
        },
        new()
        {
            CameraId = "fujifilm_provia", Brand = "Spring",
            Name = "Dewdrop Meadow",
            Description = "Crisp spring morning greens, clean daylight whites, fresh botanical vibrance, and natural outdoor clarity.",
            ProfileStrengthOverride = 0.78f,
            Temp = -0.01f, Tint = 0.02f, Exposure = 0.05f, Contrast = 0.02f,
            Highlights = -0.08f, Shadows = 0.10f, Whites = 0.03f, Clarity = 0.18f,
            Vibrance = 0.14f, Saturation = 0.02f,
            WheelsStrength = 0.22f,
            Lift = new(0.49f, 0.51f, 0.51f), Gamma = new(0.50f, 0.51f, 0.50f), Gain = new(0.51f, 0.52f, 0.49f),
            CurveContrast = 0.12f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
            UserHsl = [new(0.00f, 0.02f, 0.01f), new(-0.04f, 0.08f, 0.03f), new(0.03f, 0.16f, 0.02f), new(0.02f, 0.08f, 0.02f), new(-0.02f, 0.06f, 0.00f), new(0.00f, 0.04f, 0.02f)],
            TonemapMode = 3, TonemapBlend = 0.22f,
        },
        new()
        {
            CameraId = "leica_eternal_soft", Brand = "Spring",
            Name = "Wisteria Pastel",
            Description = "Romantic lilac-violet floral tones with soft milk-glass shadows, pearlescent highlights, and delicate sunlit petals.",
            ProfileStrengthOverride = 0.74f,
            Temp = -0.04f, Tint = 0.10f, Exposure = 0.06f, Contrast = -0.04f,
            Highlights = -0.13f, Shadows = 0.14f, Blacks = 0.05f, Clarity = 0.06f,
            Vibrance = 0.09f, Saturation = -0.06f,
            WheelsStrength = 0.30f,
            Lift = new(0.51f, 0.49f, 0.54f), Gamma = new(0.51f, 0.49f, 0.52f), Gain = new(0.53f, 0.51f, 0.54f),
            CurveContrast = 0.07f, CurveGamma = 0.04f, CurveBlackFade = 0.12f, CurveWhiteRoll = -0.10f,
            RedRgb = new(0.01f, 0.01f, 0.02f), BlueRgb = new(0.05f, 0.02f, 0.03f),
            UserHsl = [new(0.01f, -0.02f, 0.02f), new(-0.04f, -0.10f, 0.02f), new(0.05f, -0.10f, 0.02f), new(0.03f, -0.04f, 0.03f), new(0.05f, 0.10f, 0.03f), new(-0.02f, 0.20f, 0.05f)],
            TonemapMode = 4, TonemapBlend = 0.34f,
        },
        new()
        {
            CameraId = "canon_eos_portrait", Brand = "Spring",
            Name = "Apricot Picnic",
            Description = "Warm honey-apricot spring afternoon glow with cheerful foliage, flattering skin warmth, and silky film roll-off.",
            ProfileStrengthOverride = 0.76f,
            Temp = 0.08f, Tint = 0.03f, Exposure = 0.06f, Contrast = -0.01f,
            Highlights = -0.11f, Shadows = 0.12f, Whites = 0.03f, Blacks = 0.03f, Clarity = 0.10f,
            Vibrance = 0.12f, Saturation = -0.01f,
            WheelsStrength = 0.26f,
            Lift = new(0.51f, 0.50f, 0.49f), Gamma = new(0.52f, 0.51f, 0.48f), Gain = new(0.55f, 0.52f, 0.47f),
            CurveContrast = 0.10f, CurveGamma = 0.04f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.08f,
            RedRgb = new(0.01f, 0.03f, 0.05f), BlueRgb = new(0.01f, -0.02f, -0.05f),
            UserHsl = [new(0.02f, 0.06f, 0.02f), new(-0.03f, 0.12f, 0.03f), new(-0.04f, 0.06f, 0.02f), new(0.00f, 0.02f, 0.00f), new(-0.02f, 0.00f, 0.00f), new(0.02f, 0.06f, 0.02f)],
            TonemapMode = 4, TonemapBlend = 0.26f,
        },
        new()
        {
            CameraId = "fujifilm_eterna", Brand = "Spring",
            Name = "Spring Rain",
            Description = "Overcast petrichor mood with cool misty blues, hydrated emerald leaves, and gentle watercolor matte contrast.",
            ProfileStrengthOverride = 0.78f,
            Temp = -0.07f, Tint = 0.01f, Exposure = 0.02f, Contrast = -0.02f,
            Highlights = -0.10f, Shadows = 0.10f, Blacks = 0.04f, Clarity = 0.12f,
            Vibrance = 0.08f, Saturation = -0.08f,
            WheelsStrength = 0.28f,
            Lift = new(0.48f, 0.51f, 0.54f), Gamma = new(0.49f, 0.51f, 0.52f), Gain = new(0.50f, 0.52f, 0.53f),
            CurveContrast = 0.10f, CurveGamma = 0.02f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.02f, 0.00f, 0.00f), BlueRgb = new(0.05f, 0.02f, 0.02f),
            UserHsl = [new(0.00f, -0.02f, 0.01f), new(-0.03f, -0.10f, 0.00f), new(0.06f, 0.14f, -0.03f), new(0.03f, 0.12f, 0.01f), new(-0.02f, 0.08f, -0.02f), new(0.00f, -0.06f, 0.00f)],
            TonemapMode = 4, TonemapBlend = 0.30f,
        },

        // ====================================================================
        //  SUMMER (5) — Tropical Coast, Vivid Sunshine & Festival Nights
        // ====================================================================
        new()
        {
            CameraId = "nikon_vivid_landscape", Brand = "Summer",
            Name = "Turquoise Coast",
            Description = "Bright tropical beach look with sparkling aqua-cyan waters, warm sun-kissed skin, and crisp daylight punch.",
            ProfileStrengthOverride = 0.76f,
            Temp = 0.04f, Tint = -0.02f, Exposure = 0.06f, Contrast = 0.04f,
            Highlights = -0.10f, Shadows = 0.10f, Whites = 0.05f, Clarity = 0.20f,
            Vibrance = 0.18f, Saturation = 0.03f,
            WheelsStrength = 0.26f,
            Lift = new(0.48f, 0.51f, 0.53f), Gamma = new(0.51f, 0.51f, 0.50f), Gain = new(0.54f, 0.52f, 0.48f),
            CurveContrast = 0.14f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
            UserHsl = [new(0.01f, 0.06f, 0.01f), new(-0.02f, 0.10f, 0.02f), new(0.06f, 0.06f, 0.00f), new(-0.04f, 0.26f, 0.04f), new(-0.06f, 0.18f, 0.02f), new(0.00f, 0.02f, 0.00f)],
            TonemapMode = 1, TonemapBlend = 0.24f,
        },
        new()
        {
            CameraId = "leica_q3_vivid", Brand = "Summer",
            Name = "Midsummer Sunburst",
            Description = "High-energy clear summer sky with rich sunlit greens, luminous highlights, and vibrant editorial clarity.",
            ProfileStrengthOverride = 0.78f,
            Temp = 0.05f, Tint = 0.00f, Exposure = 0.06f, Contrast = 0.06f,
            Highlights = -0.10f, Shadows = 0.08f, Whites = 0.06f, Clarity = 0.24f,
            Vibrance = 0.16f, Saturation = 0.04f,
            WheelsStrength = 0.24f,
            Lift = new(0.49f, 0.50f, 0.52f), Gamma = new(0.51f, 0.51f, 0.49f), Gain = new(0.54f, 0.52f, 0.48f),
            CurveContrast = 0.16f, CurveGamma = 0.02f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.05f,
            UserHsl = [new(0.00f, 0.06f, 0.01f), new(-0.02f, 0.12f, 0.03f), new(0.02f, 0.14f, 0.00f), new(-0.02f, 0.14f, 0.02f), new(-0.02f, 0.14f, -0.02f), new(0.00f, 0.06f, 0.00f)],
            TonemapMode = 1, TonemapBlend = 0.26f,
        },
        new()
        {
            CameraId = "fujifilm_classic_neg", Brand = "Summer",
            Name = "Citrus Soda",
            Description = "Playful retro-summer palette with zesty golden-yellows, fresh teal skies, and punchy filmic contrast.",
            ProfileStrengthOverride = 0.74f,
            Temp = 0.06f, Tint = -0.02f, Exposure = 0.05f, Contrast = 0.05f,
            Highlights = -0.12f, Shadows = 0.10f, Whites = 0.04f, Blacks = 0.03f, Clarity = 0.16f,
            Vibrance = 0.15f, Saturation = 0.02f,
            WheelsStrength = 0.30f,
            Lift = new(0.48f, 0.52f, 0.53f), Gamma = new(0.51f, 0.51f, 0.49f), Gain = new(0.55f, 0.53f, 0.46f),
            CurveContrast = 0.16f, CurveGamma = 0.03f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.01f, 0.02f, 0.04f), BlueRgb = new(0.04f, -0.01f, -0.05f),
            UserHsl = [new(0.02f, 0.08f, 0.02f), new(-0.03f, 0.22f, 0.04f), new(0.06f, 0.04f, -0.02f), new(-0.04f, 0.20f, 0.02f), new(-0.06f, 0.10f, 0.00f), new(0.02f, 0.06f, 0.02f)],
            TonemapMode = 1, TonemapBlend = 0.28f,
        },
        new()
        {
            CameraId = "kodak_gold_200", Brand = "Summer",
            Name = "Mango Sunset",
            Description = "Lush late-summer sunset drenched in mango-coral warmth, glowing amber rims, and golden sunlit shadows.",
            ProfileStrengthOverride = 0.80f,
            Temp = 0.15f, Tint = 0.04f, Exposure = 0.04f, Contrast = 0.04f,
            Highlights = -0.14f, Shadows = 0.10f, Whites = 0.03f, Blacks = 0.02f, Clarity = 0.14f,
            Vibrance = 0.14f, Saturation = 0.02f,
            WheelsStrength = 0.34f,
            Lift = new(0.51f, 0.49f, 0.48f), Gamma = new(0.53f, 0.50f, 0.46f), Gain = new(0.58f, 0.52f, 0.43f),
            CurveContrast = 0.15f, CurveGamma = 0.02f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.09f,
            RedRgb = new(0.02f, 0.05f, 0.08f), BlueRgb = new(0.01f, -0.04f, -0.09f),
            UserHsl = [new(0.03f, 0.14f, 0.01f), new(-0.04f, 0.20f, 0.02f), new(-0.06f, -0.10f, -0.02f), new(-0.02f, 0.04f, 0.00f), new(0.02f, 0.04f, -0.04f), new(-0.04f, 0.12f, 0.01f)],
            TonemapMode = 1, TonemapBlend = 0.32f,
        },
        new()
        {
            CameraId = "kodak_cinestill_800t", Brand = "Summer",
            Name = "Matsuri Night",
            Description = "Warm festival lantern amber balanced against deep indigo summer-night skies for vibrant nocturnal GPose.",
            ProfileStrengthOverride = 0.78f,
            Temp = -0.05f, Tint = 0.03f, Exposure = -0.02f, Contrast = 0.07f,
            Highlights = -0.12f, Shadows = 0.06f, Whites = 0.05f, Blacks = -0.04f, Clarity = 0.22f,
            Vibrance = 0.16f, Saturation = 0.02f,
            WheelsStrength = 0.36f,
            Lift = new(0.47f, 0.49f, 0.56f), Gamma = new(0.50f, 0.50f, 0.52f), Gain = new(0.56f, 0.52f, 0.46f),
            CurveContrast = 0.20f, CurveGamma = 0.00f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.07f,
            RedRgb = new(-0.03f, 0.02f, 0.06f), BlueRgb = new(0.08f, 0.02f, -0.04f),
            UserHsl = [new(0.02f, 0.16f, 0.02f), new(-0.04f, 0.18f, 0.04f), new(0.04f, -0.08f, -0.02f), new(0.02f, 0.12f, 0.02f), new(0.03f, 0.14f, -0.02f), new(-0.02f, 0.12f, 0.02f)],
            TonemapMode = 1, TonemapBlend = 0.34f, SoftLightOpacity = 0.08f,
        },

        // ====================================================================
        //  AUTUMN (5) — Maple Foliage, Cozy Coffee & Golden Harvest
        // ====================================================================
        new()
        {
            CameraId = "hasselblad_x2d_golden", Brand = "Autumn",
            Name = "Crimson Maple",
            Description = "Rich scarlet-and-amber autumn foliage with sculpted contrast and warm, true-to-life golden-hour skin fidelity.",
            ProfileStrengthOverride = 0.78f,
            Temp = 0.09f, Tint = 0.03f, Exposure = 0.02f, Contrast = 0.05f,
            Highlights = -0.10f, Shadows = 0.05f, Whites = 0.03f, Blacks = -0.02f, Clarity = 0.20f,
            Vibrance = 0.12f, Saturation = 0.00f,
            WheelsStrength = 0.30f,
            Lift = new(0.50f, 0.49f, 0.49f), Gamma = new(0.52f, 0.50f, 0.47f), Gain = new(0.56f, 0.51f, 0.45f),
            CurveContrast = 0.16f, CurveGamma = 0.01f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
            UserHsl = [new(-0.02f, 0.22f, -0.02f), new(-0.08f, 0.18f, -0.01f), new(-0.14f, -0.24f, -0.04f), new(0.00f, -0.14f, 0.00f), new(-0.02f, -0.08f, -0.02f), new(-0.04f, 0.04f, -0.02f)],
            TonemapMode = 1, TonemapBlend = 0.30f,
        },
        new()
        {
            CameraId = "fujifilm_classic_chrome", Brand = "Autumn",
            Name = "Cinnamon Latte",
            Description = "Soft creamy brown-caramel aesthetic with lifted matte shadows, muted greens, and cozy indoor cafe warmth.",
            ProfileStrengthOverride = 0.80f,
            Temp = 0.10f, Tint = 0.02f, Exposure = 0.04f, Contrast = -0.03f,
            Highlights = -0.14f, Shadows = 0.12f, Blacks = 0.06f, Clarity = 0.08f,
            Vibrance = 0.02f, Saturation = -0.12f,
            WheelsStrength = 0.32f,
            Lift = new(0.52f, 0.50f, 0.48f), Gamma = new(0.52f, 0.50f, 0.47f), Gain = new(0.55f, 0.52f, 0.47f),
            CurveContrast = 0.09f, CurveGamma = 0.03f, CurveBlackFade = 0.12f, CurveWhiteRoll = -0.10f,
            RedRgb = new(0.02f, 0.03f, 0.05f), BlueRgb = new(0.00f, -0.03f, -0.06f),
            UserHsl = [new(0.02f, 0.04f, 0.01f), new(-0.06f, 0.06f, -0.02f), new(-0.10f, -0.38f, -0.04f), new(0.00f, -0.26f, 0.00f), new(-0.02f, -0.22f, -0.02f), new(0.00f, -0.10f, 0.00f)],
            TonemapMode = 4, TonemapBlend = 0.36f,
        },
        new()
        {
            CameraId = "leica_brass_vintage", Brand = "Autumn",
            Name = "Amber Harvest",
            Description = "Deep burnished copper and honeyed wheat fields under mellow late-autumn twilight with rich filmic depth.",
            ProfileStrengthOverride = 0.78f,
            Temp = 0.13f, Tint = 0.01f, Exposure = 0.00f, Contrast = 0.06f,
            Highlights = -0.12f, Shadows = 0.02f, Blacks = -0.03f, Clarity = 0.18f,
            Vibrance = 0.08f, Saturation = -0.06f,
            WheelsStrength = 0.34f,
            Lift = new(0.50f, 0.49f, 0.47f), Gamma = new(0.52f, 0.50f, 0.46f), Gain = new(0.57f, 0.52f, 0.44f),
            CurveContrast = 0.18f, CurveGamma = -0.01f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.08f,
            RedRgb = new(0.01f, 0.04f, 0.07f), BlueRgb = new(0.00f, -0.04f, -0.09f),
            UserHsl = [new(0.02f, 0.10f, -0.01f), new(-0.06f, 0.18f, -0.01f), new(-0.12f, -0.32f, -0.05f), new(0.00f, -0.20f, -0.02f), new(-0.02f, -0.16f, -0.04f), new(0.00f, -0.08f, -0.02f)],
            TonemapMode = 1, TonemapBlend = 0.34f, SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "sony_creative_fl", Brand = "Autumn",
            Name = "Misty Pine",
            Description = "Cool overcast autumn forest with deep evergreen pines, muted russet accents, and atmospheric woodland fog.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.04f, Tint = -0.01f, Exposure = -0.03f, Contrast = 0.04f,
            Highlights = -0.10f, Shadows = 0.04f, Blacks = 0.02f, Clarity = 0.20f,
            Vibrance = 0.02f, Saturation = -0.14f,
            WheelsStrength = 0.30f,
            Lift = new(0.48f, 0.50f, 0.52f), Gamma = new(0.49f, 0.50f, 0.50f), Gain = new(0.52f, 0.51f, 0.49f),
            CurveContrast = 0.16f, CurveGamma = -0.02f, CurveBlackFade = 0.07f, CurveWhiteRoll = -0.07f,
            UserHsl = [new(-0.01f, 0.10f, -0.01f), new(-0.08f, 0.04f, -0.03f), new(0.04f, -0.12f, -0.06f), new(0.02f, -0.18f, -0.02f), new(-0.02f, -0.14f, -0.04f), new(0.00f, -0.16f, -0.02f)],
            TonemapMode = 1, TonemapBlend = 0.32f,
        },
        new()
        {
            CameraId = "hasselblad_x2d_portrait", Brand = "Autumn",
            Name = "Crisp Cider",
            Description = "Clean medium-format autumn editorial grade with terracotta midtones, crisp clarity, and balanced cool shadows.",
            ProfileStrengthOverride = 0.80f,
            Temp = 0.06f, Tint = 0.01f, Exposure = 0.03f, Contrast = 0.04f,
            Highlights = -0.08f, Shadows = 0.06f, Whites = 0.03f, Clarity = 0.22f,
            Vibrance = 0.08f, Saturation = -0.04f,
            WheelsStrength = 0.26f,
            Lift = new(0.49f, 0.50f, 0.52f), Gamma = new(0.51f, 0.50f, 0.49f), Gain = new(0.54f, 0.51f, 0.47f),
            CurveContrast = 0.15f, CurveGamma = 0.01f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
            UserHsl = [new(0.01f, 0.10f, 0.00f), new(-0.06f, 0.10f, 0.00f), new(-0.10f, -0.26f, -0.03f), new(0.00f, -0.10f, 0.00f), new(-0.02f, -0.06f, -0.02f), new(0.00f, -0.04f, 0.00f)],
            TonemapMode = 1, TonemapBlend = 0.26f,
        },

        // ====================================================================
        //  WINTER (5) — Snowfall Daylight, Glacial Frost & Cozy Hearth
        // ====================================================================
        new()
        {
            CameraId = "nikon_expeed_neutral", Brand = "Winter",
            Name = "Fresh Powder",
            Description = "Bright, clean snow-day look with pure alabaster whites, crisp sky blue, and rosy-warm skin protection.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.06f, Tint = 0.02f, Exposure = 0.07f, Contrast = 0.02f,
            Highlights = -0.10f, Shadows = 0.12f, Whites = 0.06f, Clarity = 0.18f,
            Vibrance = 0.10f, Saturation = -0.04f,
            WheelsStrength = 0.24f,
            Lift = new(0.49f, 0.50f, 0.53f), Gamma = new(0.50f, 0.50f, 0.51f), Gain = new(0.51f, 0.52f, 0.53f),
            CurveContrast = 0.12f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
            UserHsl = [new(0.01f, 0.08f, 0.02f), new(-0.02f, -0.10f, 0.02f), new(0.04f, -0.14f, 0.00f), new(0.02f, 0.10f, 0.03f), new(0.00f, 0.12f, 0.01f), new(0.00f, 0.02f, 0.02f)],
            TonemapMode = 3, TonemapBlend = 0.24f,
        },
        new()
        {
            CameraId = "hasselblad_x2d_landscape", Brand = "Winter",
            Name = "Glacier Frost",
            Description = "Cool sapphire-cyan ice tones with sparkling frost highlights, deep arctic blues, and sculpted high-clarity contrast.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.13f, Tint = -0.01f, Exposure = 0.03f, Contrast = 0.06f,
            Highlights = -0.08f, Shadows = 0.04f, Whites = 0.06f, Blacks = -0.03f, Clarity = 0.26f,
            Vibrance = 0.08f, Saturation = -0.10f,
            WheelsStrength = 0.34f,
            Lift = new(0.47f, 0.50f, 0.56f), Gamma = new(0.48f, 0.50f, 0.53f), Gain = new(0.50f, 0.52f, 0.55f),
            CurveContrast = 0.18f, CurveGamma = 0.00f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
            RedRgb = new(-0.04f, -0.01f, 0.01f), BlueRgb = new(0.08f, 0.03f, 0.04f),
            UserHsl = [new(0.00f, 0.02f, 0.01f), new(-0.04f, -0.22f, 0.00f), new(0.06f, -0.26f, -0.02f), new(0.00f, 0.20f, 0.03f), new(-0.02f, 0.18f, -0.02f), new(0.00f, -0.06f, 0.00f)],
            TonemapMode = 1, TonemapBlend = 0.28f,
        },
        new()
        {
            CameraId = "sony_pp11_scinetone", Brand = "Winter",
            Name = "Aurora Pine",
            Description = "Deep arctic night sky infused with subtle emerald-teal aurora glow, cool silver moonlight, and luminous skin.",
            ProfileStrengthOverride = 0.78f,
            Temp = -0.11f, Tint = -0.04f, Exposure = -0.03f, Contrast = 0.06f,
            Highlights = -0.10f, Shadows = 0.04f, Whites = 0.04f, Blacks = -0.05f, Clarity = 0.22f,
            Vibrance = 0.10f, Saturation = -0.08f,
            WheelsStrength = 0.34f,
            Lift = new(0.46f, 0.51f, 0.55f), Gamma = new(0.48f, 0.51f, 0.52f), Gain = new(0.50f, 0.53f, 0.54f),
            CurveContrast = 0.20f, CurveGamma = -0.01f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
            RedRgb = new(-0.04f, -0.01f, 0.01f), GreenRgb = new(0.02f, 0.03f, 0.04f), BlueRgb = new(0.07f, 0.02f, 0.03f),
            UserHsl = [new(0.00f, 0.02f, 0.02f), new(-0.02f, -0.16f, 0.00f), new(0.08f, 0.18f, 0.02f), new(-0.04f, 0.22f, 0.04f), new(-0.02f, 0.12f, -0.02f), new(0.02f, 0.08f, 0.00f)],
            TonemapMode = 1, TonemapBlend = 0.34f, SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "nikon_rich_tone_portrait", Brand = "Winter",
            Name = "Hearthside Cocoa",
            Description = "Cozy winter cabin split-tone: cool frosty shadows meeting warm amber-fireplace skin highlights and velvety depth.",
            ProfileStrengthOverride = 0.78f,
            Temp = 0.08f, Tint = 0.02f, Exposure = 0.01f, Contrast = 0.04f,
            Highlights = -0.12f, Shadows = 0.06f, Blacks = -0.02f, Clarity = 0.16f,
            Vibrance = 0.08f, Saturation = -0.05f,
            WheelsStrength = 0.34f,
            Lift = new(0.47f, 0.50f, 0.54f), Gamma = new(0.51f, 0.50f, 0.49f), Gain = new(0.57f, 0.52f, 0.45f),
            CurveContrast = 0.16f, CurveGamma = 0.00f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.02f, 0.03f, 0.07f), BlueRgb = new(0.06f, 0.00f, -0.07f),
            TonemapMode = 1, TonemapBlend = 0.32f,
        },
        new()
        {
            CameraId = "leica_m11_standard", Brand = "Winter",
            Name = "Coerthas Silver",
            Description = "Atmospheric cinematic snowfall grade with muted slate-silver tones, soft matte roll-off, and poetic winter stillness.",
            ProfileStrengthOverride = 0.80f,
            Temp = -0.09f, Tint = 0.01f, Exposure = 0.02f, Contrast = 0.02f,
            Highlights = -0.10f, Shadows = 0.08f, Whites = 0.04f, Blacks = 0.03f, Clarity = 0.16f,
            Vibrance = -0.04f, Saturation = -0.22f,
            WheelsStrength = 0.30f,
            Lift = new(0.48f, 0.50f, 0.54f), Gamma = new(0.49f, 0.50f, 0.52f), Gain = new(0.51f, 0.51f, 0.53f),
            CurveContrast = 0.14f, CurveGamma = 0.01f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.02f, 0.00f, 0.01f), BlueRgb = new(0.06f, 0.02f, 0.02f),
            TonemapMode = 4, TonemapBlend = 0.34f,
        },
        // ====================================================================
        //  HASSELBLAD (3)
        // ====================================================================
        new()
        {
            CameraId = "hasselblad_x2d_portrait", Brand = "Hasselblad",
            Name = "X2D Studio Portrait 90mm",
            Description = "True-to-life 16-bit HNCS skin tones, luminous highlight roll-off, and clean studio clarity.",
            Temp = 0.015f, Exposure = 0.04f, Clarity = 0.24f, Vibrance = 0.08f,
            CurveContrast = 0.10f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
            RedRgb = new(0.00f, 0.00f, 0.03f), BlueRgb = new(0.02f, 0.00f, 0.00f),
        },
        new()
        {
            CameraId = "hasselblad_x2d_landscape", Brand = "Hasselblad",
            Name = "X2D Landscape & Architectural 38mm",
            Description = "Deep Nordic cerulean skies, rich foliage density, and crisp architectural edge clarity.",
            Exposure = 0.02f, Highlights = -0.10f, Shadows = 0.08f, Clarity = 0.30f, Vibrance = 0.12f,
            CurveContrast = 0.18f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.06f,
            SoftLightOpacity = 0.10f,
        },
        new()
        {
            CameraId = "hasselblad_x2d_golden", Brand = "Hasselblad",
            Name = "X2D Golden Hour Editorial",
            Description = "Warm medium-format late-afternoon sunlight with silky golden highlights and editorial depth.",
            Temp = 0.09f, Tint = 0.01f, Exposure = 0.03f, Highlights = -0.08f, Clarity = 0.20f, Vibrance = 0.10f,
            CurveContrast = 0.14f, CurveGamma = 0.04f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
            RedRgb = new(0.00f, 0.03f, 0.06f), BlueRgb = new(0.03f, -0.02f, -0.06f),
        },

        // ====================================================================
        //  LEICA (7)
        // ====================================================================
        new()
        {
            CameraId = "leica_m11_standard", Brand = "Leica",
            Name = "M11 Summilux 35 (Natural Street)",
            Description = "Balanced Maestro IV color science with signature Leica reds and subtle 3D street pop.",
            Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.16f, CurveGamma = 0.01f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "leica_noctilux_classic", Brand = "Leica",
            Name = "Noctilux 50 Classic Analog",
            Description = "Warm golden analog highlights, subtle cool shadows, dreamy Noctilux halation, and rich contrast.",
            Temp = 0.05f, Clarity = 0.18f,
            CurveContrast = 0.22f, CurveGamma = 0.02f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.03f, 0.03f, 0.05f), BlueRgb = new(0.06f, -0.03f, -0.08f),
        },
        new()
        {
            CameraId = "leica_sl3_contemporary", Brand = "Leica",
            Name = "SL3 Contemporary Editorial",
            Description = "Restrained modern fashion editorial look with crisp micro-contrast and subtle matte blacks.",
            Temp = -0.02f, Highlights = -0.06f, Clarity = 0.26f, Saturation = -0.06f,
            CurveContrast = 0.18f, CurveGamma = 0.00f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.05f,
            BlueRgb = new(0.04f, 0.00f, -0.02f),
        },
        new()
        {
            CameraId = "leica_q3_vivid", Brand = "Leica",
            Name = "Q3 Vivid Reportage",
            Description = "Punchy street & travel reportage with bold primaries and energetic Summilux contrast.",
            Temp = 0.02f, Clarity = 0.28f, Vibrance = 0.14f,
            CurveContrast = 0.24f, CurveGamma = 0.02f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.14f,
        },
        new()
        {
            CameraId = "leica_eternal_soft", Brand = "Leica",
            Name = "Eternal Soft Cinematic",
            Description = "Dreamy, low-contrast pastel cinema with lifted shadows and soft highlight feathering.",
            Temp = 0.04f, Highlights = -0.14f, Shadows = 0.14f, Clarity = 0.06f, Saturation = -0.08f,
            CurveContrast = 0.06f, CurveGamma = 0.05f, CurveBlackFade = 0.14f, CurveWhiteRoll = -0.12f,
            TonemapMode = 4, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "leica_brass_vintage", Brand = "Leica",
            Name = "Brass Warm Vintage",
            Description = "Nostalgic rangefinder patina with warm amber highlights, muted colors, and vintage vignette.",
            Temp = 0.12f, Tint = 0.02f, Clarity = 0.20f, Saturation = -0.10f,
            CurveContrast = 0.20f, CurveGamma = 0.01f, CurveBlackFade = 0.07f, CurveWhiteRoll = -0.09f,
            RedRgb = new(0.02f, 0.04f, 0.08f), BlueRgb = new(-0.02f, -0.05f, -0.12f),
        },
        new()
        {
            CameraId = "leica_m11_monochrom", Brand = "Leica",
            Name = "M11 Monochrom Fine Art B&W",
            Description = "Sculptural fine-art silver-gelatin monochrome with deep tonal blacks and crisp luminous highlights.",
            Highlights = -0.05f, Shadows = 0.05f, Clarity = 0.32f,
            CurveContrast = 0.32f, CurveGamma = 0.00f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },

        // ====================================================================
        //  SONY (6)
        // ====================================================================
        new()
        {
            CameraId = "sony_pp11_scinetone", Brand = "Sony",
            Name = "PP11 S-Cinetone 85mm GM",
            Description = "Creamy Sony S-Cinetone peach skin, clean azure sky, and cinema highlight protection.",
            Temp = 0.02f, Clarity = 0.16f, Vibrance = 0.08f,
            CurveContrast = 0.18f, CurveGamma = 0.01f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
        },
        new()
        {
            CameraId = "sony_pp4_classic", Brand = "Sony",
            Name = "PP4 Classic Alpha 50mm GM",
            Description = "Crisp modern digital punch for clean portraits, outfits, and commercial editorial looks.",
            Exposure = 0.03f, Clarity = 0.24f, Vibrance = 0.10f,
            CurveContrast = 0.20f, CurveGamma = 0.03f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "sony_pp8_slog3", Brand = "Sony",
            Name = "FX3 S-Log3 Cinema Rec.709",
            Description = "Wide-latitude clean cinema grading with silky highlight roll-off and neutral shadow detail.",
            Highlights = -0.12f, Shadows = 0.10f, Clarity = 0.16f, Vibrance = 0.06f,
            CurveContrast = 0.22f, CurveGamma = 0.00f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.08f,
            TonemapMode = 1, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "sony_creative_fl", Brand = "Sony",
            Name = "Creative Look FL (Moody Film)",
            Description = "Moody emerald-teal film atmosphere with restrained highlights and deep matte contrast.",
            Temp = -0.03f, Highlights = -0.08f, Clarity = 0.22f, Saturation = -0.04f,
            CurveContrast = 0.24f, CurveGamma = -0.02f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.04f, 0.02f, 0.04f), BlueRgb = new(0.06f, -0.02f, -0.06f),
        },
        new()
        {
            CameraId = "sony_venice2_cinealta", Brand = "Sony",
            Name = "VENICE 2 CineAlta Anamorphic",
            Description = "Flagship Hollywood cinema look with rich filmic reds, subtle teal shadows, and optical halation.",
            Highlights = -0.10f, Shadows = 0.06f, Clarity = 0.18f, Vibrance = 0.08f,
            CurveContrast = 0.26f, CurveGamma = -0.01f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.06f, 0.03f, 0.08f), BlueRgb = new(0.08f, -0.02f, -0.10f),
            TonemapMode = 1, TonemapBlend = 0.40f,
        },
        new()
        {
            CameraId = "sony_neutral_commercial", Brand = "Sony",
            Name = "FX6 Commercial Clean Studio",
            Description = "Bright, crisp, and color-accurate commercial look ideal for studio portraits and clean gameplay.",
            Exposure = 0.05f, Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.04f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.03f,
        },

        // ====================================================================
        //  FUJIFILM (6)
        // ====================================================================
        new()
        {
            CameraId = "fujifilm_provia", Brand = "Fujifilm",
            Name = "Provia Everyday Natural",
            Description = "Clean, versatile Fujifilm standard look for everyday gameplay and natural daylight GPose.",
            Clarity = 0.18f, Vibrance = 0.08f,
            CurveContrast = 0.14f, CurveGamma = 0.02f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "fujifilm_velvia", Brand = "Fujifilm",
            Name = "Velvia Vivid Slide Landscape",
            Description = "Iconic landscape slide film with lush emerald foliage, deep cobalt skies, and punchy contrast.",
            Highlights = -0.08f, Clarity = 0.26f, Vibrance = 0.16f,
            CurveContrast = 0.24f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "fujifilm_classic_chrome", Brand = "Fujifilm",
            Name = "Classic Chrome Documentary",
            Description = "Editorial documentary favorite: muted cyan skies, earthy greens, cool shadows, and Color Chrome depth.",
            Temp = 0.02f, Highlights = -0.10f, Clarity = 0.20f, Saturation = -0.05f,
            CurveContrast = 0.20f, CurveGamma = 0.00f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.07f,
            RedRgb = new(-0.02f, 0.02f, 0.04f), BlueRgb = new(0.05f, -0.02f, -0.06f),
        },
        new()
        {
            CameraId = "fujifilm_classic_neg", Brand = "Fujifilm",
            Name = "Classic Negative Nostalgia",
            Description = "Beloved Superia analog film character: warm nostalgic skin, emerald shadows, and bold filmic contrast.",
            Temp = 0.04f, Highlights = -0.06f, Clarity = 0.20f,
            CurveContrast = 0.24f, CurveGamma = 0.01f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.04f, 0.04f, 0.06f), GreenRgb = new(0.03f, 0.00f, -0.02f), BlueRgb = new(0.05f, -0.03f, -0.08f),
        },
        new()
        {
            CameraId = "fujifilm_eterna", Brand = "Fujifilm",
            Name = "Eterna Soft Cinema",
            Description = "Gentle low-contrast Japanese cinema film with lifted matte shadows and silky highlights.",
            Highlights = -0.16f, Shadows = 0.14f, Clarity = 0.08f, Saturation = -0.08f,
            CurveContrast = 0.08f, CurveGamma = 0.03f, CurveBlackFade = 0.14f, CurveWhiteRoll = -0.12f,
            TonemapMode = 4, TonemapBlend = 0.30f,
        },
        new()
        {
            CameraId = "fujifilm_acros", Brand = "Fujifilm",
            Name = "Acros Fine Art B&W",
            Description = "Silky Fujifilm Acros monochrome with luminous skin midtones, fine micro-contrast, and smooth roll-off.",
            Shadows = 0.06f, Clarity = 0.28f,
            CurveContrast = 0.28f, CurveGamma = 0.02f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
        },

        // ====================================================================
        //  CANON (3)
        // ====================================================================
        new()
        {
            CameraId = "canon_eos_portrait", Brand = "Canon",
            Name = "EOS R5 Warm Portrait",
            Description = "Signature Canon warm healthy peach skin tones, airy highlights, and flattering soft contrast.",
            Temp = 0.03f, Exposure = 0.05f, Highlights = -0.06f, Shadows = 0.08f, Clarity = 0.14f, Vibrance = 0.08f,
            CurveContrast = 0.12f, CurveGamma = 0.04f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
        },
        new()
        {
            CameraId = "canon_eos_standard", Brand = "Canon",
            Name = "EOS R5 Natural Vivid",
            Description = "Bright, welcoming everyday Canon color science with crisp clarity and vibrant natural tones.",
            Temp = 0.02f, Exposure = 0.03f, Clarity = 0.20f, Vibrance = 0.12f,
            CurveContrast = 0.16f, CurveGamma = 0.02f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "canon_clog3_cinema", Brand = "Canon",
            Name = "Cinema EOS C-Log3 Commercial",
            Description = "Warm modern cinema look with Canon skin science and wide-latitude AgX highlight protection.",
            Temp = 0.02f, Highlights = -0.12f, Shadows = 0.10f, Clarity = 0.16f, Vibrance = 0.06f,
            CurveContrast = 0.20f, CurveGamma = 0.01f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.07f,
            TonemapMode = 1, TonemapBlend = 0.35f,
        },

        // ====================================================================
        //  NIKON (4)
        // ====================================================================
        new()
        {
            CameraId = "nikon_expeed_neutral", Brand = "Nikon",
            Name = "Z9 EXPEED True Neutral",
            Description = "Pure, honest optical accuracy with crisp foliage greens, true blues, and zero artificial color cast.",
            Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.01f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "nikon_rich_tone_portrait", Brand = "Nikon",
            Name = "Z8 Rich Tone Portrait",
            Description = "Luminous Nikon Z-series portrait look with smooth highlight detail and delicate skin warmth.",
            Temp = 0.02f, Exposure = 0.04f, Highlights = -0.08f, Shadows = 0.08f, Clarity = 0.16f, Vibrance = 0.08f,
            CurveContrast = 0.12f, CurveGamma = 0.04f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
        },
        new()
        {
            CameraId = "nikon_vivid_landscape", Brand = "Nikon",
            Name = "Z9 Vivid S-Line Landscape",
            Description = "Razor-sharp outdoor clarity, rich sky & foliage separation, and punchy modern landscape contrast.",
            Highlights = -0.08f, Clarity = 0.30f, Vibrance = 0.14f,
            CurveContrast = 0.22f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "nikon_deep_tone_mono", Brand = "Nikon",
            Name = "Deep Tone Monochrome B&W",
            Description = "Dramatic dark-midtone monochrome with deep velvet shadows and luminous sculpted highlights.",
            Shadows = -0.08f, Clarity = 0.34f,
            CurveContrast = 0.34f, CurveGamma = -0.04f, CurveBlackFade = -0.02f, CurveWhiteRoll = -0.03f,
            SoftLightOpacity = 0.14f,
        },

        // ====================================================================
        //  KODAK / FILM STOCKS (4)
        // ====================================================================
        new()
        {
            CameraId = "kodak_portra_400", Brand = "Kodak",
            Name = "Portra 400 Pastel Portrait",
            Description = "Airy warm daylight portrait negative with creamy skin, pastel greens, and soft lifted shadows.",
            Temp = 0.05f, Exposure = 0.06f, Highlights = -0.10f, Shadows = 0.12f, Clarity = 0.10f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.05f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.09f,
            RedRgb = new(0.00f, 0.02f, 0.04f), BlueRgb = new(0.02f, -0.02f, -0.05f),
        },
        new()
        {
            CameraId = "kodak_gold_200", Brand = "Kodak",
            Name = "Gold 200 Golden Sun",
            Description = "Warm nostalgic golden afternoon film with glowing amber highlights and charming analog saturation.",
            Temp = 0.11f, Exposure = 0.04f, Highlights = -0.08f, Clarity = 0.16f, Vibrance = 0.10f,
            CurveContrast = 0.18f, CurveGamma = 0.03f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.07f,
            RedRgb = new(0.00f, 0.04f, 0.07f), BlueRgb = new(0.02f, -0.04f, -0.10f),
        },
        new()
        {
            CameraId = "kodak_cinestill_800t", Brand = "Kodak",
            Name = "CineStill 800T Night & Neon",
            Description = "Nighttime tungsten cinema film: deep cyan-blue shadows, vibrant neons, and glowing red-orange halation!",
            Temp = -0.08f, Tint = 0.02f, Highlights = -0.06f, Clarity = 0.20f, Vibrance = 0.12f,
            CurveContrast = 0.26f, CurveGamma = -0.02f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
            RedRgb = new(-0.08f, 0.02f, 0.06f), BlueRgb = new(0.12f, 0.00f, -0.04f),
        },
        new()
        {
            CameraId = "kodak_vision3_2383", Brand = "Kodak",
            Name = "Vision3 2383 Cinema Print",
            Description = "Classic 35mm Hollywood theatrical print film with rich teal shadows, golden highlights, and AgX roll-off.",
            Temp = 0.02f, Highlights = -0.10f, Shadows = 0.04f, Clarity = 0.22f, Vibrance = 0.08f,
            CurveContrast = 0.28f, CurveGamma = -0.01f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.10f, 0.04f, 0.12f), GreenRgb = new(0.02f, 0.00f, -0.03f), BlueRgb = new(0.14f, -0.04f, -0.14f),
            TonemapMode = 1, TonemapBlend = 0.35f,
        },
    ];
}
