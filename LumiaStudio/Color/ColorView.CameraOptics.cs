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
    //  TAB 1 — CAMERA ISP (NO RIGHT-CLICK RESET)
    // ========================================================================
    private void DrawCameraTab()
    {
        var look = _state.Current;
        var cam = look.Camera;

        ImGui.SetNextItemWidth(-1);
        string comboPreview = $"[{cam.Brand}] {cam.Name}";
        if (ImGui.BeginCombo("##cameraProfileDropdown", comboPreview, ImGuiComboFlags.HeightLarge))
        {
            // Quick search filter at top of dropdown
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##cam_search", "Search camera ISP or brand... (Right-click to Favorite)", ref _camSearch, 48);
            string q = _camSearch.Trim();
            bool hasFilter = q.Length > 0;

            bool MatchesCam(CameraProfile p)
                => !hasFilter
                   || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || p.Brand.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (!string.IsNullOrWhiteSpace(p.Description) && p.Description.Contains(q, StringComparison.OrdinalIgnoreCase));

            // Pinned Favorites section
            var favProfiles = _cameraCatalog.Profiles.Where(p => IsCameraFavorite(p.Id) && MatchesCam(p)).ToList();
            if (favProfiles.Count > 0)
            {
                DrawDropdownBrandHeader("★ FAVORITES", new Vector4(1.00f, 0.84f, 0.28f, 1f), favProfiles.Count);
                foreach (var prof in favProfiles)
                {
                    bool isSel = string.Equals(look.CameraProfileId, prof.Id, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"  ★ [{prof.Brand}] {prof.Name}##cam_fav_{prof.Id}", isSel))
                        _state.ApplyCameraProfile(prof);
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleCameraFavorite(prof.Id);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"[{prof.Brand}] {prof.Name}\n{prof.Description}\n(Right-click to remove Favorite)");
                }
            }

            int totalShown = favProfiles.Count;
            foreach (string brand in _cameraCatalog.Brands)
            {
                var brandProfiles = _cameraCatalog.Profiles
                    .Where(p => string.Equals(p.Brand, brand, StringComparison.OrdinalIgnoreCase) && MatchesCam(p))
                    .ToList();
                if (brandProfiles.Count == 0) continue;
                totalShown += brandProfiles.Count;

                DrawDropdownBrandHeader(brand.ToUpperInvariant(), GetCameraBrandAccent(brand), brandProfiles.Count);

                foreach (var prof in brandProfiles)
                {
                    bool isSel = string.Equals(look.CameraProfileId, prof.Id, StringComparison.OrdinalIgnoreCase);
                    bool isFav = IsCameraFavorite(prof.Id);
                    string prefix = isFav ? "  ★ " : "    ";
                    if (ImGui.Selectable($"{prefix}{prof.Name}##cam_{prof.Id}", isSel))
                        _state.ApplyCameraProfile(prof);
                    if (isSel) ImGui.SetItemDefaultFocus();
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        ToggleCameraFavorite(prof.Id);
                    if (ImGui.IsItemHovered())
                    {
                        string favHint = isFav ? "(Right-click to unfavorite)" : "(Right-click to pin Favorite ★)";
                        string desc = string.IsNullOrWhiteSpace(prof.Description) ? favHint : $"{prof.Description}\n{favHint}";
                        ImGui.SetTooltip($"[{prof.Brand}] {prof.Name}\n{desc}");
                    }
                }
            }

            if (totalShown == 0)
                ImGui.TextDisabled("  No camera profiles match your search.");

            ImGui.EndCombo();
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        float pStr = look.ProfileStrength;
        if (SliderWithUndo("Camera Profile Intensity", ref pStr, 0f, 1f, "%.2f")) look.ProfileStrength = pStr;

        if (_hdrExrIpc != null && _captureHdrExr != null && _config != null && _config.EnableExperimentalFeatures)
        {
            if (StudioTheme.GlassCollapsingHeader("16-Bit RAW HDR (.exr) Export [Experimental]", StudioTheme.AccentColor))
            {
                bool hdrEnabled = _config.EnablePreTonemapHdr;
                bool hdrReady   = hdrEnabled && _engineV2Ipc?.PreTonemapState == EngineV2FeatureState.Active;
                string detDir   = _getDetectedScreenshotDir?.Invoke() ?? string.Empty;
                string outDir   = _hdrExrIpc.ResolveOutputDirectory(_config.HdrExrOutputDir, detDir);

                if (!hdrEnabled)
                {
                    ImGui.TextColored(StudioTheme.StatusAmber, "Pre-Tonemap Linear HDR is currently OFF.");
                    if (ImGui.SmallButton("Enable Pre-Tonemap HDR##cam_exr_en"))
                    {
                        _config.EnablePreTonemapHdr = true;
                        _saveConfig?.Invoke();
                    }
                    ImGui.SameLine(0, 8f);
                    ImGui.TextDisabled("Required to capture unclipped >1.0 linear HDR RAW.");
                }
                else
                {
                    bool canCap = hdrReady && !_hdrExrIpc.IsCapturePending;
                    ImGui.BeginDisabled(!canCap);
                    string btnLabel = _hdrExrIpc.IsCapturePending
                        ? "Writing 16-Bit RAW EXR..."
                        : "Capture 16-Bit RAW (.exr)##cam_exr_cap";
                    if (ImGui.Button(btnLabel))
                        _statusToast = _captureHdrExr();
                    ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Captures FFXIV's unclipped Pre-Tonemap 16-bit Linear HDR frame (zero UI, Rec.709 OpenEXR 2.0) for Lightroom, Photoshop, DaVinci Resolve or Blender.\nChat command / macro: /lumia exr");

                    ImGui.SameLine(0, 6f);
                    if (ImGui.Button("Open Folder##cam_exr_open"))
                    {
                        if (!SafeShellHelper.TryOpenDirectory(outDir, createIfMissing: true, out string openErr))
                            _statusToast = openErr;
                    }

                    ImGui.SameLine(0, 8f);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled("/lumia exr");

                    if (!hdrReady)
                        ImGui.TextColored(StudioTheme.StatusAmber, "Waiting for active 3D scene Pre-Tonemap HDR buffer...");
                    else if (!string.IsNullOrEmpty(_hdrExrIpc.LastStatus))
                    {
                        Vector4 stCol = _hdrExrIpc.IsCapturePending
                            ? StudioTheme.StatusAmber
                            : (_hdrExrIpc.LastCaptureSucceeded ? StudioTheme.StatusGreen : StudioTheme.StatusRed);
                        ImGui.TextColored(stCol, _hdrExrIpc.LastStatus);
                    }
                }
            }
        }

        if (StudioTheme.GlassCollapsingHeader("Optical Lens Character (Linear Space)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float mc = cam.MicroContrast;
            if (SliderWithUndo("8-Tap Micro-Contrast (3D Pop)", ref mc, 0f, 1f, "%.2f")) cam.MicroContrast = mc;
            float vig = cam.VignetteStrength;
            if (SliderWithUndo("Linear Cos^4 Vignette", ref vig, 0f, 1f, "%.2f")) cam.VignetteStrength = vig;
            float vigR = cam.VignetteRadius;
            if (SliderWithUndo("Vignette Radius", ref vigR, 0.35f, 1.50f, "%.2f")) cam.VignetteRadius = vigR;
            float hal = cam.HalationStrength;
            if (SliderWithUndo("12-Tap Optical Halation", ref hal, 0f, 1f, "%.2f", 0f)) cam.HalationStrength = hal;

            ImGui.BeginDisabled(cam.HalationStrength <= 0.001f);
            float ht = cam.HalationThreshold;
            if (SliderWithUndo("Halation Threshold", ref ht, 0.40f, 1.00f, "%.2f")) cam.HalationThreshold = ht;
            float hr = cam.HalationRadius;
            if (SliderWithUndo("Halation Radius", ref hr, 0.40f, 2.50f, "%.2f")) cam.HalationRadius = hr;
            Vector3 hTint = cam.HalationTint;
            if (ColorEdit3WithUndo("Halation Tint", ref hTint)) cam.HalationTint = hTint;
            ImGui.EndDisabled();
        }

        if (StudioTheme.GlassCollapsingHeader("HDR Bloom & Optical Convolution PSF (6-Mip Pyramid)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float blAvailW = ImGui.GetContentRegionAvail().X;
            const float blGap = 4f;
            float blPillW = MathF.Max(44f, MathF.Floor((blAvailW - blGap * 5f) / 6f));
            string[] bloomLabels = ["Off", "Subtle", "Dreamy", "Golden", "Neon", "Optical PSF"];
            string[] bloomTips =
            [
                "Off (0% GPU cost)",
                "Subtle Cinema — Clean highlight bloom for portraits & film stills",
                "Solaris Dreamy — Wide luminous full-scene atmosphere",
                "Golden Haze — Warm sunlit glow with golden tint",
                "Neon Glow — High-contrast cyberpunk / night glow",
                "Optical Convolution PSF — Physical camera lens Point Spread Function:\ncrisp pinpoint specular core + exponential veil + subtle glass spectral dispersion & 6-blade diffraction sparkle (deep blacks preserved).",
            ];
            int activeBloom = look.BloomIntensity <= 0.001f ? 0
                : (look.BloomBlendMode >= 2 ? 5
                : (look.BloomTint.Z < 0.85f ? 3
                : (look.BloomHdrBoost >= 1.25f ? 4
                : (look.BloomBlendMode == 1 ? 2 : 1))));

            for (int b = 0; b < 6; b++)
            {
                if (b > 0) ImGui.SameLine(0, blGap);
                if (StudioTheme.DrawOptionPill($"##bloom_p_{b}", bloomLabels[b], new Vector2(blPillW, 24f), activeBloom == b, StudioTheme.AccentColor, bloomTips[b]))
                {
                    _state.PushUndo();
                    switch (b)
                    {
                        case 0:
                            look.BloomIntensity = 0f;
                            look.BloomShowOnly = false;
                            break;
                        case 1:
                            look.BloomIntensity = 0.28f;
                            look.BloomThreshold = 0.52f;
                            look.BloomExposure = 0.25f;
                            look.BloomRadius = 0.90f;
                            look.BloomSaturation = 1.10f;
                            look.BloomSoftKnee = 0.70f;
                            look.BloomBlendMode = 0;
                            look.BloomTint = Vector3.One;
                            look.BloomHdrBoost = 1.0f;
                            break;
                        case 2:
                            look.BloomIntensity = 0.55f;
                            look.BloomThreshold = 0.12f;
                            look.BloomExposure = 0.45f;
                            look.BloomRadius = 1.45f;
                            look.BloomSaturation = 1.18f;
                            look.BloomSoftKnee = 0.85f;
                            look.BloomBlendMode = 1;
                            look.BloomTint = Vector3.One;
                            look.BloomHdrBoost = 1.10f;
                            break;
                        case 3:
                            look.BloomIntensity = 0.62f;
                            look.BloomThreshold = 0.22f;
                            look.BloomExposure = 0.55f;
                            look.BloomRadius = 1.55f;
                            look.BloomSaturation = 1.30f;
                            look.BloomSoftKnee = 0.80f;
                            look.BloomBlendMode = 1;
                            look.BloomTint = new Vector3(1.00f, 0.88f, 0.72f);
                            look.BloomHdrBoost = 1.15f;
                            break;
                        case 4:
                            look.BloomIntensity = 0.68f;
                            look.BloomThreshold = 0.45f;
                            look.BloomExposure = 0.80f;
                            look.BloomRadius = 1.15f;
                            look.BloomSaturation = 1.45f;
                            look.BloomSoftKnee = 0.60f;
                            look.BloomBlendMode = 0;
                            look.BloomTint = Vector3.One;
                            look.BloomHdrBoost = 1.35f;
                            break;
                        case 5:
                            look.BloomIntensity = 0.52f;
                            look.BloomThreshold = 0.55f;
                            look.BloomExposure = 0.65f;
                            look.BloomRadius = 1.25f;
                            look.BloomSaturation = 1.18f;
                            look.BloomSoftKnee = 0.55f;
                            look.BloomBlendMode = 2;
                            look.BloomTint = Vector3.One;
                            look.BloomHdrBoost = 1.35f;
                            look.BloomConvCore = 0.65f;
                            look.BloomChromaDispersion = 0.30f;
                            look.BloomStarStrength = 0.22f;
                            look.BloomStarBlades = 0;
                            break;
                    }
                }
            }

            float bInt = look.BloomIntensity;
            if (SliderWithUndo("Bloom Intensity", ref bInt, 0f, 2.0f, "%.2f", 0f)) look.BloomIntensity = bInt;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("6-Mip HDR Pyramidal Bloom (runs in linear Pre-Tonemap space using Native HDR when active).\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(look.BloomIntensity <= 0.001f);
            int bMode = Math.Clamp(look.BloomBlendMode, 0, BloomBlendModes.Length - 1);
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Bloom Blend Mode", ref bMode, BloomBlendModes, BloomBlendModes.Length))
            {
                _state.PushUndo();
                look.BloomBlendMode = bMode;
            }

            if (look.BloomBlendMode >= 2)
            {
                ImGui.Indent(10f);
                float convCore = look.BloomConvCore;
                if (SliderWithUndo("PSF Core Focus##bl_core", ref convCore, 0f, 1f, "%.2f", 0.55f))
                    look.BloomConvCore = convCore;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Controls the optical Point Spread Function curve.\nLower = Wider cinema veiling glare · Higher = Razor-crisp pinpoint specular core with dark-safe shadows.\nRight-click to reset.");

                float chromaDisp = look.BloomChromaDispersion;
                if (SliderWithUndo("Spectral Glass Dispersion##bl_chr", ref chromaDisp, 0f, 1f, "%.2f", 0.25f))
                    look.BloomChromaDispersion = chromaDisp;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Physical glass optical dispersion inside the bloom halo (Red scatters slightly wider than Blue, like real coated cinema lenses).\nRight-click to reset.");

                float starStr = look.BloomStarStrength;
                if (SliderWithUndo("Aperture Starburst##bl_star", ref starStr, 0f, 1f, "%.2f", 0f))
                    look.BloomStarStrength = starStr;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Optical aperture blade diffraction spikes on bright HDR light sources (lamps, stars, crystals, Neon Orbs).\n0.00 = Zero-cost OFF. Right-click to reset.");

                if (look.BloomStarStrength > 0.001f)
                {
                    int bladeIdx = Math.Clamp(look.BloomStarBlades, 0, BloomStarBladeModes.Length - 1);
                    ImGui.SetNextItemWidth(220);
                    if (ImGui.Combo("Diffraction Pattern##bl_bld", ref bladeIdx, BloomStarBladeModes, BloomStarBladeModes.Length))
                    {
                        _state.PushUndo();
                        look.BloomStarBlades = bladeIdx;
                    }
                }
                ImGui.Unindent(10f);
            }

            float bRad = look.BloomRadius;
            if (SliderWithUndo("Bloom Radius / Spread", ref bRad, 0.15f, 2.0f, "%.2f", 1.05f)) look.BloomRadius = bRad;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Controls multi-octave spread from tight specular sparkle to wide dreamy Solaris atmosphere.");

            float bExp = look.BloomExposure;
            if (SliderWithUndo("HDR Exposure (EV)", ref bExp, -2.0f, 2.5f, "%+.2f EV", 0f)) look.BloomExposure = bExp;

            float bThr = look.BloomThreshold;
            if (SliderWithUndo("Highlight Threshold", ref bThr, 0.0f, 1.25f, "%.2f", 0.35f)) look.BloomThreshold = bThr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0.00 = Dreamy full-scene Solaris atmosphere.\n0.40 - 0.85 = Clean cinema highlight bloom.");

            float bKnee = look.BloomSoftKnee;
            if (SliderWithUndo("Threshold Soft Knee", ref bKnee, 0.0f, 1.0f, "%.2f", 0.65f)) look.BloomSoftKnee = bKnee;

            float bSat = look.BloomSaturation;
            if (SliderWithUndo("Bloom Saturation", ref bSat, 0.0f, 2.0f, "%.2f", 1.15f)) look.BloomSaturation = bSat;

            float bHdr = look.BloomHdrBoost;
            if (SliderWithUndo("HDR Headroom Boost", ref bHdr, 0.0f, 2.0f, "%.2f", 1.0f)) look.BloomHdrBoost = bHdr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Controls strength of Native Pre-Tonemap HDR peaks (or Inverse-Reinhard lift in SDR mode).");

            Vector3 bTint = look.BloomTint;
            if (ColorEdit3WithUndo("Bloom Tint", ref bTint)) look.BloomTint = bTint;

            bool showOnly = look.BloomShowOnly;
            if (ImGui.Checkbox("Show Bloom Buffer Only (Debug Preview)", ref showOnly))
                look.BloomShowOnly = showOnly;
            ImGui.EndDisabled();
        }

        if (StudioTheme.GlassCollapsingHeader("Spectral Chromatic Aberration (Optical Prism)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float caStr = look.CaStrength;
            if (SliderWithUndo("Chromatic Aberration", ref caStr, -1.0f, 1.0f, "%+.2f", 0f)) look.CaStrength = caStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lateral optical lens color dispersion.\nPositive = Red outward / Blue inward; Negative = Inverted prism.\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(MathF.Abs(look.CaStrength) <= 0.001f);
            int caMode = look.CaMode;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Dispersion Style", ref caMode, CaModes, CaModes.Length))
            {
                _state.PushUndo();
                look.CaMode = caMode;
            }

            float caFall = look.CaEdgeFalloff;
            if (SliderWithUndo("Center Safe Zone (Edge Falloff)", ref caFall, 0.0f, 1.0f, "%.2f", 0.20f)) look.CaEdgeFalloff = caFall;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0.00 = Full-frame uniform dispersion (great for 9:16 vertical portraits).\nHigher values keep the center sharp while fringes appear near frame edges.");

            float caSat = look.CaFringeSat;
            if (SliderWithUndo("Fringe Intensity / Saturation", ref caSat, 0.5f, 2.0f, "%.2f", 1.0f)) look.CaFringeSat = caSat;

            if (ImGui.SmallButton("Reset Chromatic Aberration"))
            {
                _state.PushUndo();
                look.CaStrength = 0f;
                look.CaMode = 0;
                look.CaEdgeFalloff = 0.20f;
                look.CaFringeSat = 1.0f;
            }
            ImGui.EndDisabled();
        }

        // Opsi 1: Edge-Aware Anti-Aliasing (Mode Pills + Clean Hide on Off)
        if (StudioTheme.GlassCollapsingHeader("Edge-Aware Anti-Aliasing & Micro-Sharpen", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 5f;
            float pillW = MathF.Max(74f, MathF.Floor((availW - gap * 2f) / 3f));
            string[] aaModes = ["Off", "Crisp", "Ultra"];
            string[] aaTips =
            [
                "Off (0% GPU cost — ideal when using DLSS or 8K Hotsampling)",
                "Crisp (5-step Luma + Depth Edge AA — smooths hair, outfits & Stage Depth edges while keeping skin/eyes sharp)",
                "Ultra (9-step Subpixel Edge AA — strongest smoothing for 1080p/1440p without DLSS)",
            ];

            for (int m = 0; m < 3; m++)
            {
                if (m > 0) ImGui.SameLine(0, gap);
                bool active = look.AaMode == m;
                if (StudioTheme.DrawOptionPill($"##aaMode_{m}", aaModes[m], new Vector2(pillW, 24f), active, StudioTheme.AccentColor, aaTips[m]))
                {
                    if (look.AaMode != m)
                    {
                        _state.PushUndo();
                        look.AaMode = m;
                        if (m == 0) look.AaDebugEdges = false;
                    }
                }
            }

            ImGui.BeginDisabled(look.AaMode == 0);
            float aaStr = look.AaStrength;
            if (SliderWithUndo("AA Strength", ref aaStr, 0.0f, 1.0f, "%.2f", 0.85f)) look.AaStrength = aaStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Overall anti-aliasing blend strength on detected edges. Right-click to reset.");

            float aaThr = look.AaThreshold;
            if (SliderWithUndo("Edge Threshold", ref aaThr, 0.02f, 0.25f, "%.3f", 0.06f)) look.AaThreshold = aaThr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lower = detects finer hair strands & fabric edges.\nHigher = smooths only strong high-contrast silhouettes.");

            float aaShp = look.AaSharpness;
            if (SliderWithUndo("Micro-Sharpen (CAS)", ref aaShp, 0.0f, 1.0f, "%.2f", 0.25f)) look.AaSharpness = aaShp;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Halo-free adaptive detail recovery (restores eyelashes, iris catchlights & embroidery after AA).");

            bool dbgEdges = look.AaDebugEdges;
            if (ImGui.Checkbox("Show Edges (Debug)##aa_dbg", ref dbgEdges))
                look.AaDebugEdges = dbgEdges;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Visualizes detected edges live:\nCyan = Luma edges | Magenta = Depth silhouette edges.");

            ImGui.SameLine(0, 12);
            if (ImGui.SmallButton("Reset##aa_rst"))
            {
                _state.PushUndo();
                look.AaMode = 0;
                look.AaStrength = 0.85f;
                look.AaThreshold = 0.06f;
                look.AaSharpness = 0.25f;
                look.AaDebugEdges = false;
            }
            ImGui.EndDisabled();
        }

        // Opsi 1: Organic Film Grain (ISO Stock Pills + 4 Sliders + 24fps Cinema Motion)
        if (StudioTheme.GlassCollapsingHeader("Organic Film Grain (35mm / Medium Format)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 5f;
            float pillW = MathF.Max(58f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] isoLabels = ["Off", "ISO 100", "ISO 400", "ISO 3200"];
            string[] isoTips =
            [
                "Off (0% GPU cost)",
                "ISO 100 — Fine Medium Format crystal grain (clean portraits & studio)",
                "ISO 400 — Classic 35mm Portra / Gold organic grain balance",
                "ISO 3200 — Expressive high-ISO 35mm documentary / vintage film texture",
            ];
            var goldAccent = new Vector4(0.98f, 0.78f, 0.34f, 1f);

            int activeStock = look.GrainAmount <= 0.001f ? 0
                : (look.GrainAmount < 0.24f && look.GrainSize <= 1.10f ? 1
                : (look.GrainAmount < 0.48f ? 2 : 3));

            for (int i = 0; i < 4; i++)
            {
                if (i > 0) ImGui.SameLine(0, gap);
                bool active = activeStock == i;
                if (StudioTheme.DrawOptionPill($"##grainIso_{i}", isoLabels[i], new Vector2(pillW, 24f), active, StudioTheme.AccentColor, isoTips[i]))
                {
                    _state.PushUndo();
                    switch (i)
                    {
                        case 0:
                            look.GrainAmount = 0.0f;
                            break;
                        case 1:
                            look.GrainAmount = 0.16f;
                            look.GrainSize = 0.90f;
                            look.GrainColor = 0.15f;
                            look.GrainHighlightProtect = 0.75f;
                            break;
                        case 2:
                            look.GrainAmount = 0.32f;
                            look.GrainSize = 1.35f;
                            look.GrainColor = 0.30f;
                            look.GrainHighlightProtect = 0.65f;
                            break;
                        case 3:
                            look.GrainAmount = 0.62f;
                            look.GrainSize = 2.05f;
                            look.GrainColor = 0.45f;
                            look.GrainHighlightProtect = 0.50f;
                            break;
                    }
                }
            }

            float gAmt = look.GrainAmount;
            if (SliderWithUndo("Grain Amount", ref gAmt, 0.0f, 1.0f, "%.2f", 0.0f)) look.GrainAmount = gAmt;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Organic multi-octave film grain intensity.\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(look.GrainAmount <= 0.001f);
            float gSz = look.GrainSize;
            if (SliderWithUndo("Grain Size", ref gSz, 0.50f, 3.00f, "%.2fx", 1.35f)) look.GrainSize = gSz;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Resolution-independent crystal size (stays identical across 1080p, 4K & 8K hotsampling).");

            float gCol = look.GrainColor;
            if (SliderWithUndo("Color Chroma", ref gCol, 0.0f, 1.0f, "%.2f", 0.30f)) look.GrainColor = gCol;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0.00 = Pure Monochrome Silver Halide grain (Leica Monochrom / Acros).\n0.25-0.45 = Subtle Kodak/Fuji RGB dye-cloud color grain.");

            float gHi = look.GrainHighlightProtect;
            if (SliderWithUndo("Highlight Protect", ref gHi, 0.0f, 1.0f, "%.2f", 0.65f)) look.GrainHighlightProtect = gHi;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Keeps bright skies and specular highlights clean while preserving organic texture in midtones & shadows.");

            bool gAnim = look.GrainAnimated;
            if (ImGui.Checkbox("Animate 24fps (Cinema)##grain_anim", ref gAnim))
            {
                _state.PushUndo();
                look.GrainAnimated = gAnim;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("OFF (default): Static grain — 100% compatible with Optical Stack captures.\nON: Authentic 24fps breathing 35mm cinema grain for live/video.");

            ImGui.SameLine(0, 12);
            if (ImGui.SmallButton("Reset##grain_rst"))
            {
                _state.PushUndo();
                look.GrainAmount = 0.0f;
                look.GrainSize = 1.35f;
                look.GrainColor = 0.30f;
                look.GrainHighlightProtect = 0.65f;
                look.GrainAnimated = false;
            }
            ImGui.EndDisabled();
        }

        // Opsi 1: Cinematic Optical Finish — Black Pro-Mist Diffusion & Anamorphic Streak
        if (StudioTheme.GlassCollapsingHeader("Black Pro-Mist & Anamorphic Streak", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 5f;
            float pillW = MathF.Max(56f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] optLabels = ["Off", "Pro-Mist", "Streak", "Cinema"];
            string[] optTips =
            [
                "Off — Zero-cost bypass for both Black Pro-Mist & Anamorphic Streak.",
                "Black Pro-Mist 1/4 — Softens skin speculars & bright lights while keeping shadows rich and punchy.",
                "Anamorphic Streak — Classic Panavision blue horizontal cinema lens flare on bright lamps & highlights.",
                "Cinema Dual — Balanced Black Pro-Mist + Anamorphic Streak (ideal for CineStill 800T & night scenes).",
            ];
            (float pmStr, float pmSpr, float stStr, float stLen, float stThr)[] optPresets =
            [
                (0.00f, 1.00f, 0.00f, 1.00f, 0.78f),
                (0.38f, 1.05f, 0.00f, 1.00f, 0.78f),
                (0.00f, 1.00f, 0.55f, 1.15f, 0.76f),
                (0.35f, 1.05f, 0.45f, 1.10f, 0.78f),
            ];

            int activeOpt = -1;
            if (look.ProMistStrength <= 0.005f && look.StreakStrength <= 0.005f)
            {
                activeOpt = 0;
            }
            else if (look.ProMistStrength > 0.005f && look.StreakStrength <= 0.005f)
            {
                activeOpt = 1;
            }
            else if (look.ProMistStrength <= 0.005f && look.StreakStrength > 0.005f)
            {
                activeOpt = 2;
            }
            else
            {
                activeOpt = 3;
            }

            var tealAccent = new Vector4(0.24f, 0.84f, 0.74f, 1f);
            var blueAccent = new Vector4(0.36f, 0.68f, 1.00f, 1f);
            var dl = ImGui.GetWindowDrawList();

            for (int i = 0; i < 4; i++)
            {
                if (i > 0) ImGui.SameLine(0, gap);
                bool active = activeOpt == i;
                if (StudioTheme.DrawOptionPill($"##optFin_{i}", optLabels[i], new Vector2(pillW, 24f), active, StudioTheme.AccentColor, optTips[i]))
                {
                    _state.PushUndo();
                    var pv = optPresets[i];
                    look.ProMistStrength = pv.pmStr;
                    look.ProMistSpread = pv.pmSpr;
                    look.StreakStrength = pv.stStr;
                    look.StreakLength = pv.stLen;
                    look.StreakThreshold = pv.stThr;
                }
            }

            // Black Pro-Mist sliders
            float pmStr = look.ProMistStrength;
            if (SliderWithUndo("Black Pro-Mist##opt_pm", ref pmStr, 0.0f, 1.0f, "%.2f", 0.0f)) look.ProMistStrength = pmStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Shadow-preserving glass diffusion filter — softens highlight glow & skin speculars without lifting blacks.");

            ImGui.BeginDisabled(look.ProMistStrength <= 0.005f);
            float pmSpr = look.ProMistSpread;
            if (SliderWithUndo("Diffusion Spread##opt_pms", ref pmSpr, 0.25f, 2.0f, "%.2fx", 1.0f)) look.ProMistSpread = pmSpr;
            ImGui.EndDisabled();

            // Anamorphic Streak sliders
            float stStr = look.StreakStrength;
            if (SliderWithUndo("Anamorphic Streak##opt_st", ref stStr, 0.0f, 1.5f, "%.2f", 0.0f)) look.StreakStrength = stStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Horizontal cinema lens flare on bright lamps, lanterns & HDR peaks.");

            ImGui.BeginDisabled(look.StreakStrength <= 0.005f);
            float stLen = look.StreakLength;
            if (SliderWithUndo("Streak Length##opt_stl", ref stLen, 0.20f, 2.0f, "%.2fx", 1.0f)) look.StreakLength = stLen;

            float stThr = look.StreakThreshold;
            if (SliderWithUndo("Streak Threshold##opt_sth", ref stThr, 0.35f, 1.25f, "%.2f", 0.78f)) look.StreakThreshold = stThr;

            float stAng = look.StreakAngle;
            if (SliderWithUndo("Streak Angle##opt_sta", ref stAng, -90.0f, 90.0f, "%.0f°", 0.0f)) look.StreakAngle = stAng;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0° = Classic Horizontal Panavision.\n±15°–45° = Creative Diagonal Streak.\n±90° = Vertical.");

            bool stRoll = look.StreakFollowRoll;
            if (ImGui.Checkbox("Auto-Follow Camera Roll (Vertical Portrait Safe)##opt_stroll", ref stRoll))
            {
                _state.PushUndo();
                look.StreakFollowRoll = stRoll;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically rotates the streak with GPose camera roll (±90° / Dutch angle)\nso flares stay horizontal across upright 9:16 vertical portraits!");

            Vector3 stTint = look.StreakTint;
            if (ColorEdit3WithUndo("Streak Tint##opt_stc", ref stTint)) look.StreakTint = stTint;

            // Quick Cinema Coating Swatches (Blue / Warm Gold / Neutral) + Reset — Unified Equal-Width Pill Row
            float coatW = ImGui.GetContentRegionAvail().X;
            const float cGap = 4f;
            float cPillW = MathF.Max(58f, MathF.Floor((coatW - cGap * 3f) / 4f));
            bool isBlue = Vector3.Distance(look.StreakTint, new Vector3(0.38f, 0.70f, 1.00f)) < 0.05f;
            bool isGold = Vector3.Distance(look.StreakTint, new Vector3(1.00f, 0.76f, 0.42f)) < 0.05f;
            bool isNeut = Vector3.Distance(look.StreakTint, new Vector3(1.00f, 0.98f, 0.95f)) < 0.05f;

            if (StudioTheme.DrawOptionPill("##opt_cb", "Cinema Blue", new Vector2(cPillW, 24f), isBlue, StudioTheme.AccentColor, "Classic Panavision cyan-blue lens coating."))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(0.38f, 0.70f, 1.00f);
            }
            ImGui.SameLine(0, cGap);
            if (StudioTheme.DrawOptionPill("##opt_cg", "Warm Gold", new Vector2(cPillW, 24f), isGold, StudioTheme.AccentColor, "Amber vintage anamorphic lens coating."))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(1.00f, 0.76f, 0.42f);
            }
            ImGui.SameLine(0, cGap);
            if (StudioTheme.DrawOptionPill("##opt_cn", "Neutral", new Vector2(cPillW, 24f), isNeut, StudioTheme.AccentColor, "Clean white neutral anamorphic flare."))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(1.00f, 0.98f, 0.95f);
            }
            ImGui.EndDisabled();

            ImGui.SameLine(0, cGap);
            if (StudioTheme.DrawOptionPill("##opt_fin_rst", "Reset", new Vector2(coatW - cPillW * 3f - cGap * 3f, 24f), false, StudioTheme.AccentColor, "Reset Black Pro-Mist & Anamorphic Streak."))
            {
                _state.PushUndo();
                look.ProMistStrength = 0.0f;
                look.ProMistSpread = 1.0f;
                look.StreakStrength = 0.0f;
                look.StreakLength = 1.0f;
                look.StreakThreshold = 0.78f;
                look.StreakAngle = 0.0f;
                look.StreakFollowRoll = true;
                look.StreakTint = new Vector3(0.38f, 0.70f, 1.00f);
            }
        }

        // Opsi 1: Procedural Analog Light Leaks & Crystal Prism
        if (StudioTheme.GlassCollapsingHeader("Analog Light Leaks & Crystal Prism", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 5f;
            float pillW = MathF.Max(54f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] leakLabels = ["Off", "Edge", "Corner", "Prism"];
            string[] leakTips =
            [
                "Off — Zero-cost bypass.",
                "Warm Edge Burn (35mm) — Classic Kodak crimson-to-amber film-gate light leak along the frame edge.",
                "Golden Corner Flare — Warm diagonal sun flare + subtle vintage lens ghost from any corner.",
                "Crystal Prism — Soft glass-bevel rainbow dispersion & refraction at the lens corner.",
            ];
            var coralAccent = new Vector4(1.00f, 0.54f, 0.36f, 1f);
            var dl = ImGui.GetWindowDrawList();

            int activeLeak = (look.LeakStyle > 0 && look.LeakIntensity > 0.005f) ? Math.Clamp(look.LeakStyle, 1, 3) : 0;

            for (int i = 0; i < 4; i++)
            {
                if (i > 0) ImGui.SameLine(0, gap);
                bool active = activeLeak == i;
                if (StudioTheme.DrawOptionPill($"##leakStyle_{i}", leakLabels[i], new Vector2(pillW, 24f), active, StudioTheme.AccentColor, leakTips[i]))
                {
                    _state.PushUndo();
                    if (i == 0)
                    {
                        look.LeakStyle = 0;
                        look.LeakIntensity = 0.0f;
                    }
                    else
                    {
                        look.LeakStyle = i;
                        if (look.LeakIntensity <= 0.01f)
                            look.LeakIntensity = i == 2 ? 0.50f : 0.45f;
                        if (i == 1 && look.LeakAngle == 0f) look.LeakSpread = 0.55f;
                        else if (i == 2) look.LeakSpread = 0.60f;
                        else if (i == 3) look.LeakSpread = 0.52f;
                    }
                }
            }

            float lkInt = look.LeakIntensity;
            if (SliderWithUndo("Leak Intensity##lk_int", ref lkInt, 0.0f, 1.0f, "%.2f", 0.0f))
            {
                look.LeakIntensity = lkInt;
                if (lkInt > 0.005f && look.LeakStyle == 0)
                    look.LeakStyle = 1;
            }

            ImGui.BeginDisabled(look.LeakStyle == 0 || look.LeakIntensity <= 0.005f);
            float lkAng = look.LeakAngle;
            if (SliderWithUndo("Angle / Side##lk_ang", ref lkAng, 0.0f, 360.0f, "%.0f°", 0.0f))
                look.LeakAngle = lkAng;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Rotates which edge or corner the light leak enters from (works in Landscape & Vertical GPose).");

            float lkSpr = look.LeakSpread;
            if (SliderWithUndo("Spread##lk_spr", ref lkSpr, 0.15f, 1.0f, "%.2f", 0.55f))
                look.LeakSpread = lkSpr;

            if (ImGui.SmallButton("Shuffle Angle##lk_shuf"))
            {
                _state.PushUndo();
                look.LeakAngle = (look.LeakAngle + 137.5f) % 360f;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Jumps to a fresh entry edge/corner angle using the golden angle.");
            ImGui.EndDisabled();

            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Reset##lk_rst"))
            {
                _state.PushUndo();
                look.LeakStyle = 0;
                look.LeakIntensity = 0.0f;
                look.LeakAngle = 0.0f;
                look.LeakSpread = 0.55f;
            }
        }

        if (StudioTheme.GlassCollapsingHeader("Sensor Color Science & Tone Tuning (Data-Driven ISP)", StudioTheme.AccentColor))
        {
            float dens = cam.ColorDensity;
            if (SliderWithUndo("16-Bit Color Density (Sky/Foliage)", ref dens, 0f, 1f, "%.2f")) cam.ColorDensity = dens;
            float skin = cam.SkinProtect;
            if (SliderWithUndo("Skin Protect / Warmth", ref skin, 0f, 1f, "%.2f")) cam.SkinProtect = skin;
            float csat = cam.CamSatScale;
            if (SliderWithUndo("Sensor Saturation Scale", ref csat, 0f, 1.5f, "%.2f")) cam.CamSatScale = csat;
            float knee = cam.KneeStart;
            if (SliderWithUndo("Highlight Knee Start", ref knee, 0.30f, 0.90f, "%.2f")) cam.KneeStart = knee;
            float roll = cam.RollOffStrength;
            if (SliderWithUndo("Highlight Roll-Off", ref roll, 0f, 1f, "%.2f")) cam.RollOffStrength = roll;
            float hdes = cam.HighlightDesat;
            if (SliderWithUndo("Highlight Desaturation", ref hdes, 0f, 1f, "%.2f")) cam.HighlightDesat = hdes;
            float toe = cam.ShadowToe;
            if (SliderWithUndo("Shadow Toe / Matte Lift", ref toe, -0.20f, 0.30f, "%+.3f")) cam.ShadowToe = toe;
            float bw = cam.BWStrength;
            if (SliderWithUndo("Monochrome B&W Strength", ref bw, 0f, 1f, "%.2f", 0f)) cam.BWStrength = bw;

            ImGui.BeginDisabled(cam.BWStrength <= 0.001f);
            Vector3 bwMix = cam.BWMix;
            if (DragFloat3WithUndo("B&W Channel Mix (R, G, B)", ref bwMix, 0.01f, 0f, 1f)) cam.BWMix = bwMix;
            ImGui.EndDisabled();

            if (ImGui.TreeNode("3x3 Sensor Color Matrix (Advanced)"))
            {
                Vector3 r0 = cam.MatrixRow0, r1 = cam.MatrixRow1, r2 = cam.MatrixRow2;
                if (DragFloat3WithUndo("Red Row", ref r0, 0.005f, -0.5f, 1.5f)) cam.MatrixRow0 = r0;
                if (DragFloat3WithUndo("Green Row", ref r1, 0.005f, -0.5f, 1.5f)) cam.MatrixRow1 = r1;
                if (DragFloat3WithUndo("Blue Row", ref r2, 0.005f, -0.5f, 1.5f)) cam.MatrixRow2 = r2;
                ImGui.TreePop();
            }
        }

        ImGui.PopItemWidth();
        if (!string.IsNullOrEmpty(_statusToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_statusToast);
            ImGui.PopStyleColor();
        }
    }

    // ========================================================================
    //  TAB 2 — LENS OPTICS & 3D TARGET EYE-AF DOF (NO RIGHT-CLICK RESET)
    // ========================================================================
    private void DrawLensDofTab(float effectiveFocalMm)
    {
        var opt = _state.Current.Optics;

        float syncRowY = ImGui.GetCursorPosY();
        float syncRightX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        Vector2 syncRstSize = new(26f, 22f);

        bool autoSync = _state.AutoSyncLensWithCamera;
        if (ImGui.Checkbox("Auto-Sync Sensor & Lens on Camera Change", ref autoSync))
            _state.AutoSyncLensWithCamera = autoSync;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("OFF (Default): Switching Camera ISP keeps your current Lens & DoF unchanged.\nStarter Looks in Presets always apply their signature Lens & DoF.");

        ImGui.SameLine(0, 8);
        float rstLensX = MathF.Max(ImGui.GetCursorPosX(), syncRightX - syncRstSize.X);
        ImGui.SetCursorPos(new Vector2(rstLensX, syncRowY));
        if (StudioIconButtons.DrawToolResetButton("##dof_rst_lens", syncRstSize,
            "Reset Sensor & Lens to Current Camera's Signature Lens\n(Undoable via Undo button)"))
            _state.ResetOpticsToCurrentCamera();

        ImGui.SetCursorPosY(syncRowY + MathF.Max(ImGui.GetFrameHeight(), syncRstSize.Y) + 4f);

        ImGui.Separator();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (_stackedDof != null && StudioTheme.GlassCollapsingHeader("GPose Optical Stack & Pixel-Shift Super-Resolution", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool inGpose = _clientState.IsGPosing;
            bool isBusy = _stackedDof.Phase != OpticalStackPhase.Idle;
            bool isPixelShift = _stackedDof.Mode == OpticalStackMode.PixelShiftSuperRes;

            // Mode selector pills: Optical Bokeh Stack | Pixel-Shift Super-Res (SSAA)
            float stkAvailW = ImGui.GetContentRegionAvail().X;
            const float stkGap = 5f;
            float stkPillW = MathF.Max(110f, MathF.Floor((stkAvailW - stkGap) * 0.5f));
            if (isBusy) ImGui.BeginDisabled();
            if (StudioTheme.DrawOptionPill("##stk_mode_bokeh", "Optical Bokeh Stack", new Vector2(stkPillW, 24f), !isPixelShift, StudioTheme.AccentColor,
                "Steps camera across physical lens aperture for 100% real optical bokeh with ZERO hair/transparency haloing (requires Lens DoF ON)."))
                _stackedDof.Mode = OpticalStackMode.OpticalBokeh;
            ImGui.SameLine(0, stkGap);
            if (StudioTheme.DrawOptionPill("##stk_mode_ps", "Pixel-Shift Super-Res (SSAA)", new Vector2(stkPillW, 24f), isPixelShift, StudioTheme.AccentColor,
                "Sony/Hasselblad-style multi-frame sub-pixel Halton(2,3) projection shift.\nDelivers 4K/8K-crisp alpha hair, eyelashes & fabric detail at native resolution — zero window upscale, zero extra VRAM, works even with Lens DoF OFF!\nBest results with FFXIV native 100% resolution (FXAA / Off / TSCMAA)."))
                _stackedDof.Mode = OpticalStackMode.PixelShiftSuperRes;
            if (isBusy) ImGui.EndDisabled();

            isPixelShift = _stackedDof.Mode == OpticalStackMode.PixelShiftSuperRes;
            ImGui.Spacing();

            if (isPixelShift)
            {
                int psIdx = _stackedDof.SelectedPixelShiftFramesIndex;
                if (isBusy) ImGui.BeginDisabled();
                if (ImGui.Combo("Super-Res Samples##ps_smpl", ref psIdx, "8x SSAA (Instant · ~0.2s)\016x SSAA (4K Crisp · Recommended)\032x SSAA (8K Studio)\0"))
                    _stackedDof.SelectedPixelShiftFramesIndex = Math.Clamp(psIdx, 0, StackedDofController.PixelShiftFramePresets.Length - 1);

                int spIdx = _stackedDof.SelectedPixelShiftSpreadIndex;
                if (ImGui.Combo("Sub-Pixel Filter##ps_spr", ref spIdx, "Crisp Detail (0.75 px)\0Balanced 4K/8K (0.90 px)\0Ultra Smooth Hair (1.00 px)\0"))
                    _stackedDof.SelectedPixelShiftSpreadIndex = Math.Clamp(spIdx, 0, StackedDofController.PixelShiftSpreadPresets.Length - 1);
                if (isBusy) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Controls sub-pixel jitter span per pixel:\n0.75 px = Maximum micro-texture crispness\n0.90 px = Balanced sharp fabric + smooth hair\n1.00 px = Full pixel box filter for maximum edge anti-aliasing.");

                if (!isBusy)
                {
                    bool canStart = inGpose;
                    if (!canStart) ImGui.BeginDisabled();
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.10f, 0.50f, 0.38f, 0.96f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.14f, 0.60f, 0.46f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.08f, 0.42f, 0.32f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                    int nFrames = StackedDofController.PixelShiftFramePresets[Math.Clamp(_stackedDof.SelectedPixelShiftFramesIndex, 0, StackedDofController.PixelShiftFramePresets.Length - 1)];
                    if (ImGui.Button($"Capture {nFrames}x Pixel-Shift Super-Res (Freeze Pose First)"))
                    {
                        _longExposure?.StopAndClear(string.Empty);
                        _stackedDof.RequestCapture();
                    }
                    ImGui.PopStyleColor(4);
                    if (!canStart) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Captures 8–32 sub-pixel-jittered frames in linear 16-bit HDR for true geometric & alpha-hair supersampling without resizing the game window.\nWorks even with Lens DoF OFF; freeze pose/motion in GPose first!");
                }
                else
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.20f, 0.22f, 0.96f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.26f, 0.28f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.58f, 0.16f, 0.18f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                    if (ImGui.Button(_stackedDof.Phase == OpticalStackPhase.Hold ? "Clear Pixel-Shift Frame (Resume Live)" : "Cancel Pixel-Shift"))
                        _stackedDof.StopAndClear("Cleared.");
                    ImGui.PopStyleColor(4);
                }

                bool psLiveDof = _stackedDof.PixelShiftIncludeLiveDof;
                if (ImGui.Checkbox("Include Live Lens DoF (Post-Capture)##ps_dof", ref psLiveDof))
                    _stackedDof.PixelShiftIncludeLiveDof = psLiveDof;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("When Lens DoF is ON, applies live adjustable bokeh on top of the razor-sharp Pixel-Shift Super-Resolution frame (even while Frozen!).");
            }
            else
            {
                int fIdx = _stackedDof.SelectedFramesIndex;
                if (isBusy) ImGui.BeginDisabled();
                if (ImGui.Combo("Stack Samples", ref fIdx, "32 Frames (Fast)\064 Frames (Balanced)\0128 Frames (Ultra Smooth)\0256 Frames (Cinema Still)\0"))
                    _stackedDof.SelectedFramesIndex = Math.Clamp(fIdx, 0, StackedDofController.FrameCountPresets.Length - 1);
                if (isBusy) ImGui.EndDisabled();

                if (!isBusy)
                {
                    bool canStart = inGpose && _state.DoFEnabled;
                    if (!canStart) ImGui.BeginDisabled();
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.10f, 0.50f, 0.38f, 0.96f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.14f, 0.60f, 0.46f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.08f, 0.42f, 0.32f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                    if (ImGui.Button("Capture Optical Stack (Freeze Pose First)"))
                    {
                        _longExposure?.StopAndClear(string.Empty);
                        _stackedDof.RequestCapture();
                    }
                    ImGui.PopStyleColor(4);
                    if (!canStart) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Steps the GPose camera microscopically across your physical lens aperture and accumulates frames in linear RGBA16F (50% less 4K/8K VRAM).\nProduces 100% real optical bokeh with ZERO hair/transparency haloing.\nRequires: GPose active, Lens DoF ON, and pose/motion frozen.");
                }
                else
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.20f, 0.22f, 0.96f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.26f, 0.28f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.58f, 0.16f, 0.18f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                    if (ImGui.Button(_stackedDof.Phase == OpticalStackPhase.Hold ? "Clear Held Stack (Resume Live)" : "Cancel Optical Stack"))
                        _stackedDof.StopAndClear("Cleared.");
                    ImGui.PopStyleColor(4);
                }

                bool autoRestack = _stackedDof.AutoRestackOnUpscale;
                if (ImGui.Checkbox("Auto-Stack on 4K/8K Upscale (XIVWindowResizer)", ref autoRestack))
                    _stackedDof.AutoRestackOnUpscale = autoRestack;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("When you upscale GPose (e.g. 1.00x -> 2.00x 4K in XIVWindowResizer), waits for ReShade resize to settle then automatically runs Optical Stack.\nResizing back down to 1.00x automatically clears the held stack and resumes live preview!");
            }

            if (_stackedDof.Phase is OpticalStackPhase.WarmUp or OpticalStackPhase.Run or OpticalStackPhase.Tail)
            {
                ImGui.ProgressBar(_stackedDof.Progress01, new Vector2(-1f, 0f),
                    $"{_stackedDof.CapturedFrames} / {_stackedDof.TargetFrames} frames");
            }

            if (!string.IsNullOrEmpty(_stackedDof.StatusMessage))
            {
                Vector4 msgCol = _stackedDof.Phase == OpticalStackPhase.Hold
                    ? StudioTheme.StatusGreen
                    : (_stackedDof.Phase == OpticalStackPhase.Idle
                        ? StudioTheme.StatusAmber
                        : StudioTheme.AdaptText(new Vector4(0.45f, 0.88f, 1.00f, 1f)));
                ImGui.PushStyleColor(ImGuiCol.Text, msgCol);
                ImGui.TextWrapped(_stackedDof.StatusMessage);
                ImGui.PopStyleColor();
            }

            ImGui.TextDisabled($"Camera Hook: {_stackedDof.HookStatus}");
        }

        if (_longExposure != null && (_config?.EnableExperimentalFeatures ?? false) && StudioTheme.GlassCollapsingHeader("GPose Long Exposure & Star Trails [Experimental]", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool inGpose = _clientState.IsGPosing;
            bool isBusy = _longExposure.Phase is LongExposurePhase.WarmUp or LongExposurePhase.Capturing;
            bool isCapturing = _longExposure.Phase == LongExposurePhase.Capturing;
            bool isHolding = _longExposure.Phase == LongExposurePhase.Hold;

            // Quick 1-Click Recipes: Silky Water | Star Trails | Cloud Sweep
            float leAvailW = ImGui.GetContentRegionAvail().X;
            const float leGap = 4f;
            float lePillW = MathF.Max(78f, MathF.Floor((leAvailW - leGap * 2f) / 3f));

            if (isBusy) ImGui.BeginDisabled();
            ImGui.TextDisabled("Quick Recipes:");
            bool isSilkyPreset = _longExposure.Mode == LongExposureMode.SmoothMotion && !_longExposure.EnableTimeLapse;
            bool isStarPreset  = _longExposure.Mode == LongExposureMode.LightPainting && _longExposure.EnableTimeLapse;
            bool isCloudPreset = _longExposure.Mode == LongExposureMode.SmoothMotion && _longExposure.EnableTimeLapse;
            if (StudioTheme.DrawOptionPill("##le_q_water", "Silky Water", new Vector2(lePillW, 22f), isSilkyPreset, StudioTheme.AccentColor,
                "1-Click Silky Water / Rain / Crowd Blur:\nSmooth Motion + 2.0s Shutter (ND Filter look)."))
                _longExposure.ApplySilkyWaterPreset();
            ImGui.SameLine(0, leGap);
            if (StudioTheme.DrawOptionPill("##le_q_stars", "Star Trails", new Vector2(lePillW, 22f), isStarPreset, StudioTheme.AccentColor,
                "1-Click Real FFXIV Star Trails:\nLight Painting (Threshold 0.22 + Moon Rejection ON) + Ultra Smooth 4K Frame-Locked Sweep (450 frames · 23:30 -> 01:00 ET) + Clear Skies + Live Sky Preview.\nAutomatically prevents moving moons from painting white bands across your star trails, and auto-restores original time & weather!"))
                _longExposure.ApplyStarTrailPreset();
            ImGui.SameLine(0, leGap);
            if (StudioTheme.DrawOptionPill("##le_q_cloud", "Cloud Sweep", new Vector2(lePillW, 22f), isCloudPreset, StudioTheme.AccentColor,
                "1-Click Dramatic Cloud & Sunset Sweep:\nSmooth Motion + 4.0s Shutter + Time-Lapse Sweep (+2.0h ET from current time)."))
                _longExposure.ApplyCloudSweepPreset();

            ImGui.Spacing();

            // 3 Mode Pills: Smooth Motion (Silky Water), Light Painting (Live Composite), Trail Echo
            string[] modeLabels = ["Smooth Motion", "Light Painting", "Trail Echo"];
            string[] modeTips =
            [
                "Smooth Motion (ND Filter Average)\nIdeal for Silky Waterfalls, Ocean Waves, Rain, Cloud Sweeps & Crowd Motion Blur while your posed character stays 100% sharp.",
                "Light Painting (Live Composite Peak)\nAccumulates glowing highlights above threshold onto a crisp base frame.\nIdeal for Real Star Trails (with Time-Lapse), Magic VFX, Fireworks, or dragging a Visible 3D Neon Orb in Darkroom!",
                "Trail Echo (Cinema Rear-Curtain Decay)\nExponentially fades earlier motion into dynamic trailing streaks while keeping the final moment sharpest.",
            ];
            LongExposureMode[] modeValues = [LongExposureMode.SmoothMotion, LongExposureMode.LightPainting, LongExposureMode.TrailEcho];

            for (int m = 0; m < 3; m++)
            {
                if (m > 0) ImGui.SameLine(0, leGap);
                if (StudioTheme.DrawOptionPill($"##le_mode_{m}", modeLabels[m], new Vector2(lePillW, 24f), _longExposure.Mode == modeValues[m], StudioTheme.AccentColor, modeTips[m]))
                    _longExposure.Mode = modeValues[m];
            }

            int sIdx = _longExposure.SelectedShutterIndex;
            if (ImGui.Combo("Shutter Speed", ref sIdx, LongExposureController.ShutterPresetLabels, LongExposureController.ShutterPresetLabels.Length))
                _longExposure.SelectedShutterIndex = Math.Clamp(sIdx, 0, LongExposureController.ShutterPresetsSec.Length - 1);

            if (_longExposure.Mode == LongExposureMode.LightPainting)
            {
                float lpThr = _longExposure.LightPaintThreshold;
                if (ImGui.SliderFloat("Light Threshold##le_thr", ref lpThr, 0.00f, 1.00f, "%.2f"))
                    _longExposure.LightPaintThreshold = Math.Clamp(lpThr, 0f, 1f);
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _longExposure.LightPaintThreshold = 0.15f;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Minimum brightness required to paint light trails over the base scene.\n0.00 - 0.10 = Star Trails / Darkroom Neon · 0.15 = Night VFX · 0.40+ = Bright HDR highlights only.\nRight-click to reset.");

                bool rejectMoon = _longExposure.RejectMoonGlow;
                if (ImGui.Checkbox("Reject Moon / Large Sky Glow (Star Trails)##le_rmoon", ref rejectMoon))
                    _longExposure.RejectMoonGlow = rejectMoon;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Prevents moving moons (full, half, or crescent) and bright lunar halos from painting thick white streaks across your Star Trails.\nOnly affects the skybox — pinpoint stars and all foreground lamps, eyes, and VFX remain 100% untouched.\nIf the moon is already in frame at shutter start, it stays crisp and static!");
            }
            else if (_longExposure.Mode == LongExposureMode.TrailEcho)
            {
                float trLen = _longExposure.TrailLength;
                if (ImGui.SliderFloat("Trail Length##le_tr", ref trLen, 0.00f, 1.00f, "%.2f"))
                    _longExposure.TrailLength = Math.Clamp(trLen, 0f, 1f);
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    _longExposure.TrailLength = 0.65f;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Controls how slowly earlier frames fade out.\nLower = Short crisp echo · Higher = Long dreamy motion streaks.\nRight-click to reset.");
            }

            // Time-Lapse / Star Trail Sky Sync
            bool tlOn = _longExposure.EnableTimeLapse;
            if (ImGui.Checkbox("Time-Lapse Sky Sweep (Real Star Trails & Cloud Motion)##le_tl", ref tlOn))
                _longExposure.EnableTimeLapse = tlOn;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Smoothly advances FFXIV's native Eorzea Time during shutter capture so real stars, moon & clouds rotate across the sky.\nAutomatically restores your original Eorzea Time & Weather when finished.\nTip: Disable Time Freeze in Brio/Ktisis while capturing Time-Lapse.");

            if (_longExposure.EnableTimeLapse)
            {
                ImGui.Indent(10f);
                bool hasSky = GposeTimeLapseDriver.TryReadCurrentSky(out long curEt, out _);
                bool isBulbSelected = _longExposure.SelectedShutterIndex == LongExposureController.ShutterPresetsSec.Length - 1;

                if (!isBulbSelected)
                {
                    float sweepH = _longExposure.TimeLapseSweepHours;
                    if (ImGui.SliderFloat("Sweep Span (Eorzea Hours)##le_swp", ref sweepH, 0.5f, 8.0f, "+%.1f h ET"))
                        _longExposure.TimeLapseSweepHours = Math.Clamp(sweepH, 0.5f, 8.0f);
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        _longExposure.TimeLapseSweepHours = 1.5f;
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("How many Eorzea hours pass during the sweep.\nFrame-locked automatically so star arcs stay silky-smooth even at 4K/8K FPS!");

                    int smIdx = _longExposure.SelectedTimeLapseSmoothnessIndex;
                    if (ImGui.Combo("Trail Smoothness##le_sm", ref smIdx, LongExposureController.TimeLapseSmoothnessLabels, LongExposureController.TimeLapseSmoothnessLabels.Length))
                        _longExposure.SelectedTimeLapseSmoothnessIndex = Math.Clamp(smIdx, 0, LongExposureController.TimeLapseFramesPerHourPresets.Length - 1);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"Frame-locked step density ({_longExposure.ComputeRequiredTimeLapseFrames()} frames total for +{_longExposure.TimeLapseSweepHours:F1}h ET).\nHigher smoothness overlaps stars every 1-2 px at 4K so trails are 100% solid with zero dots/beading!");
                }
                else
                {
                    float bulbSpd = _longExposure.TimeLapseBulbSpeedMinutesPerSec;
                    if (ImGui.SliderFloat("BULB Time Speed##le_bspd", ref bulbSpd, 5f, 180f, "%.0f ET min/s"))
                        _longExposure.TimeLapseBulbSpeedMinutesPerSec = Math.Clamp(bulbSpd, 5f, 180f);
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        _longExposure.TimeLapseBulbSpeedMinutesPerSec = 45f;
                }

                bool customStart = _longExposure.UseCustomStartTime;
                if (ImGui.Checkbox("Custom Start Time (ET)##le_cst", ref customStart))
                    _longExposure.UseCustomStartTime = customStart;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Temporarily jumps the sky to your chosen Eorzea hour (e.g. 21:00 ET night) for the capture, then restores your real time afterward.\nGreat for shooting Star Trails even during daytime!");

                if (_longExposure.UseCustomStartTime)
                {
                    float startHr = _longExposure.CustomStartHourEt;
                    int hInt = (int)MathF.Floor(startHr);
                    int mInt = (int)MathF.Round((startHr - hInt) * 60f);
                    if (mInt >= 60) { hInt = (hInt + 1) % 24; mInt = 0; }
                    if (ImGui.SliderFloat("Start Hour##le_shr", ref startHr, 0.0f, 23.75f, $"{hInt:D2}:{mInt:D2} ET"))
                        _longExposure.CustomStartHourEt = MathF.Round(Math.Clamp(startHr, 0f, 23.75f) * 4f) * 0.25f;
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        _longExposure.CustomStartHourEt = 23.5f;
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Adjust Start Hour while Live Sky Preview is ON to position stars or move the moon out of frame.\nRight-click to reset to 23:30 ET.");
                }

                bool clrSky = _longExposure.ForceClearSkiesDuringCapture;
                if (ImGui.Checkbox("Lock Clear Skies during Capture (Auto-Restore)##le_clr", ref clrSky))
                    _longExposure.ForceClearSkiesDuringCapture = clrSky;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Temporarily sets Clear Skies (or Fair Skies if unsupported by zone) during capture so clouds do not block star trails, then restores zone weather automatically.");

                bool livePrev = _longExposure.LiveSkyPreview;
                if (ImGui.Checkbox("Live Sky Preview (Sync Sky while Adjusting)##le_prev", ref livePrev))
                    _longExposure.LiveSkyPreview = livePrev;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Immediately previews your chosen Start Hour & Clear Skies live in GPose while you adjust sliders.\nUncheck or exit GPose to restore your original game time & weather.");

                if (hasSky)
                {
                    long baseEt = (_timeLapseDriver != null && _timeLapseDriver.IsOverriding)
                        ? _timeLapseDriver.OriginalBaseEorzeaTime
                        : curEt;
                    long previewStart = _longExposure.ComputeStartEorzeaTime(baseEt);
                    if (_timeLapseDriver != null && _timeLapseDriver.IsSweeping)
                    {
                        ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.45f, 0.88f, 1.00f, 1f)),
                            $"Sweeping Sky: {LongExposureController.FormatEorzeaTime(_timeLapseDriver.LiveSweepEorzeaTime)}");
                    }
                    else if (!isBulbSelected)
                    {
                        long previewEnd = previewStart + (long)Math.Round(_longExposure.TimeLapseSweepHours * 3600.0);
                        string liveTag = (_timeLapseDriver != null && _timeLapseDriver.IsOverriding) ? " [LIVE PREVIEW]" : string.Empty;
                        ImGui.TextDisabled($"Sky Window{liveTag}: {LongExposureController.FormatEorzeaTime(previewStart)} -> {LongExposureController.FormatEorzeaTime(previewEnd)}");
                        if (_longExposure.Mode == LongExposureMode.LightPainting
                            && LongExposureController.DoesSweepCrossDaylight(previewStart, _longExposure.TimeLapseSweepHours))
                        {
                            ImGui.TextColored(StudioTheme.StatusAmber,
                                "Tip: Sweep crosses daytime/dawn (05:15-18:45 ET) — use 20:00-04:30 ET for dark Star Trails!");
                        }
                    }
                    else
                    {
                        ImGui.TextDisabled($"Start Sky: {LongExposureController.FormatEorzeaTime(previewStart)}");
                    }
                }

                if (_timeLapseDriver != null && _timeLapseDriver.HasExternalTimeConflict)
                {
                    ImGui.Spacing();
                    string warnMsg = $"External Time/Weather override detected ({_timeLapseDriver.ExternalConflictReason}). Disable Time Freeze / Weather Lock in Brio or Ktisis for smooth Star Trails.";
                    float warnAvailW = MathF.Max(120f, ImGui.GetContentRegionAvail().X);
                    float warnTextH = ImGui.CalcTextSize(warnMsg, false, MathF.Max(80f, warnAvailW - 16f)).Y;
                    ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.32f, 0.22f, 0.05f, 0.42f));
                    ImGui.PushStyleColor(ImGuiCol.Border, StudioTheme.StatusAmber);
                    ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 4f);
                    ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 6f));
                    if (ImGui.BeginChild("##le_conflict_warn", new Vector2(warnAvailW, warnTextH + 14f), true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(StudioTheme.StatusAmber));
                        ImGui.TextWrapped(warnMsg);
                        ImGui.PopStyleColor();
                    }
                    ImGui.EndChild();
                    ImGui.PopStyleVar(2);
                    ImGui.PopStyleColor(2);
                }

                ImGui.Spacing();
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.AdaptText(StudioTheme.StatusAmber));
                ImGui.TextWrapped("Star Trails & Sky Sweep Notes:");
                ImGui.PopStyleColor();
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
                ImGui.Bullet(); ImGui.TextWrapped("Brio / Ktisis / Weatherman Guard: Disable Time Freeze, Time Override, and Weather Lock in Brio or Ktisis before opening the shutter. Lumia watches passively and warns you live if another tool fights the sky sweep.");
                ImGui.Bullet(); ImGui.TextWrapped("Moon Rejection: Keep 'Reject Moon / Large Sky Glow' checked so moving moons (full, half, or crescent) never leave thick white bands across your star trails — if the moon is already framed when you open the shutter, it stays crisp and static!");
                ImGui.PopStyleColor();
                ImGui.Unindent(10f);
            }
            if (isBusy) ImGui.EndDisabled();

            if (_longExposure.Phase == LongExposurePhase.Idle)
            {
                bool canStart = inGpose;
                if (!canStart) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.10f, 0.50f, 0.38f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.14f, 0.60f, 0.46f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.08f, 0.42f, 0.32f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                string btnLabel = _longExposure.IsSelectedBulb
                    ? "Open BULB Shutter (Manual Capture)"
                    : (_longExposure.EnableTimeLapse
                        ? $"Open Time-Lapse Shutter ({_longExposure.ComputeRequiredTimeLapseFrames()} frames · +{_longExposure.TimeLapseSweepHours:F1}h ET)"
                        : $"Open Shutter ({LongExposureController.ShutterPresetsSec[_longExposure.SelectedShutterIndex]:F1}s Long Exposure)");
                if (ImGui.Button(btnLabel))
                {
                    _stackedDof?.StopAndClear(string.Empty);
                    _longExposure.StartCapture();
                }
                ImGui.PopStyleColor(4);
                if (!canStart) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Captures real multi-frame Long Exposure in linear RGBA16F upstream of ColorStudio (works even when Lens DoF is OFF!).\nOnce frozen, you can still tweak Color Grading, Bloom & Overlays live before taking your screenshot.\nRequires: GPose active.");
            }
            else if (isBusy)
            {
                if (isCapturing)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.76f, 0.50f, 0.12f, 0.96f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.88f, 0.60f, 0.18f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.64f, 0.40f, 0.08f, 1.00f));
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                    string freezeLabel = _longExposure.IsBulbMode ? "Close Shutter & Freeze" : "Freeze Early";
                    if (ImGui.Button(freezeLabel))
                        _longExposure.CloseShutterAndHold();
                    ImGui.PopStyleColor(4);
                    ImGui.SameLine(0, 6);
                }

                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.20f, 0.22f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.26f, 0.28f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.58f, 0.16f, 0.18f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                if (ImGui.Button("Cancel##le_cancel"))
                    _longExposure.StopAndClear("Cancelled.");
                ImGui.PopStyleColor(4);

                if (isCapturing && !_longExposure.IsBulbMode)
                {
                    string progLabel = _longExposure.IsFrameLockedTimeLapse
                        ? $"{_longExposure.CapturedFrames} / {_longExposure.TargetFrames} frames ({_longExposure.ElapsedSeconds:F1}s)"
                        : $"{_longExposure.ElapsedSeconds:F1}s / {_longExposure.TargetSeconds:F1}s ({_longExposure.CapturedFrames} frames)";
                    ImGui.ProgressBar(_longExposure.Progress01, new Vector2(-1f, 0f), progLabel);
                }
            }
            else if (isHolding)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.70f, 0.20f, 0.22f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.26f, 0.28f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.58f, 0.16f, 0.18f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                if (ImGui.Button("Clear Frozen Exposure (Resume Live)"))
                    _longExposure.StopAndClear("Cleared.");
                ImGui.PopStyleColor(4);
            }

            bool autoClearCam = _longExposure.AutoResetOnCameraMove;
            if (ImGui.Checkbox("Auto-Clear on Camera Move##le_cam", ref autoClearCam))
                _longExposure.AutoResetOnCameraMove = autoClearCam;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("ON (Recommended): Automatically clears exposure if you nudge the camera.\nOFF: Allows intentional camera pan / tilt during exposure for artistic ICM motion streaks.");

            ImGui.SameLine(0, 12);
            bool incDof = _longExposure.IncludeLiveDof;
            if (ImGui.Checkbox("Include Live Lens DoF##le_dof", ref incDof))
                _longExposure.IncludeLiveDof = incDof;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("When Lens DoF is ON, combines live bokeh with Long Exposure (e.g., blurred silky waterfall behind a sharp portrait).\nIgnored automatically when Lens DoF is OFF.");

            if (!string.IsNullOrEmpty(_longExposure.StatusMessage))
            {
                Vector4 leMsgCol = isHolding
                    ? StudioTheme.StatusGreen
                    : (_longExposure.Phase == LongExposurePhase.Idle
                        ? StudioTheme.StatusAmber
                        : StudioTheme.AdaptText(new Vector4(0.45f, 0.88f, 1.00f, 1f)));
                ImGui.PushStyleColor(ImGuiCol.Text, leMsgCol);
                ImGui.TextWrapped(_longExposure.StatusMessage);
                ImGui.PopStyleColor();
            }
        }

        if (StudioTheme.GlassCollapsingHeader("Focus & 3D Target Eye-AF", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            int fm = opt.FocusMode;
            if (ImGui.Combo("Focus Mode", ref fm, FocusModes, FocusModes.Length)) { _state.PushUndo(); opt.FocusMode = fm; }

            if (opt.FocusMode == 0)
            {
                if (_cam.HasTargetTrack)
                {
                    string modeTag = _cam.TrackedUsingEyeBone
                        ? "3D Eye-AF"
                        : (_cam.TrackedUsingHeadBone ? "3D Head Bone" : "Height Offset");
                    ImGui.TextColored(StudioTheme.StatusGreen,
                        $"Tracking: {_cam.TrackedSubjectName} [{modeTag}] ({_cam.TrackedDistanceMeters:F2}m) @ UV ({_cam.TrackedScreenUV.X:F2}, {_cam.TrackedScreenUV.Y:F2})");
                }
                else
                {
                    ImGui.TextColored(StudioTheme.StatusAmber,
                        "Target off-screen or unavailable — falling back to Screen Point AF.");
                }

                if (_cam.TrackedUsingHeadBone)
                {
                    float eyeCm = opt.EyeAfOffsetY * 100f;
                    if (SliderWithUndo("Eye-AF Height Offset##opt_eyeoff", ref eyeCm, -30f, 30f, "%+.0f cm", 0f))
                        opt.EyeAfOffsetY = eyeCm * 0.01f;
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Fine-tune 3D Eye-AF vertical height (useful for heels, modded skeletons, or aiming chin/eyes/forehead).\nRight-click to reset to 0 cm.");
                }
                else
                {
                    float headY = opt.TargetHeadOffsetY;
                    if (SliderWithUndo("Fallback Face Height (m)", ref headY, 0.20f, 2.20f, "%.2f m")) opt.TargetHeadOffsetY = headY;
                }
            }
            else if (opt.FocusMode == 1)
            {
                float fx = opt.FocusPointX;
                if (SliderWithUndo("Focus Point X", ref fx, 0.0f, 1.0f, "%.3f")) opt.FocusPointX = fx;
                float fy = opt.FocusPointY;
                if (SliderWithUndo("Focus Point Y", ref fy, 0.0f, 1.0f, "%.3f")) opt.FocusPointY = fy;
            }
            else
            {
                float md = opt.ManualFocusMeters;
                if (SliderWithUndo("Manual Focus Distance (m)", ref md, 0.30f, 150.0f, "%.2f m")) opt.ManualFocusMeters = md;
            }

            if (opt.FocusMode != 2)
            {
                int afm = opt.AutoFocusMetering;
                if (ImGui.Combo("AF Metering Mode", ref afm, AfMeteringModes, AfMeteringModes.Length)) { _state.PushUndo(); opt.AutoFocusMetering = afm; }
                float afr = opt.AutoFocusRadius;
                if (SliderWithUndo("AF Zone Radius", ref afr, 0.002f, 0.060f, "%.3f")) opt.AutoFocusRadius = afr;
                float fspd = opt.FocusSpeed;
                if (SliderWithUndo("Focus Pull Speed", ref fspd, 0.5f, 20.0f, "%.1f")) opt.FocusSpeed = fspd;
            }
        }

        if (StudioTheme.GlassCollapsingHeader("Portrait Auto-Blur (Keep Entire Subject Sharp)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool pOn = opt.PortraitAutoBlur;
            if (ImGui.Checkbox("Enable Portrait Auto-Blur (Subject Safe Zone + Max BG Blur)", ref pOn))
            {
                _state.PushUndo();
                opt.PortraitAutoBlur = pOn;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Smartphone-style Portrait Mode using FFXIV's true 32-bit 3D depth:\nKeeps your ENTIRE character (face, hair, hands, outfit, weapon) 100% sharp while melting the background to full Max Blur.\nTip: Switch Debug View to 'CoC Depth Map' — Green = Sharp Subject, Blue = Max Background Blur!");

            if (opt.PortraitAutoBlur)
            {
                ImGui.Indent(10f);
                float pf = opt.PortraitFNumber;
                int pPct = (int)MathF.Round(OpticsDofSettings.ComputePortraitBlurStrength(pf) * 100f);
                if (SliderWithUndo("Depth Control##opt_pdepth", ref pf, 1.4f, 16.0f, $"f/%.1f ({pPct}%%)", 1.4f, ImGuiSliderFlags.Logarithmic))
                    opt.PortraitFNumber = pf;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("iPhone-style Portrait Depth Control (logarithmic f-stop scale):\nf/1.4 = 100% Max Bokeh · f/2.8 = Natural · f/5.6 = Subtle · f/16 = All Sharp.\nApplies to both Live Preview and GPose Optical Stack. Right-click to reset to f/1.4.");

                float sz = opt.PortraitSubjectZone;
                if (SliderWithUndo("Subject Sharp Zone (m)", ref sz, 0.15f, 5.00f, "%.2f m", 0.75f))
                    opt.PortraitSubjectZone = sz;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Depth thickness kept 100% razor-sharp around your character (~0.60-0.90m for solo portrait, ~1.50-2.50m for duo/group).");

                float bf = opt.PortraitBgFalloff;
                if (SliderWithUndo("Background Falloff (m)", ref bf, 0.10f, 4.00f, "%.2f m", 0.65f))
                    opt.PortraitBgFalloff = bf;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Distance behind the subject over which the background smoothly ramps to full Max Blur.\nLower = punchier separation; Higher = gentler floor/ground gradient.");

                bool bFg = opt.PortraitBlurForeground;
                if (ImGui.Checkbox("Also Blur Near Foreground", ref bFg)) { _state.PushUndo(); opt.PortraitBlurForeground = bFg; }
                ImGui.SameLine(0, 12);
                bool aStk = opt.PortraitApplyToStack;
                if (ImGui.Checkbox("Keep Subject Sharp in Optical Stack", ref aStk)) { _state.PushUndo(); opt.PortraitApplyToStack = aStk; }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("During Stacked Optical DoF, automatically drives the physical stack aperture from Max Blur (ignoring f-number) for full creamy background bokeh while keeping your entire character pin-sharp & 0%-halo on outer hair tips.");
                ImGui.Unindent(10f);
            }
        }

        if (StudioTheme.GlassCollapsingHeader("Camera Sensor & Lens Optics", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            Vector2 sensBtn = new(30f, 24f);
            float sBaseX = ImGui.GetCursorPosX();
            float sRowY  = ImGui.GetCursorPosY();
            float sTextY = sRowY + MathF.Max(0f, (sensBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
            float sIconX = sBaseX + 98f; // Fixed column X so icons NEVER shift when changing format!

            ImGui.SetCursorPos(new Vector2(sBaseX, sTextY));
            ImGui.TextDisabled("Sensor Format:");

            ImGui.SameLine();
            ImGui.SetCursorPos(new Vector2(sIconX, sRowY));
            if (StudioIconButtons.DrawSensorFormatButton("##sens_mf", 0, opt.SensorWidth >= 48.0f, sensBtn,
                "Medium Format (53.7mm)\nUltra-shallow creamy Hasselblad X2D / GFX depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 53.7f; }

            ImGui.SameLine(0, 4); ImGui.SetCursorPosY(sRowY);
            if (StudioIconButtons.DrawSensorFormatButton("##sens_ff", 1, opt.SensorWidth >= 31.0f && opt.SensorWidth < 48.0f, sensBtn,
                "Full Frame 35mm (36.0mm)\nClassic Leica / Sony / Canon / Nikon full-frame depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 36.0f; }

            ImGui.SameLine(0, 4); ImGui.SetCursorPosY(sRowY);
            if (StudioIconButtons.DrawSensorFormatButton("##sens_apsc", 2, opt.SensorWidth < 31.0f, sensBtn,
                "APS-C Crop (23.5mm)\nClassic Fujifilm X-Trans / cinema Super35 depth of field."))
            { _state.PushUndo(); opt.SensorWidth = 23.5f; }

            // Show active format name cleanly to the RIGHT of the fixed icons
            ImGui.SameLine(0, 10); ImGui.SetCursorPosY(sTextY);
            Vector4 fmtCol = StudioTheme.AdaptText(opt.SensorWidth >= 48.0f
                ? new(1.00f, 0.80f, 0.30f, 1f)
                : (opt.SensorWidth >= 31.0f ? new(0.28f, 0.88f, 1.00f, 1f) : new(0.32f, 0.94f, 0.62f, 1f)));
            ImGui.TextColored(fmtCol, opt.SensorFormatLabel);

            ImGui.SetCursorPos(new Vector2(sBaseX, sRowY + sensBtn.Y + 6f));

            float sw = opt.SensorWidth;
            if (SliderWithUndo("Sensor Width (mm)", ref sw, 8.0f, 70.0f, "%.1f mm")) opt.SensorWidth = sw;

            bool syncFov = opt.SyncFocalLengthToCamera;
            if (ImGui.Checkbox("Sync Focal Length to Live GPose Zoom / FOV", ref syncFov)) { _state.PushUndo(); opt.SyncFocalLengthToCamera = syncFov; }

            if (opt.SyncFocalLengthToCamera && _cam.HasCamera)
                ImGui.TextColored(StudioTheme.AdaptText(new Vector4(0.45f, 0.85f, 1.0f, 1f)), $"Live Camera FOV: {_cam.FovDeg:F1}°  ->  Effective Focal Length: {effectiveFocalMm:F1} mm");
            else
            {
                float fl = opt.FocalLength;
                if (SliderWithUndo("Focal Length (mm)", ref fl, 14.0f, 200.0f, "%.0f mm")) opt.FocalLength = fl;
            }

            float fn = opt.FNumber;
            if (SliderWithUndo("Aperture (f-stop)", ref fn, 0.95f, 16.0f, "f/%.2f")) opt.FNumber = fn;
            float bs = opt.BlurScale;
            if (SliderWithUndo("Blur Strength Multiplier", ref bs, 0.05f, 1.50f, "%.2f")) opt.BlurScale = bs;
            float mb = opt.MaxBlur;
            if (SliderWithUndo("Max Blur Radius (px)", ref mb, 6.0f, 72.0f, "%.0f px")) opt.MaxBlur = mb;
            float fmDist = opt.FarMeters;
            if (SliderWithUndo("Depth Scale (Far Meters)", ref fmDist, 20.0f, 500.0f, "%.0f m")) opt.FarMeters = fmDist;
        }

        // Opsi 1: Swirly Vintage Bokeh (Helios 44-2 / Petzval / Trioplan Soap-Bubble)
        if (StudioTheme.GlassCollapsingHeader("Swirly Vintage Bokeh (Helios / Petzval)", StudioTheme.AccentColor, ImGuiTreeNodeFlags.DefaultOpen))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 5f;
            float pillW = MathF.Max(54f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] swirlLabels = ["Off", "Helios", "Petzval", "Bubble"];
            string[] swirlTips =
            [
                "Off — Modern round bokeh (0% swirl).",
                "Helios 44-2 58mm f/2 — Iconic Soviet vintage swirling portrait bokeh with curved almond orbs.",
                "Petzval 85mm f/2.2 — Dramatic Lomography brass-lens vortex swirl with crisp sharp center.",
                "Trioplan 100mm Soap-Bubble — Luminous outlined ring bokeh with gentle vintage swirl.",
            ];
            var goldAccent = new Vector4(0.95f, 0.72f, 0.29f, 1f);

            int activeSwirl = -1;
            if (opt.SwirlStrength <= 0.005f)
                activeSwirl = 0;
            else if (opt.EdgeBright >= 0.78f && opt.SwirlStrength < 0.60f)
                activeSwirl = 3;
            else if (opt.SwirlStrength >= 0.82f)
                activeSwirl = 2;
            else if (MathF.Abs(opt.SwirlStrength - 0.65f) < 0.12f)
                activeSwirl = 1;

            var dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                bool active = activeSwirl == i;
                if (StudioTheme.DrawOptionPill($"##dof_swirl_{i}", swirlLabels[i], new Vector2(pillW, 24f), active, StudioTheme.AccentColor, swirlTips[i]))
                {
                    _state.PushUndo();
                    switch (i)
                    {
                        case 0:
                            opt.SwirlStrength = 0.00f;
                            opt.SwirlSafeZone = 0.35f;
                            break;
                        case 1: // Helios 44-2 58mm f/2
                            opt.SwirlStrength = 0.65f;
                            opt.SwirlSafeZone = 0.35f;
                            opt.CatEye = 0.48f;
                            opt.EdgeBright = 0.32f;
                            opt.Blades = 8;
                            opt.BladeCurvature = 0.30f;
                            break;
                        case 2: // Petzval 85mm f/2.2
                            opt.SwirlStrength = 0.95f;
                            opt.SwirlSafeZone = 0.22f;
                            opt.CatEye = 0.65f;
                            opt.EdgeBright = 0.42f;
                            opt.Blades = 0;
                            break;
                        case 3: // Trioplan 100mm Soap-Bubble
                            opt.SwirlStrength = 0.42f;
                            opt.SwirlSafeZone = 0.40f;
                            opt.CatEye = 0.30f;
                            opt.EdgeBright = 0.92f;
                            opt.Blades = 0;
                            break;
                    }
                }
            }

            float swStr = opt.SwirlStrength;
            if (SliderWithUndo("Swirl Intensity##dof_sw", ref swStr, 0.0f, 1.0f, "%.2f", 0.0f)) opt.SwirlStrength = swStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Tangential Petzval astigmatism & curved almond bokeh around the portrait center.\nWorks in both live preview and Portrait Auto-Blur.");

            ImGui.BeginDisabled(opt.SwirlStrength <= 0.005f);
            float swSafe = opt.SwirlSafeZone;
            if (SliderWithUndo("Center Safe Zone##dof_swz", ref swSafe, 0.0f, 1.0f, "%.2f", 0.35f)) opt.SwirlSafeZone = swSafe;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lower = swirl begins close to the subject (Petzval).\nHigher = keeps inner bokeh round and swirls only the outer edges.");

            // Compact live vintage bokeh diagram + lens character label + Reset
            Vector2 diagPos = ImGui.GetCursorScreenPos();
            Vector2 diagSize = new(116f, 36f);
            ImGui.Dummy(diagSize);
            bool isLightDiag = StudioTheme.IsLightTheme;
            dl.AddRectFilled(diagPos, diagPos + diagSize,
                ImGui.ColorConvertFloat4ToU32(isLightDiag ? new Vector4(0.94f, 0.96f, 0.98f, 0.98f) : new Vector4(0.06f, 0.08f, 0.12f, 0.94f)), 4f);
            dl.AddRect(diagPos, diagPos + diagSize,
                ImGui.ColorConvertFloat4ToU32(isLightDiag ? new Vector4(0.14f, 0.20f, 0.32f, 0.28f) : new Vector4(0.28f, 0.31f, 0.42f, 0.55f)), 4f);

            Vector2 dCtr = diagPos + diagSize * 0.5f;
            float safeR = 4.0f + Math.Clamp(opt.SwirlSafeZone, 0f, 1f) * 9.0f;
            dl.AddCircle(dCtr, safeR,
                ImGui.ColorConvertFloat4ToU32(isLightDiag ? new Vector4(0.14f, 0.20f, 0.32f, 0.30f) : new Vector4(1f, 1f, 1f, 0.22f)), 20, 1.0f);

            ReadOnlySpan<(float dx, float dy)> previewPts =
            [
                (-42f, -10f), (-26f, -11f), (26f, -11f), (42f, -10f),
                (-46f,   0f), (-29f,   0f), (29f,   0f), (46f,   0f),
                (-42f,  10f), (-26f,  11f), (26f,  11f), (42f,  10f),
            ];
            float effRing = Math.Clamp(opt.EdgeBright + opt.SwirlStrength * 0.28f, 0f, 1f);
            uint fillCol = ImGui.ColorConvertFloat4ToU32(isLightDiag
                ? new Vector4(0.84f, 0.52f, 0.02f, Math.Clamp(0.42f - effRing * 0.28f, 0.10f, 0.42f))
                : new Vector4(0.96f, 0.78f, 0.42f, Math.Clamp(0.50f - effRing * 0.36f, 0.10f, 0.50f)));
            uint rimCol  = ImGui.ColorConvertFloat4ToU32(isLightDiag
                ? new Vector4(0.74f, 0.43f, 0.00f, 0.55f + effRing * 0.45f)
                : new Vector4(1.00f, 0.88f, 0.62f, 0.38f + effRing * 0.58f));
            Span<Vector2> poly = stackalloc Vector2[10];
            foreach (var (dx, dy) in previewPts)
            {
                float dist = MathF.Sqrt((dx / 48f) * (dx / 48f) + (dy / 18f) * (dy / 18f));
                float sf = Math.Clamp((dist - opt.SwirlSafeZone * 0.60f) / 0.80f, 0f, 1f) * opt.SwirlStrength;
                Vector2 dirR = new(dx, dy);
                float len = MathF.Max(dirR.Length(), 1e-4f);
                dirR /= len;
                Vector2 dirT = new(-dirR.Y, dirR.X);
                float rx = MathF.Max(1.4f, 3.6f * (1f - Math.Clamp(opt.CatEye * 0.45f + sf * 0.65f, 0f, 0.78f)));
                float ry = 3.6f * (1f + sf * 0.75f);
                Vector2 cPt = dCtr + new Vector2(dx, dy);
                for (int k = 0; k < 10; k++)
                {
                    float a = (k / 10f) * MathF.PI * 2f;
                    poly[k] = cPt + dirR * (MathF.Cos(a) * rx) + dirT * (MathF.Sin(a) * ry);
                }
                dl.AddConvexPolyFilled(ref poly[0], 10, fillCol);
                dl.AddPolyline(ref poly[0], 10, rimCol, ImDrawFlags.Closed, 0.9f + effRing * 0.7f);
            }

            ImGui.SameLine(0f, 10f);
            ImGui.BeginGroup();
            string swLabel = activeSwirl switch
            {
                1 => "Helios 44-2 58mm f/2",
                2 => "Petzval 85mm f/2.2",
                3 => "Trioplan Soap-Bubble",
                0 => "Modern Clean Round",
                _ => "Custom Vintage Swirl",
            };
            ImGui.TextDisabled(swLabel);
            if (ImGui.SmallButton("Reset Swirl##dof_sw_rst"))
            {
                _state.PushUndo();
                opt.SwirlStrength = 0.0f;
                opt.SwirlSafeZone = 0.35f;
            }
            ImGui.EndGroup();
            ImGui.EndDisabled();
        }

        if (StudioTheme.GlassCollapsingHeader("Bokeh Geometry & Vintage Character", StudioTheme.AccentColor))
        {
            int bl = opt.Blades;
            if (SliderIntWithUndo("Aperture Blades (0 = Round)", ref bl, 0, 12)) opt.Blades = bl;
            float bc = opt.BladeCurvature;
            if (SliderWithUndo("Blade Roundness", ref bc, 0.0f, 1.0f, "%.2f")) opt.BladeCurvature = bc;
            float br = opt.BladeRotation;
            if (SliderWithUndo("Blade Rotation (deg)", ref br, 0.0f, 360.0f, "%.0f°")) opt.BladeRotation = br;
            float ana = opt.AnamorphicRatio;
            if (SliderWithUndo("Anamorphic Squeeze", ref ana, 1.0f, 2.2f, "%.2fx")) opt.AnamorphicRatio = ana;
            float hlb = opt.HighlightBoost;
            if (SliderWithUndo("Bokeh Highlight Boost", ref hlb, 0.0f, 25.0f, "%.1f")) opt.HighlightBoost = hlb;
            float hlt = opt.HighlightThreshold;
            if (SliderWithUndo("Highlight Threshold", ref hlt, 0.10f, 1.0f, "%.2f")) opt.HighlightThreshold = hlt;
            float eb = opt.EdgeBright;
            if (SliderWithUndo("Bokeh Edge Ring (Spherical)", ref eb, 0.0f, 1.0f, "%.2f")) opt.EdgeBright = eb;
            float ce = opt.CatEye;
            if (SliderWithUndo("Cat-Eye Vignetting", ref ce, 0.0f, 1.0f, "%.2f")) opt.CatEye = ce;
            float ca = opt.ChromaticAberration;
            if (SliderWithUndo("Longitudinal CA (LoCA)", ref ca, 0.0f, 0.60f, "%.2f")) opt.ChromaticAberration = ca;
        }

        if (StudioTheme.GlassCollapsingHeader("Quality & Focus Diagnostics", StudioTheme.AccentColor))
        {
            int smp = opt.Samples;
            if (SliderIntWithUndo("Bokeh Samples", ref smp, 24, 192)) opt.Samples = smp;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("56-96: Balanced daily GPose preview.\n128-192: Ultra-smooth large bokeh for final screenshots (higher GPU cost).");
            bool jit = opt.UseJitter;
            if (ImGui.Checkbox("IGN Spiral Jitter", ref jit)) opt.UseJitter = jit;
            ImGui.SameLine();
            bool pf = opt.EnablePostFilter;
            if (ImGui.Checkbox("4-Tap Tent Post-Filter", ref pf)) opt.EnablePostFilter = pf;
            int dbg = _state.DoFDebugMode;
            if (ImGui.Combo("DoF Debug View", ref dbg, DofDebugModes, DofDebugModes.Length)) _state.DoFDebugMode = dbg;
        }

        ImGui.PopItemWidth();
    }
}
