using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pulsar.Core;
using Pulsar.Server;

namespace Pulsar.Desktop;

public sealed class ConnectionWindow : Window
{
    private readonly PulsarServerHost _host;
    private readonly WindowsCertificateStore _certStore;
    private readonly WindowsTelemetryProvider _telemetry;
    private readonly LocalDiagnosticPreviewHost _previewHost;
    private readonly DispatcherTimer _uiTimer;

    private readonly ComboBox _interfaceCombo = new() { MinWidth = 360, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _portBox = new() { Text = ProtocolConstants.DefaultPort.ToString(), Width = 80, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _refreshInterfacesButton = new() { Content = "Refresh", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _toggleServerButton = new() { Content = "Start LAN Server", Padding = new Thickness(12, 4, 12, 4) };
    private readonly Button _rotateCertButton = new() { Content = "Rotate Certificate & Reset Identity", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _statusText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    private readonly Button _startPairingButton = new() { Content = "Start 120s Pairing Window", Padding = new Thickness(12, 4, 12, 4), IsEnabled = false };
    private readonly Button _cancelPairingButton = new() { Content = "Cancel Pairing", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Button _copyQrButton = new() { Content = "Copy QR Payload", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly TextBlock _inviteSummaryText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBox _qrPayloadBox = new()
    {
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 76,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Consolas")
    };

    private readonly Border _pendingPanel = new()
    {
        BorderBrush = Brushes.DarkOrange,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10),
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed
    };
    private readonly TextBlock _pendingInfoText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _approveButton = new() { Content = "Approve Device", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 8, 0) };
    private readonly Button _denyButton = new() { Content = "Deny", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };

    private readonly StackPanel _devicesListPanel = new();

    private readonly ComboBox _gpuCombo = new() { MinWidth = 340, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _netAdapterCombo = new() { MinWidth = 260, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _openGraphicalPreviewButton = new() { Content = "Open Live Graphical Preview (Loopback)", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 4, 8, 0) };
    private readonly Button _stopGraphicalPreviewButton = new() { Content = "Stop Preview", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 4, 0, 0), IsEnabled = false };
    private readonly TextBlock _previewStatusText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4), Foreground = Brushes.DimGray };
    private readonly TextBlock _telemetrySummaryText = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 10, 0, 8) };
    private readonly TextBox _telemetryEnvelopeBox = new()
    {
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 160,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Consolas")
    };
    private bool _updatingSelectors;

    private IReadOnlyList<LanInterfaceCandidate> _interfaces = Array.Empty<LanInterfaceCandidate>();
    private LanInterfaceCandidate? _activeInterface;
    private TlsCertificateBundle? _activeCert;
    private string? _pendingDeviceId;

    public ConnectionWindow(
        PulsarServerHost host,
        WindowsCertificateStore certStore,
        WindowsTelemetryProvider telemetry)
    {
        _host = host;
        _certStore = certStore;
        _telemetry = telemetry;
        _previewHost = new LocalDiagnosticPreviewHost(telemetry);

        Title = "Pulsar · Desktop Connection, Telemetry, Media & Audio Manager (Phase 6)";
        Width = 840;
        Height = 700;
        MinWidth = 720;
        MinHeight = 560;

        var tabs = new TabControl { Margin = new Thickness(12) };
        tabs.Items.Add(new TabItem { Header = "Connection & Pairing", Content = BuildConnectionTab() });
        tabs.Items.Add(new TabItem { Header = "Live Telemetry", Content = BuildTelemetryTab() });
        tabs.Items.Add(new TabItem { Header = "Paired Devices", Content = BuildDevicesTab() });
        tabs.Items.Add(new TabItem { Header = "Provider Diagnostics", Content = BuildDiagnosticsTab() });
        Content = tabs;

        _host.Security.StateChanged += OnSecurityStateChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer.Tick += (_, _) =>
        {
            RefreshSecurityUi();
            RefreshTelemetryUi();
        };
        _uiTimer.Start();

        RefreshInterfaces();
        RefreshSecurityUi();
        RefreshTelemetryUi();
    }

    private UIElement BuildConnectionTab()
    {
        var root = new StackPanel { Margin = new Thickness(12) };

        root.Children.Add(new TextBlock
        {
            Text = "Local Server (Private LAN · Explicit User Start)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var adapterRow = new StackPanel { Orientation = Orientation.Horizontal };
        _interfaceCombo.DisplayMemberPath = nameof(LanInterfaceCandidate.DisplayLabel);
        adapterRow.Children.Add(_interfaceCombo);
        adapterRow.Children.Add(new TextBlock { Text = "Port:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        adapterRow.Children.Add(_portBox);
        adapterRow.Children.Add(_refreshInterfacesButton);
        root.Children.Add(adapterRow);

        var serverActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        serverActions.Children.Add(_toggleServerButton);
        serverActions.Children.Add(_rotateCertButton);
        root.Children.Add(serverActions);
        root.Children.Add(_statusText);

        root.Children.Add(new Separator { Margin = new Thickness(0, 14, 0, 14) });

        root.Children.Add(new TextBlock
        {
            Text = "Device Pairing",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var pairingActions = new StackPanel { Orientation = Orientation.Horizontal };
        pairingActions.Children.Add(_startPairingButton);
        pairingActions.Children.Add(_cancelPairingButton);
        pairingActions.Children.Add(_copyQrButton);
        root.Children.Add(pairingActions);
        root.Children.Add(_inviteSummaryText);
        root.Children.Add(_qrPayloadBox);

        var pendingStack = new StackPanel();
        pendingStack.Children.Add(_pendingInfoText);
        var pendingButtons = new StackPanel { Orientation = Orientation.Horizontal };
        pendingButtons.Children.Add(_approveButton);
        pendingButtons.Children.Add(_denyButton);
        pendingStack.Children.Add(pendingButtons);
        _pendingPanel.Child = pendingStack;
        root.Children.Add(_pendingPanel);

        _refreshInterfacesButton.Click += (_, _) => RefreshInterfaces();
        _toggleServerButton.Click += async (_, _) => await ToggleServerAsync();
        _rotateCertButton.Click += async (_, _) => await RotateCertificateAsync();
        _startPairingButton.Click += (_, _) => StartPairing();
        _cancelPairingButton.Click += (_, _) => _host.Security.CancelInvitation();
        _copyQrButton.Click += (_, _) => CopyQrPayload();
        _approveButton.Click += (_, _) => ApprovePending();
        _denyButton.Click += (_, _) => DenyPending();

        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private UIElement BuildTelemetryTab()
    {
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock
        {
            Text = "Live Hardware Telemetry · Local Desktop Diagnostic (1 Hz · Real Windows Sensors)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var gpuRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        gpuRow.Children.Add(new TextBlock { Text = "Monitored GPU:", Width = 120, VerticalAlignment = VerticalAlignment.Center });
        _gpuCombo.DisplayMemberPath = nameof(GpuAdapterInfo.DisplayLabel);
        _gpuCombo.SelectionChanged += (_, _) =>
        {
            if (!_updatingSelectors && _gpuCombo.SelectedItem is GpuAdapterInfo gpu)
                _telemetry.SelectGpu(gpu.Id);
        };
        gpuRow.Children.Add(_gpuCombo);
        root.Children.Add(gpuRow);

        var netRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        netRow.Children.Add(new TextBlock { Text = "Network Adapter:", Width = 120, VerticalAlignment = VerticalAlignment.Center });
        _netAdapterCombo.DisplayMemberPath = nameof(NetworkAdapterInfo.Name);
        _netAdapterCombo.SelectionChanged += (_, _) =>
        {
            if (!_updatingSelectors && _netAdapterCombo.SelectedItem is NetworkAdapterInfo nic)
                _telemetry.SelectNetworkAdapter(nic.Id);
        };
        netRow.Children.Add(_netAdapterCombo);
        root.Children.Add(netRow);

        var previewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        _openGraphicalPreviewButton.Click += async (_, _) => await OpenGraphicalPreviewAsync();
        _stopGraphicalPreviewButton.Click += async (_, _) => await StopGraphicalPreviewAsync();
        previewRow.Children.Add(_openGraphicalPreviewButton);
        previewRow.Children.Add(_stopGraphicalPreviewButton);
        root.Children.Add(previewRow);
        _previewStatusText.Text = "Loopback live graphical preview is stopped (isolated from production LAN server).";
        root.Children.Add(_previewStatusText);

        root.Children.Add(_telemetrySummaryText);
        root.Children.Add(new TextBlock
        {
            Text = "Latest V1 MetricsUpdated Wire Envelope (SignalR Payload):",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 4)
        });
        root.Children.Add(_telemetryEnvelopeBox);

        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private UIElement BuildDevicesTab()
    {
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock
        {
            Text = "Approved & Revoked Devices",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        });
        root.Children.Add(_devicesListPanel);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static UIElement BuildDiagnosticsTab()
    {
        var report = new TextBox
        {
            Text = "Ready to inspect local providers.",
            IsReadOnly = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.Wrap
        };
        var button = new Button { Content = "Inspect Windows providers", Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { report.Text = await Task.Run(ProviderProbe.ReadAsync); }
            finally { button.IsEnabled = true; }
        };
        var panel = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(button, Dock.Top);
        panel.Children.Add(button);
        panel.Children.Add(report);
        return panel;
    }

    private void RefreshInterfaces()
    {
        _interfaces = WindowsNetworkInterfaceService.GetInterfaces();
        _interfaceCombo.ItemsSource = _interfaces;
        LanInterfaceCandidate? preferred = _interfaces.FirstOrDefault(i => i.IsEligible) ?? _interfaces.FirstOrDefault();
        _interfaceCombo.SelectedItem = preferred;
        UpdateServerStatusText();
    }

    private async Task ToggleServerAsync()
    {
        _toggleServerButton.IsEnabled = false;
        try
        {
            if (_host.IsRunning)
            {
                await StopServerInternalAsync();
                return;
            }

            if (_interfaceCombo.SelectedItem is not LanInterfaceCandidate selected || !selected.IsEligible)
            {
                MessageBox.Show(
                    "Select an eligible private RFC 1918 LAN interface before starting the server.",
                    "Pulsar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(_portBox.Text.Trim(), out int port) || port < 1024 || port > 65535)
            {
                MessageBox.Show("Port must be between 1024 and 65535.", "Pulsar", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _activeCert?.Dispose();
            _activeCert = _certStore.LoadOrCreate(selected.Address);
            var options = new PulsarHostOptions(
                selected.Address,
                port,
                selected.PrefixLength,
                _activeCert,
                EnableFixtureTicker: false);

            await _host.StartAsync(options);
            _activeInterface = selected;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to start server: {ex.Message}", "Pulsar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _toggleServerButton.IsEnabled = true;
            RefreshSecurityUi();
        }
    }

    private async Task StopServerInternalAsync()
    {
        _host.Security.CancelInvitation();
        await _host.StopAsync();
        _activeInterface = null;
        _activeCert?.Dispose();
        _activeCert = null;
    }

    private async Task RotateCertificateAsync()
    {
        MessageBoxResult confirm = MessageBox.Show(
            "Rotating the host certificate and identity will revoke all paired devices, close active connections, and require re-pairing every phone. Continue?",
            "Rotate Certificate & Reset Identity",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        LanInterfaceCandidate? target = _activeInterface ?? _interfaceCombo.SelectedItem as LanInterfaceCandidate;
        bool wasRunning = _host.IsRunning;
        int port = _host.BoundPort > 0 ? _host.BoundPort : ProtocolConstants.DefaultPort;

        if (wasRunning)
            await StopServerInternalAsync();

        _host.Security.ResetHostIdentity(hasSpectrum => _host.DataProvider.SetSpectrumInterest(hasSpectrum));

        if (target is not null && target.IsEligible)
        {
            using TlsCertificateBundle rotated = _certStore.Rotate(target.Address);
            if (wasRunning)
            {
                _activeCert = _certStore.LoadOrCreate(target.Address);
                await _host.StartAsync(new PulsarHostOptions(
                    target.Address,
                    port,
                    target.PrefixLength,
                    _activeCert,
                    EnableFixtureTicker: false));
                _activeInterface = target;
            }
        }

        RefreshSecurityUi();
    }

    private void StartPairing()
    {
        if (!_host.IsRunning)
            return;

        _host.CreatePairingInvitation();
        RefreshSecurityUi();
    }

    private void CopyQrPayload()
    {
        if (!string.IsNullOrWhiteSpace(_qrPayloadBox.Text))
            Clipboard.SetText(_qrPayloadBox.Text);
    }

    private void ApprovePending()
    {
        if (_pendingDeviceId is not null)
            _host.Security.ApprovePendingClaim(_pendingDeviceId);
        RefreshSecurityUi();
    }

    private void DenyPending()
    {
        if (_pendingDeviceId is not null)
            _host.Security.DenyPendingClaim(_pendingDeviceId);
        RefreshSecurityUi();
    }

    private void OnSecurityStateChanged()
    {
        Dispatcher.BeginInvoke(RefreshSecurityUi);
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            IReadOnlyList<LanInterfaceCandidate> current = WindowsNetworkInterfaceService.GetInterfaces();
            if (_host.IsRunning && _activeInterface is not null)
            {
                bool stillEligible = current.Any(c =>
                    c.IsEligible && c.Address.Equals(_activeInterface.Address));
                if (!stillEligible)
                {
                    await StopServerInternalAsync();
                }
            }

            _interfaces = current;
            _interfaceCombo.ItemsSource = _interfaces;
            RefreshSecurityUi();
        });
    }

    private void RefreshSecurityUi()
    {
        UpdateServerStatusText();

        bool running = _host.IsRunning;
        _toggleServerButton.Content = running ? "Stop Server" : "Start LAN Server";
        _interfaceCombo.IsEnabled = !running;
        _portBox.IsEnabled = !running;
        _startPairingButton.IsEnabled = running;

        ActiveInviteView? invite = _host.Security.GetActiveInvite();
        if (invite is not null)
        {
            int secondsLeft = Math.Max(0, (int)Math.Ceiling((invite.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds));
            _inviteSummaryText.Text = $"Active pairing invite · expires in {secondsLeft}s · Cert SHA-256: {invite.CertSha256}";
            _qrPayloadBox.Text = invite.QrPayloadJson;
            _cancelPairingButton.IsEnabled = true;
            _copyQrButton.IsEnabled = true;
        }
        else
        {
            _inviteSummaryText.Text = running
                ? "No active pairing invitation. Click 'Start 120s Pairing Window' to enroll a phone."
                : "Start the local LAN server first to generate a pairing invitation.";
            _qrPayloadBox.Text = string.Empty;
            _cancelPairingButton.IsEnabled = false;
            _copyQrButton.IsEnabled = false;
        }

        PendingPairingClaim? pending = _host.Security.GetPendingClaim();
        if (pending is not null)
        {
            int secondsLeft = Math.Max(0, (int)Math.Ceiling((pending.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds));
            _pendingDeviceId = pending.DeviceId;
            _pendingInfoText.Text = $"Pending pairing request from '{pending.DeviceName}' · Confirmation code: {pending.ConfirmationCode} · expires in {secondsLeft}s";
            _pendingPanel.Visibility = Visibility.Visible;
        }
        else
        {
            _pendingDeviceId = null;
            _pendingPanel.Visibility = Visibility.Collapsed;
        }

        RefreshDevicesList();
    }

    private void UpdateServerStatusText()
    {
        if (_host.IsRunning && _host.BaseUri is not null)
        {
            _statusText.Text = $"Running on {_host.BaseUri} (Private LAN · TLS 1.2/1.3) · Host ID: {_host.Security.HostId} · Cert SHA-256: {_host.CertificateSha256Base64Url}";
        }
        else if (_interfaces.All(i => !i.IsEligible))
        {
            _statusText.Text = "Stopped · No eligible Private RFC 1918 LAN interface detected. Switch your LAN connection to a Private profile in Windows settings if needed.";
        }
        else
        {
            _statusText.Text = "Stopped · LAN listener is inactive until explicitly started.";
        }
    }

    private void RefreshDevicesList()
    {
        _devicesListPanel.Children.Clear();
        IReadOnlyList<ConnectedDeviceSummary> devices = _host.Security.GetDevices();
        if (devices.Count == 0)
        {
            _devicesListPanel.Children.Add(new TextBlock { Text = "No devices have been paired yet.", Foreground = Brushes.Gray });
            return;
        }

        foreach (ConnectedDeviceSummary device in devices)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var revokeButton = new Button
            {
                Content = device.Revoked ? "Revoked" : "Revoke",
                IsEnabled = !device.Revoked,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(12, 0, 0, 0)
            };
            string id = device.DeviceId;
            revokeButton.Click += (_, _) =>
            {
                _host.Security.RevokeDevice(id, hasSpectrum => _host.DataProvider.SetSpectrumInterest(hasSpectrum));
                RefreshSecurityUi();
            };
            DockPanel.SetDock(revokeButton, Dock.Right);
            row.Children.Add(revokeButton);

            string lastSeen = device.LastSeenAt.HasValue
                ? device.LastSeenAt.Value.ToLocalTime().ToString("g")
                : "Never";
            row.Children.Add(new TextBlock
            {
                Text = $"{device.DeviceName} ({(device.Revoked ? "Revoked" : $"{device.ActiveConnections} active")}) · Paired {device.PairedAt.ToLocalTime():g} · Last seen {lastSeen}",
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            _devicesListPanel.Children.Add(row);
        }
    }

    private void RefreshTelemetryUi()
    {
        HardwareTelemetrySample? sample = _telemetry.LatestHardwareSample;
        if (sample is null)
            return;

        _updatingSelectors = true;
        try
        {
            _gpuCombo.ItemsSource = sample.AvailableGpus;
            _gpuCombo.SelectedItem = sample.AvailableGpus.FirstOrDefault(g =>
                string.Equals(g.Id, sample.SelectedGpuId, StringComparison.Ordinal));

            _netAdapterCombo.ItemsSource = sample.AvailableNetworkAdapters;
            _netAdapterCombo.SelectedItem = sample.AvailableNetworkAdapters.FirstOrDefault(n =>
                string.Equals(n.Id, sample.SelectedNetworkAdapterId, StringComparison.Ordinal));
        }
        finally
        {
            _updatingSelectors = false;
        }

        MetricsData m = sample.Metrics;
        string cpuTemp = m.Cpu.TempC.HasValue
            ? $"{m.Cpu.TempC.Value:F1} °C"
            : $"N/A ({m.Unavailable.GetValueOrDefault("cpu.tempC", UnavailableReason.NoReading)})";
        string gpuLoad = m.Gpu.UsagePct.HasValue ? $"{m.Gpu.UsagePct.Value:F1}%" : "N/A";
        string gpuTemp = m.Gpu.TempC.HasValue
            ? $"{m.Gpu.TempC.Value:F1} °C"
            : $"N/A ({m.Unavailable.GetValueOrDefault("gpu.tempC", UnavailableReason.NoReading)})";
        string ramUsed = m.Ram.UsedBytes.HasValue ? $"{m.Ram.UsedBytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GiB" : "N/A";
        string ramAvail = sample.AvailableRamBytes.HasValue ? $"{sample.AvailableRamBytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GiB" : "N/A";
        string ramTotal = m.Ram.TotalBytes.HasValue ? $"{m.Ram.TotalBytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GiB" : "N/A";
        string ramPct = sample.RamUsagePct.HasValue ? $"{sample.RamUsagePct.Value:F1}%" : "N/A";

        MediaData media = _telemetry.LatestMediaState.Media;
        string mediaLine = media.Availability == MediaAvailability.Available
            ? $"{media.SourceApp ?? "Unknown"} · {media.Title ?? "No title"} — {media.Artist ?? "Unknown artist"} ({media.Playback})"
            : media.Availability;

        AudioEndpointStatus audio = _telemetry.GetAudioStatus();
        string audioLine = audio.IsCapturing
            ? $"Capturing ({audio.EndpointName ?? "Default"} · {audio.SampleRate} Hz · {audio.Channels} ch)"
            : "Idle (starts automatically when a Now Playing subscriber connects)";

        _telemetrySummaryText.Text =
            $"Computer:   {_telemetry.ComputerName} (NVML fallback: {(_telemetry.IsNvmlAvailable ? "Available" : "Unavailable")})\n" +
            $"CPU:        {(m.Cpu.UsagePct.HasValue ? $"{m.Cpu.UsagePct.Value:F1}%" : "N/A")} · Temp: {cpuTemp} [{sample.CpuTemperatureSource}]\n" +
            $"GPU:        {m.Gpu.Name ?? "Unavailable"} · Load: {gpuLoad} · Temp: {gpuTemp}\n" +
            $"RAM:        {ramPct} ({ramUsed} used / {ramAvail} available / {ramTotal} total)\n" +
            $"Network:    {m.Network.AdapterName ?? "Unavailable"} · Down: {FormatRate(m.Network.RxBytesPerSec)} · Up: {FormatRate(m.Network.TxBytesPerSec)}\n" +
            $"Media:      {mediaLine}\n" +
            $"Audio:      {audioLine}\n" +
            $"SampledAt:  {sample.SampledAt.ToLocalTime():HH:mm:ss}";

        StreamEnvelope<MetricsData>? envelope = _telemetry.LatestMetrics;
        _telemetryEnvelopeBox.Text = envelope is not null
            ? JsonSerializer.Serialize(envelope, PulsarJson.Options)
            : string.Empty;
    }

    private static string FormatRate(double? bytesPerSec)
    {
        if (!bytesPerSec.HasValue) return "N/A";
        double v = bytesPerSec.Value;
        if (v >= 1024 * 1024) return $"{v / (1024 * 1024):F2} MB/s";
        if (v >= 1024) return $"{v / 1024:F1} KB/s";
        return $"{v:F0} B/s";
    }

    private async Task OpenGraphicalPreviewAsync()
    {
        _openGraphicalPreviewButton.IsEnabled = false;
        try
        {
            string url = await _previewHost.StartAsync();
            _stopGraphicalPreviewButton.IsEnabled = true;
            _previewStatusText.Text = $"Live graphical preview active on {_previewHost.BaseUri} (loopback-only, token-protected).";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start live graphical preview: {ex.Message}", "Pulsar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _openGraphicalPreviewButton.IsEnabled = true;
        }
    }

    private async Task StopGraphicalPreviewAsync()
    {
        _stopGraphicalPreviewButton.IsEnabled = false;
        await _previewHost.StopAsync();
        _previewStatusText.Text = "Loopback live graphical preview is stopped.";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _uiTimer.Stop();
        _host.Security.StateChanged -= OnSecurityStateChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        Task.Run(async () =>
        {
            await _previewHost.DisposeAsync();
            await StopServerInternalAsync();
        }).GetAwaiter().GetResult();
        base.OnClosing(e);
    }
}
