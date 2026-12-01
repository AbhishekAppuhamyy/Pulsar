using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulsar.Core;

public static partial class DiagnosticSanitizer
{
    [GeneratedRegex(@"(?i)(inviteSecret|deviceSecret|accessToken|token|secret|password|privateKey)\s*""?\s*[:=]\s*""?([^""\s,}&]+)""?", RegexOptions.Compiled)]
    private static partial Regex SecretKeyValueRegex();

    [GeneratedRegex(@"(?i)Bearer\s+[A-Za-z0-9._~+/=-]+", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?i)#live-preview=[A-Za-z0-9_-]+", RegexOptions.Compiled)]
    private static partial Regex PreviewTokenFragmentRegex();

    [GeneratedRegex(@"(?i)X-Pulsar-Preview-Token\s*[:=]\s*[^\s,;]+", RegexOptions.Compiled)]
    private static partial Regex PreviewHeaderRegex();

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled)]
    private static partial Regex PemPrivateKeyRegex();

    public static string SanitizeText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        string output = PemPrivateKeyRegex().Replace(input, "[REDACTED_PRIVATE_KEY]");
        output = BearerRegex().Replace(output, "Bearer [REDACTED]");
        output = PreviewTokenFragmentRegex().Replace(output, "#live-preview=[REDACTED]");
        output = PreviewHeaderRegex().Replace(output, "X-Pulsar-Preview-Token: [REDACTED]");
        output = SecretKeyValueRegex().Replace(output, "$1=[REDACTED]");
        return output;
    }
}

public sealed record DiagnosticReport(
    DateTimeOffset GeneratedAtUtc,
    string ApplicationVersion,
    string RuntimeDescription,
    string FrontendBuildId,
    string ComputerName,
    double ProcessCpuPct,
    double PrivateMemoryMiB,
    TimeSpan Uptime,
    IReadOnlyDictionary<string, object?> Hardware,
    IReadOnlyDictionary<string, object?> Media,
    IReadOnlyDictionary<string, object?> Audio,
    IReadOnlyDictionary<string, object?> Transport,
    IReadOnlyList<string> RecentErrors);

public static class DiagnosticReportSerializer
{
    public static string SerializeSanitized(DiagnosticReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sanitizedErrors = report.RecentErrors
            .Select(DiagnosticSanitizer.SanitizeText)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var sanitizedReport = report with { RecentErrors = sanitizedErrors };
        string json = JsonSerializer.Serialize(sanitizedReport, new JsonSerializerOptions(PulsarJson.Options)
        {
            WriteIndented = true
        });

        return DiagnosticSanitizer.SanitizeText(json);
    }
}

public sealed record FrontendAssetResolution(
    string DirectoryPath,
    string SourceKind,
    string BuildId);

public static class FrontendAssetLocator
{
    public static FrontendAssetResolution? Resolve(
        string appBaseDirectory,
        string? developmentDistOverride = null)
    {
        // 1. Production installed/published asset directory next to the executable.
        if (!string.IsNullOrWhiteSpace(appBaseDirectory))
        {
            string installedDist = Path.Combine(appBaseDirectory, "frontend", "dist");
            if (IsValidFrontendBundle(installedDist))
            {
                return new FrontendAssetResolution(
                    Path.GetFullPath(installedDist),
                    "Installed",
                    ReadBuildId(installedDist));
            }
        }

        // 2. Development build metadata path (e.g. repo frontend/dist).
        if (!string.IsNullOrWhiteSpace(developmentDistOverride) && IsValidFrontendBundle(developmentDistOverride))
        {
            return new FrontendAssetResolution(
                Path.GetFullPath(developmentDistOverride),
                "Development",
                ReadBuildId(developmentDistOverride));
        }

        return null;
    }

    public static bool IsValidFrontendBundle(string? distDirectory)
    {
        if (string.IsNullOrWhiteSpace(distDirectory))
            return false;

        string indexPath = Path.Combine(distDirectory, "index.html");
        string assetsPath = Path.Combine(distDirectory, "assets");
        if (!File.Exists(indexPath) || !Directory.Exists(assetsPath))
            return false;

        return Directory.EnumerateFiles(assetsPath, "*.js").Any();
    }

    public static string ReadBuildId(string distDirectory)
    {
        try
        {
            string buildInfoPath = Path.Combine(distDirectory, "build-info.json");
            if (File.Exists(buildInfoPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(buildInfoPath));
                if (doc.RootElement.TryGetProperty("buildId", out JsonElement idProp)
                    && idProp.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(idProp.GetString()))
                {
                    return idProp.GetString()!;
                }
            }

            string assetsPath = Path.Combine(distDirectory, "assets");
            string? mainJs = Directory.EnumerateFiles(assetsPath, "index-*.js")
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(mainJs))
                return Path.GetFileNameWithoutExtension(mainJs);
        }
        catch
        {
            // Fall through to default label.
        }

        return "local-bundle";
    }
}

public static class TrayLifecyclePolicy
{
    public static bool ShouldHideOnMinimize(DesktopSettings settings) =>
        settings.MinimizeToTray;

    public static bool ShouldHideOnClose(DesktopSettings settings, bool explicitExit) =>
        !explicitExit && settings.CloseToTray;

    public static string BuildTooltip(bool serverRunning, string? address, int port, int connectedDevices)
    {
        string text = serverRunning && !string.IsNullOrWhiteSpace(address)
            ? $"Pulsar · Running ({address}:{port}) · {connectedDevices} connected"
            : "Pulsar · Server stopped";

        // Windows NotifyIcon.Text is limited to 63 characters.
        return text.Length <= 63 ? text : text[..63];
    }

    public static string BuildStartupCommandLine(string executablePath, bool startMinimized)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string quoted = $"\"{executablePath.Trim().Trim('"')}\"";
        return startMinimized ? $"{quoted} --minimized" : quoted;
    }
}
