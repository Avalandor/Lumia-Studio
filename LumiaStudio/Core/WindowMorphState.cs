using System.Numerics;

namespace LumiaStudio;

public enum WindowMorphDirection
{
    None = 0,
    MainToMini = 1,
    MiniToMain = 2,
}

public readonly record struct MorphWindowRect(Vector2 Pos, Vector2 Size, float Rounding);

/// <summary>
/// Frame-rate-independent pure-logic state machine for the Spatial Glass Morph transition
/// between the Main Window and the Floating Mini Bar (zero ImGui/Dalamud dependencies).
/// Preserves user-saved positions/sizes for both windows and supports smooth mid-flight reversal.
/// </summary>
public sealed class WindowMorphState
{
    public const double DefaultDurationSeconds = 0.240;

    private double _elapsedSec;
    private double _durationSec = DefaultDurationSeconds;

    public WindowMorphDirection Direction { get; private set; } = WindowMorphDirection.None;
    public MorphWindowRect Source { get; private set; }
    public MorphWindowRect Destination { get; private set; }
    public bool DestinationRectPending { get; private set; }

    public bool IsActive => Direction != WindowMorphDirection.None;
    public float Progress01 => !IsActive ? 1f : Math.Clamp((float)(_elapsedSec / Math.Max(_durationSec, 0.001)), 0f, 1f);

    public void Start(
        WindowMorphDirection direction,
        MorphWindowRect source,
        MorphWindowRect destination,
        bool destinationRectPending = false,
        double durationSeconds = DefaultDurationSeconds)
    {
        if (direction == WindowMorphDirection.None)
        {
            Cancel();
            return;
        }

        // Mid-flight reversal: begin smoothly from the live interpolated shell rect instead of snapping
        if (IsActive)
            source = GetCurrentShellRect();

        Direction = direction;
        Source = source;
        Destination = destination;
        DestinationRectPending = destinationRectPending;
        _durationSec = Math.Clamp(durationSeconds, 0.05, 1.0);
        _elapsedSec = 0.0;
    }

    public void RefineDestination(MorphWindowRect exactDestination)
    {
        if (!IsActive)
            return;

        Destination = exactDestination;
        DestinationRectPending = false;
    }

    /// <summary>
    /// Advances the morph timer by <paramref name="deltaSeconds"/>.
    /// Returns true while the transition is still active, or false once completed.
    /// </summary>
    public bool Advance(double deltaSeconds)
    {
        if (!IsActive)
            return false;

        double dt = double.IsFinite(deltaSeconds) ? Math.Clamp(deltaSeconds, 0.0, 0.10) : 0.0;
        _elapsedSec += dt;
        if (_elapsedSec >= _durationSec)
        {
            Cancel();
            return false;
        }
        return true;
    }

    public void Cancel()
    {
        Direction = WindowMorphDirection.None;
        DestinationRectPending = false;
        _elapsedSec = 0.0;
    }

    public MorphWindowRect GetCurrentShellRect()
    {
        float e = EaseInOutCubic(Progress01);
        return new MorphWindowRect(
            Vector2.Lerp(Source.Pos, Destination.Pos, e),
            Vector2.Lerp(Source.Size, Destination.Size, e),
            Source.Rounding + (Destination.Rounding - Source.Rounding) * e);
    }

    /// <summary>
    /// Outgoing window fades out quickly during 0..28% of the morph so there is zero text reflow.
    /// </summary>
    public float GetOutgoingAlpha()
    {
        if (!IsActive) return 0f;
        float t = Progress01;
        return t < 0.28f ? Math.Clamp(1f - (t / 0.28f), 0f, 1f) : 0f;
    }

    /// <summary>
    /// Incoming destination window melts in cleanly during 64..100% as the glass shell lands.
    /// </summary>
    public float GetIncomingAlpha()
    {
        if (!IsActive) return 1f;
        float t = Progress01;
        return t > 0.64f ? Math.Clamp((t - 0.64f) / 0.36f, 0f, 1f) : 0f;
    }

    /// <summary>
    /// Foreground Glass Morph Shell ramps in quickly (0..14%), stays crisp mid-flight, and dissolves (78..100%).
    /// </summary>
    public float GetShellAlpha()
    {
        if (!IsActive) return 0f;
        float t = Progress01;
        if (t < 0.14f) return Math.Clamp(t / 0.14f, 0f, 1f);
        if (t > 0.78f) return Math.Clamp((1f - t) / 0.22f, 0f, 1f);
        return 1f;
    }

    public static float EaseInOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t < 0.5f
            ? 4f * t * t * t
            : 1f - MathF.Pow(-2f * t + 2f, 3f) * 0.5f;
    }
}
