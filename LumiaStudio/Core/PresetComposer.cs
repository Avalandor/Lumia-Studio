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
    ExternalDof             = 1u << 1, // ADOF / CinematicDOF / qUINT_dof / MagicDOF / MartysMods_DOF active while Lumia DoF is ON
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
/// Auto-detects the active preset from ReShade.ini / GShade.ini (by newest LastWriteTimeUtc) and merges selected
/// Lumia Studio modules in unified optical rendering order without touching any external shader's parameter sections.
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

        // Check both ReShade.ini and GShade.ini, prioritizing whichever was modified most recently.
        var candidates = new List<(string Name, string FullPath, DateTime LastWriteUtc)>(2);
        string[] iniNames = ["ReShade.ini", "GShade.ini"];
        foreach (string iniName in iniNames)
        {
            string iniPath = Path.Combine(reshadeBasePath, iniName);
            if (!File.Exists(iniPath))
                continue;
            DateTime mtime = DateTime.MinValue;
            try { mtime = File.GetLastWriteTimeUtc(iniPath); } catch { }
            candidates.Add((iniName, iniPath, mtime));
        }

        candidates.Sort((a, b) => b.LastWriteUtc.CompareTo(a.LastWriteUtc));

        foreach (var cand in candidates)
        {
            try
            {
                bool inGeneral = false;
                foreach (string rawLine in File.ReadLines(cand.FullPath))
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
                        sourceIni = cand.Name;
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
        string u = token.Trim().ToUpperInvariant();
        if (u.Contains("ADOF") || u.Contains("CINEMATICDOF") || u.Contains("QUINT_DOF")
            || u.Contains("MAGICDOF") || u.Contains("MATSODOF") || u.Contains("RINGDOF")
            || u.Contains("GP65CJ042DOF") || u.Contains("MARTYMCFLY") || u.Contains("MARTYSMODS_DOF")
            || u.Contains("DEPTHOFFIELD") || u.Contains("FOCALDOF") || u.Contains("LIGHTDOF")
            || u.Contains("PIRATE_DEPTH_DOF") || u.Contains("DEPTHSHARPENSTATICDOF"))
            return true;

        int at = u.IndexOf('@');
        if (at >= 0)
        {
            string fx = u[(at + 1)..];
            if (fx.Equals("DOF.FX", StringComparison.Ordinal))
                return true;
        }
        return u.Equals("DOF.FX", StringComparison.Ordinal);
    }

    public static bool IsExternalVerticalPreview(string token)
    {
        if (IsLumiaTechnique(token)) return false;
        string u = token.ToUpperInvariant();
        return u.Contains("VERTICALPREVIEW");
    }

    /// <summary>
    /// Unified optical pipeline rank table — mirrors ComputeLumiaSortRank() in ComposerChannel.hpp.
    /// </summary>
    public static int ComputeSortRank(string token)
    {
        string u = token.Trim().ToUpperInvariant();
        int at = u.IndexOf('@');
        string tech = at >= 0 ? u[..at] : u;
        string fx   = at >= 0 ? u[(at + 1)..] : string.Empty;

        // 90: UI mask / RestoreUI (check BEFORE KeepUI because FFRestoreUI lives in @KeepUI.fx!)
        if (tech.Contains("RESTOREUI") || u.Contains("UIMASK_BOTTOM")) return 90;

        // -10: UI mask / KeepUI capture (must precede all effects when Native Pre-UI is OFF)
        if (tech.Contains("KEEPUI") || u.Contains("UIMASK_TOP")) return -10;

        // 0: Pre-pass optical flow / normal analysis
        if (u.Contains("LAUNCHPAD")) return 0;

        // 1-2: Lumia 3D GI & Studio Lighting (matches LumiaStudio_Master.ini)
        if (u.Contains("LUMIA_SSGI_STUDIO")) return 1;
        if (u.Contains("LUMIA_STUDIOLIGHT")) return 2;

        // 3: External AO / GI
        if (u.Contains("MXAO") || u.Contains("PPFXSSDO") || u.Contains("RTGI")
            || u.Contains("SSAO") || u.Contains("HBAO") || u.Contains("ZN_GI")
            || u.Contains("ZN_SDIL") || u.Contains("PIRATE_DEPTH_GI") || u.Contains("UBER_RT")
            || u.Contains("NGLIGHTING") || u.Contains("MARTYSMODS_NEWGI")
            || u.Contains("MARTYSMODS_SPECGI") || u.Contains("MARTYSMODS_RELIGHT"))
            return 3;

        // 4-6: Lumia Atmosphere, Stage & Particles (matches LumiaStudio_Master.ini)
        if (u.Contains("LUMIA_GODRAYS"))    return 4;
        if (u.Contains("LUMIA_STAGEDEPTH")) return 5;
        if (u.Contains("LUMIA_PARTICLES"))  return 6;

        // 7: External Anti-Aliasing
        if (u.Contains("FXAA") || u.Contains("SMAA") || u.Contains("CMAA")
            || u.Contains("ANTIALIAS") || u.Contains("HQAA") || u.Contains("DLAA")
            || u.Contains("TFAA") || u.Contains("NFAA") || u.Contains("BIAA")
            || tech.Equals("TAA", StringComparison.Ordinal)
            || fx.Equals("TAA.FX", StringComparison.Ordinal))
            return 7;

        // 8: Optical DoF (Lumia OpticsDoF & External DoF)
        if (u.Contains("LUMIA_OPTICSDOF") || IsExternalDof(token))
            return 8;

        // 9: Lumia ColorStudio (runs before external LUT/Sharpen/Finishing to keep Engine v2 Pre-Tonemap HDR intact)
        if (u.Contains("LUMIA_COLORSTUDIO")) return 9;

        // 100: Final 90-degree vertical viewport rotation (always last)
        if (u.Contains("LUMIA_VERTICALPREVIEW")) return 100;

        // 50: External Bloom, LUT, Grading, Sharpen (original relative order preserved)
        return 50;
    }

    private static string NormalizeDedupKey(string token)
    {
        string trimmed = token.Trim();
        int at = trimmed.IndexOf('@');
        if (at > 0)
            return trimmed[..at].Trim();
        return trimmed;
    }

    public static string ComposePresetContent(string iniContent, PresetComposeOptions opts, out PresetComposeSummary summary)
    {
        var result = new PresetComposeSummary();
        summary = result;
        string newline = iniContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = iniContent.Replace("\r\n", "\n").Split('\n');

        var lumiaSelected = new List<string>();
        if (opts.IncludeSsgi)            lumiaSelected.Add(TechSsgi);
        if (opts.IncludeLighting)        lumiaSelected.Add(TechStudioLight);
        if (opts.IncludeGodRays)         lumiaSelected.Add(TechGodRays);
        if (opts.IncludeStageDepth)      lumiaSelected.Add(TechStageDepth);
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

        List<string> MergeTokenList(string rawCsv, bool dropConflicts, bool countStats)
        {
            var externals = new List<string>();
            var exactSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bareToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (string part in rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string tok = part.Trim();
                if (tok.Length == 0 || IsLumiaTechnique(tok))
                    continue;
                if (dropConflicts && ShouldDropExternal(tok))
                {
                    if (countStats) result.RemovedConflictCount++;
                    continue;
                }

                if (!exactSeen.Add(tok))
                    continue;

                bool hasAt = tok.IndexOf('@') > 0;
                string normKey = NormalizeDedupKey(tok);

                if (hasAt)
                {
                    // If a bare "Tech" was seen earlier, upgrade it in place to "Tech@File.fx";
                    // keep distinct "Tech@A.fx" and "Tech@B.fx" separate.
                    if (bareToIdx.TryGetValue(normKey, out int existingIdx) && externals[existingIdx].IndexOf('@') < 0)
                    {
                        externals[existingIdx] = tok;
                    }
                    else
                    {
                        if (!bareToIdx.ContainsKey(normKey))
                            bareToIdx[normKey] = externals.Count;
                        externals.Add(tok);
                    }
                }
                else
                {
                    if (!bareToIdx.ContainsKey(normKey))
                    {
                        bareToIdx[normKey] = externals.Count;
                        externals.Add(tok);
                    }
                }
            }

            if (countStats)
                result.PreservedExternalCount = externals.Count;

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
        List<string>? mergedTechniques = null;
        var outLines = new List<string>(lines.Length + 4);

        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                inRoot = false;

            if (inRoot && trimmed.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase))
            {
                mergedTechniques = MergeTokenList(trimmed["Techniques=".Length..], dropConflicts: true, countStats: true);
                outLines.Add("Techniques=" + string.Join(',', mergedTechniques));
                foundTechniques = true;
                continue;
            }

            if (inRoot && trimmed.StartsWith("TechniqueSorting=", StringComparison.OrdinalIgnoreCase))
            {
                // Preserve non-active / conflicting externals in TechniqueSorting= so the user's overlay ordering stays intact
                var mergedSorting = MergeTokenList(trimmed["TechniqueSorting=".Length..], dropConflicts: false, countStats: false);
                outLines.Add("TechniqueSorting=" + string.Join(',', mergedSorting));
                foundSorting = true;
                continue;
            }

            outLines.Add(line);
        }

        if (!foundTechniques)
        {
            mergedTechniques = MergeTokenList(string.Empty, dropConflicts: true, countStats: true);
            outLines.Insert(0, "Techniques=" + string.Join(',', mergedTechniques));
        }

        if (!foundSorting)
        {
            // Reuse the merged active technique list so all external shaders are preserved in TechniqueSorting=
            var fallbackSorting = mergedTechniques ?? MergeTokenList(string.Empty, dropConflicts: false, countStats: false);
            int insertIdx = outLines.FindIndex(l => l.TrimStart().StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase));
            outLines.Insert(insertIdx >= 0 ? insertIdx + 1 : 0, "TechniqueSorting=" + string.Join(',', fallbackSorting));
        }

        return string.Join(newline, outLines);
    }

    public static bool IsMasterPresetPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.GetFileName(path.Trim()).Equals("LumiaStudio_Master.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns true if a trimmed INI root line matches ReShade's per-technique hotkey pattern:
    /// <c>Key&lt;Technique&gt;@&lt;Effect.fx&gt;=...</c>.
    /// </summary>
    public static bool IsRootTechniqueHotkeyLine(string trimmedLine)
    {
        if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.Length < 7)
            return false;
        if (!trimmedLine.StartsWith("Key", StringComparison.OrdinalIgnoreCase))
            return false;
        int eqIdx = trimmedLine.IndexOf('=');
        if (eqIdx <= 4)
            return false;
        int atIdx = trimmedLine.IndexOf('@', 3, eqIdx - 3);
        // Must have non-empty technique name after "Key" and non-empty effect name after '@'
        return atIdx > 3 && atIdx < eqIdx - 1;
    }

    /// <summary>
    /// Removes all <c>Key&lt;Technique&gt;@&lt;Effect.fx&gt;=...</c> lines strictly in the root INI header
    /// (before the first <c>[section]</c>), leaving Techniques=, TechniqueSorting=, PreprocessorDefinitions=,
    /// and all <c>[*.fx]</c> sections completely untouched.
    /// </summary>
    public static string StripRootTechniqueHotkeys(string iniContent, out int removedCount)
    {
        removedCount = 0;
        if (string.IsNullOrEmpty(iniContent))
            return iniContent;

        string newline = iniContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = iniContent.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>(lines.Length);
        bool inRoot = true;

        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                inRoot = false;

            if (inRoot && IsRootTechniqueHotkeyLine(trimmed))
            {
                removedCount++;
                continue;
            }

            outLines.Add(line);
        }

        return removedCount > 0 ? string.Join(newline, outLines) : iniContent;
    }

    /// <summary>
    /// Sanitizes <c>LumiaStudio_Master.ini</c> in place (atomic .tmp swap, UTF-8 no BOM) by stripping
    /// any stray root-level <c>Key&lt;Tech&gt;@&lt;Effect.fx&gt;=</c> lines. Refuses non-Master preset paths.
    /// </summary>
    public static bool TrySanitizeMasterPresetHotkeys(string? iniPath, out int removedCount)
    {
        removedCount = 0;
        if (string.IsNullOrWhiteSpace(iniPath) || !IsMasterPresetPath(iniPath) || !File.Exists(iniPath))
            return false;

        string tmpPath = string.Empty;
        try
        {
            string fullPath = Path.GetFullPath(iniPath);
            string original = File.ReadAllText(fullPath, Encoding.UTF8);
            string cleaned  = StripRootTechniqueHotkeys(original, out removedCount);
            if (removedCount <= 0)
                return true;

            tmpPath = fullPath + ".tmp";
            File.WriteAllText(tmpPath, cleaned, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, fullPath, overwrite: true);
            tmpPath = string.Empty;
            return true;
        }
        catch
        {
            if (!string.IsNullOrEmpty(tmpPath) && File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            return false;
        }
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

        string tmpPath = string.Empty;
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
            }

            bool isOverwritingSource = outputPath.Equals(srcFull, StringComparison.OrdinalIgnoreCase);
            if (isOverwritingSource)
            {
                string bakPath = srcFull + ".bak";
                File.Copy(srcFull, bakPath, overwrite: true);
            }

            string original = File.ReadAllText(srcFull, Encoding.UTF8);
            string composed = ComposePresetContent(original, opts, out summary);
            if (IsMasterPresetPath(outputPath))
                composed = StripRootTechniqueHotkeys(composed, out _);

            // Atomic write (.tmp -> move) to prevent partial writes racing with GShade AutoSavePreset
            tmpPath = outputPath + ".tmp";
            File.WriteAllText(tmpPath, composed, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, outputPath, overwrite: true);
            tmpPath = string.Empty;

            string modeNote = isOverwritingSource ? "Updated preset (backup .bak saved)" : "Saved safe copy";
            string conflictNote = summary.RemovedConflictCount > 0 ? $", {summary.RemovedConflictCount} conflict(s) cleaned" : string.Empty;
            message = $"{modeNote}: {Path.GetFileName(outputPath)} ({summary.AddedLumiaCount} Lumia + {summary.PreservedExternalCount} external{conflictNote}). Select it in ReShade to activate!";
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(tmpPath) && File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            message = $"Preset Compose failed: {ex.Message}";
            return false;
        }
    }
}
