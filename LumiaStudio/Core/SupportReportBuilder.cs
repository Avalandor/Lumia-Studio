using System.Runtime.InteropServices;
using System.Text;

namespace LumiaStudio;

public sealed record SupportChannelReport(
    string Name,
    string Status,
    bool IsReady,
    int ErrorCount,
    string? LastError);

public sealed record SupportReportInput(
    string PluginVersion,
    string BridgeVersionFormatted,
    string BridgeLoaderState,
    string BridgeLoaderDetail,
    string? ReShadeBasePath,
    string? ShaderTargetDir,
    int ShadersInstalled,
    int ShadersTotal,
    bool AnyMissingOrOutdated,
    bool HasDuplicateOrMisplaced,
    bool InGpose,
    bool HasCamera,
    string CameraBasisSource,
    float CameraFovDeg,
    float CameraRollDeg,
    bool EngineV2Alive,
    uint SwapchainWidth,
    uint SwapchainHeight,
    string SwapchainFormat,
    string PreUiState,
    string GBufferState,
    string PreTonemapState,
    IReadOnlyList<SupportChannelReport> Channels);

/// <summary>
/// Generates a clean, privacy-safe plain-text diagnostic report ready to paste into Discord or GitHub Issues.
/// Never includes character/player names and redacts local Windows user profile paths.
/// </summary>
public static class SupportReportBuilder
{
    public static string RedactUserPath(string? rawPath, string? userProfileOverride = null)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return "(not set)";

        string profile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            string normalizedProfile = profile.TrimEnd('\\', '/');
            int idx = rawPath.IndexOf(normalizedProfile, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                return string.Concat(
                    rawPath.AsSpan(0, idx),
                    "<USER>",
                    rawPath.AsSpan(idx + normalizedProfile.Length));
            }
        }
        return rawPath;
    }

    public static string Build(SupportReportInput input)
    {
        var sb = new StringBuilder(1536);
        sb.AppendLine("```text");
        sb.AppendLine("=== Lumia Studio Support / Diagnostic Report ===");
        sb.AppendLine($"Generated (UTC) : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"Plugin Version  : v{input.PluginVersion} ({RuntimeInformation.FrameworkDescription})");
        sb.AppendLine($"OS              : {RuntimeInformation.OSDescription}");
        sb.AppendLine($"Session         : {(input.InGpose ? "In GPose" : "Outside GPose")}");
        sb.AppendLine();

        sb.AppendLine("[Bridge & Shader Setup]");
        sb.AppendLine($"  Bridge Add-on : {input.BridgeVersionFormatted} | Loader: {input.BridgeLoaderState}");
        if (!string.IsNullOrWhiteSpace(input.BridgeLoaderDetail))
            sb.AppendLine($"  Loader Detail : {RedactUserPath(input.BridgeLoaderDetail)}");
        sb.AppendLine($"  ReShade Base  : {RedactUserPath(input.ReShadeBasePath)}");
        sb.AppendLine($"  Shader Folder : {RedactUserPath(input.ShaderTargetDir)}");
        sb.AppendLine($"  Core Shaders  : {input.ShadersInstalled}/{input.ShadersTotal} synced | Missing/Outdated: {input.AnyMissingOrOutdated} | Duplicate/Misplaced: {input.HasDuplicateOrMisplaced}");
        sb.AppendLine();

        sb.AppendLine("[Lumia Engine (Ch 8)]");
        if (input.EngineV2Alive)
        {
            sb.AppendLine($"  SwapChain     : {input.SwapchainWidth}x{input.SwapchainHeight} ({input.SwapchainFormat})");
            sb.AppendLine($"  Pre-UI        : {input.PreUiState}");
            sb.AppendLine($"  PBR G-Buffer  : {input.GBufferState}");
            sb.AppendLine($"  True HDR      : {input.PreTonemapState}");
        }
        else
        {
            sb.AppendLine("  Status        : Not Connected");
        }
        sb.AppendLine();

        sb.AppendLine("[Camera]");
        if (input.HasCamera)
            sb.AppendLine($"  Live ({input.CameraBasisSource}) | FOV: {input.CameraFovDeg:F1} deg | Roll: {input.CameraRollDeg:F1} deg");
        else
            sb.AppendLine("  Waiting for active scene camera");
        sb.AppendLine();

        sb.AppendLine("[IPC Channels]");
        foreach (var ch in input.Channels)
        {
            string errPart = ch.ErrorCount > 0 && !string.IsNullOrWhiteSpace(ch.LastError)
                ? $" | Errors: {ch.ErrorCount} (last: {ch.LastError})"
                : (ch.ErrorCount > 0 ? $" | Errors: {ch.ErrorCount}" : string.Empty);
            sb.AppendLine($"  {ch.Name,-20}: {ch.Status} (MMF: {(ch.IsReady ? "OK" : "NOT READY")}){errPart}");
        }

        sb.AppendLine("```");
        return sb.ToString();
    }
}
