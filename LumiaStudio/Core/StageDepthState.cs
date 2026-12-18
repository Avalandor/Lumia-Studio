using System.Numerics;

namespace LumiaStudio;

/// <summary>
/// Runtime state & backdrop library manager for Lumia Stage Depth (Channel 7).
/// Auto-seeds the 10 curated PNG studio backdrops from BundledBackdrops\ into StageBackdrops\
/// on first run and supports instant 1-click GPU texture hot-swapping.
/// </summary>
public sealed class StageDepthState
{
    public bool Enabled { get; set; } = false;
    public bool GposeOnly { get; set; } = true;

    // 0 = Custom Image (PNG/JPG/BMP), 1 = Solid Studio Cyclorama
    public int BackdropMode { get; set; } = 0;

    // Depth Masking
    public float DepthPlane { get; set; } = 0.045f;   // Linearized ReShade depth [0..1]
    public float DepthFeather { get; set; } = 0.004f; // Smooth edge transition [0.0002..0.15]
    public bool InvertMask { get; set; } = false;     // false = Behind Character, true = Foreground Overlay
    public bool DebugMask { get; set; } = false;      // B&W depth cutout preview

    // Transform & Framing
    public int FitMode { get; set; } = 0;             // 0 = Cover, 1 = Contain, 2 = Stretch
    public float Scale { get; set; } = 1.0f;          // 0.20 .. 3.00
    public float OffsetX { get; set; } = 0.0f;        // -1.0 .. +1.0
    public float OffsetY { get; set; } = 0.0f;        // -1.0 .. +1.0
    public float RotationDeg { get; set; } = 0.0f;    // -180 .. +180
    public bool FollowVerticalRoll { get; set; } = true; // Auto-rotates backdrop ±90° in Vertical GPose

    // Compositing & Studio Cyclorama Color
    public float Opacity { get; set; } = 1.0f;
    public float Exposure { get; set; } = 0.0f;         // -2.0 .. +2.0 EV
    public float BlurRadius { get; set; } = 0.0f;       // 0.0 .. 10.0 px (Vogel-disc optical bokeh)
    public float BokehHighlight { get; set; } = 0.35f;  // 0.0 .. 1.0 (specular bokeh orb pop)
    public float LightWrapStrength { get; set; } = 0.0f;// 0.0 .. 1.0 (backdrop spill around foreground silhouette)
    public float LightWrapRadius { get; set; } = 0.35f; // 0.0 .. 1.0 (2 .. 28 px @ 1080p)
    public bool ShowLightWrapPreview { get; set; } = false; // Debug amber rim overlay
    public float Vignette { get; set; } = 0.18f;        // 0.0 .. 1.0
    public int BlendMode { get; set; } = 0;           // 0=Normal, 1=Screen, 2=Multiply, 3=SoftLight, 4=Add
    public Vector3 SolidColor { get; set; } = new(0.14f, 0.15f, 0.18f);
    public float SolidGradient { get; set; } = 0.35f;

    // Selected Image & Hot-Swap Sequence
    public string SelectedImagePath { get; private set; } = string.Empty;
    public uint ImageSequence { get; private set; } = 1;

    public string BackdropDirectory { get; }
    public List<string> AvailableImages { get; } = [];

    public StageDepthState(string pluginDir, string configRoot)
    {
        BackdropDirectory = Path.Combine(configRoot, "StageBackdrops");
        try
        {
            Directory.CreateDirectory(BackdropDirectory);
            SeedBundledBackdrops(Path.Combine(pluginDir, "BundledBackdrops"));
            RefreshBackdropList();
            if (AvailableImages.Count > 0)
                SelectImage(AvailableImages[0]);
        }
        catch { }
    }

    private void SeedBundledBackdrops(string bundledDir)
    {
        if (string.IsNullOrWhiteSpace(bundledDir) || !Directory.Exists(bundledDir))
            return;

        foreach (string src in Directory.EnumerateFiles(bundledDir, "*.png"))
        {
            try
            {
                string dst = Path.Combine(BackdropDirectory, Path.GetFileName(src));
                if (!File.Exists(dst))
                    File.Copy(src, dst, overwrite: false);
            }
            catch { }
        }
    }

    public void RefreshBackdropList()
    {
        AvailableImages.Clear();
        if (!Directory.Exists(BackdropDirectory))
            return;

        try
        {
            var files = Directory.EnumerateFiles(BackdropDirectory)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f);
                    return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

            AvailableImages.AddRange(files);
        }
        catch { }
    }

    public void SelectImage(string fullPath)
    {
        string trimmed = fullPath?.Trim() ?? string.Empty;
        if (string.Equals(SelectedImagePath, trimmed, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(trimmed))
            return;

        SelectedImagePath = trimmed;
        ImageSequence++;
        if (ImageSequence == 0) ImageSequence = 1;
    }

    public void SnapDepthBehindSubject(SharedCameraTracker cam, float farMeters = 120f)
    {
        if (!cam.HasCamera)
            return;

        // Convert live 3D subject distance to ReShade linearized depth [0..1] + safety margin behind torso/hair
        float distMeters = cam.HasTargetTrack
            ? cam.TrackedDistanceMeters
            : Vector3.Distance(cam.CamPos, cam.CamLookAt);

        float behindMeters = Math.Clamp(distMeters + 0.55f, 0.35f, farMeters);
        // ReShade's default FFXIV FAR_PLANE is 1000.0; map meters -> linearized depth smoothly
        DepthPlane = Math.Clamp(behindMeters / 1000.0f, 0.0005f, 0.99f);
    }

    public void ResetDefaults()
    {
        BackdropMode = 0;
        DepthPlane = 0.045f;
        DepthFeather = 0.004f;
        InvertMask = false;
        DebugMask = false;
        FitMode = 0;
        Scale = 1.0f;
        OffsetX = 0.0f;
        OffsetY = 0.0f;
        RotationDeg = 0.0f;
        FollowVerticalRoll = true;
        Opacity = 1.0f;
        Exposure = 0.0f;
        BlurRadius = 0.0f;
        BokehHighlight = 0.35f;
        LightWrapStrength = 0.0f;
        LightWrapRadius = 0.35f;
        ShowLightWrapPreview = false;
        Vignette = 0.18f;
        BlendMode = 0;
        SolidColor = new Vector3(0.14f, 0.15f, 0.18f);
        SolidGradient = 0.35f;
    }
}
