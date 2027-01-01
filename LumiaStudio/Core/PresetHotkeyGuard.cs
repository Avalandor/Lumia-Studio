using System.Globalization;
using System.Text;

namespace LumiaStudio;

/// <summary>
/// Normalized 4-integer ReShade shortcut tuple (vk, ctrl, shift, alt).
/// Modifier slots are normalized to 0/1 because ReShade/GShade may write either 1 or raw VK flags (e.g. 16).
/// </summary>
public readonly record struct ReShadeHotkey(int Vk, int Ctrl, int Shift, int Alt)
{
    public bool IsValid => Vk > 0;
}

public sealed class ReShadeGlobalHotkeys
{
    public ReShadeHotkey KeyEffects { get; init; }
    public ReShadeHotkey KeyOverlay { get; init; }
    public ReShadeHotkey KeyReload  { get; init; }

    public bool HasAny => KeyEffects.IsValid || KeyOverlay.IsValid || KeyReload.IsValid;
}

public sealed class PresetHotkeyConflict
{
    public string RawKeyName        { get; init; } = string.Empty;
    public string Technique         { get; init; } = string.Empty;
    public string EffectFile        { get; init; } = string.Empty;
    public ReShadeHotkey Hotkey     { get; init; }
    public string GlobalActionLabel { get; init; } = string.Empty;
    public string HotkeyLabel       { get; init; } = string.Empty;
}

/// <summary>
/// Passive, zero-Dalamud hotkey conflict detector and opt-in cleaner for external ReShade presets.
/// Never modifies external preset files automatically; only removes conflicting root Key&lt;Tech&gt;@&lt;File.fx&gt;= lines
/// when the user explicitly clicks "Clear Conflicting Keys".
/// </summary>
public static class PresetHotkeyGuard
{
    public static bool TryParseReShadeKey(string? raw, out ReShadeHotkey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string[] parts = raw.Split(',');
        if (parts.Length < 4)
            return false;

        if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int vk) || vk <= 0)
            return false;
        if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ctrl))
            return false;
        if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int shift))
            return false;
        if (!int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int alt))
            return false;

        key = new ReShadeHotkey(vk, ctrl != 0 ? 1 : 0, shift != 0 ? 1 : 0, alt != 0 ? 1 : 0);
        return true;
    }

    public static string FormatHotkeyLabel(ReShadeHotkey key)
    {
        if (!key.IsValid)
            return string.Empty;

        var parts = new List<string>(4);
        if (key.Ctrl  != 0) parts.Add("Ctrl");
        if (key.Shift != 0) parts.Add("Shift");
        if (key.Alt   != 0) parts.Add("Alt");
        parts.Add(FormatVirtualKey(key.Vk));
        return string.Join("+", parts);
    }

    public static string? ResolveActiveReShadeIniPath(string? reshadeBasePath)
    {
        if (string.IsNullOrWhiteSpace(reshadeBasePath) || !Directory.Exists(reshadeBasePath))
            return null;

        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        string[] names = ["ReShade.ini", "GShade.ini"];

        foreach (string name in names)
        {
            string p = Path.Combine(reshadeBasePath, name);
            if (!File.Exists(p))
                continue;
            try
            {
                DateTime wt = File.GetLastWriteTimeUtc(p);
                if (best == null || wt > bestTime)
                {
                    best = p;
                    bestTime = wt;
                }
            }
            catch
            {
                best ??= p;
            }
        }

        return best;
    }

    public static ReShadeGlobalHotkeys ReadReShadeGlobalHotkeys(string? reshadeBasePath)
    {
        string? iniPath = ResolveActiveReShadeIniPath(reshadeBasePath);
        if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath))
            return new ReShadeGlobalHotkeys();

        try
        {
            string content = File.ReadAllText(iniPath, Encoding.UTF8);
            return ParseReShadeGlobalHotkeys(content);
        }
        catch
        {
            return new ReShadeGlobalHotkeys();
        }
    }

    public static ReShadeGlobalHotkeys ParseReShadeGlobalHotkeys(string? iniContent)
    {
        if (string.IsNullOrEmpty(iniContent))
            return new ReShadeGlobalHotkeys();

        ReShadeHotkey keyEffects = default;
        ReShadeHotkey keyOverlay = default;
        ReShadeHotkey keyReload  = default;

        bool inInput = false;
        string[] lines = iniContent.Replace("\r\n", "\n").Split('\n');
        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;

            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                inInput = trimmed.Equals("[INPUT]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inInput)
                continue;

            int eq = trimmed.IndexOf('=');
            if (eq <= 0)
                continue;

            string k = trimmed[..eq].Trim();
            string v = trimmed[(eq + 1)..].Trim();

            if (k.Equals("KeyEffects", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseReShadeKey(v, out var parsed)) keyEffects = parsed;
            }
            else if (k.Equals("KeyOverlay", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseReShadeKey(v, out var parsed)) keyOverlay = parsed;
            }
            else if (k.Equals("KeyReload", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseReShadeKey(v, out var parsed)) keyReload = parsed;
            }
        }

        return new ReShadeGlobalHotkeys
        {
            KeyEffects = keyEffects,
            KeyOverlay = keyOverlay,
            KeyReload  = keyReload,
        };
    }

    public static List<PresetHotkeyConflict> FindHotkeyConflicts(string? presetIniPath, ReShadeGlobalHotkeys globals)
    {
        var list = new List<PresetHotkeyConflict>();
        if (string.IsNullOrWhiteSpace(presetIniPath) || !globals.HasAny)
            return list;
        if (PresetComposer.IsMasterPresetPath(presetIniPath) || !File.Exists(presetIniPath))
            return list;

        try
        {
            string content = File.ReadAllText(presetIniPath, Encoding.UTF8);
            return FindHotkeyConflictsInContent(content, globals);
        }
        catch
        {
            return list;
        }
    }

    public static List<PresetHotkeyConflict> FindHotkeyConflictsInContent(string? presetContent, ReShadeGlobalHotkeys globals)
    {
        var list = new List<PresetHotkeyConflict>();
        if (string.IsNullOrEmpty(presetContent) || !globals.HasAny)
            return list;

        string[] lines = presetContent.Replace("\r\n", "\n").Split('\n');
        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                break; // Root section only

            if (!PresetComposer.IsRootTechniqueHotkeyLine(trimmed))
                continue;

            int eq = trimmed.IndexOf('=');
            string keyName = trimmed[..eq].Trim();
            string valStr  = trimmed[(eq + 1)..].Trim();

            if (!TryParseReShadeKey(valStr, out var techKey))
                continue;

            string? matchedGlobal = MatchGlobalAction(techKey, globals);
            if (matchedGlobal == null)
                continue;

            int at = keyName.IndexOf('@', 3);
            string techName   = keyName.Substring(3, at - 3).Trim();
            string effectFile = keyName[(at + 1)..].Trim();

            list.Add(new PresetHotkeyConflict
            {
                RawKeyName        = keyName,
                Technique         = techName,
                EffectFile        = effectFile,
                Hotkey            = techKey,
                GlobalActionLabel = matchedGlobal,
                HotkeyLabel       = FormatHotkeyLabel(techKey),
            });
        }

        return list;
    }

    public static string RemoveConflictingHotkeysFromContent(
        string presetContent,
        IReadOnlyList<PresetHotkeyConflict> conflicts,
        out int removedCount)
    {
        removedCount = 0;
        if (string.IsNullOrEmpty(presetContent) || conflicts.Count == 0)
            return presetContent;

        var targetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < conflicts.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(conflicts[i].RawKeyName))
                targetKeys.Add(conflicts[i].RawKeyName);
        }
        if (targetKeys.Count == 0)
            return presetContent;

        string newline = presetContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = presetContent.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>(lines.Length);
        bool inRoot = true;

        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                inRoot = false;

            if (inRoot && PresetComposer.IsRootTechniqueHotkeyLine(trimmed))
            {
                int eq = trimmed.IndexOf('=');
                string keyName = trimmed[..eq].Trim();
                if (targetKeys.Contains(keyName))
                {
                    removedCount++;
                    continue;
                }
            }

            outLines.Add(line);
        }

        return removedCount > 0 ? string.Join(newline, outLines) : presetContent;
    }

    public static bool TryClearConflictingHotkeys(
        string presetIniPath,
        IReadOnlyList<PresetHotkeyConflict> conflicts,
        out int removedCount,
        out string error)
    {
        removedCount = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(presetIniPath) || !File.Exists(presetIniPath))
        {
            error = "Preset file not found.";
            return false;
        }
        if (conflicts.Count == 0)
            return true;

        string tmpPath = string.Empty;
        try
        {
            string fullPath = Path.GetFullPath(presetIniPath);
            string original = File.ReadAllText(fullPath, Encoding.UTF8);
            string updated  = RemoveConflictingHotkeysFromContent(original, conflicts, out removedCount);
            if (removedCount <= 0)
                return true;

            tmpPath = fullPath + ".tmp";
            File.WriteAllText(tmpPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, fullPath, overwrite: true);
            tmpPath = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(tmpPath) && File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            error = ex.Message;
            return false;
        }
    }

    public static string FormatConflictSummary(IReadOnlyList<PresetHotkeyConflict> conflicts)
    {
        if (conflicts.Count == 0)
            return string.Empty;

        var first = conflicts[0];
        string baseMsg = $"Hotkey conflict: {first.HotkeyLabel} is bound to {first.GlobalActionLabel} and {first.Technique} [{first.EffectFile}]";
        return conflicts.Count == 1 ? baseMsg : $"{baseMsg} (+{conflicts.Count - 1} more)";
    }

    private static string? MatchGlobalAction(ReShadeHotkey key, ReShadeGlobalHotkeys globals)
    {
        if (globals.KeyEffects.IsValid && key == globals.KeyEffects)
            return "Global Effect Toggle";
        if (globals.KeyOverlay.IsValid && key == globals.KeyOverlay)
            return "ReShade Overlay Toggle";
        if (globals.KeyReload.IsValid && key == globals.KeyReload)
            return "ReShade Reload Effects";
        return null;
    }

    private static string FormatVirtualKey(int vk)
    {
        if (vk >= 0x70 && vk <= 0x87) return $"F{vk - 0x6F}";
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x60 && vk <= 0x69) return $"Num{vk - 0x60}";

        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "CapsLock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2C => "PrintScreen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            0x91 => "ScrollLock",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _    => $"VK 0x{vk:X2}",
        };
    }
}
