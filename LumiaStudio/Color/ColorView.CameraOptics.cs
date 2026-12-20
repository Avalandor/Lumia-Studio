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

        if (ImGui.CollapsingHeader("Optical Lens Character (Linear Space)", ImGuiTreeNodeFlags.DefaultOpen))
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

        if (ImGui.CollapsingHeader("Solaris-Class HDR Bloom (6-Mip Pyramid)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextDisabled("Quick Solaris Presets:");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Off##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0f;
                look.BloomShowOnly = false;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Subtle Cinema##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.28f;
                look.BloomThreshold = 0.52f;
                look.BloomExposure = 0.25f;
                look.BloomRadius = 0.90f;
                look.BloomSaturation = 1.10f;
                look.BloomSoftKnee = 0.70f;
                look.BloomBlendMode = 0;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.0f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Solaris Dreamy##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.55f;
                look.BloomThreshold = 0.12f;
                look.BloomExposure = 0.45f;
                look.BloomRadius = 1.45f;
                look.BloomSaturation = 1.18f;
                look.BloomSoftKnee = 0.85f;
                look.BloomBlendMode = 1;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.10f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Golden Haze##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.62f;
                look.BloomThreshold = 0.22f;
                look.BloomExposure = 0.55f;
                look.BloomRadius = 1.55f;
                look.BloomSaturation = 1.30f;
                look.BloomSoftKnee = 0.80f;
                look.BloomBlendMode = 1;
                look.BloomTint = new Vector3(1.00f, 0.88f, 0.72f);
                look.BloomHdrBoost = 1.15f;
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Neon Glow##bloom"))
            {
                _state.PushUndo();
                look.BloomIntensity = 0.68f;
                look.BloomThreshold = 0.45f;
                look.BloomExposure = 0.80f;
                look.BloomRadius = 1.15f;
                look.BloomSaturation = 1.45f;
                look.BloomSoftKnee = 0.60f;
                look.BloomBlendMode = 0;
                look.BloomTint = Vector3.One;
                look.BloomHdrBoost = 1.35f;
            }

            float bInt = look.BloomIntensity;
            if (SliderWithUndo("Bloom Intensity", ref bInt, 0f, 2.0f, "%.2f", 0f)) look.BloomIntensity = bInt;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("6-Mip HDR Pyramidal Bloom (runs in linear Pre-Tonemap space using Native HDR when active).\n0.00 = Zero-cost OFF. Right-click to reset.");

            ImGui.BeginDisabled(look.BloomIntensity <= 0.001f);
            int bMode = look.BloomBlendMode;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Bloom Blend Mode", ref bMode, BloomBlendModes, BloomBlendModes.Length))
            {
                _state.PushUndo();
                look.BloomBlendMode = bMode;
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

        if (ImGui.CollapsingHeader("Spectral Chromatic Aberration (Optical Prism)", ImGuiTreeNodeFlags.DefaultOpen))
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

        // Opsi 1: Edge-Aware Anti-Aliasing (Mode Pills + 3 Sliders + Edge Debug)
        if (ImGui.CollapsingHeader("Edge-Aware Anti-Aliasing & Micro-Sharpen (16F)", ImGuiTreeNodeFlags.DefaultOpen))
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
            var cyanAccent = new Vector4(0.32f, 0.88f, 0.96f, 1f);

            for (int m = 0; m < 3; m++)
            {
                if (m > 0) ImGui.SameLine(0, gap);
                bool active = look.AaMode == m;
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(pillW, 24f);
                if (ImGui.InvisibleButton($"##aaMode_{m}", sz))
                {
                    if (look.AaMode != m)
                    {
                        _state.PushUndo();
                        look.AaMode = m;
                        if (m == 0) look.AaDebugEdges = false;
                    }
                }
                bool hov = ImGui.IsItemHovered();
                var dl = ImGui.GetWindowDrawList();
                Vector4 bg = active
                    ? new Vector4(cyanAccent.X, cyanAccent.Y, cyanAccent.Z, 0.20f)
                    : (hov ? new Vector4(0.18f, 0.20f, 0.27f, 0.96f) : new Vector4(0.12f, 0.14f, 0.19f, 0.92f));
                Vector4 brd = active
                    ? new Vector4(cyanAccent.X, cyanAccent.Y, cyanAccent.Z, 0.80f)
                    : new Vector4(0.28f, 0.31f, 0.40f, hov ? 0.72f : 0.50f);
                Vector4 txt = active ? cyanAccent : (hov ? new Vector4(0.95f, 0.97f, 1f, 1f) : new Vector4(0.72f, 0.76f, 0.85f, 0.94f));

                dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
                dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);
                Vector2 ts = ImGui.CalcTextSize(aaModes[m]);
                dl.AddText(new Vector2(p0.X + (sz.X - ts.X) * 0.5f, p0.Y + (sz.Y - ts.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(txt), aaModes[m]);

                if (hov) ImGui.SetTooltip(aaTips[m]);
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
        if (ImGui.CollapsingHeader("Organic Film Grain (35mm / Medium Format)", ImGuiTreeNodeFlags.DefaultOpen))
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
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(pillW, 24f);
                if (ImGui.InvisibleButton($"##grainIso_{i}", sz))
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

                bool hov = ImGui.IsItemHovered();
                var dl = ImGui.GetWindowDrawList();
                Vector4 bg = active
                    ? new Vector4(goldAccent.X, goldAccent.Y, goldAccent.Z, 0.20f)
                    : (hov ? new Vector4(0.18f, 0.20f, 0.27f, 0.96f) : new Vector4(0.12f, 0.14f, 0.19f, 0.92f));
                Vector4 brd = active
                    ? new Vector4(goldAccent.X, goldAccent.Y, goldAccent.Z, 0.80f)
                    : new Vector4(0.28f, 0.31f, 0.40f, hov ? 0.72f : 0.50f);
                Vector4 txt = active ? goldAccent : (hov ? new Vector4(0.95f, 0.97f, 1f, 1f) : new Vector4(0.72f, 0.76f, 0.85f, 0.94f));

                dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
                dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);
                Vector2 ts = ImGui.CalcTextSize(isoLabels[i]);
                dl.AddText(new Vector2(p0.X + (sz.X - ts.X) * 0.5f, p0.Y + (sz.Y - ts.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(txt), isoLabels[i]);

                if (hov) ImGui.SetTooltip(isoTips[i]);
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
        if (ImGui.CollapsingHeader("Black Pro-Mist & Anamorphic Streak", ImGuiTreeNodeFlags.DefaultOpen))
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
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(pillW, 24f);
                if (ImGui.InvisibleButton($"##optFin_{i}", sz))
                {
                    _state.PushUndo();
                    var pv = optPresets[i];
                    look.ProMistStrength = pv.pmStr;
                    look.ProMistSpread = pv.pmSpr;
                    look.StreakStrength = pv.stStr;
                    look.StreakLength = pv.stLen;
                    look.StreakThreshold = pv.stThr;
                }

                bool hov = ImGui.IsItemHovered();
                Vector4 accent = (i == 2) ? blueAccent : tealAccent;
                Vector4 bg = active
                    ? new Vector4(accent.X, accent.Y, accent.Z, 0.20f)
                    : (hov ? new Vector4(0.18f, 0.20f, 0.27f, 0.96f) : new Vector4(0.12f, 0.14f, 0.19f, 0.92f));
                Vector4 brd = active
                    ? new Vector4(accent.X, accent.Y, accent.Z, 0.80f)
                    : new Vector4(0.28f, 0.31f, 0.40f, hov ? 0.72f : 0.50f);
                Vector4 txt = active ? accent : (hov ? new Vector4(0.95f, 0.97f, 1f, 1f) : new Vector4(0.72f, 0.76f, 0.85f, 0.94f));

                dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
                dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);
                Vector2 ts = ImGui.CalcTextSize(optLabels[i]);
                dl.AddText(new Vector2(p0.X + (sz.X - ts.X) * 0.5f, p0.Y + (sz.Y - ts.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(txt), optLabels[i]);

                if (hov) ImGui.SetTooltip(optTips[i]);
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

            // Quick Cinema Coating Swatches (Blue / Warm Gold / Neutral) + Reset
            ImGui.TextDisabled("Coating:");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Cinema Blue##opt_cb"))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(0.38f, 0.70f, 1.00f);
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Warm Gold##opt_cg"))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(1.00f, 0.76f, 0.42f);
            }
            ImGui.SameLine(0, 4);
            if (ImGui.SmallButton("Neutral##opt_cn"))
            {
                _state.PushUndo();
                look.StreakTint = new Vector3(1.00f, 0.98f, 0.95f);
            }
            ImGui.EndDisabled();

            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Reset##opt_fin_rst"))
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
        if (ImGui.CollapsingHeader("Analog Light Leaks & Crystal Prism", ImGuiTreeNodeFlags.DefaultOpen))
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
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(pillW, 24f);
                if (ImGui.InvisibleButton($"##leakStyle_{i}", sz))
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

                bool hov = ImGui.IsItemHovered();
                Vector4 bg = active
                    ? new Vector4(coralAccent.X, coralAccent.Y, coralAccent.Z, 0.22f)
                    : (hov ? new Vector4(0.18f, 0.20f, 0.27f, 0.96f) : new Vector4(0.12f, 0.14f, 0.19f, 0.92f));
                Vector4 brd = active
                    ? new Vector4(coralAccent.X, coralAccent.Y, coralAccent.Z, 0.82f)
                    : new Vector4(0.28f, 0.31f, 0.40f, hov ? 0.72f : 0.50f);
                Vector4 txt = active ? coralAccent : (hov ? new Vector4(0.95f, 0.97f, 1f, 1f) : new Vector4(0.72f, 0.76f, 0.85f, 0.94f));

                dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
                dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);
                Vector2 ts = ImGui.CalcTextSize(leakLabels[i]);
                dl.AddText(new Vector2(p0.X + (sz.X - ts.X) * 0.5f, p0.Y + (sz.Y - ts.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(txt), leakLabels[i]);

                if (hov) ImGui.SetTooltip(leakTips[i]);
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

        if (ImGui.CollapsingHeader("Sensor Color Science & Tone Tuning (Data-Driven ISP)"))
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

        if (_stackedDof != null && ImGui.CollapsingHeader("GPose Optical Stack (True Physical Bokeh — 0% Hair Halo)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool inGpose = _clientState.IsGPosing;
            bool isBusy = _stackedDof.Phase != OpticalStackPhase.Idle;

            int fIdx = _stackedDof.SelectedFramesIndex;
            if (isBusy) ImGui.BeginDisabled();
            if (ImGui.Combo("Stack Samples", ref fIdx, "32 Frames (Fast)\064 Frames (Balanced)\0128 Frames (Ultra Smooth)\0256 Frames (Cinema Still)\0"))
                _stackedDof.SelectedFramesIndex = Math.Clamp(fIdx, 0, StackedDofController.FrameCountPresets.Length - 1);
            if (isBusy) ImGui.EndDisabled();

            if (!isBusy)
            {
                bool canStart = inGpose && _state.DoFEnabled;
                if (!canStart) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.52f, 0.42f, 0.92f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.66f, 0.54f, 1.00f));
                if (ImGui.Button("Capture Optical Stack (Freeze Pose First)"))
                    _stackedDof.RequestCapture();
                ImGui.PopStyleColor(2);
                if (!canStart) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Steps the GPose camera microscopically across your physical lens aperture and accumulates frames in linear RGBA16F (50% less 4K/8K VRAM).\nProduces 100% real optical bokeh with ZERO hair/transparency haloing.\nRequires: GPose active, Lens DoF ON, and pose/motion frozen.");
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.66f, 0.22f, 0.22f, 0.95f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.80f, 0.28f, 0.28f, 1.00f));
                if (ImGui.Button(_stackedDof.Phase == OpticalStackPhase.Hold ? "Clear Held Stack (Resume Live)" : "Cancel Optical Stack"))
                    _stackedDof.StopAndClear("Cleared.");
                ImGui.PopStyleColor(2);
            }

            bool autoRestack = _stackedDof.AutoRestackOnUpscale;
            if (ImGui.Checkbox("Auto-Stack on 4K/8K Upscale (XIVWindowResizer)", ref autoRestack))
                _stackedDof.AutoRestackOnUpscale = autoRestack;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("When you upscale GPose (e.g. 1.00x -> 2.00x 4K in XIVWindowResizer), waits for ReShade resize to settle then automatically runs Optical Stack.\nResizing back down to 1.00x automatically clears the held stack and resumes live preview!");

            if (_stackedDof.Phase is OpticalStackPhase.WarmUp or OpticalStackPhase.Run or OpticalStackPhase.Tail)
            {
                ImGui.ProgressBar(_stackedDof.Progress01, new Vector2(-1f, 0f),
                    $"{_stackedDof.CapturedFrames} / {_stackedDof.TargetFrames} frames");
            }

            if (!string.IsNullOrEmpty(_stackedDof.StatusMessage))
            {
                Vector4 msgCol = _stackedDof.Phase == OpticalStackPhase.Hold
                    ? new Vector4(0.32f, 0.96f, 0.62f, 1f)
                    : (_stackedDof.Phase == OpticalStackPhase.Idle
                        ? new Vector4(1.00f, 0.78f, 0.30f, 1f)
                        : new Vector4(0.45f, 0.88f, 1.00f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, msgCol);
                ImGui.TextWrapped(_stackedDof.StatusMessage);
                ImGui.PopStyleColor();
            }

            ImGui.TextDisabled($"Camera Hook: {_stackedDof.HookStatus}");
        }

        if (ImGui.CollapsingHeader("Focus & 3D Target Eye-AF", ImGuiTreeNodeFlags.DefaultOpen))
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
                    ImGui.TextColored(new Vector4(0.35f, 0.92f, 0.62f, 1f),
                        $"Tracking: {_cam.TrackedSubjectName} [{modeTag}] ({_cam.TrackedDistanceMeters:F2}m) @ UV ({_cam.TrackedScreenUV.X:F2}, {_cam.TrackedScreenUV.Y:F2})");
                }
                else
                {
                    ImGui.TextColored(new Vector4(1.00f, 0.75f, 0.30f, 1f),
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

        if (ImGui.CollapsingHeader("Portrait Auto-Blur (Keep Entire Subject Sharp)", ImGuiTreeNodeFlags.DefaultOpen))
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

        if (ImGui.CollapsingHeader("Camera Sensor & Lens Optics", ImGuiTreeNodeFlags.DefaultOpen))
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
            Vector4 fmtCol = opt.SensorWidth >= 48.0f
                ? new(1.00f, 0.80f, 0.30f, 1f)
                : (opt.SensorWidth >= 31.0f ? new(0.28f, 0.88f, 1.00f, 1f) : new(0.32f, 0.94f, 0.62f, 1f));
            ImGui.TextColored(fmtCol, opt.SensorFormatLabel);

            ImGui.SetCursorPos(new Vector2(sBaseX, sRowY + sensBtn.Y + 6f));

            float sw = opt.SensorWidth;
            if (SliderWithUndo("Sensor Width (mm)", ref sw, 8.0f, 70.0f, "%.1f mm")) opt.SensorWidth = sw;

            bool syncFov = opt.SyncFocalLengthToCamera;
            if (ImGui.Checkbox("Sync Focal Length to Live GPose Zoom / FOV", ref syncFov)) { _state.PushUndo(); opt.SyncFocalLengthToCamera = syncFov; }

            if (opt.SyncFocalLengthToCamera && _cam.HasCamera)
                ImGui.TextColored(new Vector4(0.45f, 0.85f, 1.0f, 1f), $"Live Camera FOV: {_cam.FovDeg:F1}°  ->  Effective Focal Length: {effectiveFocalMm:F1} mm");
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
        if (ImGui.CollapsingHeader("Swirly Vintage Bokeh (Helios / Petzval)", ImGuiTreeNodeFlags.DefaultOpen))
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
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(pillW, 24f);
                if (ImGui.InvisibleButton($"##dof_swirl_{i}", sz))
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

                bool hov = ImGui.IsItemHovered();
                Vector4 bg = active
                    ? new Vector4(goldAccent.X, goldAccent.Y, goldAccent.Z, 0.22f)
                    : (hov ? new Vector4(0.18f, 0.20f, 0.27f, 0.96f) : new Vector4(0.12f, 0.14f, 0.19f, 0.92f));
                Vector4 brd = active
                    ? new Vector4(goldAccent.X, goldAccent.Y, goldAccent.Z, 0.82f)
                    : new Vector4(0.28f, 0.31f, 0.40f, hov ? 0.72f : 0.50f);
                Vector4 txt = active ? goldAccent : (hov ? new Vector4(0.95f, 0.97f, 1f, 1f) : new Vector4(0.72f, 0.76f, 0.85f, 0.94f));

                dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
                dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);
                Vector2 ts = ImGui.CalcTextSize(swirlLabels[i]);
                dl.AddText(new Vector2(p0.X + (sz.X - ts.X) * 0.5f, p0.Y + (sz.Y - ts.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(txt), swirlLabels[i]);

                if (hov) ImGui.SetTooltip(swirlTips[i]);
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
            ImGui.EndDisabled();

            // Compact live vintage bokeh diagram + lens character label + Reset
            Vector2 diagPos = ImGui.GetCursorScreenPos();
            Vector2 diagSize = new(116f, 36f);
            ImGui.Dummy(diagSize);
            dl.AddRectFilled(diagPos, diagPos + diagSize, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.08f, 0.12f, 0.94f)), 4f);
            dl.AddRect(diagPos, diagPos + diagSize, ImGui.ColorConvertFloat4ToU32(new Vector4(0.28f, 0.31f, 0.42f, 0.55f)), 4f);

            Vector2 dCtr = diagPos + diagSize * 0.5f;
            float safeR = 4.0f + Math.Clamp(opt.SwirlSafeZone, 0f, 1f) * 9.0f;
            dl.AddCircle(dCtr, safeR, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.22f)), 20, 1.0f);

            ReadOnlySpan<(float dx, float dy)> previewPts =
            [
                (-42f, -10f), (-26f, -11f), (26f, -11f), (42f, -10f),
                (-46f,   0f), (-29f,   0f), (29f,   0f), (46f,   0f),
                (-42f,  10f), (-26f,  11f), (26f,  11f), (42f,  10f),
            ];
            float effRing = Math.Clamp(opt.EdgeBright + opt.SwirlStrength * 0.28f, 0f, 1f);
            uint fillCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.78f, 0.42f, Math.Clamp(0.50f - effRing * 0.36f, 0.10f, 0.50f)));
            uint rimCol  = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.62f, 0.38f + effRing * 0.58f));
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
                // 10-vertex oriented ellipse matching actual radial/tangential Petzval orb shape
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
        }

        if (ImGui.CollapsingHeader("Bokeh Geometry & Vintage Character"))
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

        if (ImGui.CollapsingHeader("Quality & Focus Diagnostics"))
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
