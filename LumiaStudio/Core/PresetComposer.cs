using System.Text;

namespace LumiaStudio;

/// <summary>
/// Live Mix &amp; Match conflict flags reported by the C++ Bridge via HSBridgeStatusV1.Pad (zero ABI break).
/// </summary>
[Flags]
public enum MixMatchConflictFlags : uint
{
    None                    = 0u,
    ExternalKeepUi          = 1u << 0, // KeepUI / UIMask active while Native Pre-UI is ON
    ExternalDof             = 1u << 1, // ADOF / CinematicDOF / qUINT_dof / MagicDOF active while Lumia DoF is ON
    ExternalVerticalPreview = 1u << 2, // External VerticalPreviewer.fx active while Lumia VerticalPreview is ON
    ExternalColorAboveLumia = 1u << 3, // External LUT/Lightroom/Curves active above Lumia_ColorStudio
    VerticalPreviewNotLast  = 1u << 4, // Lumia_VerticalPreview is active but another technique runs after it
}

public sealed class PresetComposeOptions
{
    public bool IncludeLighting { get; set; } = true;
    public bool IncludeSsgi { get; set; } = true;
    public bool IncludeStageDepth { get; set; } = true;
    public bool IncludeGodRays { get; set; } = true;
    public bool IncludeParticles { get; set; } = true;
    public bool IncludeOpticsDof { get; set; } = true;
    public bool IncludeColorStudio { get; set; } = false; // Default OFF for Companion Mix & Match
    public bool IncludeVerticalPreview { get; set; } = true;
    public bool SaveAsSafeCopy { get; set; } = true;      // Saves PresetName_Lumia.ini (never overwrites original)
    public bool DisableConflictingExternal { get; set; } = true;
    public bool NativePreUiEnabled { get; set; } = true;
}

public sealed class PresetComposeSummary
{
    public int AddedLumiaCount { get; set; }
    public int PreservedExternalCount { get; set; }
    public int RemovedConflictCount { get; set; }
}

/// <summary>
/// Pure-logic (zero-Dalamud) Preset Composer for seamless Mix &amp; Match with external ReShade / GShade presets.
/// Auto-detects the active preset from ReShade.ini / GShade.ini and merges selected Lumia Studio modules
/// in optimal rendering order (StudioLight/SSGI at top, Optics/Stage/GodRays/Particles in middle,
/// VerticalPreview at bottom) without touching any external shader's parameter sections.
/// </summary>
public static class PresetComposer
{
    public const string TechStudioLight     = "Lumia_StudioLight@Lumia_StudioLight.fx";
    public const string TechSsgi            = "Lumia_SSGI_Studio@Lumia_SSGI_Studio.fx";
    public const string TechStageDepth      = "Lumia_StageDepth@Lumia_StageDepth.fx";
    public const string TechGodRays         = "Lumia_GodRays@Lumia_GodRays.fx";
    public const string TechParticles       = "Lumia_Particles@Lumia_Particles.fx";
    public const string TechOpticsDof       = "Lumia_OpticsDOF@Lumia_OpticsDOF.fx";
    public const string TechColorStudio     = "Lumia_ColorStudio@Lumia_ColorStudio.fx";
    public const string TechVerticalPreview = "Lumia_VerticalPreview@Lumia_VerticalPreview.fx";

    private static readonly HashSet<string> AllLumiaTechs = new(StringComparer.OrdinalIgnoreCase)
    {
        TechStudioLight, TechSsgi, TechStageDepth, TechGodRays,
        TechParticles, TechOpticsDof, TechColorStudio, TechVerticalPreview,
        "Lumia_StudioLight", "Lumia_SSGI_Studio", "Lumia_StageDepth", "Lumia_GodRays",
        "Lumia_Particles", "Lumia_OpticsDOF", "Lumia_ColorStudio", "Lumia_VerticalPreview",
    };

    public static bool TryDetectActivePresetPath(string reshadeBasePath, out string presetPath, out string sourceIni)
    {
        presetPath = string.Empty;
        sourceIni = string.Empty;
        if (string.IsNullOrWhiteSpace(reshadeBasePath) || !Directory.Exists(reshadeBasePath))
            return false;

        string[] iniNames = ["ReShade.ini", "GShade.ini"];
        foreach (string iniName in iniNames)
        {
            string iniPath = Path.Combine(reshadeBasePath, iniName);
            if (!File.Exists(iniPath))
                continue;

            try
            {
                bool inGeneral = false;
                foreach (string rawLine in File.ReadLines(iniPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                        continue;

                    if (line[0] == '[' && line[^1] == ']')
                    {
                        inGeneral = line.Equals("[GENERAL]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (!inGeneral || !line.StartsWith("PresetPath=", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string raw = line["PresetPath=".Length..].Trim().Trim('"');
                    if (string.IsNullOrWhiteSpace(raw))
                        continue;

                    string resolved = Path.IsPathRooted(raw)
                        ? raw
                        : Path.GetFullPath(Path.Combine(reshadeBasePath, raw));
                    if (File.Exists(resolved))
                    {
                        presetPath = resolved;
                        sourceIni = iniName;
                        return true;
                    }
                }
            }
            catch { }
        }

        return false;
    }

    public static bool IsLumiaTechnique(string token)
    {
        string t = token.Trim();
        if (t.Length == 0) return false;
        if (AllLumiaTechs.Contains(t)) return true;
        int at = t.IndexOf('@');
        if (at > 0 && AllLumiaTechs.Contains(t[..at])) return true;
        return t.StartsWith("Lumia_", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsExternalKeepUi(string token)
    {
        string u = token.ToUpperInvariant();
        return u.Contains("KEEPUI") || u.Contains("UIMASK") || u.Contains("RESTOREUI");
    }

    public static bool IsExternalDof(string token)
    {
        if (IsLumiaTechnique(token)) return false;
        string u = token.ToUpperInvariant();
        return u.Contains("ADOF") || u.Contains("CINEMATICDOF") || u.Contains("QUINT_DOF")
            || u.Contains("MAGICDOF") || u.Contains("MATSODOF") || u.Contains("RINGDOF")
            || u.Contains("GP65CJ042DOF") || u.Contains("MARTYSMCFY_DOF");
    }

    public static bool IsExternalVerticalPreview(string token)
    {
        if (IsLumiaTechnique(token)) return false;
        string u = token.ToUpperInvariant();
        return u.Contains("VERTICALPREVIEW");
    }

    public static int ComputeSortRank(string token)
    {
        string u = token.ToUpperInvariant();
        if (u.Contains("LAUNCHPAD"))             return 0;
        if (u.Contains("LUMIA_STUDIOLIGHT"))     return 1;
        if (u.Contains("LUMIA_SSGI_STUDIO"))     return 2;
        if (u.Contains("MXAO") || u.Contains("PPFXSSDO") || u.Contains("RTGI") || u.Contains("SSAO") || u.Contains("HBAO"))
            return 3;
        if (u.Contains("LUMIA_STAGEDEPTH"))      return 4;
        if (u.Contains("LUMIA_GODRAYS"))         return 5;
        if (u.Contains("LUMIA_PARTICLES"))       return 6;
        if (u.Contains("FXAA") || u.Contains("SMAA") || u.Contains("CMAA") || u.Contains("ANTIALIAS"))
            return 7;
        if (u.Contains("LUMIA_OPTICSDOF"))       return 8;
        if (u.Contains("LUMIA_COLORSTUDIO"))     return 9;
        if (u.Contains("LUMIA_VERTICALPREVIEW")) return 100;
        return 50;
    }

    public static string ComposePresetContent(string iniContent, PresetComposeOptions opts, out PresetComposeSummary summary)
    {
        var result = new PresetComposeSummary();
        summary = result;
        string newline = iniContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = iniContent.Replace("\r\n", "\n").Split('\n');

        var lumiaSelected = new List<string>();
        if (opts.IncludeLighting)        lumiaSelected.Add(TechStudioLight);
        if (opts.IncludeSsgi)            lumiaSelected.Add(TechSsgi);
        if (opts.IncludeStageDepth)      lumiaSelected.Add(TechStageDepth);
        if (opts.IncludeGodRays)         lumiaSelected.Add(TechGodRays);
        if (opts.IncludeParticles)       lumiaSelected.Add(TechParticles);
        if (opts.IncludeOpticsDof)       lumiaSelected.Add(TechOpticsDof);
        if (opts.IncludeColorStudio)     lumiaSelected.Add(TechColorStudio);
        if (opts.IncludeVerticalPreview) lumiaSelected.Add(TechVerticalPreview);

        result.AddedLumiaCount = lumiaSelected.Count;

        bool ShouldDropExternal(string token)
        {
            if (!opts.DisableConflictingExternal) return false;
            if (opts.NativePreUiEnabled && IsExternalKeepUi(token)) return true;
            if (opts.IncludeOpticsDof && IsExternalDof(token)) return true;
            if (opts.IncludeVerticalPreview && IsExternalVerticalPreview(token)) return true;
            return false;
        }

        List<string> MergeTokenList(string rawCsv, bool countStats)
        {
            var externals = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string part in rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string tok = part.Trim();
                if (tok.Length == 0 || IsLumiaTechnique(tok))
                    continue;
                if (ShouldDropExternal(tok))
                {
                    if (countStats) result.RemovedConflictCount++;
                    continue;
                }
                if (seen.Add(tok))
                    externals.Add(tok);
            }

            if (countStats)
                result.PreservedExternalCount = externals.Count;

            // Combine Lumia + External and stable-sort by optical pipeline stage:
            //   Launchpad (#1) -> StudioLight/SSGI -> External AO -> Stage/GodRays/Particles
            //   -> External AA -> OpticsDOF -> ColorStudio -> External Grading/Bloom/LUT -> VerticalPreview (last)
            var combined = new List<(string Token, int Rank, int Order)>(lumiaSelected.Count + externals.Count);
            int ord = 0;
            foreach (string tok in lumiaSelected)
                combined.Add((tok, ComputeSortRank(tok), ord++));
            foreach (string tok in externals)
                combined.Add((tok, ComputeSortRank(tok), ord++));

            combined.Sort((a, b) =>
            {
                int cmp = a.Rank.CompareTo(b.Rank);
                return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
            });

            var merged = new List<string>(combined.Count);
            foreach (var item in combined)
                merged.Add(item.Token);
            return merged;
        }

        bool foundTechniques = false;
        bool foundSorting = false;
        bool inRoot = true;
        var outLines = new List<string>(lines.Length + 4);

        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                inRoot = false;

            if (inRoot && trimmed.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase))
            {
                var merged = MergeTokenList(trimmed["Techniques=".Length..], countStats: true);
                outLines.Add("Techniques=" + string.Join(',', merged));
                foundTechniques = true;
                continue;
            }

            if (inRoot && trimmed.StartsWith("TechniqueSorting=", StringComparison.OrdinalIgnoreCase))
            {
                var merged = MergeTokenList(trimmed["TechniqueSorting=".Length..], countStats: false);
                outLines.Add("TechniqueSorting=" + string.Join(',', merged));
                foundSorting = true;
                continue;
            }

            outLines.Add(line);
        }

        if (!foundTechniques)
        {
            var merged = MergeTokenList(string.Empty, countStats: true);
            outLines.Insert(0, "Techniques=" + string.Join(',', merged));
        }

        if (!foundSorting)
        {
            var merged = MergeTokenList(string.Empty, countStats: false);
            int insertIdx = outLines.FindIndex(l => l.TrimStart().StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase));
            outLines.Insert(insertIdx >= 0 ? insertIdx + 1 : 0, "TechniqueSorting=" + string.Join(',', merged));
        }

        return string.Join(newline, outLines);
    }

    public static bool TryComposePresetFile(
        string sourceIniPath,
        PresetComposeOptions opts,
        out string outputPath,
        out PresetComposeSummary summary,
        out string message)
    {
        outputPath = string.Empty;
        summary = new PresetComposeSummary();
        message = string.Empty;

        if (string.IsNullOrWhiteSpace(sourceIniPath) || !File.Exists(sourceIniPath))
        {
            message = "Selected preset file does not exist.";
            return false;
        }

        try
        {
            string srcFull = Path.GetFullPath(sourceIniPath);
            string dir = Path.GetDirectoryName(srcFull) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(srcFull);
            string ext = Path.GetExtension(srcFull);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".ini";

            if (opts.SaveAsSafeCopy)
            {
                string targetStem = stem.EndsWith("_Lumia", StringComparison.OrdinalIgnoreCase) ? stem : $"{stem}_Lumia";
                outputPath = Path.Combine(dir, targetStem + ext);
            }
            else
            {
                outputPath = srcFull;
                string bakPath = srcFull + ".bak";
                File.Copy(srcFull, bakPath, overwrite: true);
            }

            string original = File.ReadAllText(srcFull, Encoding.UTF8);
            string composed = ComposePresetContent(original, opts, out summary);
            File.WriteAllText(outputPath, composed, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string modeNote = opts.SaveAsSafeCopy ? "Saved safe copy" : "Updated preset (backup .bak saved)";
            string conflictNote = summary.RemovedConflictCount > 0 ? $", {summary.RemovedConflictCount} conflict(s) cleaned" : string.Empty;
            message = $"{modeNote}: {Path.GetFileName(outputPath)} ({summary.AddedLumiaCount} Lumia + {summary.PreservedExternalCount} external{conflictNote}). Select it in ReShade to activate!";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Preset Compose failed: {ex.Message}";
            return false;
        }
    }
}
