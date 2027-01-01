using System.Numerics;
using Dalamud.Bindings.ImGui;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class Plugin
{
    // ========================================================================
    //  HUB SUB-TAB 2 — OVERHAULED PATCH NOTES (OPTION 1: 2-COLUMN RELEASE TIMELINE)
    //  Top search bar · Left version sidebar (v1.3.9..v1.1.0) · Right structured cards
    // ========================================================================
    private int _patchSelectedIdx = 0;
    private string _patchSearch = string.Empty;

    private readonly record struct PatchCard(string Tag, int ColorKind, string Title, string Body);
    private readonly record struct PatchRelease(string Version, string Subtitle, bool IsHotfix, string? Intro, PatchCard[] Items);

    private static readonly PatchRelease[] PatchReleases =
    [
        new(
            "v1.3.9",
            "Hotfix: Preset Reload Crash Fix, Hotkey Conflict Guard & Glass Morph Polish",
            true,
            "A quick stability hotfix to keep long GPose sessions smooth and crash-free when switching presets, toggling Companion Mode, or reloading shaders.",
            [
                new("FIXED", 2, "Crash Fix During Preset Switches & Shader Reloads",
                    "Fixed an intermittent crash that could happen when switching presets, jumping between All-in-One Studio and Companion Mode, or reloading ReShade while Native Pre-UI was active — alongside cleaner handling of live LUT, backdrop, and particle texture reloads."),
                new("FIXED", 2, "Cleaner Master Preset & Passive Hotkey Conflict Guard",
                    "LumiaStudio_Master.ini now automatically strips stray external shader toggle keys so pressing Shift+F3 never accidentally enables outside effects. When browsing external presets in Preset Composer, a slim amber banner warns you if a shader hotkey clashes with your ReShade global keys and offers a 1-click 'Clear Conflicting Keys' button — without ever modifying external presets behind your back."),
                new("POLISH", 1, "Smooth Glass Morph Transition & Cleaner Bridge Housekeeping",
                    "Switching between the full Lumia Studio Hub and the Floating Mini Bar now animates with a smooth frosted-glass morph, and the built-in ReShade Bridge automatically prunes older cache files and guards against duplicate loading."),
            ]),
        new(
            "v1.3.8",
            "New Year Edition: Pixel-Shift Super-Res, Optical PSF Bloom, Live Histogram & LUT Hub",
            false,
            "Happy New Year! Wishing you a bright, creative year ahead filled with unforgettable GPose shots. To kick off the year, v1.3.8 brings real camera-body tricks straight into FFXIV — sharper hair and fine details without resizing your game window, optical lens bloom with sunstars, a floating Live Histogram, a Universal .cube & .png LUT Hub, and an opt-in Experimental Lab packed with four new preview tools.",
            [
                new("NEW", 0, "Multi-Frame Pixel-Shift Super-Resolution (8x / 16x / 32x)",
                    "Capture 4K- and 8K-crisp hair strands, eyelashes, delicate jewelry, and fabric weaves right at your native screen resolution — no window upscaling required. Works even when Depth of Field is OFF, and lets you tweak Color Grading, Bloom, or Live Lens DoF in real time on top of your frozen shot."),
                new("NEW", 0, "Optical Convolution PSF Bloom & Aperture Starburst",
                    "Try the new Optical PSF preset under Camera & Color -> Camera ISP for physical lens glow: crisp pinpoint specular cores, deep untouched shadows, subtle glass color dispersion, and 4-, 6-, 8-, or 12-blade aperture sunstars on night lamps, crystals, and stars."),
                new("NEW", 0, "Floating Live Histogram (RGB Overlay, Luma & Split)",
                    "Monitor shadows, midtones, color balance, and blown highlights in real time from a compact floating scope (toggle from the Color toolbar or Mini Bar). Includes Log/Linear scaling, Shadow & Highlight clipping indicators, adjustable opacity, click-through lock, full Dark & Light theme contrast adaptation, and zero overhead when closed."),
                new("NEW", 0, "Universal .cube & .png 3D LUT Hub (Color Studio Tab 6)",
                    "Browse and live-preview standard Adobe .cube (1D & 3D, 16³–65³) and ReShade/Hald CLUT .png LUTs right inside Color Studio with single-click or Up/Down arrow-key browsing, subfolder groups, External Folder links, ★ Favorites, and a live Base 3D LUT strength slider — automatically embedded inside your saved Lumia presets."),
                new("NEW", 4, "Opt-In Experimental Features (Settings -> General & UI)",
                    "Keep your everyday workspace clean, or flip on Experimental Features whenever you feel adventurous to unlock four preview tools right inside their natural tabs (0% GPU impact when turned off or unused):"),
                new("NEW", 1, "[Experimental] GPose Long Exposure & Time-Lapse Star Trails",
                    "Shoot silky waterfalls, glowing Light Painting, and smooth night-sky Star Trails right inside GPose with automatic time sweep, Clear Skies lock, live Brio/Ktisis time & weather conflict warnings, an early Moon Glow Rejection toggle, and full Color Grading & DoF after the shutter closes."),
                new("NEW", 1, "[Experimental] Composer 1-Frame GPU Live-Bake ('Bake' Pill)",
                    "Capture the exact color grading of any active ReShade/GShade preset in Preset Composer into a self-contained native Lumia Look in a single click — zero external shaders required afterwards, with all Lumia grading sliders starting clean at 0."),
                new("NEW", 1, "[Experimental] Portrait Skin Retouching & 16-Bit RAW (.exr) Export",
                    "Soften portrait skin tones naturally on both matte and wet-skin/body-oil materials with surface-aware smoothing, peach subsurface warmth, and anti-shine while keeping eyes, hair bangs, and necklaces razor-sharp — or export clean, UI-free 16-bit linear HDR RAW (.exr) files via /lumia exr for Lightroom, Photoshop, and DaVinci Resolve."),
            ]),
        new(
            "v1.3.7",
            "Floating Mini Bar, StageDepth Optical Stack Bokeh, Preset Save As & StudioLight Fix",
            false,
            null,
            [
                new("FIXED", 2, "Studio Lighting Compilation Fix",
                    "Fixed an issue where Lumia_StudioLight.fx could fail to compile on DirectX 11 ReShade and GShade setups, and cleaned up compiler warnings so Studio Lighting, Visible 3D Neon, and Volumetric Beams load cleanly right out of the box."),
                new("NEW", 0, "Stage Depth Now Blooms with Optical Stack DoF",
                    "Custom Stage Depth backdrops now naturally participate in GPose Optical Stack Depth of Field — turning background lights and scenery into silky, lens-accurate physical bokeh matching your f-stop and aperture blades, with clean edge protection (including 90° vertical shots) and zero double-blurring."),
                new("NEW", 0, "Floating Mini Bar (/lumia mini)",
                    "Collapse the full Hub into a sleek, draggable 2-row glass capsule with all module toggles, Studio <-> Companion mode switch, Quick Preset Composer (< / Folder-Tree Explorer / >), persistent Clean/Conflict status pill (with 1-click Fix & Fix All), live 'Compiling Shaders...' indicator, Shaders/Bridge pills, and Smart Fast Reload."),
                new("NEW", 4, "Save As New Copy, Open Folder & Smart Per-Preset Pre-UI",
                    "Clicking Save now opens a clean centered Save dialog where you can name a new .ini copy in the same folder (leaving the original creator preset 100% untouched) or overwrite the active preset, with Save Location preview and a 1-click Open Preset Folder button. Native Pre-UI also remembers its ON/OFF state per Companion preset and restores automatically when switching back to All-in-One Studio."),
                new("POLISH", 1, "Light & Pastel Theme Readability Polish",
                    "Colored headings, status labels, Welcome Guide highlights, and Starter Look dropdown headers now automatically adapt to your theme's background so text stays razor-sharp even on vibrant pastel themes like Sakura Pink."),
                new("POLISH", 3, "Overhauled User Guide, Patch Notes & Cleaner Icons",
                    "Rebuilt both the User Guide and Patch Notes tabs into searchable 2-column readers, standardized all Reset / Reload / Refresh vector icons across the UI, pinned the Mini button cleanly to the right of the status bar, and improved the status pill to show 'FX Paused' (1-click resume) when ReShade effects are toggled off globally."),
            ]),
        new(
            "v1.3.6",
            "New Year Update: Live Theme Builder & Stability Polish",
            false,
            "I hope you had a great year! Thank you for all the love and support, and wishing you a wonderful new year ahead, full of fresh inspiration and amazing GPose shots.",
            [
                new("NEW", 0, "Live Theme Builder & My Theme Tab",
                    "Design your own Dark or Light UI themes in real time (/lumia theme or Settings -> My Theme), generate a complete theme from just 2 colors with 5 mood styles (Balanced, Pastel, Contrast, Neon, Warm), check text readability live, and use 50-step Undo / Redo / Reset while experimenting."),
                new("NEW", 4, "Save & Share Themes on Discord",
                    "Save your custom themes permanently under My Theme and share them with friends using compact LUMIATHEME1: share codes."),
                new("NEW", 3, "Window Ornaments & Custom PNG Textures",
                    "Dress up the Lumia Studio window with 7 built-in motifs (Cat Paw, Starlight, Paw & Starlight, Sakura Petal, Sweet Heart, Crescent Moon, Aetheryte Crystal) or your own transparent PNGs from ThemeTextures, with 3 layout styles, Opacity, Scale, and smart Theme Accent tinting."),
                new("POLISH", 1, "Light Theme & Stability Polish",
                    "Improved Light Mode readability in the Preset Profile Inspector and Engine status panel, fixed theme grid scrollbar margins in Settings, and strengthened safety checks during plugin unload, theme code imports, and zone transitions."),
            ]),
        new(
            "v1.3.5",
            "Hotfix: Preset Explorer Dropdown & Light Mode Readability",
            true,
            null,
            [
                new("FIXED", 2, "Steady Preset Explorer Dropdown",
                    "Fixed the Preset Composer dropdown flickering in width when the Lumia Studio window is resized wider."),
                new("POLISH", 1, "Clearer Folder Labels in Light Themes",
                    "Subfolder names inside Preset Explorer now adapt automatically for crisp readability across all Light themes."),
            ]),
        new(
            "v1.3.4",
            "Starlight & Performance Update",
            false,
            "Merry Christmas & Happy Starlight Celebration! Thank you for capturing wonderful moments with Lumia Studio.",
            [
                new("POLISH", 2, "6x Faster Studio Lighting",
                    "Lumia_StudioLight.fx now loads and compiles over 6x faster while running lighter and smoother during GPose sessions — 100% compatible with your existing presets."),
                new("POLISH", 1, "Crisper 3D Light Gizmos",
                    "3D wireframe guides for all 11 light types are now sharper and more responsive with zero extra GPU overhead."),
                new("NEW", 0, "17 New Studio UI Themes (23 Total)",
                    "Added new Dark and Light palettes inspired by Starlight, Dawntrail, Sharlayan, and across Eorzea, paired with a compact Dark / Light theme picker in Settings."),
                new("POLISH", 3, "Complete Light Theme Polish",
                    "All studio tools, widgets, banners, welcome guide, and buttons now adapt cleanly to every Light and Dark theme with consistent colors and clear readability."),
            ]),
        new(
            "v1.3.3",
            "Daylight Paper Polish, Upgraded Shader Realism & Rock-Solid Stability",
            false,
            null,
            [
                new("POLISH", 0, "Refreshed Daylight Paper (Light Theme)",
                    "Rebuilt Daylight Paper with crisp card depth, high-contrast ink icons, clean porcelain preset buttons, readable gallery labels, and auto-deepened custom pastel accents so tabs and sliders stay effortless to read."),
                new("POLISH", 1, "Upgraded Lighting, GI, Color & Optics Quality",
                    "Smoother highlight rolloff on bright armor and skin, cleaner backlit volumetric beams, sharper SSGI & GodRays with lower idle GPU overhead, seamless 3D Particles & Stage Backdrops, and accurate 4K/8K bokeh proportions."),
                new("FIXED", 2, "Broader ReShade & GShade Compatibility",
                    "Fixed shader compile errors reported on certain ReShade and GShade setups so all 8 bundled shaders compile cleanly out of the box."),
                new("FIXED", 4, "Crash-Free Unload & Safer Preset Composer",
                    "Fixed a rare crash when unloading or updating Lumia Studio in Dalamud, added automatic .bak backups for _Lumia.ini safe copies, smarter Auto-Sort, and a tidier Detected Paths dropdown."),
            ]),
        new(
            "v1.3.2",
            "Hotfix: Clean All-in-One <-> Companion Mode Switching",
            true,
            null,
            [
                new("FIXED", 2, "Remember Your Companion Setup",
                    "Switching from Companion Mode back to All-in-One Studio now automatically saves your latest preset edits first — so shaders you turned off stay off when you return."),
                new("FIXED", 4, "Clean All-in-One Studio Pipeline",
                    "Returning to All-in-One Studio now automatically turns off leftover external shaders and keeps your 8 core Lumia modules neatly ordered at the top."),
            ]),
        new(
            "v1.3.1",
            "Studio Color Themes, 12 World-Locked Gobos, Disco Mirror Ball & Composer Polish",
            false,
            null,
            [
                new("NEW", 0, "6 Curated Studio Palettes + Smarter Preset Detection",
                    "Personalize Lumia Studio with Obsidian Glass, Sakura Dusk, Nordic Frost, Leica Carbon, Matcha Velvet, or Daylight Paper, plus automatic subfolder scanning for Master Presets."),
                new("NEW", 1, "12 World-Locked Gobos, 360° Disco Mirror Ball & 10 IES Profiles",
                    "Project Window Panes, Cathedral Arches, Dappled Foliage, Stained Glass, and Disco Prisms locked to 3D world space; spin a 360° Disco Mirror Ball with Stacked DoF auto-freeze; and enjoy 10 photometric IES curves with volumetric beams."),
                new("FIXED", 4, "1-Click MultiLUT & Dynamic Shader Controls",
                    "Toggling extra shader passes or changing bound LUT selectors in Preset Composer now updates smoothly in a single click without snapping back."),
            ]),
        new(
            "v1.3.0",
            "Preset Composer, Companion Mode & Profile Picture Cropper",
            false,
            null,
            [
                new("NEW", 4, "Preset Composer Workspace (Mix & Match Inside Lumia)",
                    "Browse and switch presets with a Folder-Tree Explorer, search hundreds of shaders, drag & drop technique order, tune live external shader sliders with 100-step Undo/Redo, and 1-click 3-tier Auto-Sort."),
                new("NEW", 0, "All-in-One Studio vs Companion Mode & Conflict Guard",
                    "Switch effortlessly between Lumia's pure Master Preset and Companion Mode (which pauses Lumia ColorStudio at 0% GPU so external preset colors stay untouched), with 1-click conflict advisories and live FX sync."),
                new("NEW", 3, "Interactive Circular Profile Picture Cropper",
                    "Frame your Live Broadcast & Social Overlay avatar with drag-to-pan and up to 4x zoom for both live GPose previews and lossless PNG screenshots."),
            ]),
        new(
            "v1.2.1",
            "3D Volumetric Beams, Portrait Depth Control & Smarter Eye-AF",
            false,
            null,
            [
                new("NEW", 1, "3D Volumetric Beams & Portrait-Ready GodRays",
                    "Add 3D volumetric light beams and Tyndall dust to studio lights, stronger spotlight throw, and upright 9:16 portrait-aware GodRays 2D Pad & on-screen sun handle."),
                new("NEW", 2, "Portrait Depth Control (f/1.4 - f/16) & Rotatable Streaks",
                    "Fine-tune background blur intensity per aperture stop in Portrait Auto-Blur, rotate Anamorphic Streaks with Auto-Follow Camera Roll, and enjoy height-accurate 3D Eye-AF across every race."),
                new("POLISH", 0, "1-Click Shader Update Banner & 4-Tab Settings",
                    "Added a gentle 1-click update banner whenever newer bundled shaders are available, paired with a cleaner 4-tab Settings layout."),
            ]),
        new(
            "v1.2.0",
            "True PBR Studio Lighting, Cinema Optics, Social Overlays & Preset Groups",
            false,
            null,
            [
                new("NEW", 1, "True PBR Shading, Neon Sphere Orb & Atmospheric Mist",
                    "More natural skin, fabric, and metallic reflections, 360° Sphere Light (Solid Neon, Hollow Rim, Frosted Moon), Spindle Coil & Flat Portal spirals, and depth-aware Atmospheric Mist."),
                new("NEW", 2, "Cinema Optics, Vintage Bokeh & 4-Season Starter Looks",
                    "Added Black Pro-Mist, Anamorphic Streak, Swirly Vintage Bokeh, Analog Light Leaks, 20 new 4-Season Starter Looks (68 total), and colored Preset Groups."),
                new("NEW", 3, "Social Live & Feed Overlays, Stage Bokeh & Typography",
                    "Added Instagram Live, TikTok Live, YouTube Live, Twitch, Reels & FYP overlays, Stage Depth optical bokeh & edge light wrap, and camera-matched screenshot burn-in fonts."),
            ]),
        new(
            "v1.1.1",
            "Optical Stack Particle Bokeh, Viewfinder Polish & Auto-Crop Safety",
            false,
            null,
            [
                new("POLISH", 3, "Particles + Optical Stack Bokeh & Viewfinder Readability",
                    "Particles blur smoothly with Optical Stack captures and pause motion while stacking; upgraded iPhone, Android Pro, Cinema, Mirrorless, Rangefinder, and Retro 35mm viewfinders."),
                new("FIXED", 2, "Safer Manual Photo Rotation with Auto-Crop",
                    "Manually rotating screenshots in Windows Photos while Vertical Mode is active will no longer trigger a second rotation."),
            ]),
        new(
            "v1.1.0",
            "Stage & Framing, Multi-Layer Stickers & Studio Polish",
            false,
            null,
            [
                new("NEW", 1, "20 World-Space Studio Lights, Live-FOV SSGI & GodRays",
                    "Full studio lighting suite with Visible 3D Neon, 8 soft shadow slots, natural bounce GI, and 4 GodRays placement modes."),
                new("NEW", 2, "GPose Stacked Optical DoF & HDR Color Studio",
                    "Multi-frame physical bokeh with 3D Head-Bone Eye-AF, 4K/8K auto-restacking, HDR Bloom, Color Wheels, Selective HSL, and Spline Curves."),
                new("NEW", 3, "Stage & Framing, Stickers, Viewfinders & Vertical Previewer",
                    "10 bundled backdrops + 8K custom PNGs, 3D depth-occluded particles, 16 bundled PNG sticker presets, 6 camera viewfinders, and 90° Vertical Previewer with Auto-Crop."),
                new("NEW", 0, "Native Pre-UI, Unified Hub & Privacy-Safe Diagnostics",
                    "Clean menu rendering behind FFXIV HUD, Full-Scene Presets with LUMIA1 share codes, Welcome Guide (/lumia welcome), and 1-click Support Report."),
            ]),
    ];

    private static readonly string CachedReleaseCountLabel = $"{PatchReleases.Length} Releases";

    private Vector4 ResolvePatchAccent(int kind) => kind switch
    {
        1 => StudioTheme.AdaptText(StudioTheme.AccentLighting),
        2 => StudioTheme.StatusGreen,
        3 => StudioTheme.AdaptText(StudioTheme.AccentStage),
        4 => StudioTheme.AdaptText(StudioTheme.AccentComposer),
        _ => StudioTheme.AdaptText(StudioTheme.AccentHub),
    };

    private void DrawHubPatchNotes()
    {
        var pal = StudioTheme.ActivePalette;
        bool isLight = pal.IsLight;
        Vector4 verCol = StudioTheme.AdaptText(new(1.00f, 0.80f, 0.30f, 1f));

        // Top Search Bar + Release Count Pill
        bool hasQuery = !string.IsNullOrEmpty(_patchSearch);
        float countW = ImGui.CalcTextSize(CachedReleaseCountLabel).X + 16f;
        float clrW = hasQuery ? 24f : 0f;
        float searchW = MathF.Max(140f, ImGui.GetContentRegionAvail().X - countW - clrW - (hasQuery ? 12f : 8f));

        ImGui.SetNextItemWidth(searchW);
        ImGui.InputTextWithHint("##pn_search", "Search patch notes (e.g. mini bar, theme, save as, eye-af)...", ref _patchSearch, 96);
        if (hasQuery)
        {
            ImGui.SameLine(0, 4f);
            if (ImGui.SmallButton("X##pn_clr"))
                _patchSearch = string.Empty;
        }
        ImGui.SameLine(0, 6f);
        StudioTheme.DrawVersionPill(CachedReleaseCountLabel, verCol, "Lumia Studio Release History");

        ImGui.Spacing();

        string q = _patchSearch.Trim();
        bool searching = q.Length > 0;

        float availW = MathF.Max(300f, ImGui.GetContentRegionAvail().X);
        float sideW = Math.Clamp(availW * 0.24f, 108f, 134f);

        // Left Version Sidebar
        if (ImGui.BeginChild("##pn_sidebar", new Vector2(sideW, 0f), true))
        {
            var dl = ImGui.GetWindowDrawList();
            float btnW = MathF.Max(76f, ImGui.GetContentRegionAvail().X);

            for (int i = 0; i < PatchReleases.Length; i++)
            {
                var rel = PatchReleases[i];
                bool matchesSearch = !searching
                    || rel.Version.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || rel.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!matchesSearch)
                {
                    for (int ii = 0; ii < rel.Items.Length; ii++)
                    {
                        var it = rel.Items[ii];
                        if (it.Tag.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || it.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || it.Body.Contains(q, StringComparison.OrdinalIgnoreCase))
                        {
                            matchesSearch = true;
                            break;
                        }
                    }
                }

                if (!matchesSearch)
                    continue;

                bool isSel = !searching && _patchSelectedIdx == i;
                Vector4 acc = i == 0 ? verCol : StudioTheme.AdaptText(StudioTheme.AccentHub);
                Vector2 p0 = ImGui.GetCursorScreenPos();
                Vector2 sz = new(btnW, 22f);

                if (ImGui.InvisibleButton($"##pn_ver_{i}", sz))
                {
                    _patchSelectedIdx = i;
                    if (searching) _patchSearch = string.Empty;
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
                dl.AddText(new Vector2(p0.X + 8f, ty), txtCol, rel.Version);

                // Right-aligned micro badge: NEW for latest, Fix for hotfix
                if (i == 0 || rel.IsHotfix)
                {
                    string bTxt = i == 0 ? "NEW" : "Fix";
                    Vector4 bCol = i == 0 ? StudioTheme.StatusGreen : StudioTheme.UiTextMuted;
                    Vector2 bSz = ImGui.CalcTextSize(bTxt);
                    float bx = p0.X + sz.X - bSz.X - 6f;
                    if (i == 0)
                    {
                        dl.AddRectFilled(new Vector2(bx - 3f, p0.Y + 3.5f), new Vector2(bx + bSz.X + 3f, p0.Y + sz.Y - 3.5f),
                            ImGui.ColorConvertFloat4ToU32(new Vector4(bCol.X, bCol.Y, bCol.Z, isLight ? 0.15f : 0.20f)), 3f);
                    }
                    dl.AddText(new Vector2(bx, ty), ImGui.ColorConvertFloat4ToU32(bCol), bTxt);
                }
            }
        }
        ImGui.EndChild();

        ImGui.SameLine(0, 6f);

        // Right Release Reading Pane
        if (ImGui.BeginChild("##pn_reader", Vector2.Zero, true))
        {
            if (searching)
            {
                int matchCount = 0;
                foreach (var rel in PatchReleases)
                {
                    foreach (var item in rel.Items)
                    {
                        bool hit = rel.Version.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || rel.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || item.Tag.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                                || item.Body.Contains(q, StringComparison.OrdinalIgnoreCase);
                        if (!hit) continue;

                        matchCount++;
                        DrawPatchNoteCard(item, ResolvePatchAccent(item.ColorKind), rel.Version);
                    }
                }

                if (matchCount == 0)
                    ImGui.TextDisabled($"No patch notes match \"{q}\".");
            }
            else
            {
                int idx = Math.Clamp(_patchSelectedIdx, 0, PatchReleases.Length - 1);
                var rel = PatchReleases[idx];

                float hdrWrapW = MathF.Max(140f, ImGui.GetContentRegionAvail().X - 4f);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + hdrWrapW);
                ImGui.TextColored(verCol, $"{rel.Version} — {rel.Subtitle}");
                if (!string.IsNullOrEmpty(rel.Intro))
                {
                    ImGui.Spacing();
                    ImGui.TextDisabled(rel.Intro);
                }
                ImGui.PopTextWrapPos();

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                foreach (var item in rel.Items)
                    DrawPatchNoteCard(item, ResolvePatchAccent(item.ColorKind), versionTag: null);
            }
        }
        ImGui.EndChild();
    }

    private static void DrawPatchNoteCard(PatchCard item, Vector4 accent, string? versionTag)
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

        // Inline tag pill (NEW / FIXED / POLISH) + Title
        Vector2 tagSz = ImGui.CalcTextSize(item.Tag);
        Vector2 tagP0 = ImGui.GetCursorScreenPos();
        Vector2 tagBox = new(tagSz.X + 8f, tagSz.Y + 2f);
        dl.AddRectFilled(tagP0, tagP0 + tagBox,
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, pal.IsLight ? 0.14f : 0.20f)), 3.5f);
        dl.AddText(tagP0 + new Vector2(4f, 1f), ImGui.ColorConvertFloat4ToU32(accent), item.Tag);
        ImGui.Dummy(tagBox);

        ImGui.SameLine(0, 6f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + MathF.Max(80f, wrapW - tagBox.X - 6f));
        ImGui.TextColored(pal.Text, item.Title);
        if (!string.IsNullOrEmpty(versionTag))
        {
            ImGui.SameLine(0, 6f);
            ImGui.TextDisabled($"[{versionTag}]");
        }
        ImGui.PopTextWrapPos();

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapW);
        ImGui.TextColored(StudioTheme.UiTextSecondary, item.Body);
        ImGui.PopTextWrapPos();

        ImGui.EndGroup();

        Vector2 endPos = ImGui.GetItemRectMax();
        float cardH = MathF.Max(38f, (endPos.Y - startPos.Y) + padY);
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
