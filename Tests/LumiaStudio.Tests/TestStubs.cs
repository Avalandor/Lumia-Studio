using System.Numerics;

namespace LumiaStudio;

/// <summary>
/// Minimal camera state stub used only by LumiaStudio.Tests so pure-logic state/IPC classes
/// compile and run without requiring FFXIV / Dalamud runtime assemblies.
/// </summary>
public sealed class SharedCameraTracker
{
    public bool HasCamera { get; set; }
    public bool HasTargetTrack { get; set; }
    public float TrackedDistanceMeters { get; set; } = 3.0f;
    public Vector3 CamPos { get; set; } = Vector3.Zero;
    public Vector3 CamLookAt { get; set; } = new(0f, 0f, 3f);
    public Vector3 CamRight { get; set; } = Vector3.UnitX;
    public Vector3 CamUp { get; set; } = Vector3.UnitY;
    public Vector3 CamForward { get; set; } = Vector3.UnitZ;
}

public static class EmbeddedBridgeLoader
{
    public static string FormatVersion(uint ver) =>
        ver == 0 ? "unknown" : $"v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}";
}
