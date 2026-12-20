using System.Numerics;

namespace LumiaStudio;

public sealed class GodRaysSettings
{
    // Source & Direction Controls
    // 0 = Directional Angle (Parallel Shafts), 1 = Screen Source (2D Pad & Drag),
    // 2 = 3D World Gizmo, 3 = Link Studio Light
    public int SourceMode { get; set; } = 0;
    public float RayAngleDeg { get; set; } = 315.0f; // 0 = Top, 45 = Top-Right, 315 = Top-Left
    public bool ShowViewportHandle { get; set; } = true;
    public int LinkedLightIndex { get; set; } = 0;
    public Vector3 WorldPos { get; set; } = Vector3.Zero;
    public bool HasWorldPos { get; set; } = false;
    public bool AutoFadeOffScreen { get; set; } = true;

    // Light Source
    public float LightPosX { get; set; } = 0.50f;
    public float LightPosY { get; set; } = 0.15f;
    public bool  ShowLightPos { get; set; } = false;
    public float SourceRadius { get; set; } = 0.85f;
    public float Falloff { get; set; } = 0.60f;

    // Ray Properties
    public int   Samples { get; set; } = 48;
    public bool  UseJitter { get; set; } = true;
    public float Density { get; set; } = 0.90f;
    public float Decay { get; set; } = 0.965f;
    public float Weight { get; set; } = 0.25f;

    // Brightness & Color
    public float   Intensity { get; set; } = 1.20f;
    public Vector3 RayTint { get; set; } = new(1.00f, 0.92f, 0.75f);
    public float   CoreGradient { get; set; } = 0.25f;
    public float   Threshold { get; set; } = 0.70f;
    public float   Softness { get; set; } = 0.20f;
    public bool    ScreenBlend { get; set; } = true;
    public bool    LinearWorkflow { get; set; } = true;

    // Depth & Occlusion
    public bool  UseDepth { get; set; } = false;
    public float SkyDepth { get; set; } = 0.98f;
    public float DepthSoftness { get; set; } = 0.015f;
    public float ForegroundOcclusion { get; set; } = 0.35f;
    public float OcclusionRange { get; set; } = 0.25f;
    public float BilateralSharpness { get; set; } = 40.0f;

    // Depth-Aware Atmospheric Mist / Haze (v1.1.0)
    public float   MistDensity { get; set; } = 0.0f;      // 0.0 .. 1.0 (0 = zero-cost OFF)
    public float   MistStartMeters { get; set; } = 4.0f;  // 0.0 .. 60.0 m (keeps character crisp)
    public float   MistRangeMeters { get; set; } = 28.0f; // 1.0 .. 160.0 m (Beer-Lambert depth falloff)
    public float   MistHeightFade { get; set; } = 0.35f;  // 0.0 .. 1.0 (stronger near ground, softer in sky)
    public float   MistSkyProtect { get; set; } = 0.45f;  // 0.0 .. 1.0 (protects distant skybox)
    public float   MistSunScatter { get; set; } = 0.35f;  // 0.0 .. 1.0 (warms mist toward RayTint near sun)
    public Vector3 MistTint { get; set; } = new(0.76f, 0.84f, 0.94f);

    public GodRaysSettings Clone() => new()
    {
        SourceMode = SourceMode,
        RayAngleDeg = RayAngleDeg,
        ShowViewportHandle = ShowViewportHandle,
        LinkedLightIndex = LinkedLightIndex,
        WorldPos = WorldPos,
        HasWorldPos = HasWorldPos,
        AutoFadeOffScreen = AutoFadeOffScreen,
        LightPosX = LightPosX,
        LightPosY = LightPosY,
        ShowLightPos = ShowLightPos,
        SourceRadius = SourceRadius,
        Falloff = Falloff,
        Samples = Samples,
        UseJitter = UseJitter,
        Density = Density,
        Decay = Decay,
        Weight = Weight,
        Intensity = Intensity,
        RayTint = RayTint,
        CoreGradient = CoreGradient,
        Threshold = Threshold,
        Softness = Softness,
        ScreenBlend = ScreenBlend,
        LinearWorkflow = LinearWorkflow,
        UseDepth = UseDepth,
        SkyDepth = SkyDepth,
        DepthSoftness = DepthSoftness,
        ForegroundOcclusion = ForegroundOcclusion,
        OcclusionRange = OcclusionRange,
        BilateralSharpness = BilateralSharpness,
        MistDensity = MistDensity,
        MistStartMeters = MistStartMeters,
        MistRangeMeters = MistRangeMeters,
        MistHeightFade = MistHeightFade,
        MistSkyProtect = MistSkyProtect,
        MistSunScatter = MistSunScatter,
        MistTint = MistTint,
    };

    private static float ClampFinite(float v, float lo, float hi, float fb)
        => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fb;

    public void Sanitize()
    {
        SourceMode = Math.Clamp(SourceMode, 0, 3);
        RayAngleDeg = float.IsFinite(RayAngleDeg) ? ((RayAngleDeg % 360f) + 360f) % 360f : 315.0f;
        LinkedLightIndex = Math.Clamp(LinkedLightIndex, 0, 19);
        if (!float.IsFinite(WorldPos.X) || !float.IsFinite(WorldPos.Y) || !float.IsFinite(WorldPos.Z))
        {
            WorldPos = Vector3.Zero;
            HasWorldPos = false;
        }
        LightPosX = ClampFinite(LightPosX, -1.5f, 1.5f, 0.50f);
        LightPosY = ClampFinite(LightPosY, -1.5f, 1.5f, 0.15f);
        SourceRadius = ClampFinite(SourceRadius, 0.05f, 2.0f, 0.85f);
        Falloff = ClampFinite(Falloff, 0.0f, 3.0f, 0.60f);

        Samples = Math.Clamp(Samples, 16, 128);
        Density = ClampFinite(Density, 0.1f, 1.5f, 0.90f);
        Decay = ClampFinite(Decay, 0.85f, 1.0f, 0.965f);
        Weight = ClampFinite(Weight, 0.0f, 1.0f, 0.25f);

        Intensity = ClampFinite(Intensity, 0.0f, 5.0f, 1.20f);
        RayTint = new Vector3(
            ClampFinite(RayTint.X, 0f, 1f, 1.00f),
            ClampFinite(RayTint.Y, 0f, 1f, 0.92f),
            ClampFinite(RayTint.Z, 0f, 1f, 0.75f));
        CoreGradient = ClampFinite(CoreGradient, 0.0f, 1.0f, 0.25f);
        Threshold = ClampFinite(Threshold, 0.0f, 1.0f, 0.70f);
        Softness = ClampFinite(Softness, 0.01f, 0.5f, 0.20f);

        SkyDepth = ClampFinite(SkyDepth, 0.5f, 1.0f, 0.98f);
        DepthSoftness = ClampFinite(DepthSoftness, 0.001f, 0.1f, 0.015f);
        ForegroundOcclusion = ClampFinite(ForegroundOcclusion, 0.0f, 1.0f, 0.35f);
        OcclusionRange = ClampFinite(OcclusionRange, 0.01f, 1.0f, 0.25f);
        BilateralSharpness = ClampFinite(BilateralSharpness, 0.0f, 100.0f, 40.0f);

        MistDensity = ClampFinite(MistDensity, 0.0f, 1.0f, 0.0f);
        MistStartMeters = ClampFinite(MistStartMeters, 0.0f, 60.0f, 4.0f);
        MistRangeMeters = ClampFinite(MistRangeMeters, 1.0f, 160.0f, 28.0f);
        MistHeightFade = ClampFinite(MistHeightFade, 0.0f, 1.0f, 0.35f);
        MistSkyProtect = ClampFinite(MistSkyProtect, 0.0f, 1.0f, 0.45f);
        MistSunScatter = ClampFinite(MistSunScatter, 0.0f, 1.0f, 0.35f);
        MistTint = new Vector3(
            ClampFinite(MistTint.X, 0f, 1f, 0.76f),
            ClampFinite(MistTint.Y, 0f, 1f, 0.84f),
            ClampFinite(MistTint.Z, 0f, 1f, 0.94f));
    }
}

public sealed class GodRaysState
{
    public bool Enabled { get; set; } = false;
    public bool GposeOnly { get; set; } = true;
    public int DebugView { get; set; } = 0; // 0 = Normal Output, 1 = Bright Pass Mask, 2 = Rays Only
    public GodRaysSettings Settings { get; set; } = new();

    // Live runtime tracking telemetry (populated each frame in Plugin.cs)
    public Vector2 EffectiveUV { get; set; } = new(0.50f, 0.15f);
    public float EffectiveFade { get; set; } = 1.0f;
    public string TrackingLabel { get; set; } = "Manual 2D";

    public void ResetDefaults()
    {
        Settings = new GodRaysSettings();
        DebugView = 0;
    }

    public void ApplyMoodPreset(int index)
    {
        var s = Settings;
        switch (index)
        {
            case 0: // Golden Sunbeam
                s.RayTint = new Vector3(1.00f, 0.86f, 0.60f);
                s.Intensity = 1.35f;
                s.Density = 0.95f;
                s.Decay = 0.970f;
                s.Weight = 0.25f;
                s.SourceRadius = 0.90f;
                s.Falloff = 0.55f;
                s.CoreGradient = 0.30f;
                s.Threshold = 0.65f;
                s.Softness = 0.22f;
                s.ForegroundOcclusion = 0.35f;
                break;

            case 1: // Cathedral Window
                s.RayTint = new Vector3(0.95f, 0.94f, 0.88f);
                s.Intensity = 1.55f;
                s.Density = 1.10f;
                s.Decay = 0.975f;
                s.Weight = 0.26f;
                s.SourceRadius = 1.10f;
                s.Falloff = 0.50f;
                s.CoreGradient = 0.35f;
                s.Threshold = 0.68f;
                s.Softness = 0.20f;
                s.ForegroundOcclusion = 0.45f;
                break;

            case 2: // Misty Backlight
                s.RayTint = new Vector3(0.82f, 0.92f, 1.00f);
                s.Intensity = 1.15f;
                s.Density = 0.80f;
                s.Decay = 0.968f;
                s.Weight = 0.28f;
                s.SourceRadius = 1.05f;
                s.Falloff = 0.45f;
                s.CoreGradient = 0.25f;
                s.Threshold = 0.55f;
                s.Softness = 0.30f;
                s.ForegroundOcclusion = 0.30f;
                break;

            case 3: // Cyber Neon Haze
                s.RayTint = new Vector3(0.96f, 0.48f, 1.00f);
                s.Intensity = 1.40f;
                s.Density = 0.85f;
                s.Decay = 0.960f;
                s.Weight = 0.27f;
                s.SourceRadius = 0.95f;
                s.Falloff = 0.55f;
                s.CoreGradient = 0.20f;
                s.Threshold = 0.52f;
                s.Softness = 0.24f;
                s.ForegroundOcclusion = 0.20f;
                break;
        }
        s.Sanitize();
    }

    // ========================================================================
    //  PORTRAIT / VERTICAL PREVIEWER COORDINATE TRANSFORMS (PURE MATH)
    //  Matches Lumia_VerticalPreview.fx:
    //    rotMode == 1 (+90° CW):  srcUV = (rv, 1 - ru)  <->  portrait = (1 - srcUV.y, srcUV.x)
    //    rotMode == 2 (-90° CCW): srcUV = (1 - rv, ru)  <->  portrait = (srcUV.y, 1 - srcUV.x)
    // ========================================================================
    public static Vector2 PortraitUvToBufferUv(Vector2 portraitUv, int rotMode) => rotMode switch
    {
        1 => new Vector2(portraitUv.Y, 1.0f - portraitUv.X),
        2 => new Vector2(1.0f - portraitUv.Y, portraitUv.X),
        _ => portraitUv,
    };

    public static Vector2 BufferUvToPortraitUv(Vector2 bufferUv, int rotMode) => rotMode switch
    {
        1 => new Vector2(1.0f - bufferUv.Y, bufferUv.X),
        2 => new Vector2(bufferUv.Y, 1.0f - bufferUv.X),
        _ => bufferUv,
    };

    public static float PortraitAngleToBufferAngle(float portraitDeg, int rotMode)
    {
        float raw = rotMode switch
        {
            1 => portraitDeg - 90f,
            2 => portraitDeg + 90f,
            _ => portraitDeg,
        };
        return ((raw % 360f) + 360f) % 360f;
    }

    public static float BufferAngleToPortraitAngle(float bufferDeg, int rotMode)
    {
        float p = rotMode switch
        {
            1 => bufferDeg + 90f,
            2 => bufferDeg - 90f,
            _ => bufferDeg,
        };
        return ((p % 360f) + 360f) % 360f;
    }

    public readonly record struct VerticalPreviewRectMapping(
        float FrameX0,
        float FrameY0,
        float FrameW,
        float FrameH,
        float USpan,
        float VSpan)
    {
        public Vector2 PortraitUvToScreenPos(Vector2 portraitUv, Vector2 vpPos, Vector2 vpSize)
        {
            float lu = 0.5f + (portraitUv.X - 0.5f) / MathF.Max(USpan, 1e-4f);
            float lv = 0.5f + (portraitUv.Y - 0.5f) / MathF.Max(VSpan, 1e-4f);
            return vpPos + new Vector2((FrameX0 + lu * FrameW) * vpSize.X, (FrameY0 + lv * FrameH) * vpSize.Y);
        }

        public Vector2 ScreenPosToPortraitUv(Vector2 screenPos, Vector2 vpPos, Vector2 vpSize)
        {
            float sx = (screenPos.X - vpPos.X) / MathF.Max(vpSize.X, 1f);
            float sy = (screenPos.Y - vpPos.Y) / MathF.Max(vpSize.Y, 1f);
            float lu = (sx - FrameX0) / MathF.Max(FrameW, 1e-5f);
            float lv = (sy - FrameY0) / MathF.Max(FrameH, 1e-5f);
            return new Vector2(0.5f + (lu - 0.5f) * USpan, 0.5f + (lv - 0.5f) * VSpan);
        }
    }

    public static VerticalPreviewRectMapping ComputeVerticalPreviewMapping(
        float vpWidth,
        float vpHeight,
        int rotMode,
        float reqAspect,
        float previewScale,
        float offsetX)
    {
        float screenAspect    = MathF.Max(vpWidth, 1f) / MathF.Max(vpHeight, 1f);
        float rotNativeAspect = MathF.Max(vpHeight, 1f) / MathF.Max(vpWidth, 1f);
        float frameAspect     = reqAspect > 0.05f ? Math.Clamp(reqAspect, 0.25f, 3.0f) : rotNativeAspect;
        float effScale        = rotMode == 0 ? 1.0f : Math.Clamp(previewScale, 0.45f, 1.0f);

        float frameW, frameH;
        if (frameAspect < screenAspect)
        {
            frameH = effScale;
            frameW = MathF.Min(effScale, (frameH * frameAspect) / MathF.Max(screenAspect, 1e-4f));
        }
        else
        {
            frameW = effScale;
            frameH = MathF.Min(effScale, (frameW * screenAspect) / MathF.Max(frameAspect, 1e-4f));
        }

        float freeX = MathF.Max(0f, 1.0f - frameW);
        float freeY = MathF.Max(0f, 1.0f - frameH);
        float fx0   = freeX * (0.5f + 0.5f * Math.Clamp(offsetX, -1f, 1f));
        float fy0   = freeY * 0.5f;

        float uSpan = 1.0f;
        float vSpan = 1.0f;
        if (rotMode != 0)
        {
            if (frameAspect > rotNativeAspect + 1e-4f)
                vSpan = rotNativeAspect / frameAspect;
            else if (frameAspect < rotNativeAspect - 1e-4f)
                uSpan = frameAspect / rotNativeAspect;
        }

        return new VerticalPreviewRectMapping(fx0, fy0, frameW, frameH, uSpan, vSpan);
    }
}
