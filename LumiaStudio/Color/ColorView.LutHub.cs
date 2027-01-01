using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class ColorView
{
    // ========================================================================
    //  TAB 7 — UNIVERSAL .CUBE & .PNG 3D LUT HUB (OPTION 1: LIGHTROOM FOLDERS)
    //  Single-click & Up/Down arrow-key live preview with 32-entry LRU cache,
    //  subfolder grouping, ★ Favorites, built-in LUTs\ folder + External Folders.
    // ========================================================================
    private readonly LutHubCache _lutCache = new(32);
    private List<LutHubEntry> _lutEntries = [];
    private readonly Dictionary<string, string> _lutFormatBadges = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _collapsedLutGroups = new(StringComparer.OrdinalIgnoreCase);
    private bool _lutHubInitialized = false;
    private int _lutFolderFilterIdx = 0; // 0 = All Folders, 1 = Default LUTs, 2+ = External folders
    private string _lutSearch = string.Empty;
    private bool _lutFavsOnly = false;
    private string _lutSelectedPath = string.Empty;
    private string _lutAddFolderInput = string.Empty;
    private bool _lutShowAddFolderBar = false;
    private string _lutErrorBanner = string.Empty;

    private string GetDefaultLutDir()
    {
        string parent = Path.GetDirectoryName(_presetDir) ?? _presetDir;
        return Path.Combine(parent, "LUTs");
    }

    private List<(string Dir, string Label)> GetConfiguredLutFolders()
    {
        var list = new List<(string Dir, string Label)>();
        string defDir = GetDefaultLutDir();
        try { Directory.CreateDirectory(defDir); } catch { }
        list.Add((defDir, "Lumia LUTs (Default)"));

        if (_config?.LutHubExternalDirs != null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { defDir };
            foreach (string raw in _config.LutHubExternalDirs)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string trimmed = raw.Trim().Trim('"');
                if (seen.Add(trimmed))
                {
                    string lbl = Path.GetFileName(trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrWhiteSpace(lbl)) lbl = trimmed;
                    list.Add((trimmed, lbl));
                }
            }
        }
        return list;
    }

    private void RefreshLutHubEntries(bool clearCache = false)
    {
        if (clearCache)
        {
            _lutCache.Clear();
            _lutFormatBadges.Clear();
        }

        var folders = GetConfiguredLutFolders();
        if (_lutFolderFilterIdx > folders.Count)
            _lutFolderFilterIdx = 0;

        IEnumerable<(string Dir, string Label)> target = _lutFolderFilterIdx == 0
            ? folders
            : [folders[_lutFolderFilterIdx - 1]];

        _lutEntries = LutHubLoader.ScanFolders(target);
        _lutHubInitialized = true;
    }

    private bool IsLutFavorite(string fullPath)
        => _config?.FavoriteLutPaths?.Any(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase)) ?? false;

    private void ToggleLutFavorite(string fullPath)
    {
        if (_config == null || string.IsNullOrWhiteSpace(fullPath)) return;
        _config.FavoriteLutPaths ??= [];
        int idx = _config.FavoriteLutPaths.FindIndex(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _config.FavoriteLutPaths.RemoveAt(idx);
        else _config.FavoriteLutPaths.Add(fullPath);
        _saveConfig?.Invoke();
    }

    private void ApplyLutHubEntry(LutHubEntry entry)
    {
        var res = _lutCache.GetOrLoad(entry.FullPath);
        if (!res.Success)
        {
            _lutErrorBanner = $"{entry.FileName}: {res.ErrorMessage}";
            return;
        }

        _lutErrorBanner = string.Empty;
        _lutSelectedPath = entry.FullPath;
        if (!string.IsNullOrWhiteSpace(res.FormatBadge))
            _lutFormatBadges[entry.FullPath] = res.FormatBadge;

        _state.PushUndo();
        var look = _state.Current;
        bool hadLut = !string.IsNullOrWhiteSpace(look.BaseLutPngBase64);
        look.BaseLutPngBase64    = res.PngBase64;
        if (!hadLut || look.BaseLutStrength <= 0.01f)
            look.BaseLutStrength = 1.0f;
        look.ConvertedFromPreset = entry.FileName;
        look.ConvertedNote       = $"Loaded {res.FormatBadge} 3D LUT \"{entry.FileName}\" via Lumia LUT Hub.";
        _state.GradingEnabled    = true;
        _statusToast = $"Loaded LUT: {res.Title} ({res.FormatBadge} -> 32³)";
    }

    private void DrawLutHubTab()
    {
        if (!_lutHubInitialized)
            RefreshLutHubEntries();

        Vector4 accent    = StudioTheme.AccentColor;
        Vector4 accentTxt = StudioTheme.AdaptText(accent);
        bool isLight      = StudioTheme.IsLightTheme;
        var pal           = StudioTheme.ActivePalette;

        var folders = GetConfiguredLutFolders();
        if (_lutFolderFilterIdx > folders.Count)
            _lutFolderFilterIdx = 0;

        // 1. Top Folder Selector + Explorer / +Add / Scan buttons
        float availW = MathF.Max(200f, ImGui.GetContentRegionAvail().X);
        float openW  = 50f;
        float addW   = 44f;
        float scanW  = 44f;
        float comboW = MathF.Max(110f, availW - openW - addW - scanW - 12f);

        string folderPreview = _lutFolderFilterIdx == 0
            ? $"All LUT Folders ({folders.Count} · {_lutEntries.Count} files)"
            : folders[_lutFolderFilterIdx - 1].Label;

        ImGui.SetNextItemWidth(comboW);
        if (ImGui.BeginCombo("##lh_folder_combo", folderPreview))
        {
            if (ImGui.Selectable($"All LUT Folders ({folders.Count})##lh_f_all", _lutFolderFilterIdx == 0))
            {
                _lutFolderFilterIdx = 0;
                RefreshLutHubEntries();
            }
            for (int i = 0; i < folders.Count; i++)
            {
                bool sel = _lutFolderFilterIdx == i + 1;
                string lbl = i == 0 ? folders[i].Label : $"{folders[i].Label}  ({folders[i].Dir})";
                if (ImGui.Selectable($"{lbl}##lh_f_{i}", sel))
                {
                    _lutFolderFilterIdx = i + 1;
                    RefreshLutHubEntries();
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Filter by LUT folder (Default Lumia LUTs\\ folder or your external LUT directories).");

        ImGui.SameLine(0, 4f);
        if (ImGui.Button("Folder##lh_open", new Vector2(openW, 0f)))
        {
            string dirToOpen = _lutFolderFilterIdx > 0 ? folders[_lutFolderFilterIdx - 1].Dir : GetDefaultLutDir();
            try
            {
                Directory.CreateDirectory(dirToOpen);
                Process.Start(new ProcessStartInfo { FileName = dirToOpen, UseShellExecute = true });
            }
            catch { }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Open LUT folder in Windows Explorer:\n{(_lutFolderFilterIdx > 0 ? folders[_lutFolderFilterIdx - 1].Dir : GetDefaultLutDir())}");

        ImGui.SameLine(0, 4f);
        if (ImGui.Button(_lutShowAddFolderBar ? "Done##lh_add" : "+Add##lh_add", new Vector2(addW, 0f)))
            _lutShowAddFolderBar = !_lutShowAddFolderBar;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Add or manage external .cube / .png LUT folders without copying files.");

        ImGui.SameLine(0, 4f);
        if (ImGui.Button("Scan##lh_scan", new Vector2(scanW, 0f)))
        {
            RefreshLutHubEntries(clearCache: true);
            _statusToast = $"Scanned {_lutEntries.Count} LUT file(s) across {folders.Count} folder(s).";
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Rescan LUT folders and refresh cache.");

        // Expandable Add/Remove External Folder Panel
        if (_lutShowAddFolderBar)
        {
            ImGui.Spacing();
            ImGui.Indent(4f);
            ImGui.TextDisabled("External LUT Folder Path (.cube / .png):");
            float addBtnW = 54f;
            ImGui.SetNextItemWidth(MathF.Max(140f, ImGui.GetContentRegionAvail().X - addBtnW - 6f));
            ImGui.InputTextWithHint("##lh_ext_path", @"e.g. D:\Photography\Film_LUTs", ref _lutAddFolderInput, 260);
            ImGui.SameLine(0, 6f);
            if (ImGui.Button("Link##lh_ext_go", new Vector2(addBtnW, 0f)))
            {
                string cand = _lutAddFolderInput.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(cand) || !Directory.Exists(cand))
                {
                    _lutErrorBanner = "Folder path does not exist.";
                }
                else if (_config != null)
                {
                    _config.LutHubExternalDirs ??= [];
                    if (!_config.LutHubExternalDirs.Any(d => string.Equals(d, cand, StringComparison.OrdinalIgnoreCase)))
                    {
                        _config.LutHubExternalDirs.Add(cand);
                        _saveConfig?.Invoke();
                    }
                    _lutAddFolderInput = string.Empty;
                    _lutErrorBanner = string.Empty;
                    RefreshLutHubEntries();
                    _statusToast = $"Linked LUT folder: {cand}";
                }
            }

            if (_config?.LutHubExternalDirs != null && _config.LutHubExternalDirs.Count > 0)
            {
                for (int ei = _config.LutHubExternalDirs.Count - 1; ei >= 0; ei--)
                {
                    string extDir = _config.LutHubExternalDirs[ei];
                    ImGui.TextDisabled($"• {StudioTheme.TruncateTextWithEllipsis(extDir, MathF.Max(120f, ImGui.GetContentRegionAvail().X - 58f))}");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Remove##lh_rm_{ei}"))
                    {
                        _config.LutHubExternalDirs.RemoveAt(ei);
                        _saveConfig?.Invoke();
                        RefreshLutHubEntries();
                        break;
                    }
                }
            }
            ImGui.Unindent(4f);
            ImGui.Spacing();
        }

        // 2. Search Bar + ★ Favorites Toggle Pill
        float favW = 62f;
        ImGui.SetNextItemWidth(MathF.Max(120f, ImGui.GetContentRegionAvail().X - favW - 6f));
        ImGui.InputTextWithHint("##lh_search", $"Search .cube / .png LUTs ({_lutEntries.Count}) — ↑↓ to preview...", ref _lutSearch, 64);

        ImGui.SameLine(0, 6f);
        Vector4 favCol = StudioTheme.AdaptText(new Vector4(1.00f, 0.80f, 0.24f, 1f));
        if (_lutFavsOnly)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(favCol.X, favCol.Y, favCol.Z, isLight ? 0.20f : 0.26f));
            ImGui.PushStyleColor(ImGuiCol.Text, favCol);
        }
        if (ImGui.Button("★ Favs##lh_fav_tog", new Vector2(favW, 0f)))
            _lutFavsOnly = !_lutFavsOnly;
        if (_lutFavsOnly)
            ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Show favorited LUTs only. Right-click any LUT row to pin/unpin ★ Favorite.");

        if (!string.IsNullOrWhiteSpace(_lutErrorBanner))
        {
            ImGui.TextColored(StudioTheme.StatusAmber, _lutErrorBanner);
        }

        ImGui.Spacing();

        if (_lutEntries.Count == 0)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "No .cube or .png LUT files found yet.");
            ImGui.TextWrapped("Drop Adobe .cube (1D/3D) or ReShade/Hald CLUT .png LUTs into the default LUTs folder (click Folder above), or click +Add to link an existing LUT collection.");
            DrawLutHubComposerFooter(accentTxt);
            return;
        }

        // 3. Filter entries & build visible order for instant ↑ / ↓ keyboard preview
        string q = _lutSearch.Trim();
        bool hasQ = q.Length > 0;
        var visible = new List<LutHubEntry>(_lutEntries.Count);
        var favList = new List<LutHubEntry>();

        for (int i = 0; i < _lutEntries.Count; i++)
        {
            var e = _lutEntries[i];
            bool isFav = IsLutFavorite(e.FullPath);
            if (_lutFavsOnly && !isFav) continue;
            if (hasQ
                && !e.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !e.GroupName.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !e.FileName.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            visible.Add(e);
            if (isFav && !_lutFavsOnly)
                favList.Add(e);
        }

        // Keyboard ↑ / ↓ live preview when hovering/focused in LUT Hub (and not typing in a text box)
        if (visible.Count > 0 && !ImGui.IsAnyItemActive() && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            int delta = 0;
            if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) delta = 1;
            else if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) delta = -1;

            if (delta != 0)
            {
                int curIdx = visible.FindIndex(x => string.Equals(x.FullPath, _lutSelectedPath, StringComparison.OrdinalIgnoreCase));
                int nextIdx = curIdx < 0 ? 0 : (curIdx + delta + visible.Count) % visible.Count;
                ApplyLutHubEntry(visible[nextIdx]);
            }
        }

        if (visible.Count == 0)
        {
            ImGui.TextDisabled(_lutFavsOnly ? "No favorited LUTs match your filter." : $"No LUTs match \"{q}\".");
            DrawLutHubComposerFooter(accentTxt);
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        float rowW = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
        int rowIdCounter = 0;

        void DrawLutRow(LutHubEntry entry, string idSuffix)
        {
            bool isSel = string.Equals(_lutSelectedPath, entry.FullPath, StringComparison.OrdinalIgnoreCase)
                      && !string.IsNullOrWhiteSpace(_state.Current.BaseLutPngBase64);
            bool isFav = IsLutFavorite(entry.FullPath);

            Vector2 p0 = ImGui.GetCursorScreenPos();
            Vector2 sz = new(rowW, 25f);
            if (ImGui.InvisibleButton($"##lh_r_{idSuffix}_{rowIdCounter++}", sz))
                ApplyLutHubEntry(entry);

            bool hov = ImGui.IsItemHovered();
            if (hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                ToggleLutFavorite(entry.FullPath);

            Vector4 bg = isLight
                ? (isSel
                    ? new Vector4(pal.CardTop.X * 0.85f + accentTxt.X * 0.15f, pal.CardTop.Y * 0.85f + accentTxt.Y * 0.15f, pal.CardTop.Z * 0.85f + accentTxt.Z * 0.15f, 1.0f)
                    : (hov ? new Vector4(pal.ButtonBg.X, pal.ButtonBg.Y, pal.ButtonBg.Z, 1.0f) : new Vector4(pal.CardTop.X, pal.CardTop.Y, pal.CardTop.Z, 0.96f)))
                : (isSel
                    ? new Vector4(accent.X, accent.Y, accent.Z, 0.20f)
                    : (hov ? new Vector4(pal.ButtonBg.X, pal.ButtonBg.Y, pal.ButtonBg.Z, 0.92f) : new Vector4(pal.CardTop.X, pal.CardTop.Y, pal.CardTop.Z, 0.80f)));
            Vector4 brd = isLight
                ? (isSel ? new Vector4(accentTxt.X, accentTxt.Y, accentTxt.Z, 0.88f) : new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, hov ? 0.55f : 0.28f))
                : (isSel ? new Vector4(accent.X, accent.Y, accent.Z, 0.86f) : new Vector4(pal.Border.X, pal.Border.Y, pal.Border.Z, hov ? 0.72f : 0.34f));

            dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
            dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(brd), 4.5f);

            // Format Pill (CUBE = accent teal, PNG = amber)
            string fmtTag = entry.IsCube ? "CUBE" : "PNG";
            Vector4 fmtCol = entry.IsCube ? accentTxt : StudioTheme.StatusAmber;
            Vector2 tagSz = ImGui.CalcTextSize(fmtTag);
            Vector2 tagMin = new(p0.X + 6f, p0.Y + 4f);
            Vector2 tagMax = new(tagMin.X + tagSz.X + 7f, p0.Y + sz.Y - 4f);
            dl.AddRectFilled(tagMin, tagMax, ImGui.ColorConvertFloat4ToU32(new Vector4(fmtCol.X, fmtCol.Y, fmtCol.Z, isSel ? 0.26f : 0.16f)), 3f);
            dl.AddText(new Vector2(tagMin.X + 3.5f, p0.Y + (sz.Y - tagSz.Y) * 0.5f),
                ImGui.ColorConvertFloat4ToU32(fmtCol), fmtTag);

            // Right-side cube size / format badge (populated after load or quick ext)
            string rightBadge = _lutFormatBadges.TryGetValue(entry.FullPath, out string? cachedBadge)
                ? cachedBadge
                : (entry.IsCube ? ".cube" : ".png");
            Vector2 rbSz = ImGui.CalcTextSize(rightBadge);
            float rightX = p0.X + sz.X - rbSz.X - 8f;
            dl.AddText(new Vector2(rightX, p0.Y + (sz.Y - rbSz.Y) * 0.5f),
                ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextMuted), rightBadge);

            // Name (+ star if favorited)
            float nameX = tagMax.X + 7f;
            float nameMaxX = MathF.Max(nameX + 20f, rightX - 6f);
            dl.PushClipRect(new Vector2(nameX, p0.Y), new Vector2(nameMaxX, p0.Y + sz.Y), true);
            string displayLabel = isFav ? $"★ {entry.DisplayName}" : entry.DisplayName;
            dl.AddText(new Vector2(nameX, p0.Y + (sz.Y - ImGui.GetTextLineHeight()) * 0.5f),
                ImGui.ColorConvertFloat4ToU32(isSel ? accentTxt : StudioTheme.UiTextPrimary),
                displayLabel);
            dl.PopClipRect();

            if (hov)
            {
                string grpTip = string.IsNullOrEmpty(entry.GroupName) ? entry.SourceFolderLabel : $"{entry.SourceFolderLabel} / {entry.GroupName}";
                ImGui.SetTooltip($"{entry.FileName}\nFolder: {grpTip}\nLeft-click: Instant 3D LUT live preview\nRight-click: {(isFav ? "Remove" : "Pin")} ★ Favorite");
            }
        }

        // 4. Collapsible ★ FAVORITES Group at top
        if (favList.Count > 0)
        {
            const string favKey = "__FAVS__";
            bool collapsed = _collapsedLutGroups.Contains(favKey);
            if (DrawLutGroupHeader($"★ FAVORITES ({favList.Count})", favCol, !collapsed, isLight))
            {
                if (collapsed) _collapsedLutGroups.Remove(favKey);
                else _collapsedLutGroups.Add(favKey);
            }
            if (!collapsed)
            {
                foreach (var f in favList)
                    DrawLutRow(f, "fav");
                ImGui.Spacing();
            }
        }

        // 5. Subfolder Groups (Lightroom Folder Browser)
        var groups = new List<(string GroupKey, string Header, List<LutHubEntry> Items)>();
        var groupMap = new Dictionary<string, List<LutHubEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in visible)
        {
            string gk = string.IsNullOrEmpty(e.GroupName) ? "UNGROUPED" : e.GroupName;
            if (!groupMap.TryGetValue(gk, out var bucket))
            {
                bucket = [];
                groupMap[gk] = bucket;
                groups.Add((gk, gk.ToUpperInvariant(), bucket));
            }
            bucket.Add(e);
        }

        foreach (var (gk, header, items) in groups)
        {
            bool collapsed = !hasQ && _collapsedLutGroups.Contains(gk);
            if (DrawLutGroupHeader($"{header} ({items.Count})", accentTxt, !collapsed, isLight))
            {
                if (collapsed) _collapsedLutGroups.Remove(gk);
                else _collapsedLutGroups.Add(gk);
            }
            if (!collapsed)
            {
                foreach (var item in items)
                    DrawLutRow(item, gk);
                ImGui.Spacing();
            }
        }

        if (!string.IsNullOrWhiteSpace(_statusToast))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, accentTxt);
            ImGui.TextWrapped(_statusToast);
            ImGui.PopStyleColor();
        }

        DrawLutHubComposerFooter(accentTxt);
    }

    private static bool DrawLutGroupHeader(string title, Vector4 accent, bool expanded, bool isLight)
    {
        Vector2 p0 = ImGui.GetCursorScreenPos();
        float w = MathF.Max(160f, ImGui.GetContentRegionAvail().X);
        Vector2 sz = new(w, 20f);
        var dl = ImGui.GetWindowDrawList();

        bool clicked = ImGui.InvisibleButton($"##lh_grp_{title}", sz);
        bool hov = ImGui.IsItemHovered();

        Vector4 bg = new(accent.X, accent.Y, accent.Z, isLight ? (hov ? 0.16f : 0.10f) : (hov ? 0.20f : 0.12f));
        dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(bg), 4f);
        string arrow = expanded ? "v" : ">";
        dl.AddText(new Vector2(p0.X + 7f, p0.Y + (sz.Y - ImGui.GetTextLineHeight()) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(accent), $"{arrow}  {title}");
        return clicked;
    }

    private static void DrawLutHubComposerFooter(Vector4 accentTxt)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(StudioTheme.UiTextMuted, "Tip: Save your look in the Presets tab to embed the active 3D LUT inside .json.");
        ImGui.TextColored(accentTxt, "Converting a ReShade/GShade .ini preset? Use Bake in Composer (100% GPU exact).");
    }
}
