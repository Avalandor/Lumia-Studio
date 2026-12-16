using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using LumiaStudio.Optics;
using LumiaStudio.UI;
using Newtonsoft.Json;

namespace LumiaStudio;

public sealed partial class ColorView
{
    // ========================================================================
    //  TAB 3 — TONE & FINISH (RIGHT-CLICK RESET ENABLED)
    // ========================================================================
    private void DrawToneTab()
    {
        var look = _state.Current;
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (ImGui.CollapsingHeader("White Balance & Exposure", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Temperature;
            if (SliderWithUndo("Temperature (Cool <-> Warm)", ref v, -1f, 1f, "%+.3f", 0f)) look.Temperature = v;
            v = look.Tint;
            if (SliderWithUndo("Tint (Green <-> Magenta)", ref v, -1f, 1f, "%+.3f", 0f)) look.Tint = v;
            v = look.Exposure;
            if (SliderWithUndo("Exposure (EV)", ref v, -3f, 3f, "%+.2f EV", 0f)) look.Exposure = v;
            v = look.Contrast;
            if (SliderWithUndo("Contrast (Pivot)", ref v, -1f, 1f, "%+.2f", 0f)) look.Contrast = v;
            v = look.ContrastPivot;
            if (SliderWithUndo("Contrast Pivot", ref v, 0.05f, 0.85f, "%.3f", 0.435f)) look.ContrastPivot = v;
        }

        if (ImGui.CollapsingHeader("Lightroom Tone Zones", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Highlights;
            if (SliderWithUndo("Highlights", ref v, -1f, 1f, "%+.2f", 0f)) look.Highlights = v;
            v = look.Shadows;
            if (SliderWithUndo("Shadows", ref v, -1f, 1f, "%+.2f", 0f)) look.Shadows = v;
            v = look.Whites;
            if (SliderWithUndo("Whites", ref v, -1f, 1f, "%+.2f", 0f)) look.Whites = v;
            v = look.Blacks;
            if (SliderWithUndo("Blacks (Crush / Matte)", ref v, -1f, 1f, "%+.2f", 0f)) look.Blacks = v;
        }

        if (ImGui.CollapsingHeader("Local Contrast (Half-Res Bilateral Clarity)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Clarity;
            if (SliderWithUndo("Clarity Strength", ref v, -1f, 1f, "%+.2f", 0f)) look.Clarity = v;
            v = look.ClarityRadius;
            if (SliderWithUndo("Clarity Radius", ref v, 0.5f, 4.0f, "%.2f", 1.75f)) look.ClarityRadius = v;
            v = look.ClarityEdgeProtect;
            if (SliderWithUndo("Anti-Halo Edge Protect", ref v, 0f, 1f, "%.2f", 0.65f)) look.ClarityEdgeProtect = v;
        }

        if (ImGui.CollapsingHeader("Filmic Tonemap & Soft Light Pop", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int tm = look.TonemapMode;
            if (ImGui.Combo("Filmic Tonemapper", ref tm, TonemapModes, TonemapModes.Length)) { _state.PushUndo(); look.TonemapMode = tm; }
            ImGui.BeginDisabled(look.TonemapMode == 0);
            float tb = look.TonemapBlend;
            if (SliderWithUndo("Tonemap Blend", ref tb, 0f, 1f, "%.2f", 1.0f)) look.TonemapBlend = tb;
            ImGui.EndDisabled();

            float sl = look.SoftLightOpacity;
            if (SliderWithUndo("Photoshop Soft Light Pop", ref sl, 0f, 1f, "%.2f", 0f)) look.SoftLightOpacity = sl;
            ImGui.BeginDisabled(look.SoftLightOpacity <= 0.001f);
            float s1 = look.SoftLightShadowProtect;
            if (SliderWithUndo("Soft Light Shadow Protect", ref s1, 0f, 1f, "%.2f", 0f)) look.SoftLightShadowProtect = s1;
            float s2 = look.SoftLightHighlightProtect;
            if (SliderWithUndo("Soft Light Highlight Protect", ref s2, 0f, 1f, "%.2f", 0f)) look.SoftLightHighlightProtect = s2;
            float s3 = look.SoftLightChromaControl;
            if (SliderWithUndo("Soft Light Color Boost", ref s3, 0f, 1f, "%.2f", 1.0f)) look.SoftLightChromaControl = s3;
            ImGui.EndDisabled();

            bool dither = look.EnableDithering;
            if (ImGui.Checkbox("8-Bit Triangular IGN Dithering (Anti-Banding)", ref dither)) look.EnableDithering = dither;
        }

        if (ImGui.CollapsingHeader("Object / Subject Masking (Color Pop & Isolated Grading)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int mm = look.MaskMode;
            if (ImGui.Combo("Mask Target", ref mm, "Off (Full Frame)\0Subject Only (Character)\0Background Only\0"))
            {
                _state.PushUndo();
                look.MaskMode = mm;
                if (mm == 0) look.MaskShowOverlay = false;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Isolate color grading to just your character or just the background.\nIn 'Subject Only' mode you can also turn the background pure B&W or dim it independently!");

            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("1-Click B&W BG"))
            {
                _state.PushUndo();
                look.MaskMode = 1;
                look.MaskAutoTrack = true;
                look.MaskBgSaturation = -1.0f;
                _state.GradingEnabled = true;
                _statusToast = "Applied 1-Click Subject Color Pop (B&W Background)";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Instantly sets Subject Only + Background Saturation -100% (Pure B&W background while keeping your character in full color).");

            if (look.MaskMode > 0)
            {
                bool autoTrk = look.MaskAutoTrack;
                if (ImGui.Checkbox("Auto-Track Character Depth (3D Target Lock)", ref autoTrk))
                {
                    _state.PushUndo();
                    look.MaskAutoTrack = autoTrk;
                }
                if (look.MaskAutoTrack && _cam.HasTargetTrack)
                {
                    ImGui.SameLine(0, 8);
                    ImGui.TextColored(new Vector4(0.32f, 0.94f, 0.62f, 1f), $"Locked: {_cam.TrackedDistanceMeters:F2} m");
                }
                else if (!look.MaskAutoTrack)
                {
                    float md = look.MaskManualDepth;
                    if (SliderWithUndo("Manual Object Depth (m)", ref md, 0.25f, 40.0f, "%.2f m", 3.0f)) look.MaskManualDepth = md;
                }

                float mz = look.MaskZoneMeters;
                if (SliderWithUndo("Subject Depth Zone (m)", ref mz, 0.20f, 15.0f, "%.2f m", 1.20f)) look.MaskZoneMeters = mz;
                float mf = look.MaskFeatherMeters;
                if (SliderWithUndo("Mask Edge Feather (m)", ref mf, 0.02f, 4.0f, "%.2f m", 0.35f)) look.MaskFeatherMeters = mf;

                if (look.MaskMode == 1)
                {
                    float bgSatPct = look.MaskBgSaturation * 100f;
                    if (SliderWithUndo("Background Saturation", ref bgSatPct, -100f, 50f, "%+.0f%% (-100%% = B&W)", 0f))
                        look.MaskBgSaturation = bgSatPct / 100f;

                    float bgEv = look.MaskBgExposureEV;
                    if (SliderWithUndo("Background Exposure", ref bgEv, -2.5f, 1.0f, "%+.2f EV", 0f))
                        look.MaskBgExposureEV = bgEv;
                }

                bool showOv = look.MaskShowOverlay;
                if (ImGui.Checkbox("Show Mask Overlay (Preview Affected Area)", ref showOv))
                    look.MaskShowOverlay = showOv;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Highlights the masked area in translucent pink while adjusting Depth Zone & Feather (never saved to presets).");
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 4 — COLOR WHEELS & 6-BAND SELECTIVE HSL (RIGHT-CLICK RESET ENABLED)
    // ========================================================================
    private void DrawWheelsAndHslTab()
    {
        var look = _state.Current;

        if (ImGui.CollapsingHeader("3-Way Color Wheels (Lift / Gamma / Gain)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float ws = look.WheelsStrength;
            if (SliderWithUndo("Wheels Sensitivity", ref ws, 0f, 1f, "%.2f", 0.35f)) look.WheelsStrength = ws;

            float availW = ImGui.GetContentRegionAvail().X;
            float wheelR = Math.Clamp((availW - 36f) / 6f, 52f, 76f);

            Vector3 lift = look.LiftColor;
            if (ColorWheelWidget.Draw("lift", "Lift (Shadows)", ref lift, wheelR, _state.PushUndo)) look.LiftColor = lift;
            ImGui.SameLine(0, 14);
            Vector3 gamma = look.GammaColor;
            if (ColorWheelWidget.Draw("gamma", "Gamma (Mids)", ref gamma, wheelR, _state.PushUndo)) look.GammaColor = gamma;
            ImGui.SameLine(0, 14);
            Vector3 gain = look.GainColor;
            if (ColorWheelWidget.Draw("gain", "Gain (Highlights)", ref gain, wheelR, _state.PushUndo)) look.GainColor = gain;

            if (ImGui.SmallButton("Reset All Wheels"))
            {
                _state.PushUndo();
                look.LiftColor = new Vector3(0.5f);
                look.GammaColor = new Vector3(0.5f);
                look.GainColor = new Vector3(0.5f);
            }
        }

        if (ImGui.CollapsingHeader("Oklab Vibrance & Saturation", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Vibrance;
            if (SliderWithUndo("Vibrance (Skin-Tone Safe)", ref v, -1f, 1f, "%+.2f", 0f)) look.Vibrance = v;
            v = look.Saturation;
            if (SliderWithUndo("Saturation (Oklab)", ref v, -1f, 1f, "%+.2f", 0f)) look.Saturation = v;
        }

        if (ImGui.CollapsingHeader("6-Band Selective HSL", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool enHsl = look.EnableUserHSL;
            if (ImGui.Checkbox("Enable 6-Band Selective HSL", ref enHsl)) { _state.PushUndo(); look.EnableUserHSL = enHsl; }
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset HSL"))
            {
                _state.PushUndo();
                for (int i = 0; i < 6; i++) look.UserHSL[i] = Vector3.Zero;
            }

            if (look.EnableUserHSL)
            {
                const float labelColW = 132f;
                const float gap = 4f;
                float availCells = MathF.Max(150f, ImGui.GetContentRegionAvail().X - labelColW);
                float cellW = MathF.Floor((availCells - gap * 2f) / 3f);

                ImGui.TextDisabled("Color Band");
                ImGui.SameLine(labelColW + 8f); ImGui.TextDisabled("Hue");
                ImGui.SameLine(labelColW + 8f + cellW + gap); ImGui.TextDisabled("Saturation");
                ImGui.SameLine(labelColW + 8f + (cellW + gap) * 2f); ImGui.TextDisabled("Luminance");

                for (int i = 0; i < 6; i++)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.PushStyleColor(ImGuiCol.Text, HslBandColors[i]);
                    ImGui.TextUnformatted(HslBandNames[i]);
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"{HslBandNames[i]} — Right-click label to reset entire band to 0.");
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && look.UserHSL[i] != Vector3.Zero)
                        {
                            _state.PushUndo();
                            look.UserHSL[i] = Vector3.Zero;
                        }
                    }

                    Vector3 hsl = look.UserHSL[i];
                    bool bandChanged = false;

                    ImGui.SameLine(labelColW + 8f);
                    ImGui.SetNextItemWidth(cellW);
                    float h = hsl.X;
                    if (DragFloatWithUndo($"##hsl_h_{i}", ref h, 0.008f, -1f, 1f, "%+.2f")) { hsl.X = h; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float s = hsl.Y;
                    if (DragFloatWithUndo($"##hsl_s_{i}", ref s, 0.008f, -1f, 1f, "%+.2f")) { hsl.Y = s; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float l = hsl.Z;
                    if (DragFloatWithUndo($"##hsl_l_{i}", ref l, 0.008f, -1f, 1f, "%+.2f")) { hsl.Z = l; bandChanged = true; }

                    if (bandChanged) look.UserHSL[i] = hsl;
                }
                ImGui.TextDisabled("Tip: Right-click any Hue/Sat/Luma cell (or band name) to reset to 0.");
            }
        }
    }

    // ========================================================================
    //  TAB 5 — INTERACTIVE SPLINE CURVES
    // ========================================================================
    private void DrawCurvesTab()
    {
        var look = _state.Current;

        int cm = look.CurveMode;
        if (ImGui.Combo("Active Channels", ref cm, CurveModes, CurveModes.Length)) { _state.PushUndo(); look.CurveMode = cm; }
        int mb = look.MasterBlendMode;
        if (ImGui.Combo("Master Blend Mode", ref mb, MasterBlendModes, MasterBlendModes.Length)) { _state.PushUndo(); look.MasterBlendMode = mb; }

        ImGui.Spacing();
        string[] chTips =
        [
            "Master (Luma) Curve\nAdjust overall brightness & S-curve contrast.",
            "Red Channel Curve\nShift Shadows/Midtones/Highlights Red <-> Cyan.",
            "Green Channel Curve\nShift Shadows/Midtones/Highlights Green <-> Magenta.",
            "Blue Channel Curve\nShift Shadows/Midtones/Highlights Blue <-> Yellow.",
        ];

        Vector2 cBtn  = new(28f, 24f);
        float cBaseX  = ImGui.GetCursorPosX();
        float cRowY   = ImGui.GetCursorPosY();
        float cRightX = cBaseX + Math.Clamp(ImGui.GetContentRegionAvail().X, 260f, 460f);

        for (int c = 0; c < 4; c++)
        {
            if (c > 0) { ImGui.SameLine(0, 4); ImGui.SetCursorPosY(cRowY); }
            if (StudioIconButtons.DrawCurveChannelButton($"##crv_ch_{c}", c, _activeCurveChannel == c, cBtn, chTips[c]))
                _activeCurveChannel = c;
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(cRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, cBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + cBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }

        string activeName = _activeCurveChannel switch { 1 => "Red", 2 => "Green", 3 => "Blue", _ => "Master (Luma)" };
        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(cRowY);
        if (StudioIconButtons.DrawCurveResetChannelButton("##crv_rst_ch", _activeCurveChannel, cBtn,
            $"Reset {activeName} Curve to Linear\n(Undoable via Undo button)"))
        {
            _state.PushUndo();
            var fresh = SplineMath.CreateIdentityPoints();
            switch (_activeCurveChannel)
            {
                case 0: look.MasterCurve = fresh; break;
                case 1: look.RedCurve = fresh; break;
                case 2: look.GreenCurve = fresh; break;
                case 3: look.BlueCurve = fresh; break;
            }
            _state.RebakeCurves();
        }

        // Far-right isolated Reset All Curves button aligned with canvas right edge
        ImGui.SameLine(0, 8);
        float rstAllX = MathF.Max(ImGui.GetCursorPosX(), cRightX - cBtn.X);
        ImGui.SetCursorPos(new Vector2(rstAllX, cRowY));
        if (StudioIconButtons.DrawCurveResetAllButton("##crv_rst_all", cBtn,
            "Reset ALL 4 Curves (Master, Red, Green, Blue)\n(Undoable via Undo button)"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateIdentityPoints();
            look.RedCurve = SplineMath.CreateIdentityPoints();
            look.GreenCurve = SplineMath.CreateIdentityPoints();
            look.BlueCurve = SplineMath.CreateIdentityPoints();
            _state.RebakeCurves();
        }

        ImGui.SetCursorPos(new Vector2(cBaseX, cRowY + cBtn.Y + 8f));
        float canvasW = Math.Clamp(ImGui.GetContentRegionAvail().X, 260f, 460f);
        if (_curveEditor.Draw(_state, _activeCurveChannel, canvasW, 250f))
            _state.RebakeCurves();

        ImGui.TextDisabled("Quick Curve Shapes:");
        ImGui.SameLine();
        if (ImGui.SmallButton("S-Curve"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.35f, 0f, 0f, -0.08f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Matte Film"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0.05f, 0.18f, -0.15f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.04f, 0.04f, 0.05f);
            look.GreenCurve = SplineMath.CreateParametricRgb(-0.04f, 0.0f, 0.0f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.05f, -0.04f, -0.10f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Teal & Orange"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0f, 0f, 0f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.20f, 0.10f, 0.25f);
            look.GreenCurve = SplineMath.CreateParametricRgb(0.05f, 0.0f, -0.08f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.30f, -0.10f, -0.35f);
            _state.RebakeCurves();
        }
    }
}
