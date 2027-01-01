using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

public sealed partial class SettingsView
{
    // ========================================================================
    //  SUB-TAB 1: GENERAL & UI (3 MODERN GLASS CARDS)
    // ========================================================================
    private void DrawGeneralAndUiTab(
        StudioConfig cfg,
        Action applyRuntimeUiSettings,
        Action applyModuleDefaultsNow,
        string[] sceneFiles,
        string scenePresetDir,
        Action? openThemeBuilderNew,
        Action<CustomThemeDto>? openThemeBuilderEdit,
        Vector4 hdrCyan,
        Vector4 hdrMint,
        ref bool dirty)
    {
        bool localDirty = dirty;

        // Card 1: Startup & GPose Automation
        DrawSettingsCard("Startup & GPose Automation", hdrCyan, null, default, innerW =>
        {
            bool autoOpen = cfg.AutoOpenInGpose;
            if (ImGui.Checkbox("Auto-Open Lumia Studio when entering /gpose##gen_auto_open", ref autoOpen))
            {
                cfg.AutoOpenInGpose = autoOpen;
                localDirty = true;
            }

            bool autoClose = cfg.AutoCloseOnExitGpose;
            if (ImGui.Checkbox("Auto-Close Lumia Studio when exiting /gpose##gen_auto_close", ref autoClose))
            {
                cfg.AutoCloseOnExitGpose = autoClose;
                localDirty = true;
            }

            bool rememberStates = cfg.RememberModuleStates;
            if (ImGui.Checkbox("Remember module ON/OFF & GPose-Only states across sessions##gen_rem", ref rememberStates))
            {
                cfg.RememberModuleStates = rememberStates;
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Restores your Light, SSGI, DoF, and Color toggles automatically when you relaunch FFXIV.");

            ImGui.Spacing();
            float comboW = MathF.Min(250f, MathF.Max(140f, innerW - 185f));

            int startWs = Math.Clamp(cfg.StartupWorkspace, 0, StartupWorkspaceOptions.Length - 1);
            ImGui.SetNextItemWidth(comboW);
            if (ImGui.Combo("Startup Workspace##gen_startws", ref startWs, StartupWorkspaceOptions, StartupWorkspaceOptions.Length))
            {
                cfg.StartupWorkspace = startWs;
                localDirty = true;
            }

            string[] presetNames = BuildPresetComboList(sceneFiles, scenePresetDir);

            int gpIdx = FindPresetIndex(presetNames, cfg.AutoLoadGameplayPreset);
            ImGui.SetNextItemWidth(comboW);
            if (ImGui.Combo("Auto-Load Scene (Startup)##gen_autostart", ref gpIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGameplayPreset = gpIdx == 0 ? string.Empty : presetNames[gpIdx];
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset once when Lumia Studio starts.");

            int gposeIdx = FindPresetIndex(presetNames, cfg.AutoLoadGposePreset);
            ImGui.SetNextItemWidth(comboW);
            if (ImGui.Combo("Auto-Load Scene (Enter GPose)##gen_autogp", ref gposeIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGposePreset = gposeIdx == 0 ? string.Empty : presetNames[gposeIdx];
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset whenever you enter /gpose.");
        });

        ImGui.Spacing();

        // Card 2: Appearance, Studio Theme, Ornaments & 3D Gizmo
        DrawSettingsCard("Appearance, Studio Theme & 3D Gizmo", hdrMint, StudioTheme.ActivePalette.Name, StudioTheme.ActiveAccent, innerW =>
        {
            float themeAvailW = MathF.Max(200f, innerW);
            var palettes = StudioTheme.Palettes;
            cfg.CustomThemes ??= [];
            int darkCount = 0;
            int lightCount = 0;
            for (int i = 0; i < palettes.Length; i++)
            {
                if (palettes[i].IsLight) lightCount++;
                else darkCount++;
            }
            int myCount = cfg.CustomThemes.Count;

            if (_themeTab < 0)
                _themeTab = StudioTheme.HasActiveCustomTheme ? 2 : (StudioTheme.ActivePalette.IsLight ? 1 : 0);

            // Filter Pills Row: [Dark (N)] [Light (M)] [My Theme (K)]
            string darkLbl  = $"Dark ({darkCount})";
            string lightLbl = $"Light ({lightCount})";
            string myLbl    = $"My Theme ({myCount})";
            const float fGap = 5f;
            float pillW = MathF.Max(64f, MathF.Floor((themeAvailW - fGap * 2f) / 3f));

            if (StudioTheme.DrawOptionPill("##theme_flt_dark", darkLbl, new Vector2(pillW, 22f), _themeTab == 0, StudioTheme.AccentSettings, "Show Dark Themes"))
                _themeTab = 0;
            ImGui.SameLine(0, fGap);
            if (StudioTheme.DrawOptionPill("##theme_flt_light", lightLbl, new Vector2(pillW, 22f), _themeTab == 1, StudioTheme.StatusAmber, "Show Light Themes"))
                _themeTab = 1;
            ImGui.SameLine(0, fGap);
            if (StudioTheme.DrawOptionPill("##theme_flt_my", myLbl, new Vector2(themeAvailW - pillW * 2f - fGap * 2f, 22f), _themeTab == 2, StudioTheme.StatusGreen, "Show your custom saved themes & Theme Builder"))
                _themeTab = 2;

            ImGui.Spacing();

            const float swGap = 5f;
            if (_themeTab == 2)
            {
                if (cfg.CustomThemes.Count == 0)
                {
                    var emptyDl = ImGui.GetWindowDrawList();
                    Vector2 e0 = ImGui.GetCursorScreenPos();
                    const float emptyH = 74f;
                    Vector2 e1 = e0 + new Vector2(themeAvailW, emptyH);
                    var p = StudioTheme.ActivePalette;
                    emptyDl.AddRectFilled(e0, e1, ImGui.ColorConvertFloat4ToU32(new Vector4(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.45f)), 6f);
                    emptyDl.AddRect(e0, e1, ImGui.ColorConvertFloat4ToU32(new Vector4(p.Border.X, p.Border.Y, p.Border.Z, 0.40f)), 6f);

                    ImGui.SetCursorScreenPos(e0 + new Vector2(10f, 10f));
                    ImGui.TextDisabled("No custom themes yet — craft one from 2 colors or import a friend's share code!");

                    float halfActW = MathF.Floor((themeAvailW - 20f - swGap) * 0.5f);
                    ImGui.SetCursorScreenPos(e0 + new Vector2(10f, 38f));
                    if (StudioTheme.DrawOptionPill("##my_theme_new_empty", "+ Create Custom Theme", new Vector2(halfActW, 25f), true, StudioTheme.ActiveAccent, "Open Theme Builder to create a custom theme."))
                        openThemeBuilderNew?.Invoke();
                    ImGui.SameLine(0, swGap);
                    if (StudioTheme.DrawOptionPill("##my_theme_imp_empty", "Import Share Code", new Vector2(themeAvailW - 20f - halfActW - swGap, 25f), false, StudioTheme.ActiveAccent, "Import a LUMIATHEME1 share code or JSON from your clipboard."))
                    {
                        if (TryImportCustomThemeFromClipboard(cfg, out string impMsg))
                            localDirty = true;
                        _toast = impMsg;
                    }
                    ImGui.SetCursorScreenPos(new Vector2(e0.X, e1.Y + 4f));
                    ImGui.Dummy(new Vector2(themeAvailW, 1f));
                }
                else
                {
                    const int myCols = 2;
                    const float myH = 30f;
                    bool myNeedsScroll = cfg.CustomThemes.Count > 6;
                    int deleteIdx = -1;

                    bool myGridOpen = !myNeedsScroll || ImGui.BeginChild("##ui_my_theme_scroll", new Vector2(themeAvailW, myH * 3f + swGap * 2f + 16f), true);
                    if (myGridOpen)
                    {
                        float myAvailW = myNeedsScroll ? MathF.Max(160f, ImGui.GetContentRegionAvail().X - 2f) : themeAvailW;
                        float cardW = MathF.Max(110f, MathF.Floor((myAvailW - swGap * (myCols - 1)) / myCols));
                        var myDl = ImGui.GetWindowDrawList();
                        for (int i = 0; i < cfg.CustomThemes.Count; i++)
                        {
                            var dto = cfg.CustomThemes[i];
                            var pal = StudioTheme.FromCustomDto(dto);
                            if (i % myCols != 0) ImGui.SameLine(0, swGap);

                            bool selected = StudioTheme.HasActiveCustomTheme
                                && string.Equals(cfg.ActiveCustomThemeName, dto.Name, StringComparison.OrdinalIgnoreCase);

                            Vector2 p0 = ImGui.GetCursorScreenPos();
                            Vector2 p1 = p0 + new Vector2(cardW, myH);

                            const float delW = 20f;
                            const float editW = 34f;
                            const float btnPad = 3f;
                            float mainW = MathF.Max(48f, cardW - editW - delW - btnPad * 3f);

                            bool clicked = ImGui.InvisibleButton($"##my_theme_{i}", new Vector2(mainW, myH));
                            bool hov = ImGui.IsItemHovered();
                            bool held = ImGui.IsItemActive();

                            StudioTheme.DrawGlassCardBackground(myDl, p0, p1, pal.AccentHub, 5.5f, selected, hov, held, respectUnifiedAccent: false);

                            Vector2 s0 = p0 + new Vector2(6f, 8f);
                            Vector2 s1 = s0 + new Vector2(14f, 14f);
                            myDl.AddRectFilled(s0, s1, ImGui.ColorConvertFloat4ToU32(new Vector4(pal.WinBg.X, pal.WinBg.Y, pal.WinBg.Z, 1f)), 3.5f);
                            myDl.AddRectFilled(s0 + new Vector2(7f, 7f), s1, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 2.5f);
                            myDl.AddRect(s0, s1, ImGui.ColorConvertFloat4ToU32(pal.IsLight
                                ? new Vector4(0.12f, 0.18f, 0.29f, 0.30f)
                                : new Vector4(1f, 1f, 1f, 0.28f)), 3.5f);

                            Vector4 lblCol = selected ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.Text;
                            Vector2 ts = ImGui.CalcTextSize(pal.Name);
                            float txtX = s1.X + 6f;
                            myDl.PushClipRect(new Vector2(txtX, p0.Y), new Vector2(p0.X + mainW - 2f, p1.Y), true);
                            myDl.AddText(new Vector2(txtX, p0.Y + (myH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(lblCol), pal.Name);
                            myDl.PopClipRect();

                            if (hov)
                                ImGui.SetTooltip($"{pal.Name} ({(pal.IsLight ? "Light" : "Dark")} Custom)\nLeft-Click: Apply · Right-Click: Share / Edit / Delete");

                            if (clicked && !selected)
                            {
                                cfg.ActiveCustomThemeName = dto.Name;
                                StudioTheme.ApplyConfig(cfg);
                                localDirty = true;
                            }

                            if (ImGui.BeginPopupContextItem($"##my_theme_ctx_{i}"))
                            {
                                if (ImGui.MenuItem("Edit in Theme Builder"))
                                    openThemeBuilderEdit?.Invoke(dto);
                                if (ImGui.MenuItem("Copy Share Code (Discord)"))
                                {
                                    ImGui.SetClipboardText(ThemeBuilderView.EncodeShareCode(dto));
                                    _toast = $"Copied share code for '{dto.Name}'.";
                                }
                                ImGui.Separator();
                                if (ImGui.MenuItem("Delete Theme"))
                                    deleteIdx = i;
                                ImGui.EndPopup();
                            }

                            float btnY = p0.Y + (myH - 20f) * 0.5f;
                            ImGui.SetCursorScreenPos(new Vector2(p1.X - delW - editW - btnPad * 2f, btnY));
                            if (ImGui.SmallButton($"Edit##my_ed_{i}"))
                                openThemeBuilderEdit?.Invoke(dto);
                            if (ImGui.IsItemHovered())
                                ImGui.SetTooltip($"Edit '{dto.Name}' in Theme Builder");

                            ImGui.SetCursorScreenPos(new Vector2(p1.X - delW - btnPad, btnY));
                            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusRed);
                            bool delClicked = ImGui.SmallButton($"X##my_del_{i}");
                            bool delHov = ImGui.IsItemHovered();
                            ImGui.PopStyleColor();
                            if (delHov)
                                ImGui.SetTooltip($"Delete '{dto.Name}'");
                            if (delClicked)
                                deleteIdx = i;

                            ImGui.SetCursorScreenPos(p0);
                            ImGui.Dummy(new Vector2(cardW, myH));
                        }
                    }
                    if (myNeedsScroll) ImGui.EndChild();

                    if (deleteIdx >= 0 && deleteIdx < cfg.CustomThemes.Count)
                    {
                        string removedName = cfg.CustomThemes[deleteIdx].Name;
                        cfg.CustomThemes.RemoveAt(deleteIdx);
                        if (string.Equals(cfg.ActiveCustomThemeName, removedName, StringComparison.OrdinalIgnoreCase))
                            cfg.ActiveCustomThemeName = string.Empty;
                        StudioTheme.ApplyConfig(cfg);
                        localDirty = true;
                        _toast = $"Deleted custom theme '{removedName}'.";
                    }

                    ImGui.Spacing();
                    float halfActW = MathF.Floor((themeAvailW - swGap) * 0.5f);
                    if (StudioTheme.DrawOptionPill("##my_theme_new", "+ Theme Builder", new Vector2(halfActW, 24f), StudioTheme.HasPreviewPalette, StudioTheme.ActiveAccent, "Open Theme Builder to create a new custom theme (/lumia themebuilder)."))
                        openThemeBuilderNew?.Invoke();
                    ImGui.SameLine(0, swGap);
                    if (StudioTheme.DrawOptionPill("##my_theme_imp", "Import Share Code", new Vector2(themeAvailW - halfActW - swGap, 24f), false, StudioTheme.ActiveAccent, "Import a LUMIATHEME1 share code or JSON from clipboard."))
                    {
                        if (TryImportCustomThemeFromClipboard(cfg, out string impMsg))
                            localDirty = true;
                        _toast = impMsg;
                    }
                }
            }
            else
            {
                bool showLight = _themeTab == 1;
                const int cols = 3;
                const float swH = 26f;
                int filteredCount = showLight ? lightCount : darkCount;
                bool needsScroll = filteredCount > 9;

                bool gridOpen = !needsScroll || ImGui.BeginChild("##ui_theme_scroll", new Vector2(themeAvailW, swH * 3f + swGap * 2f + 16f), true);
                if (gridOpen)
                {
                    float gridAvailW = needsScroll ? MathF.Max(180f, ImGui.GetContentRegionAvail().X - 2f) : themeAvailW;
                    float swW = MathF.Max(72f, MathF.Floor((gridAvailW - swGap * (cols - 1)) / cols));
                    var gridDl = ImGui.GetWindowDrawList();
                    int shownIdx = 0;
                    for (int i = 0; i < palettes.Length; i++)
                    {
                        var pal = palettes[i];
                        if (pal.IsLight != showLight) continue;

                        if (shownIdx % cols != 0) ImGui.SameLine(0, swGap);
                        shownIdx++;

                        bool selected = !StudioTheme.HasActiveCustomTheme && cfg.UiThemeId == i;
                        Vector2 p0 = ImGui.GetCursorScreenPos();
                        Vector2 p1 = p0 + new Vector2(swW, swH);

                        bool clicked = ImGui.InvisibleButton($"##ui_theme_{i}", new Vector2(swW, swH));
                        bool hov = ImGui.IsItemHovered();
                        bool held = ImGui.IsItemActive();

                        StudioTheme.DrawGlassCardBackground(gridDl, p0, p1, pal.AccentHub, 5.5f, selected, hov, held, respectUnifiedAccent: false);

                        Vector2 s0 = p0 + new Vector2(5f, 6f);
                        Vector2 s1 = s0 + new Vector2(14f, 14f);
                        gridDl.AddRectFilled(s0, s1, ImGui.ColorConvertFloat4ToU32(new Vector4(pal.WinBg.X, pal.WinBg.Y, pal.WinBg.Z, 1f)), 3.5f);
                        gridDl.AddRectFilled(s0 + new Vector2(7f, 7f), s1, ImGui.ColorConvertFloat4ToU32(pal.AccentHub), 2.5f);
                        gridDl.AddRect(s0, s1, ImGui.ColorConvertFloat4ToU32(pal.IsLight
                            ? new Vector4(0.12f, 0.18f, 0.29f, 0.30f)
                            : new Vector4(1f, 1f, 1f, 0.28f)), 3.5f);

                        Vector4 lblCol = selected ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.Text;
                        Vector2 ts = ImGui.CalcTextSize(pal.Name);
                        float txtX = s1.X + 6f;
                        gridDl.PushClipRect(new Vector2(txtX, p0.Y), new Vector2(p1.X - 4f, p1.Y), true);
                        gridDl.AddText(new Vector2(txtX, p0.Y + (swH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(lblCol), pal.Name);
                        gridDl.PopClipRect();

                        if (hov)
                            ImGui.SetTooltip($"{pal.Name} ({(pal.IsLight ? "Light" : "Dark")})");

                        if (clicked && !selected)
                        {
                            cfg.ActiveCustomThemeName = string.Empty;
                            cfg.UiThemeId = i;
                            StudioTheme.ApplyConfig(cfg);
                            localDirty = true;
                        }
                    }
                }
                if (needsScroll) ImGui.EndChild();
            }

            ImGui.Spacing();

            // Accent Mode Segmented Toggle: Per-Workspace vs Single Custom Accent
            var dl = ImGui.GetWindowDrawList();
            float segW = MathF.Floor((themeAvailW - swGap) * 0.5f);
            const float segH = 24f;
            for (int m = 0; m < 2; m++)
            {
                if (m == 1) ImGui.SameLine(0, swGap);
                bool isAct = (m == 0) ? !cfg.UiUseCustomAccent : cfg.UiUseCustomAccent;
                string segLabel = m == 0 ? "Per-Workspace Accent" : "Single Custom Accent";
                Vector2 sp0 = ImGui.GetCursorScreenPos();
                Vector2 sp1 = sp0 + new Vector2(segW, segH);

                bool clicked = ImGui.InvisibleButton($"##ui_acc_mode_{m}", new Vector2(segW, segH));
                bool hov = ImGui.IsItemHovered();
                bool held = ImGui.IsItemActive();

                StudioTheme.DrawGlassCardBackground(dl, sp0, sp1, StudioTheme.ActiveAccent, 5f, isAct, hov, held);
                Vector2 ts = ImGui.CalcTextSize(segLabel);
                Vector4 fg = isAct ? StudioTheme.ActiveAccent : StudioTheme.ActivePalette.TextDisabled;
                dl.AddText(sp0 + new Vector2((segW - ts.X) * 0.5f, (segH - ts.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(fg), segLabel);

                if (clicked && !isAct)
                {
                    cfg.UiUseCustomAccent = (m == 1);
                    StudioTheme.ApplyConfig(cfg);
                    localDirty = true;
                }
            }

            if (cfg.UiUseCustomAccent)
            {
                ImGui.Spacing();
                var quickAccs = StudioTheme.QuickAccents;
                for (int q = 0; q < quickAccs.Length; q++)
                {
                    if (q > 0) ImGui.SameLine(0, 6f);
                    var qa = quickAccs[q];
                    Vector2 dp0 = ImGui.GetCursorScreenPos();
                    const float dotSz = 20f;
                    bool clicked = ImGui.InvisibleButton($"##ui_qacc_{q}", new Vector2(dotSz, dotSz));
                    bool hov = ImGui.IsItemHovered();
                    bool match = MathF.Abs(cfg.UiCustomAccentR - qa.Rgb.X) < 0.03f
                              && MathF.Abs(cfg.UiCustomAccentG - qa.Rgb.Y) < 0.03f
                              && MathF.Abs(cfg.UiCustomAccentB - qa.Rgb.Z) < 0.03f;
                    Vector2 c = dp0 + new Vector2(dotSz * 0.5f, dotSz * 0.5f);
                    dl.AddCircleFilled(c, 8.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(qa.Rgb.X, qa.Rgb.Y, qa.Rgb.Z, 1f)), 20);
                    if (match || hov)
                        dl.AddCircle(c, 9.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, match ? 0.95f : 0.55f)), 20, match ? 2.0f : 1.2f);
                    if (hov)
                        ImGui.SetTooltip(qa.Name);
                    if (clicked)
                    {
                        cfg.UiCustomAccentR = qa.Rgb.X;
                        cfg.UiCustomAccentG = qa.Rgb.Y;
                        cfg.UiCustomAccentB = qa.Rgb.Z;
                        StudioTheme.ApplyConfig(cfg);
                        localDirty = true;
                    }
                }

                ImGui.SameLine(0, 10f);
                var customCol = new Vector3(cfg.UiCustomAccentR, cfg.UiCustomAccentG, cfg.UiCustomAccentB);
                ImGui.SetNextItemWidth(MathF.Max(110f, ImGui.GetContentRegionAvail().X - 4f));
                if (ImGui.ColorEdit3("##ui_custom_acc", ref customCol, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.PickerHueWheel))
                {
                    cfg.UiCustomAccentR = Math.Clamp(customCol.X, 0.05f, 1f);
                    cfg.UiCustomAccentG = Math.Clamp(customCol.Y, 0.05f, 1f);
                    cfg.UiCustomAccentB = Math.Clamp(customCol.Z, 0.05f, 1f);
                    StudioTheme.ApplyConfig(cfg);
                    localDirty = true;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Pick any custom accent color for Lumia Studio.");
            }

            if (_themeTab != 2 && openThemeBuilderNew != null)
            {
                ImGui.Spacing();
                if (StudioTheme.DrawOptionPill("##open_theme_builder", "Customize in Theme Builder",
                    new Vector2(themeAvailW, 23f), StudioTheme.HasPreviewPalette, StudioTheme.ActiveAccent,
                    "Open the floating Theme Builder window to create or share your own UI theme (/lumia themebuilder)."))
                {
                    openThemeBuilderNew();
                }
            }

            ImGui.Spacing();
            DrawCardInnerDivider(innerW);

            StudioTheme.DrawOrnamentSettingsPanel(cfg, ref localDirty, "settings");

            ImGui.Spacing();
            DrawCardInnerDivider(innerW);

            // Window & 3D Gizmo Controls (side-by-side sliders + clean checkboxes)
            float halfW = MathF.Floor((innerW - 8f) * 0.5f);
            float bgPct = Math.Clamp(cfg.WindowBgAlpha, 0.35f, 1.00f) * 100f;
            ImGui.SetNextItemWidth(halfW);
            if (StudioTheme.SliderFloatGlass("##win_op", ref bgPct, 35f, 100f, "Window Opacity: %.0f%%", hdrMint))
            {
                cfg.WindowBgAlpha = Math.Clamp(bgPct / 100f, 0.35f, 1.00f);
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lower opacity makes it easier to frame your character behind the Studio window.");

            ImGui.SameLine(0, 8f);
            float gzScale = Math.Clamp(cfg.GizmoScale, 0.50f, 1.75f);
            ImGui.SetNextItemWidth(innerW - halfW - 8f);
            if (StudioTheme.SliderFloatGlass("##gz_sc", ref gzScale, 0.50f, 1.75f, "3D Gizmo Scale: %.2fx", hdrMint))
            {
                cfg.GizmoScale = gzScale;
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Adjusts the screen size of 3D light move arrows (helpful for 1080p vs 1440p / 4K monitors).");

            ImGui.Spacing();

            bool keepGpose = cfg.KeepVisibleInGpose;
            if (ImGui.Checkbox("Keep Studio visible inside GPose##ui_keep_gp", ref keepGpose))
            {
                cfg.KeepVisibleInGpose = keepGpose;
                applyRuntimeUiSettings();
                localDirty = true;
            }

            bool hideGameUi = cfg.HideWithGameUi;
            if (ImGui.Checkbox("Hide Studio when Game UI is hidden (Scroll Lock)##ui_hide_sl", ref hideGameUi))
            {
                cfg.HideWithGameUi = hideGameUi;
                applyRuntimeUiSettings();
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Recommended ON: pressing Scroll Lock cleanly hides Lumia Studio for screenshots.");

            bool autoHideGz = cfg.AutoHideGizmosOutsideLighting;
            if (ImGui.Checkbox("Auto-hide 3D Gizmos outside Lighting & GI tab##ui_autohide_gz", ref autoHideGz))
            {
                cfg.AutoHideGizmosOutsideLighting = autoHideGz;
                localDirty = true;
            }

            bool snap45 = cfg.SnapRotation45;
            if (ImGui.Checkbox("Snap 3D Light Rotation to 45° increments##ui_snap45", ref snap45))
            {
                cfg.SnapRotation45 = snap45;
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Applies 45° rotation snapping globally to 3D ImGuizmo, Trackball, and numeric Rotation inputs in Lighting & GI.\n(Holding Ctrl always enables temporary 45° snap even when OFF.)");
        });

        ImGui.Spacing();

        // Card 3: Default Module Guards & Workflow
        DrawSettingsCard("Default Module Guards & Workflow", hdrMint, null, default, innerW =>
        {
            float col2X = ImGui.GetCursorPosX() + MathF.Floor(innerW * 0.5f);

            bool defSsgi = cfg.DefaultSsgiGposeOnly;
            if (ImGui.Checkbox("SSGI GPose-Only##def_ssgi", ref defSsgi)) { cfg.DefaultSsgiGposeOnly = defSsgi; localDirty = true; }
            ImGui.SameLine();
            ImGui.SetCursorPosX(col2X);
            bool defGodRays = cfg.DefaultGodRaysGposeOnly;
            if (ImGui.Checkbox("GodRays GPose-Only##def_rays", ref defGodRays)) { cfg.DefaultGodRaysGposeOnly = defGodRays; localDirty = true; }

            bool defDof = cfg.DefaultDofGposeOnly;
            if (ImGui.Checkbox("DoF GPose-Only##def_dof", ref defDof)) { cfg.DefaultDofGposeOnly = defDof; localDirty = true; }
            ImGui.SameLine();
            ImGui.SetCursorPosX(col2X);
            bool defCol = cfg.DefaultColorGposeOnly;
            if (ImGui.Checkbox("Color GPose-Only##def_col", ref defCol)) { cfg.DefaultColorGposeOnly = defCol; localDirty = true; }

            ImGui.Spacing();
            int spawnAnchor = Math.Clamp(cfg.DefaultSpawnAnchorMode, 0, SpawnAnchorOptions.Length - 1);
            ImGui.SetNextItemWidth(MathF.Min(260f, MathF.Max(140f, innerW - 180f)));
            if (ImGui.Combo("Default Light Spawn Anchor##def_spawn", ref spawnAnchor, SpawnAnchorOptions, SpawnAnchorOptions.Length))
            {
                cfg.DefaultSpawnAnchorMode = spawnAnchor;
                localDirty = true;
            }

            bool defSyncLens = cfg.DefaultAutoSyncLens;
            if (ImGui.Checkbox("Auto-Sync Sensor & Lens when changing Camera ISP##def_sync", ref defSyncLens))
            {
                cfg.DefaultAutoSyncLens = defSyncLens;
                localDirty = true;
            }

            bool autoEnable = cfg.AutoEnableShadersOnToggle;
            if (ImGui.Checkbox("Auto-enable ReShade shader when toggling a module ON##def_autoen", ref autoEnable))
            {
                cfg.AutoEnableShadersOnToggle = autoEnable;
                localDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("If a Lumia shader is currently OFF in ReShade, turning its toggle ON here will auto-enable it via Bridge.");

            ImGui.Spacing();
            if (DrawAccentButton("Apply Defaults to Current Session##def_apply", hdrMint))
            {
                applyModuleDefaultsNow();
                _toast = "Applied default guards & spawn anchor to current session.";
            }
        });

        ImGui.Spacing();

        // Card 4: Experimental Features (Opt-In Lab Preview)
        string expPill = cfg.EnableExperimentalFeatures ? "ON · 4 Features" : "OFF";
        Vector4 expPillCol = cfg.EnableExperimentalFeatures ? StudioTheme.StatusAmber : StudioTheme.UiTextMuted;
        DrawSettingsCard("Experimental Features (Opt-In Preview)", StudioTheme.AdaptText(StudioTheme.StatusAmber), expPill, expPillCol, _ =>
        {
            bool expOn = cfg.EnableExperimentalFeatures;
            if (ImGui.Checkbox("Enable Experimental Features##gen_exp", ref expOn))
            {
                cfg.EnableExperimentalFeatures = expOn;
                localDirty = true;
                _toast = expOn
                    ? "Experimental Features enabled — Long Exposure, Composer GPU Live-Bake, Skin Retouching & RAW EXR are now unlocked."
                    : "Experimental Features disabled — returned to standard Stable workspace.";
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Unlocks upcoming photography features still being refined. Zero GPU overhead when OFF or unused.");

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextWrapped("Unlocks 4 preview tools directly inside their native tabs (all default to 0% GPU cost when unused):");
            ImGui.Bullet(); ImGui.TextWrapped("GPose Long Exposure & Star Trails — Camera & Color -> Lens & DoF");
            ImGui.Bullet(); ImGui.TextWrapped("Composer GPU Live-Bake ('Bake' pill) — Preset Composer (1-frame exact ReShade -> Lumia Look)");
            ImGui.Bullet(); ImGui.TextWrapped("Portrait & Skin Retouching — Camera & Color -> Tone & Finish");
            ImGui.Bullet(); ImGui.TextWrapped("16-Bit RAW (.exr) HDR Export — Camera & Color -> Camera ISP & Engine v2.0 (/lumia exr)");
            ImGui.PopStyleColor();
        });

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextWrapped("Tip: Frame Overlay & Vertical Previewer settings live in Stage & Framing.");
        ImGui.PopStyleColor();

        dirty = localDirty;
    }

    private static void DrawCardInnerDivider(float innerW)
    {
        Vector2 p = ImGui.GetCursorScreenPos();
        float y = p.Y + 2f;
        uint col = ImGui.ColorConvertFloat4ToU32(new Vector4(StudioTheme.UiTextMuted.X, StudioTheme.UiTextMuted.Y, StudioTheme.UiTextMuted.Z, 0.24f));
        ImGui.GetWindowDrawList().AddLine(new Vector2(p.X, y), new Vector2(p.X + innerW, y), col, 1f);
        ImGui.Dummy(new Vector2(innerW, 6f));
    }
}
