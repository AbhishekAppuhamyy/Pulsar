using System.Text.Json;

namespace Pulsar.Core;

public sealed record DesktopSettings
{
    public int SchemaVersion { get; init; } = 1;

    // General
    public bool StartWithWindows { get; init; }
    public bool StartMinimized { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public bool CloseToTray { get; init; }

    // Server (explicit opt-in only; disabled by default)
    public bool AutoStartServerOnLaunch { get; init; }
    public string? PreferredInterfaceId { get; init; }
    public int PreferredPort { get; init; } = ProtocolConstants.DefaultPort;

    // Hardware & Media preferences
    public string? PreferredGpuId { get; init; }
    public string? PreferredNetworkAdapterId { get; init; }
    public string? PreferredMediaSessionId { get; init; }

    // Diagnostics
    public bool EnableDiagnosticLogging { get; init; }

    public static DesktopSettings Defaults { get; } = new();
}

public static class DesktopSettingsValidator
{
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    public static DesktopSettings Normalize(DesktopSettings? settings)
    {
        if (settings is null)
            return DesktopSettings.Defaults;

        int port = settings.PreferredPort is >= MinPort and <= MaxPort
            ? settings.PreferredPort
            : ProtocolConstants.DefaultPort;

        return settings with
        {
            SchemaVersion = 1,
            PreferredPort = port,
            PreferredInterfaceId = NormalizeOptionalId(settings.PreferredInterfaceId),
            PreferredGpuId = NormalizeOptionalId(settings.PreferredGpuId),
            PreferredNetworkAdapterId = NormalizeOptionalId(settings.PreferredNetworkAdapterId),
            PreferredMediaSessionId = NormalizeOptionalId(settings.PreferredMediaSessionId)
        };
    }

    public static bool TryValidatePort(string? raw, out int port)
    {
        if (int.TryParse(raw?.Trim(), out int parsed) && parsed is >= MinPort and <= MaxPort)
        {
            port = parsed;
            return true;
        }

        port = ProtocolConstants.DefaultPort;
        return false;
    }

    private static string? NormalizeOptionalId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string trimmed = value.Trim();
        return trimmed.Length > 256 ? trimmed[..256] : trimmed;
    }
}

public sealed class DesktopSettingsStore
{
    private readonly string _filePath;

    public DesktopSettingsStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _filePath = Path.Combine(directoryPath, "settings.json");
    }

    public string FilePath => _filePath;

    public DesktopSettings Load()
    {
        if (!File.Exists(_filePath))
            return DesktopSettings.Defaults;

        try
        {
            byte[] raw = File.ReadAllBytes(_filePath);
            if (raw.Length == 0)
                return DesktopSettings.Defaults;

            DesktopSettings? parsed = JsonSerializer.Deserialize<DesktopSettings>(raw, PulsarJson.Options);
            return DesktopSettingsValidator.Normalize(parsed);
        }
        catch
        {
            return DesktopSettings.Defaults;
        }
    }

    public DesktopSettings Save(DesktopSettings settings)
    {
        DesktopSettings normalized = DesktopSettingsValidator.Normalize(settings);
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(normalized, new JsonSerializerOptions(PulsarJson.Options)
        {
            WriteIndented = true
        });

        string tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(payload, 0, payload.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }

        return normalized;
    }
}
