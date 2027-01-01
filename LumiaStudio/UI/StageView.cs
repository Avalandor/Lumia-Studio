using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace LumiaStudio.UI;

/// <summary>
/// Dedicated 3rd Main Workspace: "Stage & Framing"
/// Unifies all GPose staging, backdrop, camera viewfinder, and framing workflows:
///   Tab 0: Stage Depth (Custom Backdrop Images + Studio Cyclorama + Depth Cutout)
///   Tab 1: Camera Viewfinder (6 Camera & Phone Styles + Lossless Screenshot Burn-In)
///   Tab 2: Vertical & Guides (90-Degree GPU Preview + Aspect Ratios + Auto-Crop)
/// </summary>
public sealed class StageView
{
    private static readonly string[] SubTabNames =
    [
        "Stage Depth",
        "Particles",
        "Overlay",
        "Stickers",
        "Vertical",
    ];

    private static readonly string[] BackdropModeLabels =
    [
        "Custom Image (PNG / JPG / BMP)",
        "Solid Studio Cyclorama (No Image)",
    ];

    private static readonly string[] FitModeLabels =
    [
        "Cover (Fill Screen)",
        "Contain (Fit Whole Image)",
        "Stretch",
    ];

    private static readonly string[] BlendModeLabels =
    [
        "Normal (Replace Background)",
        "Screen (Light Add)",
        "Multiply",
        "Soft Light",
        "Additive",
    ];

    private static readonly (string Name, Vector3 Color)[] StudioSwatches =
    [
        ("Velvet Black",  new Vector3(0.06f, 0.06f, 0.08f)),
        ("Studio Gray",   new Vector3(0.24f, 0.25f, 0.28f)),
        ("Warm Ivory",    new Vector3(0.90f, 0.87f, 0.82f)),
        ("Pure White",    new Vector3(0.97f, 0.97f, 0.98f)),
        ("Chroma Green",  new Vector3(0.00f, 0.69f, 0.25f)),
        ("Chroma Blue",   new Vector3(0.00f, 0.28f, 0.73f)),
    ];

    private readonly ITextureProvider? _textureProvider;
    private readonly Dictionary<string, ISharedImmediateTexture> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly StageHistory _history = new();
    private int _activeSubTab = 0;

    public StageView(ITextureProvider? textureProvider = null)
    {
        _textureProvider = textureProvider;
    }

    private ISharedImmediateTexture? GetOrLoadThumb(string fullPath)
    {
        if (_textureProvider == null || string.IsNullOrWhiteSpace(fullPath))
            return null;
        if (_thumbCache.TryGetValue(fullPath, out var cached))
            return cached;
        try
        {
            var tex = _textureProvider.GetFromFile(fullPath);
            _thumbCache[fullPath] = tex;
            return tex;
        }
        catch
        {
            return null;
        }
    }

    private void ClearThumbCache() => _thumbCache.Clear();

    private void DrawThumbnailGrid(
        IReadOnlyList<string> files,
        string selectedPath,
        string idPrefix,
        float tileW,
        float tileH,
        float childHeight,
        Vector4 accent,
        Action<string> onSelect)
    {
        if (ImGui.BeginChild($"##{idPrefix}_grid", new Vector2(0, childHeight), true))
        {
            if (files.Count == 0)
            {
                ImGui.TextDisabled("No images found in folder.");
            }
            else if (_textureProvider == null)
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string file = files[i];
                    string label = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
                    bool selected = string.Equals(file, selectedPath, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"{label}##{idPrefix}_{i}", selected))
                        onSelect(file);
                }
            }
            else
            {
                float availW = MathF.Max(tileW + 8f, ImGui.GetContentRegionAvail().X);
                float spacing = 8f;
                int cols = Math.Max(2, (int)MathF.Floor((availW + spacing) / (tileW + spacing)));
                float cardW = MathF.Floor((availW - spacing * (cols - 1)) / cols);
                float imgH = MathF.Round(cardW * (tileH / tileW));
                float cardH = imgH + 22f;
                var dl = ImGui.GetWindowDrawList();

                for (int i = 0; i < files.Count; i++)
                {
                    if (i % cols != 0) ImGui.SameLine(0, spacing);

                    string file = files[i];
                    string label = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
                    bool selected = string.Equals(file, selectedPath, StringComparison.OrdinalIgnoreCase);

                    Vector2 p0 = ImGui.GetCursorScreenPos();
                    Vector2 p1 = new(p0.X + cardW, p0.Y + cardH);
                    if (ImGui.InvisibleButton($"##{idPrefix}_tile_{i}", new Vector2(cardW, cardH)))
                        onSelect(file);

                    bool hovered = ImGui.IsItemHovered();
                    StudioTheme.DrawGlassCardBackground(dl, p0, p1, accent, 6f, selected, hovered);

                    Vector2 imgMin = new(p0.X + 3f, p0.Y + 3f);
                    Vector2 imgMax = new(p1.X - 3f, p0.Y + 3f + imgH);
                    dl.AddRectFilled(imgMin, imgMax, ImGui.ColorConvertFloat4ToU32(
                        StudioTheme.IsLightTheme ? new Vector4(0.38f, 0.43f, 0.51f, 0.94f) : new Vector4(0.06f, 0.07f, 0.10f, 0.90f)), 4f);

                    var wrap = GetOrLoadThumb(file)?.GetWrapOrDefault();
                    if (wrap != null)
                    {
                        dl.AddImageRounded(wrap.Handle, imgMin, imgMax, Vector2.Zero, Vector2.One, 0xFFFFFFFFu, 4f);
                    }
                    else
                    {
                        Vector2 loadSz = ImGui.CalcTextSize("...");
                        dl.AddText(new Vector2(imgMin.X + (imgMax.X - imgMin.X - loadSz.X) * 0.5f, imgMin.Y + (imgMax.Y - imgMin.Y - loadSz.Y) * 0.5f),
                            0x88FFFFFFu, "...");
                    }

                    // Truncate label cleanly to fit tile width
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
                    dl.AddText(new Vector2(p0.X + (cardW - tsz.X) * 0.5f, imgMax.Y + 3f), tCol, shortLabel);

                    if (hovered)
                    {
                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted(label);
                        if (wrap != null)
                        {
                            float aspect = wrap.Height > 0 ? (float)wrap.Width / wrap.Height : 1.777f;
                            float prevW = aspect >= 1f ? 260f : 180f;
                            float prevH = Math.Clamp(prevW / MathF.Max(aspect, 0.25f), 80f, 260f);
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

    private static StudioIconButtons.ToggleVisualState GetVisualState(bool enabled, bool gposeOnly, bool inGpose)
    {
        if (!enabled) return StudioIconButtons.ToggleVisualState.Off;
        return (!gposeOnly || inGpose) ? StudioIconButtons.ToggleVisualState.Active : StudioIconButtons.ToggleVisualState.Standby;
    }

    private static bool SliderGlassReset(
        string label,
        ref float val,
        float min,
        float max,
        string fmt,
        float defaultVal,
        ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = StudioTheme.SliderFloatGlass(label, ref val, min, max, fmt, null, flags);
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            val = Math.Clamp(defaultVal, min, max);
            changed = true;
        }
        return changed;
    }

    public void DrawWorkspace(
        StageDepthState stageState,
        ShaderConnectionStatus stageStatus,
        StageDepthBridgeIpc? stageIpc,
        Action enableStageShader,
        ParticlesState particlesState,
        ShaderConnectionStatus particlesStatus,
        Action enableParticlesShader,
        CameraViewfinderOverlay viewfinder,
        StickerOverlay stickers,
        VerticalPreviewerOverlay verticalPreviewer,
        ShaderConnectionStatus vertPrevStatus,
        Action enableVertPrevShader,
        uint bridgeVersion,
        string reshadeBasePath,
        StudioConfig cfg,
        Action saveConfig,
        SharedCameraTracker cam,
        bool inGpose,
        Action openSettings,
        Action<Vector2>? drawPopoutTool = null,
        Action<Vector2>? drawCompareTool = null)
    {
        DrawStickyHeader(
            stageState, stageStatus, enableStageShader,
            particlesState, particlesStatus, enableParticlesShader,
            vertPrevStatus, enableVertPrevShader,
            cfg, saveConfig, inGpose, drawPopoutTool, drawCompareTool);

        if (StudioTheme.BeginScrollChild("##StageWorkspaceScroll", Vector2.Zero))
        {
            Action recordUndo = () => _history.PushSnapshot(stageState, particlesState, cfg);
            switch (_activeSubTab)
            {
                case 0:
                    DrawStageDepthTab(stageState, stageStatus, stageIpc, enableStageShader, cam, inGpose, openSettings);
                    break;
                case 1:
                    DrawParticlesTab(particlesState, particlesStatus, enableParticlesShader, cam, inGpose, openSettings);
                    break;
                case 2:
                    viewfinder.DrawControls(cfg, saveConfig, inGpose, reshadeBasePath, compactPopup: false);
                    break;
                case 3:
                    stickers.DrawControls(cfg, saveConfig, inGpose, recordUndo);
                    break;
                case 4:
                    verticalPreviewer.DrawControls(cfg, saveConfig, reshadeBasePath, cam, vertPrevStatus, bridgeVersion, enableVertPrevShader, openSettings, compact: false);
                    break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(
        StageDepthState stageState,
        ShaderConnectionStatus stageStatus,
        Action enableStageShader,
        ParticlesState particlesState,
        ShaderConnectionStatus particlesStatus,
        Action enableParticlesShader,
        ShaderConnectionStatus vertPrevStatus,
        Action enableVertPrevShader,
        StudioConfig cfg,
        Action saveConfig,
        bool inGpose,
        Action<Vector2>? drawPopoutTool,
        Action<Vector2>? drawCompareTool)
    {
        var sdState  = GetVisualState(stageState.Enabled, stageState.GposeOnly, inGpose);
        var ptState  = GetVisualState(particlesState.Enabled, particlesState.GposeOnly, inGpose);
        var vfState  = GetVisualState(cfg.ViewfinderEnabled, cfg.ViewfinderGposeOnly, inGpose);
        var stkState = GetVisualState(cfg.StickersEnabled, cfg.StickersGposeOnly, inGpose);
        var vpState  = GetVisualState(cfg.VerticalPreviewEnabled, cfg.VerticalPreviewGposeOnly, inGpose);

        // Row 1: 5 Vector Module Toggles (40x34 matching Lighting & Color) + Active-Tab GPose Guard
        Vector2 togSize = new(40f, 34f);
        float row1Y = ImGui.GetCursorPosY();
        float centerOffsetY = MathF.Max(0f, (togSize.Y - ImGui.GetFrameHeight()) * 0.5f);

        string sdTip = sdState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Stage Depth: ON (LIVE)\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "Stage Depth: STANDBY (GPose Only)\nEnter /gpose to render backdrops.",
            _                                           => "Stage Depth: OFF\nClick to enable Virtual Studio Backdrops.",
        };
        if (StudioIconButtons.DrawStageDepthToggleButton("##stg_hdr_sd", sdState, togSize, sdTip))
        {
            _history.PushSnapshot(stageState, particlesState, cfg);
            stageState.Enabled = !stageState.Enabled;
            if (stageState.Enabled && stageStatus == ShaderConnectionStatus.ShaderDisabled)
                enableStageShader();
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(row1Y);
        string ptTip = ptState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "3D Particles: ON (LIVE)\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "3D Particles: STANDBY (GPose Only)\nEnter /gpose to render particles.",
            _                                           => "3D Particles: OFF\nClick to enable 3D Studio Particles.",
        };
        if (StudioIconButtons.DrawParticlesToggleButton("##stg_hdr_pt", ptState, togSize, ptTip))
        {
            _history.PushSnapshot(stageState, particlesState, cfg);
            particlesState.Enabled = !particlesState.Enabled;
            if (particlesState.Enabled && particlesStatus == ShaderConnectionStatus.ShaderDisabled)
                enableParticlesShader();
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(row1Y);
        string vfTip = vfState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Frame Overlay: ON (LIVE)\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "Frame Overlay: STANDBY (GPose Only)\nEnter /gpose to show Overlay.",
            _                                           => "Frame Overlay: OFF\nClick to enable live camera / broadcast overlay.",
        };
        if (StudioIconButtons.DrawViewfinderToggleButton("##stg_hdr_vf", vfState, togSize, vfTip))
        {
            _history.PushSnapshot(stageState, particlesState, cfg);
            cfg.ViewfinderEnabled = !cfg.ViewfinderEnabled;
            saveConfig();
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(row1Y);
        string stkTip = stkState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => $"Stickers & Layers: ON ({cfg.StickerLayers?.Count ?? 0} layers)\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "Stickers & Layers: STANDBY (GPose Only)\nEnter /gpose to show sticker layers.",
            _                                           => "Stickers & Layers: OFF\nClick to enable multi-layer PNG stickers.",
        };
        if (StudioIconButtons.DrawStickersToggleButton("##stg_hdr_stk", stkState, togSize, stkTip))
        {
            _history.PushSnapshot(stageState, particlesState, cfg);
            cfg.StickersEnabled = !cfg.StickersEnabled;
            saveConfig();
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(row1Y);
        string vpTip = vpState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Vertical Preview: ON (LIVE)\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "Vertical Preview: STANDBY (GPose Only)\nEnter /gpose for upright Vertical Preview.",
            _                                           => "Vertical Preview: OFF\nClick to enable 90 deg Vertical Previewer.",
        };
        if (StudioIconButtons.DrawVerticalToggleButton("##stg_hdr_vp", vpState, togSize, vpTip))
        {
            _history.PushSnapshot(stageState, particlesState, cfg);
            cfg.VerticalPreviewEnabled = !cfg.VerticalPreviewEnabled;
            if (cfg.VerticalPreviewEnabled && vertPrevStatus == ShaderConnectionStatus.ShaderDisabled)
                enableVertPrevShader();
            saveConfig();
        }

        // Contextual GPose-Only guard for the active sub-tab + consistent right-aligned Status Badge
        float ctrlY = row1Y + centerOffsetY;
        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        switch (_activeSubTab)
        {
            case 0:
                bool sdGp = stageState.GposeOnly;
                if (ImGui.Checkbox("GPose Only##stg_hdr_gp_sd", ref sdGp))
                {
                    _history.PushSnapshot(stageState, particlesState, cfg);
                    stageState.GposeOnly = sdGp;
                }
                break;
            case 1:
                bool ptGp = particlesState.GposeOnly;
                if (ImGui.Checkbox("GPose Only##stg_hdr_gp_pt", ref ptGp))
                {
                    _history.PushSnapshot(stageState, particlesState, cfg);
                    particlesState.GposeOnly = ptGp;
                }
                break;
            case 2:
                bool vfGp = cfg.ViewfinderGposeOnly;
                if (ImGui.Checkbox("GPose Only##stg_hdr_gp_vf", ref vfGp))
                {
                    _history.PushSnapshot(stageState, particlesState, cfg);
                    cfg.ViewfinderGposeOnly = vfGp;
                    saveConfig();
                }
                break;
            case 3:
                bool stkGp = cfg.StickersGposeOnly;
                if (ImGui.Checkbox("GPose Only##stg_hdr_gp_stk", ref stkGp))
                {
                    _history.PushSnapshot(stageState, particlesState, cfg);
                    cfg.StickersGposeOnly = stkGp;
                    saveConfig();
                }
                break;
            case 4:
                bool vpGp = cfg.VerticalPreviewGposeOnly;
                if (ImGui.Checkbox("GPose Only##stg_hdr_gp_vp", ref vpGp))
                {
                    _history.PushSnapshot(stageState, particlesState, cfg);
                    cfg.VerticalPreviewGposeOnly = vpGp;
                    saveConfig();
                }
                break;
        }

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        bool anyStageActive = sdState  == StudioIconButtons.ToggleVisualState.Active
                           || ptState  == StudioIconButtons.ToggleVisualState.Active
                           || vfState  == StudioIconButtons.ToggleVisualState.Active
                           || stkState == StudioIconButtons.ToggleVisualState.Active
                           || vpState  == StudioIconButtons.ToggleVisualState.Active;
        bool anyStageStandby = sdState  == StudioIconButtons.ToggleVisualState.Standby
                            || ptState  == StudioIconButtons.ToggleVisualState.Standby
                            || vfState  == StudioIconButtons.ToggleVisualState.Standby
                            || stkState == StudioIconButtons.ToggleVisualState.Standby
                            || vpState  == StudioIconButtons.ToggleVisualState.Standby;
        string stageStatusText;
        Vector4? stageStatusCol;
        if (anyStageActive)
        {
            stageStatusText = inGpose ? "LIVE (GPose)" : "LIVE";
            stageStatusCol = StudioTheme.StatusGreen;
        }
        else if (anyStageStandby)
        {
            stageStatusText = "STANDBY";
            stageStatusCol = StudioTheme.StatusAmber;
        }
        else
        {
            stageStatusText = "OFF";
            stageStatusCol = null;
        }
        float badgeTargetX = ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(stageStatusText).X;
        if (badgeTargetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(badgeTargetX);
        if (stageStatusCol.HasValue)
            ImGui.TextColored(stageStatusCol.Value, stageStatusText);
        else
            ImGui.TextDisabled(stageStatusText);

        ImGui.SetCursorPosY(row1Y + togSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Toolbar (Left: Undo / Redo, Right: Eye + Pop-Out + Reset Active Tab) — exact 28x24 match with Lighting & Color
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##stg_tb_undo", _history.CanUndo, toolSize,
            _history.CanUndo ? $"Undo ({_history.UndoCount} step{(_history.UndoCount == 1 ? "" : "s")})" : "Undo (no history yet)"))
        {
            if (_history.Undo(stageState, particlesState, cfg))
                saveConfig();
        }
        ImGui.SameLine(0, 4);
        ImGui.SetCursorPosY(row2Y);
        if (StudioIconButtons.DrawToolRedoButton("##stg_tb_redo", _history.CanRedo, toolSize,
            _history.CanRedo ? $"Redo ({_history.RedoCount} step{(_history.RedoCount == 1 ? "" : "s")})" : "Redo (nothing to redo)"))
        {
            if (_history.Redo(stageState, particlesState, cfg))
                saveConfig();
        }

        // Far-right: [Eye] [Popout] [Reset] — always locked to the exact same rightmost 3 slots as Lighting & Color!
        int rightCount = (drawCompareTool != null ? 1 : 0) + (drawPopoutTool != null ? 1 : 0) + 1;
        {
            float rightBlockW = rightCount * toolSize.X + (rightCount - 1) * 4f;
            float curRightX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - rightBlockW);
            if (drawCompareTool != null)
            {
                ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
                drawCompareTool(toolSize);
                curRightX += toolSize.X + 4f;
            }
            if (drawPopoutTool != null)
            {
                ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
                drawPopoutTool(toolSize);
                curRightX += toolSize.X + 4f;
            }

            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            string resetTip = _activeSubTab switch
            {
                0 => "Reset Stage Depth settings to defaults",
                1 => "Reset 3D Particles settings to current style defaults",
                2 => "Reset Frame Overlay settings to defaults",
                3 => "Clear all Sticker layers",
                _ => "Reset Vertical Previewer settings to defaults",
            };
            if (StudioIconButtons.DrawToolResetButton("##stg_hdr_reset", toolSize, resetTip))
            {
                _history.PushSnapshot(stageState, particlesState, cfg);
                switch (_activeSubTab)
                {
                    case 0:
                        stageState.ResetDefaults();
                        break;
                    case 1:
                        particlesState.ApplyPresetForType(particlesState.ParticleType);
                        break;
                    case 2:
                        cfg.ViewfinderStyle = 0;
                        cfg.ViewfinderMode = 0;
                        cfg.ViewfinderOpacity = 0.88f;
                        cfg.ViewfinderScale = 1.00f;
                        cfg.ViewfinderShowGrid = true;
                        cfg.ViewfinderShowHorizon = true;
                        cfg.ViewfinderShowTelemetry = true;
                        cfg.ViewfinderShowDateStamp = false;
                        cfg.ViewfinderCinemaMatte = false;
                        cfg.ViewfinderCustomCameraLabel = string.Empty;
                        saveConfig();
                        break;
                    case 3:
                        cfg.StickerLayers?.Clear();
                        saveConfig();
                        break;
                    default:
                        cfg.VerticalPreviewRotationMode = 0;
                        cfg.VerticalPreviewAspectMode = 0;
                        cfg.VerticalPreviewScale = 0.90f;
                        cfg.VerticalPreviewMaskOpacity = 0.72f;
                        cfg.VerticalPreviewBorderOpacity = 0.45f;
                        cfg.VerticalPreviewOffsetX = 0.0f;
                        cfg.VerticalPreviewGuideMode = 0;
                        saveConfig();
                        break;
                }
            }
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Compact Active Module Summary + Separator (aligned identically to Lighting & Color)
        int activeCount =
            (sdState == StudioIconButtons.ToggleVisualState.Active ? 1 : 0) +
            (ptState == StudioIconButtons.ToggleVisualState.Active ? 1 : 0) +
            (vfState == StudioIconButtons.ToggleVisualState.Active ? 1 : 0) +
            (stkState == StudioIconButtons.ToggleVisualState.Active ? 1 : 0) +
            (vpState == StudioIconButtons.ToggleVisualState.Active ? 1 : 0);
        ImGui.TextDisabled($"Tab: {SubTabNames[_activeSubTab]}  |  Active Stage Modules: {activeCount}/5");
        ImGui.Separator();

        // Row 4: 5-Icon Vector Tab Bar
        _activeSubTab = StudioIconButtons.DrawStageTabBar(_activeSubTab);
        ImGui.Spacing();
    }

    private void DrawStageDepthTab(
        StageDepthState s,
        ShaderConnectionStatus status,
        StageDepthBridgeIpc? ipc,
        Action enableShader,
        SharedCameraTracker cam,
        bool inGpose,
        Action openSettings)
    {
        var hdrViolet = StudioTheme.AccentStage;
        var hdrCyan   = new Vector4(0.38f, 0.88f, 1.00f, 1f);

        // Live Shader / Texture Status Banner
        if (status == ShaderConnectionStatus.BridgeNotInstalled)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Bridge Channel 7 not connected. Restart FFXIV once to load LumiaStudioBridge.addon64.");
        }
        else if (status == ShaderConnectionStatus.ShaderNotInstalled)
        {
            ImGui.TextColored(StudioTheme.StatusRed, "Lumia_StageDepth.fx not installed yet.");
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Open Shader Installer##sd_inst"))
                openSettings();
        }
        else if (status == ShaderConnectionStatus.ShaderDisabled)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Lumia_StageDepth.fx is disabled in ReShade.");
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("1-Click Enable##sd_ena"))
                enableShader();
        }
        else if (s.Enabled && s.GposeOnly && !inGpose)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Standby: enter /gpose to activate Stage Depth.");
        }
        else if (s.Enabled && s.BackdropMode == 0 && ipc != null && ipc.TexWidth > 0)
        {
            ImGui.TextColored(StudioTheme.StatusGreen, $"Live GPU Backdrop: {Path.GetFileName(s.SelectedImagePath)} ({ipc.TexWidth}x{ipc.TexHeight})");
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        // 1. Backdrop Source & 10 Curated Presets
        if (StudioTheme.GlassCollapsingHeader("Backdrop Source & Studio Presets", hdrViolet, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            int mode = s.BackdropMode;
            if (ImGui.Combo("Backdrop Type##sd_mode", ref mode, BackdropModeLabels, BackdropModeLabels.Length))
                s.BackdropMode = mode;

            if (s.BackdropMode == 0)
            {
                ImGui.Spacing();
                if (ImGui.SmallButton("Refresh List##sd_ref"))
                {
                    s.RefreshBackdropList();
                    ClearThumbCache();
                }
                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Open StageBackdrops Folder##sd_dir"))
                    SafeShellHelper.TryOpenDirectory(s.BackdropDirectory, createIfMissing: true, out _);

                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
                ImGui.TextWrapped("Drop any .png / .jpg / .bmp into StageBackdrops — instant GPU swap, hover for preview!");
                ImGui.PopStyleColor();

                DrawThumbnailGrid(
                    s.AvailableImages,
                    s.SelectedImagePath,
                    "sd_img",
                    tileW: 112f,
                    tileH: 64f,
                    childHeight: 196f,
                    accent: hdrViolet,
                    onSelect: file =>
                    {
                        s.SelectImage(file);
                        if (!s.Enabled)
                        {
                            s.Enabled = true;
                            if (status == ShaderConnectionStatus.ShaderDisabled)
                                enableShader();
                        }
                    });
            }
            else
            {
                ImGui.Spacing();
                ImGui.TextDisabled("Quick Studio Cyclorama Swatches:");
                for (int i = 0; i < StudioSwatches.Length; i++)
                {
                    if (i > 0 && i != 3) ImGui.SameLine(0, 6);
                    var (name, col) = StudioSwatches[i];
                    if (ImGui.ColorButton($"##sd_sw_{i}", new Vector4(col.X, col.Y, col.Z, 1f), ImGuiColorEditFlags.None, new Vector2(20, 20)))
                        s.SolidColor = col;
                    ImGui.SameLine(0, 4);
                    if (ImGui.SmallButton($"{name}##sd_swb_{i}"))
                        s.SolidColor = col;
                }

                ImGui.Spacing();
                Vector3 colVal = s.SolidColor;
                if (ImGui.ColorEdit3("Studio Color##sd_col", ref colVal))
                    s.SolidColor = colVal;

                float grad = s.SolidGradient;
                if (SliderGlassReset("Studio Spotlight Gradient##sd_grad", ref grad, 0f, 1f, "%.2f", 0.35f))
                    s.SolidGradient = grad;
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 2. Depth Cutout & Masking
        if (StudioTheme.GlassCollapsingHeader("Depth Plane & Edge Masking", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            if (ImGui.Button("Auto-Snap Behind Subject##sd_snap"))
                s.SnapDepthBehindSubject(cam);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reads your character's live 3D distance and places the Stage Depth plane neatly right behind them.");

            ImGui.SameLine(0, 10);
            bool dbg = s.DebugMask;
            if (ImGui.Checkbox("Preview Depth Mask##sd_dbg", ref dbg))
                s.DebugMask = dbg;

            ImGui.SameLine(0, 10);
            bool inv = s.InvertMask;
            if (ImGui.Checkbox("Foreground (Invert)##sd_inv", ref inv))
                s.InvertMask = inv;

            float dp = s.DepthPlane;
            if (SliderGlassReset("Depth Distance##sd_dp", ref dp, 0.0002f, 0.5000f, "%.4f", 0.045f, ImGuiSliderFlags.Logarithmic))
                s.DepthPlane = Math.Clamp(dp, 0.0002f, 0.99f);

            float fe = s.DepthFeather;
            if (SliderGlassReset("Edge Feather##sd_fe", ref fe, 0.0002f, 0.0500f, "%.4f", 0.004f, ImGuiSliderFlags.Logarithmic))
                s.DepthFeather = Math.Clamp(fe, 0.00015f, 0.25f);

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 3. Backdrop Bokeh & Edge Light Wrap (Opsi 1 — Preset Pills + 4 Sliders + Rim Preview)
        if (StudioTheme.GlassCollapsingHeader("Backdrop Bokeh & Light Wrap", hdrViolet, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            float availW = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
            const float gap = 5f;
            float pillW = MathF.Max(46f, MathF.Floor((availW - gap * 3f) / 4f));
            string[] presetNames = ["Off", "Soft", "Rim", "Dreamy"];
            string[] presetTips =
            [
                "Off — Crisp unblurred backdrop with no silhouette light wrap.",
                "Soft — Subtle studio background blur (2.2 px) & gentle light wrap around hair.",
                "Rim — Portrait f/2.0 bokeh (3.8 px) with warm backdrop spill along shoulders & hair.",
                "Dreamy — Creamy f/1.4 Vogel-disc bokeh (7.5 px), highlight orbs & wide atmospheric rim wrap.",
            ];
            (float blur, float pop, float wrap, float rad)[] presetVals =
            [
                (0.0f, 0.35f, 0.00f, 0.35f),
                (2.2f, 0.30f, 0.28f, 0.31f),
                (3.8f, 0.55f, 0.48f, 0.42f),
                (7.5f, 0.85f, 0.65f, 0.69f),
            ];

            int activePreset = -1;
            if (s.BlurRadius <= 0.05f && s.LightWrapStrength <= 0.005f)
            {
                activePreset = 0;
            }
            else
            {
                for (int i = 1; i < presetVals.Length; i++)
                {
                    var pv = presetVals[i];
                    if (MathF.Abs(s.BlurRadius - pv.blur) < 0.25f &&
                        MathF.Abs(s.LightWrapStrength - pv.wrap) < 0.04f &&
                        MathF.Abs(s.BokehHighlight - pv.pop) < 0.06f)
                    {
                        activePreset = i;
                        break;
                    }
                }
            }

            for (int i = 0; i < presetNames.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                bool isActive = (activePreset == i);
                Vector4 pillAccent = i >= 2 ? new Vector4(0.96f, 0.72f, 0.34f, 1f) : hdrViolet;
                if (StudioTheme.DrawOptionPill($"##sd_bw_p_{i}", presetNames[i], new Vector2(pillW, 24f), isActive, pillAccent, presetTips[i]))
                {
                    var pv = presetVals[i];
                    s.BlurRadius = pv.blur;
                    s.BokehHighlight = pv.pop;
                    s.LightWrapStrength = pv.wrap;
                    s.LightWrapRadius = pv.rad;
                    if (i == 0)
                        s.ShowLightWrapPreview = false;
                }
            }

            ImGui.Spacing();

            float blur = s.BlurRadius;
            if (SliderGlassReset("Bokeh Blur##sd_blur", ref blur, 0f, 10f, "%.1f px", 0.0f))
                s.BlurRadius = blur;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("20-tap circular Vogel-disc optical bokeh blur on custom backdrop images.");

            ImGui.BeginDisabled(s.BackdropMode != 0 || s.BlurRadius <= 0.05f);
            float pop = s.BokehHighlight;
            if (SliderGlassReset("Highlight Pop##sd_bpop", ref pop, 0f, 1f, "%.2f", 0.35f))
                s.BokehHighlight = pop;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Boosts bright lights & specular highlights into creamy bokeh orbs.");
            ImGui.EndDisabled();

            float wrapStr = s.LightWrapStrength;
            if (SliderGlassReset("Edge Light Wrap##sd_wrap", ref wrapStr, 0f, 1f, "%.2f", 0.0f))
                s.LightWrapStrength = wrapStr;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Wraps soft backdrop color around character hair, ears & shoulders to remove cutout edges.");

            ImGui.BeginDisabled(s.LightWrapStrength <= 0.005f && !s.ShowLightWrapPreview);
            float wrapPx = 2f + Math.Clamp(s.LightWrapRadius, 0f, 1f) * 26f;
            if (SliderGlassReset("Wrap Width##sd_wrad", ref wrapPx, 2f, 28f, "%.0f px", 11.1f))
                s.LightWrapRadius = Math.Clamp((wrapPx - 2f) / 26f, 0f, 1f);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("How far backdrop light spills inward across the foreground silhouette (1080p-normalized).");
            ImGui.EndDisabled();

            bool showWrap = s.ShowLightWrapPreview;
            if (ImGui.Checkbox("Show Wrap Rim##sd_wdbg", ref showWrap))
                s.ShowLightWrapPreview = showWrap;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Highlights the Edge Light Wrap zone in amber-gold while tuning Wrap Width.");

            ImGui.SameLine(0f, 12f);
            if (ImGui.SmallButton("Reset##sd_bw_rst"))
            {
                s.BlurRadius = 0.0f;
                s.BokehHighlight = 0.35f;
                s.LightWrapStrength = 0.0f;
                s.LightWrapRadius = 0.35f;
                s.ShowLightWrapPreview = false;
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 4. Transform & Compositing
        if (StudioTheme.GlassCollapsingHeader("Transform & Compositing", hdrViolet, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            int fit = s.FitMode;
            if (ImGui.Combo("Fit Mode##sd_fit", ref fit, FitModeLabels, FitModeLabels.Length))
                s.FitMode = fit;

            int blend = s.BlendMode;
            if (ImGui.Combo("Blend Mode##sd_blend", ref blend, BlendModeLabels, BlendModeLabels.Length))
                s.BlendMode = blend;

            float op = s.Opacity;
            if (SliderGlassReset("Opacity##sd_op", ref op, 0f, 1f, "%.2f", 1.0f))
                s.Opacity = op;

            float exp = s.Exposure;
            if (SliderGlassReset("Backdrop Exposure##sd_exp", ref exp, -2.0f, 2.0f, "%+.2f EV", 0.0f))
                s.Exposure = exp;

            float vig = s.Vignette;
            if (SliderGlassReset("Edge Vignette##sd_vig", ref vig, 0f, 1f, "%.2f", 0.18f))
                s.Vignette = vig;

            if (s.BackdropMode == 0)
            {
                ImGui.Spacing();
                float sc = s.Scale;
                if (SliderGlassReset("Scale##sd_sc", ref sc, 0.25f, 3.0f, "%.2fx", 1.0f))
                    s.Scale = sc;

                float ox = s.OffsetX;
                if (SliderGlassReset("Offset X##sd_ox", ref ox, -1f, 1f, "%.2f", 0.0f))
                    s.OffsetX = ox;

                float oy = s.OffsetY;
                if (SliderGlassReset("Offset Y##sd_oy", ref oy, -1f, 1f, "%.2f", 0.0f))
                    s.OffsetY = oy;

                float rot = s.RotationDeg;
                if (SliderGlassReset("Rotation##sd_rot", ref rot, -180f, 180f, "%.1f deg", 0.0f))
                    s.RotationDeg = rot;

                bool followVert = s.FollowVerticalRoll;
                if (ImGui.Checkbox("Auto-Rotate Backdrop with Camera Roll##sd_fvr", ref followVert))
                    s.FollowVerticalRoll = followVert;
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        ImGui.PopItemWidth();
    }

    private void DrawParticlesTab(
        ParticlesState p,
        ShaderConnectionStatus status,
        Action enableShader,
        SharedCameraTracker cam,
        bool inGpose,
        Action openSettings)
    {
        var hdrViolet = StudioTheme.AccentStage;
        var hdrCyan   = new Vector4(0.38f, 0.88f, 1.00f, 1f);

        // Status banner
        if (status == ShaderConnectionStatus.BridgeNotInstalled)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Bridge Channel 9 not connected. Restart FFXIV once to load LumiaStudioBridge.addon64.");
        }
        else if (status == ShaderConnectionStatus.ShaderNotInstalled)
        {
            ImGui.TextColored(StudioTheme.StatusRed, "Lumia_Particles.fx not installed yet.");
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Open Shader Installer##pt_inst"))
                openSettings();
        }
        else if (status == ShaderConnectionStatus.ShaderDisabled)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Lumia_Particles.fx is disabled in ReShade.");
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("1-Click Enable##pt_ena"))
                enableShader();
        }
        else if (p.Enabled && p.GposeOnly && !inGpose)
        {
            ImGui.TextColored(StudioTheme.StatusAmber, "Standby: enter /gpose to activate 3D Particles.");
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        // 1. Particle Type & Look (Custom PNG Sprite or Procedural)
        if (StudioTheme.GlassCollapsingHeader("Particle Source & Appearance", hdrViolet, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            int srcMode = p.UsePngSprite ? 0 : 1;
            string[] srcModes = ["Custom PNG Sprite (Optical DoF Bokeh)", "Procedural GPU Shapes"];
            if (ImGui.Combo("Particle Source##pt_src", ref srcMode, srcModes, srcModes.Length))
                p.UsePngSprite = (srcMode == 0);

            if (p.UsePngSprite)
            {
                ImGui.Spacing();
                if (ImGui.SmallButton("Refresh Sprites##pt_ref"))
                {
                    p.RefreshSpriteList();
                    ClearThumbCache();
                }
                ImGui.SameLine(0, 6);
                if (ImGui.SmallButton("Open ParticleSprites Folder##pt_dir"))
                    SafeShellHelper.TryOpenDirectory(p.SpriteDirectory, createIfMissing: true, out _);

                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextMuted);
                ImGui.TextWrapped("Drop any transparent .png into ParticleSprites — instant GPU swap, hover for preview!");
                ImGui.PopStyleColor();

                DrawThumbnailGrid(
                    p.AvailableSprites,
                    p.SelectedSpritePath,
                    "pt_sp",
                    tileW: 78f,
                    tileH: 78f,
                    childHeight: 158f,
                    accent: hdrViolet,
                    onSelect: file =>
                    {
                        p.SelectSprite(file);
                        if (!p.Enabled)
                        {
                            p.Enabled = true;
                            if (status == ShaderConnectionStatus.ShaderDisabled)
                                enableShader();
                        }
                    });
                ImGui.Spacing();
            }
            else
            {
                int pType = Math.Clamp(p.ParticleType, 0, ParticlesState.TypeNames.Length - 1);
                if (ImGui.Combo("Particle Style##pt_type", ref pType, ParticlesState.TypeNames, ParticlesState.TypeNames.Length))
                {
                    p.ApplyPresetForType(pType);
                    if (!p.Enabled)
                    {
                        p.Enabled = true;
                        if (status == ShaderConnectionStatus.ShaderDisabled)
                            enableShader();
                    }
                }
            }

            float density = p.Density;
            if (SliderGlassReset("Density / Amount##pt_den", ref density, 0.05f, 1.00f, "%.2f", 0.56f))
                p.Density = density;

            float size = p.Size;
            if (SliderGlassReset("Particle Size##pt_sz", ref size, 0.30f, 2.50f, "%.2fx", 1.05f))
                p.Size = size;

            float opacity = p.Opacity;
            if (SliderGlassReset("Opacity##pt_op", ref opacity, 0.05f, 1.00f, "%.2f", 0.92f))
                p.Opacity = opacity;

            float glow = p.Glow;
            if (SliderGlassReset("Luminous Glow##pt_glw", ref glow, 0.00f, 2.20f, "%.2f", 0.20f))
                p.Glow = glow;

            bool add = p.AdditiveBlend;
            if (ImGui.Checkbox("Additive Light Blend (Glowing Embers / Sparkles)##pt_add", ref add))
                p.AdditiveBlend = add;

            Vector3 tint = p.TintColor;
            if (ImGui.ColorEdit3("Color Tint##pt_col", ref tint))
                p.TintColor = tint;

            float colVar = p.ColorVariation;
            if (SliderGlassReset("Color Variation##pt_cvar", ref colVar, 0.00f, 1.00f, "%.2f", 0.45f))
                p.ColorVariation = colVar;

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 2. Motion, Wind & GPose Time Freeze
        if (StudioTheme.GlassCollapsingHeader("Motion, Wind & GPose Time Freeze", hdrCyan, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            bool freeze = p.FreezeTime;
            if (ImGui.Checkbox("Freeze Motion (Pause for GPose Shot)##pt_frz", ref freeze))
                p.SetFreeze(freeze);

            if (p.FreezeTime)
            {
                float fTime = p.FrozenTimeSec;
                if (SliderGlassReset("Scrub Particle Frame##pt_scrub", ref fTime, 0f, 60f, "%.2f s", 12.0f))
                    p.FrozenTimeSec = fTime;
            }
            else
            {
                float speed = p.Speed;
                if (SliderGlassReset("Motion Speed##pt_spd", ref speed, 0.0f, 3.0f, "%.2fx", 0.80f))
                    p.Speed = speed;
            }

            float wind = p.WindX;
            if (SliderGlassReset("Wind Drift##pt_wnd", ref wind, -1.5f, 1.5f, "%+.2f", 0.25f))
                p.WindX = wind;

            float seed = p.SeedOffset;
            if (SliderGlassReset("Pattern Seed Offset##pt_seed", ref seed, -25f, 25f, "%.2f", 0.0f))
                p.SeedOffset = seed;

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 3. 3D Depth Occlusion & Optical DoF Bokeh
        if (StudioTheme.GlassCollapsingHeader("3D Depth Occlusion & Optical DoF Bokeh", hdrViolet, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            bool occ = p.DepthOcclude;
            if (ImGui.Checkbox("3D Depth Occlusion (Pass Behind Character)##pt_occ", ref occ))
                p.DepthOcclude = occ;

            ImGui.SameLine(0, 10);
            if (ImGui.SmallButton("Snap Around Subject##pt_snap"))
                p.SnapDepthAroundSubject(cam);

            bool syncDof = p.SyncWithOpticsDof;
            if (ImGui.Checkbox("Auto-Sync Bokeh with Optics DoF Lens (f-stop & Eye-AF)##pt_sdof", ref syncDof))
                p.SyncWithOpticsDof = syncDof;

            if (p.DepthOcclude)
            {
                float dNear = p.DepthNear;
                if (SliderGlassReset("Front Layer Depth##pt_dn", ref dNear, 0.0002f, 0.1000f, "%.4f", 0.0012f, ImGuiSliderFlags.Logarithmic))
                    p.DepthNear = Math.Clamp(dNear, 0.0002f, p.DepthFar - 0.005f);

                float dFar = p.DepthFar;
                if (SliderGlassReset("Back Layer Depth##pt_df", ref dFar, 0.0050f, 0.6000f, "%.4f", 0.0140f, ImGuiSliderFlags.Logarithmic))
                    p.DepthFar = Math.Clamp(dFar, p.DepthNear + 0.005f, 0.99f);

                float dSoft = p.DepthSoftness;
                if (SliderGlassReset("Occlusion Edge Softness##pt_ds", ref dSoft, 0.00005f, 0.0020f, "%.5f", 0.00018f, ImGuiSliderFlags.Logarithmic))
                    p.DepthSoftness = Math.Clamp(dSoft, 0.00005f, 0.02f);
            }

            float bokeh = p.ForegroundBokeh;
            if (SliderGlassReset("Foreground Lens Bokeh##pt_bkh", ref bokeh, 0.0f, 1.0f, "%.2f", 0.85f))
                p.ForegroundBokeh = bokeh;

            float bgBokeh = p.BackgroundBokeh;
            if (SliderGlassReset("Background Lens Bokeh##pt_bgbkh", ref bgBokeh, 0.0f, 1.0f, "%.2f", 0.65f))
                p.BackgroundBokeh = bgBokeh;

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        ImGui.PopItemWidth();
    }
}
