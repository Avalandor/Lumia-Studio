using System.Numerics;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

namespace LumiaStudio.UI;

public enum PresetProfileKind
{
    FullScene,
    Color,
    Lighting,
}

/// <summary>
/// Floating "View Preset Profile" inspector window (Opsi 2 — Compact Zebra Table) styled
/// identically to Lumia Studio's frosted-glass chrome via StudioTheme.Push + DrawWindowGlassChrome.
/// Parses the JSON once on Open(...) so Draw() has zero disk I/O overhead.
/// </summary>
public sealed class PresetProfileWindow
{
    private static readonly string[] ViewfinderStyles =
        ["Mirrorless", "Rangefinder", "Cinema", "Retro 35mm", "iPhone Camera", "Android Pro", "Instagram Live", "TikTok Live", "YouTube Live", "Twitch", "Instagram Reels", "TikTok FYP"];

    private static readonly string[] ViewfinderModes =
        ["Photo", "Video (REC)", "Broadcast (LIVE)"];

    private static readonly string[] TonemapNames =
        ["None", "AgX Filmic", "ACES Filmic", "Neutral Roll-Off", "Soft Film Print"];

    private static readonly string[] LightTypeNames =
        ["Softbox", "Spotlight", "Point", "Directional", "Tube", "Ring", "Spline", "Plane", "IES", "Spiral", "Sphere"];

    private static readonly string[] ParticleTypeNames =
        ["Sakura Petals", "Snowflakes", "Dust Motes", "Fireflies", "Autumn Leaves", "Dreamy Rain"];

    private bool _open = false;
    private PresetProfileKind _kind = PresetProfileKind.FullScene;
    private string _presetName = string.Empty;
    private string _groupName = string.Empty;
    private string _filePath = string.Empty;
    private long _fileSizeBytes = 0;
    private string _parseError = string.Empty;
    private Action<string>? _onLoad;

    private FullScenePresetDto? _sceneDto;
    private ColorGradingSnapshot? _colorDto;
    private StudioPresetDto? _lightDto;

    private int _zebraRow = 0;

    public bool IsOpen => _open;

    public void OpenFullScene(UserPresetEntry entry, Action<string> onLoad)
        => OpenInternal(PresetProfileKind.FullScene, entry, onLoad);

    public void OpenColor(UserPresetEntry entry, Action<string> onLoad)
        => OpenInternal(PresetProfileKind.Color, entry, onLoad);

    public void OpenLighting(UserPresetEntry entry, Action<string> onLoad)
        => OpenInternal(PresetProfileKind.Lighting, entry, onLoad);

    private void OpenInternal(PresetProfileKind kind, UserPresetEntry entry, Action<string> onLoad)
    {
        _kind = kind;
        _presetName = entry.Name;
        _groupName = string.IsNullOrEmpty(entry.Group) ? "Ungrouped" : entry.Group;
        _filePath = entry.FullPath;
        _onLoad = onLoad;
        _parseError = string.Empty;
        _sceneDto = null;
        _colorDto = null;
        _lightDto = null;
        _fileSizeBytes = 0;

        try
        {
            if (!SafeShellHelper.TryReadBoundedText(entry.FullPath, SafeShellHelper.MaxPresetJsonBytes, out string json))
            {
                _parseError = "Preset file is missing or exceeds the 2 MB safety limit.";
            }
            else
            {
                _fileSizeBytes = new FileInfo(entry.FullPath).Length;
                switch (kind)
                {
                    case PresetProfileKind.FullScene:
                        _sceneDto = JsonConvert.DeserializeObject<FullScenePresetDto>(json, FullScenePresetDto.JsonSettings);
                        if (_sceneDto == null) _parseError = "Invalid Full-Scene preset JSON.";
                        break;
                    case PresetProfileKind.Color:
                        _colorDto = JsonConvert.DeserializeObject<ColorGradingSnapshot>(json, ColorGradingSnapshot.JsonSettings);
                        if (_colorDto == null) _parseError = "Invalid Color preset JSON.";
                        break;
                    case PresetProfileKind.Lighting:
                        _lightDto = JsonConvert.DeserializeObject<StudioPresetDto>(json);
                        if (_lightDto == null) _parseError = "Invalid Lighting preset JSON.";
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            _parseError = $"Failed to read preset: {ex.Message}";
        }

        _open = true;
    }

    public void Draw(float windowBgAlpha = 0.94f)
    {
        if (!_open) return;

        int themeMode = _kind switch
        {
            PresetProfileKind.Lighting => 1,
            PresetProfileKind.Color    => 2,
            _                          => 0,
        };

        using var theme = StudioTheme.Push(themeMode, windowBgAlpha);
        ImGui.SetNextWindowSize(new Vector2(450f, 540f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(380f, 340f), new Vector2(740f, 920f));

        bool open = _open;
        if (ImGui.Begin("Preset Profile Inspector###LumiaPresetProfileWin", ref open))
        {
            StudioTheme.DrawWindowGlassChrome(themeMode);

            DrawHeaderBar();
            ImGui.Spacing();

            if (!string.IsNullOrEmpty(_parseError))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.StatusRed);
                ImGui.TextWrapped(_parseError);
                ImGui.PopStyleColor();
            }
            else if (StudioTheme.BeginScrollChild("##PresetProfileScroll", Vector2.Zero))
            {
                switch (_kind)
                {
                    case PresetProfileKind.FullScene when _sceneDto != null:
                        DrawFullSceneProfile(_sceneDto);
                        break;
                    case PresetProfileKind.Color when _colorDto != null:
                        DrawColorSection(_colorDto, enabled: true, dofEnabled: true, showStandalone: true);
                        break;
                    case PresetProfileKind.Lighting when _lightDto != null:
                        DrawLightingSection(_lightDto, enabled: true);
                        if (_lightDto.Ssgi != null)
                            DrawSsgiSection(_lightDto.Ssgi, enabled: true);
                        break;
                }
            }
            ImGui.EndChild();
        }
        ImGui.End();
        _open = open;
    }

    private void DrawHeaderBar()
    {
        (string kindLabel, Vector4 kindCol) = _kind switch
        {
            PresetProfileKind.FullScene => ("SCENE", new Vector4(0.72f, 0.78f, 0.96f, 1f)),
            PresetProfileKind.Color     => ("COLOR", new Vector4(0.32f, 0.88f, 0.96f, 1f)),
            _                           => ("LIGHT", new Vector4(1.00f, 0.78f, 0.28f, 1f)),
        };

        float availW = ImGui.GetContentRegionAvail().X;
        float startX = ImGui.GetCursorPosX();

        DrawBadge(kindLabel, kindCol);
        ImGui.SameLine(0, 7);
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, StudioTheme.UiTextPrimary);
        ImGui.TextUnformatted(_presetName);
        ImGui.PopStyleColor();

        if (_onLoad != null && string.IsNullOrEmpty(_parseError))
        {
            const float loadW = 78f;
            ImGui.SameLine();
            ImGui.SetCursorPosX(startX + MathF.Max(180f, availW - loadW));
            if (DrawGlassActionPill("Load Preset##profLoad", loadW, StudioTheme.StatusGreen))
                _onLoad(_filePath);
        }

        string meta = $"Group: {_groupName}";
        if (_fileSizeBytes > 0)
            meta += $"  ·  {(_fileSizeBytes / 1024f):0.1} KB";
        if (_kind == PresetProfileKind.FullScene && _sceneDto != null)
            meta += $"  ·  v{_sceneDto.FormatVersion}";
        ImGui.TextDisabled(meta);

        // Subtle glass hairline divider
        Vector2 p = ImGui.GetCursorScreenPos();
        var brd = StudioTheme.ActivePalette.Border;
        ImGui.GetWindowDrawList().AddLine(
            new Vector2(p.X, p.Y + 3f),
            new Vector2(p.X + availW, p.Y + 3f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(brd.X, brd.Y, brd.Z, MathF.Max(0.28f, brd.W))), 1f);
        ImGui.Dummy(new Vector2(0f, 6f));
    }

    private void DrawFullSceneProfile(FullScenePresetDto dto)
    {
        // Compact status chips at top (Opsi 2 style)
        DrawStatusChip("Light", dto.LightingEnabled, new Vector4(1.00f, 0.78f, 0.28f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("SSGI", dto.SsgiEnabled, new Vector4(0.95f, 0.65f, 0.35f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("GodRays", dto.GodRaysEnabled, new Vector4(1.00f, 0.86f, 0.42f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("Color", dto.ColorEnabled, new Vector4(0.32f, 0.88f, 0.96f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("DoF", dto.DoFEnabled, new Vector4(0.45f, 0.78f, 1.00f, 1f));

        DrawStatusChip("Stage", dto.StageDepthEnabled, new Vector4(0.68f, 0.62f, 1.00f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("Particles", dto.ParticlesEnabled, new Vector4(0.98f, 0.68f, 0.84f, 1f));
        ImGui.SameLine(0, 4);
        DrawStatusChip("Overlay", dto.Viewfinder != null && dto.ViewfinderEnabled, new Vector4(0.42f, 0.92f, 0.66f, 1f),
            notSaved: dto.Viewfinder == null);
        ImGui.SameLine(0, 4);
        DrawStatusChip("Stickers", dto.Stickers != null && dto.StickersEnabled, new Vector4(0.98f, 0.72f, 0.46f, 1f),
            notSaved: dto.Stickers == null);

        ImGui.Dummy(new Vector2(0f, 4f));

        if (dto.Lighting != null)
            DrawLightingSection(dto.Lighting, dto.LightingEnabled);

        if (dto.Ssgi != null && dto.SsgiEnabled)
            DrawSsgiSection(dto.Ssgi, dto.SsgiEnabled);

        if (dto.GodRays != null && dto.GodRaysEnabled)
            DrawGodRaysSection(dto.GodRays);

        if (dto.Color != null)
            DrawColorSection(dto.Color, dto.ColorEnabled, dto.DoFEnabled, showStandalone: false);

        if (dto.StageDepth != null && dto.StageDepthEnabled)
            DrawStageDepthSection(dto.StageDepth);

        if (dto.Particles != null && dto.ParticlesEnabled)
            DrawParticlesSection(dto.Particles);

        DrawViewfinderSection(dto.Viewfinder, dto.ViewfinderEnabled);
        DrawStickersSection(dto.Stickers, dto.StickersEnabled);
    }

    private void DrawLightingSection(StudioPresetDto l, bool enabled)
    {
        BeginSection($"LIGHTING · {l.Lights.Count} LIGHTS", enabled ? "ON" : "OFF", new Vector4(1.00f, 0.78f, 0.28f, 1f));

        DrawZebraRow("Master Exposure", $"{l.MasterExposureEV:+0.00;-0.00;0.00} EV");
        DrawZebraRow("Darkroom", (l.DarkroomEnabled ?? false)
            ? $"ON (Dim {l.SceneDimming * 100f:0}% · Bg {l.BackdropDimming * 100f:0}%)"
            : "OFF");
        if (l.EnableProgressiveShadows.HasValue)
            DrawZebraRow("Shadows", l.EnableProgressiveShadows.Value
                ? $"Progressive ON ({(l.ShadowStrength ?? 0.65f) * 100f:0}%)"
                : "Standard");

        int showCount = Math.Min(l.Lights.Count, 8);
        for (int i = 0; i < showCount; i++)
        {
            var lt = l.Lights[i];
            string typeName = (lt.Type >= 0 && lt.Type < LightTypeNames.Length) ? LightTypeNames[lt.Type] : $"Type {lt.Type}";
            Vector4 c = lt.Tint is { Length: >= 3 }
                ? new Vector4(Math.Clamp(lt.Tint[0], 0f, 1f), Math.Clamp(lt.Tint[1], 0f, 1f), Math.Clamp(lt.Tint[2], 0f, 1f), 1f)
                : Vector4.One;
            string status = lt.Enabled ? string.Empty : " [OFF]";
            DrawZebraLightRow($"#{i + 1} {typeName}", $"Int {lt.Intensity:0.00} · {lt.Kelvin:0}K · Sz {lt.Size:0.00}{status}", c);
        }
        if (l.Lights.Count > showCount)
            DrawZebraRow("More Lights", $"+{l.Lights.Count - showCount} additional");
    }

    private void DrawSsgiSection(SsgiSettings s, bool enabled)
    {
        BeginSection("SSGI & AMBIENT OCCLUSION", enabled ? "ON" : "OFF", new Vector4(0.95f, 0.65f, 0.35f, 1f));
        DrawZebraRow("GI Bounce", $"Int {s.GIIntensity:0.00} · Sat {s.GISaturation:0.00}");
        DrawZebraRow("Ambient Occlusion", $"Int {s.AOIntensity:0.00} · Radius {s.AORadius:0.00}");
        DrawZebraRow("Ray Sampling", $"Radius {s.RayRadius:0.00} · {s.SliceCount} slices");
    }

    private void DrawGodRaysSection(GodRaysSettings g)
    {
        BeginSection("VOLUMETRIC GODRAYS & MIST", "ON", new Vector4(1.00f, 0.86f, 0.42f, 1f));
        DrawZebraRow("Strength", $"Int {g.Intensity:0.00} · Density {g.Density:0.00}");
        DrawZebraRow("Falloff", $"Decay {g.Decay:0.00} · Falloff {g.Falloff:0.00}");
        if (g.MistDensity > 0.005f)
            DrawZebraRow("Atmospheric Mist", $"Den {g.MistDensity * 100f:0}% · {g.MistStartMeters:0.0}m–{g.MistStartMeters + g.MistRangeMeters:0.0}m");
    }

    private void DrawColorSection(ColorGradingSnapshot c, bool enabled, bool dofEnabled, bool showStandalone)
    {
        BeginSection("CAMERA & COLOR GRADING", enabled ? "ON" : "OFF", new Vector4(0.32f, 0.88f, 0.96f, 1f));

        DrawZebraRow("Starter Look", string.IsNullOrWhiteSpace(c.ActiveStarterLook) ? "Custom / None" : c.ActiveStarterLook);
        DrawZebraRow("Camera ISP", $"{FormatCameraIdPretty(c.CameraProfileId)} ({c.ProfileStrength * 100f:0}%)");
        DrawZebraRow("Primary Tone", $"Exp {c.Exposure:+0.00;-0.00;0.00} · Cont {c.Contrast:+0.00;-0.00;0.00} · Clar {c.Clarity:+0.00;-0.00;0.00}");
        DrawZebraRow("White Balance", $"Temp {c.Temperature:+0.00;-0.00;0.00} · Tint {c.Tint:+0.00;-0.00;0.00}");
        DrawZebraRow("Color", $"Vib {c.Vibrance:+0.00;-0.00;0.00} · Sat {c.Saturation:+0.00;-0.00;0.00}");

        string tm = (c.TonemapMode >= 0 && c.TonemapMode < TonemapNames.Length) ? TonemapNames[c.TonemapMode] : $"Mode {c.TonemapMode}";
        DrawZebraRow("Tonemap", $"{tm} ({c.TonemapBlend * 100f:0}%)");

        float halation = c.Camera?.HalationStrength ?? 0f;
        if (c.BloomIntensity > 0.001f || halation > 0.001f)
            DrawZebraRow("Bloom & Halation", $"Bloom {c.BloomIntensity:0.00} (R {c.BloomRadius:0.00}) · Hal {halation:0.00}");

        if (c.AaMode > 0)
        {
            string aaLabel = c.AaMode == 2 ? "Ultra" : "Crisp";
            DrawZebraRow("Anti-Aliasing", $"{aaLabel} ({c.AaStrength * 100f:0}%) · CAS {c.AaSharpness * 100f:0}%");
        }

        if (c.GrainAmount > 0.001f)
        {
            string gKind = c.GrainColor <= 0.02f ? "Mono" : $"Color {c.GrainColor * 100f:0}%";
            string gAnim = c.GrainAnimated ? " · 24fps" : string.Empty;
            DrawZebraRow("Film Grain", $"{c.GrainAmount * 100f:0}% · {c.GrainSize:0.00}x · {gKind}{gAnim}");
        }

        if (c.ProMistStrength > 0.005f || c.StreakStrength > 0.005f)
            DrawZebraRow("Optical Finish", $"Pro-Mist {c.ProMistStrength * 100f:0}% · Streak {c.StreakStrength * 100f:0}% (L {c.StreakLength:0.00}x)");

        if (c.LeakStyle > 0 && c.LeakIntensity > 0.005f)
        {
            string lkName = c.LeakStyle switch { 1 => "Edge Burn", 2 => "Golden Corner", 3 => "Crystal Prism", _ => "Leak" };
            DrawZebraRow("Light Leaks", $"{lkName} {c.LeakIntensity * 100f:0}% @ {c.LeakAngle:0}°");
        }

        if (c.Optics != null && (dofEnabled || showStandalone))
        {
            BeginSection("LENS & OPTICAL DOF", dofEnabled ? "ON" : "OFF", new Vector4(0.45f, 0.78f, 1.00f, 1f));
            DrawZebraRow("Lens", c.Optics.LensLabel);
            DrawZebraRow("Optics", $"{c.Optics.FocalLength:0}mm · f/{c.Optics.FNumber:0.0} · {c.Optics.Blades}b · {c.Optics.Samples}smp");
            if (c.Optics.SwirlStrength > 0.005f)
                DrawZebraRow("Vintage Swirl", $"{c.Optics.SwirlStrength * 100f:0}% · Safe Zone {c.Optics.SwirlSafeZone * 100f:0}%");
            if (c.Optics.PortraitAutoBlur)
                DrawZebraRow("Portrait Auto-Blur", $"ON (Zone {c.Optics.PortraitSubjectZone:0.00}m)");
        }
    }

    private void DrawStageDepthSection(StageDepthPresetDto s)
    {
        BeginSection("STAGE DEPTH BACKDROP", "ON", new Vector4(0.68f, 0.62f, 1.00f, 1f));
        string mode = s.BackdropMode == 0
            ? (string.IsNullOrWhiteSpace(s.ImageFileName) ? "Image (None)" : s.ImageFileName)
            : $"Solid Color (Grad {s.SolidGradient * 100f:0}%)";
        DrawZebraRow("Backdrop", mode);
        DrawZebraRow("Depth & Blend", $"Plane {s.DepthPlane:0.000} · Op {s.Opacity * 100f:0}% · Bokeh {s.BlurRadius:0.0} px");
        if (s.BlurRadius > 0.05f || s.LightWrapStrength > 0.005f)
        {
            float wrapPx = 2f + Math.Clamp(s.LightWrapRadius, 0f, 1f) * 26f;
            DrawZebraRow("Bokeh & Wrap", $"Pop {s.BokehHighlight * 100f:0}% · Wrap {s.LightWrapStrength * 100f:0}% ({wrapPx:0} px)");
        }
    }

    private void DrawParticlesSection(ParticlesPresetDto p)
    {
        BeginSection("3D PARTICLES", "ON", new Vector4(0.98f, 0.68f, 0.84f, 1f));
        string kind = p.UsePngSprite && !string.IsNullOrWhiteSpace(p.SpriteFileName)
            ? $"PNG ({p.SpriteFileName})"
            : ((p.ParticleType >= 0 && p.ParticleType < ParticleTypeNames.Length) ? ParticleTypeNames[p.ParticleType] : $"Type {p.ParticleType}");
        DrawZebraRow("Particle", kind);
        DrawZebraRow("Motion", $"Dens {p.Density * 100f:0}% · Sz {p.Size:0.00} · Spd {p.Speed:0.00}");
    }

    private void DrawViewfinderSection(ViewfinderPresetDto? v, bool enabled)
    {
        if (v == null)
        {
            BeginSection("FRAME OVERLAY", "LEGACY", new Vector4(0.55f, 0.58f, 0.66f, 1f));
            DrawZebraRow("Status", "Not included in older preset format");
            return;
        }

        BeginSection("FRAME OVERLAY", enabled ? "ON" : "OFF", new Vector4(0.42f, 0.92f, 0.66f, 1f));
        string style = (v.Style >= 0 && v.Style < ViewfinderStyles.Length) ? ViewfinderStyles[v.Style] : $"Style {v.Style}";
        string mode = v.Style is >= 6 and <= 9
            ? (v.CaptureMode == 1 ? "Creator PoV" : "Viewer PoV")
            : ((v.CaptureMode >= 0 && v.CaptureMode < ViewfinderModes.Length) ? ViewfinderModes[v.CaptureMode] : "Photo");
        DrawZebraRow("Style & Mode", $"{style} [{mode}]");
        DrawZebraRow("Appearance", $"Opacity {v.Opacity * 100f:0}% · Scale {v.Scale * 100f:0}%");

        var flags = new List<string>();
        if (v.ShowGrid) flags.Add("Grid");
        if (v.ShowHorizon) flags.Add("Horizon");
        if (v.ShowTelemetry) flags.Add("HUD");
        if (v.ShowDateStamp) flags.Add("Date");
        if (v.CinemaMatte) flags.Add("Matte");
        DrawZebraRow("Elements", flags.Count > 0 ? string.Join(", ", flags) : "Minimal");

        if (!string.IsNullOrWhiteSpace(v.CustomCameraLabel))
            DrawZebraRow(v.Style is >= 6 and <= 9 ? "Host Handle" : "Camera Label", v.CustomCameraLabel);
        if (v.Style is >= 6 and <= 9)
        {
            string avTag = string.IsNullOrWhiteSpace(v.LiveAvatarFile) ? "Initials" : v.LiveAvatarFile;
            DrawZebraRow("Live Broadcast", $"Viewers {v.LiveViewers} · {v.LiveMaxComments} chats · Avatar: {avTag}");
        }
    }

    private void DrawStickersSection(StickersPresetDto? st, bool enabled)
    {
        if (st == null)
        {
            BeginSection("MULTI-LAYER STICKERS", "LEGACY", new Vector4(0.55f, 0.58f, 0.66f, 1f));
            DrawZebraRow("Status", "Not included in older preset format");
            return;
        }

        BeginSection($"MULTI-LAYER STICKERS · {st.Layers.Count}", enabled ? "ON" : "OFF", new Vector4(0.98f, 0.72f, 0.46f, 1f));
        DrawZebraRow("Order", st.AboveViewfinder ? "Above Overlay" : "Below Overlay");

        if (st.Layers.Count == 0)
        {
            DrawZebraRow("Layers", "None saved");
        }
        else
        {
            for (int i = 0; i < st.Layers.Count; i++)
            {
                var lay = st.Layers[i];
                string fn = string.IsNullOrWhiteSpace(lay.FileName) ? "(Empty)" : lay.FileName;
                string tag = lay.Enabled ? string.Empty : " [OFF]";
                DrawZebraRow($"Layer #{i + 1}", $"{fn} ({lay.Scale * 100f:0}%, {lay.Opacity * 100f:0}%){tag}");
            }
        }
    }

    // ========================================================================
    //  OPSI 2 — COMPACT ZEBRA TABLE RENDERING HELPERS
    // ========================================================================
    private void BeginSection(string title, string statusTag, Vector4 accent)
    {
        _zebraRow = 0;
        ImGui.Dummy(new Vector2(0f, 4f));

        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        const float rowH = 20f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = new(p0.X + availW, p0.Y + rowH);
        var dl = ImGui.GetWindowDrawList();

        bool isLight = StudioTheme.IsLightTheme;
        Vector4 a = StudioTheme.AdaptText(accent);

        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, isLight ? 0.14f : 0.13f)), 3.5f);
        dl.AddRectFilled(p0, new Vector2(p0.X + 3f, p1.Y), ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, 0.94f)), 1.5f);

        uint txtCol = ImGui.ColorConvertFloat4ToU32(isLight
            ? a
            : new Vector4(MathF.Min(1f, a.X * 0.95f + 0.08f), MathF.Min(1f, a.Y * 0.95f + 0.08f), MathF.Min(1f, a.Z * 0.95f + 0.08f), 1f));

        Vector2 ts = ImGui.CalcTextSize(title);
        dl.AddText(new Vector2(p0.X + 9f, p0.Y + (rowH - ts.Y) * 0.5f), txtCol, title);

        if (!string.IsNullOrEmpty(statusTag))
        {
            Vector2 stSz = ImGui.CalcTextSize(statusTag);
            uint stCol = ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, isLight ? 0.96f : 0.85f));
            dl.AddText(new Vector2(p1.X - stSz.X - 8f, p0.Y + (rowH - stSz.Y) * 0.5f), stCol, statusTag);
        }

        ImGui.Dummy(new Vector2(availW, rowH + 1f));
    }

    private void DrawZebraRow(string key, string val)
    {
        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        const float rowH = 19f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = new(p0.X + availW, p0.Y + rowH);
        var dl = ImGui.GetWindowDrawList();

        bool isLight = StudioTheme.IsLightTheme;
        if ((_zebraRow++ & 1) == 0)
            dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(isLight
                ? new Vector4(0f, 0f, 0f, 0.042f)
                : new Vector4(1f, 1f, 1f, 0.032f)), 2.5f);

        float ty = p0.Y + (rowH - ImGui.GetTextLineHeight()) * 0.5f;
        uint keyCol = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextSecondary);
        uint valCol = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextPrimary);

        dl.AddText(new Vector2(p0.X + 8f, ty), keyCol, key);
        Vector2 valSz = ImGui.CalcTextSize(val);
        float maxValW = MathF.Max(80f, availW - 122f);
        float valX = valSz.X <= maxValW ? (p1.X - valSz.X - 8f) : (p0.X + 120f);
        dl.AddText(new Vector2(valX, ty), valCol, val);

        ImGui.Dummy(new Vector2(availW, rowH));
    }

    private void DrawZebraLightRow(string label, string detail, Vector4 tintCol)
    {
        float availW = MathF.Max(140f, ImGui.GetContentRegionAvail().X);
        const float rowH = 19f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 p1 = new(p0.X + availW, p0.Y + rowH);
        var dl = ImGui.GetWindowDrawList();

        bool isLight = StudioTheme.IsLightTheme;
        if ((_zebraRow++ & 1) == 0)
            dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(isLight
                ? new Vector4(0f, 0f, 0f, 0.042f)
                : new Vector4(1f, 1f, 1f, 0.032f)), 2.5f);

        float cy = p0.Y + rowH * 0.5f;
        float ty = p0.Y + (rowH - ImGui.GetTextLineHeight()) * 0.5f;
        dl.AddCircleFilled(new Vector2(p0.X + 13f, cy), 4.0f, ImGui.ColorConvertFloat4ToU32(tintCol), 12);
        dl.AddCircle(new Vector2(p0.X + 13f, cy), 4.0f, ImGui.ColorConvertFloat4ToU32(isLight
            ? new Vector4(0.10f, 0.14f, 0.22f, 0.42f)
            : new Vector4(1f, 1f, 1f, 0.30f)), 12, 1f);

        uint keyCol = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextPrimary);
        uint valCol = ImGui.ColorConvertFloat4ToU32(StudioTheme.UiTextSecondary);
        dl.AddText(new Vector2(p0.X + 23f, ty), keyCol, label);

        Vector2 valSz = ImGui.CalcTextSize(detail);
        dl.AddText(new Vector2(MathF.Max(p0.X + 124f, p1.X - valSz.X - 8f), ty), valCol, detail);

        ImGui.Dummy(new Vector2(availW, rowH));
    }

    private static string FormatCameraIdPretty(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Neutral";
        return string.Join(' ', id.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..] : string.Empty)));
    }

    private static bool DrawGlassActionPill(string labelWithId, float width, Vector4 accent)
    {
        int hash = labelWithId.IndexOf("##", StringComparison.Ordinal);
        string label = hash >= 0 ? labelWithId[..hash] : labelWithId;
        float h = 22f;
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 sz = new(width, h);
        bool clicked = ImGui.InvisibleButton(labelWithId, sz);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        bool isLight = StudioTheme.IsLightTheme;
        Vector4 a = StudioTheme.AdaptText(accent);

        var dl = ImGui.GetWindowDrawList();
        float bgA = held ? (isLight ? 0.28f : 0.34f) : (hov ? (isLight ? 0.22f : 0.26f) : (isLight ? 0.14f : 0.16f));
        dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, bgA)), 4.5f);
        dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, hov ? 0.92f : 0.68f)), 4.5f);

        Vector2 ts = ImGui.CalcTextSize(label);
        dl.AddText(new Vector2(p0.X + (width - ts.X) * 0.5f, p0.Y + (h - ts.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(a), label);
        return clicked;
    }

    private static void DrawBadge(string text, Vector4 accent)
    {
        Vector4 a = StudioTheme.AdaptText(accent);
        Vector2 ts = ImGui.CalcTextSize(text);
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 sz = new(ts.X + 10f, ts.Y + 4f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, StudioTheme.IsLightTheme ? 0.15f : 0.18f)), 4f);
        dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(a.X, a.Y, a.Z, 0.65f)), 4f);
        dl.AddText(new Vector2(p0.X + 5f, p0.Y + 2f), ImGui.ColorConvertFloat4ToU32(a), text);
        ImGui.Dummy(sz);
    }

    private static void DrawStatusChip(string label, bool isOn, Vector4 accent, bool notSaved = false)
    {
        bool isLight = StudioTheme.IsLightTheme;
        string txt = notSaved ? $"{label} ·" : label;
        Vector4 muted = StudioTheme.UiTextMuted;
        Vector4 col = notSaved
            ? new Vector4(muted.X, muted.Y, muted.Z, 0.72f)
            : (isOn ? StudioTheme.AdaptText(accent) : new Vector4(muted.X, muted.Y, muted.Z, 0.85f));
        float bgA = isOn && !notSaved ? (isLight ? 0.15f : 0.18f) : (isLight ? 0.08f : 0.07f);

        Vector2 ts = ImGui.CalcTextSize(txt);
        Vector2 p0 = ImGui.GetCursorScreenPos();
        Vector2 sz = new(ts.X + 10f, ts.Y + 3f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, bgA)), 3.5f);
        dl.AddRect(p0, p0 + sz, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, isOn && !notSaved ? 0.66f : 0.28f)), 3.5f);
        dl.AddText(new Vector2(p0.X + 5f, p0.Y + 1.5f), ImGui.ColorConvertFloat4ToU32(col), txt);
        ImGui.Dummy(sz);
    }
}
