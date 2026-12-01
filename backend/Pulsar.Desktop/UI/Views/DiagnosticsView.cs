using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class DiagnosticsView : IDesktopView
{
    private readonly DesktopController _controller;

    // Hardware
    private readonly TextBlock _cpuNameVal;
    private readonly TextBlock _cpuUtilVal;
    private readonly TextBlock _cpuTempVal;
    private readonly TextBlock _cpuTempSrcVal;
    private readonly TextBlock _lhmStatusVal;
    private readonly TextBlock _asusStatusVal;
    private readonly TextBlock _gpusAvailVal;
    private readonly TextBlock _selectedGpuVal;
    private readonly TextBlock _gpuMetricsVal;
    private readonly TextBlock _ramVal;
    private readonly TextBlock _nicVal;

    // Media
    private readonly TextBlock _gsmtcVal;
    private readonly TextBlock _mediaSessionsVal;
    private readonly TextBlock _activeMediaAppVal;
    private readonly TextBlock _trackVal;
    private readonly TextBlock _playbackVal;
    private readonly TextBlock _capsVal;

    // Audio
    private readonly TextBlock _wasapiVal;
    private readonly TextBlock _endpointVal;
    private readonly TextBlock _formatVal;
    private readonly TextBlock _spectrumRateVal;
    private readonly TextBlock _stereoVal;
    private readonly TextBlock _lastAudioVal;

    // Transport
    private readonly TextBlock _serverStateVal;
    private readonly TextBlock _listenAddrVal;
    private readonly TextBlock _netProfileVal;
    private readonly TextBlock _activeConnVal;
    private readonly TextBlock _certVal;

    // Application
    private readonly TextBlock _versionVal;
    private readonly TextBlock _runtimeVal;
    private readonly TextBlock _frontendBuildVal;
    private readonly TextBlock _procCpuVal;
    private readonly TextBlock _procMemVal;
    private readonly TextBlock _uptimeVal;
    private readonly TextBlock _errorsVal;
    private readonly TextBlock _exportStatus;

    public DiagnosticsView(DesktopController controller)
    {
        _controller = controller;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

        var headRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var exportBtn = ThemePalette.CreateButton("Export Sanitized Diagnostics", primary: true);
        exportBtn.VerticalAlignment = VerticalAlignment.Center;
        exportBtn.Click += (_, _) => ExportDiagnostics();
        DockPanel.SetDock(exportBtn, Dock.Right);
        headRow.Children.Add(exportBtn);

        var titles = new StackPanel();
        titles.Children.Add(ThemePalette.CreatePageTitle("Diagnostics"));
        titles.Children.Add(ThemePalette.CreatePageSubtitle("Live provider health across hardware sensors, Windows media, WASAPI audio, and secure transport."));
        headRow.Children.Add(titles);
        stack.Children.Add(headRow);

        _exportStatus = new TextBlock
        {
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.AccentSoft,
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        stack.Children.Add(_exportStatus);

        // 1. Hardware
        var hw = new StackPanel();
        hw.Children.Add(ThemePalette.CreateSectionHeader("Hardware"));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("Processor", out _cpuNameVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("CPU Utilization", out _cpuUtilVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("CPU Temperature", out _cpuTempVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("CPU Temp Source", out _cpuTempSrcVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("LibreHardwareMonitor", out _lhmStatusVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("ASUS ATKACPI (Read-Only)", out _asusStatusVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("Available GPUs", out _gpusAvailVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("Selected GPU", out _selectedGpuVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("GPU Load / Temp", out _gpuMetricsVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("Physical RAM", out _ramVal));
        hw.Children.Add(ThemePalette.CreateKeyValueRow("Network Throughput", out _nicVal));
        stack.Children.Add(ThemePalette.CreateCard(hw));

        // 2. Media
        var media = new StackPanel();
        media.Children.Add(ThemePalette.CreateSectionHeader("Media (Windows GSMTC)"));
        media.Children.Add(ThemePalette.CreateKeyValueRow("GSMTC Availability", out _gsmtcVal));
        media.Children.Add(ThemePalette.CreateKeyValueRow("Detected Sessions", out _mediaSessionsVal));
        media.Children.Add(ThemePalette.CreateKeyValueRow("Active Application", out _activeMediaAppVal));
        media.Children.Add(ThemePalette.CreateKeyValueRow("Track", out _trackVal));
        media.Children.Add(ThemePalette.CreateKeyValueRow("Playback Status", out _playbackVal));
        media.Children.Add(ThemePalette.CreateKeyValueRow("Capabilities", out _capsVal));
        stack.Children.Add(ThemePalette.CreateCard(media));

        // 3. Audio
        var audio = new StackPanel();
        audio.Children.Add(ThemePalette.CreateSectionHeader("Audio (WASAPI Loopback)"));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Capture Status", out _wasapiVal));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Playback Endpoint", out _endpointVal));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Format & Channels", out _formatVal));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Spectrum Engine", out _spectrumRateVal));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Stereo Meters", out _stereoVal));
        audio.Children.Add(ThemePalette.CreateKeyValueRow("Last Measurement", out _lastAudioVal));
        stack.Children.Add(ThemePalette.CreateCard(audio));

        // 4. Transport
        var transport = new StackPanel();
        transport.Children.Add(ThemePalette.CreateSectionHeader("Transport & Security"));
        transport.Children.Add(ThemePalette.CreateKeyValueRow("Server Status", out _serverStateVal));
        transport.Children.Add(ThemePalette.CreateKeyValueRow("Listening Address", out _listenAddrVal));
        transport.Children.Add(ThemePalette.CreateKeyValueRow("Network Profile", out _netProfileVal));
        transport.Children.Add(ThemePalette.CreateKeyValueRow("Active Connections", out _activeConnVal));
        transport.Children.Add(ThemePalette.CreateKeyValueRow("TLS Certificate", out _certVal));
        stack.Children.Add(ThemePalette.CreateCard(transport));

        // 5. Application
        var app = new StackPanel();
        app.Children.Add(ThemePalette.CreateSectionHeader("Application"));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Version", out _versionVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Runtime", out _runtimeVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Frontend Bundle", out _frontendBuildVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Process CPU", out _procCpuVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Private Memory", out _procMemVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Uptime", out _uptimeVal));
        app.Children.Add(ThemePalette.CreateKeyValueRow("Recent Errors", out _errorsVal));
        stack.Children.Add(ThemePalette.CreateCard(app));

        Root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    public UIElement Root { get; }

    public void Refresh()
    {
        HardwareTelemetrySample? hw = _controller.Telemetry.LatestHardwareSample;
        _cpuNameVal.Text = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? Environment.MachineName;
        _cpuUtilVal.Text = hw?.Metrics.Cpu.UsagePct is double cpu ? $"{cpu:F1}%" : "Unavailable";
        _cpuTempVal.Text = hw?.Metrics.Cpu.TempC is double ct ? $"{ct:F1} °C" : "Unavailable";
        string tempSource = hw?.CpuTemperatureSource ?? "Unavailable";
        _cpuTempSrcVal.Text = tempSource;
        _lhmStatusVal.Text = hw is not null ? "Initialized (standard-user)" : "Unavailable";
        _asusStatusVal.Text = tempSource.Contains("ASUS", StringComparison.OrdinalIgnoreCase)
            ? "Available (active read-only fallback)"
            : "Standby / Not required";

        _gpusAvailVal.Text = hw is not null && hw.AvailableGpus.Count > 0
            ? string.Join(", ", hw.AvailableGpus.Select(g => g.DisplayLabel))
            : "None detected";
        _selectedGpuVal.Text = hw?.Metrics.Gpu.Name ?? "Unavailable";
        _gpuMetricsVal.Text = $"{(hw?.Metrics.Gpu.UsagePct is double gu ? $"{gu:F1}%" : "N/A")}  ·  {(hw?.Metrics.Gpu.TempC is double gt ? $"{gt:F0} °C" : "N/A")}  (NVML: {(_controller.Telemetry.IsNvmlAvailable ? "OK" : "Fallback")})";

        if (hw?.Metrics.Ram.UsedBytes is long used && hw.Metrics.Ram.TotalBytes is long total && total > 0)
        {
            const double gib = 1024.0 * 1024.0 * 1024.0;
            _ramVal.Text = $"{used / gib:F1} / {total / gib:F1} GiB ({hw.RamUsagePct ?? 0:F0}%)";
        }
        else
        {
            _ramVal.Text = "Unavailable";
        }

        if (hw?.Metrics.Network is { } net)
        {
            string rx = net.RxBytesPerSec.HasValue ? $"{net.RxBytesPerSec.Value / 1024.0:F0} KiB/s" : "N/A";
            string tx = net.TxBytesPerSec.HasValue ? $"{net.TxBytesPerSec.Value / 1024.0:F0} KiB/s" : "N/A";
            _nicVal.Text = $"{net.AdapterName ?? "None"}  ·  ↓ {rx}  ↑ {tx}";
        }
        else
        {
            _nicVal.Text = "Unavailable";
        }

        // Media
        MediaStateSnapshot media = _controller.Telemetry.LatestMediaState;
        _gsmtcVal.Text = media.Media.Availability;
        _mediaSessionsVal.Text = media.AvailableSessions.Count > 0
            ? $"{media.AvailableSessions.Count} ({string.Join(", ", media.AvailableSessions.Select(s => s.SourceAppLabel))})"
            : "0";
        _activeMediaAppVal.Text = media.Media.SourceApp ?? "None";
        _trackVal.Text = !string.IsNullOrWhiteSpace(media.Media.Title)
            ? $"{media.Media.Title} — {media.Media.Artist ?? "Unknown"}"
            : "No active track";
        _playbackVal.Text = media.Media.Playback;
        _capsVal.Text = $"Prev:{(media.Media.CanPrevious ? "Y" : "N")}  Play:{(media.Media.CanPlay ? "Y" : "N")}  Pause:{(media.Media.CanPause ? "Y" : "N")}  Next:{(media.Media.CanNext ? "Y" : "N")}";

        // Audio
        AudioEndpointStatus audio = _controller.Telemetry.GetAudioStatus();
        SpectrumFrameData latestSpec = _controller.Telemetry.LatestSpectrum.Data;
        string stereoLayout = latestSpec.Stereo?.ChannelLayout ?? "unsupported";
        _wasapiVal.Text = audio.IsCapturing
            ? "Active (WASAPI render loopback)"
            : "Standby (starts when dashboard subscribes)";
        _endpointVal.Text = audio.EndpointName ?? "Default playback endpoint (on demand)";
        _formatVal.Text = audio.SampleRate > 0
            ? $"{audio.SampleRate} Hz · {audio.Channels} ch ({audio.FormatDescription ?? "PCM"})"
            : "Standby";
        _spectrumRateVal.Text = $"24 bands @ ~25 Hz · State: {latestSpec.State}";
        _stereoVal.Text = stereoLayout is "stereo" or "mono"
            ? $"Available ({stereoLayout} dBFS RMS/peak)"
            : "Standby / Unavailable";
        _lastAudioVal.Text = _controller.Telemetry.LatestSpectrum.SampledAt.ToLocalTime().ToString("HH:mm:ss");

        // Transport
        bool running = _controller.Host.IsRunning;
        _serverStateVal.Text = running ? "Running (TLS 1.2/1.3)" : "Stopped";
        _listenAddrVal.Text = running ? $"https://{_controller.Host.BoundAddress}:{_controller.Host.BoundPort}" : "Not listening";
        _netProfileVal.Text = _controller.ActiveInterface?.NetworkProfile
            ?? _controller.GetPreferredOrFirstEligibleInterface()?.NetworkProfile
            ?? "No eligible Private interface";
        _activeConnVal.Text = $"{_controller.Host.Connections.TotalActiveConnections} active · {_controller.Host.Security.GetDevices().Count(d => !d.Revoked)} paired";
        _certVal.Text = _controller.Host.CertificateExpiresAt is DateTimeOffset exp
            ? $"Available · Expires {exp.ToLocalTime():yyyy-MM-dd}"
            : "Will be loaded/created on server start";

        // Application
        (double cpuPct, double privMiB, TimeSpan uptime) = _controller.SampleProcessResources();
        FrontendAssetResolution? assets = _controller.FrontendAssets;
        _versionVal.Text = _controller.ApplicationVersion;
        _runtimeVal.Text = RuntimeInformation.FrameworkDescription;
        _frontendBuildVal.Text = assets is not null
            ? $"{assets.BuildId} ({assets.SourceKind})"
            : "Missing frontend bundle";
        _procCpuVal.Text = $"{cpuPct:F2}%";
        _procMemVal.Text = $"{privMiB:F1} MiB";
        _uptimeVal.Text = uptime.ToString(@"hh\:mm\:ss");

        IReadOnlyList<string> errors = _controller.GetRecentErrors();
        _errorsVal.Text = errors.Count == 0
            ? "None"
            : string.Join("\n", errors.TakeLast(5));
    }

    private void ExportDiagnostics()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Sanitized Pulsar Diagnostics",
            Filter = "JSON Diagnostics (*.json)|*.json",
            FileName = $"pulsar-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            string saved = _controller.ExportSanitizedDiagnostics(dialog.FileName);
            _exportStatus.Text = $"Sanitized diagnostics exported to {saved} (all tokens, secrets, and keys excluded).";
            _exportStatus.Foreground = ThemePalette.Success;
            _exportStatus.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _exportStatus.Text = $"Export failed: {ex.Message}";
            _exportStatus.Foreground = ThemePalette.Error;
            _exportStatus.Visibility = Visibility.Visible;
        }
    }
}
