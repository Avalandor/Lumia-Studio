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
    //  TAB 2 — DARKROOM, MATERIAL & SKIN SSS
    // ========================================================================
    private void DrawDarkroomMaterialTab()
    {
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (StudioTheme.GlassCollapsingHeader("Studio Darkroom & Backdrop Falloff", StudioTheme.AccentLighting, ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool darkroomOn = _studio.DarkroomEnabled;
            if (ImGui.Checkbox("Enable Studio Darkroom (Dim Ambient Scene)", ref darkroomOn))
            {
                PushUndo();
                _studio.DarkroomEnabled = darkroomOn;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Dims ambient game lighting and background so your 3D studio lights stand out dramatically.\nOFF by default so your scene keeps its natural brightness until you enable Studio Darkroom.");

            ImGui.BeginDisabled(!_studio.DarkroomEnabled);
            float dim = _studio.SceneDimming;
            if (SliderWithUndo("Studio Darkroom (Dim Scene)", ref dim, 0f, 0.95f, "%.2f", 0.45f)) _studio.SceneDimming = dim;
            float bgDim = _studio.BackdropDimming;
            if (SliderWithUndo("Backdrop Falloff (Darken BG)", ref bgDim, 0f, 1f, "%.2f", 0.25f)) _studio.BackdropDimming = bgDim;
            float bgStart = _studio.BackdropStart;
            if (SliderWithUndo("Backdrop Start (m)", ref bgStart, 0.2f, 15f, "%.2f m", 1.5f)) _studio.BackdropStart = bgStart;
            float bgRange = _studio.BackdropRange;
            if (SliderWithUndo("Backdrop Fade Range (m)", ref bgRange, 0.5f, 30f, "%.2f m", 4.0f)) _studio.BackdropRange = bgRange;

            bool autoDim = _ssgi.Settings.AutoDimSkyInDarkroom;
            if (ImGui.Checkbox("Auto-Dim SSGI Sky Bounce in Darkroom", ref autoDim)) { PushUndo(); _ssgi.Settings.AutoDimSkyInDarkroom = autoDim; }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically reduces SSGI outdoor sky bounce as Darkroom dimming increases for deep studio blacks.");
            ImGui.EndDisabled();

            float dScale = _studio.DepthScaleMultiplier;
            if (SliderWithUndo("Depth Scale Calibration", ref dScale, 0.1f, 5f, "%.2fx", 1.0f)) _studio.DepthScaleMultiplier = dScale;
        }

        if (StudioTheme.GlassCollapsingHeader("Material Response & Skin SSS", StudioTheme.AccentLighting, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float spec = _studio.SpecularStrength;
            if (SliderWithUndo("Specular Sheen", ref spec, 0f, 2f, "%.2f", 0.45f)) _studio.SpecularStrength = spec;
            float rough = _studio.SurfaceRoughness;
            if (SliderWithUndo("Surface Roughness", ref rough, 0.10f, 0.95f, "%.2f", 0.48f)) _studio.SurfaceRoughness = rough;
            float wrap = _studio.WrapDiffuse;
            if (SliderWithUndo("Global Wrap Diffuse", ref wrap, 0f, 0.65f, "%.2f", 0.22f)) _studio.WrapDiffuse = wrap;
            float backOcc = _studio.BacklightOcclusion;
            if (SliderWithUndo("Backlight Self-Occlusion", ref backOcc, 0f, 1f, "%.2f", 0.80f)) _studio.BacklightOcclusion = backOcc;

            float sssStr = _studio.SkinSSSStrength;
            if (SliderWithUndo("Skin SSS Warmth", ref sssStr, 0f, 1f, "%.2f", 0.28f)) _studio.SkinSSSStrength = sssStr;
            var sssCol = _studio.SkinSSSColor;
            if (ColorEdit3WithUndo("Skin SSS Color", ref sssCol)) _studio.SkinSSSColor = sssCol;
            float rolloff = _studio.HighlightRolloff;
            if (SliderWithUndo("Filmic Highlight Roll-Off", ref rolloff, 0f, 1f, "%.2f", 0.65f)) _studio.HighlightRolloff = rolloff;
            float nRadius = _studio.NormalSmoothRadius;
            if (SliderWithUndo("Normal Smooth Scale", ref nRadius, 0f, 3f, "%.2f", 1.40f)) _studio.NormalSmoothRadius = nRadius;
            float nEdge = _studio.NormalEdgePreserve;
            if (SliderWithUndo("Normal Edge Preserve", ref nEdge, 0.5f, 8f, "%.2f", 2.00f)) _studio.NormalEdgePreserve = nEdge;

            if (ImGui.SmallButton("Reset Material Defaults")) { PushUndo(); _studio.ResetMaterialDefaults(); }
        }

        if (StudioTheme.GlassCollapsingHeader("Lighting Debug View", StudioTheme.AccentLighting))
        {
            int dbg = _studio.DebugView;
            if (ImGui.Combo("Debug Mode", ref dbg, LightDebugViews, LightDebugViews.Length)) _studio.DebugView = dbg;
            if (_studio.DebugView == 4)
            {
                float sp = _studio.SplitPosition;
                if (ImGui.SliderFloat("Split Position", ref sp, 0f, 1f, "%.2f")) _studio.SplitPosition = sp;
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 3 — CONTACT-HARDENING SHADOWS
    // ========================================================================
    private void DrawShadowsTab()
    {
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        bool prog = _studio.EnableProgressiveShadows;
        if (ImGui.Checkbox("Enable Progressive Area Shadows", ref prog)) { PushUndo(); _studio.EnableProgressiveShadows = prog; }

        ImGui.Dummy(new Vector2(0f, 4f));
        Vector2 qBtn = new(30f, 24f);
        float qBaseX = ImGui.GetCursorPosX();
        float qRowY  = ImGui.GetCursorPosY();
        float qTextY = qRowY + MathF.Max(0f, (qBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        float qRightX = qBaseX + ImGui.GetContentRegionAvail().X;

        bool shFast = _studio.ShadowSteps <= 14;
        bool shBal  = _studio.ShadowSteps > 14 && _studio.ShadowSteps <= 24;
        bool shUlt  = _studio.ShadowSteps > 24;

        ImGui.SetCursorPos(new Vector2(qBaseX, qTextY));
        ImGui.TextDisabled("Quality:");

        ImGui.SameLine(); ImGui.SetCursorPos(new Vector2(qBaseX + 92f, qRowY));
        if (StudioIconButtons.DrawQualityTierButton("##shq_fast", 0, shFast, qBtn,
            "Shadow Quality: Fast Setup\n16 Samples, 12 Steps, Blur 1.8 — silky fast preview."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 16; _studio.ShadowSteps = 12; _studio.ShadowBlurRadius = 1.8f; }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(qRowY);
        if (StudioIconButtons.DrawQualityTierButton("##shq_bal", 1, shBal, qBtn,
            "Shadow Quality: Balanced\n32 Samples, 18 Steps, Blur 1.5 — recommended everyday GPose."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 32; _studio.ShadowSteps = 18; _studio.ShadowBlurRadius = 1.5f; }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(qRowY);
        if (StudioIconButtons.DrawQualityTierButton("##shq_ult", 2, shUlt, qBtn,
            "Shadow Quality: Ultra Portrait\n48 Samples, 32 Steps, Blur 1.1 — maximum crisp studio detail."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 48; _studio.ShadowSteps = 32; _studio.ShadowBlurRadius = 1.1f; }

        ImGui.SameLine(0, 10); ImGui.SetCursorPosY(qTextY);
        ImGui.TextDisabled(shUlt ? "Ultra Portrait" : (shFast ? "Fast" : "Balanced"));

        ImGui.SameLine(0, 8);
        float shRstX = MathF.Max(ImGui.GetCursorPosX(), qRightX - qBtn.X);
        ImGui.SetCursorPos(new Vector2(shRstX, qRowY));
        if (StudioIconButtons.DrawToolResetButton("##shq_rst", qBtn, "Reset Shadow Settings to Defaults (Undoable)"))
        { PushUndo(); _studio.ResetShadowDefaults(); }

        ImGui.SetCursorPos(new Vector2(qBaseX, qRowY + qBtn.Y + 6f));
        ImGui.Separator();

        int maxAcc = _studio.MaxAccumFrames;
        if (SliderIntWithUndo("Convergence Samples", ref maxAcc, 4, 64)) _studio.MaxAccumFrames = maxAcc;
        float pen = _studio.PenumbraScale;
        if (SliderWithUndo("Penumbra Spread", ref pen, 0f, 2f, "%.2fx", 1.0f)) _studio.PenumbraScale = pen;
        int steps = _studio.ShadowSteps;
        if (SliderIntWithUndo("Raymarch Steps", ref steps, 8, 48)) _studio.ShadowSteps = steps;
        float maxDist = _studio.ShadowMaxDistance;
        if (SliderWithUndo("Ray Length (m)", ref maxDist, 0.2f, 6f, "%.2f m", 1.60f)) _studio.ShadowMaxDistance = maxDist;
        float thick = _studio.ShadowThickness;
        if (SliderWithUndo("Surface Thickness (m)", ref thick, 0.02f, 0.8f, "%.2f m", 0.16f)) _studio.ShadowThickness = thick;
        float bias = _studio.ShadowBias;
        if (SliderWithUndo("Shadow Normal Bias", ref bias, 0.002f, 0.15f, "%.3f", 0.022f)) _studio.ShadowBias = bias;
        float str = _studio.ShadowStrength;
        if (SliderWithUndo("Global Shadow Opacity", ref str, 0f, 1f, "%.2f", 0.92f)) _studio.ShadowStrength = str;
        float blur = _studio.ShadowBlurRadius;
        if (SliderWithUndo("Spatial Denoise Radius", ref blur, 0f, 4f, "%.2f", 1.50f)) _studio.ShadowBlurRadius = blur;
        float sky = _studio.SkyCutoff;
        if (SliderWithUndo("Sky Depth Cutoff", ref sky, 0.5f, 1f, "%.3f", 0.985f)) _studio.SkyCutoff = sky;

        ImGui.Spacing();
        if (ImGui.SmallButton("Reset Shadow Defaults")) { PushUndo(); _studio.ResetShadowDefaults(); }

        ImGui.PopItemWidth();
    }
}
