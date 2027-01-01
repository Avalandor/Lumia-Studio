using System.Numerics;

namespace LumiaStudio.Optics;

public enum LongExposurePhase
{
    Idle = 0,
    Capturing = 1,
    Hold = 2,
    WarmUp = 3, // Brief sky-settle ticks when jumping to Custom Start Time / Clear Skies
}

public enum LongExposureMode : uint
{
    SmoothMotion = 1u,  // Unbiased linear HDR running mean (Silky Water, Rain, Crowd Motion)
    LightPainting = 2u, // Live Composite HDR peak painting (Fireworks, Magic VFX, Moving 3D Neon Orb)
    TrailEcho = 3u,     // Cinema exponential decay (Rear-curtain dynamic motion trails)
}

/// <summary>
/// Pure-logic GPose Long Exposure &amp; Light Painting shutter controller (zero camera hooks).
/// Drives Lumia_OpticsDOF.fx's shared RGBA16F accumulation buffer with wall-clock shutter durations
/// (0.5s - 8.0s) or manual BULB start/stop, optional camera-movement auto-reset, and 0-copy Hold
/// upstream of Lumia_ColorStudio so photographers can grade/overlay live on top of the frozen result.
/// </summary>
public sealed class LongExposureController
{
    // 0f = Manual BULB mode (open shutter until user clicks Close Shutter & Freeze)
    public static readonly float[] ShutterPresetsSec = [0.5f, 1.0f, 2.0f, 4.0f, 8.0f, 0.0f];

    public static readonly string[] ShutterPresetLabels =
    [
        "0.5s (Quick Flow)",
        "1.0s (Soft Ripple)",
        "2.0s (Silky Water — Recommended)",
        "4.0s (Velvet Mist / Crowd)",
        "8.0s (Ultra Smooth / Night)",
        "BULB (Manual Start / Stop)",
    ];

    public static readonly int[] TimeLapseFramesPerHourPresets = [160, 300, 480];

    public static readonly string[] TimeLapseSmoothnessLabels =
    [
        "Standard 1080p (160 frames / h ET — Faster)",
        "Ultra Smooth 4K (300 frames / h ET — Recommended)",
        "Cinema 8K (480 frames / h ET — Zero-Gap Silk)",
    ];

    public LongExposurePhase Phase { get; private set; } = LongExposurePhase.Idle;
    public LongExposureMode Mode { get; set; } = LongExposureMode.SmoothMotion;
    public int SelectedShutterIndex { get; set; } = 2; // Default: 2.0s Silky Water
    public float LightPaintThreshold { get; set; } = 0.15f; // 0..1 (0 = pure max, 0.22 = clean star trails)
    public bool RejectMoonGlow { get; set; } = false;      // Morphological bright-neighbor Moon/Halo rejection in LightPainting
    public float TrailLength { get; set; } = 0.65f;         // 0..1 (0 = short crisp, 1 = long dreamy)
    public bool AutoResetOnCameraMove { get; set; } = true;
    public bool IncludeLiveDof { get; set; } = true;

    // GPose Time-Lapse / Star Trail Sync (drives native EorzeaTimeOverride during capture & auto-restores)
    public bool EnableTimeLapse { get; set; } = false;
    public float TimeLapseSweepHours { get; set; } = 1.5f;            // 0.5h..8.0h ET swept across capture
    public int SelectedTimeLapseSmoothnessIndex { get; set; } = 1;    // Default: Ultra Smooth 4K (300 fr/h)
    public float TimeLapseBulbSpeedMinutesPerSec { get; set; } = 30f; // 5..180 ET min/sec during BULB shutter
    public bool UseCustomStartTime { get; set; } = false;
    public float CustomStartHourEt { get; set; } = 23.5f;             // 0.0..23.75 ET (23:30 = clean midnight star sky)
    public bool ForceClearSkiesDuringCapture { get; set; } = false;
    public bool LiveSkyPreview { get; set; } = false;                 // Live-syncs Start Hour & Clear Skies in GPose before capture

    // Distinct 14-bit epoch offset so StackedDoF and LongExposure never collide when alternating
    public uint Epoch { get; private set; } = (uint)((Environment.TickCount64 + 7777L) & 0x3FFFu) | 1u;
    public double ElapsedSeconds { get; private set; }
    public double TargetSeconds { get; private set; }
    public int TargetFrames { get; private set; }
    public int CapturedFrames { get; private set; }
    public string StatusMessage { get; private set; } = string.Empty;

    public bool IsBulbMode => TargetSeconds <= 0.001;
    public bool IsSelectedBulb => SelectedShutterIndex == ShutterPresetsSec.Length - 1;
    public bool IsFrameLockedTimeLapse => EnableTimeLapse && !IsBulbMode && TargetFrames > 0;
    public bool IsActiveOrHolding => Phase != LongExposurePhase.Idle;

    public float Progress01
    {
        get
        {
            if (Phase == LongExposurePhase.Hold) return 1f;
            if (Phase != LongExposurePhase.Capturing || IsBulbMode) return 0f;
            if (IsFrameLockedTimeLapse)
                return Math.Clamp((float)CapturedFrames / TargetFrames, 0f, 1f);
            return TargetSeconds > 0.001 ? Math.Clamp((float)(ElapsedSeconds / TargetSeconds), 0f, 1f) : 0f;
        }
    }

    public int ComputeRequiredTimeLapseFrames()
    {
        int idx = Math.Clamp(SelectedTimeLapseSmoothnessIndex, 0, TimeLapseFramesPerHourPresets.Length - 1);
        double fph = TimeLapseFramesPerHourPresets[idx];
        double hours = Math.Clamp((double)TimeLapseSweepHours, 0.25, 12.0);
        return Math.Clamp((int)Math.Round(hours * fph), 30, 2000);
    }

    public float ActiveShaderParam => Mode switch
    {
        LongExposureMode.LightPainting => Math.Clamp(LightPaintThreshold, 0f, 1f),
        LongExposureMode.TrailEcho     => Math.Clamp(TrailLength, 0f, 1f),
        _                              => 0f,
    };

    public double ComputeTimeLapseDeltaEorzeaSeconds()
    {
        if (!EnableTimeLapse || Phase != LongExposurePhase.Capturing)
            return 0.0;

        if (IsBulbMode)
            return ElapsedSeconds * Math.Clamp((double)TimeLapseBulbSpeedMinutesPerSec, 5.0, 180.0) * 60.0;

        double spanSec = Math.Clamp((double)TimeLapseSweepHours, 0.25, 12.0) * 3600.0;
        return Progress01 * spanSec;
    }

    public long ComputeStartEorzeaTime(long currentEorzeaTime)
    {
        if (!UseCustomStartTime)
            return currentEorzeaTime;

        const long SecondsPerDay = 86400L;
        long dayMod = ((currentEorzeaTime % SecondsPerDay) + SecondsPerDay) % SecondsPerDay;
        long dayBase = currentEorzeaTime - dayMod;
        long secOfDay = (long)Math.Round(Math.Clamp((double)CustomStartHourEt, 0.0, 23.95) * 3600.0);
        return dayBase + secOfDay;
    }

    public static string FormatEorzeaTime(long eorzeaSeconds)
    {
        long secOfDay = ((eorzeaSeconds % 86400L) + 86400L) % 86400L;
        int hours = (int)(secOfDay / 3600L);
        int mins = (int)((secOfDay % 3600L) / 60L);
        return $"{hours:D2}:{mins:D2} ET";
    }

    public static bool DoesSweepCrossDaylight(long startEorzeaSec, double sweepHours)
    {
        long startSec = ((startEorzeaSec % 86400L) + 86400L) % 86400L;
        int steps = Math.Max(4, (int)Math.Ceiling(sweepHours * 4.0));
        for (int i = 0; i <= steps; i++)
        {
            double frac = (double)i / steps;
            long s = (startSec + (long)Math.Round(frac * sweepHours * 3600.0)) % 86400L;
            double hr = s / 3600.0;
            // FFXIV twilight/daylight brighten sky strongly between 05:15 ET and 18:45 ET
            if (hr >= 5.25 && hr <= 18.75)
                return true;
        }
        return false;
    }

    public void ApplySilkyWaterPreset()
    {
        Mode = LongExposureMode.SmoothMotion;
        SelectedShutterIndex = 2; // 2.0s
        RejectMoonGlow = false;
        EnableTimeLapse = false;
        LiveSkyPreview = false;
        ForceClearSkiesDuringCapture = false;
    }

    public void ApplyStarTrailPreset()
    {
        Mode = LongExposureMode.LightPainting;
        SelectedShutterIndex = 4; // Timed (Frame-Locked when Time-Lapse is ON)
        LightPaintThreshold = 0.22f;
        RejectMoonGlow = true;
        EnableTimeLapse = true;
        TimeLapseSweepHours = 1.5f;
        SelectedTimeLapseSmoothnessIndex = 1; // Ultra Smooth 4K (300 fr/h = 450 frames)
        UseCustomStartTime = true;
        CustomStartHourEt = 23.5f; // 23:30 -> 01:00 ET (deep midnight sky; Moon Rejection active)
        ForceClearSkiesDuringCapture = true;
        LiveSkyPreview = true;
    }

    public void ApplyCloudSweepPreset()
    {
        Mode = LongExposureMode.SmoothMotion;
        SelectedShutterIndex = 3; // Timed (Frame-Locked)
        RejectMoonGlow = false;
        EnableTimeLapse = true;
        TimeLapseSweepHours = 2.0f;
        SelectedTimeLapseSmoothnessIndex = 0; // Standard (160 fr/h = 320 frames)
        UseCustomStartTime = false;
        ForceClearSkiesDuringCapture = false;
        LiveSkyPreview = false;
    }

    private const int TimeLapseSkySettleTicks = 6;
    private int _warmUpTicksLeft;
    private bool _havePrevPose;
    private Vector3 _prevPos;
    private Vector3 _prevLook;
    private float _prevFov;
    private uint _lastSwpW;
    private uint _lastSwpH;

    public void StartCapture()
    {
        int idx = Math.Clamp(SelectedShutterIndex, 0, ShutterPresetsSec.Length - 1);
        TargetSeconds = ShutterPresetsSec[idx];
        TargetFrames = (EnableTimeLapse && !IsBulbMode) ? ComputeRequiredTimeLapseFrames() : 0;
        ElapsedSeconds = 0.0;
        CapturedFrames = 0;

        uint nextEpoch = (Epoch + 1u) & 0x3FFFu;
        Epoch = nextEpoch == 0u ? 1u : nextEpoch;

        if (EnableTimeLapse && (UseCustomStartTime || ForceClearSkiesDuringCapture))
        {
            _warmUpTicksLeft = TimeLapseSkySettleTicks;
            Phase = LongExposurePhase.WarmUp;
            StatusMessage = "Settling night sky / weather before opening shutter...";
        }
        else
        {
            _warmUpTicksLeft = 0;
            Phase = LongExposurePhase.Capturing;
            StatusMessage = BuildCapturingStatusMessage();
        }
    }

    public void CloseShutterAndHold()
    {
        if (Phase != LongExposurePhase.Capturing)
            return;

        if (CapturedFrames < 1)
        {
            StopAndClear("Cancelled (no frames accumulated yet).");
            return;
        }

        Phase = LongExposurePhase.Hold;
        StatusMessage = BuildHoldStatusMessage();
    }

    public void StopAndClear(string reason = "")
    {
        Phase = LongExposurePhase.Idle;
        _warmUpTicksLeft = 0;
        ElapsedSeconds = 0.0;
        TargetFrames = 0;
        CapturedFrames = 0;
        StatusMessage = reason;
    }

    /// <summary>
    /// Advances the Long Exposure state machine once per Framework tick.
    /// Returns stackMode for Lumia_OpticsDOF.fx: 0 = Off, 1 = Accumulate, 2 = Hold.
    /// </summary>
    public uint Update(
        bool inGpose,
        double deltaSeconds,
        bool hasCameraPose,
        Vector3 camPos,
        Vector3 camLook,
        float camFov,
        uint swpWidth = 0u,
        uint swpHeight = 0u)
    {
        bool resized = false;
        if (swpWidth > 0u && swpHeight > 0u)
        {
            if (_lastSwpW > 0u && _lastSwpH > 0u && (swpWidth != _lastSwpW || swpHeight != _lastSwpH))
                resized = true;
            _lastSwpW = swpWidth;
            _lastSwpH = swpHeight;
        }

        if (!inGpose)
        {
            if (Phase != LongExposurePhase.Idle)
                StopAndClear("Cleared (exited GPose).");
            _havePrevPose = false;
            return 0u;
        }

        bool cameraMoved = false;
        if (hasCameraPose)
        {
            if (_havePrevPose)
            {
                float dPos = Vector3.Distance(camPos, _prevPos);
                float dLook = Vector3.Distance(camLook, _prevLook);
                float dFov = MathF.Abs(camFov - _prevFov);
                cameraMoved = dPos > 1e-4f || dLook > 1e-4f || dFov > 1e-4f;
            }
            _prevPos = camPos;
            _prevLook = camLook;
            _prevFov = camFov;
            _havePrevPose = true;
        }
        else
        {
            _havePrevPose = false;
        }

        if (Phase == LongExposurePhase.Idle)
            return 0u;

        if (resized)
        {
            StopAndClear($"Cleared (resolution changed to {swpWidth}x{swpHeight}).");
            return 0u;
        }

        if (AutoResetOnCameraMove && cameraMoved)
        {
            StopAndClear(Phase is LongExposurePhase.Capturing or LongExposurePhase.WarmUp
                ? "Stopped: camera moved during shutter exposure."
                : string.Empty);
            return 0u;
        }

        if (Phase == LongExposurePhase.WarmUp)
        {
            if (--_warmUpTicksLeft <= 0)
            {
                Phase = LongExposurePhase.Capturing;
                ElapsedSeconds = 0.0;
                CapturedFrames = 0;
                StatusMessage = BuildCapturingStatusMessage();
            }
            // Do not accumulate until FFXIV finishes applying the start sky/weather
            return 0u;
        }

        if (Phase == LongExposurePhase.Capturing)
        {
            double dt = double.IsFinite(deltaSeconds) ? Math.Clamp(deltaSeconds, 0.0, 0.25) : 0.0;
            ElapsedSeconds += dt;
            CapturedFrames++;

            bool reachedEnd = IsFrameLockedTimeLapse
                ? CapturedFrames >= TargetFrames
                : (!IsBulbMode && ElapsedSeconds >= TargetSeconds && CapturedFrames >= 2);

            if (reachedEnd)
            {
                Phase = LongExposurePhase.Hold;
                StatusMessage = BuildHoldStatusMessage();
                return 2u;
            }

            StatusMessage = BuildCapturingStatusMessage();
            return 1u;
        }

        // Hold phase: 0-copy frozen output upstream of Lumia_ColorStudio
        return 2u;
    }

    private string BuildCapturingStatusMessage()
    {
        if (IsBulbMode)
            return $"BULB Shutter Open ({ElapsedSeconds:F1}s · {CapturedFrames} frames) — click Close Shutter to freeze!";
        if (IsFrameLockedTimeLapse)
            return $"Smooth Time-Lapse Sweep ({CapturedFrames} / {TargetFrames} frames · {ElapsedSeconds:F1}s) — click Freeze Early anytime!";
        return $"Exposing ({ElapsedSeconds:F1}s / {TargetSeconds:F1}s · {CapturedFrames} frames)...";
    }

    private string BuildHoldStatusMessage()
    {
        string modeName = Mode switch
        {
            LongExposureMode.LightPainting => "Light Painting",
            LongExposureMode.TrailEcho     => "Trail Echo",
            _                              => "Smooth Motion",
        };
        string clearHint = AutoResetOnCameraMove
            ? "Tweak Color/Bloom live & screenshot! Move camera or click Clear to resume."
            : "Tweak Color/Bloom live & screenshot! Click Clear to resume live view.";
        return $"Frozen [{modeName}] ({ElapsedSeconds:F1}s · {CapturedFrames} frames) — {clearHint}";
    }
}

/// <summary>
/// Pure-logic passive conflict detector for GPose Time-Lapse &amp; Star Trails (zero memory hooks / zero IPC dependencies).
/// Compares the time &amp; weather values read at the start of each frame against what Lumia wrote on the previous frame,
/// using midnight-safe circular delta math (modulo 86400s) and a 5-frame debounce to catch Brio/Ktisis/Weatherman fighting.
/// </summary>
public sealed class TimeLapseConflictDetector
{
    public const int DebounceFrames = 5;
    private const long MaxAllowedEtDriftSec = 60L;
    private const float MaxAllowedBackwardDaySec = -30f;
    private const float MaxAllowedForwardDaySec = 240f;

    private bool _wroteTimeLastTick;
    private bool _checkDaySecLastTick;
    private long _lastWrittenEt;
    private float _lastWrittenDaySec;

    private bool _wroteWeatherLastTick;
    private byte _lastWrittenWeather;

    private int _conflictStreakFrames;

    public bool HasConflict { get; private set; }
    public string ConflictReason { get; private set; } = string.Empty;
    public int ConflictStreakFrames => _conflictStreakFrames;

    public void ObserveBeforeWrite(
        bool curTimeOverridden,
        long curTimeOverride,
        bool hasEnvDaySec,
        float curDaySec,
        bool hasWeatherOverride,
        byte curWeatherOverride,
        bool hasActiveWeather,
        byte curActiveWeather,
        float curWeatherTransitionTime)
    {
        if (!_wroteTimeLastTick && !_wroteWeatherLastTick)
        {
            _conflictStreakFrames = 0;
            HasConflict = false;
            ConflictReason = string.Empty;
            return;
        }

        bool timeConflict = false;
        if (_wroteTimeLastTick)
        {
            if (!curTimeOverridden || Math.Abs(curTimeOverride - _lastWrittenEt) > MaxAllowedEtDriftSec)
            {
                timeConflict = true;
            }
            else if (_checkDaySecLastTick && hasEnvDaySec)
            {
                float delta = ComputeCircularDaySecondsDelta(curDaySec, _lastWrittenDaySec);
                if (delta < MaxAllowedBackwardDaySec || delta > MaxAllowedForwardDaySec)
                    timeConflict = true;
            }
        }

        bool weatherConflict = false;
        if (_wroteWeatherLastTick)
        {
            if (hasWeatherOverride && curWeatherOverride != _lastWrittenWeather)
                weatherConflict = true;
            else if (hasActiveWeather && curActiveWeather != _lastWrittenWeather && curWeatherTransitionTime <= 0.01f)
                weatherConflict = true;
        }

        if (timeConflict || weatherConflict)
        {
            _conflictStreakFrames++;
            if (_conflictStreakFrames >= DebounceFrames)
            {
                HasConflict = true;
                ConflictReason = (timeConflict, weatherConflict) switch
                {
                    (true, true)  => "Time & Weather",
                    (true, false) => "Time Override",
                    _             => "Weather Lock",
                };
            }
        }
        else
        {
            _conflictStreakFrames = 0;
            HasConflict = false;
            ConflictReason = string.Empty;
        }
    }

    public void RecordWrite(
        bool wroteTime,
        long writtenEt,
        bool checkDaySec,
        float writtenDaySec,
        bool wroteWeather,
        byte writtenWeather)
    {
        _wroteTimeLastTick = wroteTime;
        _checkDaySecLastTick = wroteTime && checkDaySec;
        _lastWrittenEt = writtenEt;
        _lastWrittenDaySec = writtenDaySec;

        _wroteWeatherLastTick = wroteWeather;
        _lastWrittenWeather = writtenWeather;
    }

    public void Reset()
    {
        _wroteTimeLastTick = false;
        _checkDaySecLastTick = false;
        _lastWrittenEt = 0L;
        _lastWrittenDaySec = 0f;
        _wroteWeatherLastTick = false;
        _lastWrittenWeather = 0;
        _conflictStreakFrames = 0;
        HasConflict = false;
        ConflictReason = string.Empty;
    }

    public static float ComputeCircularDaySecondsDelta(float currentDaySec, float previousDaySec)
    {
        float delta = currentDaySec - previousDaySec;
        if (delta > 43200f) delta -= 86400f;
        if (delta < -43200f) delta += 86400f;
        return delta;
    }
}
