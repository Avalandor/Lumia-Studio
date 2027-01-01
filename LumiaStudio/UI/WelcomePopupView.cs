using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Interactive 4-Step First-Time Setup Wizard (Top Stepper layout + Opsi 1 Crisp Slide &amp; Spring motion).
/// Shown once on initial install after entering the game, and re-openable anytime
/// via `/lumia setup`, `/lumia welcome`, or Settings -> Setup Wizard.
/// </summary>
public sealed class WelcomePopupView
{
    private const int StepCount = 4;

    private static readonly string[] StepLabels =
    [
        "System",
        "Mode",
        "Shaders",
        "Style & Ready",
    ];

    private static readonly int[] CuratedThemeIds = [0, 1, 3, 5, 15, 18];

    private int _step;
    private string _actionStatus = string.Empty;
    private bool _actionStatusIsWarning;
    private bool _masterPresetActivated;
    private bool _installedInWizard;

    // Opsi 1 Motion State (frame-rate independent, zero GC)
    private float _openAnim = 1f;
    private float _stepAnim = 1f;
    private int _stepDir = 1; // +1 = forward (from right), -1 = backward (from left)
    private float _pulseTime;
    private readonly float[] _lineFill = new float[StepCount - 1];
    private readonly float[] _stepDoneAnim = new float[StepCount];
    private readonly float[] _stepActiveScale = new float[StepCount];
    private readonly float[] _modeHoverAnim = new float[2];
    private readonly float[] _modeSelectAnim = new float[2];
    private readonly float[] _swatchHoverAnim = new float[6];
    private float _installPulseAnim = 1f;

    // Opsi 1 Outro Finale & First-Time Shader Warm-Up State
    private bool _outroActive;
    private bool _outroOpenMiniBar;
    private bool _outroWarmupTriggered;
    private bool _outroCompileDone;
    private float _outroElapsed;
    private float _outroReadyElapsed;
    private float _outroVisualProgress;
    private float _outroFadeOut;

    public void ResetToStart()
    {
        _step = 0;
        _actionStatus = string.Empty;
        _actionStatusIsWarning = false;
        _masterPresetActivated = false;
        _installedInWizard = false;

        _openAnim = 0f;
        _stepAnim = 0f;
        _stepDir = 1;
        _installPulseAnim = 1f;
        _outroActive = false;
        _outroOpenMiniBar = false;
        _outroWarmupTriggered = false;
        _outroCompileDone = false;
        _outroElapsed = 0f;
        _outroReadyElapsed = 0f;
        _outroVisualProgress = 0f;
        _outroFadeOut = 0f;
        Array.Clear(_lineFill);
        Array.Clear(_stepDoneAnim);
        Array.Clear(_stepActiveScale);
        _stepActiveScale[0] = 1f;
        Array.Clear(_modeHoverAnim);
        Array.Clear(_swatchHoverAnim);
    }

    private void NavigateToStep(int targetStep)
    {
        targetStep = Math.Clamp(targetStep, 0, StepCount - 1);
        if (targetStep == _step)
            return;
        _stepDir = targetStep > _step ? 1 : -1;
        _step = targetStep;
        _stepAnim = 0f;
    }

    private static float EaseOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    private static float EaseOutBack(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float x = t - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    private static float SmoothApproach(float current, float target, float speed, float dt)
    {
        float factor = 1f - MathF.Exp(-speed * dt);
        float next = current + (target - current) * factor;
        return MathF.Abs(next - target) < 0.001f ? target : next;
    }

    public void Draw(
        ref bool isOpen,
        StudioConfig cfg,
        EmbeddedBridgeLoader bridgeLoader,
        ShaderInstaller shaderInstaller,
        uint bridgeVersion,
        bool isMasterPresetActive,
        bool hasMasterPresetFile,
        bool isCompilingShaders,
        int liveReadyShaders,
        Action saveConfig,
        Action applyRuntimeUiSettings,
        Action<bool> onSelectWorkflowMode,
        Func<bool, (bool Success, string Message)> onInstallShadersAndReload,
        Func<(bool Success, string Message)> onActivateMasterPreset,
        Func<bool> onBeginFirstTimeShaderWarmup,
        Action onOpenGuidedSetup,
        Action onOpenHub,
        Action onOpenMiniBar,
        Action onDismissed)
    {
        if (!isOpen)
            return;

        float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.05f);
        _pulseTime += dt;
        if (_openAnim < 1f) _openAnim = MathF.Min(1f, _openAnim + dt / 0.24f);
        if (_stepAnim < 1f) _stepAnim = MathF.Min(1f, _stepAnim + dt / 0.24f);
        if (_installPulseAnim < 1f) _installPulseAnim = MathF.Min(1f, _installPulseAnim + dt / 0.65f);

        float openEase = EaseOutCubic(_openAnim);
        float outroAlphaMul = _outroActive ? (1f - EaseOutCubic(_outroFadeOut)) : 1f;

        using var theme = StudioTheme.Push(0, cfg.WindowBgAlpha);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp((0.08f + 0.92f * openEase) * outroAlphaMul, 0.02f, 1f));

        var vp = ImGui.GetMainViewport();
        Vector2 center = vp.Pos + vp.Size * 0.5f;
        float maxH = MathF.Max(460f, vp.Size.Y * 0.86f);
        float winH = MathF.Min(560f, maxH);
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(640f, 440f), new Vector2(640f, maxH));
        ImGui.SetNextWindowSize(new Vector2(640f, winH), ImGuiCond.Appearing);

        var flags = ImGuiWindowFlags.NoResize
                  | ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.NoSavedSettings
                  | ImGuiWindowFlags.NoScrollbar
                  | ImGuiWindowFlags.NoScrollWithMouse;

        bool windowStillOpen = isOpen;
        bool visible = ImGui.Begin("Lumia Studio — First-Time Setup Wizard###LumiaWelcomePopup", ref windowStillOpen, flags);
        try
        {
            if (visible)
            {
                StudioTheme.DrawWindowGlassChrome(0);

                bool bridgeReady = bridgeLoader.State == BridgeHostState.Ready
                                || bridgeLoader.State == BridgeHostState.UsingLegacyManualBridge
                                || bridgeVersion > 0;

                int syncedShaders = shaderInstaller.Statuses.Count(s => s.State == ShaderInstallState.UpToDate);
                int totalShaders = shaderInstaller.Statuses.Count > 0
                    ? shaderInstaller.Statuses.Count
                    : ShaderInstaller.CoreShaderFiles.Length;
                bool shadersReady = totalShaders > 0
                                 && syncedShaders == totalShaders
                                 && !shaderInstaller.AnyMissingOrOutdated
                                 && !shaderInstaller.HasDuplicateOrMisplaced;

                bool masterActive = isMasterPresetActive || _masterPresetActivated;

                if (_outroActive)
                {
                    DrawSpotlightOutro(
                        dt,
                        cfg,
                        bridgeReady,
                        isCompilingShaders,
                        liveReadyShaders,
                        totalShaders,
                        ref windowStillOpen,
                        onOpenHub,
                        onOpenMiniBar);
                }
                else
                {
                    // Update per-step & progress-line animations
                    for (int i = 0; i < StepCount; i++)
                    {
                        bool active = i == _step;
                        bool done = IsStepComplete(i, bridgeReady, shadersReady);
                        _stepActiveScale[i] = SmoothApproach(_stepActiveScale[i], active ? 1f : 0f, 14f, dt);

                        if (done && !active)
                            _stepDoneAnim[i] = MathF.Min(1f, _stepDoneAnim[i] + dt / 0.28f);
                        else if (!done)
                            _stepDoneAnim[i] = 0f;
                    }
                    for (int i = 0; i < StepCount - 1; i++)
                    {
                        float targetFill = _step > i ? 1f : 0f;
                        _lineFill[i] = SmoothApproach(_lineFill[i], targetFill, 11f, dt);
                    }

                    // Update mode selection spring animations
                    _modeSelectAnim[0] = SmoothApproach(_modeSelectAnim[0], cfg.CompanionMode ? 0f : 1f, 14f, dt);
                    _modeSelectAnim[1] = SmoothApproach(_modeSelectAnim[1], cfg.CompanionMode ? 1f : 0f, 14f, dt);

                    // Top Horizontal 4-Step Progress Stepper (exact flex-spaced layout + animated fill & checkmarks)
                    DrawTopStepper(bridgeReady, shadersReady);
                    ImGui.Spacing();

                    // Scrollable Step Content with Opsi 1 directional slide + fade-in
                    const float footerH = 48f;
                    float scrollH = MathF.Max(180f, ImGui.GetContentRegionAvail().Y - footerH);

                    if (StudioTheme.BeginScrollChild("##LumiaWizardBody", new Vector2(0f, scrollH)))
                    {
                        float stepEase = EaseOutCubic(_stepAnim);
                        float slideOffsetX = (1f - stepEase) * 22f * _stepDir;
                        float bodyContentW = MathF.Max(260f, ImGui.GetContentRegionAvail().X);
                        float baseCursorX = ImGui.GetCursorPosX();

                        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(0.15f + 0.85f * stepEase, 0f, 1f));
                        ImGui.SetCursorPosX(baseCursorX + slideOffsetX);
                        ImGui.BeginGroup();

                        switch (_step)
                        {
                            case 0:
                                DrawStepSystem(bodyContentW, bridgeLoader, bridgeVersion, bridgeReady, syncedShaders, totalShaders, shadersReady, hasMasterPresetFile);
                                break;
                            case 1:
                                DrawStepMode(bodyContentW, dt, cfg, onSelectWorkflowMode);
                                break;
                            case 2:
                                DrawStepShaders(
                                    bodyContentW,
                                    cfg,
                                    shaderInstaller,
                                    bridgeReady,
                                    syncedShaders,
                                    totalShaders,
                                    shadersReady,
                                    hasMasterPresetFile,
                                    masterActive,
                                    onInstallShadersAndReload,
                                    onActivateMasterPreset,
                                    () =>
                                    {
                                        windowStillOpen = false;
                                        onOpenGuidedSetup();
                                    });
                                break;
                            default:
                                DrawStepPersonalizeAndReady(
                                    bodyContentW,
                                    dt,
                                    cfg,
                                    bridgeReady,
                                    syncedShaders,
                                    totalShaders,
                                    shadersReady,
                                    saveConfig,
                                    applyRuntimeUiSettings);
                                break;
                        }

                        ImGui.EndGroup();
                        ImGui.PopStyleVar();
                    }
                    ImGui.EndChild();

                    ImGui.Separator();
                    ImGui.Spacing();

                    // Pinned Wizard Footer Navigation
                    DrawFooter(
                        cfg,
                        ref windowStillOpen,
                        openMiniBar =>
                        {
                            _outroActive = true;
                            _outroOpenMiniBar = openMiniBar;
                            _outroElapsed = 0f;
                            _outroReadyElapsed = 0f;
                            _outroVisualProgress = 0f;
                            _outroCompileDone = false;
                            _outroFadeOut = 0f;
                            _outroWarmupTriggered = onBeginFirstTimeShaderWarmup();
                        });
                }
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar();
        }

        if (!windowStillOpen)
        {
            isOpen = false;
            onDismissed();
        }
    }

    private void DrawTopStepper(bool bridgeReady, bool shadersReady)
    {
        float availW = MathF.Max(320f, ImGui.GetContentRegionAvail().X);
        const float barH = 44f;
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + new Vector2(availW, barH);
        var dl = ImGui.GetWindowDrawList();

        bool light = StudioTheme.IsLightTheme;
        Vector4 accent = StudioTheme.AccentHub;
        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 8f, active: false, hovered: false);

        const float padX = 16f;
        const float baseR = 10f;
        const float circleToTextGap = 7f;
        const float lineSideGap = 10f;
        float centerY = origin.Y + barH * 0.5f;

        // Compute exact pixel widths of all 4 step items so connecting lines never pierce circles or text
        Span<float> itemW = stackalloc float[StepCount];
        Span<float> itemX = stackalloc float[StepCount];
        float sumItems = 0f;
        for (int i = 0; i < StepCount; i++)
        {
            float lblW = ImGui.CalcTextSize(StepLabels[i]).X;
            itemW[i] = baseR * 2f + circleToTextGap + lblW;
            sumItems += itemW[i];
        }

        float totalBetween = (availW - padX * 2f) - sumItems;
        float gapBetweenItems = MathF.Max(lineSideGap * 2f + 10f, totalBetween / (StepCount - 1));

        float cursorX = origin.X + padX;
        for (int i = 0; i < StepCount; i++)
        {
            itemX[i] = cursorX;
            cursorX += itemW[i] + gapBetweenItems;
        }

        // Draw crisp connecting tracks + animated green progress fill strictly between item edges
        uint trackCol = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, light ? 0.28f : 0.30f));
        uint fillCol = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.StatusGreen.X, StudioTheme.StatusGreen.Y, StudioTheme.StatusGreen.Z, 0.85f));
        for (int i = 0; i < StepCount - 1; i++)
        {
            float x1 = itemX[i] + itemW[i] + lineSideGap;
            float x2 = itemX[i + 1] - lineSideGap;
            if (x2 > x1 + 2f)
            {
                dl.AddLine(new Vector2(x1, centerY), new Vector2(x2, centerY), trackCol, 1.8f);
                float fill = Math.Clamp(_lineFill[i], 0f, 1f);
                if (fill > 0.01f)
                {
                    float fx = x1 + (x2 - x1) * fill;
                    dl.AddLine(new Vector2(x1, centerY), new Vector2(fx, centerY), fillCol, 2.0f);
                }
            }
        }

        // Draw each step pill (clickable, breathing active ring, progressive stroke checkmark)
        float breathWave = 0.5f + 0.5f * MathF.Sin(_pulseTime * 2.8f);
        for (int i = 0; i < StepCount; i++)
        {
            Vector2 hitMin = new(itemX[i] - 5f, origin.Y + 4f);
            Vector2 hitSize = new(itemW[i] + 10f, barH - 8f);

            ImGui.SetCursorScreenPos(hitMin);
            bool clicked = ImGui.InvisibleButton($"##wiz_step_{i}", hitSize);
            bool hov = ImGui.IsItemHovered();
            if (clicked)
                NavigateToStep(i);

            bool active = i == _step;
            bool done = IsStepComplete(i, bridgeReady, shadersReady);

            if (hov && !active)
            {
                uint hovBg = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, light ? 0.10f : 0.12f));
                dl.AddRectFilled(hitMin, hitMin + hitSize, hovBg, 6f);
            }

            Vector2 cc = new(itemX[i] + baseR, centerY);
            float r = baseR + 1.0f * _stepActiveScale[i];

            if (active)
            {
                // Soft breathing halo ring around active step circle (Opsi 1)
                float haloR = r + 1.6f + 2.6f * breathWave;
                float haloAlpha = (light ? 0.24f : 0.28f) * (1f - 0.55f * breathWave);
                dl.AddCircle(cc, haloR, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, haloAlpha)), 24, 1.8f);

                dl.AddCircleFilled(cc, r, ImGui.ColorConvertFloat4ToU32(accent), 22);
                string num = (i + 1).ToString();
                Vector2 nsz = ImGui.CalcTextSize(num);
                uint numCol = ImGui.ColorConvertFloat4ToU32(light ? Vector4.One : new Vector4(0.06f, 0.08f, 0.12f, 1f));
                dl.AddText(cc - nsz * 0.5f, numCol, num);
            }
            else if (done)
            {
                Vector4 g = StudioTheme.StatusGreen;
                dl.AddCircleFilled(cc, r, ImGui.ColorConvertFloat4ToU32(new Vector4(g.X, g.Y, g.Z, 0.18f)), 22);
                dl.AddCircle(cc, r, ImGui.ColorConvertFloat4ToU32(new Vector4(g.X, g.Y, g.Z, 0.88f)), 22, 1.35f);

                // Progressive 2-segment stroke-draw checkmark
                float t = EaseOutCubic(_stepDoneAnim[i]);
                uint chkCol = ImGui.ColorConvertFloat4ToU32(g);
                Vector2 pA = cc + new Vector2(-4.0f, 0.2f);
                Vector2 pB = cc + new Vector2(-1.2f, 3.2f);
                Vector2 pC = cc + new Vector2(4.4f, -3.2f);
                if (t > 0.01f)
                {
                    float seg1 = Math.Clamp(t / 0.42f, 0f, 1f);
                    Vector2 mid1 = Vector2.Lerp(pA, pB, seg1);
                    dl.AddLine(pA, mid1, chkCol, 1.85f);
                    if (t > 0.42f)
                    {
                        float seg2 = Math.Clamp((t - 0.42f) / 0.58f, 0f, 1f);
                        Vector2 mid2 = Vector2.Lerp(pB, pC, seg2);
                        dl.AddLine(pB, mid2, chkCol, 1.85f);
                    }
                }
            }
            else
            {
                uint cBg = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.10f));
                uint cBd = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.45f));
                dl.AddCircleFilled(cc, r, cBg, 22);
                dl.AddCircle(cc, r, cBd, 22, 1.1f);
                string num = (i + 1).ToString();
                Vector2 nsz = ImGui.CalcTextSize(num);
                dl.AddText(cc - nsz * 0.5f, ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextMuted), num);
            }

            string label = StepLabels[i];
            Vector2 lsz = ImGui.CalcTextSize(label);
            uint lblCol = active
                ? ImGui.ColorConvertFloat4ToU32(StudioTheme.ActivePalette.Text)
                : ImGui.ColorConvertFloat4ToU32(done ? StudioTheme.UiTextSecondary : StudioTheme.UiTextMuted);
            dl.AddText(new Vector2(itemX[i] + baseR * 2f + circleToTextGap, centerY - lsz.Y * 0.5f), lblCol, label);
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, maxPos.Y));
        ImGui.Dummy(new Vector2(availW, 2f));
    }

    private bool IsStepComplete(int idx, bool bridgeReady, bool shadersReady) => idx switch
    {
        0 => _step > 0 && bridgeReady,
        1 => _step > 1,
        2 => (_step > 2 || _installedInWizard) && shadersReady,
        _ => false, // Step 4 (Style & Ready) never shows a premature checkmark before completion
    };

    private static void DrawStepSystem(
        float contentW,
        EmbeddedBridgeLoader bridgeLoader,
        uint bridgeVersion,
        bool bridgeReady,
        int syncedShaders,
        int totalShaders,
        bool shadersReady,
        bool hasMasterPresetFile)
    {
        string pluginVer = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.3.7";
        Vector4 colAccent = StudioTheme.AccentHub;
        Vector4 colGreen = StudioTheme.StatusGreen;
        Vector4 colAmber = StudioTheme.StatusAmber;
        Vector4 colRed = StudioTheme.StatusRed;

        ImGui.TextColored(colAccent, $"Welcome to Lumia Studio v{pluginVer}");
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + contentW);
        ImGui.TextUnformatted(
            "Let's get your FFXIV virtual photography studio ready in under a minute. Every step is 100% optional and can be adjusted anytime.");
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Spacing();

        // Card 1: System Readiness
        DrawSectionCard(contentW, "System Readiness", colAccent, innerW =>
        {
            DrawStatusRow(
                "ReShade 6 Connection",
                "Powers live 3D studio lights, color grading, lens blur & framing.",
                bridgeReady
                    ? (bridgeVersion > 0 ? $"Ready ({EmbeddedBridgeLoader.FormatVersion(bridgeVersion)})" : "Ready")
                    : (bridgeLoader.State is BridgeHostState.NoAddonSupport or BridgeHostState.GShadeIncompatible
                        ? "Needs Full Add-on Support"
                        : "Not Detected"),
                bridgeReady ? colGreen : (bridgeLoader.State is BridgeHostState.NoAddonSupport or BridgeHostState.GShadeIncompatible ? colAmber : colRed),
                innerW);

            DrawInnerDivider(innerW);

            DrawStatusRow(
                $"Lumia Core Effects ({totalShaders} Modules)",
                "Bundled studio lighting, color, DoF, SSGI, GodRays & stage shaders.",
                shadersReady ? $"{syncedShaders}/{totalShaders} Ready" : $"{syncedShaders}/{totalShaders} Pending (Step 3)",
                shadersReady ? colGreen : colAmber,
                innerW);

            DrawInnerDivider(innerW);

            DrawStatusRow(
                "Master Preset (LumiaStudio_Master.ini)",
                "Pre-ordered all-in-one ReShade preset for clean plug-and-play results.",
                hasMasterPresetFile ? "Installed" : "Ready to Install (Step 3)",
                hasMasterPresetFile ? colGreen : colAmber,
                innerW);
        });

        if (!bridgeReady)
        {
            ImGui.Spacing();
            DrawSectionCard(contentW, "ReShade 6 Setup Note", colAmber, _ =>
            {
                ImGui.TextUnformatted(
                    "Lumia Studio requires ReShade 6.0+ with Full Add-on Support installed in your FFXIV game folder. " +
                    "After installing ReShade 6, restart FFXIV once and the connection will activate automatically. " +
                    "You can still continue through this wizard now to install shaders and pick your preferences.");
            });
        }

        ImGui.Spacing();

        // Card 2: Privacy First Shield
        DrawSectionCard(contentW, "Your Privacy Comes First", colGreen, _ =>
        {
            ImGui.TextUnformatted(
                "Lumia Studio runs 100% locally on your PC — no tracking, no analytics, and no silent background downloads. " +
                "Nothing is ever installed or overwritten without your click, and support reports automatically redact your Windows username and character name.");
        });
    }

    private void DrawStepMode(float contentW, float dt, StudioConfig cfg, Action<bool> onSelectWorkflowMode)
    {
        Vector4 colAccent = StudioTheme.AccentHub;
        Vector4 colGreen = StudioTheme.StatusGreen;
        Vector4 colAmber = StudioTheme.StatusAmber;

        ImGui.TextColored(colAccent, "How do you want to use Lumia Studio?");
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + contentW);
        ImGui.TextUnformatted("Choose the setup that best fits your photography workflow. You can switch anytime from the Studio Hub or Floating Mini Bar.");
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Spacing();

        const float gap = 10f;
        float cardW = MathF.Floor((contentW - gap) * 0.5f);
        const float cardH = 196f;

        bool isCompanion = cfg.CompanionMode;

        if (DrawModeSelectionCard(
            "##wiz_mode_allinone",
            "All-in-One Studio",
            "Recommended",
            colGreen,
            "Uses Lumia's bundled LumiaStudio_Master.ini.\n\n" +
            "All modules — 3D Studio Lights, 68 Starter Looks, Lens Optics DoF, Stage Backdrops & 3D Particles — work seamlessly out of the box with zero shader-order hassle.",
            selected: !isCompanion,
            accent: colAccent,
            size: new Vector2(cardW, cardH),
            ref _modeHoverAnim[0],
            _modeSelectAnim[0],
            dt))
        {
            if (cfg.CompanionMode)
                onSelectWorkflowMode(false);
        }

        ImGui.SameLine(0, gap);

        if (DrawModeSelectionCard(
            "##wiz_mode_companion",
            "Companion Mode",
            "Mix & Match",
            colAmber,
            "Keep your favorite external ReShade or GShade color preset.\n\n" +
            "Layer Lumia's 3D Studio Lights, SSGI, GodRays, Optical DoF, or Stage Backdrops cleanly alongside your existing presets using Preset Composer.",
            selected: isCompanion,
            accent: StudioTheme.AccentComposer,
            size: new Vector2(cardW, cardH),
            ref _modeHoverAnim[1],
            _modeSelectAnim[1],
            dt))
        {
            if (!cfg.CompanionMode)
                onSelectWorkflowMode(true);
        }

        ImGui.Spacing();
        DrawSectionCard(contentW, "Tip for First-Timers", colAccent, _ =>
        {
            ImGui.TextUnformatted(
                isCompanion
                    ? "Companion Mode is active! In Step 3 we'll install the 8 core shaders so you can mix Lumia lights & stage effects into your favorite presets via Preset Composer."
                    : "All-in-One Studio is active! In Step 3 we'll install the 8 core shaders and LumiaStudio_Master.ini so you can start shooting immediately with Quick Rigs & Starter Looks.");
        });
    }

    private void DrawStepShaders(
        float contentW,
        StudioConfig cfg,
        ShaderInstaller shaderInstaller,
        bool bridgeReady,
        int syncedShaders,
        int totalShaders,
        bool shadersReady,
        bool hasMasterPresetFile,
        bool masterActive,
        Func<bool, (bool Success, string Message)> onInstallShadersAndReload,
        Func<(bool Success, string Message)> onActivateMasterPreset,
        Action onOpenAdvancedSettings)
    {
        Vector4 colAccent = StudioTheme.AccentHub;
        Vector4 colGreen = StudioTheme.StatusGreen;
        Vector4 colAmber = StudioTheme.StatusAmber;
        Vector4 colRed = StudioTheme.StatusRed;

        ImGui.TextColored(colAccent, "Install Core Shaders & Master Preset");
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + contentW);
        ImGui.TextUnformatted("Install the bundled studio effects into your ReShade shader folder with 1 click. Your existing presets and manually edited shaders are never overwritten.");
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Spacing();

        string targetDir = shaderInstaller.DetectedTargetDir;
        bool isForbiddenGShade = ShaderInstaller.IsManagedGShadePath(targetDir);
        bool hasTargetDir = !string.IsNullOrWhiteSpace(targetDir);

        DrawSectionCard(contentW, "1-Click Shader & Preset Installer", colAccent, innerW =>
        {
            // Destination Path Row
            ImGui.TextUnformatted("Detected Folder:");
            ImGui.SameLine(0, 8);
            string rawPath = hasTargetDir ? targetDir : "(Not auto-detected — configure in Settings)";
            float pathMaxW = MathF.Max(120f, innerW - ImGui.CalcTextSize("Detected Folder:").X - 10f);
            string truncPath = StudioTheme.TruncateTextWithEllipsis(rawPath, pathMaxW);
            ImGui.TextColored(isForbiddenGShade ? colRed : StudioTheme.UiTextSecondary, truncPath);
            if (ImGui.IsItemHovered() && hasTargetDir)
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(targetDir);
                ImGui.EndTooltip();
            }

            ImGui.TextUnformatted("Core Shaders:");
            ImGui.SameLine(0, 8);
            Vector2 badgePos = ImGui.GetCursorScreenPos();
            string shStatusTxt = shadersReady ? $"{syncedShaders}/{totalShaders} Up-to-date" : $"{syncedShaders}/{totalShaders} Installed";
            ImGui.TextColored(shadersReady ? colGreen : colAmber, shStatusTxt);

            // One-shot celebratory green pulse ring after successful install/activation
            if (_installPulseAnim < 1f)
            {
                float pEase = EaseOutCubic(_installPulseAnim);
                Vector2 sz = ImGui.CalcTextSize(shStatusTxt);
                Vector2 pad = new(4f + 8f * pEase, 2f + 5f * pEase);
                float alpha = (1f - pEase) * 0.65f;
                ImGui.GetWindowDrawList().AddRect(
                    badgePos - pad,
                    badgePos + sz + pad,
                    ImGui.ColorConvertFloat4ToU32(new Vector4(colGreen.X, colGreen.Y, colGreen.Z, alpha)),
                    6f,
                    ImDrawFlags.None,
                    1.6f);
            }

            if (!cfg.CompanionMode)
            {
                ImGui.SameLine(0, 14);
                ImGui.TextDisabled("|");
                ImGui.SameLine(0, 14);
                ImGui.TextUnformatted("Master Preset:");
                ImGui.SameLine(0, 8);
                ImGui.TextColored(hasMasterPresetFile ? colGreen : colAmber,
                    masterActive ? "Active" : (hasMasterPresetFile ? "Installed" : "Not Installed"));
            }

            if (isForbiddenGShade)
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, colRed);
                ImGui.TextUnformatted("Blocked for safety: Custom shaders must never be installed into GShade's managed 'gshade-shaders' folder. Click 'Folder Options...' to select 'GShade Custom Shaders\\Shaders' or 'reshade-shaders\\Shaders'.");
                ImGui.PopStyleColor();
            }

            ImGui.Spacing();

            // Action Buttons Row
            bool canInstall = shaderInstaller.HasBundledShaders && hasTargetDir && !isForbiddenGShade;
            string installLabel = (shadersReady && (cfg.CompanionMode || hasMasterPresetFile))
                ? (bridgeReady ? "Re-Verify & Reload ReShade" : "Shaders Already Up-to-Date")
                : (bridgeReady ? "1-Click Install Shaders & Reload" : "1-Click Install Shaders");

            ImGui.BeginDisabled(!canInstall);
            if (DrawPrimaryButton($"{installLabel}##wiz_install", new Vector2(0f, 30f)))
            {
                var res = onInstallShadersAndReload(!cfg.CompanionMode);
                _actionStatus = res.Message;
                _actionStatusIsWarning = !res.Success;
                if (res.Success)
                {
                    _installedInWizard = true;
                    _installPulseAnim = 0f;
                }
            }
            ImGui.EndDisabled();

            if (!cfg.CompanionMode)
            {
                ImGui.SameLine(0, 8);
                bool canActivateMaster = bridgeReady && hasMasterPresetFile;
                ImGui.BeginDisabled(!canActivateMaster);
                string masterBtnLabel = masterActive ? "LumiaStudio_Master.ini Active" : "Activate Master Preset";
                bool masterClicked = ImGui.Button($"{masterBtnLabel}##wiz_load_master", new Vector2(0f, 30f));
                bool masterHov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
                ImGui.EndDisabled();

                if (masterHov)
                {
                    string tip = !bridgeReady
                        ? "Requires ReShade 6 Bridge connection (restart game after installing ReShade 6)."
                        : (!hasMasterPresetFile
                            ? "Click '1-Click Install Shaders' first to install LumiaStudio_Master.ini."
                            : "Switch ReShade directly to LumiaStudio_Master.ini for All-in-One Studio mode.");
                    ImGui.SetTooltip(tip);
                }
                if (masterClicked)
                {
                    var res = onActivateMasterPreset();
                    _actionStatus = res.Message;
                    _actionStatusIsWarning = !res.Success;
                    if (res.Success)
                    {
                        _masterPresetActivated = true;
                        _installPulseAnim = 0f;
                    }
                }
            }

            ImGui.SameLine(0, 8);
            if (ImGui.Button("Folder Options...##wiz_adv_settings", new Vector2(0f, 30f)))
                onOpenAdvancedSettings();

            if (!string.IsNullOrEmpty(_actionStatus))
            {
                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, _actionStatusIsWarning ? colAmber : colGreen);
                ImGui.TextUnformatted(_actionStatus);
                ImGui.PopStyleColor();
            }
        });

        ImGui.Spacing();

        // Depth Buffer 1-Time Reminder Card (neutral overlay wording — works for any custom ReShade hotkey)
        DrawSectionCard(contentW, "1-Time ReShade Depth Check (For 3D Lights, DoF & Backdrops)", colAmber, _ =>
        {
            ImGui.TextUnformatted(
                "Open your ReShade overlay -> Add-ons tab -> Generic Depth, and make sure the active game depth buffer is checked. " +
                "This lets studio lighting, background blur, and backdrops wrap accurately around your character.");
        });
    }

    private void DrawStepPersonalizeAndReady(
        float contentW,
        float dt,
        StudioConfig cfg,
        bool bridgeReady,
        int syncedShaders,
        int totalShaders,
        bool shadersReady,
        Action saveConfig,
        Action applyRuntimeUiSettings)
    {
        Vector4 colAccent = StudioTheme.AccentHub;
        Vector4 colGreen = StudioTheme.StatusGreen;
        Vector4 colAmber = StudioTheme.StatusAmber;

        ImGui.TextColored(colAccent, "Personalize Your Studio & Ready to Shoot!");
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + contentW);
        ImGui.TextUnformatted("Pick a theme to preview it live right now and choose how Lumia behaves in /gpose.");
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Spacing();

        // Card 1: Curated Live Theme Swatches (3x2 grid with smooth hover lift)
        DrawSectionCard(contentW, "Studio Theme (Live Preview)", colAccent, innerW =>
        {
            const float gap = 8f;
            float swatchW = MathF.Floor((innerW - gap * 2f) / 3f);
            const float swatchH = 32f;

            for (int i = 0; i < CuratedThemeIds.Length; i++)
            {
                int tid = CuratedThemeIds[i];
                if (tid < 0 || tid >= StudioTheme.Palettes.Length)
                    continue;

                var pal = StudioTheme.Palettes[tid];
                bool selected = string.IsNullOrEmpty(cfg.ActiveCustomThemeName) && cfg.UiThemeId == tid;

                if (i % 3 != 0)
                    ImGui.SameLine(0, gap);

                if (DrawThemeSwatchButton($"##wiz_theme_{tid}", pal, selected, new Vector2(swatchW, swatchH), ref _swatchHoverAnim[i], dt))
                {
                    cfg.UiThemeId = tid;
                    cfg.ActiveCustomThemeName = string.Empty;
                    StudioTheme.ApplyConfig(cfg);
                    saveConfig();
                }
            }
            ImGui.Spacing();
            ImGui.TextDisabled("23 built-in themes + custom Theme Builder are available anytime in Settings -> Display.");
        });

        ImGui.Spacing();

        // Card 2: Quick GPose & Clean UI Preferences
        DrawSectionCard(contentW, "Quick Photography Preferences", colAccent, _ =>
        {
            bool nativePreUi = cfg.EnableNativePreUi;
            if (ImGui.Checkbox("Clean Game Menus (Native Pre-UI)##wiz_preui", ref nativePreUi))
            {
                cfg.EnableNativePreUi = nativePreUi;
                if (!cfg.CompanionMode)
                    cfg.SavedAllInOneNativePreUi = nativePreUi;
                saveConfig();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Keeps FFXIV HUD, hotbars, and nameplates crisp and untinted by shaders.");

            bool autoGpose = cfg.AutoOpenInGpose;
            if (ImGui.Checkbox("Auto-Open Lumia Studio when entering /gpose##wiz_autogpose", ref autoGpose))
            {
                cfg.AutoOpenInGpose = autoGpose;
                saveConfig();
            }

            bool hideUi = cfg.HideWithGameUi;
            if (ImGui.Checkbox("Hide Studio window cleanly when pressing Scroll Lock##wiz_scrolllock", ref hideUi))
            {
                cfg.HideWithGameUi = hideUi;
                applyRuntimeUiSettings();
                saveConfig();
            }
        });

        ImGui.Spacing();

        // Compact Readiness Summary Strip
        string modeStr = cfg.CompanionMode ? "Companion Mode" : "All-in-One Studio";
        ImGui.TextDisabled("Summary:");
        ImGui.SameLine(0, 8);
        ImGui.TextColored(bridgeReady ? colGreen : colAmber, bridgeReady ? "Bridge Ready" : "Bridge Offline");
        ImGui.SameLine(0, 8);
        ImGui.TextDisabled("·");
        ImGui.SameLine(0, 8);
        ImGui.TextColored(shadersReady ? colGreen : colAmber, $"Shaders {syncedShaders}/{totalShaders}");
        ImGui.SameLine(0, 8);
        ImGui.TextDisabled("·");
        ImGui.SameLine(0, 8);
        ImGui.TextColored(colAccent, modeStr);
    }

    private void DrawFooter(
        StudioConfig cfg,
        ref bool windowStillOpen,
        Action<bool> onStartOutro)
    {
        float availW = MathF.Max(260f, ImGui.GetContentRegionAvail().X);
        float rowY = ImGui.GetCursorPosY();
        const float btnH = 28f;

        // Left button: Skip Wizard (Step 0) or Back (Steps 1-3)
        if (_step == 0)
        {
            if (ImGui.Button("Skip Wizard##wiz_skip", new Vector2(104f, btnH)))
                windowStillOpen = false;
        }
        else
        {
            if (ImGui.Button("<- Back##wiz_back", new Vector2(92f, btnH)))
                NavigateToStep(_step - 1);
        }

        // Center step indicator
        string stepText = $"Step {_step + 1} of {StepCount}  ·  /lumia setup";
        float stepTextW = ImGui.CalcTextSize(stepText).X;
        float centerX = ImGui.GetCursorStartPos().X + (availW - stepTextW) * 0.5f;
        float textY = rowY + (btnH - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.SetCursorPos(new Vector2(MathF.Max(ImGui.GetCursorStartPos().X + 114f, centerX), textY));
        ImGui.TextDisabled(stepText);

        // Right primary action(s)
        float rightEdge = ImGui.GetCursorStartPos().X + availW;
        if (_step < StepCount - 1)
        {
            const float nextW = 104f;
            ImGui.SetCursorPos(new Vector2(rightEdge - nextW, rowY));
            if (DrawPrimaryButton("Next ->##wiz_next", new Vector2(nextW, btnH)))
                NavigateToStep(_step + 1);
        }
        else
        {
            const float miniW = 92f;
            string finishLabel = cfg.CompanionMode ? "Open Composer" : "Open Studio";
            float finishW = MathF.Max(118f, ImGui.CalcTextSize(finishLabel).X + 24f);
            float startRightX = rightEdge - miniW - 6f - finishW;

            ImGui.SetCursorPos(new Vector2(startRightX, rowY));
            if (ImGui.Button("Mini Bar##wiz_mini", new Vector2(miniW, btnH)))
                onStartOutro(true);

            ImGui.SetCursorPos(new Vector2(rightEdge - finishW, rowY));
            if (DrawPrimaryButton($"{finishLabel}##wiz_finish", new Vector2(finishW, btnH)))
                onStartOutro(false);
        }
    }

    /// <summary>
    /// Opsi 1 — In-Window Spotlight Finale:
    /// Displays glowing Lumia star emblem, floating bokeh sparkles, warm "Welcome to Lumia Studio" &amp; thank-you note,
    /// and a live first-time shader warm-up progress bar synced to ReShade compilation, then fades smoothly into Studio Hub.
    /// </summary>
    private void DrawSpotlightOutro(
        float dt,
        StudioConfig cfg,
        bool bridgeReady,
        bool isCompilingShaders,
        int liveReadyShaders,
        int totalShaders,
        ref bool windowStillOpen,
        Action onOpenHub,
        Action onOpenMiniBar)
    {
        _outroElapsed += dt;

        const float minShowcaseSec = 1.85f;
        const float maxTimeoutSec = 6.00f;
        const float readyHoldSec = 0.55f;
        const float fadeOutSec = 0.22f;

        bool stillWarming = bridgeReady && (isCompilingShaders || (_outroWarmupTriggered && _outroElapsed < 0.45f));
        if (!_outroCompileDone && ((_outroElapsed >= minShowcaseSec && !stillWarming) || _outroElapsed >= maxTimeoutSec))
            _outroCompileDone = true;

        float targetProg;
        if (_outroCompileDone)
        {
            targetProg = 1.0f;
            _outroReadyElapsed += dt;
            if (_outroReadyElapsed >= readyHoldSec)
            {
                _outroFadeOut = MathF.Min(1f, _outroFadeOut + dt / fadeOutSec);
                if (_outroFadeOut >= 1f)
                {
                    _outroActive = false;
                    windowStillOpen = false;
                    if (_outroOpenMiniBar) onOpenMiniBar();
                    else onOpenHub();
                    return;
                }
            }
        }
        else
        {
            float timeRamp = 1f - MathF.Pow(1f - Math.Clamp(_outroElapsed / 2.6f, 0f, 1f), 2.1f);
            float shaderRatio = totalShaders > 0 ? Math.Clamp(liveReadyShaders / (float)totalShaders, 0f, 1f) : 0f;
            targetProg = stillWarming
                ? MathF.Min(0.94f, MathF.Max(timeRamp * 0.88f, shaderRatio * 0.92f))
                : MathF.Min(0.96f, _outroElapsed / minShowcaseSec);
        }

        _outroVisualProgress = SmoothApproach(_outroVisualProgress, targetProg, _outroCompileDone ? 14f : 7f, dt);

        Vector2 avail = ImGui.GetContentRegionAvail();
        Vector2 origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        bool light = StudioTheme.IsLightTheme;
        Vector4 accent = _outroCompileDone ? StudioTheme.StatusGreen : StudioTheme.AccentHub;

        // Floating bokeh light sparkles inside spotlight area
        ReadOnlySpan<(float X, float Y, float R, float Phase)> sparkles =
        [
            (0.16f, 0.56f, 3.2f, 0.0f),
            (0.27f, 0.28f, 2.2f, 0.5f),
            (0.76f, 0.52f, 3.6f, 0.25f),
            (0.68f, 0.24f, 2.4f, 0.85f),
            (0.45f, 0.17f, 2.6f, 0.62f),
            (0.84f, 0.36f, 2.0f, 1.15f),
        ];
        for (int i = 0; i < sparkles.Length; i++)
        {
            var sp = sparkles[i];
            float cyc = (_outroElapsed * 0.52f + sp.Phase) % 1.0f;
            float spAlpha = MathF.Sin(cyc * MathF.PI) * (light ? 0.42f : 0.55f);
            float driftY = -20f * cyc;
            Vector2 pos = new(origin.X + avail.X * sp.X, origin.Y + avail.Y * sp.Y + driftY);
            dl.AddCircleFilled(pos, sp.R + 2.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, spAlpha * 0.30f)), 12);
            dl.AddCircleFilled(pos, sp.R, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, spAlpha)), 12);
        }

        // Center Spotlight Emblem (4-point Lumia star + expanding halo pulse)
        float centerX = origin.X + avail.X * 0.5f;
        float emblemY = origin.Y + MathF.Max(78f, avail.Y * 0.26f);
        Vector2 ec = new(centerX, emblemY);

        float popT = Math.Clamp(_outroElapsed / 0.42f, 0f, 1f);
        float popScale = Math.Clamp(EaseOutBack(popT), 0.1f, 1.18f);
        float baseEmblemR = 27f * popScale;

        // Expanding outer halo ring
        float haloCycle = (_outroElapsed * 0.78f) % 1.0f;
        float haloR = baseEmblemR + 18f * EaseOutCubic(haloCycle);
        float haloA = (1f - haloCycle) * (light ? 0.42f : 0.52f);
        dl.AddCircle(ec, haloR, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, haloA)), 32, 1.8f);

        // Soft emblem medallion
        dl.AddCircleFilled(ec, baseEmblemR, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, light ? 0.16f : 0.18f)), 32);
        dl.AddCircle(ec, baseEmblemR, ImGui.ColorConvertFloat4ToU32(accent), 32, 1.9f);

        // Crisp 4-point Lumia sparkle star inside medallion
        float sr = 12.5f * popScale;
        float inner = 3.4f * popScale;
        uint starCol = ImGui.ColorConvertFloat4ToU32(accent);
        dl.AddQuadFilled(
            ec + new Vector2(0f, -sr),
            ec + new Vector2(inner, -inner),
            ec + new Vector2(0f, sr),
            ec + new Vector2(-inner, inner),
            starCol);
        dl.AddQuadFilled(
            ec + new Vector2(-sr, 0f),
            ec + new Vector2(-inner, -inner),
            ec + new Vector2(sr, 0f),
            ec + new Vector2(inner, inner),
            starCol);

        // Rise + fade text block
        float t1 = EaseOutCubic(Math.Clamp((_outroElapsed - 0.10f) / 0.34f, 0f, 1f));
        float t2 = EaseOutCubic(Math.Clamp((_outroElapsed - 0.20f) / 0.34f, 0f, 1f));

        const string welcomeTitle = "Welcome to Lumia Studio";
        Vector2 titleSz = ImGui.CalcTextSize(welcomeTitle);
        float titleY = emblemY + 46f + (1f - t1) * 10f;
        dl.AddText(
            new Vector2(centerX - titleSz.X * 0.5f, titleY),
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, t1)),
            welcomeTitle);

        string thankYou = bridgeReady
            ? "Thank you for choosing Lumia Studio! We're warming up your studio effects for the first time so everything feels smooth and instant when you start shooting."
            : "Thank you for choosing Lumia Studio! Your preferences are all set — have fun capturing magical moments in Eorzea.";

        float msgW = MathF.Min(420f, avail.X - 64f);
        float msgY = titleY + titleSz.Y + 12f + (1f - t2) * 10f;
        float fadeMul = 1f - EaseOutCubic(_outroFadeOut);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(t2 * fadeMul, 0.02f, 1f));
        ImGui.SetCursorScreenPos(new Vector2(centerX - msgW * 0.5f, msgY));
        ImGui.PushTextWrapPos(MathF.Max(120f, (centerX + msgW * 0.5f) - ImGui.GetWindowPos().X));
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.TextUnformatted(thankYou);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
        ImGui.PopStyleVar();

        // Live Warm-Up Progress Bar
        float barW = MathF.Min(330f, avail.X - 80f);
        float barX = centerX - barW * 0.5f;
        float barSectionY = MathF.Max(ImGui.GetCursorScreenPos().Y + 26f, origin.Y + avail.Y * 0.68f);

        string destLabel = _outroOpenMiniBar
            ? "Mini Bar"
            : (cfg.CompanionMode ? "Preset Composer" : "Studio Hub");
        string statusMsg = _outroCompileDone
            ? $"Ready! Opening {destLabel}..."
            : (stillWarming
                ? (liveReadyShaders > 0 ? $"Compiling Lumia shaders ({liveReadyShaders}/{totalShaders})..." : "Warming up Lumia shaders for first use...")
                : $"Preparing {destLabel}...");

        int pct = Math.Clamp((int)MathF.Round(_outroVisualProgress * 100f), 0, 100);
        string pctStr = $"{pct}%";
        Vector2 pctSz = ImGui.CalcTextSize(pctStr);

        uint statusCol = ImGui.ColorConvertFloat4ToU32(_outroCompileDone ? StudioTheme.StatusGreen : StudioTheme.ActivePalette.Text);
        dl.AddText(new Vector2(barX, barSectionY), statusCol, statusMsg);
        dl.AddText(new Vector2(barX + barW - pctSz.X, barSectionY), ImGui.ColorConvertFloat4ToU32(accent), pctStr);

        float trackY = barSectionY + ImGui.GetTextLineHeight() + 7f;
        const float trackH = 6f;
        Vector2 trackMin = new(barX, trackY);
        Vector2 trackMax = new(barX + barW, trackY + trackH);
        uint trackBg = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, light ? 0.24f : 0.26f));
        dl.AddRectFilled(trackMin, trackMax, trackBg, 3f);

        float fillW = MathF.Max(4f, barW * Math.Clamp(_outroVisualProgress, 0f, 1f));
        dl.AddRectFilled(trackMin, new Vector2(barX + fillW, trackY + trackH), ImGui.ColorConvertFloat4ToU32(accent), 3f);

        // Subtle moving light sheen along the active progress bar while warming up
        if (!_outroCompileDone && fillW > 24f)
        {
            float sheenCycle = (_outroElapsed * 0.9f) % 1.0f;
            float sx0 = barX + (fillW - 24f) * sheenCycle;
            dl.AddRectFilled(
                new Vector2(sx0, trackY),
                new Vector2(MathF.Min(barX + fillW, sx0 + 24f), trackY + trackH),
                ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, light ? 0.40f : 0.32f)),
                3f);
        }

        // Non-blocking "Continue in background ->" button below progress bar
        const string skipLbl = "Continue in background ->";
        float skipW = ImGui.CalcTextSize(skipLbl).X + 24f;
        ImGui.SetCursorScreenPos(new Vector2(centerX - skipW * 0.5f, trackY + trackH + 18f));
        if (ImGui.Button($"{skipLbl}##wiz_outro_skip", new Vector2(skipW, 26f)))
        {
            _outroActive = false;
            windowStillOpen = false;
            if (_outroOpenMiniBar) onOpenMiniBar();
            else onOpenHub();
        }
    }

    private static void DrawSectionCard(float cardW, string title, Vector4 titleAccent, Action<float> drawContent)
    {
        float availW = MathF.Max(220f, cardW);
        const float padX = 12f;
        const float padY = 10f;
        float innerW = MathF.Max(160f, availW - padX * 2f);
        Vector2 startScreen = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(startScreen + new Vector2(padX, padY));
        ImGui.BeginGroup();
        float wrapLocalX = (startScreen.X + availW - padX) - ImGui.GetWindowPos().X;
        ImGui.PushTextWrapPos(MathF.Max(80f, wrapLocalX));

        ImGui.TextColored(titleAccent, title);
        ImGui.Spacing();
        drawContent(innerW);

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        float contentMaxY = ImGui.GetItemRectMax().Y;
        Vector2 cardMax = new(startScreen.X + availW, MathF.Max(startScreen.Y + padY * 2f + 18f, contentMaxY + padY));

        dl.ChannelsSetCurrent(0);
        StudioTheme.DrawGlassCardBackground(dl, startScreen, cardMax, titleAccent, 8f, active: false, hovered: false);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(startScreen.X, cardMax.Y));
        ImGui.Dummy(new Vector2(availW, 2f));
    }

    private static void DrawInnerDivider(float innerW)
    {
        Vector2 p = ImGui.GetCursorScreenPos();
        float y = p.Y + 3f;
        uint col = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.24f));
        ImGui.GetWindowDrawList().AddLine(new Vector2(p.X, y), new Vector2(p.X + innerW, y), col, 1f);
        ImGui.Dummy(new Vector2(innerW, 7f));
    }

    private static void DrawStatusRow(string label, string subtitle, string badgeText, Vector4 badgeCol, float rowWidth)
    {
        Vector2 rowOrigin = ImGui.GetCursorScreenPos();
        float badgeW = ImGui.CalcTextSize(badgeText).X + 16f;
        float textMaxW = MathF.Max(120f, rowWidth - badgeW - 12f);

        ImGui.TextUnformatted(StudioTheme.TruncateTextWithEllipsis(label, textMaxW));
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextUnformatted(StudioTheme.TruncateTextWithEllipsis(subtitle, textMaxW));
        ImGui.PopStyleColor();
        float afterY = ImGui.GetCursorScreenPos().Y;

        float pillH = 20f;
        float pillY = rowOrigin.Y + MathF.Max(0f, ((afterY - rowOrigin.Y) - pillH) * 0.5f);
        ImGui.SetCursorScreenPos(new Vector2(rowOrigin.X + rowWidth - badgeW, pillY));
        StudioTheme.DrawVersionPill(badgeText, badgeCol);

        ImGui.SetCursorScreenPos(new Vector2(rowOrigin.X, afterY + 2f));
        ImGui.Dummy(new Vector2(rowWidth, 1f));
    }

    private static bool DrawModeSelectionCard(
        string id,
        string title,
        string tag,
        Vector4 tagCol,
        string description,
        bool selected,
        Vector4 accent,
        Vector2 size,
        ref float hoverAnim,
        float selectAnim,
        float dt)
    {
        Vector2 baseP0 = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        hoverAnim = SmoothApproach(hoverAnim, hov ? 1f : 0f, 14f, dt);

        // Gentle upward hover lift (-1.5px) + animated border glow
        float liftY = -1.5f * hoverAnim;
        Vector2 p0 = baseP0 + new Vector2(0f, liftY);
        Vector2 p1 = p0 + size;

        StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 8f, active: selected, hovered: hov);

        float borderStrength = MathF.Max(selectAnim, hoverAnim * 0.65f);
        if (borderStrength > 0.02f)
        {
            uint bdCol = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, Math.Clamp(borderStrength, 0f, 1f)));
            dl.AddRect(p0, p1, bdCol, 8f, ImDrawFlags.None, 1.1f + 0.7f * selectAnim);
        }

        // Card content rendered cleanly with cursor positioning
        ImGui.SetCursorScreenPos(p0 + new Vector2(12f, 10f));
        ImGui.BeginGroup();

        ImGui.TextColored(selected ? accent : StudioTheme.ActivePalette.Text, title);
        float tagW = ImGui.CalcTextSize(tag).X + 14f;
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(new Vector2(p1.X - tagW - 10f, p0.Y + 8f));
        StudioTheme.DrawVersionPill(tag, tagCol);

        ImGui.SetCursorScreenPos(p0 + new Vector2(12f, 36f));
        ImGui.PushTextWrapPos(MathF.Max(80f, (p1.X - ImGui.GetWindowPos().X) - 12f));
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextSecondary);
        ImGui.TextUnformatted(description);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();

        // Bottom radio indicator with spring pop dot
        float radioY = p1.Y - 24f;
        Vector2 rc = new(p0.X + 18f, radioY + 6f);
        uint rCol = ImGui.ColorConvertFloat4ToU32(selected ? accent : StudioTheme.UiTextMuted);
        dl.AddCircle(rc, 5.5f, rCol, 16, 1.4f);
        if (selectAnim > 0.02f)
        {
            float dotR = 3.1f * Math.Clamp(EaseOutBack(selectAnim), 0f, 1.25f);
            dl.AddCircleFilled(rc, dotR, rCol, 12);
        }

        dl.AddText(new Vector2(rc.X + 11f, radioY - 1f), rCol, selected ? "Selected" : "Click to select");

        ImGui.EndGroup();

        // Restore cursor to bottom-left of card slot
        ImGui.SetCursorScreenPos(baseP0);
        ImGui.Dummy(size);
        return clicked;
    }

    private static bool DrawThemeSwatchButton(
        string id,
        StudioTheme.StudioPalette pal,
        bool selected,
        Vector2 size,
        ref float hoverAnim,
        float dt)
    {
        Vector2 baseP0 = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        hoverAnim = SmoothApproach(hoverAnim, hov ? 1f : 0f, 14f, dt);

        Vector2 p0 = baseP0 + new Vector2(0f, -1.2f * hoverAnim);
        Vector2 p1 = p0 + size;

        Vector4 accent = StudioTheme.AccentHub;
        StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 6f, active: selected, hovered: hov);
        if (selected || hoverAnim > 0.05f)
        {
            float a = selected ? 1.0f : hoverAnim * 0.65f;
            dl.AddRect(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, a)), 6f, ImDrawFlags.None, selected ? 1.6f : 1.1f);
        }

        // Two-tone swatch circle (WinBg + AccentHub dot)
        Vector2 sc = new(p0.X + 16f, p0.Y + size.Y * 0.5f);
        float swatchR = 8.5f + 0.6f * hoverAnim;
        dl.AddCircleFilled(sc, swatchR, ImGui.ColorConvertFloat4ToU32(new Vector4(pal.WinBg.X, pal.WinBg.Y, pal.WinBg.Z, 1f)), 16);
        dl.AddCircle(sc, swatchR, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 16, 1.5f);
        dl.AddCircleFilled(sc, 3.2f, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 12);

        float textMaxW = MathF.Max(40f, size.X - 36f);
        string label = StudioTheme.TruncateTextWithEllipsis(pal.Name, textMaxW);
        Vector2 tsz = ImGui.CalcTextSize(label);
        uint txtCol = ImGui.ColorConvertFloat4ToU32(selected ? accent : StudioTheme.ActivePalette.Text);
        dl.AddText(new Vector2(p0.X + 30f, p0.Y + (size.Y - tsz.Y) * 0.5f), txtCol, label);

        return clicked;
    }

    private static bool DrawPrimaryButton(string label, Vector2 size)
    {
        Vector4 acc = StudioTheme.AccentHub;
        bool light = StudioTheme.IsLightTheme;
        Vector4 bg = light ? acc : new Vector4(acc.X * 0.78f, acc.Y * 0.78f, acc.Z * 0.88f, 0.96f);
        Vector4 bgHov = new(MathF.Min(1f, bg.X * 1.12f), MathF.Min(1f, bg.Y * 1.12f), MathF.Min(1f, bg.Z * 1.12f), 1.0f);
        Vector4 bgAct = new(bg.X * 0.86f, bg.Y * 0.86f, bg.Z * 0.86f, 1.0f);
        Vector4 txt = light ? Vector4.One : new Vector4(0.05f, 0.07f, 0.10f, 1.0f);

        ImGui.PushStyleColor(ImGuiCol.Button, bg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, bgHov);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, bgAct);
        ImGui.PushStyleColor(ImGuiCol.Text, txt);
        bool clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }
}
