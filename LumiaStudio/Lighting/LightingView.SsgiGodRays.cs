using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class LightingView
{
    // ========================================================================
    //  TAB 4 — LIVE-FOV & MOTION-AWARE SSGI / AO ENGINE (CHANNEL 4)
    // ========================================================================
    private void DrawSsgiTab()
    {
        var s = _ssgi.Settings;
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        bool steady = _cam.CameraMotionDelta < 0.04f;
        ImGui.TextColored(steady ? StudioTheme.StatusGreen : StudioTheme.StatusAmber,
            $"Live FOV: {_cam.FovDeg:F1}°  |  Camera: {(steady ? "Steady (Clean Accumulation)" : "Moving (Anti-Ghosting Active)")}");

        int qm = s.QualityMode;
        if (ImGui.Combo("Quality Mode", ref qm, SsgiQualityModes, SsgiQualityModes.Length)) { PushUndo(); s.QualityMode = qm; }

        ImGui.Dummy(new Vector2(0f, 3f));
        Vector2 gBtn = new(30f, 24f);
        float gBaseX = ImGui.GetCursorPosX();
        float gRowY  = ImGui.GetCursorPosY();
        float gTextY = gRowY + MathF.Max(0f, (gBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        float gRightX = gBaseX + ImGui.GetContentRegionAvail().X;

        bool gManual = s.QualityMode == 1;
        bool gFast   = gManual && s.SliceCount <= 3;
        bool gBal    = gManual && s.SliceCount == 4;
        bool gUlt    = gManual && s.SliceCount >= 5;

        ImGui.SetCursorPos(new Vector2(gBaseX, gTextY));
        ImGui.TextDisabled("Quick Preset:");

        ImGui.SameLine(); ImGui.SetCursorPos(new Vector2(gBaseX + 92f, gRowY));
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_fast", 0, gFast, gBtn,
            "SSGI Preset: Fast Gameplay\n3 Slices x 6 Steps, high anti-ghosting — smooth FPS."))
        { PushUndo(); _ssgi.ApplyQualityPreset(0); }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gRowY);
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_bal", 1, gBal, gBtn,
            "SSGI Preset: Balanced\n4 Slices x 8 Steps — clean everyday GI & AO."))
        { PushUndo(); _ssgi.ApplyQualityPreset(1); }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gRowY);
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_ult", 2, gUlt, gBtn,
            "SSGI Preset: Ultra GPose\n6 Slices x 12 Steps — cinema-grade multi-bounce GI."))
        { PushUndo(); _ssgi.ApplyQualityPreset(2); }

        ImGui.SameLine(0, 10); ImGui.SetCursorPosY(gTextY);
        ImGui.TextDisabled(!gManual ? "Auto" : (gUlt ? "Ultra GPose" : (gFast ? "Fast Gameplay" : "Balanced")));

        ImGui.SameLine(0, 8);
        float gRstX = MathF.Max(ImGui.GetCursorPosX(), gRightX - gBtn.X);
        ImGui.SetCursorPos(new Vector2(gRstX, gRowY));
        if (StudioIconButtons.DrawToolResetButton("##ssgi_rst", gBtn, "Reset SSGI & AO to Defaults (Undoable)"))
        { PushUndo(); _ssgi.ResetDefaults(); }

        ImGui.SetCursorPos(new Vector2(gBaseX, gRowY + gBtn.Y + 6f));
        ImGui.Separator();

        if (StudioTheme.GlassCollapsingHeader("Global Illumination (Indirect Bounce)", StudioTheme.AccentLighting, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = s.GIIntensity;
            if (SliderWithUndo("GI Bounce Intensity", ref v, 0f, 4.0f, "%.2f", 1.35f)) s.GIIntensity = v;
            v = s.GISaturation;
            if (SliderWithUndo("GI Bounce Saturation", ref v, 0f, 2.0f, "%.2f", 1.15f)) s.GISaturation = v;
            v = s.SkyBounceIntensity;
            if (SliderWithUndo("Sky Ambient Bounce", ref v, 0f, 1.5f, "%.2f", 0.30f)) s.SkyBounceIntensity = v;
            v = s.EmissiveBoost;
            if (SliderWithUndo("Emissive / Lamp Boost", ref v, 0f, 3.0f, "%.2f", 0.85f)) s.EmissiveBoost = v;
            v = s.HighlightClamp;
            if (SliderWithUndo("Anti-Firefly Clamp", ref v, 0.5f, 8.0f, "%.1f", 3.0f)) s.HighlightClamp = v;
        }

        if (StudioTheme.GlassCollapsingHeader("Ambient Occlusion (Contact Shadows)", StudioTheme.AccentLighting, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = s.AOIntensity;
            if (SliderWithUndo("AO Intensity", ref v, 0f, 2.5f, "%.2f", 0.85f)) s.AOIntensity = v;
            v = s.AOPower;
            if (SliderWithUndo("AO Contrast (Power)", ref v, 0.5f, 3.0f, "%.2f", 1.20f)) s.AOPower = v;
            v = s.MultiBounceAOStrength;
            if (SliderWithUndo("Multi-Bounce AO Color", ref v, 0f, 1.0f, "%.2f", 0.75f)) s.MultiBounceAOStrength = v;
        }

        if (StudioTheme.GlassCollapsingHeader("Ray & 3D Geometry Physics", StudioTheme.AccentLighting))
        {
            bool syncFov = s.SyncLiveCameraFov;
            if (ImGui.Checkbox("Sync 3D Projection to Live Camera FOV", ref syncFov)) { PushUndo(); s.SyncLiveCameraFov = syncFov; }
            if (!s.SyncLiveCameraFov)
            {
                float mfov = s.ManualFovDeg;
                if (SliderWithUndo("Manual Vertical FOV", ref mfov, 20f, 110f, "%.0f°", 60f)) s.ManualFovDeg = mfov;
            }

            float v = s.RayRadius;
            if (SliderWithUndo("GI Ray Radius (m)", ref v, 0.5f, 15.0f, "%.1f m", 4.5f)) s.RayRadius = v;
            v = s.AORadius;
            if (SliderWithUndo("AO Contact Radius (m)", ref v, 0.1f, 5.0f, "%.2f m", 0.75f)) s.AORadius = v;
            v = s.MaxScreenRadius;
            if (SliderWithUndo("Max Screen Radius", ref v, 0.05f, 0.50f, "%.3f", 0.24f)) s.MaxScreenRadius = v;

            ImGui.BeginDisabled(s.QualityMode == 0);
            int sl = s.SliceCount;
            if (SliderIntWithUndo("Slice Directions", ref sl, 2, 8)) s.SliceCount = sl;
            int st = s.StepsPerDirection;
            if (SliderIntWithUndo("Steps Per Direction", ref st, 4, 16)) s.StepsPerDirection = st;
            ImGui.EndDisabled();

            v = s.Thickness;
            if (SliderWithUndo("Surface Thickness", ref v, 0.05f, 1.0f, "%.2f", 0.45f)) s.Thickness = v;
            v = s.NormalBias;
            if (SliderWithUndo("Normal Offset Bias", ref v, 0.0f, 0.25f, "%.3f", 0.035f)) s.NormalBias = v;
        }

        if (StudioTheme.GlassCollapsingHeader("Motion-Aware Temporal & Spatial Denoise", StudioTheme.AccentLighting))
        {
            bool enT = s.EnableTemporal;
            if (ImGui.Checkbox("Enable SVGF-Lite Temporal", ref enT)) { PushUndo(); s.EnableTemporal = enT; }
            ImGui.SameLine();
            bool mot = s.UseCameraMotionRejection;
            if (ImGui.Checkbox("3D Motion Anti-Ghost", ref mot)) { PushUndo(); s.UseCameraMotionRejection = mot; }

            float v = s.TemporalStrength;
            if (SliderWithUndo("Temporal Strength", ref v, 0f, 0.97f, "%.2f", 0.90f)) s.TemporalStrength = v;
            v = s.AntiGhosting;
            if (SliderWithUndo("Anti-Ghosting Strictness", ref v, 0f, 1.0f, "%.2f", 0.55f)) s.AntiGhosting = v;
            v = s.DenoiseRadius;
            if (SliderWithUndo("Bilateral Denoise Radius", ref v, 0f, 4.0f, "%.2f", 1.75f)) s.DenoiseRadius = v;
            v = s.EdgeSharpness;
            if (SliderWithUndo("Depth Edge Sharpness", ref v, 1f, 100f, "%.0f", 35.0f)) s.EdgeSharpness = v;
            v = s.HighlightProtection;
            if (SliderWithUndo("Highlight Protection", ref v, 0f, 1.0f, "%.2f", 0.55f)) s.HighlightProtection = v;
            v = s.FadeOutStart;
            if (SliderWithUndo("Distance Fade Start", ref v, 0f, 1.0f, "%.2f", 0.45f)) s.FadeOutStart = v;
            v = s.FadeOutEnd;
            if (SliderWithUndo("Distance Fade End (Sky)", ref v, 0.05f, 1.0f, "%.2f", 0.96f)) s.FadeOutEnd = v;
        }

        if (StudioTheme.GlassCollapsingHeader("SSGI Debug & Split Preview", StudioTheme.AccentLighting))
        {
            int dbg = _ssgi.DebugView;
            if (ImGui.Combo("View Mode", ref dbg, SsgiDebugViews, SsgiDebugViews.Length)) _ssgi.DebugView = dbg;
            if (_ssgi.DebugView == 5)
            {
                float sp = _ssgi.SplitPos;
                if (ImGui.SliderFloat("Split Line", ref sp, 0f, 1f, "%.2f")) _ssgi.SplitPos = sp;
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 4 — VOLUMETRIC GODRAYS (3D TRACKED + MOOD PRESETS)
    // ========================================================================
    private void DrawGodRaysTab(ShaderConnectionStatus godRaysStatus, bool godRaysHasUniforms)
    {
        var s = _godRays.Settings;
        Vector4 hdrGold  = StudioTheme.IsLightTheme ? new(0.761f, 0.455f, 0.000f, 1f) : new(1.00f, 0.84f, 0.42f, 1f);
        Vector4 hdrMint  = StudioTheme.StatusGreen;
        Vector4 hdrCyan  = StudioTheme.AccentSettings;
        Vector4 warnCol  = StudioTheme.StatusAmber;
        Vector4 errCol   = StudioTheme.StatusRed;

        // Live Diagnostic Guard Banner
        if (godRaysStatus == ShaderConnectionStatus.BridgeNotInstalled)
        {
            ImGui.TextColored(errCol, "● Channel 5 (GodRays) not found on active Bridge (update Bridge to v1.3.0 / remove old game\\ addon).");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ReshadeEffectsOff)
        {
            ImGui.TextColored(warnCol, "● ReShade Global Effects are OFF — click 'Enable All' in the top status bar.");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ShaderNotInstalled)
        {
            ImGui.TextColored(errCol, "● Lumia_GodRays.fx is not loaded in ReShade — install via Settings & click Reload in ReShade.");
            ImGui.Spacing();
        }
        else if (!godRaysHasUniforms)
        {
            ImGui.TextColored(warnCol, "● Old standalone Lumia_GodRays.fx active (missing Bridge uniforms) — Update Shaders in Settings & Reload ReShade!");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ShaderDisabled)
        {
            ImGui.TextColored(warnCol, "● GodRays technique is disabled in ReShade — click the amber 'Rays: OFF' pill above to enable.");
            ImGui.Spacing();
        }
        else if (!_godRays.Enabled)
        {
            ImGui.TextColored(warnCol, "● GodRays module is OFF — click the sunburst icon at the top to activate.");
            ImGui.Spacing();
        }
        else if (_godRays.GposeOnly && !_clientState.IsGPosing)
        {
            ImGui.TextColored(warnCol, "● GodRays is in STANDBY (GPose Only) — enter /gpose or uncheck 'GodRays GPose-Only' below.");
            ImGui.Spacing();
        }

        // Top controls: GPose-Only + Debug View
        bool grGpose = _godRays.GposeOnly;
        if (ImGui.Checkbox("GodRays GPose-Only", ref grGpose))
            _godRays.GposeOnly = grGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict GodRays to GPose only (0% GPU cost in Gameplay).\nUncheck to run volumetric rays in Gameplay too.");

        ImGui.SameLine(0, 14);
        ImGui.SetNextItemWidth(160f);
        int dbg = _godRays.DebugView;
        if (ImGui.Combo("Debug View##gr", ref dbg, GodRaysDebugViews, GodRaysDebugViews.Length))
            _godRays.DebugView = dbg;

        // Live 3D Tracking Telemetry Pill
        float fadePct = Math.Clamp(_godRays.EffectiveFade, 0f, 1f) * 100f;
        Vector4 trackCol = fadePct > 5f ? hdrMint : warnCol;
        ImGui.TextColored(trackCol,
            $"Tracking: {_godRays.TrackingLabel}  |  UV ({_godRays.EffectiveUV.X:F2}, {_godRays.EffectiveUV.Y:F2})  |  Fade {fadePct:F0}%");

        ImGui.Spacing();

        // Quick Mood Presets + Reset (Unified Equal-Width Pill Row)
        ImGui.TextDisabled("Mood Presets:");
        float moodAvailW = MathF.Max(220f, ImGui.GetContentRegionAvail().X);
        const float moodGap = 4f;
        float moodPillW = MathF.Max(48f, MathF.Floor((moodAvailW - moodGap * 4f) / 5f));
        string[] moodNames = ["Golden Sun", "Cathedral", "Misty Back", "Cyber Neon"];
        string[] moodTips =
        [
            "Golden Sunbeam — Warm golden hour volumetric rays",
            "Cathedral — Crisp high-contrast temple light shafts",
            "Misty Backlight — Dreamy diffused backlit atmosphere",
            "Cyber Neon — Saturated cool-magenta neon shafts",
        ];
        for (int i = 0; i < moodNames.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, moodGap);
            if (StudioTheme.DrawOptionPill($"##gr_mood_{i}", moodNames[i], new Vector2(moodPillW, 24f), false, hdrGold, moodTips[i]))
            {
                PushUndo();
                _godRays.ApplyMoodPreset(i);
            }
        }
        ImGui.SameLine(0, moodGap);
        if (StudioTheme.DrawOptionPill("##gr_rst", "Reset", new Vector2(moodAvailW - moodPillW * 4f - moodGap * 4f, 24f), false, hdrGold, "Reset GodRays settings to defaults."))
        {
            PushUndo();
            _godRays.ResetDefaults();
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(MathF.Max(150f, ImGui.GetContentRegionAvail().X - 185f));

        // 1. Light Source & Ray Direction
        if (StudioTheme.GlassCollapsingHeader("Light Source & Ray Direction", hdrGold, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            int mode = Math.Clamp(s.SourceMode, 0, GodRaysSourceModes.Length - 1);
            if (ImGui.Combo("Source Mode##gr", ref mode, GodRaysSourceModes, GodRaysSourceModes.Length))
            {
                PushUndo();
                s.SourceMode = mode;
                if (mode == 2 && !s.HasWorldPos && _cam.HasCamera)
                {
                    s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                    s.HasWorldPos = true;
                }
            }

            ImGui.Spacing();

            ResolveGodRaysPortraitState(out int grRotMode, out bool grVertActive);

            if (s.SourceMode == 0)
            {
                // Mode 0: Interactive Compass Direction Dial + Quick Angle Buttons + Angle Slider
                DrawGodRaysAngleDial(s, hdrGold, grRotMode);

                ImGui.SameLine(0, 12);
                ImGui.BeginGroup();
                ImGui.TextDisabled(grRotMode != 0 ? "Quick Incoming Direction (Portrait):" : "Quick Incoming Direction:");
                (string Label, float Deg)[] quickAngles =
                [
                    ("Top-Left",  315f),
                    ("Top",         0f),
                    ("Top-Right",  45f),
                    ("Left",      270f),
                    ("Right",      90f),
                    ("Bot-Left",  225f),
                ];
                float curPortraitDeg = GodRaysState.BufferAngleToPortraitAngle(s.RayAngleDeg, grRotMode);
                float dirGridW = MathF.Max(186f, MathF.Min(256f, ImGui.GetContentRegionAvail().X - 4f));
                const float dirGap = 4f;
                float dirPillW = MathF.Floor((dirGridW - dirGap * 2f) / 3f);
                for (int i = 0; i < quickAngles.Length; i++)
                {
                    if (i % 3 != 0) ImGui.SameLine(0, dirGap);
                    float diff = MathF.Abs(((curPortraitDeg - quickAngles[i].Deg + 540f) % 360f) - 180f);
                    bool isAct = diff < 8f;
                    if (StudioTheme.DrawOptionPill($"##gr_ang_{i}", quickAngles[i].Label, new Vector2(dirPillW, 22f), isAct, hdrGold))
                    {
                        PushUndo();
                        s.RayAngleDeg = GodRaysState.PortraitAngleToBufferAngle(quickAngles[i].Deg, grRotMode);
                    }
                }
                ImGui.Spacing();
                ImGui.TextDisabled("Shafts fall parallel from the sun dot");
                ImGui.TextDisabled(grRotMode != 0
                    ? "Auto-aligned with 90° Portrait camera."
                    : "direction across the whole scene.");
                ImGui.EndGroup();

                ImGui.Spacing();
                float dispAng = GodRaysState.BufferAngleToPortraitAngle(s.RayAngleDeg, grRotMode);
                if (SliderWithUndo("Incoming Angle##gr", ref dispAng, 0f, 360f, "%.0f°", 315f))
                    s.RayAngleDeg = GodRaysState.PortraitAngleToBufferAngle(dispAng, grRotMode);
            }
            else if (s.SourceMode == 1)
            {
                // Mode 1: Interactive 2D Screen Position Pad + Viewport Drag Toggle + XY Sliders
                DrawGodRays2DPad(s, hdrGold, grRotMode);

                ImGui.SameLine(0, 12);
                ImGui.BeginGroup();
                bool vpHandle = s.ShowViewportHandle;
                if (ImGui.Checkbox("Drag Handle on Screen##gr", ref vpHandle))
                {
                    PushUndo();
                    s.ShowViewportHandle = vpHandle;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(grVertActive && grRotMode != 0
                        ? "Shows a draggable sun handle directly on the upright Vertical Previewer portrait.\nAutomatically hidden in Photo Mode."
                        : "Shows a draggable sun handle right on the game viewport while this tab is open.\nAutomatically hidden in Photo Mode.");

                void SetQuickPortraitUv(float u, float v)
                {
                    PushUndo();
                    Vector2 buf = GodRaysState.PortraitUvToBufferUv(new Vector2(u, v), grRotMode);
                    s.LightPosX = buf.X;
                    s.LightPosY = buf.Y;
                }

                float padGridW = MathF.Max(186f, MathF.Min(256f, ImGui.GetContentRegionAvail().X - 4f));
                const float padGap = 4f;
                float padW3 = MathF.Floor((padGridW - padGap * 2f) / 3f);
                float padW2 = MathF.Floor((padGridW - padGap) * 0.5f);

                if (StudioTheme.DrawOptionPill("##gr2d_tl", "Top-Left", new Vector2(padW3, 22f), false, hdrGold)) SetQuickPortraitUv(0.15f, 0.12f);
                ImGui.SameLine(0, padGap);
                if (StudioTheme.DrawOptionPill("##gr2d_t", "Top", new Vector2(padW3, 22f), false, hdrGold)) SetQuickPortraitUv(0.50f, 0.10f);
                ImGui.SameLine(0, padGap);
                if (StudioTheme.DrawOptionPill("##gr2d_tr", "Top-Right", new Vector2(padGridW - padW3 * 2f - padGap * 2f, 22f), false, hdrGold)) SetQuickPortraitUv(0.85f, 0.12f);

                if (StudioTheme.DrawOptionPill("##gr2d_c", "Center", new Vector2(padW2, 22f), false, hdrGold)) SetQuickPortraitUv(0.50f, 0.48f);
                ImGui.SameLine(0, padGap);
                if (StudioTheme.DrawOptionPill("##gr2d_ot", "Off-Top", new Vector2(padGridW - padW2 - padGap, 22f), false, hdrGold)) SetQuickPortraitUv(0.50f, -0.20f);
                ImGui.Spacing();
                ImGui.TextDisabled(grRotMode != 0 ? "Portrait mode auto-aligned." : "Inner box = visible screen.");
                ImGui.TextDisabled("Outer margin = off-screen sun.");
                ImGui.EndGroup();

                ImGui.Spacing();
                Vector2 dispUv = GodRaysState.BufferUvToPortraitUv(new Vector2(s.LightPosX, s.LightPosY), grRotMode);
                float px = dispUv.X;
                float py = dispUv.Y;
                bool xyChanged = false;
                if (SliderWithUndo("Source X##gr", ref px, -0.50f, 1.50f, "%.3f", 0.50f)) xyChanged = true;
                if (SliderWithUndo("Source Y##gr", ref py, -0.50f, 1.50f, "%.3f", 0.15f)) xyChanged = true;
                if (xyChanged)
                {
                    Vector2 buf = GodRaysState.PortraitUvToBufferUv(new Vector2(px, py), grRotMode);
                    s.LightPosX = Math.Clamp(buf.X, -0.50f, 1.50f);
                    s.LightPosY = Math.Clamp(buf.Y, -0.50f, 1.50f);
                }
            }
            else if (s.SourceMode == 2)
            {
                // Mode 2: 3D World Source with real 3D ImGuizmo Move handle in viewport!
                bool vpGizmo = s.ShowViewportHandle;
                if (ImGui.Checkbox("Show 3D Move Gizmo in Viewport##gr", ref vpGizmo))
                {
                    PushUndo();
                    s.ShowViewportHandle = vpGizmo;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Displays a 3D XYZ Move gizmo in the viewport so you can drag the sun point directly in 3D space.\nAutomatically hidden in Photo Mode or when leaving the GodRays tab.");

                if (ImGui.Button("Above Subject##gr"))
                {
                    if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out _))
                    {
                        PushUndo();
                        s.WorldPos = cPos + new Vector3(0f, 3.0f, 0f);
                        s.HasWorldPos = true;
                    }
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Behind Subject##gr"))
                {
                    if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out _))
                    {
                        PushUndo();
                        s.WorldPos = cPos + _cam.CamForward * 3.5f + new Vector3(0f, 1.4f, 0f);
                        s.HasWorldPos = true;
                    }
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Camera Look##gr") && _cam.HasCamera)
                {
                    PushUndo();
                    s.WorldPos = _cam.CamLookAt + new Vector3(0f, 1.6f, 0f);
                    s.HasWorldPos = true;
                }

                Vector3 wp = s.WorldPos;
                if (DragFloat3WithUndo("3D World Pos##gr", ref wp, 0.05f))
                {
                    s.WorldPos = wp;
                    s.HasWorldPos = true;
                }
            }
            else
            {
                // Mode 3: Link Studio Light
                if (_studio.Lights.Count == 0)
                {
                    ImGui.TextDisabled("No Studio Lights in scene — falling back to Screen 2D UV.");
                }
                else
                {
                    int idx = Math.Clamp(s.LinkedLightIndex, 0, _studio.Lights.Count - 1);
                    string[] lightNames = new string[_studio.Lights.Count];
                    for (int i = 0; i < _studio.Lights.Count; i++)
                    {
                        var l = _studio.Lights[i];
                        string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                        lightNames[i] = $"#{i + 1} [{badge}] {l.Name}";
                    }
                    if (ImGui.Combo("Linked Light##gr", ref idx, lightNames, lightNames.Length))
                    {
                        PushUndo();
                        s.LinkedLightIndex = idx;
                    }
                }
            }

            if (s.SourceMode == 2 || s.SourceMode == 3)
            {
                bool autoFade = s.AutoFadeOffScreen;
                if (ImGui.Checkbox("Auto-Fade Off-Screen / Behind Camera##gr", ref autoFade))
                {
                    PushUndo();
                    s.AutoFadeOffScreen = autoFade;
                }
                ImGui.SameLine(0, 12);
            }

            bool showCross = s.ShowLightPos;
            if (ImGui.Checkbox("Show Overlay Guide (Crosshair / Radius)##gr", ref showCross))
            {
                PushUndo();
                s.ShowLightPos = showCross;
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 2. Volumetric Shafts & Color (Core Sliders)
        if (StudioTheme.GlassCollapsingHeader("Volumetric Shafts & Color", hdrMint, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            float v = s.Intensity;
            if (SliderWithUndo("Intensity##gr", ref v, 0.00f, 5.00f, "%.2f", 1.20f)) s.Intensity = v;
            v = s.Density;
            if (SliderWithUndo("Ray Length (Density)##gr", ref v, 0.10f, 1.50f, "%.2f", 0.90f)) s.Density = v;
            v = s.Decay;
            if (SliderWithUndo("Ray Decay##gr", ref v, 0.850f, 1.000f, "%.3f", 0.965f)) s.Decay = v;
            v = s.SourceRadius;
            if (SliderWithUndo("Source Radius##gr", ref v, 0.05f, 2.00f, "%.2f", 0.85f)) s.SourceRadius = v;
            v = s.Falloff;
            if (SliderWithUndo("Distance Falloff##gr", ref v, 0.00f, 3.00f, "%.2f", 0.60f)) s.Falloff = v;
            v = s.Threshold;
            if (SliderWithUndo("Brightness Threshold##gr", ref v, 0.00f, 1.00f, "%.3f", 0.70f)) s.Threshold = v;
            v = s.Softness;
            if (SliderWithUndo("Threshold Softness##gr", ref v, 0.01f, 0.50f, "%.3f", 0.20f)) s.Softness = v;

            Vector3 tint = s.RayTint;
            if (ColorEdit3WithUndo("Ray Color Tint##gr", ref tint)) s.RayTint = tint;
            v = s.CoreGradient;
            if (SliderWithUndo("Core Color Gradient##gr", ref v, 0.00f, 1.00f, "%.2f", 0.25f)) s.CoreGradient = v;

            bool useDepth = s.UseDepth;
            if (ImGui.Checkbox("Use Depth Mask (Sky / Horizon Only)##gr", ref useDepth))
            {
                PushUndo();
                s.UseDepth = useDepth;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("OFF (Recommended indoors/studio): Any bright pixel or light casts shafts.\nON (Outdoors): Restricts emission strictly to sky/far depth & enables foreground occlusion.");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 3. Depth-Aware Atmospheric Mist / Haze (Opsi 1 — Preset Pills + Depth Fog Controls)
        if (StudioTheme.GlassCollapsingHeader("Depth-Aware Atmospheric Mist", hdrGold, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            float availW = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
            const float gap = 5f;
            float pillW = MathF.Max(46f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] mistNames = ["Off", "Morning", "Golden", "Gothic"];
            string[] mistTips =
            [
                "Off — Zero-cost atmospheric mist bypass.",
                "Morning Mist — Crisp cool silver-blue depth fog (great for Misty Pine & Spring Rain).",
                "Golden Haze — Warm backlit sunset/sunrise aerial haze with Mie sun scatter.",
                "Gothic Fog — Dense atmospheric violet-slate mist for dramatic darkroom/cathedral portraits.",
            ];
            (float den, float startM, float rangeM, float hFade, float skyProt, float scatter, Vector3 tint)[] mistPresets =
            [
                (0.00f, 4.0f, 28.0f, 0.35f, 0.45f, 0.35f, new Vector3(0.76f, 0.84f, 0.94f)),
                (0.42f, 5.0f, 32.0f, 0.40f, 0.50f, 0.30f, new Vector3(0.76f, 0.86f, 0.96f)),
                (0.36f, 4.0f, 26.0f, 0.30f, 0.40f, 0.72f, new Vector3(0.98f, 0.82f, 0.62f)),
                (0.65f, 3.0f, 18.0f, 0.55f, 0.35f, 0.25f, new Vector3(0.36f, 0.34f, 0.48f)),
            ];

            int activeMist = -1;
            if (s.MistDensity <= 0.005f)
            {
                activeMist = 0;
            }
            else
            {
                for (int i = 1; i < mistPresets.Length; i++)
                {
                    var mp = mistPresets[i];
                    if (MathF.Abs(s.MistDensity - mp.den) < 0.05f &&
                        MathF.Abs(s.MistStartMeters - mp.startM) < 1.0f &&
                        Vector3.Distance(s.MistTint, mp.tint) < 0.08f)
                    {
                        activeMist = i;
                        break;
                    }
                }
            }

            for (int i = 0; i < mistNames.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                bool isActive = (activeMist == i);
                if (StudioTheme.DrawOptionPill($"##gr_mist_p_{i}", mistNames[i], new Vector2(pillW, 24f), isActive, hdrGold, mistTips[i]))
                {
                    PushUndo();
                    var mp = mistPresets[i];
                    s.MistDensity = mp.den;
                    s.MistStartMeters = mp.startM;
                    s.MistRangeMeters = mp.rangeM;
                    s.MistHeightFade = mp.hFade;
                    s.MistSkyProtect = mp.skyProt;
                    s.MistSunScatter = mp.scatter;
                    s.MistTint = mp.tint;
                }
            }

            ImGui.Spacing();

            float mv = s.MistDensity;
            if (SliderWithUndo("Mist Density##gr_m", ref mv, 0.00f, 1.00f, "%.2f", 0.00f)) s.MistDensity = mv;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Depth-aware exponential atmospheric haze. Works even when GodRays Intensity is 0.");

            ImGui.BeginDisabled(s.MistDensity <= 0.005f);
            mv = s.MistStartMeters;
            if (SliderWithUndo("Start Distance##gr_m", ref mv, 0.0f, 60.0f, "%.1f m", 4.0f)) s.MistStartMeters = mv;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Keeps your character crisp in the foreground before mist begins behind them.");

            mv = s.MistRangeMeters;
            if (SliderWithUndo("Mist Range##gr_m", ref mv, 1.0f, 160.0f, "%.1f m", 28.0f)) s.MistRangeMeters = mv;

            mv = s.MistHeightFade;
            if (SliderWithUndo("Height Fade##gr_m", ref mv, 0.00f, 1.00f, "%.2f", 0.35f)) s.MistHeightFade = mv;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Higher values concentrate mist near the ground while keeping the upper sky clear.");

            mv = s.MistSkyProtect;
            if (SliderWithUndo("Sky Protect##gr_m", ref mv, 0.00f, 1.00f, "%.2f", 0.45f)) s.MistSkyProtect = mv;

            mv = s.MistSunScatter;
            if (SliderWithUndo("Sun Scatter##gr_m", ref mv, 0.00f, 1.00f, "%.2f", 0.35f)) s.MistSunScatter = mv;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Subtly warms mist toward Ray Color Tint near the incoming GodRays light direction.");

            Vector3 mTint = s.MistTint;
            if (ColorEdit3WithUndo("Mist Tint##gr_m", ref mTint)) s.MistTint = mTint;

            if (ImGui.SmallButton("Reset Mist##gr_m_rst"))
            {
                PushUndo();
                s.MistDensity = 0.0f;
                s.MistStartMeters = 4.0f;
                s.MistRangeMeters = 28.0f;
                s.MistHeightFade = 0.35f;
                s.MistSkyProtect = 0.45f;
                s.MistSunScatter = 0.35f;
                s.MistTint = new Vector3(0.76f, 0.84f, 0.94f);
            }
            ImGui.EndDisabled();

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 4. Advanced Depth, Occlusion & Quality (Collapsed by default)
        if (StudioTheme.GlassCollapsingHeader("Advanced Depth, Occlusion & Quality", hdrCyan))
        {
            ImGui.Indent(6f);

            ImGui.BeginDisabled(!s.UseDepth);
            float v = s.SkyDepth;
            if (SliderWithUndo("Sky Depth Threshold##gr", ref v, 0.500f, 1.000f, "%.3f", 0.980f)) s.SkyDepth = v;
            v = s.DepthSoftness;
            if (SliderWithUndo("Depth Mask Softness##gr", ref v, 0.001f, 0.100f, "%.3f", 0.015f)) s.DepthSoftness = v;
            v = s.ForegroundOcclusion;
            if (SliderWithUndo("Foreground Occlusion##gr", ref v, 0.00f, 1.00f, "%.2f", 0.35f)) s.ForegroundOcclusion = v;
            v = s.OcclusionRange;
            if (SliderWithUndo("Occlusion Range##gr", ref v, 0.01f, 1.00f, "%.3f", 0.25f)) s.OcclusionRange = v;
            v = s.BilateralSharpness;
            if (SliderWithUndo("Bilateral Edge Preserve##gr", ref v, 0.0f, 100.0f, "%.0f", 40.0f)) s.BilateralSharpness = v;
            ImGui.EndDisabled();

            ImGui.Separator();

            int smp = s.Samples;
            if (SliderIntWithUndo("Sample Count##gr", ref smp, 16, 128)) s.Samples = smp;
            v = s.Weight;
            if (SliderWithUndo("Sample Weight##gr", ref v, 0.00f, 1.00f, "%.3f", 0.25f)) s.Weight = v;

            bool jit = s.UseJitter;
            if (ImGui.Checkbox("Ray Jitter (IGN)##gr", ref jit)) { PushUndo(); s.UseJitter = jit; }
            ImGui.SameLine(0, 12);
            bool scr = s.ScreenBlend;
            if (ImGui.Checkbox("Screen Blend##gr", ref scr)) { PushUndo(); s.ScreenBlend = scr; }
            ImGui.SameLine(0, 12);
            bool lin = s.LinearWorkflow;
            if (ImGui.Checkbox("Linear Color Space##gr", ref lin)) { PushUndo(); s.LinearWorkflow = lin; }

            ImGui.Unindent(6f);
        }

        ImGui.PopItemWidth();
    }

    private void ResolveGodRaysPortraitState(out int rotMode, out bool verticalPreviewActive)
    {
        verticalPreviewActive = _config != null
            && _config.VerticalPreviewEnabled
            && (!_config.VerticalPreviewGposeOnly || _clientState.IsGPosing);

        if (verticalPreviewActive && _config != null)
        {
            rotMode = _config.VerticalPreviewRotationMode switch
            {
                1 => 1,
                2 => 2,
                3 => 0,
                _ => _cam.HasCamera
                    ? (_cam.CamRight.Y < -0.55f ? 1 : (_cam.CamRight.Y > 0.55f ? 2 : 0))
                    : 1,
            };
            return;
        }

        // Even when Vertical Previewer is OFF, follow 90° rolled GPose camera for the 2D Pad & Compass
        if (_cam.HasCamera)
        {
            if (_cam.CamRight.Y < -0.55f) { rotMode = 1; return; }
            if (_cam.CamRight.Y >  0.55f) { rotMode = 2; return; }
        }
        rotMode = 0;
    }

    private float ComputeGodRaysVerticalPreviewReqAspect(int rotMode)
    {
        if (_config == null)
            return 0f;
        if (_config.VerticalPreviewAspectMode == 0 && rotMode != 0)
            return 0f;
        return _config.VerticalPreviewAspectMode switch
        {
            0 => 9f / 16f,
            1 => 4f / 5f,
            2 => 2f / 3f,
            3 => 3f / 4f,
            4 => 1f,
            5 => 21f / 9f,
            _ => Math.Clamp(_config.VerticalPreviewCustomAspect, 0.35f, 2.50f),
        };
    }

    private void DrawGodRaysAngleDial(GodRaysSettings s, Vector4 accent, int rotMode)
    {
        const float dialSize = 96f;
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(dialSize, dialSize);
        Vector2 center = origin + size * 0.5f;
        float radius = dialSize * 0.42f;

        ImGui.InvisibleButton("##gr_angle_dial", size);
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        if (ImGui.IsItemActivated())
            PushUndo();

        if (act)
        {
            Vector2 m = ImGui.GetIO().MousePos - center;
            if (m.LengthSquared() > 4f)
            {
                // 0° = Top (0, -1), clockwise positive (in upright portrait space when rotMode != 0)
                float deg = MathF.Atan2(m.X, -m.Y) * (180f / MathF.PI);
                if (deg < 0f) deg += 360f;
                s.RayAngleDeg = GodRaysState.PortraitAngleToBufferAngle(deg, rotMode);
            }
        }

        var dl = ImGui.GetWindowDrawList();
        StudioTheme.DrawGlassCardBackground(dl, origin, origin + size, accent, 10f, act, hov);

        bool isLight = StudioTheme.IsLightTheme;
        Vector4 sunAccent = isLight ? new Vector4(0.761f, 0.455f, 0.000f, 1f) : accent;
        uint ringCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.16f, 0.23f, 0.36f, 0.34f)
            : new Vector4(0.75f, 0.82f, 0.96f, 0.25f));
        uint tickCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.16f, 0.23f, 0.36f, 0.56f)
            : new Vector4(0.75f, 0.82f, 0.96f, 0.42f));
        uint goldCol = ImGui.ColorConvertFloat4ToU32(sunAccent);
        uint shaftCol = ImGui.ColorConvertFloat4ToU32(new Vector4(sunAccent.X, sunAccent.Y, sunAccent.Z, isLight ? 0.88f : 0.72f));
        uint sideShaftCol = ImGui.ColorConvertFloat4ToU32(new Vector4(sunAccent.X, sunAccent.Y, sunAccent.Z, isLight ? 0.44f : 0.32f));

        dl.AddCircle(center, radius, ringCol, 32, 1.3f);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 d = new(MathF.Sin(a), -MathF.Cos(a));
            dl.AddLine(center + d * (radius - 4f), center + d * radius, tickCol, 1.1f);
        }

        float dispDeg = GodRaysState.BufferAngleToPortraitAngle(s.RayAngleDeg, rotMode);
        float rad = dispDeg * (MathF.PI / 180f);
        Vector2 dirToSun = new(MathF.Sin(rad), -MathF.Cos(rad));
        Vector2 sunPt = center + dirToSun * radius;
        Vector2 rayEnd = center - dirToSun * (radius * 0.62f);

        // Volumetric incoming arrow across dial
        Vector2 perp = new(-dirToSun.Y, dirToSun.X);
        dl.AddLine(sunPt - dirToSun * 6f, rayEnd, shaftCol, 2.0f);
        dl.AddLine(sunPt - dirToSun * 8f + perp * 6f, rayEnd + perp * 9f, sideShaftCol, 1.2f);
        dl.AddLine(sunPt - dirToSun * 8f - perp * 6f, rayEnd - perp * 9f, sideShaftCol, 1.2f);
        // Arrowhead at rayEnd
        dl.AddLine(rayEnd, rayEnd + dirToSun * 7f + perp * 4f, goldCol, 1.8f);
        dl.AddLine(rayEnd, rayEnd + dirToSun * 7f - perp * 4f, goldCol, 1.8f);

        // Glowing sun dot on rim
        dl.AddCircleFilled(sunPt, 8.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(sunAccent.X, sunAccent.Y, sunAccent.Z, isLight ? 0.24f : 0.28f)), 16);
        dl.AddCircleFilled(sunPt, 4.5f, goldCol, 16);
        dl.AddCircleFilled(sunPt, 2.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f)), 12);

        if (hov)
            ImGui.SetTooltip(rotMode != 0
                ? $"Click & drag to aim incoming ray direction (Portrait {dispDeg:F0}°)"
                : $"Click & drag to aim incoming ray direction ({dispDeg:F0}°)");
    }

    private void DrawGodRays2DPad(GodRaysSettings s, Vector4 accent, int rotMode)
    {
        bool isPortrait = rotMode != 0;
        float padW = isPortrait ? 86f : 176f;
        float padH = isPortrait ? 132f : 99f; // Upright 9:16 portrait vs 16:9 landscape with off-screen margin [-0.25..1.25]
        const float minUv = -0.25f;
        const float maxUv =  1.25f;
        const float span = maxUv - minUv;

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(padW, padH);

        ImGui.InvisibleButton("##gr_2d_pad", size);
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        if (ImGui.IsItemActivated())
            PushUndo();

        if (act)
        {
            Vector2 rel = (ImGui.GetIO().MousePos - origin) / size;
            Vector2 pUv = new(
                Math.Clamp(minUv + rel.X * span, -0.50f, 1.50f),
                Math.Clamp(minUv + rel.Y * span, -0.50f, 1.50f));
            Vector2 buf = GodRaysState.PortraitUvToBufferUv(pUv, rotMode);
            s.LightPosX = Math.Clamp(buf.X, -0.50f, 1.50f);
            s.LightPosY = Math.Clamp(buf.Y, -0.50f, 1.50f);
        }

        var dl = ImGui.GetWindowDrawList();
        StudioTheme.DrawGlassCardBackground(dl, origin, origin + size, accent, 8f, act, hov);

        bool isLight = StudioTheme.IsLightTheme;
        Vector4 sunAccent = isLight ? new Vector4(0.761f, 0.455f, 0.000f, 1f) : accent;

        // Inner visible screen [0..1] rectangle
        Vector2 screenMin = origin + new Vector2((0f - minUv) / span * padW, (0f - minUv) / span * padH);
        Vector2 screenMax = origin + new Vector2((1f - minUv) / span * padW, (1f - minUv) / span * padH);
        dl.AddRectFilled(screenMin, screenMax, ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.14f, 0.22f, 0.38f, 0.09f)
            : new Vector4(0.16f, 0.19f, 0.26f, 0.35f)), 2f);
        dl.AddRect(screenMin, screenMax, ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.14f, 0.22f, 0.38f, 0.48f)
            : new Vector4(0.75f, 0.84f, 1.0f, 0.42f)), 2f, ImDrawFlags.None, 1.0f);

        // Subtle center crosshairs
        Vector2 scCenter = (screenMin + screenMax) * 0.5f;
        uint gridCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.14f, 0.22f, 0.38f, 0.20f)
            : new Vector4(0.75f, 0.84f, 1.0f, 0.14f));
        dl.AddLine(new Vector2(scCenter.X, screenMin.Y), new Vector2(scCenter.X, screenMax.Y), gridCol, 1f);
        dl.AddLine(new Vector2(screenMin.X, scCenter.Y), new Vector2(screenMax.X, scCenter.Y), gridCol, 1f);

        // Current source dot + SourceRadius preview ring (in upright portrait space when rotMode != 0)
        Vector2 dispUv = GodRaysState.BufferUvToPortraitUv(new Vector2(s.LightPosX, s.LightPosY), rotMode);
        float nx = Math.Clamp((dispUv.X - minUv) / span, 0.02f, 0.98f);
        float ny = Math.Clamp((dispUv.Y - minUv) / span, 0.02f, 0.98f);
        Vector2 dotPos = origin + new Vector2(nx * padW, ny * padH);

        dl.PushClipRect(origin + new Vector2(2f, 2f), origin + size - new Vector2(2f, 2f), true);
        float previewR = s.SourceRadius * MathF.Min(screenMax.X - screenMin.X, screenMax.Y - screenMin.Y);
        dl.AddCircle(dotPos, previewR, ImGui.ColorConvertFloat4ToU32(new Vector4(sunAccent.X, sunAccent.Y, sunAccent.Z, isLight ? 0.46f : 0.28f)), 28, 1.15f);
        dl.AddCircleFilled(dotPos, 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(sunAccent.X, sunAccent.Y, sunAccent.Z, isLight ? 0.22f : 0.26f)), 16);
        dl.AddCircleFilled(dotPos, 4.5f, ImGui.ColorConvertFloat4ToU32(sunAccent), 16);
        dl.AddCircleFilled(dotPos, 2.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f)), 12);
        dl.PopClipRect();

        if (hov)
            ImGui.SetTooltip(isPortrait
                ? $"Click & drag to move GodRays origin (Portrait)\nPortrait UV ({dispUv.X:F2}, {dispUv.Y:F2})"
                : $"Click & drag to move GodRays origin\nUV ({dispUv.X:F2}, {dispUv.Y:F2})");
    }

    private bool DrawGodRaysViewportHandle(float gizmoScale)
    {
        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f)
            return false;

        var s = _godRays.Settings;

        // Mode 1: Direct 2D Draggable Sun Handle on Viewport (tiny 40x40 hit window — never blocks other clicks!)
        if (s.SourceMode == 1)
        {
            _wasGodRaysGizmoUsing = false;
            ResolveGodRaysPortraitState(out int rotMode, out bool vertActive);
            bool mapToVerticalPreview = vertActive && rotMode != 0 && _config != null;

            GodRaysState.VerticalPreviewRectMapping vpMap = default;
            Vector2 handleCenter;
            if (mapToVerticalPreview)
            {
                vpMap = GodRaysState.ComputeVerticalPreviewMapping(
                    vp.Size.X, vp.Size.Y, rotMode,
                    ComputeGodRaysVerticalPreviewReqAspect(rotMode),
                    _config!.VerticalPreviewScale,
                    _config.VerticalPreviewOffsetX);
                Vector2 pUv = GodRaysState.BufferUvToPortraitUv(new Vector2(s.LightPosX, s.LightPosY), rotMode);
                Vector2 rawPos = vpMap.PortraitUvToScreenPos(pUv, vp.Pos, vp.Size);
                handleCenter = new Vector2(
                    Math.Clamp(rawPos.X, vp.Pos.X + 24f, vp.Pos.X + vp.Size.X - 24f),
                    Math.Clamp(rawPos.Y, vp.Pos.Y + 24f, vp.Pos.Y + vp.Size.Y - 24f));
            }
            else
            {
                float clampedX = Math.Clamp(s.LightPosX, 0.02f, 0.98f);
                float clampedY = Math.Clamp(s.LightPosY, 0.02f, 0.98f);
                handleCenter = vp.Pos + new Vector2(clampedX * vp.Size.X, clampedY * vp.Size.Y);
            }

            const float winSz = 40f;

            ImGui.SetNextWindowPos(handleCenter - new Vector2(winSz * 0.5f, winSz * 0.5f), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(winSz, winSz), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
                        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                        ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove;

            if (ImGui.Begin("##LumiaGodRays2DHandle", flags))
            {
                ImGui.InvisibleButton("##gr_vp_drag", new Vector2(winSz, winSz));
                bool hov = ImGui.IsItemHovered();
                bool act = ImGui.IsItemActive();

                if (ImGui.IsItemActivated())
                    PushUndo();

                if (act)
                {
                    Vector2 mp = ImGui.GetIO().MousePos;
                    if (mapToVerticalPreview)
                    {
                        Vector2 pUv = vpMap.ScreenPosToPortraitUv(mp, vp.Pos, vp.Size);
                        Vector2 buf = GodRaysState.PortraitUvToBufferUv(pUv, rotMode);
                        s.LightPosX = Math.Clamp(buf.X, -0.50f, 1.50f);
                        s.LightPosY = Math.Clamp(buf.Y, -0.50f, 1.50f);
                    }
                    else
                    {
                        s.LightPosX = Math.Clamp((mp.X - vp.Pos.X) / vp.Size.X, -0.50f, 1.50f);
                        s.LightPosY = Math.Clamp((mp.Y - vp.Pos.Y) / vp.Size.Y, -0.50f, 1.50f);
                    }
                }

                var dl = ImGui.GetWindowDrawList();
                Vector2 c = ImGui.GetWindowPos() + new Vector2(winSz * 0.5f, winSz * 0.5f);
                uint glowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.84f, 0.40f, act ? 0.42f : (hov ? 0.30f : 0.18f)));
                uint rimCol  = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.48f, act || hov ? 1.0f : 0.82f));
                uint coreCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.96f, 0.78f, 1.0f));

                dl.AddCircleFilled(c, 16f, glowCol, 24);
                dl.AddCircle(c, 11f, rimCol, 24, act || hov ? 2.0f : 1.5f);
                dl.AddCircleFilled(c, 4.2f, coreCol, 16);
                for (int k = 0; k < 4; k++)
                {
                    float a = (k / 4f) * MathF.PI * 2f;
                    Vector2 d = new(MathF.Cos(a), MathF.Sin(a));
                    dl.AddLine(c + d * 12.5f, c + d * 17.5f, rimCol, 1.4f);
                }

                if (hov && !act)
                {
                    if (mapToVerticalPreview)
                    {
                        Vector2 pUv = GodRaysState.BufferUvToPortraitUv(new Vector2(s.LightPosX, s.LightPosY), rotMode);
                        ImGui.SetTooltip($"Drag GodRays Origin (Portrait)\nPortrait UV ({pUv.X:F2}, {pUv.Y:F2})");
                    }
                    else
                    {
                        ImGui.SetTooltip($"Drag GodRays Origin\nUV ({s.LightPosX:F2}, {s.LightPosY:F2})");
                    }
                }
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
            return false;
        }

        // Mode 2: Real 3D ImGuizmo Move (X/Y/Z) Handle for 3D World Anchor!
        if (s.SourceMode == 2 && _cam.HasCamera)
        {
            if (!s.HasWorldPos)
            {
                s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                s.HasWorldPos = true;
            }

            var dl = ImGui.GetBackgroundDrawList();
            ImGuizmo.BeginFrame();
            ImGuizmo.SetOrthographic(false);
            ImGuizmo.AllowAxisFlip(false);
            ImGuizmo.SetGizmoSizeClipSpace(0.14f * Math.Clamp(gizmoScale, 0.50f, 1.75f));
            ImGuizmo.SetDrawlist(dl);
            ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

            var view = new Matrix4x4(
                _cam.CamRight.X, _cam.CamUp.X, -_cam.CamForward.X, 0f,
                _cam.CamRight.Y, _cam.CamUp.Y, -_cam.CamForward.Y, 0f,
                _cam.CamRight.Z, _cam.CamUp.Z, -_cam.CamForward.Z, 0f,
                -Vector3.Dot(_cam.CamPos, _cam.CamRight),
                -Vector3.Dot(_cam.CamPos, _cam.CamUp),
                Vector3.Dot(_cam.CamPos, _cam.CamForward),
                1f);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(_cam.FovRad, _cam.Aspect, MathF.Max(_cam.NearPlane, 0.05f), 1000f);

            if (TryProjectWorldToScreen(s.WorldPos, vp.Pos, vp.Size, out Vector2 badgePos))
            {
                uint goldFill = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.84f, 0.36f, 0.25f));
                uint goldRim  = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.45f, 0.95f));
                dl.AddCircleFilled(badgePos, 13f, goldFill, 20);
                dl.AddCircle(badgePos, 13f, goldRim, 20, 1.6f);
                dl.AddText(badgePos + new Vector2(-11f, -25f), goldRim, "RAY");
            }

            Matrix4x4 model = Matrix4x4.CreateTranslation(s.WorldPos);
            ImGuizmo.SetID(9950);
            bool manipulated = ImGuizmo.Manipulate(ref view, ref proj, ImGuizmoOperation.Translate, ImGuizmoMode.World, ref model);
            bool isUsing = ImGuizmo.IsUsing();

            if (isUsing && !_wasGodRaysGizmoUsing)
                PushUndo();
            _wasGodRaysGizmoUsing = isUsing;

            if (manipulated)
            {
                Vector3 nextPos = new(model.M41, model.M42, model.M43);
                if (float.IsFinite(nextPos.X) && float.IsFinite(nextPos.Y) && float.IsFinite(nextPos.Z))
                    s.WorldPos = nextPos;
            }
            return true;
        }

        return false;
    }
}
