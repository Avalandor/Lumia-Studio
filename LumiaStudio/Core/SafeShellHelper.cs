using System.Diagnostics;

namespace LumiaStudio;

/// <summary>
/// Safe directory launcher and filesystem helpers:
/// - ProcessStartInfo.ArgumentList (prevents explorer.exe argument injection & handles spaces)
/// - Preset filename sanitization (blocks Windows reserved device names & traversal)
/// - Directory containment checks & bounded file reads (prevents UI freezes / OOM)
/// </summary>
public static class SafeShellHelper
{
    public const long MaxPresetJsonBytes = 2L * 1024L * 1024L; // 2 MB
    public const long MaxIesFileBytes    = 4L * 1024L * 1024L; // 4 MB
    public const int  MaxIesFileLines    = 50_000;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string SanitizePresetName(string? rawName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars();
        var chars = rawName.Trim()
            .Select(c => (invalid.Contains(c) || char.IsControl(c)) ? '_' : c)
            .ToArray();
        string safe = new string(chars).Trim().TrimEnd('.');

        if (string.IsNullOrWhiteSpace(safe) || safe == "." || safe == "..")
            return fallback;

        if (WindowsReservedNames.Contains(safe))
            safe = "_" + safe;

        if (safe.Length > 100)
            safe = safe[..100].TrimEnd('.', ' ');

        return string.IsNullOrWhiteSpace(safe) ? fallback : safe;
    }

    public static bool TryResolveContainedPath(string baseDir, string fileName, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(fileName))
            return false;

        try
        {
            string baseFull = Path.GetFullPath(baseDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(baseFull, fileName));
            if (!candidate.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                return false;

            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadBoundedText(string path, long maxBytes, out string content)
    {
        content = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
                return false;
            content = File.ReadAllText(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadBoundedLines(string path, long maxBytes, int maxLines, out List<string> lines)
    {
        lines = [];
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
                return false;

            using var reader = new StreamReader(path);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (lines.Count >= maxLines)
                    return false;
                lines.Add(line);
            }
            return true;
        }
        catch
        {
            lines.Clear();
            return false;
        }
    }

    public static bool IsSafeLocalDrivePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return false;

        string trimmed = rawPath.Trim().Trim('"');
        if (trimmed.Length < 3)
            return false;

        // Reject UNC paths (\\server\share), device paths (\\?\, \\.\), and leading switches
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith('/') || trimmed.StartsWith('-'))
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
                return false;
        }

        // Require an explicit local drive letter (e.g. C:\...) and no extra colons (blocks URI schemes & ADS)
        if (!char.IsLetter(trimmed[0]) || trimmed[1] != ':' || (trimmed[2] != '\\' && trimmed[2] != '/'))
            return false;

        if (trimmed.IndexOf(':', 2) >= 0)
            return false;

        try
        {
            string full = Path.GetFullPath(trimmed);
            return full.Length >= 3 && char.IsLetter(full[0]) && full[1] == ':' && full[2] == '\\' &&
                   !full.StartsWith(@"\\", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryOpenDirectory(string? rawPath, bool createIfMissing, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "Directory path is empty.";
            return false;
        }

        string trimmed = rawPath.Trim().Trim('"');
        if (!IsSafeLocalDrivePath(trimmed))
        {
            error = "Only local filesystem directory paths (e.g. C:\\...) are allowed.";
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(trimmed);
            if (!Path.IsPathRooted(fullPath))
            {
                error = "Directory path must be rooted.";
                return false;
            }

            if (createIfMissing)
            {
                Directory.CreateDirectory(fullPath);
            }
            else if (!Directory.Exists(fullPath))
            {
                error = $"Directory does not exist: {fullPath}";
                return false;
            }

            string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (!File.Exists(explorerPath))
                explorerPath = "explorer.exe";

            var psi = new ProcessStartInfo
            {
                FileName = explorerPath,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(fullPath);
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public const string LumiaDiscordInviteUrl = "https://discord.gg/KH385eGWm4";

    /// <summary>
    /// Safely opens an external HTTPS URL in the user's default browser (strictly allows https:// only).
    /// </summary>
    public static bool TryOpenExternalUrl(string? rawUrl, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            error = "URL is empty.";
            return false;
        }

        string trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "Only https:// URLs are allowed.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
