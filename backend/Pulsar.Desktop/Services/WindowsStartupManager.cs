using Microsoft.Win32;
using Pulsar.Core;

namespace Pulsar.Desktop.Services;

/// <summary>
/// Standard-user per-user Windows startup integration via HKCU\...\Run.
/// Disabled by default; never requires elevation or scheduled tasks.
/// </summary>
public sealed class WindowsStartupManager
{
    private const string RunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Pulsar";

    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public void Apply(bool enable, bool startMinimized)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunSubKeyPath, writable: true);
            if (key is null)
                return;

            if (!enable)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return;
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            string command = TrayLifecyclePolicy.BuildStartupCommandLine(exePath, startMinimized);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        catch
        {
            // Best-effort registry update; surfaced cleanly if unavailable.
        }
    }
}
