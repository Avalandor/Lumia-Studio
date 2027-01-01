using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LumiaStudio.Optics;
using LumiaStudio.UI;


namespace LumiaStudio;

public sealed partial class Plugin
{
    private float? _stackFrozenParticlesTime;
    private long _lastLongExpTimestamp;
    private bool _prevLongExpActive;
    private bool _prevPixelShiftActive;

    // ========================================================================
    //  PER-FRAME UNIFIED 5-CHANNEL ENGINE UPDATE
    // ========================================================================
    private void OnFrameworkUpdate(IFramework framework)
    {
        if (_disposed || _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        try
        {
            OnFrameworkUpdateCore();
        }
        catch (Exception ex)
        {
            long nowMs = Environment.TickCount64;
            if (nowMs - _lastUpdateErrorLogMs >= 5000)
            {
                _lastUpdateErrorLogMs = nowMs;
                _log.Error(ex, "Unhandled exception in OnFrameworkUpdate.");
            }
        }
    }

    private void OnFrameworkUpdateCore()
    {
        if (_lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        bool inGpose = _clientState.IsGPosing;

        // GPose Enter / Exit Automation
        if (inGpose && !_wasInGpose)
        {
            if (_config.AutoOpenInGpose)
                _windowOpen = true;

            if (!string.IsNullOrWhiteSpace(_config.AutoLoadGposePreset) &&
                SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{_config.AutoLoadGposePreset}.json", out string gposePath) &&
                File.Exists(gposePath))
            {
                LoadFullScenePreset(gposePath);
            }
        }
        else if (!inGpose && _wasInGpose)
        {
            if (_config.AutoCloseOnExitGpose)
                _windowOpen = false;
        }
        _wasInGpose = inGpose;

        // Poll status for all 6 bridge channels
        _lightStatus    = _lightIpc.PollStatus();
        _colorStatus    = _colorIpc.PollStatus();
        _opticsStatus   = _opticsIpc.PollStatus();
        _ssgiStatus     = _ssgiIpc.PollStatus();
        _godRaysStatus  = _godRaysIpc.PollStatus();
        _vertPrevStatus = _vertPrevIpc?.PollStatus() ?? ShaderConnectionStatus.BridgeNotInstalled;
        _stageDepthStatus = _stageDepthIpc?.PollStatus() ?? ShaderConnectionStatus.BridgeNotInstalled;
        _particlesStatus = _particlesIpc?.PollStatus() ?? ShaderConnectionStatus.BridgeNotInstalled;
        _engineV2Ipc?.PollStatus();
        _hdrExrIpc?.Poll();

        // Detect completion of a 1-Click ReShade/GShade reload triggered from the plugin
        if (_reshadeReloadPending)
        {
            long nowMs = Environment.TickCount64;
            if (_godRaysIpc.ReloadCompletedCount != _reshadeReloadBaseline)
            {
                _reshadeReloadPending = false;
                _reshadeReloadNotice = "ReShade effects reloaded!";
                _reshadeReloadNoticeUntilMs = nowMs + 4000;
                if (_shaderInstaller != null && !string.IsNullOrWhiteSpace(_shaderInstaller.DetectedTargetDir))
                    _shaderInstaller.RefreshStatuses(_shaderInstaller.DetectedTargetDir);
            }
            else if (nowMs > _reshadeReloadDeadlineMs)
            {
                _reshadeReloadPending = false;
            }
        }

        // Optional Auto-Enable ReShade Shader when toggling a module ON
        if (_config.AutoEnableShadersOnToggle)
        {
            if (_studioState.BridgeActive && !_prevLightOn && _lightStatus == ShaderConnectionStatus.ShaderDisabled)
                _lightEnableReqSeq++;
            if (_ssgiState.Enabled && !_prevSsgiOn && _ssgiStatus == ShaderConnectionStatus.ShaderDisabled)
                _ssgiEnableReqSeq++;
            if (_godRaysState.Enabled && !_prevGodRaysOn && _godRaysStatus == ShaderConnectionStatus.ShaderDisabled)
                _godRaysEnableReqSeq++;
            if (_colorState.GradingEnabled && !_prevColorOn && _colorStatus == ColorConnectionStatus.ShaderDisabled)
                _colorEnableReqSeq++;
            if (_colorState.DoFEnabled && !_prevDofOn && _opticsStatus == ColorConnectionStatus.ShaderDisabled)
                _opticsEnableReqSeq++;
        }
        _prevLightOn   = _studioState.BridgeActive;
        _prevSsgiOn    = _ssgiState.Enabled;
        _prevGodRaysOn = _godRaysState.Enabled;
        _prevColorOn   = _colorState.GradingEnabled;
        _prevDofOn     = _colorState.DoFEnabled;

        PersistModuleStatesIfChanged();

        bool bypassAll     = _holdCompareOriginal;
        bool lightActive   = !bypassAll && inGpose && _studioState.BridgeActive;
        bool colorActive   = !bypassAll && _colorState.GradingEnabled && (!_colorState.RestrictToGposeOnly || inGpose);
        bool dofActive     = !bypassAll && _colorState.DoFEnabled && (!_colorState.DoFGposeOnly || inGpose);
        bool ssgiActive    = !bypassAll && _ssgiState.Enabled && (!_ssgiState.GposeOnly || inGpose);
        bool godRaysActive  = !bypassAll && _godRaysState.Enabled && (!_godRaysState.GposeOnly || inGpose);
        bool vertPrevActive = _config.VerticalPreviewEnabled
                           && (!_config.VerticalPreviewGposeOnly || inGpose);

        // Single 1x/frame FFXIVClientStructs 3D camera + target tracker update
        var opt = _colorState.ActiveLook.Optics;
        bool colorNeedsCamTrack = colorActive && (
            (_colorState.ActiveLook.MaskMode > 0 && _colorState.ActiveLook.MaskAutoTrack) ||
            (_colorState.ActiveLook.StreakStrength > 0.005f && _colorState.ActiveLook.StreakFollowRoll));
        if (lightActive || dofActive || _longExposure.IsActiveOrHolding || (_stackedDof?.IsPixelShiftActiveOrHolding ?? false) || ssgiActive || godRaysActive || vertPrevActive || colorNeedsCamTrack || _windowOpen)
            _cam.Update(_targetManager, _objectTable, opt.TargetHeadOffsetY, opt.EyeAfOffsetY);

        // --- Channel 1: StudioLight (GPose 20-Light World-Space Lighting) ---
        PublishStudioLightChannel(lightActive);

        // --- Channel 2: ColorStudio (Camera ISP + Color Grading + Curves + Object Masking) ---
        float maskSubjMeters = _cam.HasTargetTrack ? _cam.TrackedDistanceMeters : _colorState.ActiveLook.MaskManualDepth;
        float effStreakAngle = _colorState.ActiveLook.StreakAngle;
        if (_colorState.ActiveLook.StreakFollowRoll)
        {
            if (_config.VerticalPreviewEnabled && _config.VerticalPreviewRotationMode == 1)
                effStreakAngle -= 90f;
            else if (_config.VerticalPreviewEnabled && _config.VerticalPreviewRotationMode == 2)
                effStreakAngle += 90f;
            else if (_cam.HasCamera && float.IsFinite(_cam.RollDeg))
                effStreakAngle -= _cam.RollDeg;
        }
        // Normalize into [-180, 180]
        effStreakAngle = ((effStreakAngle + 180f) % 360f + 360f) % 360f - 180f;
        _colorLutIpc?.SyncFromBase64Png(
            _colorState.ActiveLook.BaseLutPngBase64,
            colorActive,
            _colorState.ActiveLook.BaseLutStrength);
        _colorIpc.Publish(_colorState, colorActive, _colorEnableReqSeq, maskSubjMeters, effStreakAngle);

        // --- Channel 3: OpticsDOF (Physically-Based Bokeh + 3D Target Eye-AF) ---
        _lastEffectiveFocalMm = (opt.SyncFocalLengthToCamera && _cam.HasCamera)
            ? _cam.ComputeLiveFocalLengthMm(opt.SensorWidth)
            : opt.FocalLength;

        _lastEffectiveFocusUV = (opt.FocusMode == 0 && _cam.HasTargetTrack)
            ? _cam.TrackedScreenUV
            : new Vector2(opt.FocusPointX, opt.FocusPointY);

        if (_stackedDof != null && _config.AutoRestackOnUpscale != _stackedDof.AutoRestackOnUpscale)
        {
            _config.AutoRestackOnUpscale = _stackedDof.AutoRestackOnUpscale;
            SaveConfig();
        }

        uint swpW = _engineV2Ipc?.SwapchainWidth ?? 0u;
        uint swpH = _engineV2Ipc?.SwapchainHeight ?? 0u;

        // Wall-clock delta time for GPose Long Exposure shutter
        long nowTs = Stopwatch.GetTimestamp();
        double dtSec = _lastLongExpTimestamp > 0
            ? (double)(nowTs - _lastLongExpTimestamp) / Stopwatch.Frequency
            : 0.0;
        _lastLongExpTimestamp = nowTs;

        // Mutual exclusion: Optical Stack and Long Exposure share Lumia_OpticsDOF's RGBA16F stack buffer
        if (!_config.EnableExperimentalFeatures && _longExposure.IsActiveOrHolding)
        {
            _longExposure.StopAndClear(string.Empty);
            _timeLapseDriver.RestoreIfNeeded();
        }
        if (_longExposure.IsActiveOrHolding && _stackedDof != null && _stackedDof.Phase != OpticalStackPhase.Idle)
            _stackedDof.StopAndClear("Cleared (Long Exposure started).");

        uint longExpStackMode = _longExposure.Update(
            inGpose && !bypassAll,
            dtSec,
            _cam.HasCamera,
            _cam.CamPos,
            _cam.CamLookAt,
            _cam.FovDeg,
            swpW,
            swpH);

        _timeLapseDriver?.Sync(inGpose && !bypassAll, _longExposure);

        bool longExpRunningOrHeld = longExpStackMode != 0u;
        if (_config.AutoEnableShadersOnToggle && longExpRunningOrHeld && !_prevLongExpActive && _opticsStatus == ColorConnectionStatus.ShaderDisabled)
            _opticsEnableReqSeq++;
        _prevLongExpActive = longExpRunningOrHeld;

        uint stackMode;
        uint stackEpoch;
        uint stackBlendMode;
        float longExpParam = 0.15f;
        bool longExpIncludeDof = false;
        bool longExpRejectMoon = false;
        bool opticsPublishActive;

        if (longExpRunningOrHeld)
        {
            stackMode = longExpStackMode;
            stackEpoch = _longExposure.Epoch;
            stackBlendMode = (uint)_longExposure.Mode;
            longExpParam = _longExposure.ActiveShaderParam;
            longExpIncludeDof = dofActive && _longExposure.IncludeLiveDof;
            longExpRejectMoon = _longExposure.Mode == LongExposureMode.LightPainting && _longExposure.RejectMoonGlow;
            opticsPublishActive = !bypassAll;
        }
        else
        {
            stackMode = _stackedDof?.Update(inGpose && !bypassAll, dofActive, opt, _lastEffectiveFocalMm, _cam, swpW, swpH) ?? 0u;
            stackEpoch = _stackedDof?.Epoch ?? 0u;
            bool pixelShiftRunningOrHeld = stackMode != 0u && _stackedDof?.Mode == OpticalStackMode.PixelShiftSuperRes;
            if (_config.AutoEnableShadersOnToggle && pixelShiftRunningOrHeld && !_prevPixelShiftActive && _opticsStatus == ColorConnectionStatus.ShaderDisabled)
                _opticsEnableReqSeq++;
            _prevPixelShiftActive = pixelShiftRunningOrHeld;

            if (pixelShiftRunningOrHeld)
            {
                stackBlendMode = 1u; // Unbiased equal-weight linear HDR average (true hardware SGSSAA)
                longExpIncludeDof = dofActive && (_stackedDof?.PixelShiftIncludeLiveDof ?? false);
                opticsPublishActive = !bypassAll;
            }
            else
            {
                stackBlendMode = 0u;
                opticsPublishActive = dofActive;
            }
        }

        _opticsIpc.Publish(
            opt,
            opticsPublishActive,
            _lastEffectiveFocalMm,
            _lastEffectiveFocusUV,
            _colorState.DoFDebugMode,
            _opticsEnableReqSeq,
            stackMode,
            stackEpoch,
            stackBlendMode,
            longExpParam,
            longExpIncludeDof,
            longExpRejectMoon);

        // --- Channel 4: SSGI Studio (Live-FOV & Motion-Aware GI + AO) ---
        float liveFov = _cam.HasCamera ? _cam.FovDeg : _ssgiState.Settings.ManualFovDeg;
        float camMotion = _cam.HasCamera ? _cam.CameraMotionDelta : 1.0f;
        float ssgiDepthScale = _cam.NearPlane * _studioState.DepthScaleMultiplier;
        float effDarkroomDim = _studioState.DarkroomEnabled ? _studioState.SceneDimming : 0f;
        _ssgiIpc.Publish(
            _ssgiState,
            ssgiActive,
            inGpose,
            liveFov,
            camMotion,
            effDarkroomDim,
            lightActive && _studioState.DarkroomEnabled,
            _ssgiEnableReqSeq,
            ssgiDepthScale);

        // --- Channel 5: GodRays (3D Light/Anchor-Tracked Volumetric Shafts) ---
        PublishGodRaysChannel(godRaysActive);

        // --- Channel 6: Live 90° Rotated Vertical Previewer (enabled_in_screenshot = false) ---
        if (_vertPrevIpc != null)
        {
            int effRot = _verticalPreviewer.ResolveEffectiveRotationMode(_config, _cam);
            float targetAr = _verticalPreviewer.ComputeShaderTargetAspect(_config, effRot);
            _vertPrevIpc.Publish(
                vertPrevActive,
                targetAr,
                _config.VerticalPreviewOffsetX,
                _config.VerticalPreviewMaskOpacity,
                _config.VerticalPreviewBorderOpacity,
                _config.VerticalPreviewGuideOpacity,
                _config.VerticalPreviewScale,
                effRot,
                _config.VerticalPreviewGuideMode,
                _config.VerticalPreviewGuideScope,
                _vertPrevEnableReqSeq);
        }
        _verticalPreviewer.SyncAutoCropper(_config, _cam, inGpose);
        _cameraViewfinder.SyncStamper(_config, _cam, _colorState, _verticalPreviewer, _stickerOverlay, inGpose, _lastEffectiveFocalMm, _lastEffectiveFocusUV);

        // Shared Optical Stack sampling state for both Stage Depth (Channel 7) and 3D Particles (Channel 9)
        bool isStackingOrHolding = _stackedDof?.IsStackingOrHolding ?? false;
        bool isStackSampling = _stackedDof?.Phase is OpticalStackPhase.WarmUp or OpticalStackPhase.Run;
        bool isOpticalDofStackSampling = isStackSampling && (_stackedDof?.Mode == OpticalStackMode.OpticalBokeh);
        float stackShiftU = isOpticalDofStackSampling && _stackedDof != null ? _stackedDof.CurrentStackShiftU : 0f;
        float stackShiftV = isOpticalDofStackSampling && _stackedDof != null ? _stackedDof.CurrentStackShiftV : 0f;

        // --- Channel 7: Stage Depth (Custom Backdrop & Studio Cyclorama + Optical Stack Sync) ---
        bool stageDepthActive = !bypassAll && _stageDepthState.Enabled && (!_stageDepthState.GposeOnly || inGpose);
        if (_stageDepthIpc != null)
        {
            float rotDeg = _stageDepthState.RotationDeg;
            if (_stageDepthState.FollowVerticalRoll)
            {
                if (_config.VerticalPreviewEnabled && _config.VerticalPreviewRotationMode == 1)
                    rotDeg -= 90f;
                else if (_config.VerticalPreviewEnabled && _config.VerticalPreviewRotationMode == 2)
                    rotDeg += 90f;
                else if (_cam.HasCamera && float.IsFinite(_cam.RollDeg))
                    rotDeg -= _cam.RollDeg;
            }
            float rotRad = rotDeg * (MathF.PI / 180f);
            _stageDepthIpc.Publish(
                stageDepthActive,
                _stageDepthState,
                rotRad,
                _stageDepthEnableReqSeq,
                stackShiftU,
                stackShiftV,
                isOpticalDofStackSampling);
        }

        // --- Channel 9: 3D Depth-Aware Particles (Procedural & Custom PNG + Optical DoF & Stack Sync) ---
        bool particlesActive = !bypassAll && _particlesState.Enabled && (!_particlesState.GposeOnly || inGpose);
        if (_particlesIpc != null)
        {
            int pRot = _cameraViewfinder.ResolveEffectiveRotationMode(_config, _cam, _verticalPreviewer, inGpose);
            var pOpt = _colorState.ActiveLook.Optics;

            if (isStackingOrHolding)
            {
                if (!_stackFrozenParticlesTime.HasValue)
                    _stackFrozenParticlesTime = _particlesState.GetEffectiveTimeSec();
            }
            else
            {
                _stackFrozenParticlesTime = null;
            }

            float focusMeters = isStackingOrHolding && _stackedDof != null
                ? _stackedDof.LockedFocusMeters
                : ((pOpt.FocusMode == 0 && _cam.HasTargetTrack)
                    ? _cam.TrackedDistanceMeters
                    : pOpt.ManualFocusMeters);
            float focusDepth = Math.Clamp(focusMeters / 1000f, 0.0002f, 0.95f);

            // Wide aperture (e.g. f/1.4) or Portrait Auto-Blur -> strong CoC bokeh; stopped down (f/8) -> crisp particles
            float dofCocScale = Math.Clamp(2.2f / MathF.Max(pOpt.FNumber, 0.85f), 0.15f, 2.5f);
            if (pOpt.PortraitAutoBlur)
                dofCocScale = MathF.Max(dofCocScale, Math.Clamp(pOpt.MaxBlur / 16f, 0.6f, 2.5f));

            _particlesIpc.Publish(
                particlesActive,
                _particlesState,
                pRot,
                focusDepth,
                dofCocScale,
                _particlesEnableReqSeq,
                stackShiftU,
                stackShiftV,
                isStackSampling,
                _stackFrozenParticlesTime);
        }

        // --- Channel 8: Engine v2.0 Telemetry & 1-Frame Render Pass Logger ---
        if (_engineV2Ipc != null)
        {
            uint activeMask = 0u;
            if (_studioState.BridgeActive) activeMask |= (1u << 0);
            if (_colorState.GradingEnabled && (!_colorState.RestrictToGposeOnly || inGpose)) activeMask |= (1u << 1);
            if ((_colorState.DoFEnabled && (!_colorState.DoFGposeOnly || inGpose)) || longExpRunningOrHeld || (_stackedDof?.IsPixelShiftActiveOrHolding ?? false)) activeMask |= (1u << 2);
            if (_ssgiState.Enabled && (!_ssgiState.GposeOnly || inGpose)) activeMask |= (1u << 3);
            if (_godRaysState.Enabled && (!_godRaysState.GposeOnly || inGpose)) activeMask |= (1u << 4);
            if (vertPrevActive) activeMask |= (1u << 5);
            uint featureFlags = 0u;
            if (_config.EnableNativePreUi) featureFlags |= EngineV2BridgeIpc.FeatureFlagPreUi;
            if (_config.EnableGBufferCapture) featureFlags |= EngineV2BridgeIpc.FeatureFlagGBuffer;
            if (_config.GBufferUseSecondaryMrt) featureFlags |= EngineV2BridgeIpc.FeatureFlagGBufferSecondary;
            if (_config.EnablePreTonemapHdr)
            {
                featureFlags |= EngineV2BridgeIpc.FeatureFlagPreTonemap;
                if (_config.HdrUsePostVfxCapture)
                    featureFlags |= EngineV2BridgeIpc.FeatureFlagHdrPostVfx;
                if (_engineV2Ipc.HdrInspectorMode == 1)
                    featureFlags |= EngineV2BridgeIpc.FeatureFlagHdrInspectHeat;
                else if (_engineV2Ipc.HdrInspectorMode == 2)
                    featureFlags |= EngineV2BridgeIpc.FeatureFlagHdrInspectRaw;
            }
            else
            {
                _engineV2Ipc.HdrInspectorMode = 0;
            }
            _engineV2Ipc.PublishConfig(featureFlags, activeMask, _cam);
        }
    }

    private void PublishGodRaysChannel(bool godRaysActive)
    {
        if (_godRaysIpc == null) return;

        var s = _godRaysState.Settings;
        bool directionalMode = false;
        Vector2 effUv = new(s.LightPosX, s.LightPosY);
        float effFade = 1.0f;
        float lightDepth = 0f;
        bool visible = true;
        string trackLabel = "Screen 2D Source";

        if (s.SourceMode == 0)
        {
            // Mode 0: Directional Parallel Shafts (0° = Top, 45° = Top-Right, 315° = Top-Left)
            directionalMode = true;
            float rad = s.RayAngleDeg * (MathF.PI / 180f);
            effUv = new Vector2(MathF.Sin(rad), -MathF.Cos(rad));
            effFade = 1.0f;
            visible = true;
            trackLabel = $"Directional Parallel ({s.RayAngleDeg:F0}°)";
        }
        else if (s.SourceMode == 1)
        {
            // Mode 1: Screen Source (2D Pad & Viewport Drag)
            effUv = new Vector2(s.LightPosX, s.LightPosY);
            effFade = 1.0f;
            visible = true;
            trackLabel = "Screen 2D Source";
        }
        else if (s.SourceMode == 2)
        {
            // Mode 2: 3D World Gizmo
            if (!s.HasWorldPos && _cam.HasCamera)
            {
                s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                s.HasWorldPos = true;
            }
            if (_cam.HasCamera && s.HasWorldPos)
            {
                visible = _cam.TryProjectWorldToScreenUV(s.WorldPos, out effUv, out effFade);
                trackLabel = visible ? "3D World Gizmo" : "3D World Gizmo (Behind Cam)";
                if (!visible)
                {
                    effFade = 0f;
                }
                else
                {
                    float lightViewZ = _cam.WorldToShaderView(s.WorldPos).Z;
                    float depthDenom = 1000f * MathF.Max(_cam.NearPlane * _studioState.DepthScaleMultiplier, 0.001f);
                    if (lightViewZ > 0.05f && float.IsFinite(lightViewZ))
                        lightDepth = Math.Clamp(lightViewZ / depthDenom, 0f, 1f);
                }
            }
            else
            {
                trackLabel = "3D World Gizmo (Waiting Cam)";
            }
        }
        else if (s.SourceMode == 3 && _studioState.Lights.Count > 0)
        {
            // Mode 3: Link Studio Light
            int idx = Math.Clamp(s.LinkedLightIndex, 0, _studioState.Lights.Count - 1);
            var l = _studioState.Lights[idx];
            if (_cam.HasCamera)
            {
                Vector3? sourceWorld3D = null;
                if (l.Type == 3)
                {
                    visible = _cam.TryProjectDirectionToScreenUV(l.WorldPos - l.WorldTarget, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} (Dir)";
                }
                else if (l.Type == 4)
                {
                    Vector3 tubeCenter = 0.5f * (l.WorldPos + l.WorldTarget);
                    sourceWorld3D = tubeCenter;
                    visible = _cam.TryProjectWorldToScreenUV(tubeCenter, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                else if (l.Type == 6)
                {
                    sourceWorld3D = l.WorldMid;
                    visible = _cam.TryProjectWorldToScreenUV(l.WorldMid, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                else
                {
                    sourceWorld3D = l.WorldPos;
                    visible = _cam.TryProjectWorldToScreenUV(l.WorldPos, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                if (!visible)
                {
                    effFade = 0f;
                    trackLabel = $"Light #{idx + 1} (Behind Cam)";
                }
                else if (sourceWorld3D.HasValue)
                {
                    float lightViewZ = _cam.WorldToShaderView(sourceWorld3D.Value).Z;
                    float depthDenom = 1000f * MathF.Max(_cam.NearPlane * _studioState.DepthScaleMultiplier, 0.001f);
                    if (lightViewZ > 0.05f && float.IsFinite(lightViewZ))
                        lightDepth = Math.Clamp(lightViewZ / depthDenom, 0f, 1f);
                }
            }
            else
            {
                trackLabel = $"Light #{idx + 1} (Waiting Cam)";
            }
        }

        bool uses3D = s.SourceMode == 2 || (s.SourceMode == 3 && _studioState.Lights.Count > 0);
        float appliedFade = (uses3D && s.AutoFadeOffScreen) ? effFade : (visible ? 1.0f : 0.0f);
        float effIntensity = s.Intensity * appliedFade;

        _godRaysState.EffectiveUV = effUv;
        _godRaysState.EffectiveFade = appliedFade;
        _godRaysState.TrackingLabel = trackLabel;

        _godRaysIpc.Publish(_godRaysState, godRaysActive, directionalMode, effUv, effIntensity, _godRaysEnableReqSeq, _reshadeReloadReqSeq, lightDepth);
    }

    private void PublishStudioLightChannel(bool lightActive)
    {
        if (_lightIpc == null || _iesManager == null)
            return;

        if (!lightActive || !_cam.HasCamera)
        {
            _lightIpc.PublishStandby(_lightEnableReqSeq);
            return;
        }

        _studioState.ClampSelection();
        _iesManager.SyncAndPublish(_studioState.Lights);
        var anchorView = _cam.WorldToShaderView(_studioState.SubjectAnchorWorld);
        float anchorZ = anchorView.Z > 0.1f ? anchorView.Z : Vector3.Distance(_cam.CamPos, _cam.CamLookAt);
        bool showShaderGizmos = !_studioState.PhotoModeHideGizmos && _studioState.ShowShaderWireframe;

        float effSceneDim    = _studioState.DarkroomEnabled ? _studioState.SceneDimming : 0f;
        float effBackdropDim = _studioState.DarkroomEnabled ? _studioState.BackdropDimming : 0f;

        var data = new HSBridgeDataV4
        {
            Active = 1,
            FovDegrees = _cam.FovDeg,
            DepthScale = _cam.NearPlane * _studioState.DepthScaleMultiplier,
            SceneDimming = effSceneDim,
            BackdropDimming = effBackdropDim,
            BackdropStart = _studioState.BackdropStart,
            BackdropRange = _studioState.BackdropRange,
            AnchorDepth = anchorZ,
            StateHash = ComputeLightStateHash(),
            ShowShaderGizmos = showShaderGizmos ? 1f : 0f,
            MasterExposureEV = _studioState.MasterExposureEV,
            SelectedLightIdx = _studioState.SelectedLightIndex,
            LightCount = Math.Min(_studioState.Lights.Count, BridgeIpc.MaxLights),
            SpecularStrength = _studioState.SpecularStrength,
            SurfaceRoughness = _studioState.SurfaceRoughness,
            WrapDiffuse = _studioState.WrapDiffuse,
            BacklightOcclusion = _studioState.BacklightOcclusion,
            SkinSSSStrength = _studioState.SkinSSSStrength,
            SkinSSSColorR = _studioState.SkinSSSColor.X,
            SkinSSSColorG = _studioState.SkinSSSColor.Y,
            SkinSSSColorB = _studioState.SkinSSSColor.Z,
            HighlightRolloff = _studioState.HighlightRolloff,
            NormalSmoothRadius = _studioState.NormalSmoothRadius,
            NormalEdgePreserve = _studioState.NormalEdgePreserve,
            RequestEnableSeq = _lightEnableReqSeq,
            EnableProgressiveShadows = _studioState.EnableProgressiveShadows ? 1 : 0,
            MaxAccumFrames = _studioState.MaxAccumFrames,
            ShadowSteps = _studioState.ShadowSteps,
            DebugView = _studioState.DebugView,
            PenumbraScale = _studioState.PenumbraScale,
            ShadowMaxDistance = _studioState.ShadowMaxDistance,
            ShadowThickness = _studioState.ShadowThickness,
            ShadowBias = _studioState.ShadowBias,
            ShadowStrength = _studioState.ShadowStrength,
            ShadowBlurRadius = _studioState.ShadowBlurRadius,
            SkyCutoff = _studioState.SkyCutoff,
            SplitPosition = _studioState.SplitPosition,
        };

        int nextShadowSlot = 0;
        for (int i = 0; i < data.LightCount; i++)
        {
            var l = _studioState.Lights[i];
            int shadowSlot = -1;
            if (_studioState.IsLightEffectivelyEnabled(l) && l.CastShadow && nextShadowSlot < BridgeIpc.MaxShadowSlots)
                shadowSlot = nextShadowSlot++;
            data.SetLight(i, PackLight(l, shadowSlot));
        }

        _lightIpc.Publish(ref data);
    }

    private HSBridgeLightV4 PackLight(StudioLight l, int shadowSlot)
    {
        var vp = _cam.WorldToShaderView(l.WorldPos);
        var vt = _cam.WorldToShaderView(l.WorldTarget);
        float spotAngle    = l.SpotAngle;
        float spotSoftness = l.SpotSoftness;
        float extraParam   = 0f;

        if (l.Type == 3)
        {
            var dirWorld = l.WorldPos - l.WorldTarget;
            if (dirWorld.LengthSquared() < 1e-5f) dirWorld = Vector3.UnitY;
            vt = new Vector3(
                Vector3.Dot(dirWorld, _cam.CamRight),
                Vector3.Dot(dirWorld, _cam.CamUp),
                Vector3.Dot(dirWorld, _cam.CamForward));
        }
        else if (l.Type == 5)
        {
            // Ring Light: pass neon tube thickness in ExtraParam
            extraParam = Math.Clamp(l.TubeThickness, 0.012f, 0.35f);
        }
        else if (l.Type == 9)
        {
            // Spiral Light: lock starting phase strictly in 3D World Space so orbiting the camera
            // NEVER rotates/shifts the spiral turns! Pack (worldPhaseBin [0..4095] + tubeThickness [0.012..0.30]).
            var axisW = l.WorldTarget - l.WorldPos;
            axisW = axisW.LengthSquared() > 1e-6f ? Vector3.Normalize(axisW) : Vector3.UnitY;
            var refUpW = MathF.Abs(axisW.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var uWorld = Vector3.Normalize(Vector3.Cross(refUpW, axisW));
            var uVS = _cam.WorldToShaderView(l.WorldPos + uWorld) - vp;

            var axisVS = vt - vp;
            axisVS = axisVS.LengthSquared() > 1e-6f ? Vector3.Normalize(axisVS) : Vector3.UnitY;
            var refUpVS = MathF.Abs(axisVS.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u0VS = Vector3.Normalize(Vector3.Cross(refUpVS, axisVS));
            var v0VS = Vector3.Cross(axisVS, u0VS);

            float phaseRad = MathF.Atan2(Vector3.Dot(uVS, v0VS), Vector3.Dot(uVS, u0VS));
            float twoPi = 2f * MathF.PI;
            float phaseNorm = ((phaseRad % twoPi) + twoPi) % twoPi / twoPi;
            float phaseBin = MathF.Floor(phaseNorm * 4096f);
            float tubeR = Math.Clamp(l.TubeThickness, 0.012f, 0.30f);
            extraParam = phaseBin + tubeR;
        }
        else if (l.Type == 7)
        {
            // Plane Light: lock rectangular orientation strictly in 3D World Space!
            // Compute world-space right axis (uWorld) from WorldPos->WorldTarget & Roll (l.SpotAngle),
            // transform into Shader View Space, and encode compensating view-space roll for HLSL BuildPlaneBasis().
            extraParam = Math.Clamp(l.PlaneHeight, 0.12f, 6.0f);

            StudioState.GetPlaneWorldBasis(l.WorldPos, l.WorldTarget, l.SpotAngle, out var uWorld, out _);
            var uVS = _cam.WorldToShaderView(l.WorldPos + uWorld) - vp;

            var planeNVS = vt - vp;
            planeNVS = planeNVS.LengthSquared() > 1e-6f ? Vector3.Normalize(planeNVS) : Vector3.UnitZ;
            var vsRefUp = MathF.Abs(planeNVS.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u0VS = Vector3.Normalize(Vector3.Cross(vsRefUp, planeNVS));
            var v0VS = Vector3.Cross(planeNVS, u0VS);

            float ux = Vector3.Dot(uVS, u0VS);
            float uy = Vector3.Dot(uVS, v0VS);
            spotAngle = MathF.Atan2(uy, ux) * (180f / MathF.PI);
        }
        else if (l.Type == 6)
        {
            // 3D Curved Spline Light: encode WorldMid in exact View-Space cylindrical coordinates around P0 -> P2
            var vm = _cam.WorldToShaderView(l.WorldMid);
            var chord = vt - vp;
            float chordLen = chord.Length();
            var dir = chordLen > 1e-4f ? chord / chordLen : Vector3.UnitX;
            var refUp = MathF.Abs(dir.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u = Vector3.Normalize(Vector3.Cross(refUp, dir));
            var v = Vector3.Cross(dir, u);
            var d = vm - 0.5f * (vp + vt);

            spotAngle    = Vector3.Dot(d, dir);              // along-chord offset
            float bx     = Vector3.Dot(d, u);
            float by     = Vector3.Dot(d, v);
            spotSoftness = MathF.Sqrt(bx * bx + by * by);    // perpendicular bend radius
            extraParam   = MathF.Atan2(by, bx);              // cylindrical roll angle (radians)
        }
        else if (l.Type is 0 or 1 or 2 or 8 or 10)
        {
            // True 3D Raymarched Volumetric Fog Beam + Shadow Tunnel + 3D Tyndall Dust (0 = Off / zero GPU cost)
            extraParam = Math.Clamp(l.VolumetricFog, 0f, 3f);
        }

        return new HSBridgeLightV4
        {
            Enabled = _studioState.IsLightEffectivelyEnabled(l) ? 1 : 0,
            Type = l.Type,
            Gobo = l.Gobo,
            CastShadow = shadowSlot, // -1 = No Shadow, 0..7 = Dynamic Shadow Channel
            ViewPosX = vp.X, ViewPosY = vp.Y, ViewPosZ = vp.Z,
            Intensity = l.Intensity,
            ViewTargetX = vt.X, ViewTargetY = vt.Y, ViewTargetZ = vt.Z,
            Size = l.Size,
            ColorR = l.Tint.X, ColorG = l.Tint.Y, ColorB = l.Tint.Z,
            Kelvin = l.Kelvin,
            Range = l.Range,
            SpotAngle = spotAngle,
            SpotSoftness = spotSoftness,
            VisibleGlow = (l.Type == 1 || l.Type == 8 || (l.Type >= 4 && l.Type <= 7) || l.Type == 9 || l.Type == 10) ? Math.Clamp(l.VisibleGlow, 0f, 5f) : 0f,
            ShadowStrength = l.ShadowStrength,
            ShadowSoftness = l.ShadowSoftness,
            WrapSoftness = l.WrapSoftness,
            ExtraParam = extraParam,
        };
    }

    private float ComputeLightStateHash()
    {
        float h = 0f;
        h += _cam.CamPos.X * 1.13f + _cam.CamPos.Y * 2.17f + _cam.CamPos.Z * 3.31f;
        h += _cam.CamForward.X * 4.19f + _cam.CamForward.Y * 5.23f + _cam.CamForward.Z * 6.41f;
        h += _cam.CamRight.X * 7.57f + _cam.CamRight.Y * 8.63f + _cam.CamRight.Z * 9.71f;
        h += _cam.CamUp.X * 10.87f + _cam.CamUp.Y * 11.93f + _cam.CamUp.Z * 13.07f;
        h += _cam.FovRad * 17.3f + _studioState.DepthScaleMultiplier * 19.1f + _studioState.Lights.Count * 23.7f;
        h += _studioState.ShadowMaxDistance * 8.3f + _studioState.ShadowThickness * 23.1f + _studioState.ShadowBias * 41.7f
           + _studioState.PenumbraScale * 29.3f + _studioState.ShadowStrength * 31.1f + _studioState.ShadowSteps * 0.43f;

        for (int i = 0; i < _studioState.Lights.Count; i++)
        {
            var l = _studioState.Lights[i];
            float k = (i + 1) * 7.1f;
            float en = _studioState.IsLightEffectivelyEnabled(l) && l.CastShadow ? 1f : 0f;
            h += (l.WorldPos.X * 1.3f + l.WorldPos.Y * 2.7f + l.WorldPos.Z * 3.9f
                + l.WorldTarget.X * 0.9f + l.WorldTarget.Y * 1.1f + l.WorldTarget.Z * 1.7f
                + l.WorldMid.X * 2.1f + l.WorldMid.Y * 2.3f + l.WorldMid.Z * 2.9f
                + l.Size * 5.1f + l.PlaneHeight * 4.3f + l.SpotAngle * 2.9f + l.SpotSoftness * 3.1f
                + l.Type * 11f + l.Gobo * 3.7f
                + l.ShadowStrength * 13.3f + l.ShadowSoftness * 17.7f) * k * en;
        }
        return h;
    }
}
