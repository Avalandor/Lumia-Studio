using System.Globalization;
using System.Numerics;

namespace LumiaStudio;

public sealed class ColorLabImportOptions
{
    public bool ImportColorAndTone { get; set; } = true;
    public bool BakeBaseLut { get; set; } = true;
    public bool ImportEffects { get; set; } = true;
    public bool ImportOpticsDof { get; set; } = false;
    public float Strength { get; set; } = 1.0f;
}

public readonly record struct ColorLabMappedValue(string Stage, string Parameter, string ValueText);

public sealed class ColorLabPresetEntry
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int QuickTechCount { get; init; }
}

public sealed class ColorLabTranslationResult
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool Success { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public int ActiveTechniqueCount { get; set; }
    public int MatchedShaderCount { get; set; }
    public List<string> MatchedShaders { get; } = [];
    public List<string> UnmappedShaders { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<ColorLabMappedValue> PreviewValues { get; } = [];
    public ColorGradingSnapshot Snapshot { get; set; } = new();
    public bool SuggestEnableDof { get; set; }
    public bool SuggestEnableSsgiAo { get; set; }
    public bool HasExternalLut { get; set; }
    public bool Used3DLutBake { get; set; }
    public int BakedColorShaderCount { get; set; }
    public string DistilledLutInfo { get; set; } = string.Empty;
}

/// <summary>
/// Pure C# (zero-Dalamud) ReShade / GShade .ini preset parser and translator.
/// Maps 24+ popular FFXIV ReShade/GShade shaders into Lumia Studio's unified 13-stage
/// ColorGradingSnapshot &amp; Lens Optics DoF parameters with transparent translation diagnostics.
/// </summary>
public static class ColorLabImporter
{
    private static readonly HashSet<string> IgnoredConfigFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ReShade.ini",
        "GShade.ini",
        "ReShadePreset.ini",
        "dxgi.ini",
        "d3d11.ini",
        "LumiaStudio_Master.ini",
        "LumiaStudio_Master_GPose.ini",
        "LumiaStudio_Master_Gameplay.ini",
    };

    public static List<string> DiscoverPresetDirectories(string? detectedPresetDir = null, string? gameDir = null)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                string full = Path.GetFullPath(path.Trim());
                if (Directory.Exists(full) && seen.Add(full))
                    dirs.Add(full);
            }
            catch { }
        }

        TryAdd(detectedPresetDir);

        string? baseGame = gameDir;
        if (string.IsNullOrWhiteSpace(baseGame))
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    baseGame = Path.GetDirectoryName(exe);
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(baseGame))
        {
            TryAdd(Path.Combine(baseGame, "reshade-presets"));
            TryAdd(Path.Combine(baseGame, "gshade-presets"));
            TryAdd(Path.Combine(baseGame, "gshade-presets", "Custom"));
            TryAdd(baseGame);
        }

        return dirs;
    }

    public static List<ColorLabPresetEntry> ScanIniPresets(string directory, int maxFiles = 400)
    {
        var results = new List<ColorLabPresetEntry>();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return results;

        string rootFull;
        try { rootFull = Path.GetFullPath(directory); }
        catch { return results; }

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootFull, 0));

        while (queue.Count > 0 && results.Count < maxFiles)
        {
            var (curDir, depth) = queue.Dequeue();
            string[] files;
            try { files = Directory.GetFiles(curDir, "*.ini", SearchOption.TopDirectoryOnly); }
            catch { continue; }

            foreach (string file in files)
            {
                if (results.Count >= maxFiles) break;
                string name = Path.GetFileName(file);
                if (IgnoredConfigFiles.Contains(name))
                    continue;

                // Quick peek first 2 KB to verify it looks like a ReShade/GShade preset (contains Techniques= or .fx])
                int quickTechCount = QuickPeekTechniqueCount(file);
                if (quickTechCount < 0)
                    continue;

                string rel = Path.GetRelativePath(rootFull, file);
                string disp = Path.GetFileNameWithoutExtension(name).Replace('_', ' ');
                results.Add(new ColorLabPresetEntry
                {
                    FullPath = file,
                    FileName = name,
                    RelativePath = rel,
                    DisplayName = disp,
                    QuickTechCount = quickTechCount,
                });
            }

            if (depth < 3)
            {
                try
                {
                    foreach (string sub in Directory.GetDirectories(curDir))
                    {
                        string subName = Path.GetFileName(sub);
                        if (subName.StartsWith('.') ||
                            subName.Equals("reshade-shaders", StringComparison.OrdinalIgnoreCase) ||
                            subName.Equals("gshade-shaders", StringComparison.OrdinalIgnoreCase))
                            continue;
                        queue.Enqueue((sub, depth + 1));
                    }
                }
                catch { }
            }
        }

        results.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        return results;
    }

    private static int QuickPeekTechniqueCount(string filePath)
    {
        try
        {
            using var sr = new StreamReader(filePath);
            int linesRead = 0;
            bool hasFxSection = false;
            while (linesRead < 40 && !sr.EndOfStream)
            {
                string? line = sr.ReadLine();
                if (line == null) break;
                linesRead++;
                string trimmed = line.Trim();
                if (trimmed.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = trimmed["Techniques=".Length..].Trim();
                    if (val.Length == 0) return 0;
                    return val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
                }
                if (trimmed.StartsWith('[') && trimmed.EndsWith(".fx]", StringComparison.OrdinalIgnoreCase))
                    hasFxSection = true;
            }
            return hasFxSection ? 0 : -1;
        }
        catch
        {
            return -1;
        }
    }

    public static ColorLabTranslationResult TranslateFile(string filePath, ColorLabImportOptions? options = null)
    {
        string fileName = string.IsNullOrWhiteSpace(filePath) ? "Unknown.ini" : Path.GetFileName(filePath);
        string displayName = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');

        if (string.IsNullOrWhiteSpace(filePath) || !SafeShellHelper.TryReadBoundedText(filePath, SafeShellHelper.MaxPresetJsonBytes, out string content))
        {
            return new ColorLabTranslationResult
            {
                FilePath = filePath ?? string.Empty,
                FileName = fileName,
                DisplayName = displayName,
                Success = false,
                ErrorMessage = "Could not read .ini preset file (missing or exceeds safe size limit).",
            };
        }

        return TranslateIniContent(content, filePath, options);
    }

    public static ColorLabTranslationResult TranslateIniContent(string iniContent, string filePath = "Imported.ini", ColorLabImportOptions? options = null)
    {
        var opts = options ?? new ColorLabImportOptions();
        float str = Math.Clamp(float.IsFinite(opts.Strength) ? opts.Strength : 1.0f, 0.20f, 1.50f);

        string fileName = string.IsNullOrWhiteSpace(filePath) ? "Imported.ini" : Path.GetFileName(filePath);
        string displayName = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');

        string sourceLabel = !string.IsNullOrWhiteSpace(fileName) ? fileName : displayName;
        var result = new ColorLabTranslationResult
        {
            FilePath = filePath,
            FileName = fileName,
            DisplayName = displayName,
            Success = true,
            Snapshot = new ColorGradingSnapshot
            {
                ActiveStarterLook = $"[Color Lab] {displayName}",
                ConvertedFromPreset = sourceLabel,
                ConvertedNote = $"This Look was converted from \"{sourceLabel}\" via Lumia Color Lab.",
                MasterStrength = 1.0f,
                CameraProfileId = "neutral_bypass",
                ProfileStrength = 0.0f,
            },
        };

        if (string.IsNullOrWhiteSpace(iniContent))
        {
            result.Success = false;
            result.ErrorMessage = "Preset .ini file is empty.";
            return result;
        }

        // 1. Parse INI into Techniques list + PreprocessorDefinitions + Sections dictionary
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var preprocDefs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var activeTechEntries = new List<(string TechName, string FxFile)>();
        string currentSection = string.Empty;

        using (var reader = new StringReader(iniContent))
        {
            string? rawLine;
            while ((rawLine = reader.ReadLine()) != null)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                    continue;

                if (line.StartsWith('[') && line.EndsWith(']') && line.Length > 2)
                {
                    currentSection = line[1..^1].Trim();
                    if (!sections.ContainsKey(currentSection))
                        sections[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                string key = line[..eq].Trim();
                string val = line[(eq + 1)..].Trim();

                if (currentSection.Length == 0 && key.Equals("Techniques", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string token in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        int at = token.IndexOf('@');
                        if (at > 0 && at < token.Length - 1)
                            activeTechEntries.Add((token[..at].Trim(), token[(at + 1)..].Trim()));
                        else
                            activeTechEntries.Add((token, token.EndsWith(".fx", StringComparison.OrdinalIgnoreCase) ? token : token + ".fx"));
                    }
                    continue;
                }

                if (key.Equals("PreprocessorDefinitions", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string def in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        int deq = def.IndexOf('=');
                        if (deq > 0 && deq < def.Length - 1)
                            preprocDefs[def[..deq].Trim()] = def[(deq + 1)..].Trim().Trim('"', '\'');
                    }
                    continue;
                }

                if (currentSection.Length > 0)
                    sections[currentSection][key] = val;
            }
        }

        // Fallback if .ini has shader sections without a Techniques= header
        if (activeTechEntries.Count == 0)
        {
            foreach (string sec in sections.Keys)
            {
                if (sec.EndsWith(".fx", StringComparison.OrdinalIgnoreCase))
                    activeTechEntries.Add((Path.GetFileNameWithoutExtension(sec), sec));
            }
        }

        result.ActiveTechniqueCount = activeTechEntries.Count;
        if (activeTechEntries.Count == 0)
        {
            result.Success = false;
            result.ErrorMessage = "No active shader techniques found in this .ini preset.";
            return result;
        }

        // 2. Accumulators so multiple stacked shaders merge cleanly without clipping
        var snap = result.Snapshot;
        float expAcc = 0f, conAcc = 0f, tempAcc = 0f, tintAcc = 0f;
        float hiAcc = 0f, shAcc = 0f, whAcc = 0f, blAcc = 0f;
        float vibAcc = 0f, satAcc = 0f, clarAcc = 0f;
        Vector3 liftDelta = Vector3.Zero, gammaDelta = Vector3.Zero, gainDelta = Vector3.Zero;
        bool touchedWheels = false;
        float bloomIntAcc = 0f, bloomThresh = 0.45f, bloomRad = 1.05f, bloomSat = 1.15f;
        int bloomBlend = 0;
        bool hasDedicatedBloom = false;
        Vector3 bloomTint = Vector3.One;
        float proMistAcc = 0f, proMistSpread = 1.15f;
        float grainAmtAcc = 0f, grainSize = 1.35f, grainCol = 0.25f;
        float caAcc = 0f, sharpAcc = 0f;
        int aaMode = 0;
        bool forceMonochrome = false;

        var seenShaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (techName, fxFile) in activeTechEntries)
        {
            string baseName = Path.GetFileNameWithoutExtension(fxFile);
            string norm = baseName.ToLowerInvariant();
            string techNorm = techName.ToLowerInvariant();

            // Skip Lumia's own shaders or non-color utility staging passes
            if (norm.StartsWith("lumia_", StringComparison.Ordinal) ||
                norm.Contains("launchpad") ||
                norm.Contains("verticalpreview") ||
                norm is "keepui" or "restoreui" or "uibind" or "ffkeepui" or "ffrestoreui" or "uimask" or "stage_depth" or "displaydepth")
            {
                result.ActiveTechniqueCount = Math.Max(0, result.ActiveTechniqueCount - 1);
                continue;
            }

            if (!seenShaders.Add(norm))
                continue;

            sections.TryGetValue(fxFile, out var kv);
            if (kv == null) sections.TryGetValue(baseName, out kv);
            if (kv == null) sections.TryGetValue(techName, out kv);
            kv ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // External LUT detection (color LUTs are captured bit-exact via Composer GPU Live-Bake or loaded directly in LUT Hub)
            if (norm.Contains("lut") || techNorm.Contains("lut"))
            {
                result.HasExternalLut = true;
                result.UnmappedShaders.Add(baseName);
                result.Warnings.Add($"{baseName}.fx: External LUT detected — use Composer GPU Live-Bake ('Bake') for exact 100% color capture, or load .cube/.png directly in LUT Hub.");
                continue;
            }

            bool matched = false;

            // --- qUINT_lightroom / Lightroom ---
            if (norm.Contains("lightroom"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    expAcc  += GetFloat(kv, "LIGHTROOM_GLOBAL_EXPOSURE", 0f) * 0.85f;
                    expAcc  += GetFloat(kv, "LIGHTROOM_GLOBAL_MIDTONES_CURVE", 0f) * 0.35f;
                    conAcc  += GetFloat(kv, "LIGHTROOM_GLOBAL_CONTRAST", 0f) * 0.65f;
                    tempAcc += GetFloat(kv, "LIGHTROOM_GLOBAL_TEMPERATURE",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_WHITE_BALANCE_TEMPERATURE", 0f)) * 0.65f;
                    tintAcc += GetFloat(kv, "LIGHTROOM_GLOBAL_TINT",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_WHITE_BALANCE_TINT", 0f)) * 0.65f;
                    hiAcc   += GetFloat(kv, "LIGHTROOM_GLOBAL_HIGHLIGHTS",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_HIGHLIGHTS_CURVE", 0f)) * 0.65f;
                    shAcc   += GetFloat(kv, "LIGHTROOM_GLOBAL_SHADOWS",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_SHADOWS_CURVE", 0f)) * 0.65f;
                    whAcc   += GetFloat(kv, "LIGHTROOM_GLOBAL_WHITES",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_WHITES_CURVE", 0f)) * 0.65f;
                    blAcc   += GetFloat(kv, "LIGHTROOM_GLOBAL_BLACKS",
                        GetFloat(kv, "LIGHTROOM_GLOBAL_BLACKS_CURVE", 0f)) * 0.65f;
                    satAcc  += GetFloat(kv, "LIGHTROOM_GLOBAL_SATURATION", 0f) * 0.70f;
                    vibAcc  += GetFloat(kv, "LIGHTROOM_GLOBAL_VIBRANCE", 0f) * 0.75f;

                    float lrWl = GetFloat(kv, "LIGHTROOM_GLOBAL_WHITE_LEVEL", 255f);
                    if (lrWl < 254f)
                        whAcc += Math.Clamp((255f - lrWl) / 255f, 0f, 0.35f) * 1.15f;
                    float lrBl = GetFloat(kv, "LIGHTROOM_GLOBAL_BLACK_LEVEL", 0f);
                    if (lrBl > 0.5f)
                        blAcc -= Math.Clamp(lrBl / 255f, 0f, 0.35f) * 1.15f;

                    // 6-Band HSL mapping (calibrated for qUINT_lightroom's softer perceptual curve;
                    // Yellow is dampened on negative saturation so Lumia's 60° Yellow band never drains skin tones!)
                    string[] bandPrefixes = ["RED", "YELLOW", "GREEN", "AQUA", "BLUE", "MAGENTA"];
                    bool anyHsl = false;
                    for (int b = 0; b < 6; b++)
                    {
                        float h = GetFloat(kv, $"LIGHTROOM_{bandPrefixes[b]}_HUESHIFT", 0f);
                        float s = GetFloat(kv, $"LIGHTROOM_{bandPrefixes[b]}_SATURATION", 0f);
                        float l = GetFloat(kv, $"LIGHTROOM_{bandPrefixes[b]}_EXPOSURE", 0f);
                        if (MathF.Abs(h) > 0.005f || MathF.Abs(s) > 0.005f || MathF.Abs(l) > 0.005f)
                        {
                            float satScale = (b == 1 && s < 0f) ? 0.30f : 0.42f;
                            float expScale = ((b == 0 || b == 1) && l < 0f) ? 0.18f : 0.34f;
                            Vector3 prev = snap.UserHSL[b];
                            snap.UserHSL[b] = new Vector3(
                                Math.Clamp(prev.X + h * 0.42f, -1f, 1f),
                                Math.Clamp(prev.Y + s * satScale, -1f, 1f),
                                Math.Clamp(prev.Z + l * expScale, -1f, 1f));
                            anyHsl = true;
                        }
                    }

                    // qUINT_lightroom's 7th band (ORANGE = primary skin-tone band) -> distribute 55% Red + 45% Yellow
                    float oH = GetFloat(kv, "LIGHTROOM_ORANGE_HUESHIFT", 0f);
                    float oS = GetFloat(kv, "LIGHTROOM_ORANGE_SATURATION", 0f);
                    float oL = GetFloat(kv, "LIGHTROOM_ORANGE_EXPOSURE", 0f);
                    if (MathF.Abs(oH) > 0.005f || MathF.Abs(oS) > 0.005f || MathF.Abs(oL) > 0.005f)
                    {
                        float oExpScale = oL < 0f ? 0.18f : 0.34f;
                        Vector3 oDelta = new(oH * 0.42f, oS * 0.38f, oL * oExpScale);
                        snap.UserHSL[0] = ClampVec3(snap.UserHSL[0] + oDelta * 0.55f, -1f, 1f);
                        snap.UserHSL[1] = ClampVec3(snap.UserHSL[1] + oDelta * 0.45f, -1f, 1f);
                        anyHsl = true;
                    }
                    if (anyHsl) snap.EnableUserHSL = true;
                }
            }
            // --- Levels / LevelsPlus ---
            else if (norm is "levels" or "levelsplus" or "pd80_03_levels")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float bp = GetFloat(kv, "BlackPoint", GetFloat(kv, "ib", 16f));
                    float wp = GetFloat(kv, "WhitePoint", GetFloat(kv, "iw", 235f));
                    blAcc -= Math.Clamp(bp / 255f, 0f, 0.35f) * 1.45f;
                    whAcc += Math.Clamp((255f - wp) / 255f, 0f, 0.35f) * 1.45f;
                }
            }
            // --- Curves (Mode: 0 = Luma Contrast, 1 = Chroma Only, 2 = Both Luma + Chroma) ---
            else if (norm is "curves" or "pd80_03_curved_levels")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float c = GetFloat(kv, "Contrast", 0.15f);
                    int mode = (int)MathF.Round(GetFloat(kv, "Mode", 0f));
                    if (mode == 1)
                    {
                        // Chroma-only curve boosts color separation without crushing shadows/blacks!
                        vibAcc += c * 0.45f;
                        satAcc += c * 0.18f;
                    }
                    else if (mode == 2)
                    {
                        conAcc += c * 0.65f;
                        vibAcc += c * 0.35f;
                    }
                    else
                    {
                        conAcc += c * 0.70f;
                    }
                }
            }
            // --- LiftGammaGain / ColorBalance ---
            else if (norm is "liftgammagain" or "pd80_04_color_balance" or "prod80_04_colorbalance")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    Vector3 lift  = GetVec3(kv, "RGB_Lift", Vector3.One) - Vector3.One;
                    Vector3 gamma = GetVec3(kv, "RGB_Gamma", Vector3.One) - Vector3.One;
                    Vector3 gain  = GetVec3(kv, "RGB_Gain", Vector3.One) - Vector3.One;
                    liftDelta  += lift * 0.55f;
                    gammaDelta += gamma * 0.55f;
                    gainDelta  += gain * 0.55f;
                    touchedWheels = true;
                }
            }
            // --- Colourfulness / Colorfulness ---
            else if (norm is "colourfulness" or "colorfulness")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float c = GetFloat(kv, "colourfulness", GetFloat(kv, "colorfulness", 0.40f));
                    vibAcc += c * 0.65f;
                    satAcc += c * 0.22f;
                }
            }
            // --- Vibrance ---
            else if (norm == "vibrance")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float v = GetFloat(kv, "Vibrance", 0.15f);
                    vibAcc += v * 0.85f;
                }
            }
            // --- Tonemap (ReShade Tonemap.fx = Gamma/Exposure/Saturation/Bleach/Defog — NOT a filmic highlight roll-off!) ---
            else if (norm == "tonemap")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    expAcc += GetFloat(kv, "Exposure", 0f) * 0.85f;
                    satAcc += GetFloat(kv, "Saturation", 0f) * 0.70f;
                    float gamma = GetFloat(kv, "Gamma", 1.0f);
                    if (gamma < 1.0f)
                        expAcc += (1.0f - gamma) * 0.45f;
                    else if (gamma > 1.0f)
                    {
                        conAcc += (gamma - 1.0f) * 0.40f;
                        expAcc -= (gamma - 1.0f) * 0.25f;
                    }
                    float bleach = GetFloat(kv, "Bleach", 0f);
                    if (MathF.Abs(bleach) > 0.005f)
                    {
                        conAcc += bleach * 0.40f;
                        satAcc -= bleach * 0.20f;
                    }
                    float defog = GetFloat(kv, "Defog", 0f);
                    if (MathF.Abs(defog) > 0.003f)
                    {
                        Vector3 fogCol = GetVec3(kv, "FogColor", new Vector3(0f, 0f, 1f));
                        liftDelta -= fogCol * Math.Clamp(defog * 1.4f, -0.35f, 0.35f);
                        touchedWheels = true;
                    }
                }
            }
            // --- Sharpening (CHECK BEFORE Filmic Tonemap so FilmicSharpen is never misclassified!) ---
            else if (norm.Contains("sharpen") || norm is "cas" or "quint_sharp")
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    float sh = GetFloat(kv, "Strength",
                        GetFloat(kv, "Contrast",
                        GetFloat(kv, "sharp_strength",
                        GetFloat(kv, "SHARP_STRENGTH", 0.45f))));
                    sharpAcc += Math.Clamp(sh, 0.05f, 1.5f) * 0.45f;
                    if (aaMode == 0) aaMode = 1;
                }
            }
            // --- Prod80 (PD80_*) Popular FFXIV Shaders ---
            else if (norm.Contains("shadows_midtones_highlights"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    expAcc += GetFloat(kv, "exposure", 0f) * 0.70f;
                    conAcc += GetFloat(kv, "contrast", 0f) * 0.55f;
                    hiAcc  += GetFloat(kv, "highlights", 0f) * 0.60f;
                    shAcc  += GetFloat(kv, "shadows", 0f) * 0.60f;
                    Vector3 sTint = GetVec3(kv, "tintS", new Vector3(0.5f)) - new Vector3(0.5f);
                    Vector3 mTint = GetVec3(kv, "tintM", new Vector3(0.5f)) - new Vector3(0.5f);
                    Vector3 hTint = GetVec3(kv, "tintH", new Vector3(0.5f)) - new Vector3(0.5f);
                    if (sTint.LengthSquared() > 1e-4f || mTint.LengthSquared() > 1e-4f || hTint.LengthSquared() > 1e-4f)
                    {
                        liftDelta  += sTint * 0.65f;
                        gammaDelta += mTint * 0.65f;
                        gainDelta  += hTint * 0.65f;
                        touchedWheels = true;
                    }
                }
            }
            else if (norm.Contains("contrast_brightness_saturation"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    expAcc += GetFloat(kv, "brightness", 0f) * 0.75f;
                    conAcc += GetFloat(kv, "contrast", 0f) * 0.65f;
                    satAcc += GetFloat(kv, "saturation", 0f) * 0.70f;
                    vibAcc += GetFloat(kv, "vibrance", 0f) * 0.70f;
                }
            }
            else if (norm.Contains("color_temperature"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float k = GetFloat(kv, "Kelvin", 6500f);
                    tempAcc += Math.Clamp((6500f - k) / 3500f, -0.65f, 0.65f);
                }
            }
            else if (norm.Contains("selective_color"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    // PD80_04_Selective_Color (v1 & v2): GShade uses 3-letter suffixes (_cya, _mag, _yel, _bla, _sat, _vib, _lig)
                    string[] scPrefixes = ["r", "y", "g", "c", "b", "m"];
                    float[] bandHuesDeg = [0f, 60f, 120f, 180f, 240f, 300f];
                    bool anyBand = false;

                    for (int b = 0; b < 6; b++)
                    {
                        string p = scPrefixes[b];
                        float scC   = GetFloat(kv, $"{p}_adj_cya", GetFloat(kv, $"{p}_adj_c", GetFloat(kv, $"{p}c", 0f)));
                        float scM   = GetFloat(kv, $"{p}_adj_mag", GetFloat(kv, $"{p}_adj_m", GetFloat(kv, $"{p}m", 0f)));
                        float scY   = GetFloat(kv, $"{p}_adj_yel", GetFloat(kv, $"{p}_adj_y", GetFloat(kv, $"{p}y", 0f)));
                        float scK   = GetFloat(kv, $"{p}_adj_bla", GetFloat(kv, $"{p}_adj_k", GetFloat(kv, $"{p}k", 0f)));
                        float scSat = GetFloat(kv, $"{p}_adj_sat", 0f);
                        float scVib = GetFloat(kv, $"{p}_adj_vib", 0f);
                        float scLig = GetFloat(kv, $"{p}_adj_lig", 0f);
                        if (MathF.Abs(scC) < 0.005f && MathF.Abs(scM) < 0.005f && MathF.Abs(scY) < 0.005f &&
                            MathF.Abs(scK) < 0.005f && MathF.Abs(scSat) < 0.005f && MathF.Abs(scVib) < 0.005f && MathF.Abs(scLig) < 0.005f)
                            continue;

                        // Evaluate exact Photoshop CMYK shift on a mid-saturation probe (S=0.55 avoids 1.0 channel clamp!)
                        Vector3 probe = HslToRgbHelper(bandHuesDeg[b] / 360f, 0.55f, 0.50f);
                        Vector3 shifted = new(
                            Math.Clamp(probe.X - scC * 0.35f - scK * 0.25f, 0f, 1f),
                            Math.Clamp(probe.Y - scM * 0.35f - scK * 0.25f, 0f, 1f),
                            Math.Clamp(probe.Z - scY * 0.35f - scK * 0.25f, 0f, 1f));
                        RgbToHslHelper(probe, out float baseH, out float baseS, out float baseL);
                        RgbToHslHelper(shifted, out float outH, out float outS, out float outL);

                        float dH = outH - baseH;
                        if (dH > 0.5f) dH -= 1f;
                        if (dH < -0.5f) dH += 1f;

                        float hueShift = Math.Clamp(dH / 0.166667f, -0.65f, 0.65f);
                        float satShift = Math.Clamp((outS - baseS) / MathF.Max(baseS, 0.25f) * 0.70f + scSat * 0.50f + scVib * 0.35f, -0.70f, 0.75f);
                        float lumShift = Math.Clamp((outL - baseL) * 1.15f - scK * 0.25f + scLig * 0.55f, -0.70f, 0.70f);

                        // Pure +Red (-Cyan in Yellows) in Bradford LMS is balanced +Temp (Warm) AND +Tint (Rosy Peach),
                        // preventing skin tones from shifting toward olive-yellow!
                        if (b == 1)
                        {
                            if (scC < -0.05f)
                            {
                                tempAcc += -scC * 0.14f;
                                tintAcc += -scC * 0.16f;
                            }
                            if (scM > 0.02f)
                                tintAcc += scM * 0.20f;
                        }
                        else if (b == 0 && scY > 0.05f)
                        {
                            tempAcc += scY * 0.10f;
                        }

                        Vector3 prev = snap.UserHSL[b];
                        snap.UserHSL[b] = new Vector3(
                            Math.Clamp(prev.X + hueShift, -1f, 1f),
                            Math.Clamp(prev.Y + satShift, -1f, 1f),
                            Math.Clamp(prev.Z + lumShift, -1f, 1f));
                        anyBand = true;
                    }
                    if (anyBand) snap.EnableUserHSL = true;

                    // Whites / Neutrals / Blacks CMYK -> 3-Way Wheels (Gain / Gamma / Lift) + Tone
                    float wC = GetFloat(kv, "w_adj_cya", GetFloat(kv, "w_adj_c", 0f));
                    float wM = GetFloat(kv, "w_adj_mag", GetFloat(kv, "w_adj_m", 0f));
                    float wY = GetFloat(kv, "w_adj_yel", GetFloat(kv, "w_adj_y", 0f));
                    float wK = GetFloat(kv, "w_adj_bla", GetFloat(kv, "w_adj_k", 0f));
                    float nC = GetFloat(kv, "n_adj_cya", GetFloat(kv, "n_adj_c", 0f));
                    float nM = GetFloat(kv, "n_adj_mag", GetFloat(kv, "n_adj_m", 0f));
                    float nY = GetFloat(kv, "n_adj_yel", GetFloat(kv, "n_adj_y", 0f));
                    float nK = GetFloat(kv, "n_adj_bla", GetFloat(kv, "n_adj_k", 0f));
                    float kC = GetFloat(kv, "bk_adj_cya", GetFloat(kv, "bk_adj_c", 0f));
                    float kM = GetFloat(kv, "bk_adj_mag", GetFloat(kv, "bk_adj_m", 0f));
                    float kY = GetFloat(kv, "bk_adj_yel", GetFloat(kv, "bk_adj_y", 0f));
                    float kK = GetFloat(kv, "bk_adj_bla", GetFloat(kv, "bk_adj_k", 0f));

                    Vector3 wRgb = new(-wC, -wM, -wY);
                    Vector3 nRgb = new(-nC, -nM, -nY);
                    Vector3 kRgb = new(-kC, -kM, -kY);
                    if (wRgb.LengthSquared() > 1e-4f || nRgb.LengthSquared() > 1e-4f || kRgb.LengthSquared() > 1e-4f)
                    {
                        gainDelta  += wRgb * 0.35f;
                        gammaDelta += nRgb * 0.35f;
                        liftDelta  += kRgb * 0.35f;
                        touchedWheels = true;
                    }
                    whAcc  -= wK * 0.45f;
                    expAcc -= nK * 0.45f;
                    blAcc  -= kK * 0.45f;
                }
            }
            else if (norm.Contains("blacknwhite"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                    forceMonochrome = true;
            }
            else if (norm is "fakehdr" or "hdr")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float power = GetFloat(kv, "HDRPower", 1.30f);
                    conAcc += Math.Clamp((power - 1.0f) * 0.45f, 0f, 0.40f);
                    hiAcc  += Math.Clamp((power - 1.0f) * 0.25f, 0f, 0.25f);
                }
            }
            else if (norm == "colormatrix")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float s = GetFloat(kv, "Strength", 0.50f);
                    satAcc += s * 0.12f;
                }
            }
            // --- Reinhard Highlight Roll-Off / Brightening Tonemapper ---
            else if (norm.Contains("reinhard"))
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float wp = GetFloat(kv, "ReinhardWhitepoint", GetFloat(kv, "WhitePoint", 1.25f));
                    if (wp <= 1.02f)
                    {
                        // GShade Reinhard with Whitepoint <= 1.0 softly lifts highlights instead of compressing them dark!
                        hiAcc += Math.Clamp((1.05f - wp) * 0.85f, 0f, 0.30f);
                        whAcc += Math.Clamp((1.05f - wp) * 0.65f, 0f, 0.25f);
                    }
                    else if (snap.TonemapMode == 0)
                    {
                        snap.TonemapMode = 3; // Neutral Highlight Roll-Off
                        snap.TonemapBlend = Math.Clamp(1.10f / MathF.Max(wp, 0.75f), 0.35f, 1.0f);
                    }
                }
            }
            // --- FilmicPass / Prod80 Filmic / ACES / AgX ---
            else if (norm.Contains("filmic") || norm is "aces" or "agx")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float s = GetFloat(kv, "Strength", 0.85f);
                    float c = GetFloat(kv, "Contrast", 1.0f);
                    float fade = GetFloat(kv, "Fade", 0.0f);
                    snap.TonemapMode = norm.Contains("agx") ? 1 : (fade > 0.08f ? 4 : 2);
                    snap.TonemapBlend = Math.Clamp(s, 0.25f, 1.0f);
                    conAcc += (c - 1.0f) * 0.45f;
                    blAcc += fade * 0.45f;
                }
            }
            // --- DPX ---
            else if (norm == "dpx")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float s = GetFloat(kv, "Strength", 0.20f);
                    float c = GetFloat(kv, "Contrast", 0.10f);
                    float cf = GetFloat(kv, "Colorfulness", 2.5f);
                    conAcc += c * s * 0.85f;
                    vibAcc += (cf - 1.0f) * s * 0.25f;
                    if (snap.TonemapMode == 0 && s > 0.15f)
                    {
                        snap.TonemapMode = 4; // Soft Film Print
                        snap.TonemapBlend = Math.Clamp(s * 1.2f, 0.25f, 0.85f);
                    }
                }
            }
            // --- Technicolor2 ---
            else if (norm is "technicolor2" or "technicolor")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float s = GetFloat(kv, "Strength", 0.40f);
                    float sat = GetFloat(kv, "Saturation", 1.0f);
                    float br = GetFloat(kv, "Brightness", 1.0f);
                    satAcc += (sat - 1.0f) * s * 0.80f + s * 0.18f;
                    expAcc += (br - 1.0f) * s * 0.55f;
                }
            }
            // --- Tint / Sepia / Monochrome ---
            else if (norm is "sepia" or "tint")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                {
                    float s = GetFloat(kv, "Strength", 0.35f);
                    tempAcc += s * 0.35f;
                    satAcc -= s * 0.18f;
                }
            }
            else if (norm == "monochrome")
            {
                matched = true;
                if (opts.ImportColorAndTone)
                    forceMonochrome = true;
            }
            // --- Clarity ---
            else if (norm is "clarity" or "clarity2")
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    float cs = GetFloat(kv, "ClarityStrength", 0.40f);
                    clarAcc += cs * 0.80f;
                }
            }
            // --- AmbientLight (Neutral atmospheric backlit veil -> Black Pro-Mist Diffusion; never drags tinted Bloom.fx onto skin!) ---
            else if (norm.Contains("ambientlight"))
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    // Auto-detect GShade normalized scale (alInt ~0.1..1.5, alThreshold ~0.0..1.0) vs legacy ReShade (alInt ~10.15, alThreshold ~15.0)
                    float alInt = GetFloat(kv, "alInt", 0.40f);
                    float alThresh = GetFloat(kv, "alThreshold", 0.15f);
                    float alBaseMult = GetFloat(kv, "alAdaptBaseMult", 0f);
                    bool isNormalizedScale = alInt <= 2.5f && alThresh <= 2.5f;

                    float normAl = isNormalizedScale
                        ? Math.Clamp(alInt * 1.45f, 0.05f, 1.50f)
                        : Math.Clamp(alInt / 10.0f, 0.05f, 1.45f);
                    float threshFactor = isNormalizedScale
                        ? Math.Clamp(1.15f - alThresh * 0.65f, 0.35f, 1.15f)
                        : Math.Clamp(1.15f - alThresh / 65f, 0.25f, 1.15f);
                    float effAl = normAl * threshFactor;

                    // Route AmbientLight primarily to neutral Black Pro-Mist Diffusion so it never smears
                    // a dedicated Bloom.fx's yellow fBloomTint across facial midtones!
                    proMistAcc += effAl * 0.44f;
                    proMistSpread = MathF.Max(proMistSpread, 1.35f);

                    if (hasDedicatedBloom)
                    {
                        // Dedicated Bloom (e.g. Bloom.fx) already owns threshold/tint/saturation — add only gentle highlight lift
                        bloomIntAcc += effAl * 0.25f;
                        bloomRad = MathF.Max(bloomRad, 1.35f);
                    }
                    else
                    {
                        bloomIntAcc += effAl * 0.45f;
                        bloomThresh = MathF.Min(bloomThresh, 0.42f);
                        bloomRad = MathF.Max(bloomRad, 1.35f);
                        bloomSat = 0.85f;
                        bloomBlend = 1; // Dreamy Soft Screen
                    }

                    if (opts.ImportColorAndTone)
                        blAcc += Math.Clamp(alBaseMult * 0.45f + effAl * 0.06f, 0f, 0.12f);
                }
            }
            // --- Bloom (Bloom.fx / BloomAndLensFlares / qUINT_bloom / MagicBloom / Solaris / NeoBloom / PD80_02_Bloom / PPFX_Bloom) ---
            else if (norm.Contains("bloom") || norm.Contains("solaris"))
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    hasDedicatedBloom = true;
                    float bi = GetFloat(kv, "fBloomIntensity",
                        GetFloat(kv, "BLOOM_INTENSITY",
                        GetFloat(kv, "fBloom_Amount",
                        GetFloat(kv, "BloomIntensity",
                        GetFloat(kv, "fBloomAmount", 0.65f)))));
                    float bt = GetFloat(kv, "fBloomThreshold",
                        GetFloat(kv, "BLOOM_CURVE",
                        GetFloat(kv, "fBloom_Threshold",
                        GetFloat(kv, "BloomThreshold", 0.55f))));
                    float bs = GetFloat(kv, "fBloomSaturation",
                        GetFloat(kv, "BLOOM_SAT",
                        GetFloat(kv, "fBloom_Saturation", 1.10f)));
                    int mixMode = (int)MathF.Round(GetFloat(kv, "iBloomMixmode", 0f));
                    Vector3 bTint = GetVec3(kv, "fBloomTint", Vector3.One);
                    if (bTint != Vector3.One)
                    {
                        float maxC = MathF.Max(MathF.Max(bTint.X, bTint.Y), MathF.Max(bTint.Z, 0.01f));
                        bloomTint = ClampVec3(bTint / maxC, 0.45f, 1.0f);
                    }

                    bool isBloomFx = norm == "bloom" || techNorm.Contains("bloomandlensflares");
                    float gain = isBloomFx ? 0.65f : 0.55f;
                    bloomIntAcc += Math.Clamp(bi, 0.05f, 3.0f) * gain;
                    bloomThresh = Math.Clamp(bt > 1.5f ? 0.45f : bt, 0.12f, 1.05f);
                    bloomSat = Math.Clamp(bs, 0.4f, 1.8f);
                    if (norm.Contains("magic") || norm.Contains("solaris") || mixMode >= 1 || isBloomFx)
                        bloomBlend = 1; // Dreamy Soft Screen preserves highlight creaminess without harsh blowout
                    bloomRad = MathF.Max(bloomRad, (norm.Contains("magic") || isBloomFx) ? 1.35f : 1.05f);
                    if (isBloomFx && bi > 0.75f)
                        proMistAcc += Math.Clamp((bi - 0.5f) * 0.22f, 0f, 0.35f);
                }
            }
            // --- Film Grain ---
            else if (norm.Contains("grain"))
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    float gi = GetFloat(kv, "Intensity", GetFloat(kv, "grainamount", 0.25f));
                    grainAmtAcc += Math.Clamp(gi, 0.03f, 1.0f) * 0.75f;
                    grainSize = Math.Clamp(GetFloat(kv, "Variance", 1.35f), 0.7f, 2.4f);
                    grainCol = norm.Contains("2") ? 0.35f : 0.20f;
                }
            }
            // --- Chromatic Aberration / Prism ---
            else if (norm.Contains("chromatic") || norm is "prism" or "ca")
            {
                matched = true;
                if (opts.ImportEffects)
                {
                    float shift = GetFloat(kv, "Strength", GetFloat(kv, "ChromaticShift", 0.25f));
                    caAcc += Math.Clamp(shift, 0.05f, 1.0f) * 0.45f;
                }
            }
            // --- Anti-Aliasing & Deband (SMAA, MartysMods_SMAA, FXAA, BIAA, DLAA) ---
            else if (norm.Contains("smaa") || norm is "fxaa" or "biaa" or "dlaa" or "taa")
            {
                matched = true;
                if (opts.ImportEffects)
                    aaMode = (norm.Contains("smaa") || norm is "biaa" or "dlaa") ? 2 : Math.Max(aaMode, 1);
            }
            else if (norm == "deband")
            {
                matched = true;
                snap.EnableDithering = true;
            }
            // --- Ambient Occlusion (MXAO / PPFX_SSDO) — recommend Lumia's dedicated SSGI/AO module ---
            else if (norm.Contains("mxao") || norm.Contains("ssdo") || norm.Contains("ssao"))
            {
                result.SuggestEnableSsgiAo = true;
                result.UnmappedShaders.Add(baseName);
                result.Warnings.Add($"{baseName}.fx (Ambient Occlusion) — toggle Lumia SSGI / AO in Lighting & GI for matching depth shadows.");
                continue;
            }
            // --- Depth of Field (ADOF / qUINT_dof / CinematicDOF) ---
            else if (norm.Contains("dof") || norm == "adof")
            {
                matched = true;
                if (opts.ImportOpticsDof)
                {
                    float fnum = GetFloat(kv, "FNumber", GetFloat(kv, "fADOF_HyperFocus", 2.0f));
                    snap.Optics.FNumber = Math.Clamp(fnum is >= 1.2f and <= 16f ? fnum : 2.0f, 1.2f, 16f);
                    snap.Optics.Blades = Math.Clamp((int)MathF.Round(GetFloat(kv, "iADOF_ShapeVertices", 7f)), 5, 11);
                    result.SuggestEnableDof = true;
                }
                else
                {
                    result.Warnings.Add($"{baseName}.fx detected — check 'Include Lens DoF' if you want to import Depth of Field too.");
                }
            }

            if (matched)
            {
                result.MatchedShaders.Add(baseName);
            }
            else
            {
                result.UnmappedShaders.Add(baseName);
            }
        }

        result.MatchedShaderCount = result.MatchedShaders.Count;

        // 3. Soft-compress & apply Strength scaling into ColorGradingSnapshot
        static float SoftCompress(float v, float limit)
        {
            if (MathF.Abs(v) < 1e-4f) return 0f;
            return MathF.Tanh(v / limit) * limit;
        }

        if (opts.ImportColorAndTone && !result.Used3DLutBake)
        {
            snap.Exposure    = Math.Clamp(SoftCompress(expAcc * str, 1.8f), -2.5f, 2.5f);
            snap.Contrast    = Math.Clamp(SoftCompress(conAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Temperature = Math.Clamp(SoftCompress(tempAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Tint        = Math.Clamp(SoftCompress(tintAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Highlights  = Math.Clamp(SoftCompress(hiAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Shadows     = Math.Clamp(SoftCompress(shAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Whites      = Math.Clamp(SoftCompress(whAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Blacks      = Math.Clamp(SoftCompress(blAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Vibrance    = Math.Clamp(SoftCompress(vibAcc * str, 0.85f), -1.0f, 1.0f);
            snap.Saturation  = forceMonochrome ? -1.0f : Math.Clamp(SoftCompress(satAcc * str, 0.85f), -1.0f, 1.0f);

            if (touchedWheels)
            {
                snap.LiftColor  = ClampVec3(new Vector3(0.5f) + liftDelta * str, 0.05f, 0.95f);
                snap.GammaColor = ClampVec3(new Vector3(0.5f) + gammaDelta * str, 0.05f, 0.95f);
                snap.GainColor  = ClampVec3(new Vector3(0.5f) + gainDelta * str, 0.05f, 0.95f);
                snap.WheelsStrength = Math.Clamp(0.45f * str, 0.15f, 0.85f);
            }

            if (snap.EnableUserHSL)
            {
                // Soft-compress stacked 6-band HSL so SelectiveColor + Lightroom + MultiLUT never drain bands to greyscale!
                for (int b = 0; b < 6; b++)
                {
                    Vector3 v = snap.UserHSL[b];
                    float satLimit = v.Y < 0f ? 0.48f : 0.65f;
                    snap.UserHSL[b] = new Vector3(
                        Math.Clamp(SoftCompress(v.X, 0.55f), -0.80f, 0.80f),
                        Math.Clamp(SoftCompress(v.Y, satLimit), -0.52f, 0.75f),
                        Math.Clamp(SoftCompress(v.Z, 0.50f), -0.60f, 0.60f));
                }
            }
        }

        if (opts.ImportEffects)
        {
            // When Base 3D LUT is baked, dial back post-LUT Pro-Mist & Bloom slightly (~25-30%) so table lamps,
            // window frames & hair edges match the original preset without excessive white spill.
            float bloomScale   = result.Used3DLutBake ? 0.75f : 1.0f;
            float proMistScale = result.Used3DLutBake ? 0.70f : 1.0f;

            snap.Clarity = Math.Clamp(SoftCompress(clarAcc * str, 0.80f), -1.0f, 1.0f);
            if (bloomIntAcc > 0.005f)
            {
                snap.BloomIntensity  = Math.Clamp(SoftCompress(bloomIntAcc * bloomScale * str, 1.45f), 0f, 2.2f);
                snap.BloomThreshold  = bloomThresh;
                snap.BloomRadius     = bloomRad;
                snap.BloomSaturation = bloomSat;
                snap.BloomBlendMode  = bloomBlend;
                snap.BloomTint       = bloomTint;
            }
            if (proMistAcc > 0.005f)
            {
                snap.ProMistStrength = Math.Clamp(SoftCompress(proMistAcc * proMistScale * str, 0.42f), 0f, 0.48f);
                snap.ProMistSpread   = Math.Clamp(proMistSpread, 0.6f, 1.6f);
            }
            if (grainAmtAcc > 0.005f)
            {
                snap.GrainAmount = Math.Clamp(grainAmtAcc * str, 0f, 0.85f);
                snap.GrainSize   = grainSize;
                snap.GrainColor  = grainCol;
            }
            if (caAcc > 0.005f)
                snap.CaStrength = Math.Clamp(caAcc * str, 0f, 0.85f);
            if (aaMode > 0)
            {
                snap.AaMode = aaMode;
                snap.AaSharpness = Math.Clamp(sharpAcc * str, 0f, 0.85f);
            }
        }

        // 4. Build concise human-readable preview table for the animated flyout
        BuildPreviewTable(result);

        return result;
    }

    private static void BuildPreviewTable(ColorLabTranslationResult r)
    {
        var s = r.Snapshot;
        if (r.Used3DLutBake)
            r.PreviewValues.Add(new("3D LUT", "Baked Base", $"32³ ({r.BakedColorShaderCount} fx · {s.BaseLutStrength * 100f:F0}%)"));
        if (MathF.Abs(s.Exposure) > 0.01f)    r.PreviewValues.Add(new("Tone", "Exposure", $"{s.Exposure:+0.00;-0.00} EV"));
        if (MathF.Abs(s.Contrast) > 0.01f)    r.PreviewValues.Add(new("Tone", "Contrast", $"{s.Contrast:+0.00;-0.00}"));
        if (MathF.Abs(s.Temperature) > 0.01f || MathF.Abs(s.Tint) > 0.01f)
            r.PreviewValues.Add(new("WB", "Temp / Tint", $"{s.Temperature:+0.00;-0.00} / {s.Tint:+0.00;-0.00}"));
        if (MathF.Abs(s.Highlights) > 0.01f || MathF.Abs(s.Shadows) > 0.01f)
            r.PreviewValues.Add(new("Tone", "Hi / Shad", $"{s.Highlights:+0.00;-0.00} / {s.Shadows:+0.00;-0.00}"));
        if (MathF.Abs(s.Whites) > 0.01f || MathF.Abs(s.Blacks) > 0.01f)
            r.PreviewValues.Add(new("Levels", "Wh / Blk", $"{s.Whites:+0.00;-0.00} / {s.Blacks:+0.00;-0.00}"));
        if (MathF.Abs(s.Vibrance) > 0.01f || MathF.Abs(s.Saturation) > 0.01f)
            r.PreviewValues.Add(new("Color", "Vib / Sat", $"{s.Vibrance:+0.00;-0.00} / {s.Saturation:+0.00;-0.00}"));
        if (s.EnableUserHSL)                  r.PreviewValues.Add(new("HSL", "6-Band HSL", "Active"));
        if (!string.IsNullOrWhiteSpace(r.DistilledLutInfo))
        {
            int paren = r.DistilledLutInfo.IndexOf('(');
            string shortLut = paren > 0 ? r.DistilledLutInfo[..paren].Trim() : r.DistilledLutInfo;
            r.PreviewValues.Add(new("LUT", "3D Distilled", shortLut));
        }
        if (s.TonemapMode > 0)
        {
            string tmName = s.TonemapMode switch { 1 => "AgX", 2 => "ACES", 3 => "Neutral", 4 => "SoftPrint", _ => "None" };
            r.PreviewValues.Add(new("Filmic", "Tonemap", $"{tmName} ({s.TonemapBlend * 100f:F0}%)"));
        }
        if (MathF.Abs(s.Clarity) > 0.01f)     r.PreviewValues.Add(new("Detail", "Clarity", $"{s.Clarity:+0.00;-0.00}"));
        if (s.BloomIntensity > 0.01f)         r.PreviewValues.Add(new("Glow", "HDR Bloom", $"{s.BloomIntensity:0.00} ({(s.BloomBlendMode == 1 ? "Soft" : "Filmic")})"));
        if (s.ProMistStrength > 0.01f)        r.PreviewValues.Add(new("Optical", "Pro-Mist", $"{s.ProMistStrength * 100f:F0}%"));
        if (Vector3.DistanceSquared(s.LiftColor, new Vector3(0.5f)) > 0.001f ||
            Vector3.DistanceSquared(s.GammaColor, new Vector3(0.5f)) > 0.001f ||
            Vector3.DistanceSquared(s.GainColor, new Vector3(0.5f)) > 0.001f)
            r.PreviewValues.Add(new("Wheels", "Lift/Gam/Gain", $"{s.WheelsStrength * 100f:F0}%"));
        if (s.GrainAmount > 0.01f)            r.PreviewValues.Add(new("Film", "Grain", $"{s.GrainAmount:0.00}"));
        if (MathF.Abs(s.CaStrength) > 0.01f)  r.PreviewValues.Add(new("Optics", "Prism CA", $"{s.CaStrength:0.00}"));
        if (s.AaMode > 0)                     r.PreviewValues.Add(new("AA", "Edge AA + CAS", $"{(s.AaMode == 2 ? "Ultra" : "Crisp")} / {s.AaSharpness:0.00}"));
        if (r.SuggestEnableDof)               r.PreviewValues.Add(new("Lens", "Optics DoF", $"f/{s.Optics.FNumber:0.0} ({s.Optics.Blades} bl)"));
    }

    private static float GetFloat(Dictionary<string, string> kv, string key, float fallback)
    {
        if (!kv.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw))
            return fallback;
        int comma = raw.IndexOf(',');
        string first = comma > 0 ? raw[..comma].Trim() : raw.Trim();
        return float.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v)
            ? v
            : fallback;
    }

    private static Vector3 GetVec3(Dictionary<string, string> kv, string key, Vector3 fallback)
    {
        if (!kv.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw))
            return fallback;
        string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 3) return fallback;
        if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) &&
            float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z))
            return new Vector3(x, y, z);
        return fallback;
    }

    private static Vector3 ClampVec3(Vector3 v, float lo, float hi)
        => new(Math.Clamp(v.X, lo, hi), Math.Clamp(v.Y, lo, hi), Math.Clamp(v.Z, lo, hi));

    private static Vector3 HslToRgbHelper(float h, float s, float l)
    {
        static float Hue2Rgb(float p, float q, float t)
        {
            if (t < 0f) t += 1f;
            if (t > 1f) t -= 1f;
            if (t < 1f / 6f) return p + (q - p) * 6f * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }
        if (s <= 1e-5f) return new Vector3(l);
        float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
        float p = 2f * l - q;
        return new Vector3(Hue2Rgb(p, q, h + 1f / 3f), Hue2Rgb(p, q, h), Hue2Rgb(p, q, h - 1f / 3f));
    }

    private static void RgbToHslHelper(Vector3 c, out float h, out float s, out float l)
    {
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        float min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        l = (max + min) * 0.5f;
        float d = max - min;
        if (d <= 1e-5f) { h = 0f; s = 0f; return; }
        s = l > 0.5f ? d / MathF.Max(2f - max - min, 1e-5f) : d / MathF.Max(max + min, 1e-5f);
        if (max == c.X) h = ((c.Y - c.Z) / d + (c.Y < c.Z ? 6f : 0f)) / 6f;
        else if (max == c.Y) h = ((c.Z - c.X) / d + 2f) / 6f;
        else h = ((c.X - c.Y) / d + 4f) / 6f;
    }

    private static int GetIntFromDict(Dictionary<string, string> dict, string key, int fallback)
    {
        if (!dict.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw))
            return fallback;
        int comma = raw.IndexOf(',');
        string first = comma > 0 ? raw[..comma].Trim() : raw.Trim();
        return int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : fallback;
    }

    private static List<string> ResolveLutTextureNames(string normShader, Dictionary<string, string> preproc, Dictionary<string, string> kv, int srcIdx = 0)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? n)
        {
            if (string.IsNullOrWhiteSpace(n)) return;
            string cleaned = n.Trim().Trim('"', '\'');
            if (cleaned.Length > 0 && seen.Add(cleaned))
                names.Add(cleaned);
        }

        string[] keys =
        [
            "fLUT_TextureName",
            "MultiLUT_TextureName",
            "LUT_TextureName",
            "LUT_TEXTURE_NAME",
            "fLUT_TexName",
            "MultiLUT_TexName",
        ];

        foreach (string k in keys)
        {
            if (kv.TryGetValue(k, out string? v)) Add(v);
            if (preproc.TryGetValue(k, out string? pv)) Add(pv);
        }

        if (normShader.Contains("multilut"))
        {
            if (srcIdx > 0)
            {
                Add($"MultiLUT_atlas{srcIdx + 1}.png");
                Add($"MultiLUT_atlas{srcIdx}.png");
            }
            else
            {
                Add("MultiLUT_atlas1.png");
                Add("MultiLUT.png");
                Add("MultiLUT_atlas2.png");
            }
        }
        else if (normShader.Contains("prod80") || normShader.Contains("pd80"))
        {
            if (srcIdx == 0)
            {
                Add("pd80_lut.png");
                Add("lut.png");
            }
        }
        else if (srcIdx == 0)
        {
            Add("lut.png");
        }

        return names;
    }
}
