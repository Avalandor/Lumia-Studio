using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

namespace LumiaStudio.UI;

/// <summary>
/// Floating Theme Builder window for Lumia Studio.
/// Provides real-time UI preview across all workspaces, 2-seed Auto-Derive,
/// 50-step Undo/Redo + Reset, WCAG 2.1 contrast readouts, persistent My Themes saving,
/// compact LUMIATHEME1 share codes, and (in dev builds) 1-click C# StudioPalette codegen.
/// </summary>
public sealed class ThemeBuilderView
{
    private const string ShareCodePrefix = "LUMIATHEME1:";
    private const int MaxUndoSteps = 50;

    private readonly struct ThemeSnapshot
    {
        public readonly bool IsLight;
        public readonly Vector3 SeedBase, SeedAccent;
        public readonly Vector3 WinBg, ChildBg, PopupBg, TitleBg, FrameBg, ButtonBg, CardTop, CardBot;
        public readonly Vector4 Text, TextDisabled, Border;
        public readonly Vector4 AccentHub, AccentLighting, AccentColor, AccentSettings, AccentStage, AccentComposer;

        public ThemeSnapshot(ThemeBuilderView v)
        {
            IsLight = v._isLight;
            SeedBase = v._seedBase; SeedAccent = v._seedAccent;
            WinBg = v._winBg; ChildBg = v._childBg; PopupBg = v._popupBg; TitleBg = v._titleBg;
            FrameBg = v._frameBg; ButtonBg = v._buttonBg; CardTop = v._cardTop; CardBot = v._cardBot;
            Text = v._text; TextDisabled = v._textDisabled; Border = v._border;
            AccentHub = v._accentHub; AccentLighting = v._accentLighting; AccentColor = v._accentColor;
            AccentSettings = v._accentSettings; AccentStage = v._accentStage; AccentComposer = v._accentComposer;
        }

        public bool SameColorsAs(in ThemeSnapshot o) =>
            IsLight == o.IsLight
            && WinBg == o.WinBg && ChildBg == o.ChildBg && PopupBg == o.PopupBg && TitleBg == o.TitleBg
            && FrameBg == o.FrameBg && ButtonBg == o.ButtonBg && CardTop == o.CardTop && CardBot == o.CardBot
            && Text == o.Text && TextDisabled == o.TextDisabled && Border == o.Border
            && AccentHub == o.AccentHub && AccentLighting == o.AccentLighting && AccentColor == o.AccentColor
            && AccentSettings == o.AccentSettings && AccentStage == o.AccentStage && AccentComposer == o.AccentComposer;
    }

    private bool _initialized;
    private bool _livePreview = true;
    private bool _previewMultiAccent = false;

    private string _editingOriginalName = string.Empty;
    private string _themeName = "My Studio Theme";
    private bool _isLight;

    // 2-Seed Auto-Derive controls
    private Vector3 _seedBase = new(0.06f, 0.09f, 0.14f);
    private Vector3 _seedAccent = new(0.23f, 0.90f, 0.72f);
    private int _genStyle = 0; // 0=Balanced, 1=Pastel, 2=Contrast, 3=Neon, 4=Warm

    private static readonly (string Label, string Tip)[] GenStyles =
    [
        ("Balanced", "Balanced saturation & surface depth (Lumia Studio signature look)."),
        ("Pastel",   "Softer, dreamy surfaces & gentler accents (Sakura / Elpis / Il Mheg vibe)."),
        ("Contrast", "Crisp high-contrast surfaces, bolder borders & maximum text clarity."),
        ("Neon",     "Deep pitch canvas with high-voltage neon accents (Solution Nine / Cyberpunk vibe)."),
        ("Warm",     "Warm editorial paper / obsidian-bronze undertone (Thanalan / Kugane / Leica vibe)."),
    ];

    // 17 Palette fields
    private Vector3 _winBg, _childBg, _popupBg, _titleBg, _frameBg, _buttonBg, _cardTop, _cardBot;
    private Vector4 _text, _textDisabled, _border;
    private Vector4 _accentHub, _accentLighting, _accentColor, _accentSettings, _accentStage, _accentComposer;

    // Undo / Redo / Reset history
    private readonly List<ThemeSnapshot> _undoStack = new(MaxUndoSteps + 2);
    private readonly List<ThemeSnapshot> _redoStack = new(MaxUndoSteps + 2);
    private ThemeSnapshot _baselineSnapshot;
    private bool _hasBaseline;
    private ThemeSnapshot _activeEditSnap;
    private bool _hasActiveEditSnap;
    private int _colorEditIdleFrames;

    private int _cloneSourceIdx = 0;
    private string _toast = string.Empty;
    private long _toastUntilMs = 0;

    public void OpenForNew()
    {
        _initialized = true;
        _editingOriginalName = string.Empty;
        LoadFromPalette(StudioTheme.ActivePalette, keepName: false, resetHistory: true);
        _livePreview = true;
    }

    public void OpenForEdit(CustomThemeDto dto)
    {
        _initialized = true;
        var pal = StudioTheme.FromCustomDto(dto);
        _editingOriginalName = pal.Name;
        LoadFromPalette(pal, keepName: true, resetHistory: true);
        _themeName = pal.Name;
        _livePreview = true;
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        LoadFromPalette(StudioTheme.ActivePalette, keepName: false, resetHistory: true);
    }

    private void LoadFromPalette(StudioTheme.StudioPalette p, bool keepName, bool resetHistory)
    {
        if (!keepName)
            _themeName = $"{p.Name} Custom";
        _isLight = p.IsLight;
        _winBg = p.WinBg;
        _childBg = p.ChildBg;
        _popupBg = p.PopupBg;
        _titleBg = p.TitleBg;
        _frameBg = p.FrameBg;
        _buttonBg = p.ButtonBg;
        _cardTop = p.CardTop;
        _cardBot = p.CardBot;
        _text = p.Text;
        _textDisabled = p.TextDisabled;
        _border = p.Border;
        _accentHub = p.AccentHub;
        _accentLighting = p.AccentLighting;
        _accentColor = p.AccentColor;
        _accentSettings = p.AccentSettings;
        _accentStage = p.AccentStage;
        _accentComposer = p.AccentComposer;

        _seedBase = p.WinBg;
        _seedAccent = new Vector3(p.AccentHub.X, p.AccentHub.Y, p.AccentHub.Z);

        if (resetHistory)
        {
            _undoStack.Clear();
            _redoStack.Clear();
            _baselineSnapshot = new ThemeSnapshot(this);
            _hasBaseline = true;
            _hasActiveEditSnap = false;
        }
    }

    private void ApplySnapshot(in ThemeSnapshot s)
    {
        _isLight = s.IsLight;
        _seedBase = s.SeedBase; _seedAccent = s.SeedAccent;
        _winBg = s.WinBg; _childBg = s.ChildBg; _popupBg = s.PopupBg; _titleBg = s.TitleBg;
        _frameBg = s.FrameBg; _buttonBg = s.ButtonBg; _cardTop = s.CardTop; _cardBot = s.CardBot;
        _text = s.Text; _textDisabled = s.TextDisabled; _border = s.Border;
        _accentHub = s.AccentHub; _accentLighting = s.AccentLighting; _accentColor = s.AccentColor;
        _accentSettings = s.AccentSettings; _accentStage = s.AccentStage; _accentComposer = s.AccentComposer;
    }

    private void PushUndoSnapshot(in ThemeSnapshot before)
    {
        if (_undoStack.Count > 0 && _undoStack[^1].SameColorsAs(before))
            return;
        _undoStack.Add(before);
        if (_undoStack.Count > MaxUndoSteps)
            _undoStack.RemoveAt(0);
        _redoStack.Clear();
    }

    private void CommitPendingColorEditIfIdle(bool anyColorEditedThisFrame)
    {
        if (anyColorEditedThisFrame)
        {
            _colorEditIdleFrames = 0;
            return;
        }

        if (_hasActiveEditSnap)
        {
            _colorEditIdleFrames++;
            // Commit once user stops dragging / closes color picker popup for ~0.25s
            if (_colorEditIdleFrames >= 15 && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var cur = new ThemeSnapshot(this);
                if (!cur.SameColorsAs(_activeEditSnap))
                    PushUndoSnapshot(_activeEditSnap);
                _hasActiveEditSnap = false;
                _colorEditIdleFrames = 0;
            }
        }
    }

    private void ExecuteUndo()
    {
        if (_undoStack.Count == 0) return;
        _hasActiveEditSnap = false;
        _redoStack.Add(new ThemeSnapshot(this));
        if (_redoStack.Count > MaxUndoSteps)
            _redoStack.RemoveAt(0);
        var prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        ApplySnapshot(prev);
        SetToast("Undid last color change.");
    }

    private void ExecuteRedo()
    {
        if (_redoStack.Count == 0) return;
        _hasActiveEditSnap = false;
        _undoStack.Add(new ThemeSnapshot(this));
        if (_undoStack.Count > MaxUndoSteps)
            _undoStack.RemoveAt(0);
        var next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        ApplySnapshot(next);
        SetToast("Redid color change.");
    }

    private void ExecuteReset()
    {
        if (!_hasBaseline) return;
        var cur = new ThemeSnapshot(this);
        if (cur.SameColorsAs(_baselineSnapshot))
        {
            SetToast("Already at starting colors.");
            return;
        }
        PushUndoSnapshot(cur);
        _hasActiveEditSnap = false;
        ApplySnapshot(_baselineSnapshot);
        SetToast("Reset colors to starting theme (Undo available).");
    }

    private StudioTheme.StudioPalette BuildDraftPalette() => new()
    {
        Name = string.IsNullOrWhiteSpace(_themeName) ? "My Theme" : _themeName.Trim(),
        IsLight = _isLight,
        WinBg = _winBg,
        ChildBg = _childBg,
        PopupBg = _popupBg,
        TitleBg = _titleBg,
        FrameBg = _frameBg,
        ButtonBg = _buttonBg,
        CardTop = _cardTop,
        CardBot = _cardBot,
        Text = _text,
        TextDisabled = _textDisabled,
        Border = _border,
        AccentHub = _accentHub,
        AccentLighting = _accentLighting,
        AccentColor = _accentColor,
        AccentSettings = _accentSettings,
        AccentStage = _accentStage,
        AccentComposer = _accentComposer,
    };

    public void ClearPreview()
    {
        StudioTheme.SetPreviewPalette(null);
    }

    public void Draw(ref bool isOpen, StudioConfig cfg, Action saveConfig)
    {
        if (!isOpen)
        {
            if (StudioTheme.HasPreviewPalette)
                StudioTheme.SetPreviewPalette(null);
            return;
        }

        EnsureInitialized();

        // Sync live preview before pushing StudioTheme so the Builder itself reflects changes live
        if (_livePreview)
            StudioTheme.SetPreviewPalette(BuildDraftPalette(), _previewMultiAccent);
        else if (StudioTheme.HasPreviewPalette)
            StudioTheme.SetPreviewPalette(null);

        using var theme = StudioTheme.Push(0, cfg.WindowBgAlpha);

        ImGui.SetNextWindowSizeConstraints(new Vector2(400f, 460f), new Vector2(640f, 1100f));
        ImGui.SetNextWindowSize(new Vector2(455f, 700f), ImGuiCond.FirstUseEver);

        bool stillOpen = isOpen;
        bool visible = ImGui.Begin("Theme Builder###LumiaThemeBuilder", ref stillOpen, ImGuiWindowFlags.NoCollapse);
        try
        {
            if (visible)
            {
                StudioTheme.DrawWindowGlassChrome(0);
                bool anyColorEdited = false;

                DrawHeaderControls();
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

#if LUMIA_DEV_EXT
                float footerH = 104f;
#else
                float footerH = 74f;
#endif
                float scrollH = MathF.Max(180f, ImGui.GetContentRegionAvail().Y - footerH);
                if (StudioTheme.BeginScrollChild("##tb_body", new Vector2(0f, scrollH)))
                {
                    DrawIdentityAndSeedSection();
                    ImGui.Spacing();
                    DrawContrastReadout();
                    ImGui.Spacing();
                    DrawColorGroups(ref anyColorEdited);
                    if (StudioTheme.GlassCollapsingHeader("Window Ornament & Texture", StudioTheme.ActiveAccent, ImGuiTreeNodeFlags.DefaultOpen))
                    {
                        ImGui.Indent(4f);
                        bool ornamentDirty = false;
                        StudioTheme.DrawOrnamentSettingsPanel(cfg, ref ornamentDirty, "tb");
                        if (ornamentDirty)
                            saveConfig();
                        ImGui.Unindent(4f);
                        ImGui.Spacing();
                    }
                }
                ImGui.EndChild();

                CommitPendingColorEditIfIdle(anyColorEdited);

                ImGui.Separator();
                ImGui.Spacing();
                DrawExportFooter(cfg, saveConfig);
            }
        }
        finally
        {
            ImGui.End();
        }

        if (!stillOpen)
        {
            isOpen = false;
            StudioTheme.SetPreviewPalette(null);
        }
    }

    private void DrawHeaderControls()
    {
        float availW = MathF.Max(220f, ImGui.GetContentRegionAvail().X);

        // Row 1: Live Preview + Accent Preview Mode
        string liveLbl = _livePreview ? "Live Preview: ON" : "Live Preview: OFF";
        float liveW = MathF.Max(124f, ImGui.CalcTextSize(liveLbl).X + 18f);
        if (StudioTheme.DrawOptionPill("##tb_live", liveLbl, new Vector2(liveW, 23f), _livePreview,
            _livePreview ? StudioTheme.StatusGreen : StudioTheme.ActiveAccent,
            "Instantly applies your draft palette across all open Lumia Studio windows."))
        {
            _livePreview = !_livePreview;
            if (!_livePreview)
                StudioTheme.SetPreviewPalette(null);
        }

        ImGui.SameLine(0, 6f);
        string accModeLbl = _previewMultiAccent ? "Accents: Multi" : "Accents: Unified";
        float accW = MathF.Max(108f, ImGui.CalcTextSize(accModeLbl).X + 16f);
        if (StudioTheme.DrawOptionPill("##tb_acc_mode", accModeLbl, new Vector2(accW, 23f), _previewMultiAccent,
            StudioTheme.ActiveAccent,
            "Toggle between Unified Theme Accent and Multi-Accent preview."))
        {
            _previewMultiAccent = !_previewMultiAccent;
        }

        ImGui.Spacing();

        // Row 2: Undo / Redo / Reset Toolbar
        const float gap = 5f;
        float thirdW = MathF.Floor((availW - gap * 2f) / 3f);

        bool canUndo = _undoStack.Count > 0;
        bool canRedo = _redoStack.Count > 0;
        bool canReset = _hasBaseline && !new ThemeSnapshot(this).SameColorsAs(_baselineSnapshot);

        ImGui.BeginDisabled(!canUndo);
        string undoLbl = canUndo ? $"Undo ({_undoStack.Count})" : "Undo";
        if (ImGui.Button($"{undoLbl}##tb_undo", new Vector2(thirdW, 23f)))
            ExecuteUndo();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Revert the last color change (up to 50 steps).");

        ImGui.SameLine(0, gap);
        ImGui.BeginDisabled(!canRedo);
        string redoLbl = canRedo ? $"Redo ({_redoStack.Count})" : "Redo";
        if (ImGui.Button($"{redoLbl}##tb_redo", new Vector2(thirdW, 23f)))
            ExecuteRedo();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Re-apply the last undone color change.");

        ImGui.SameLine(0, gap);
        ImGui.BeginDisabled(!canReset);
        if (ImGui.Button("Reset Colors##tb_reset", new Vector2(availW - thirdW * 2f - gap * 2f, 23f)))
            ExecuteReset();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Restore all colors back to the starting theme (can still be undone).");

        ImGui.Spacing();

        // Row 3: Clone from any built-in theme
        var palettes = StudioTheme.Palettes;
        _cloneSourceIdx = Math.Clamp(_cloneSourceIdx, 0, palettes.Length - 1);
        const float cloneBtnW = 68f;
        float comboW = MathF.Max(120f, availW - cloneBtnW - 6f);
        ImGui.SetNextItemWidth(comboW);
        string previewLbl = $"Start from: {palettes[_cloneSourceIdx].Name} ({(palettes[_cloneSourceIdx].IsLight ? "Light" : "Dark")})";
        if (ImGui.BeginCombo("##tb_clone_src", previewLbl))
        {
            for (int i = 0; i < palettes.Length; i++)
            {
                bool sel = i == _cloneSourceIdx;
                string itemLbl = $"{palettes[i].Name} ({(palettes[i].IsLight ? "Light" : "Dark")})";
                if (ImGui.Selectable(itemLbl, sel))
                    _cloneSourceIdx = i;
                if (sel) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine(0, 6f);
        if (ImGui.Button("Clone##tb_clone_btn", new Vector2(cloneBtnW, 0f)))
        {
            PushUndoSnapshot(new ThemeSnapshot(this));
            _editingOriginalName = string.Empty;
            LoadFromPalette(palettes[_cloneSourceIdx], keepName: false, resetHistory: false);
            _baselineSnapshot = new ThemeSnapshot(this);
            _hasBaseline = true;
            SetToast($"Cloned '{palettes[_cloneSourceIdx].Name}'.");
        }
    }

    private void DrawIdentityAndSeedSection()
    {
        float availW = MathF.Max(200f, ImGui.GetContentRegionAvail().X);
        const float modeW = 114f;

        ImGui.TextColored(StudioTheme.ActiveAccent, "Theme Name & Style");
        ImGui.SetNextItemWidth(MathF.Max(120f, availW - modeW - 8f));
        ImGui.InputTextWithHint("##tb_name", "Theme Name (2-3 words)", ref _themeName, 36);

        ImGui.SameLine(0, 8f);
        float halfMode = MathF.Floor((modeW - 4f) * 0.5f);
        if (StudioTheme.DrawOptionPill("##tb_dark", "Dark", new Vector2(halfMode, 22f), !_isLight, StudioTheme.ActiveAccent, "Dark theme style (light text on dark surfaces)."))
        {
            if (_isLight)
            {
                PushUndoSnapshot(new ThemeSnapshot(this));
                _isLight = false;
            }
        }
        ImGui.SameLine(0, 4f);
        if (StudioTheme.DrawOptionPill("##tb_light", "Light", new Vector2(halfMode, 22f), _isLight, StudioTheme.StatusAmber, "Light theme style (dark text on bright surfaces)."))
        {
            if (!_isLight)
            {
                PushUndoSnapshot(new ThemeSnapshot(this));
                _isLight = true;
            }
        }

        ImGui.Spacing();

        // 2-Seed Auto-Derive Generator
        if (StudioTheme.GlassCollapsingHeader("Quick Generator (2 Colors)", StudioTheme.ActiveAccent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(4f);
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextWrapped("Pick a Background Mood + Main Accent color, then click Generate to automatically build a balanced Dark or Light theme.");
            ImGui.PopStyleColor();
            ImGui.Spacing();

            const ImGuiColorEditFlags seedFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.PickerHueWheel;
            ImGui.ColorEdit3("Background Mood##tb_seed_base", ref _seedBase, seedFlags);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Sets the tint/hue of all window backgrounds and panels.");

            ImGui.SameLine(0, 18f);
            ImGui.ColorEdit3("Main Accent##tb_seed_acc", ref _seedAccent, seedFlags);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Sets the primary highlight color for active tabs, sliders, and buttons.");

            ImGui.Spacing();
            // Style selector pills (Balanced | Pastel | Contrast | Neon | Warm)
            float styleAvailW = MathF.Max(200f, ImGui.GetContentRegionAvail().X);
            const float stGap = 4f;
            float stW = MathF.Floor((styleAvailW - stGap * (GenStyles.Length - 1)) / GenStyles.Length);
            for (int si = 0; si < GenStyles.Length; si++)
            {
                if (si > 0) ImGui.SameLine(0, stGap);
                float w = (si == GenStyles.Length - 1) ? (styleAvailW - stW * (GenStyles.Length - 1) - stGap * (GenStyles.Length - 1)) : stW;
                if (StudioTheme.DrawOptionPill($"##tb_gstyle_{si}", GenStyles[si].Label, new Vector2(w, 21f),
                    _genStyle == si, StudioTheme.ActiveAccent, GenStyles[si].Tip))
                {
                    _genStyle = si;
                }
            }

            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Button, StudioTheme.ActiveAccent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(StudioTheme.ActiveAccent, Vector4.One, 0.14f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(StudioTheme.ActiveAccent, new Vector4(0f, 0f, 0f, 1f), 0.14f));
            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.IsLightTheme ? Vector4.One : new Vector4(0.05f, 0.07f, 0.10f, 1f));
            if (ImGui.Button($"Generate {GenStyles[_genStyle].Label} {(_isLight ? "Light" : "Dark")} Theme##tb_derive", new Vector2(-1f, 26f)))
            {
                PushUndoSnapshot(new ThemeSnapshot(this));
                AutoDeriveFromSeeds();
                SetToast($"Generated {GenStyles[_genStyle].Label} {(_isLight ? "Light" : "Dark")} theme (Undo available)!");
            }
            ImGui.PopStyleColor(4);
            ImGui.Unindent(4f);
        }
    }

    private void DrawContrastReadout()
    {
        float crText = ComputeContrastRatio(new Vector3(_text.X, _text.Y, _text.Z), _winBg);
        float crSub  = ComputeContrastRatio(new Vector3(_textDisabled.X, _textDisabled.Y, _textDisabled.Z), _childBg);
        float crAcc  = ComputeContrastRatio(new Vector3(_accentHub.X, _accentHub.Y, _accentHub.Z), _childBg);

        ImGui.TextColored(StudioTheme.ActiveAccent, "Readability Check (Contrast)");
        DrawContrastBadge("Text", crText, 7.0f, 4.5f);
        ImGui.SameLine(0, 10f);
        DrawContrastBadge("Muted", crSub, 4.5f, 3.0f);
        ImGui.SameLine(0, 10f);
        DrawContrastBadge("Accent", crAcc, 4.5f, 3.0f);
    }

    private static void DrawContrastBadge(string label, float ratio, float passGood, float passMin)
    {
        string grade = ratio >= 7.0f ? "AAA" : (ratio >= 4.5f ? "AA" : (ratio >= 3.0f ? "OK" : "LOW"));
        Vector4 col = ratio >= passGood ? StudioTheme.StatusGreen
            : (ratio >= passMin ? StudioTheme.StatusAmber : StudioTheme.StatusRed);
        ImGui.TextColored(col, $"{label}: {ratio:0.0}:1 ({grade})");
    }

    private void DrawColorGroups(ref bool anyEdited)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
        ImGui.TextWrapped("Click any color square to open the Color Wheel. Hover a label to see which part of the UI it changes.");
        ImGui.PopStyleColor();
        ImGui.Spacing();

        if (StudioTheme.GlassCollapsingHeader("Backgrounds & Panels (8)", StudioTheme.ActiveAccent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(4f);
            DrawColor3Pair(
                "Window Background", "Main background behind the entire Lumia Studio window.", ref _winBg,
                "Inner Panels", "Scrollable boxes and grouped sections inside each tab.", ref _childBg, ref anyEdited);
            DrawColor3Pair(
                "Popups & Menus", "Dropdown lists, context menus, and tooltips.", ref _popupBg,
                "Title Bar", "Top header bar of each window (where the title & close button sit).", ref _titleBg, ref anyEdited);
            DrawColor3Pair(
                "Inputs & Sliders", "Background of text boxes, search bars, sliders, and switch tracks.", ref _frameBg,
                "Buttons", "Default background of clickable action buttons.", ref _buttonBg, ref anyEdited);
            DrawColor3Pair(
                "Card Gradient Top", "Upper half of glass module cards and tab pills.", ref _cardTop,
                "Card Gradient Bottom", "Lower half of glass module cards and tab pills.", ref _cardBot, ref anyEdited);
            ImGui.Unindent(4f);
            ImGui.Spacing();
        }

        if (StudioTheme.GlassCollapsingHeader("Text & Borders (3)", StudioTheme.ActiveAccent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(4f);
            DrawColor4Row("Main Text", "Primary readable text, labels, and active icons.", ref _text, ref anyEdited);
            DrawColor4Row("Muted / Hint Text", "Secondary descriptions, hints, and inactive icons.", ref _textDisabled, ref anyEdited);
            DrawColor4Row("Borders & Dividers", "Subtle outlines around cards, inputs, and separator lines.", ref _border, ref anyEdited);
            ImGui.Unindent(4f);
            ImGui.Spacing();
        }

        if (StudioTheme.GlassCollapsingHeader("Highlight & Tab Accents (6)", StudioTheme.ActiveAccent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(4f);
            DrawColor4Pair(
                "Primary (Hub)", "Main theme accent used for Studio Hub and unified highlights.", ref _accentHub,
                "Lighting Tab", "Accent color for the Lighting & GI workspace.", ref _accentLighting, ref anyEdited);
            DrawColor4Pair(
                "Color Tab", "Accent color for the Camera & Color workspace.", ref _accentColor,
                "Stage Tab", "Accent color for the Stage & Framing workspace.", ref _accentStage, ref anyEdited);
            DrawColor4Pair(
                "Composer Tab", "Accent color for the Preset Composer workspace.", ref _accentComposer,
                "Settings Tab", "Accent color for the Settings workspace.", ref _accentSettings, ref anyEdited);
            ImGui.Unindent(4f);
            ImGui.Spacing();
        }
    }

    private void BeginTrackColorEdit()
    {
        if (!_hasActiveEditSnap)
        {
            _activeEditSnap = new ThemeSnapshot(this);
            _hasActiveEditSnap = true;
            _colorEditIdleFrames = 0;
        }
    }

    private void DrawColor3Pair(
        string lblA, string tipA, ref Vector3 colA,
        string lblB, string tipB, ref Vector3 colB,
        ref bool anyEdited)
    {
        float halfW = MathF.Floor((MathF.Max(220f, ImGui.GetContentRegionAvail().X) - 8f) * 0.5f);
        float startX = ImGui.GetCursorPosX();
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.PickerHueWheel;

        if (ImGui.ColorEdit3($"{lblA}##tb_{lblA}", ref colA, flags))
        {
            BeginTrackColorEdit();
            anyEdited = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{lblA}\n{tipA}");

        ImGui.SameLine();
        ImGui.SetCursorPosX(startX + halfW + 8f);
        if (ImGui.ColorEdit3($"{lblB}##tb_{lblB}", ref colB, flags))
        {
            BeginTrackColorEdit();
            anyEdited = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{lblB}\n{tipB}");
    }

    private void DrawColor4Pair(
        string lblA, string tipA, ref Vector4 colA,
        string lblB, string tipB, ref Vector4 colB,
        ref bool anyEdited)
    {
        float halfW = MathF.Floor((MathF.Max(220f, ImGui.GetContentRegionAvail().X) - 8f) * 0.5f);
        float startX = ImGui.GetCursorPosX();
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.PickerHueWheel;

        if (ImGui.ColorEdit4($"{lblA}##tb_a_{lblA}", ref colA, flags))
        {
            BeginTrackColorEdit();
            anyEdited = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{lblA}\n{tipA}");

        ImGui.SameLine();
        ImGui.SetCursorPosX(startX + halfW + 8f);
        if (ImGui.ColorEdit4($"{lblB}##tb_a_{lblB}", ref colB, flags))
        {
            BeginTrackColorEdit();
            anyEdited = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{lblB}\n{tipB}");
    }

    private void DrawColor4Row(string lbl, string tip, ref Vector4 col, ref bool anyEdited)
    {
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.PickerHueWheel;
        if (ImGui.ColorEdit4($"{lbl}##tb_4_{lbl}", ref col, flags))
        {
            BeginTrackColorEdit();
            anyEdited = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{lbl}\n{tip}");
        ImGui.SameLine(0, 8f);
        ImGui.TextDisabled($"({tip})");
    }

    private void DrawExportFooter(StudioConfig cfg, Action saveConfig)
    {
        float availW = MathF.Max(200f, ImGui.GetContentRegionAvail().X);
        const float gap = 6f;
        float saveW  = MathF.Floor(availW * 0.46f);
        float smallW = MathF.Floor((availW - saveW - gap * 2f) * 0.5f);

        ImGui.PushStyleColor(ImGuiCol.Button, StudioTheme.ActiveAccent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(StudioTheme.ActiveAccent, Vector4.One, 0.14f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(StudioTheme.ActiveAccent, new Vector4(0f, 0f, 0f, 1f), 0.14f));
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.IsLightTheme ? Vector4.One : new Vector4(0.05f, 0.07f, 0.10f, 1f));
        if (ImGui.Button("Save to My Themes##tb_save_my", new Vector2(saveW, 28f)))
        {
            SaveDraftToConfig(cfg, saveConfig);
        }
        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Saves this theme permanently into Settings -> My Themes and applies it immediately.");

        ImGui.SameLine(0, gap);
        if (ImGui.Button("Share Code##tb_share", new Vector2(smallW, 28f)))
        {
            var dto = StudioTheme.ToCustomDto(BuildDraftPalette());
            ImGui.SetClipboardText(EncodeShareCode(dto));
            SetToast("Copied LUMIATHEME1 share code to clipboard!");
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copy a compact share code to paste into Discord for friends.");

        ImGui.SameLine(0, gap);
        if (ImGui.Button("Import##tb_import", new Vector2(availW - saveW - smallW - gap * 2f, 28f)))
        {
            string clip = ImGui.GetClipboardText() ?? string.Empty;
            if (TryDecodeShareCode(clip, out var dto) && dto != null)
            {
                PushUndoSnapshot(new ThemeSnapshot(this));
                _editingOriginalName = string.Empty;
                LoadFromPalette(StudioTheme.FromCustomDto(dto), keepName: true, resetHistory: false);
                _themeName = dto.Name;
                SetToast($"Loaded '{dto.Name}' into editor — click Save to keep it.");
            }
            else
            {
                SetToast("Clipboard does not contain a valid LUMIATHEME1 code or JSON.");
            }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Load a LUMIATHEME1 share code or JSON theme from your clipboard.");

#if LUMIA_DEV_EXT
        ImGui.Spacing();
        if (ImGui.Button("Copy C# StudioPalette [DEV]##tb_copy_cs", new Vector2(-1f, 22f)))
        {
            ImGui.SetClipboardText(GenerateCSharpSnippet());
            SetToast("Copied C# StudioPalette snippet to clipboard!");
        }
#endif

        ImGui.Spacing();
        if (Environment.TickCount64 < _toastUntilMs && !string.IsNullOrEmpty(_toast))
            ImGui.TextColored(StudioTheme.StatusGreen, _toast);
        else
            ImGui.TextDisabled("Tip: Re-open anytime with /lumia themebuilder or Settings -> My Themes.");
    }

    private void SaveDraftToConfig(StudioConfig cfg, Action saveConfig)
    {
        cfg.CustomThemes ??= [];
        var dto = StudioTheme.ToCustomDto(BuildDraftPalette());
        string targetName = dto.Name;

        int existingIdx = -1;
        if (!string.IsNullOrWhiteSpace(_editingOriginalName))
        {
            existingIdx = cfg.CustomThemes.FindIndex(t =>
                string.Equals(t.Name, _editingOriginalName, StringComparison.OrdinalIgnoreCase));
        }
        if (existingIdx < 0)
        {
            existingIdx = cfg.CustomThemes.FindIndex(t =>
                string.Equals(t.Name, targetName, StringComparison.OrdinalIgnoreCase));
        }

        if (existingIdx >= 0)
            cfg.CustomThemes[existingIdx] = dto;
        else
            cfg.CustomThemes.Add(dto);

        _editingOriginalName = targetName;
        _baselineSnapshot = new ThemeSnapshot(this);
        _hasBaseline = true;
        cfg.ActiveCustomThemeName = targetName;
        StudioTheme.ApplyConfig(cfg);
        saveConfig();
        SetToast($"Saved & applied '{targetName}' to My Themes!");
    }

    public static string EncodeShareCode(CustomThemeDto dto)
    {
        string json = JsonConvert.SerializeObject(dto, Formatting.None);
        byte[] raw = Encoding.UTF8.GetBytes(json);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ShareCodePrefix + Convert.ToBase64String(ms.ToArray());
    }

    private const int MaxShareCodeLength = 16 * 1024;
    private const int MaxDecompressedBytes = 32 * 1024;

    public static bool TryDecodeShareCode(string input, out CustomThemeDto? dto)
    {
        dto = null;
        if (string.IsNullOrWhiteSpace(input)) return false;
        string trimmed = input.Trim();
        if (trimmed.Length > MaxShareCodeLength) return false;
        try
        {
            string json;
            if (trimmed.StartsWith(ShareCodePrefix, StringComparison.OrdinalIgnoreCase))
            {
                string b64 = trimmed[ShareCodePrefix.Length..].Trim();
                byte[] compressed = Convert.FromBase64String(b64);
                using var msIn = new MemoryStream(compressed);
                using var gz = new GZipStream(msIn, CompressionMode.Decompress);
                using var msOut = new MemoryStream();
                byte[] buf = new byte[4096];
                int read, total = 0;
                while ((read = gz.Read(buf, 0, buf.Length)) > 0)
                {
                    total += read;
                    if (total > MaxDecompressedBytes) return false;
                    msOut.Write(buf, 0, read);
                }
                json = Encoding.UTF8.GetString(msOut.GetBuffer(), 0, (int)msOut.Length);
            }
            else if (trimmed.StartsWith('{'))
            {
                json = trimmed;
            }
            else
            {
                return false;
            }

            var parsed = JsonConvert.DeserializeObject<CustomThemeDto>(json);
            if (parsed == null || parsed.WinBg == null || parsed.WinBg.Length < 3)
                return false;
            parsed.Name = string.IsNullOrWhiteSpace(parsed.Name) ? "Imported Theme" : parsed.Name.Trim();
            dto = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void AutoDeriveFromSeeds()
    {
        RgbToHsv(_seedBase, out float bH, out float bS, out _);
        RgbToHsv(_seedAccent, out float aH, out float aS, out float aV);

        // Warm Editorial gently pulls base hue toward warm parchment/obsidian-bronze (hue ~0.095)
        if (_genStyle == 4)
        {
            const float warmHue = 0.095f;
            float diff = warmHue - bH;
            if (diff > 0.5f) diff -= 1f;
            if (diff < -0.5f) diff += 1f;
            bH = WrapHue(bH + diff * 0.55f);
            bS = MathF.Max(bS, 0.28f);
        }

        if (_isLight)
        {
            float surfSat, winV, childV, frameV, inkV, mutV, accSat, accVal, brdA;
            switch (_genStyle)
            {
                case 1: // Pastel
                    surfSat = Math.Clamp(bS * 0.28f, 0.04f, 0.12f);
                    winV = 0.968f; childV = 0.992f; frameV = 0.928f;
                    inkV = 0.220f; mutV = 0.480f;
                    accSat = Math.Clamp(aS * 0.78f, 0.36f, 0.68f);
                    accVal = Math.Clamp(aV, 0.52f, 0.68f);
                    brdA = 0.22f;
                    break;
                case 2: // High Contrast
                    surfSat = Math.Clamp(bS * 0.10f, 0.01f, 0.04f);
                    winV = 0.975f; childV = 1.000f; frameV = 0.915f;
                    inkV = 0.085f; mutV = 0.330f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.76f), 0.70f, 0.96f);
                    accVal = Math.Clamp(MathF.Min(aV, 0.56f), 0.38f, 0.60f);
                    brdA = 0.38f;
                    break;
                case 3: // Vibrant Neon (crisp bright canvas + punchy saturated accents)
                    surfSat = Math.Clamp(bS * 0.16f, 0.02f, 0.07f);
                    winV = 0.955f; childV = 0.990f; frameV = 0.900f;
                    inkV = 0.115f; mutV = 0.380f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.86f), 0.80f, 1.00f);
                    accVal = Math.Clamp(MathF.Min(aV, 0.66f), 0.50f, 0.70f);
                    brdA = 0.36f;
                    break;
                case 4: // Warm Editorial
                    surfSat = Math.Clamp(bS * 0.30f, 0.06f, 0.13f);
                    winV = 0.962f; childV = 0.988f; frameV = 0.908f;
                    inkV = 0.165f; mutV = 0.425f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.56f), 0.48f, 0.85f);
                    accVal = Math.Clamp(MathF.Min(aV, 0.64f), 0.44f, 0.68f);
                    brdA = 0.27f;
                    break;
                default: // 0: Balanced
                    surfSat = Math.Clamp(bS * 0.22f, 0.02f, 0.10f);
                    winV = 0.960f; childV = 0.988f; frameV = 0.910f;
                    inkV = 0.175f; mutV = 0.440f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.58f), 0.45f, 0.92f);
                    accVal = Math.Clamp(MathF.Min(aV, 0.68f), 0.44f, 0.72f);
                    brdA = 0.25f;
                    break;
            }

            _winBg    = HsvToRgb(bH, surfSat, winV);
            _childBg  = HsvToRgb(bH, surfSat * 0.65f, childV);
            _popupBg  = HsvToRgb(bH, surfSat * 0.45f, MathF.Min(1f, childV + 0.008f));
            _titleBg  = HsvToRgb(bH, MathF.Min(0.16f, surfSat * 1.35f), frameV + 0.006f);
            _frameBg  = HsvToRgb(bH, MathF.Min(0.16f, surfSat * 1.40f), frameV);
            _buttonBg = HsvToRgb(bH, MathF.Min(0.15f, surfSat * 1.25f), frameV + 0.024f);
            _cardTop  = HsvToRgb(bH, surfSat * 0.35f, MathF.Min(1f, childV + 0.010f));
            _cardBot  = HsvToRgb(bH, MathF.Min(0.14f, surfSat * 1.10f), winV - 0.008f);

            Vector3 ink = HsvToRgb(bH, Math.Clamp(bS * 0.45f, 0.10f, 0.38f), inkV);
            Vector3 mut = HsvToRgb(bH, Math.Clamp(bS * 0.35f, 0.08f, 0.28f), mutV);
            _text = new Vector4(ink, 1.00f);
            _textDisabled = new Vector4(mut, 0.96f);

            Vector3 hub = HsvToRgb(aH, accSat, accVal);
            _border         = new Vector4(hub, brdA);
            _accentHub      = new Vector4(hub, 1f);
            _accentSettings = new Vector4(hub, 1f);
            _accentLighting = new Vector4(HsvToRgb(WrapHue(aH + 0.11f), Math.Clamp(accSat * 0.95f, 0.45f, 0.94f), Math.Clamp(accVal, 0.46f, 0.72f)), 1f);
            _accentColor    = new Vector4(HsvToRgb(WrapHue(aH + 0.36f), accSat, accVal), 1f);
            _accentStage    = new Vector4(HsvToRgb(WrapHue(aH + 0.64f), accSat, accVal), 1f);
            _accentComposer = new Vector4(HsvToRgb(WrapHue(aH + 0.22f), accSat, accVal), 1f);
        }
        else
        {
            float surfSat, winV, childV, frameV, txtV, mutV, accSat, accVal, brdA;
            switch (_genStyle)
            {
                case 1: // Pastel (softer twilight dark + velvety pastel accents)
                    surfSat = Math.Clamp(bS * 0.58f, 0.12f, 0.38f);
                    winV = 0.118f; childV = 0.165f; frameV = 0.222f;
                    txtV = 0.955f; mutV = 0.680f;
                    accSat = Math.Clamp(aS * 0.62f, 0.28f, 0.56f);
                    accVal = Math.Clamp(MathF.Max(aV, 0.90f), 0.86f, 0.98f);
                    brdA = 0.22f;
                    break;
                case 2: // High Contrast (obsidian + crisp high-legibility accents)
                    surfSat = Math.Clamp(bS * 0.38f, 0.04f, 0.24f);
                    winV = 0.055f; childV = 0.095f; frameV = 0.155f;
                    txtV = 0.995f; mutV = 0.720f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.64f), 0.56f, 0.92f);
                    accVal = Math.Clamp(MathF.Max(aV, 0.94f), 0.92f, 1.00f);
                    brdA = 0.38f;
                    break;
                case 3: // Vibrant Neon (pitch cyber carbon + electric neon)
                    surfSat = Math.Clamp(bS * 0.78f, 0.18f, 0.58f);
                    winV = 0.058f; childV = 0.105f; frameV = 0.168f;
                    txtV = 0.980f; mutV = 0.660f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.84f), 0.78f, 1.00f);
                    accVal = 1.000f;
                    brdA = 0.36f;
                    break;
                case 4: // Warm Editorial (rich obsidian-espresso + golden-warm accents)
                    surfSat = Math.Clamp(bS * 0.68f, 0.22f, 0.52f);
                    winV = 0.082f; childV = 0.126f; frameV = 0.180f;
                    txtV = 0.985f; mutV = 0.675f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.54f), 0.44f, 0.86f);
                    accVal = Math.Clamp(MathF.Max(aV, 0.88f), 0.84f, 0.98f);
                    brdA = 0.28f;
                    break;
                default: // 0: Balanced
                    surfSat = Math.Clamp(bS * 0.72f, 0.10f, 0.52f);
                    winV = 0.088f; childV = 0.132f; frameV = 0.184f;
                    txtV = 0.965f; mutV = 0.650f;
                    accSat = Math.Clamp(MathF.Max(aS, 0.50f), 0.42f, 0.92f);
                    accVal = Math.Clamp(MathF.Max(aV, 0.86f), 0.82f, 1.00f);
                    brdA = 0.26f;
                    break;
            }

            _winBg    = HsvToRgb(bH, surfSat, winV);
            _childBg  = HsvToRgb(bH, surfSat * 0.95f, childV);
            _popupBg  = HsvToRgb(bH, surfSat * 0.98f, (winV + childV) * 0.5f);
            _titleBg  = HsvToRgb(bH, surfSat, MathF.Max(0.025f, winV - 0.022f));
            _frameBg  = HsvToRgb(bH, surfSat * 0.90f, frameV);
            _buttonBg = HsvToRgb(bH, surfSat * 0.88f, frameV + 0.030f);
            _cardTop  = HsvToRgb(bH, surfSat * 0.90f, frameV - 0.012f);
            _cardBot  = HsvToRgb(bH, surfSat * 0.96f, (winV + childV) * 0.5f);

            Vector3 txt = HsvToRgb(bH, MathF.Min(0.10f, surfSat * 0.18f), txtV);
            Vector3 mut = HsvToRgb(bH, MathF.Min(0.24f, surfSat * 0.45f), mutV);
            _text = new Vector4(txt, 1.00f);
            _textDisabled = new Vector4(mut, 0.94f);

            Vector3 hub = HsvToRgb(aH, accSat, accVal);
            _border         = new Vector4(hub, brdA);
            _accentHub      = new Vector4(hub, 1f);
            _accentSettings = new Vector4(hub, 1f);
            _accentLighting = new Vector4(HsvToRgb(WrapHue(aH + 0.11f), Math.Clamp(accSat * 0.90f, 0.36f, 0.94f), Math.Clamp(accVal, 0.86f, 1.00f)), 1f);
            _accentColor    = new Vector4(HsvToRgb(WrapHue(aH + 0.36f), accSat, accVal), 1f);
            _accentStage    = new Vector4(HsvToRgb(WrapHue(aH + 0.64f), accSat, accVal), 1f);
            _accentComposer = new Vector4(HsvToRgb(WrapHue(aH + 0.22f), accSat, accVal), 1f);
        }
    }

#if LUMIA_DEV_EXT
    private string GenerateCSharpSnippet()
    {
        var ci = CultureInfo.InvariantCulture;
        static string F3(Vector3 v, CultureInfo c) => $"new({v.X.ToString("0.000", c)}f, {v.Y.ToString("0.000", c)}f, {v.Z.ToString("0.000", c)}f)";
        static string F4(Vector4 v, CultureInfo c) => $"new({v.X.ToString("0.000", c)}f, {v.Y.ToString("0.000", c)}f, {v.Z.ToString("0.000", c)}f, {v.W.ToString("0.00", c)}f)";
        static string F4A(Vector4 v, CultureInfo c) => $"new({v.X.ToString("0.000", c)}f, {v.Y.ToString("0.000", c)}f, {v.Z.ToString("0.000", c)}f, 1f)";

        int nextId = StudioTheme.Palettes.Length;
        string cleanName = string.IsNullOrWhiteSpace(_themeName) ? "Custom Theme" : _themeName.Trim().Replace("\"", "'");
        var sb = new StringBuilder(640);
        sb.AppendLine($"        // {nextId}: {cleanName} ({(_isLight ? "Light" : "Dark")} — Custom Palette)");
        sb.AppendLine("        new StudioPalette");
        sb.AppendLine("        {");
        sb.AppendLine($"            Name = \"{cleanName}\", IsLight = {(_isLight ? "true" : "false")},");
        sb.AppendLine($"            WinBg = {F3(_winBg, ci)}, ChildBg = {F3(_childBg, ci)}, PopupBg = {F3(_popupBg, ci)},");
        sb.AppendLine($"            TitleBg = {F3(_titleBg, ci)}, FrameBg = {F3(_frameBg, ci)}, ButtonBg = {F3(_buttonBg, ci)},");
        sb.AppendLine($"            CardTop = {F3(_cardTop, ci)}, CardBot = {F3(_cardBot, ci)},");
        sb.AppendLine($"            Text = {F4(_text, ci)}, TextDisabled = {F4(_textDisabled, ci)},");
        sb.AppendLine($"            Border = {F4(_border, ci)},");
        sb.AppendLine($"            AccentHub = {F4A(_accentHub, ci)}, AccentLighting = {F4A(_accentLighting, ci)},");
        sb.AppendLine($"            AccentColor = {F4A(_accentColor, ci)}, AccentSettings = {F4A(_accentSettings, ci)},");
        sb.AppendLine($"            AccentStage = {F4A(_accentStage, ci)}, AccentComposer = {F4A(_accentComposer, ci)},");
        sb.AppendLine("        },");
        return sb.ToString();
    }
#endif

    private void SetToast(string msg)
    {
        _toast = msg;
        _toastUntilMs = Environment.TickCount64 + 3500;
    }

    private static float RelativeLuminance(Vector3 c)
    {
        static float Lin(float x) => x <= 0.03928f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Lin(Math.Clamp(c.X, 0f, 1f))
             + 0.7152f * Lin(Math.Clamp(c.Y, 0f, 1f))
             + 0.0722f * Lin(Math.Clamp(c.Z, 0f, 1f));
    }

    private static float ComputeContrastRatio(Vector3 fg, Vector3 bg)
    {
        float l1 = RelativeLuminance(fg);
        float l2 = RelativeLuminance(bg);
        if (l2 > l1) (l1, l2) = (l2, l1);
        return (l1 + 0.05f) / (l2 + 0.05f);
    }

    private static float WrapHue(float h)
    {
        h %= 1f;
        return h < 0f ? h + 1f : h;
    }

    private static void RgbToHsv(Vector3 rgb, out float h, out float s, out float v)
    {
        float r = Math.Clamp(rgb.X, 0f, 1f);
        float g = Math.Clamp(rgb.Y, 0f, 1f);
        float b = Math.Clamp(rgb.Z, 0f, 1f);
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        float d = max - min;
        v = max;
        s = max > 1e-5f ? d / max : 0f;
        if (d < 1e-5f) { h = 0f; return; }
        if (max == r)      h = ((g - b) / d + (g < b ? 6f : 0f)) / 6f;
        else if (max == g) h = ((b - r) / d + 2f) / 6f;
        else               h = ((r - g) / d + 4f) / 6f;
    }

    private static Vector3 HsvToRgb(float h, float s, float v)
    {
        h = WrapHue(h) * 6f;
        int i = (int)MathF.Floor(h);
        float f = h - i;
        float p = v * (1f - s);
        float q = v * (1f - f * s);
        float t = v * (1f - (1f - f) * s);
        return (i % 6) switch
        {
            0 => new(v, t, p),
            1 => new(q, v, p),
            2 => new(p, v, t),
            3 => new(p, q, v),
            4 => new(t, p, v),
            _ => new(v, p, q),
        };
    }
}
