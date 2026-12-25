using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// First-run Welcome & Quick Setup pop-up window for Lumia Studio.
/// Shown once on initial install (after entering the game) and re-openable anytime
/// via `/lumia welcome` or Settings -> Welcome Popup.
/// </summary>
public sealed class WelcomePopupView
{
    public void Draw(
        ref bool isOpen,
        StudioConfig cfg,
        EmbeddedBridgeLoader bridgeLoader,
        ShaderInstaller shaderInstaller,
        uint bridgeVersion,
        Action onOpenGuidedSetup,
        Action onOpenHub,
        Action onDismissed)
    {
        if (!isOpen)
            return;

        using var theme = StudioTheme.Push(0, cfg.WindowBgAlpha);

        var vp = ImGui.GetMainViewport();
        Vector2 center = vp.Pos + vp.Size * 0.5f;
        float maxH = MathF.Max(460f, vp.Size.Y * 0.86f);
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(600f, 360f), new Vector2(600f, maxH));
        ImGui.SetNextWindowSize(new Vector2(600f, MathF.Min(650f, maxH)), ImGuiCond.Appearing);

        var flags = ImGuiWindowFlags.NoResize
                  | ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.NoSavedSettings;

        bool windowStillOpen = isOpen;
        bool visible = ImGui.Begin("Welcome to Lumia Studio###LumiaWelcomePopup", ref windowStillOpen, flags);
        try
        {
            if (visible)
            {
                bool light = StudioTheme.IsLightTheme;
                Vector4 colAccent = light ? StudioTheme.ActiveAccent : new Vector4(0.72f, 0.78f, 0.96f, 1.00f);
                Vector4 colCyan   = StudioTheme.AdaptText(new Vector4(0.38f, 0.86f, 1.00f, 1.00f));
                Vector4 colMint   = StudioTheme.AdaptText(new Vector4(0.32f, 0.94f, 0.62f, 1.00f));
                Vector4 colGreen  = StudioTheme.StatusGreen;
                Vector4 colAmber  = StudioTheme.StatusAmber;
                Vector4 colRed    = StudioTheme.StatusRed;
                Vector4 colSlate  = light ? new Vector4(0.26f, 0.33f, 0.44f, 1.00f) : new Vector4(0.80f, 0.84f, 0.90f, 1.00f);

                string pluginVer = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

                ImGui.TextColored(colAccent, $"Welcome to Lumia Studio v{pluginVer}");
                ImGui.TextWrapped(
                    "Your all-in-one virtual photography studio for FFXIV GPose & Gameplay, built to make studio lighting, dreamy portraits, and vibrant color effortless.");

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                // Reserve bottom footer height so action buttons + tip line always stay unclipped
                float footerH = 82f;
                float scrollH = MathF.Max(180f, ImGui.GetContentRegionAvail().Y - footerH);

                if (StudioTheme.BeginScrollChild("##LumiaWelcomeBody", new Vector2(0f, scrollH)))
                {
                    // --- 0. Privacy Principle (Top Priority) ---
                    ImGui.TextColored(colGreen, "Your Privacy Comes First");
                    ImGui.TextWrapped(
                        "We value your privacy, and that is our core principle for building your trust. " +
                        "That's why Lumia Studio runs completely locally on your PC, with no tracking, no analytics, and no silent background downloads. " +
                        "Every automated helper (shader setup, GPose triggers, or auto-crop) is 100% optional: if you prefer doing things manually, " +
                        "you're always in full control and nothing is ever changed without your click. " +
                        "Even our support report automatically hides your Windows username and never includes your character name.");

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    // --- 1. Live Setup Readiness ---
                    ImGui.TextColored(colCyan, "Setup Status");
                    bool bridgeReady = bridgeLoader.State == BridgeHostState.Ready || bridgeVersion > 0;
                    ImGui.Bullet();
                    ImGui.TextUnformatted("ReShade 6 Connection:");
                    ImGui.SameLine(0, 6);
                    if (bridgeReady)
                    {
                        string verStr = bridgeVersion > 0 ? EmbeddedBridgeLoader.FormatVersion(bridgeVersion) : "Ready";
                        ImGui.TextColored(colGreen, $"Ready ({verStr})");
                    }
                    else if (bridgeLoader.State is BridgeHostState.NoAddonSupport or BridgeHostState.GShadeIncompatible)
                    {
                        ImGui.TextColored(colAmber, "ReShade needs Full Add-on Support enabled");
                    }
                    else
                    {
                        ImGui.TextColored(colRed, "Not connected (requires ReShade 6.0+ with Full Add-on Support)");
                    }

                    int synced = shaderInstaller.Statuses.Count(s => s.State == ShaderInstallState.UpToDate);
                    int total = shaderInstaller.Statuses.Count > 0 ? shaderInstaller.Statuses.Count : ShaderInstaller.CoreShaderFiles.Length;
                    bool shadersReady = total > 0 && synced == total && !shaderInstaller.AnyMissingOrOutdated && !shaderInstaller.HasDuplicateOrMisplaced;

                    ImGui.Bullet();
                    ImGui.TextUnformatted("Studio Effects:");
                    ImGui.SameLine(0, 6);
                    if (shadersReady)
                        ImGui.TextColored(colGreen, $"{synced}/{total} Ready");
                    else
                        ImGui.TextColored(colAmber, $"{synced}/{total} Installed (click Guided Shader Setup below)");

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    // --- 2. First-Timer Quick Start Guide ---
                    ImGui.TextColored(colCyan, "First-Timer Quick Start");
                    ImGui.Spacing();

                    DrawStep(colAmber, "1. One-Time Setup:",
                        "Click 'Guided Shader Setup' below, install the bundled effects & Master Preset, click Reload ReShade, then pick 'LumiaStudio_Master.ini' in ReShade.");
                    DrawStep(colAmber, "2. Check Depth & Clean Menus:",
                        "Press Home to open ReShade and make sure your Depth option is checked under Add-ons -> Depth so lights, blur, and backdrops wrap neatly around your character. Enable 'Native Pre-UI' in Settings to keep game menus crisp and untinted.");
                    DrawStep(colAmber, "3. Shoot in /gpose:",
                        "Type /lumia anytime to open the Studio Hub. Turn on only the modules you want. Anything turned OFF uses zero extra performance.");
                    DrawStep(colAmber, "4. Quick Photography Tips:",
                        "Start fast with Quick Rigs (instant studio lighting) and 48 Starter Looks (instant color moods). Press Scroll Lock to hide windows before taking a screenshot.");

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    // --- 3. Workspaces & Modules Overview (Zero Jargon) ---
                    ImGui.TextColored(colMint, "Workspaces & Modules at a Glance");
                    ImGui.Spacing();

                    DrawWorkspaceSummary(colAccent, "Studio Hub (/lumia)",
                        "Your home dashboard for quick ON/OFF toggles, saving or sharing Full-Scene Presets (lighting, color, and stage all in one), and reading the full guide.");
                    DrawWorkspaceSummary(colAmber, "Lighting & GI (/llight)",
                        "Place up to 20 movable 3D studio lights (softboxes, spotlights, neon tubes, rings, sun), add soft natural bounce light, and create atmospheric sunbeams (GodRays).");
                    DrawWorkspaceSummary(colCyan, "Camera & Color (/lcolor)",
                        "Pick from 68 built-in Starter Looks & iconic camera styles, create creamy background blur (Optical DoF) with automatic face/eye focus, and fine-tune tone, glow, and color.");
                    DrawWorkspaceSummary(colMint, "Stage & Framing",
                        "Swap the backdrop behind your character (Stage Backdrops), add floating 3D Particles (sakura petals, snow, feathers, butterflies, fireflies), layer custom PNG Stickers & frames, preview upright portraits (Vertical Previewer + Auto-Crop), and use live Camera & Social Overlays.");
                    DrawWorkspaceSummary(colSlate, "Settings",
                        "One-click effect installer, GPose auto-open options, clean menu mode, and quick diagnostic tools.");
                }
                ImGui.EndChild();

                ImGui.Separator();
                ImGui.Spacing();

                // --- Action Buttons (Pinned Footer) ---
                float availW = ImGui.GetContentRegionAvail().X;
                float gap = 8f;
                float btnW = MathF.Floor((availW - gap * 2f) / 3f);
                Vector2 btnSize = new(btnW, 30f);

                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.40f, 0.66f, 0.96f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.50f, 0.78f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.14f, 0.34f, 0.56f, 1.00f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.00f, 1.00f, 1.00f, 1.00f));
                if (ImGui.Button("Guided Shader Setup", btnSize))
                {
                    windowStillOpen = false;
                    onOpenGuidedSetup();
                }
                ImGui.PopStyleColor(4);

                ImGui.SameLine(0, gap);
                if (ImGui.Button("Open Studio Hub", btnSize))
                {
                    windowStillOpen = false;
                    onOpenHub();
                }

                ImGui.SameLine(0, gap);
                if (ImGui.Button("Dismiss", btnSize))
                {
                    windowStillOpen = false;
                }

                ImGui.Spacing();
                ImGui.TextDisabled("Tip: Re-open anytime with /lumia welcome or Settings -> Welcome Popup.");
            }
        }
        finally
        {
            ImGui.End();
        }

        if (!windowStillOpen)
        {
            isOpen = false;
            onDismissed();
        }
    }

    private static void DrawStep(Vector4 titleCol, string title, string body)
    {
        ImGui.TextColored(titleCol, title);
        ImGui.Indent(10f);
        ImGui.TextWrapped(body);
        ImGui.Unindent(10f);
        ImGui.Spacing();
    }

    private static void DrawWorkspaceSummary(Vector4 titleCol, string name, string description)
    {
        ImGui.Bullet();
        ImGui.TextColored(titleCol, name);
        ImGui.Indent(16f);
        ImGui.TextWrapped(description);
        ImGui.Unindent(16f);
        ImGui.Spacing();
    }
}
