using System.Globalization;
using System.Numerics;

namespace LumiaStudio;

public sealed record UserPresetEntry(
    string FullPath,
    string Name,
    string Group,
    string RelativeKey);

public sealed record UserPresetSnapshot(
    IReadOnlyList<string> Groups,
    IReadOnlyList<UserPresetEntry> Entries)
{
    public static readonly UserPresetSnapshot Empty = new([], []);
}

public readonly record struct PresetColorSwatch(string Name, Vector3 Color);

/// <summary>
/// Pure filesystem + color helper for subfolder-based user preset grouping (1-level deep).
/// Zero Dalamud/ImGui dependencies so it can be unit-tested directly.
/// </summary>
public static class UserPresetStore
{
    public static readonly Vector3 UngroupedColor = new(0.68f, 0.74f, 0.84f);

    public static readonly PresetColorSwatch[] ColorSwatches =
    [
        new("Sakura",   new(0.98f, 0.66f, 0.82f)),
        new("Mint",     new(0.42f, 0.90f, 0.66f)),
        new("Sky",      new(0.42f, 0.82f, 1.00f)),
        new("Gold",     new(1.00f, 0.84f, 0.32f)),
        new("Coral",    new(1.00f, 0.56f, 0.46f)),
        new("Lavender", new(0.76f, 0.60f, 1.00f)),
        new("Amber",    new(0.98f, 0.66f, 0.28f)),
        new("Silver",   new(0.74f, 0.82f, 0.92f)),
    ];

    public static UserPresetSnapshot Scan(string baseDir)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir))
            return UserPresetSnapshot.Empty;

        var groups = new List<string>();
        var entries = new List<UserPresetEntry>();

        try
        {
            // Root-level (Ungrouped) presets
            foreach (string file in Directory.GetFiles(baseDir, "*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(name)) continue;
                entries.Add(new UserPresetEntry(file, name, string.Empty, name));
            }

            // 1-level subfolders (Groups)
            foreach (string subDir in Directory.GetDirectories(baseDir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                string groupName = Path.GetFileName(subDir);
                if (string.IsNullOrWhiteSpace(groupName) || groupName.StartsWith('.'))
                    continue;

                groups.Add(groupName);

                foreach (string file in Directory.GetFiles(subDir, "*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    entries.Add(new UserPresetEntry(file, name, groupName, $"{groupName}/{name}"));
                }
            }
        }
        catch
        {
            return UserPresetSnapshot.Empty;
        }

        return new UserPresetSnapshot(groups, entries);
    }

    public static bool TryResolveSavePath(
        string baseDir,
        string? rawGroupName,
        string rawPresetName,
        string fallbackName,
        out string fullPath,
        out string safeGroup,
        out string safeName)
    {
        fullPath = string.Empty;
        safeGroup = string.Empty;
        safeName = SafeShellHelper.SanitizePresetName(rawPresetName, fallbackName);

        if (string.IsNullOrWhiteSpace(baseDir))
            return false;

        string relFile;
        if (!string.IsNullOrWhiteSpace(rawGroupName))
        {
            safeGroup = SafeShellHelper.SanitizePresetName(rawGroupName, string.Empty);
            if (string.IsNullOrWhiteSpace(safeGroup))
                return false;
            relFile = Path.Combine(safeGroup, $"{safeName}.json");
        }
        else
        {
            relFile = $"{safeName}.json";
        }

        return SafeShellHelper.TryResolveContainedPath(baseDir, relFile, out fullPath);
    }

    public static bool TryCreateGroup(string baseDir, string rawGroupName, out string safeGroup, out string error)
    {
        safeGroup = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(rawGroupName))
        {
            error = "Group name cannot be empty.";
            return false;
        }

        safeGroup = SafeShellHelper.SanitizePresetName(rawGroupName, string.Empty);
        if (string.IsNullOrWhiteSpace(safeGroup))
        {
            error = "Invalid group name.";
            return false;
        }

        if (!SafeShellHelper.TryResolveContainedPath(baseDir, safeGroup, out string dirPath))
        {
            error = "Invalid group path.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(dirPath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryMoveToGroup(
        string baseDir,
        string sourceFilePath,
        string? targetGroupName,
        out string newFullPath,
        out string error)
    {
        newFullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            error = "Source preset file does not exist.";
            return false;
        }

        string fileName = Path.GetFileName(sourceFilePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            error = "Invalid preset filename.";
            return false;
        }

        string relTarget;
        if (!string.IsNullOrWhiteSpace(targetGroupName))
        {
            string safeGroup = SafeShellHelper.SanitizePresetName(targetGroupName, string.Empty);
            if (string.IsNullOrWhiteSpace(safeGroup))
            {
                error = "Invalid target group name.";
                return false;
            }
            relTarget = Path.Combine(safeGroup, fileName);
        }
        else
        {
            relTarget = fileName;
        }

        if (!SafeShellHelper.TryResolveContainedPath(baseDir, relTarget, out newFullPath))
        {
            error = "Target path is outside the preset directory.";
            return false;
        }

        if (string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(newFullPath), StringComparison.OrdinalIgnoreCase))
            return true;

        if (File.Exists(newFullPath))
        {
            string destLabel = string.IsNullOrWhiteSpace(targetGroupName) ? "Ungrouped" : targetGroupName;
            error = $"A preset named '{Path.GetFileNameWithoutExtension(fileName)}' already exists in '{destLabel}'.";
            return false;
        }

        try
        {
            string? targetDir = Path.GetDirectoryName(newFullPath);
            if (!string.IsNullOrWhiteSpace(targetDir))
                Directory.CreateDirectory(targetDir);
            File.Move(sourceFilePath, newFullPath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryDeleteEmptyGroup(string baseDir, string groupName, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(groupName))
        {
            error = "Cannot delete the root Ungrouped section.";
            return false;
        }

        string safeGroup = SafeShellHelper.SanitizePresetName(groupName, string.Empty);
        if (string.IsNullOrWhiteSpace(safeGroup) ||
            !SafeShellHelper.TryResolveContainedPath(baseDir, safeGroup, out string dirPath) ||
            !Directory.Exists(dirPath))
        {
            error = "Group folder does not exist.";
            return false;
        }

        try
        {
            if (Directory.EnumerateFileSystemEntries(dirPath).Any())
            {
                error = $"Group '{groupName}' is not empty. Move or delete its presets first.";
                return false;
            }
            Directory.Delete(dirPath, recursive: false);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string GetRelativeKey(string baseDir, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.Empty;

        string fallback = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(baseDir))
            return fallback;

        try
        {
            string rel = Path.GetRelativePath(baseDir, filePath);
            if (rel.StartsWith("..", StringComparison.Ordinal))
                return fallback;
            if (rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                rel = rel[..^5];
            return rel.Replace('\\', '/');
        }
        catch
        {
            return fallback;
        }
    }

    public static string MakeColorConfigKey(string scope, string groupName)
        => $"{scope.Trim().ToLowerInvariant()}:{groupName.Trim()}";

    public static Vector3 GetDefaultGroupColor(string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
            return UngroupedColor;

        // Deterministic FNV-1a hash (case-insensitive) into curated swatch palette
        uint hash = 2166136261u;
        foreach (char c in groupName.Trim().ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619u;
        }

        return ColorSwatches[(int)(hash % (uint)ColorSwatches.Length)].Color;
    }

    public static string FormatHexColor(Vector3 rgb)
    {
        int r = Math.Clamp((int)MathF.Round(rgb.X * 255f), 0, 255);
        int g = Math.Clamp((int)MathF.Round(rgb.Y * 255f), 0, 255);
        int b = Math.Clamp((int)MathF.Round(rgb.Z * 255f), 0, 255);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public static bool TryParseHexColor(string? hex, out Vector3 rgb)
    {
        rgb = UngroupedColor;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        string s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6)
            return false;

        if (!byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return false;
        }

        rgb = new Vector3(r / 255f, g / 255f, b / 255f);
        return true;
    }
}
