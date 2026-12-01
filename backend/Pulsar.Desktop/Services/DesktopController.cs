using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using Pulsar.Core;
using Pulsar.Server;

namespace Pulsar.Desktop.Services;

/// <summary>
/// Central application controller for Pulsar Desktop (Phase 7).
/// Coordinates server lifecycle, loopback live dashboard host, hardware/media/audio providers,
/// persisted per-user settings, Windows startup preference, and sanitized diagnostics.
/// </summary>
public sealed class DesktopController : IAsyncDisposable
{
    private readonly Lock _errorGate = new();
    private readonly Queue<string> _recentErrors = new();
    private readonly DateTimeOffset _startedAtUtc = DateTimeOffset.UtcNow;
    private readonly Process _currentProcess = Process.GetCurrentProcess();
    private TimeSpan _lastCpuTime;
    private DateTimeOffset _lastCpuSampleAt;
    private double _lastProcessCpuPct;

    private IReadOnlyList<LanInterfaceCandidate> _interfaces = Array.Empty<LanInterfaceCandidate>();
    private LanInterfaceCandidate? _activeInterface;
    private TlsCertificateBundle? _activeCert;
    private DesktopSettings _settings;
    private bool _disposed;

    public DesktopController(
        PulsarServerHost host,
        WindowsCertificateStore certStore,
        WindowsTelemetryProvider telemetry)
    {
        Host = host ?? throw new ArgumentNullException(nameof(host));
        CertStore = certStore ?? throw new ArgumentNullException(nameof(certStore));
        Telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
        PreviewHost = new LocalDiagnosticPreviewHost(telemetry);
        StartupManager = new WindowsStartupManager();

        AppDataDirectory = PerUserStoragePaths.EnsureUserDirectory();
        SettingsStore = new DesktopSettingsStore(AppDataDirectory);
        _settings = SettingsStore.Load();

        // Sync startup preference with actual HKCU Run registry state if they diverged externally.
        bool regEnabled = StartupManager.IsEnabled();
        if (_settings.StartWithWindows != regEnabled)
        {
            _settings = _settings with { StartWithWindows = regEnabled };
            SettingsStore.Save(_settings);
        }

        // Apply saved hardware & media preferences.
        if (!string.IsNullOrWhiteSpace(_settings.PreferredGpuId))
            Telemetry.SelectGpu(_settings.PreferredGpuId);
        if (!string.IsNullOrWhiteSpace(_settings.PreferredNetworkAdapterId))
            Telemetry.SelectNetworkAdapter(_settings.PreferredNetworkAdapterId);
        if (!string.IsNullOrWhiteSpace(_settings.PreferredMediaSessionId))
            Telemetry.SelectMediaSession(_settings.PreferredMediaSessionId);

        _lastCpuTime = _currentProcess.TotalProcessorTime;
        _lastCpuSampleAt = DateTimeOffset.UtcNow;

        Host.Security.StateChanged += OnStateChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;

        RefreshInterfaces();
    }

    public PulsarServerHost Host { get; }
    public WindowsCertificateStore CertStore { get; }
    public WindowsTelemetryProvider Telemetry { get; }
    public LocalDiagnosticPreviewHost PreviewHost { get; }
    public DesktopSettingsStore SettingsStore { get; }
    public WindowsStartupManager StartupManager { get; }
    public string AppDataDirectory { get; }

    public DesktopSettings Settings => _settings;
    public IReadOnlyList<LanInterfaceCandidate> Interfaces => _interfaces;
    public LanInterfaceCandidate? ActiveInterface => _activeInterface;
    public TlsCertificateBundle? ActiveCertificate => _activeCert;
    public DateTimeOffset StartedAtUtc => _startedAtUtc;

    public string ApplicationVersion
    {
        get
        {
            Assembly asm = typeof(DesktopController).Assembly;
            return asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString()
                ?? "0.7.0";
        }
    }

    public FrontendAssetResolution? FrontendAssets =>
        LocalDiagnosticPreviewHost.ResolveFrontendAssets();

    public event Action? StateChanged;

    public void RecordError(string message)
    {
        string sanitized = DiagnosticSanitizer.SanitizeText(message);
        if (string.IsNullOrWhiteSpace(sanitized))
            return;

        string entry = $"[{DateTimeOffset.Now:HH:mm:ss}] {sanitized}";
        lock (_errorGate)
        {
            _recentErrors.Enqueue(entry);
            while (_recentErrors.Count > 25)
                _recentErrors.Dequeue();
        }

        StateChanged?.Invoke();
    }

    public IReadOnlyList<string> GetRecentErrors()
    {
        lock (_errorGate)
            return _recentErrors.ToList();
    }

    public void RefreshInterfaces()
    {
        _interfaces = WindowsNetworkInterfaceService.GetInterfaces();
        if (_activeInterface is not null)
        {
            _activeInterface = _interfaces.FirstOrDefault(i =>
                string.Equals(i.AdapterId, _activeInterface.AdapterId, StringComparison.Ordinal));
        }
        StateChanged?.Invoke();
    }

    public LanInterfaceCandidate? GetPreferredOrFirstEligibleInterface()
    {
        if (!string.IsNullOrWhiteSpace(_settings.PreferredInterfaceId))
        {
            LanInterfaceCandidate? preferred = _interfaces.FirstOrDefault(i =>
                i.IsEligible && string.Equals(i.AdapterId, _settings.PreferredInterfaceId, StringComparison.Ordinal));
            if (preferred is not null)
                return preferred;
        }

        return _interfaces.FirstOrDefault(i => i.IsEligible);
    }

    public async Task<(bool Ok, string Message)> StartServerAsync(
        LanInterfaceCandidate? selectedInterface = null,
        int? portOverride = null)
    {
        if (Host.IsRunning)
            return (true, $"Server is already listening on https://{Host.BoundAddress}:{Host.BoundPort}.");

        RefreshInterfaces();
        LanInterfaceCandidate? candidate = selectedInterface ?? GetPreferredOrFirstEligibleInterface();
        if (candidate is null)
            return (false, "No eligible private LAN interface found. Connect to a Private Wi-Fi or Ethernet network.");

        if (!candidate.IsEligible)
            return (false, candidate.DiagnosticReason);

        int port = portOverride ?? _settings.PreferredPort;
        if (port is < DesktopSettingsValidator.MinPort or > DesktopSettingsValidator.MaxPort)
            return (false, $"Port must be between {DesktopSettingsValidator.MinPort} and {DesktopSettingsValidator.MaxPort}.");

        try
        {
            TlsCertificateBundle cert = CertStore.LoadOrCreate(candidate.Address);
            await Host.StartAsync(new PulsarHostOptions(
                candidate.Address,
                port,
                candidate.PrefixLength,
                cert,
                EnableFixtureTicker: false,
                ClearDefaultLogging: true)).ConfigureAwait(false);

            _activeInterface = candidate;
            _activeCert = cert;
            UpdateSettings(_settings with { PreferredInterfaceId = candidate.AdapterId, PreferredPort = port });
            StateChanged?.Invoke();
            return (true, $"Listening on https://{Host.BoundAddress}:{Host.BoundPort} ({candidate.AdapterName}).");
        }
        catch (Exception ex)
        {
            RecordError($"Server start failed: {ex.Message}");
            return (false, $"Failed to start server: {ex.Message}");
        }
    }

    public async Task StopServerAsync()
    {
        if (!Host.IsRunning)
            return;

        try
        {
            await Host.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordError($"Server stop failed: {ex.Message}");
        }
        finally
        {
            _activeInterface = null;
            StateChanged?.Invoke();
        }
    }

    public async Task<(bool Ok, string Message)> RotateCertificateAsync()
    {
        LanInterfaceCandidate? target = _activeInterface ?? GetPreferredOrFirstEligibleInterface();
        if (target is null)
            return (false, "Select an eligible private LAN interface first.");

        bool wasRunning = Host.IsRunning;
        int port = Host.IsRunning ? Host.BoundPort : _settings.PreferredPort;

        try
        {
            if (wasRunning)
                await Host.StopAsync().ConfigureAwait(false);

            Host.Security.ResetHostIdentity(Telemetry.SetSpectrumInterest);
            _activeCert = CertStore.Rotate(target.Address);

            if (wasRunning)
            {
                await Host.StartAsync(new PulsarHostOptions(
                    target.Address,
                    port,
                    target.PrefixLength,
                    _activeCert,
                    EnableFixtureTicker: false,
                    ClearDefaultLogging: true)).ConfigureAwait(false);
                _activeInterface = target;
            }

            StateChanged?.Invoke();
            return (true, "Certificate rotated and host identity reset. Re-pair existing devices.");
        }
        catch (Exception ex)
        {
            RecordError($"Certificate rotation failed: {ex.Message}");
            return (false, $"Certificate rotation failed: {ex.Message}");
        }
    }

    public async Task<(bool Ok, string Message)> OpenLiveDashboardAsync()
    {
        try
        {
            string url = await PreviewHost.StartAsync().ConfigureAwait(false);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StateChanged?.Invoke();
            return (true, $"Opened live dashboard on loopback ({PreviewHost.BaseUri}).");
        }
        catch (Exception ex)
        {
            RecordError($"Open live dashboard failed: {ex.Message}");
            return (false, $"Could not launch live dashboard: {ex.Message}");
        }
    }

    public async Task StopLiveDashboardAsync()
    {
        if (!PreviewHost.IsRunning)
            return;

        try
        {
            await PreviewHost.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordError($"Stop live dashboard failed: {ex.Message}");
        }
        finally
        {
            StateChanged?.Invoke();
        }
    }

    public void UpdateSettings(DesktopSettings next)
    {
        DesktopSettings prev = _settings;
        _settings = SettingsStore.Save(next);

        if (prev.StartWithWindows != _settings.StartWithWindows
            || (_settings.StartWithWindows && prev.StartMinimized != _settings.StartMinimized))
        {
            StartupManager.Apply(_settings.StartWithWindows, _settings.StartMinimized);
        }

        if (!string.Equals(prev.PreferredGpuId, _settings.PreferredGpuId, StringComparison.Ordinal))
            Telemetry.SelectGpu(_settings.PreferredGpuId);
        if (!string.Equals(prev.PreferredNetworkAdapterId, _settings.PreferredNetworkAdapterId, StringComparison.Ordinal))
            Telemetry.SelectNetworkAdapter(_settings.PreferredNetworkAdapterId);
        if (!string.Equals(prev.PreferredMediaSessionId, _settings.PreferredMediaSessionId, StringComparison.Ordinal))
            Telemetry.SelectMediaSession(_settings.PreferredMediaSessionId);

        StateChanged?.Invoke();
    }

    public (double CpuPct, double PrivateMiB, TimeSpan Uptime) SampleProcessResources()
    {
        _currentProcess.Refresh();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        double elapsedSec = (now - _lastCpuSampleAt).TotalSeconds;
        if (elapsedSec >= 0.5)
        {
            TimeSpan currentCpu = _currentProcess.TotalProcessorTime;
            double cpuDeltaSec = (currentCpu - _lastCpuTime).TotalSeconds;
            _lastProcessCpuPct = Math.Clamp((cpuDeltaSec / (elapsedSec * Environment.ProcessorCount)) * 100.0, 0, 100);
            _lastCpuTime = currentCpu;
            _lastCpuSampleAt = now;
        }

        double privateMiB = _currentProcess.PrivateMemorySize64 / (1024.0 * 1024.0);
        return (_lastProcessCpuPct, privateMiB, now - _startedAtUtc);
    }

    public DiagnosticReport BuildDiagnosticReport()
    {
        (double cpuPct, double privMiB, TimeSpan uptime) = SampleProcessResources();
        HardwareTelemetrySample? hw = Telemetry.LatestHardwareSample;
        MediaStateSnapshot media = Telemetry.LatestMediaState;
        AudioEndpointStatus audio = Telemetry.GetAudioStatus();
        FrontendAssetResolution? assets = FrontendAssets;

        var hwDict = new Dictionary<string, object?>
        {
            ["computerName"] = Telemetry.ComputerName,
            ["cpuUsagePct"] = hw?.Metrics.Cpu.UsagePct,
            ["cpuTempC"] = hw?.Metrics.Cpu.TempC,
            ["cpuTempSource"] = hw?.CpuTemperatureSource ?? "Unavailable",
            ["gpuName"] = hw?.Metrics.Gpu.Name,
            ["gpuUsagePct"] = hw?.Metrics.Gpu.UsagePct,
            ["gpuTempC"] = hw?.Metrics.Gpu.TempC,
            ["availableGpuCount"] = hw?.AvailableGpus.Count ?? 0,
            ["nvmlAvailable"] = Telemetry.IsNvmlAvailable,
            ["ramUsagePct"] = hw?.RamUsagePct,
            ["ramUsedBytes"] = hw?.Metrics.Ram.UsedBytes,
            ["ramTotalBytes"] = hw?.Metrics.Ram.TotalBytes,
            ["networkAdapter"] = hw?.Metrics.Network.AdapterName,
            ["rxBytesPerSec"] = hw?.Metrics.Network.RxBytesPerSec,
            ["txBytesPerSec"] = hw?.Metrics.Network.TxBytesPerSec
        };

        var mediaDict = new Dictionary<string, object?>
        {
            ["availability"] = media.Media.Availability,
            ["sessionCount"] = media.AvailableSessions.Count,
            ["sourceApp"] = media.Media.SourceApp,
            ["playback"] = media.Media.Playback,
            ["canPrevious"] = media.Media.CanPrevious,
            ["canPlay"] = media.Media.CanPlay,
            ["canPause"] = media.Media.CanPause,
            ["canNext"] = media.Media.CanNext
        };

        var audioDict = new Dictionary<string, object?>
        {
            ["endpointName"] = audio.EndpointName,
            ["captureActive"] = audio.IsCapturing,
            ["format"] = audio.FormatDescription,
            ["sampleRateHz"] = audio.SampleRate,
            ["channels"] = audio.Channels,
            ["channelLayout"] = Telemetry.LatestSpectrum.Data.Stereo?.ChannelLayout ?? "unsupported",
            ["state"] = Telemetry.LatestSpectrum.Data.State,
            ["frameRateHz"] = 25,
            ["callbacksReceived"] = audio.CallbacksReceived
        };

        var transportDict = new Dictionary<string, object?>
        {
            ["serverRunning"] = Host.IsRunning,
            ["listeningAddress"] = Host.IsRunning ? $"https://{Host.BoundAddress}:{Host.BoundPort}" : null,
            ["networkProfile"] = _activeInterface?.NetworkProfile ?? "None",
            ["pairedDeviceCount"] = Host.Security.GetDevices().Count(d => !d.Revoked),
            ["activeConnections"] = Host.Connections.TotalActiveConnections,
            ["certificateAvailable"] = Host.CertificateSha256Base64Url is not null,
            ["certificateExpiresAtUtc"] = Host.CertificateExpiresAt,
            ["previewHostRunning"] = PreviewHost.IsRunning
        };

        return new DiagnosticReport(
            DateTimeOffset.UtcNow,
            ApplicationVersion,
            RuntimeInformation.FrameworkDescription,
            assets?.BuildId ?? "unavailable",
            Telemetry.ComputerName,
            Math.Round(cpuPct, 2),
            Math.Round(privMiB, 1),
            uptime,
            hwDict,
            mediaDict,
            audioDict,
            transportDict,
            GetRecentErrors());
    }

    public string ExportSanitizedDiagnostics(string outputPath)
    {
        DiagnosticReport report = BuildDiagnosticReport();
        string json = DiagnosticReportSerializer.SerializeSanitized(report);
        File.WriteAllText(outputPath, json);
        return outputPath;
    }

    public void OpenAppDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppDataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            RecordError($"Could not open app data folder: {ex.Message}");
        }
    }

    private void OnStateChanged() => StateChanged?.Invoke();

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        RefreshInterfaces();

        // Enforce private-network-only policy if the active server interface leaves Private profile.
        if (Host.IsRunning && _activeInterface is not null)
        {
            LanInterfaceCandidate? updated = _interfaces.FirstOrDefault(i =>
                string.Equals(i.AdapterId, _activeInterface.AdapterId, StringComparison.Ordinal));
            if (updated is null || !updated.IsEligible)
            {
                RecordError("Active LAN interface is no longer eligible (Private profile required). Stopping server.");
                _ = StopServerAsync();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        Host.Security.StateChanged -= OnStateChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;

        try { await PreviewHost.DisposeAsync().ConfigureAwait(false); } catch { }
        try { await Host.DisposeAsync().ConfigureAwait(false); } catch { }
        _currentProcess.Dispose();
    }
}
