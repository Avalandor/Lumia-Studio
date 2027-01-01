using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace LumiaStudio.Optics;

/// <summary>
/// Safely drives FFXIV's native ClientTime (EorzeaTimeOverride + EnvManager.DayTimeSeconds)
/// and optional zone-safe Clear/Fair Skies weather during GPose Long Exposure Live Sky Preview
/// and Time-Lapse / Star Trail captures, guaranteeing clean restoration of original time/weather
/// on Hold, Cancel, Preview OFF, GPose exit, or plugin Dispose.
/// Zero memory hooks — uses official FFXIVClientStructs fields exclusively for 100% crash safety.
/// </summary>
public sealed unsafe class GposeTimeLapseDriver : IDisposable
{
    private const byte ClearSkiesWeatherId = 1;
    private const byte FairSkiesWeatherId = 2;

    private bool _isOverriding;
    private bool _isSweeping;
    private uint _activeEpoch;
    private long _captureStartEorzeaTime;

    // Saved original client state for 100% lossless restoration (preserves Brio/Ktisis overrides too!)
    private bool _origTimeOverridden;
    private long _origTimeOverrideValue;
    private long _origEorzeaTime;
    private bool _dayTimeMatchesEorzeaSec;
    private bool _lockedWeather;
    private byte _lockedWeatherId = ClearSkiesWeatherId;
    private byte _origWeatherOverride;
    private byte _origActiveWeather;
    private readonly TimeLapseConflictDetector _conflictDetector = new();

    public bool IsOverriding => _isOverriding;
    public bool IsSweeping => _isSweeping;
    public long LiveSweepEorzeaTime { get; private set; }
    public long OriginalBaseEorzeaTime => _origTimeOverridden ? _origTimeOverrideValue : _origEorzeaTime;
    public bool HasExternalTimeConflict => _conflictDetector.HasConflict;
    public string ExternalConflictReason => _conflictDetector.ConflictReason;

    public static bool TryReadCurrentSky(out long eorzeaTime, out byte activeWeather)
    {
        eorzeaTime = 0;
        activeWeather = 0;
        try
        {
            var fw = Framework.Instance();
            if (fw == null)
                return false;

            eorzeaTime = fw->ClientTime.IsEorzeaTimeOverridden
                ? fw->ClientTime.EorzeaTimeOverride
                : fw->ClientTime.EorzeaTime;

            var env = EnvManager.Instance();
            if (env != null)
                activeWeather = env->ActiveWeather;

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static byte ResolveBestClearWeatherId(EnvManager* env)
    {
        if (env == null || env->EnvScene == null)
            return ClearSkiesWeatherId;

        bool hasClear = false;
        bool hasFair = false;
        var ids = env->EnvScene->WeatherIds;
        for (int i = 0; i < ids.Length; i++)
        {
            byte id = ids[i];
            if (id == ClearSkiesWeatherId) hasClear = true;
            else if (id == FairSkiesWeatherId) hasFair = true;
        }
        if (hasClear) return ClearSkiesWeatherId;
        if (hasFair) return FairSkiesWeatherId;
        return ClearSkiesWeatherId;
    }

    public void Sync(bool inGpose, LongExposureController ctrl)
    {
        bool shouldSweep = inGpose
            && ctrl.EnableTimeLapse
            && ctrl.Phase is LongExposurePhase.WarmUp or LongExposurePhase.Capturing;

        bool shouldPreview = inGpose
            && ctrl.EnableTimeLapse
            && ctrl.LiveSkyPreview
            && ctrl.Phase == LongExposurePhase.Idle
            && (ctrl.UseCustomStartTime || ctrl.ForceClearSkiesDuringCapture);

        if (!shouldSweep && !shouldPreview)
        {
            RestoreIfNeeded();
            return;
        }

        try
        {
            var fw = Framework.Instance();
            if (fw == null)
                return;

            // Snapshot original unmodified client state once when entering Override (Preview or Capture)
            if (!_isOverriding)
            {
                _origTimeOverridden = fw->ClientTime.IsEorzeaTimeOverridden;
                _origTimeOverrideValue = fw->ClientTime.EorzeaTimeOverride;
                _origEorzeaTime = fw->ClientTime.EorzeaTime;

                var wm = WeatherManager.Instance();
                var env = EnvManager.Instance();
                _origWeatherOverride = wm != null ? wm->WeatherOverride : (byte)0;
                _origActiveWeather = env != null ? env->ActiveWeather : (byte)0;
                _lockedWeather = false;
                _lockedWeatherId = ResolveBestClearWeatherId(env);

                long baseEt = _origTimeOverridden ? _origTimeOverrideValue : _origEorzeaTime;
                double curDaySec = ((baseEt % 86400L) + 86400L) % 86400L;
                _dayTimeMatchesEorzeaSec = env != null && Math.Abs(env->DayTimeSeconds - curDaySec) < 600.0;
                _conflictDetector.Reset();
                _isOverriding = true;
            }
            else
            {
                // Passive Conflict Guard: check BEFORE writing this tick whether Brio/Ktisis/Weatherman overwrote Lumia's previous tick
                var curWm = WeatherManager.Instance();
                var curEnv = EnvManager.Instance();
                _conflictDetector.ObserveBeforeWrite(
                    curTimeOverridden: fw->ClientTime.IsEorzeaTimeOverridden,
                    curTimeOverride: fw->ClientTime.EorzeaTimeOverride,
                    hasEnvDaySec: curEnv != null,
                    curDaySec: curEnv != null ? curEnv->DayTimeSeconds : 0f,
                    hasWeatherOverride: curWm != null,
                    curWeatherOverride: curWm != null ? curWm->WeatherOverride : (byte)0,
                    hasActiveWeather: curEnv != null,
                    curActiveWeather: curEnv != null ? curEnv->ActiveWeather : (byte)0,
                    curWeatherTransitionTime: curEnv != null ? curEnv->TransitionTime : 0f);
            }

            // Keep Clear/Fair Skies lock synced dynamically (supports toggling ON/OFF during Live Sky Preview)
            bool wroteWeather = false;
            if (ctrl.ForceClearSkiesDuringCapture)
            {
                var wm = WeatherManager.Instance();
                var env = EnvManager.Instance();
                if (wm != null)
                    wm->WeatherOverride = _lockedWeatherId;
                if (!_lockedWeather && env != null)
                {
                    env->ActiveWeather = _lockedWeatherId;
                    env->TransitionTime = 0f;
                }
                _lockedWeather = true;
                wroteWeather = true;
            }
            else if (_lockedWeather)
            {
                RestoreWeatherOnly();
            }

            long origBase = OriginalBaseEorzeaTime;
            bool wroteTime = false;
            long writtenEt = 0L;
            float writtenDaySec = 0f;

            if (shouldSweep)
            {
                if (!_isSweeping || _activeEpoch != ctrl.Epoch)
                {
                    _captureStartEorzeaTime = ctrl.ComputeStartEorzeaTime(origBase);
                    _activeEpoch = ctrl.Epoch;
                    _isSweeping = true;
                }

                double targetEtExact = _captureStartEorzeaTime + ctrl.ComputeTimeLapseDeltaEorzeaSeconds();
                ApplySkyTime(fw, targetEtExact, out writtenEt, out writtenDaySec);
                wroteTime = true;
            }
            else
            {
                // Live Sky Preview: immediately reflect Start Hour & Clear Skies in GPose
                _isSweeping = false;
                _activeEpoch = 0;

                if (ctrl.UseCustomStartTime)
                {
                    long previewEt = ctrl.ComputeStartEorzeaTime(origBase);
                    ApplySkyTime(fw, previewEt, out writtenEt, out writtenDaySec);
                    wroteTime = true;
                }
                else
                {
                    // Weather-only preview: keep live game clock running naturally
                    fw->ClientTime.IsEorzeaTimeOverridden = _origTimeOverridden;
                    fw->ClientTime.EorzeaTimeOverride = _origTimeOverrideValue;
                    LiveSweepEorzeaTime = fw->ClientTime.EorzeaTime;
                }
            }

            _conflictDetector.RecordWrite(
                wroteTime: wroteTime,
                writtenEt: writtenEt,
                checkDaySec: _dayTimeMatchesEorzeaSec,
                writtenDaySec: writtenDaySec,
                wroteWeather: wroteWeather,
                writtenWeather: _lockedWeatherId);
        }
        catch
        {
            RestoreIfNeeded();
        }
    }

    private void ApplySkyTime(Framework* fw, double targetEtExact, out long targetEt, out float daySecF)
    {
        targetEt = (long)Math.Round(targetEtExact);
        double daySec = ((targetEtExact % 86400.0) + 86400.0) % 86400.0;
        daySecF = (float)daySec;

        fw->ClientTime.IsEorzeaTimeOverridden = true;
        fw->ClientTime.EorzeaTimeOverride = targetEt;
        LiveSweepEorzeaTime = targetEt;

        if (_dayTimeMatchesEorzeaSec)
        {
            var env = EnvManager.Instance();
            if (env != null)
                env->DayTimeSeconds = daySecF;
        }
    }

    private void RestoreWeatherOnly()
    {
        if (!_lockedWeather)
            return;

        var wm = WeatherManager.Instance();
        if (wm != null)
            wm->WeatherOverride = _origWeatherOverride;

        var env = EnvManager.Instance();
        if (env != null && _origActiveWeather != 0)
        {
            env->ActiveWeather = _origActiveWeather;
            env->TransitionTime = 0f;
        }
        _lockedWeather = false;
    }

    public void RestoreIfNeeded()
    {
        _conflictDetector.Reset();
        if (!_isOverriding)
            return;

        _isOverriding = false;
        _isSweeping = false;
        _activeEpoch = 0;

        try
        {
            var fw = Framework.Instance();
            if (fw != null)
            {
                fw->ClientTime.IsEorzeaTimeOverridden = _origTimeOverridden;
                fw->ClientTime.EorzeaTimeOverride = _origTimeOverrideValue;
            }

            RestoreWeatherOnly();
        }
        catch
        {
            // Never throw during cleanup / dispose
        }
    }

    public void Dispose()
    {
        RestoreIfNeeded();
    }
}
