using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace LumiaStudio.UI;

/// <summary>
/// Standalone Multi-Layer PNG Sticker &amp; Frame Overlay module.
/// Independent from Camera Viewfinder so users can stack multiple transparent PNG layers
/// (AF boxes, frames, sparkles, badges, watermarks) above or below the viewfinder HUD,
/// with lossless full-resolution screenshot burn-in.
/// </summary>
public sealed class StickerOverlay
{
    private readonly ITextureProvider _textureProvider;
    private readonly string _overlayDir;
    private readonly List<string> _overlayFiles = [];
    private readonly Dictionary<string, ISharedImmediateTexture> _texCache = new(StringComparer.OrdinalIgnoreCase);
    private int _selectedLayerIdx = 0;

    public StickerOverlay(string pluginDir, string configRoot, ITextureProvider textureProvider)
    {
        _textureProvider = textureProvider;
        _overlayDir = Path.Combine(configRoot, "ViewfinderOverlays");
        try
        {
            Directory.CreateDirectory(_overlayDir);
            SeedBundledOverlays(Path.Combine(pluginDir, "BundledViewfinderOverlays"));
        }
        catch { }
        RefreshOverlayFiles();
    }

    public string OverlayDirectory => _overlayDir;
    public IReadOnlyList<string> AvailableFiles => _overlayFiles;

    private void SeedBundledOverlays(string bundledDir)
    {
        if (string.IsNullOrWhiteSpace(bundledDir) || !Directory.Exists(bundledDir))
            return;

        foreach (string src in Directory.EnumerateFiles(bundledDir, "*.png"))
        {
            try
            {
                string dst = Path.Combine(_overlayDir, Path.GetFileName(src));
                if (!File.Exists(dst))
                    File.Copy(src, dst, overwrite: false);
            }
            catch { }
        }
    }

    public void RefreshOverlayFiles()
    {
        _overlayFiles.Clear();
        _texCache.Clear();
        if (!Directory.Exists(_overlayDir))
            return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(_overlayDir, "*.png").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                _overlayFiles.Add(Path.GetFileName(file));
        }
        catch { }
    }

    public void MigrateLegacyIfNeeded(StudioConfig cfg, Action saveConfig)
    {
        cfg.StickerLayers ??= [];
        if (cfg.StickerLayers.Count == 0 && !string.IsNullOrWhiteSpace(cfg.ViewfinderCustomPngFile))
        {
            cfg.StickerLayers.Add(new StickerLayerConfig
            {
                Enabled = true,
                FileName = cfg.ViewfinderCustomPngFile,
                PosX = Math.Clamp(cfg.ViewfinderCustomPngPosX, 0f, 1f),
                PosY = Math.Clamp(cfg.ViewfinderCustomPngPosY, 0f, 1f),
                Scale = Math.Clamp(cfg.ViewfinderCustomPngScale, 0.04f, 2.0f),
                Opacity = Math.Clamp(cfg.ViewfinderCustomPngOpacity, 0.05f, 1.0f),
                RotationDeg = 0f,
            });
            if (cfg.ViewfinderCustomPngEnabled)
                cfg.StickersEnabled = true;
            cfg.ViewfinderCustomPngEnabled = false;
            cfg.ViewfinderCustomPngFile = string.Empty;
            saveConfig();
        }
    }

    public string ResolveFilePath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return string.Empty;
        return SafeShellHelper.TryResolveContainedPath(_overlayDir, fileName, out string fullPath) && File.Exists(fullPath)
            ? fullPath
            : string.Empty;
    }

    public IReadOnlyList<StickerRenderLayer> BuildRenderLayers(StudioConfig cfg, bool inGpose)
    {
        if (!cfg.StickersEnabled || (cfg.StickersGposeOnly && !inGpose) || cfg.StickerLayers == null || cfg.StickerLayers.Count == 0)
            return [];

        var list = new List<StickerRenderLayer>(cfg.StickerLayers.Count);
        foreach (var layer in cfg.StickerLayers)
        {
            if (layer == null || !layer.Enabled)
                continue;
            string path = ResolveFilePath(layer.FileName);
            if (string.IsNullOrEmpty(path))
                continue;

            list.Add(new StickerRenderLayer(
                FullPath: path,
                PosX: Math.Clamp(layer.PosX, 0f, 1f),
                PosY: Math.Clamp(layer.PosY, 0f, 1f),
                Scale: Math.Clamp(layer.Scale, 0.04f, 2.0f),
                Opacity: Math.Clamp(layer.Opacity, 0.05f, 1.0f),
                RotationDeg: Math.Clamp(layer.RotationDeg, -180f, 180f)));
        }
        return list;
    }

    private ISharedImmediateTexture? GetOrLoadTexture(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return null;
        if (_texCache.TryGetValue(fullPath, out var cached))
            return cached;
        try
        {
            var tex = _textureProvider.GetFromFile(fullPath);
            _texCache[fullPath] = tex;
            return tex;
        }
        catch
        {
            return null;
        }
    }

    public void DrawLayersLive(ImDrawListPtr dl, Vector2 framePos, Vector2 frameSize, IReadOnlyList<StickerRenderLayer>? layers)
    {
        if (layers == null || layers.Count == 0)
            return;

        dl.PushClipRect(framePos, framePos + frameSize, true);
        try
        {
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                var wrap = GetOrLoadTexture(layer.FullPath)?.GetWrapOrDefault();
                if (wrap == null || wrap.Width <= 0 || wrap.Height <= 0)
                    continue;

                float aspect = (float)wrap.Width / wrap.Height;
                float dstH = frameSize.Y * Math.Clamp(layer.Scale, 0.04f, 2.0f);
                float dstW = dstH * aspect;
                float cx = framePos.X + frameSize.X * Math.Clamp(layer.PosX, 0f, 1f);
                float cy = framePos.Y + frameSize.Y * Math.Clamp(layer.PosY, 0f, 1f);
                float hw = dstW * 0.5f;
                float hh = dstH * 0.5f;
                uint tint = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, Math.Clamp(layer.Opacity, 0.05f, 1f)));

                if (MathF.Abs(layer.RotationDeg) < 0.05f)
                {
                    dl.AddImage(wrap.Handle, new Vector2(cx - hw, cy - hh), new Vector2(cx + hw, cy + hh), Vector2.Zero, Vector2.One, tint);
                }
                else
                {
                    float rad = layer.RotationDeg * (MathF.PI / 180f);
                    float c = MathF.Cos(rad);
                    float s = MathF.Sin(rad);
                    Vector2 Rot(float x, float y) => new(cx + x * c - y * s, cy + x * s + y * c);

                    dl.AddImageQuad(
                        wrap.Handle,
                        Rot(-hw, -hh),
                        Rot( hw, -hh),
                        Rot( hw,  hh),
                        Rot(-hw,  hh),
                        new Vector2(0f, 0f),
                        new Vector2(1f, 0f),
                        new Vector2(1f, 1f),
                        new Vector2(0f, 1f),
                        tint);
                }
            }
        }
        catch { }
        finally
        {
            dl.PopClipRect();
        }
    }

    public void DrawControls(
        StudioConfig cfg,
        Action saveConfig,
        bool inGpose,
        Action? recordUndo = null)
    {
        cfg.StickerLayers ??= [];
        var accent = StudioTheme.AccentStage;

        if (cfg.StickersEnabled && cfg.StickersGposeOnly && !inGpose)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Standby: enter /gpose to show Sticker layers.");
        }

        // Top quick options
        bool aboveVf = cfg.StickersAboveViewfinder;
        if (ImGui.Checkbox("Draw Above Overlay##stk_above", ref aboveVf))
        {
            recordUndo?.Invoke();
            cfg.StickersAboveViewfinder = aboveVf;
            saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("ON: Stickers appear on top of Frame Overlay HUD.\nOFF: Stickers sit behind Frame Overlay HUD for layered depth.");

        ImGui.SameLine(0, 14);
        bool stamp = cfg.StickersStampToScreenshot;
        if (ImGui.Checkbox("Burn-In to Screenshots##stk_stamp", ref stamp))
        {
            recordUndo?.Invoke();
            cfg.StickersStampToScreenshot = stamp;
            saveConfig();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically stamps all enabled Sticker layers onto saved screenshots at full native resolution.");

        ImGui.Spacing();

        // 1. Layer Stack Panel
        if (StudioTheme.GlassCollapsingHeader($"Sticker Layers ({cfg.StickerLayers.Count})", accent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            if (ImGui.SmallButton("+ Add Layer##stk_add"))
            {
                recordUndo?.Invoke();
                string defaultFile = _overlayFiles.Count > 0 ? _overlayFiles[0] : string.Empty;
                cfg.StickerLayers.Add(new StickerLayerConfig
                {
                    Enabled = true,
                    FileName = defaultFile,
                    PosX = 0.50f,
                    PosY = 0.50f,
                    Scale = 0.28f,
                    Opacity = 1.00f,
                    RotationDeg = 0f,
                });
                _selectedLayerIdx = cfg.StickerLayers.Count - 1;
                if (!cfg.StickersEnabled)
                    cfg.StickersEnabled = true;
                saveConfig();
            }

            if (cfg.StickerLayers.Count > 0)
            {
                _selectedLayerIdx = Math.Clamp(_selectedLayerIdx, 0, cfg.StickerLayers.Count - 1);

                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Duplicate##stk_dup"))
                {
                    recordUndo?.Invoke();
                    var copy = cfg.StickerLayers[_selectedLayerIdx].Clone();
                    copy.PosX = Math.Clamp(copy.PosX + 0.04f, 0f, 1f);
                    copy.PosY = Math.Clamp(copy.PosY + 0.04f, 0f, 1f);
                    cfg.StickerLayers.Insert(_selectedLayerIdx + 1, copy);
                    _selectedLayerIdx++;
                    saveConfig();
                }

                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Clear All##stk_clr"))
                {
                    recordUndo?.Invoke();
                    cfg.StickerLayers.Clear();
                    _selectedLayerIdx = 0;
                    saveConfig();
                }
            }

            ImGui.Spacing();
            if (cfg.StickerLayers.Count == 0)
            {
                ImGui.TextDisabled("No sticker layers yet. Click '+ Add Layer' or pick any sticker from the gallery below.");
            }
            else
            {
                float listH = MathF.Min(165f, 34f + cfg.StickerLayers.Count * 28f);
                if (ImGui.BeginChild("##stk_layer_list", new Vector2(0, listH), true))
                {
                    // Display top-most layer first (standard layer-editor order)
                    for (int i = cfg.StickerLayers.Count - 1; i >= 0; i--)
                    {
                        var layer = cfg.StickerLayers[i];
                        bool isSel = i == _selectedLayerIdx;

                        ImGui.PushID(i);
                        bool vis = layer.Enabled;
                        if (ImGui.Checkbox("##vis", ref vis))
                        {
                            recordUndo?.Invoke();
                            layer.Enabled = vis;
                            saveConfig();
                        }

                        ImGui.SameLine(0, 6);
                        string niceName = string.IsNullOrWhiteSpace(layer.FileName)
                            ? "(Empty Layer)"
                            : Path.GetFileNameWithoutExtension(layer.FileName).Replace('_', ' ');
                        string rowLabel = $"L{i + 1}: {niceName}";

                        float btnW = 92f;
                        float selW = MathF.Max(80f, ImGui.GetContentRegionAvail().X - btnW);
                        if (ImGui.Selectable($"{rowLabel}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(selW, 0)))
                            _selectedLayerIdx = i;

                        ImGui.SameLine(0, 4);
                        bool canUp = i < cfg.StickerLayers.Count - 1;
                        if (!canUp) ImGui.BeginDisabled();
                        if (ImGui.SmallButton("^##up"))
                        {
                            recordUndo?.Invoke();
                            (cfg.StickerLayers[i], cfg.StickerLayers[i + 1]) = (cfg.StickerLayers[i + 1], cfg.StickerLayers[i]);
                            if (_selectedLayerIdx == i) _selectedLayerIdx = i + 1;
                            else if (_selectedLayerIdx == i + 1) _selectedLayerIdx = i;
                            saveConfig();
                        }
                        if (!canUp) ImGui.EndDisabled();

                        ImGui.SameLine(0, 3);
                        bool canDown = i > 0;
                        if (!canDown) ImGui.BeginDisabled();
                        if (ImGui.SmallButton("v##dn"))
                        {
                            recordUndo?.Invoke();
                            (cfg.StickerLayers[i], cfg.StickerLayers[i - 1]) = (cfg.StickerLayers[i - 1], cfg.StickerLayers[i]);
                            if (_selectedLayerIdx == i) _selectedLayerIdx = i - 1;
                            else if (_selectedLayerIdx == i - 1) _selectedLayerIdx = i;
                            saveConfig();
                        }
                        if (!canDown) ImGui.EndDisabled();

                        ImGui.SameLine(0, 3);
                        if (ImGui.SmallButton("X##del"))
                        {
                            recordUndo?.Invoke();
                            cfg.StickerLayers.RemoveAt(i);
                            _selectedLayerIdx = Math.Clamp(_selectedLayerIdx, 0, Math.Max(0, cfg.StickerLayers.Count - 1));
                            saveConfig();
                            ImGui.PopID();
                            break;
                        }

                        ImGui.PopID();
                    }
                }
                ImGui.EndChild();
                ImGui.TextDisabled("Top item in the list renders in front of lower items.");
            }
            ImGui.Unindent(6f);
        }

        // 2. Active Layer Transform Controls
        if (cfg.StickerLayers.Count > 0)
        {
            _selectedLayerIdx = Math.Clamp(_selectedLayerIdx, 0, cfg.StickerLayers.Count - 1);
            var active = cfg.StickerLayers[_selectedLayerIdx];

            ImGui.Spacing();
            if (StudioTheme.GlassCollapsingHeader($"Layer {_selectedLayerIdx + 1} Transform & Opacity", new Vector4(0.38f, 0.88f, 1.00f, 1f), ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGui.Indent(6f);
                ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

                float px = active.PosX * 100f;
                if (StudioTheme.SliderFloatGlass("Position X##stk_x", ref px, 0f, 100f, "%.1f%%"))
                {
                    active.PosX = Math.Clamp(px / 100f, 0f, 1f);
                    saveConfig();
                }
                if (ImGui.IsItemDeactivatedAfterEdit()) recordUndo?.Invoke();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { recordUndo?.Invoke(); active.PosX = 0.50f; saveConfig(); }

                float py = active.PosY * 100f;
                if (StudioTheme.SliderFloatGlass("Position Y##stk_y", ref py, 0f, 100f, "%.1f%%"))
                {
                    active.PosY = Math.Clamp(py / 100f, 0f, 1f);
                    saveConfig();
                }
                if (ImGui.IsItemDeactivatedAfterEdit()) recordUndo?.Invoke();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { recordUndo?.Invoke(); active.PosY = 0.50f; saveConfig(); }

                float sc = active.Scale * 100f;
                if (StudioTheme.SliderFloatGlass("Size / Scale##stk_sc", ref sc, 4f, 200f, "%.0f%%"))
                {
                    active.Scale = Math.Clamp(sc / 100f, 0.04f, 2.0f);
                    saveConfig();
                }
                if (ImGui.IsItemDeactivatedAfterEdit()) recordUndo?.Invoke();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { recordUndo?.Invoke(); active.Scale = 0.28f; saveConfig(); }

                float rot = active.RotationDeg;
                if (StudioTheme.SliderFloatGlass("Rotation##stk_rot", ref rot, -180f, 180f, "%.1f deg"))
                {
                    active.RotationDeg = Math.Clamp(rot, -180f, 180f);
                    saveConfig();
                }
                if (ImGui.IsItemDeactivatedAfterEdit()) recordUndo?.Invoke();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { recordUndo?.Invoke(); active.RotationDeg = 0f; saveConfig(); }

                float op = active.Opacity * 100f;
                if (StudioTheme.SliderFloatGlass("Opacity##stk_op", ref op, 5f, 100f, "%.0f%%"))
                {
                    active.Opacity = Math.Clamp(op / 100f, 0.05f, 1.0f);
                    saveConfig();
                }
                if (ImGui.IsItemDeactivatedAfterEdit()) recordUndo?.Invoke();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { recordUndo?.Invoke(); active.Opacity = 1.00f; saveConfig(); }

                ImGui.PopItemWidth();

                if (ImGui.SmallButton("Center##stk_ctr"))
                {
                    recordUndo?.Invoke();
                    active.PosX = 0.50f;
                    active.PosY = 0.50f;
                    saveConfig();
                }
                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Fit Full Frame (100%)##stk_fit"))
                {
                    recordUndo?.Invoke();
                    active.PosX = 0.50f;
                    active.PosY = 0.50f;
                    active.Scale = 1.00f;
                    active.RotationDeg = 0f;
                    saveConfig();
                }
                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Reset Rotation##stk_rrot"))
                {
                    recordUndo?.Invoke();
                    active.RotationDeg = 0f;
                    saveConfig();
                }
                ImGui.Unindent(6f);
            }
        }

        // 3. Sticker Gallery (16 Built-in + Custom PNGs)
        ImGui.Spacing();
        if (StudioTheme.GlassCollapsingHeader($"Sticker Gallery ({_overlayFiles.Count} PNGs)", accent, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);
            if (ImGui.SmallButton("Refresh List##stk_ref"))
                RefreshOverlayFiles();
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Open Stickers Folder##stk_dir"))
                SafeShellHelper.TryOpenDirectory(_overlayDir, createIfMissing: true, out _);

            ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
            ImGui.TextWrapped("Click a sticker to apply to the selected layer (or create Layer 1). Drop any transparent .png in the folder.");
            ImGui.PopStyleColor();

            string activeFile = (cfg.StickerLayers.Count > 0 && _selectedLayerIdx >= 0 && _selectedLayerIdx < cfg.StickerLayers.Count)
                ? cfg.StickerLayers[_selectedLayerIdx].FileName
                : string.Empty;

            DrawStickerThumbnailGrid(activeFile, accent, fileName =>
            {
                recordUndo?.Invoke();
                if (cfg.StickerLayers.Count == 0)
                {
                    cfg.StickerLayers.Add(new StickerLayerConfig
                    {
                        Enabled = true,
                        FileName = fileName,
                        PosX = 0.50f,
                        PosY = 0.50f,
                        Scale = IsFramePreset(fileName) ? 1.00f : 0.28f,
                        Opacity = 1.00f,
                        RotationDeg = 0f,
                    });
                    _selectedLayerIdx = 0;
                }
                else
                {
                    _selectedLayerIdx = Math.Clamp(_selectedLayerIdx, 0, cfg.StickerLayers.Count - 1);
                    cfg.StickerLayers[_selectedLayerIdx].FileName = fileName;
                    cfg.StickerLayers[_selectedLayerIdx].Enabled = true;
                }
                if (!cfg.StickersEnabled)
                    cfg.StickersEnabled = true;
                saveConfig();
            });

            ImGui.Unindent(6f);
        }
    }

    private static bool IsFramePreset(string fileName)
        => fileName.Contains("Frame", StringComparison.OrdinalIgnoreCase);

    private void DrawStickerThumbnailGrid(string selectedFileName, Vector4 accent, Action<string> onSelect)
    {
        if (ImGui.BeginChild("##stk_gallery_grid", new Vector2(0, 220f), true))
        {
            if (_overlayFiles.Count == 0)
            {
                ImGui.TextDisabled("No .png files found in ViewfinderOverlays.");
            }
            else
            {
                float availW = MathF.Max(96f, ImGui.GetContentRegionAvail().X);
                float tileW = 94f;
                float tileH = 74f;
                float spacing = 8f;
                int cols = Math.Max(2, (int)MathF.Floor((availW + spacing) / (tileW + spacing)));
                float cardW = MathF.Floor((availW - spacing * (cols - 1)) / cols);
                float imgH = MathF.Round(cardW * (tileH / tileW));
                float cardH = imgH + 22f;
                var dl = ImGui.GetWindowDrawList();

                for (int i = 0; i < _overlayFiles.Count; i++)
                {
                    if (i % cols != 0) ImGui.SameLine(0, spacing);

                    string fileName = _overlayFiles[i];
                    string fullPath = ResolveFilePath(fileName);
                    string label = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');
                    bool selected = string.Equals(fileName, selectedFileName, StringComparison.OrdinalIgnoreCase);

                    Vector2 p0 = ImGui.GetCursorScreenPos();
                    Vector2 p1 = new(p0.X + cardW, p0.Y + cardH);
                    if (ImGui.InvisibleButton($"##stk_tile_{i}", new Vector2(cardW, cardH)))
                        onSelect(fileName);

                    bool hovered = ImGui.IsItemHovered();
                    StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 6f, selected, hovered);

                    Vector2 imgMin = new(p0.X + 4f, p0.Y + 4f);
                    Vector2 imgMax = new(p1.X - 4f, p0.Y + 4f + imgH);
                    dl.AddRectFilled(imgMin, imgMax, ImGui.ColorConvertFloat4ToU32(
                        StudioTheme.IsLightTheme ? new Vector4(0.38f, 0.43f, 0.51f, 0.94f) : new Vector4(0.08f, 0.09f, 0.13f, 0.94f)), 4f);

                    var wrap = GetOrLoadTexture(fullPath)?.GetWrapOrDefault();
                    if (wrap != null && wrap.Width > 0 && wrap.Height > 0)
                    {
                        float boxW = imgMax.X - imgMin.X;
                        float boxH = imgMax.Y - imgMin.Y;
                        float aspect = (float)wrap.Width / wrap.Height;
                        float dw = boxW;
                        float dh = dw / aspect;
                        if (dh > boxH)
                        {
                            dh = boxH;
                            dw = dh * aspect;
                        }
                        Vector2 dMin = new(imgMin.X + (boxW - dw) * 0.5f, imgMin.Y + (boxH - dh) * 0.5f);
                        dl.AddImage(wrap.Handle, dMin, dMin + new Vector2(dw, dh));
                    }

                    string shortLabel = label;
                    float maxTextW = cardW - 10f;
                    if (ImGui.CalcTextSize(shortLabel).X > maxTextW)
                    {
                        while (shortLabel.Length > 3 && ImGui.CalcTextSize(shortLabel + "..").X > maxTextW)
                            shortLabel = shortLabel[..^1];
                        shortLabel += "..";
                    }
                    Vector2 tsz = ImGui.CalcTextSize(shortLabel);
                    Vector4 labelCol = StudioTheme.IsLightTheme
                        ? (selected ? StudioTheme.ResolveAccent(accent) : StudioTheme.UiTextPrimary)
                        : (selected ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.84f, 0.86f, 0.92f, 0.92f));
                    uint tCol = ImGui.ColorConvertFloat4ToU32(labelCol);
                    dl.AddText(new Vector2(p0.X + (cardW - tsz.X) * 0.5f, imgMax.Y + 2f), tCol, shortLabel);

                    if (hovered)
                    {
                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted(label);
                        if (wrap != null && wrap.Width > 0 && wrap.Height > 0)
                        {
                            float aspect = (float)wrap.Width / wrap.Height;
                            float prevW = aspect >= 1f ? 220f : 160f;
                            float prevH = Math.Clamp(prevW / MathF.Max(aspect, 0.25f), 80f, 220f);
                            ImGui.Image(wrap.Handle, new Vector2(prevW, prevH));
                            ImGui.TextDisabled($"{wrap.Width} x {wrap.Height}");
                        }
                        ImGui.EndTooltip();
                    }
                }
            }
        }
        ImGui.EndChild();
    }
}
