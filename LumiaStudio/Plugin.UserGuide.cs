using System.Numerics;
using Dalamud.Bindings.ImGui;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class Plugin
{
    // ========================================================================
    //  HUB SUB-TAB 1 — OVERHAULED USER GUIDE (OPTION 1: 2-COLUMN DOCS READER)
    //  Search bar on top · 8-chapter sidebar on left · Structured reading pane on right
    // ========================================================================
    private static readonly string CachedGuideVersion = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.3.8";
    private static readonly string CachedGuideVersionPill = $"v{CachedGuideVersion}";
    private int _guideSelectedChapter = 0;
    private string _guideSearch = string.Empty;

    private readonly record struct GuideTopic(string Title, string Body, string? Tip = null);
    private readonly record struct GuideChapter(string ShortName, string FullTitle, int AccentKind, GuideTopic[] Topics);

    private static readonly GuideChapter[] GuideChapters =
    [
        new(
            "Quick Start",
            "Quick Start, Privacy & Chat Commands",
            0,
            [
                new(
                    "100% Local & Privacy First",
                    "Lumia Studio runs completely locally on your PC with zero tracking, zero analytics, and zero silent background downloads. Every automation helper (shader installer, GPose triggers, or auto-crop) is optional — nothing changes without your click.",
                    "Support reports automatically hide your Windows username and never include character names."),
                new(
                    "One-Time Guided Setup",
                    "Open Settings (Gear icon) -> Guided Shader Setup -> Install Core Shaders & Master Preset -> click Reload ReShade, then select LumiaStudio_Master.ini in ReShade. All 8 core shaders will report Ready (8/8) in the status bar."),
                new(
                    "All-in-One Studio vs Companion Mode",
                    "Use All-in-One Studio for Lumia's curated 8-shader pipeline (Lighting, SSGI, GodRays, Stage, Particles, Optics DoF, Color Studio, Vertical Preview). Switch to Companion (Mix & Match) anytime to combine Lumia modules with your favorite third-party ReShade/GShade presets while keeping external colors 100% intact."),
                new(
                    "Chat Commands",
                    "/lumia — Toggle Studio Hub\n/lumia mini — Toggle Floating Mini Bar\n/llight — Jump straight to Lighting & GI\n/lcolor or /lgrade — Jump straight to Camera & Color Studio\n/lumia theme — Open Live Theme Builder\n/lumia welcome — Re-open the First-Timer Setup Guide"),
            ]),
        new(
            "Mini Bar",
            "Floating Mini Bar (/lumia mini)",
            2,
            [
                new(
                    "Switch Between Hub & Mini Bar",
                    "Click the compact 'Mini' pill in the status bar (or type /lumia mini) to collapse the full Hub into a sleek 2-row frameless glass capsule. Drag anywhere on the capsule to move it, and click the Expand icon on the right to return to the full Hub."),
                new(
                    "Row 1 — Module Toggles & Live Status",
                    "Toggle all Lumia modules in 1 click (Lighting, SSGI, GodRays · Color Studio, Optics DoF · Stage Depth, 3D Particles, Viewfinder, Stickers, Vertical 9:16), inspect the live Shaders 8/8 (or FX Paused) pill, and verify your Bridge connection."),
                new(
                    "Row 2 — Mode Switch, Quick Presets & Conflicts",
                    "Switch seamlessly between Studio and Companion Mode, step through external presets with < / > or open the full Folder-Tree Explorer dropdown, check the persistent Conflict pill (green Clean when safe, amber with 1-click Fix / Fix All when conflicts exist), and trigger Smart Fast Reload at the far right."),
            ]),
        new(
            "Lighting & GI",
            "Studio Lighting, SSGI & Volumetric GodRays",
            1,
            [
                new(
                    "20 Studio Lights (11 Light Types)",
                    "Place up to 20 3D lights around your character with up to 8 soft shadow slots: Softbox, Spotlight (with Gobos), Point, Sun, Neon Tube, Ring Light, 3D Curved Spline, V-Ray Plane Light, real .IES Photometric lights, 3D Spiral / Helix / Portal, and Sphere Neon Orb — plus Visible 3D Neon and Volumetric Fog Beams."),
                new(
                    "Camera-Relative Spawning & Rig Alignment",
                    "Keep Spawn Anchor on 'Camera Focus (Brio/Ktisis)' so new lights always face your active camera angle (including Ktisis Camera #2). Moved the camera? Click the crosshair 'Align to Camera' button to swing your entire lighting rig smoothly to match."),
                new(
                    "3D Gizmos, Trackball & Photo Mode",
                    "Use Move/Rotate/Scale gizmos right in GPose, Shift+Click light badges to multi-select, and use the 3D Trackball for effortless rim/key positioning. Click the Eye icon (Photo Mode) to hide all 3D guides before taking your shot.",
                    "If Alt+Drag conflicts with another plugin, use the Duplicate button in the Light Lister."),
                new(
                    "Darkroom, Live-FOV SSGI & GodRays",
                    "Enable Studio Darkroom to dim ambient game lighting for dramatic portraits. Live-FOV SSGI adds natural indirect bounce light with motion-aware anti-ghosting, and GodRays supports Compass Direction, 2D Screen Drag, 3D World Gizmo, or Link to Studio Light."),
            ]),
        new(
            "Color & Optics",
            "Camera ISP, Optical DoF & Color Studio",
            2,
            [
                new(
                    "68 Built-In Starter Looks",
                    "Browse 35 curated Color Grade Looks (Dreamy, Natural, Gothic, Spring, Summer, Autumn, Winter) and 33 signature Camera ISP recipes (Hasselblad, Leica, Fujifilm, Sony, Canon, Nikon, Kodak). Right-click any look to pin it to Favorites."),
                new(
                    "Stacked Optical DoF, Pixel-Shift Super-Res & 3D Eye-AF",
                    "Capture silky, halo-free multi-frame physical bokeh in GPose with automatic 3D Face/Eye-AF tracking, or switch to Pixel-Shift Super-Resolution (8x / 16x / 32x) to render razor-sharp hair strands, jewelry, and fabric at native resolution without resizing your game window — with optional live DoF & Color Grading after capture."),
                new(
                    "Optical PSF Bloom, Optical Finish & Subject Masking",
                    "Layer 6-level HDR Bloom (including physical Optical PSF with glass dispersion and 4/6/8/12-blade Aperture Starburst), Black Pro-Mist halation, Anamorphic Streaks, Analog Light Leaks, Film Grain, Spectral Chromatic Aberration, and depth-based Subject/Background Masking."),
                new(
                    "Universal .cube & .png 3D LUT Hub (Tab 6)",
                    "Drop standard Adobe .cube (1D/3D) or ReShade/Hald CLUT .png LUTs into your Lumia LUTs folder (or link any external folder with +Add) to browse and live-preview LUTs with single-click or Up/Down arrow keys, pin ★ Favorites, and adjust Base 3D LUT strength while layering all Lumia controls cleanly on top."),
                new(
                    "Experimental Features (Opt-In in Settings -> General & UI)",
                    "Enable Experimental Features in Settings to unlock four preview tools in their natural tabs: GPose Long Exposure & Star Trails (Lens & DoF), Composer GPU Live-Bake ('Bake' pill in Preset Composer), 16-Bit RAW .exr HDR Export (Camera ISP / '/lumia exr'), and Portrait & Skin Retouching (Tone & Finish — works on both matte and wet-skin/body-oil materials with G-Buffer PBR Primary MRT #1)."),
                new(
                    "Floating Live Histogram & Fast Grading Controls",
                    "Toggle the Floating Live Histogram from the Color toolbar or Mini Bar to watch real-time RGB Overlay, Luma, or RGB Split curves plus Shadow/Highlight clipping warnings (right-click the Histogram icon to Lock/Unlock click-through; 0% GPU overhead when closed). Right-click any Tone slider, Color Wheel, Vibrance/Sat, or Selective HSL band to reset cleanly to neutral (with 40-step Undo/Redo)."),
            ]),
        new(
            "Stage & Framing",
            "Backdrops, 3D Particles, Viewfinder, Stickers & Vertical",
            3,
            [
                new(
                    "Stage Depth Backdrops",
                    "Pick from 10 bundled studio backdrops, Solid Cyclorama colors, or drop your own PNG/JPG (up to 8K) into StageBackdrops. Click 'Auto-Snap Behind Subject' to place the backdrop cleanly behind your character, and keep 'Auto-Rotate with Camera Roll' ON for Dutch angles and 90° vertical shots."),
                new(
                    "3D Depth-Occluded Particles",
                    "Add sakura petals, feathers, maple leaves, snowflakes, butterflies, hearts, or custom transparent PNGs. Enable 'Auto-Sync Bokeh with Optics DoF' for realistic foreground/background blur, and use 'Freeze Motion' + Frame Scrubbing to nail the exact frame."),
                new(
                    "Camera Viewfinder & Social Live Overlays",
                    "Preview Mirrorless, Rangefinder, Cinema, Retro 35mm, iPhone, or Android Pro viewfinders with live focal length, aperture, shutter speed, and Auto-ISO — or switch to Social Live Broadcast (Instagram / TikTok) with custom Avatar Cropper & live chat. Optionally stamp onto saved screenshots."),
                new(
                    "Multi-Layer PNG Stickers & Vertical 9:16",
                    "Stack independent PNG layers from 16 bundled presets or your own files, adjust position/scale/rotation/opacity, and burn them losslessly into screenshots. Use Vertical Previewer to frame upright 90° portraits comfortably with optional Auto-Rotate & Auto-Crop."),
            ]),
        new(
            "Preset Composer",
            "Preset Composer & Mix & Match (Companion Mode)",
            4,
            [
                new(
                    "Folder-Tree Explorer & Open Folder",
                    "Search hundreds of external ReShade/GShade .ini presets instantly, expand/collapse subfolders cleanly (+All / -All), and click the Folder icon right beside Refresh to open the active preset's folder in Windows Explorer."),
                new(
                    "Live Shader Stack, Sliders & Auto-Sort",
                    "Toggle and reorder external techniques live, tune external shader sliders directly inside Lumia Studio with 100-step Undo/Redo, and click Auto-Sort to arrange shaders in clean 3-tier optical order."),
                new(
                    "Safe Save & Save As New Copy Dialog",
                    "Click Save / Save* to open the centered Save dialog. Choose 'Save As New Copy (Recommended)' to name your own .ini preset in the same folder while leaving the original creator preset 100% untouched, or choose 'Overwrite Active Preset'."),
                new(
                    "GPU Live-Bake to Lumia Look [Experimental]",
                    "With Experimental Features enabled, click the 'Bake' pill in the Composer command strip to capture the exact color grading of your active ReShade stack in a single frame into a native Lumia 3D LUT Look (auto-pausing Bloom, DoF, AO, Fog, and UI shaders for 1 frame and restoring them right after) — zero external shaders required afterwards."),
                new(
                    "Automatic Conflict Guard",
                    "Lumia watches for common Mix & Match conflicts (KeepUI alongside Native Pre-UI, External DoF alongside Lumia DoF, External VerticalPreviewer, or HDR technique order) and offers 1-click fixes right from the banner or Mini Bar."),
            ]),
        new(
            "Themes & UI",
            "Studio Themes, Live Theme Builder & Window Ornaments",
            0,
            [
                new(
                    "23 Built-In Dark & Light Themes",
                    "Switch anytime in Settings between Obsidian Glass, Daylight Paper, and 21 curated Dark & Light palettes inspired by Eorzea — all with automatic contrast adaptation so text stays razor-sharp even on vibrant pastel themes."),
                new(
                    "Live Theme Builder (/lumia theme)",
                    "Design your own custom Dark or Light theme in real time, generate a full palette from just 2 colors with 5 mood presets (Balanced, Pastel, Contrast, Neon, Warm), verify text readability live, and experiment freely with 50-step Undo/Redo."),
                new(
                    "Share Themes & Window Ornaments",
                    "Save custom themes under My Theme and share them on Discord with compact LUMIATHEME1: codes. Decorate your Lumia window with 7 built-in motifs (Cat Paw, Starlight, Sakura Petal, Sweet Heart, Crescent Moon, Aetheryte Crystal) or your own transparent PNGs from ThemeTextures."),
            ]),
        new(
            "Troubleshooting",
            "Performance, Presets & Troubleshooting",
            1,
            [
                new(
                    "Zero Idle GPU Overhead",
                    "Keep GPose-Only guards checked so heavy portrait effects stay at 0% GPU cost during normal gameplay and wake up automatically when you enter /gpose."),
                new(
                    "FX Paused & Smart Fast Reload",
                    "If ReShade effects are paused globally, the status pill turns amber ('FX Paused') — click it once to resume. Click the circular Reload pill for Smart Fast Reload (reloads Lumia shaders only in < 2s), or Shift+Click for a Full Reload of all ReShade shaders."),
                new(
                    "Native Pre-UI, Depth & 4K/8K Hotsampling",
                    "Enable 'Native Pre-UI' in Settings so effects render cleanly behind game menus without KeepUI/REST. If depth effects look flat, verify your Depth buffer in ReShade Add-ons -> Depth. Lumia automatically scales DoF, SSGI, and Color for 4K/8K hotsampling."),
                new(
                    "Full-Scene Presets & Support Report",
                    "Save Lights, GI, GodRays, Stage, Particles, DoF, and Color into one Full-Scene JSON preset or share a compact LUMIA1: code on Discord. Need help? Open Settings -> Diagnostics -> Copy Support Report for a privacy-safe diagnostic summary."),
            ]),
    ];

    private Vector4 ResolveGuideAccent(int kind) => kind switch
    {
        1 => StudioTheme.AdaptText(StudioTheme.AccentLighting),
        2 => StudioTheme.AdaptText(StudioTheme.AccentColor),
        3 => StudioTheme.AdaptText(StudioTheme.AccentStage),
        4 => StudioTheme.AdaptText(StudioTheme.AccentComposer),
        _ => StudioTheme.AdaptText(StudioTheme.AccentHub),
    };

    private void DrawHubUserGuide()
    {
        var pal = StudioTheme.ActivePalette;
        bool isLight = pal.IsLight;

        // Top Search Bar + Version Pill
        bool hasQuery = !string.IsNullOrEmpty(_guideSearch);
        float verPillW = 48f;
        float clrW = hasQuery ? 24f : 0f;
        float searchW = MathF.Max(140f, ImGui.GetContentRegionAvail().X - verPillW - clrW - (hasQuery ? 12f : 8f));

        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##ug_search", "Search User Guide (e.g. mini bar, save as, eye-af, conflict)...", ref _guideSearch, 96);
        if (hasQuery)
        {
            ImGui.SameLine(0, 4f);
            if (ImGui.SmallButton("X##ug_clr"))
                _guideSearch = string.Empty;
        }
        ImGui.SameLine(0, 6f);
        StudioTheme.DrawVersionPill(CachedGuideVersionPill, StudioTheme.AccentHub, "Lumia Studio User Guide");

        ImGui.Spacing();

        string q = _guideSearch.Trim();
        bool searching = q.Length > 0;

        float availW = MathF.Max(300f, ImGui.GetContentRegionAvail().X);
        float sideW = Math.Clamp(availW * 0.27f, 118f, 148f);

        // Left Chapter Sidebar
        if (ImGui.BeginChild("##ug_sidebar", new Vector2(sideW, 0f), true))
        {
            var dl = ImGui.GetWindowDrawList();
            float btnW = MathF.Max(80f, ImGui.GetContentRegionAvail().X);

            for (int i = 0; i < GuideChapters.Length; i++)
            {
                var ch = GuideChapters[i];
                bool matchesSearch = !searching
                    || ch.ShortName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || ch.FullTitle.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!matchesSearch)
                {
                    for (int ti = 0; ti < ch.Topics.Length; ti++)
                    {
                        var t = ch.Topics[ti];
                        if (t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || t.Body.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || (!string.IsNullOrEmpty(t.Tip) && t.Tip.Contains(q, StringComparison.OrdinalIgnoreCase)))
                        {
                            matchesSearch = true;
                            break;
                        }
                    }
                }

                if (!matchesSearch)
                    continue;

                bool isSel = !searching && _guideSelectedChapter == i;
                Vector4 acc = ResolveGuideAccent(ch.AccentKind);
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(btnW, 22f);

                if (ImGui.InvisibleButton($"##ug_ch_{i}", sz))
                {
                    _guideSelectedChapter = i;
                    if (searching) _guideSearch = string.Empty;
                }
                bool hov = ImGui.IsItemHovered();

                if (isSel || hov)
                {
                    Vector4 bg = isSel
                        ? new Vector4(acc.X, acc.Y, acc.Z, isLight ? 0.14f : 0.20f)
                        : (isLight ? new Vector4(0f, 0f, 0f, 0.04f) : new Vector4(1f, 1f, 1f, 0.05f));
                    dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 5f);
                }
                if (isSel)
                {
                    dl.AddRectFilled(p0 + new Vector2(0f, 3f), p0 + new Vector2(3f, sz.Y - 3f),
                        ImGui.ColorConvertFloat4ToU32(acc), 1.5f);
                }

                uint txtCol = ImGui.ColorConvertFloat4ToU32(isSel ? acc : (hov ? pal.Text : StudioTheme.UiTextSecondary));
                float ty = p0.Y + (sz.Y - ImGui.GetTextLineHeight()) * 0.5f;
                dl.AddText(new Vector2(p0.X + 9f, ty), txtCol, ch.ShortName);
            }
        }
        ImGui.EndChild();

        ImGui.SameLine(0, 6f);

        // Right Structured Reading Pane
        if (ImGui.BeginChild("##ug_reader", Vector2.Zero, true))
        {
            if (searching)
            {
                int matchCount = 0;
                foreach (var ch in GuideChapters)
                {
                    Vector4 acc = ResolveGuideAccent(ch.AccentKind);
                    foreach (var topic in ch.Topics)
                    {
                        bool hit = ch.ShortName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || ch.FullTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || topic.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || topic.Body.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || (!string.IsNullOrEmpty(topic.Tip) && topic.Tip.Contains(q, StringComparison.OrdinalIgnoreCase));
                        if (!hit) continue;

                        matchCount++;
                        DrawGuideTopicCard(topic, acc, ch.ShortName);
                    }
                }

                if (matchCount == 0)
                {
                    ImGui.TextDisabled($"No guide topics match \"{q}\".");
                }
            }
            else
            {
                int idx = Math.Clamp(_guideSelectedChapter, 0, GuideChapters.Length - 1);
                var ch = GuideChapters[idx];
                Vector4 acc = ResolveGuideAccent(ch.AccentKind);

                ImGui.TextColored(acc, ch.FullTitle);
                ImGui.Separator();
                ImGui.Spacing();

                foreach (var topic in ch.Topics)
                    DrawGuideTopicCard(topic, acc, chapterTag: null);
            }
        }
        ImGui.EndChild();
    }

    private static void DrawGuideTopicCard(GuideTopic topic, Vector4 accent, string? chapterTag)
    {
        var pal = StudioTheme.ActivePalette;
        var dl = ImGui.GetWindowDrawList();
        float availW = MathF.Max(160f, ImGui.GetContentRegionAvail().X);
        float padX = 9f;
        float padY = 7f;
        float wrapW = MathF.Max(120f, availW - padX * 2f - 4f);

        Vector2 startPos = ImGui.GetCursorScreenPos();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(startPos + new Vector2(padX + 2f, padY));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapW);

        ImGui.TextColored(accent, topic.Title);
        if (!string.IsNullOrEmpty(chapterTag))
        {
            ImGui.SameLine(0, 6f);
            ImGui.TextDisabled($"[{chapterTag}]");
        }

        ImGui.TextUnformatted(topic.Body);

        if (!string.IsNullOrEmpty(topic.Tip))
        {
            ImGui.Spacing();
            ImGui.TextDisabled($"Tip: {topic.Tip}");
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        Vector2 endPos = ImGui.GetItemRectMax();
        float cardH = MathF.Max(36f, (endPos.Y - startPos.Y) + padY);
        Vector2 cardMax = new(startPos.X + availW, startPos.Y + cardH);

        dl.ChannelsSetCurrent(0);
        Vector4 cardBg = pal.IsLight
            ? new Vector4(pal.CardTop.X, pal.CardTop.Y, pal.CardTop.Z, 0.96f)
            : new Vector4(pal.CardTop.X, pal.CardTop.Y, pal.CardTop.Z, 0.72f);
        Vector4 cardBd = new(pal.Border.X, pal.Border.Y, pal.Border.Z, pal.IsLight ? 0.24f : 0.22f);

        dl.AddRectFilled(startPos, cardMax, ImGui.ColorConvertFloat4ToU32(cardBg), 6f);
        dl.AddRect(startPos, cardMax, ImGui.ColorConvertFloat4ToU32(cardBd), 6f);
        dl.AddRectFilled(startPos + new Vector2(0f, 3f), new Vector2(startPos.X + 3f, cardMax.Y - 3f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.80f)), 1.5f);

        dl.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(startPos.X, cardMax.Y + 6f));
    }
}
