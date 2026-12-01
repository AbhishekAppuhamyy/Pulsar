using System.Windows;
using System.Windows.Controls;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class OverviewView : IDesktopView
{
    private readonly DesktopController _controller;
    private readonly Action _navigateToPair;

    private readonly Border _serverBadgeBorder;
    private readonly TextBlock _serverBadgeText;
    private readonly TextBlock _addressVal;
    private readonly TextBlock _portVal;
    private readonly TextBlock _pairedVal;
    private readonly TextBlock _connectedVal;
    private readonly TextBlock _actionStatus;

    private readonly Button _startBtn;
    private readonly Button _stopBtn;
    private readonly Button _pairBtn;
    private readonly Button _liveDashboardBtn;

    private readonly TextBlock _cpuPctText;
    private readonly ProgressBar _cpuBar;
    private readonly TextBlock _gpuPctText;
    private readonly ProgressBar _gpuBar;
    private readonly TextBlock _ramPctText;
    private readonly ProgressBar _ramBar;

    private readonly TextBlock _hwStatusVal;
    private readonly TextBlock _cpuTempStatusVal;
    private readonly TextBlock _mediaStatusVal;
    private readonly TextBlock _audioStatusVal;
    private readonly TextBlock _tlsStatusVal;

    public OverviewView(DesktopController controller, Action navigateToPair)
    {
        _controller = controller;
        _navigateToPair = navigateToPair;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        stack.Children.Add(ThemePalette.CreatePageTitle("Overview"));
        stack.Children.Add(ThemePalette.CreatePageSubtitle("Control the local Pulsar server, monitor system health, and launch the live automotive dashboard."));

        // 1. Server & Primary Actions Card
        var serverCardStack = new StackPanel();
        var serverHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _serverBadgeBorder = ThemePalette.CreateBadge("STOPPED", ThemePalette.Warning, out _serverBadgeText);
        DockPanel.SetDock(_serverBadgeBorder, Dock.Right);
        serverHead.Children.Add(_serverBadgeBorder);
        serverHead.Children.Add(ThemePalette.CreateSectionHeader("Local LAN Server"));
        serverCardStack.Children.Add(serverHead);

        var statsGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        for (int i = 0; i < 4; i++)
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        statsGrid.Children.Add(BuildStatTile("Private LAN Address", out _addressVal, 0));
        statsGrid.Children.Add(BuildStatTile("Listening Port", out _portVal, 1));
        statsGrid.Children.Add(BuildStatTile("Paired Devices", out _pairedVal, 2));
        statsGrid.Children.Add(BuildStatTile("Connected Now", out _connectedVal, 3));
        serverCardStack.Children.Add(statsGrid);

        _startBtn = ThemePalette.CreateButton("Start Server", primary: true);
        _stopBtn = ThemePalette.CreateButton("Stop Server");
        _pairBtn = ThemePalette.CreateButton("Pair New Device");
        _liveDashboardBtn = ThemePalette.CreateButton("Open Live Dashboard", primary: true);

        _startBtn.Margin = new Thickness(0, 0, 8, 0);
        _stopBtn.Margin = new Thickness(0, 0, 8, 0);
        _pairBtn.Margin = new Thickness(0, 0, 8, 0);

        _startBtn.Click += async (_, _) => await StartServerAsync();
        _stopBtn.Click += async (_, _) => await StopServerAsync();
        _pairBtn.Click += (_, _) => _navigateToPair();
        _liveDashboardBtn.Click += async (_, _) => await OpenLiveDashboardAsync();

        var actionRow = new WrapPanel { Orientation = Orientation.Horizontal };
        actionRow.Children.Add(_startBtn);
        actionRow.Children.Add(_stopBtn);
        actionRow.Children.Add(_pairBtn);
        actionRow.Children.Add(_liveDashboardBtn);
        serverCardStack.Children.Add(actionRow);

        _actionStatus = new TextBlock
        {
            Text = "Server is stopped. Start explicitly on a Private LAN interface to accept paired Android dashboards.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        serverCardStack.Children.Add(_actionStatus);
        stack.Children.Add(ThemePalette.CreateCard(serverCardStack));

        // 2. Live Telemetry Summary Card
        var metricsStack = new StackPanel();
        metricsStack.Children.Add(ThemePalette.CreateSectionHeader("Live System Utilization"));
        metricsStack.Children.Add(BuildMeterRow("CPU Utilization", out _cpuPctText, out _cpuBar));
        metricsStack.Children.Add(BuildMeterRow("GPU Utilization", out _gpuPctText, out _gpuBar));
        metricsStack.Children.Add(BuildMeterRow("RAM Utilization", out _ramPctText, out _ramBar));
        stack.Children.Add(ThemePalette.CreateCard(metricsStack));

        // 3. Provider Health Card
        var healthStack = new StackPanel();
        healthStack.Children.Add(ThemePalette.CreateSectionHeader("Subsystem Status"));
        healthStack.Children.Add(ThemePalette.CreateKeyValueRow("Hardware Monitoring", out _hwStatusVal));
        healthStack.Children.Add(ThemePalette.CreateKeyValueRow("CPU Temperature", out _cpuTempStatusVal));
        healthStack.Children.Add(ThemePalette.CreateKeyValueRow("Media Integration", out _mediaStatusVal));
        healthStack.Children.Add(ThemePalette.CreateKeyValueRow("Audio Engine", out _audioStatusVal));
        healthStack.Children.Add(ThemePalette.CreateKeyValueRow("Secure Transport", out _tlsStatusVal));
        stack.Children.Add(ThemePalette.CreateCard(healthStack));

        Root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    public UIElement Root { get; }

    public void Refresh()
    {
        bool running = _controller.Host.IsRunning;
        _serverBadgeText.Text = running ? "RUNNING" : "STOPPED";
        _serverBadgeText.Foreground = running ? ThemePalette.Success : ThemePalette.Warning;
        _serverBadgeBorder.BorderBrush = running ? ThemePalette.Success : ThemePalette.Warning;

        LanInterfaceCandidate? preferred = _controller.ActiveInterface ?? _controller.GetPreferredOrFirstEligibleInterface();
        _addressVal.Text = running && _controller.Host.BoundAddress is not null
            ? _controller.Host.BoundAddress.ToString()
            : preferred?.Address.ToString() ?? "No Private LAN";
        _portVal.Text = running
            ? _controller.Host.BoundPort.ToString()
            : _controller.Settings.PreferredPort.ToString();

        var devices = _controller.Host.Security.GetDevices();
        _pairedVal.Text = devices.Count(d => !d.Revoked).ToString();
        _connectedVal.Text = _controller.Host.Connections.TotalActiveConnections.ToString();

        _startBtn.IsEnabled = !running;
        _stopBtn.IsEnabled = running;

        HardwareTelemetrySample? hw = _controller.Telemetry.LatestHardwareSample;
        UpdateMeter(hw?.Metrics.Cpu.UsagePct, _cpuPctText, _cpuBar);
        UpdateMeter(hw?.Metrics.Gpu.UsagePct, _gpuPctText, _gpuBar);
        UpdateMeter(hw?.RamUsagePct, _ramPctText, _ramBar);

        _hwStatusVal.Text = hw is not null
            ? $"Active · {hw.AvailableGpus.Count} GPU(s) detected"
            : "Initializing";
        _hwStatusVal.Foreground = hw is not null ? ThemePalette.Success : ThemePalette.Warning;

        double? cpuTemp = hw?.Metrics.Cpu.TempC;
        string tempSource = hw?.CpuTemperatureSource ?? "Unavailable";
        _cpuTempStatusVal.Text = cpuTemp.HasValue
            ? $"{cpuTemp.Value:F0} °C ({tempSource})"
            : $"Unavailable ({tempSource})";
        _cpuTempStatusVal.Foreground = cpuTemp.HasValue ? ThemePalette.Success : ThemePalette.Warning;

        MediaStateSnapshot media = _controller.Telemetry.LatestMediaState;
        _mediaStatusVal.Text = media.Media.Availability switch
        {
            "available" => $"GSMTC Active · {media.Media.SourceApp ?? "Media"} ({media.Media.Playback})",
            "noSession" => "GSMTC Ready · No active media session",
            _ => "GSMTC Unavailable"
        };
        _mediaStatusVal.Foreground = media.Media.Availability == "unavailable"
            ? ThemePalette.Warning
            : ThemePalette.Success;

        AudioEndpointStatus audio = _controller.Telemetry.GetAudioStatus();
        _audioStatusVal.Text = audio.IsCapturing
            ? $"WASAPI Capturing · {audio.EndpointName ?? "Default"} ({audio.SampleRate} Hz)"
            : !string.IsNullOrWhiteSpace(audio.EndpointName)
                ? $"WASAPI Standby · {audio.EndpointName}"
                : "WASAPI Ready (starts on audio subscription)";
        _audioStatusVal.Foreground = ThemePalette.Success;

        _tlsStatusVal.Text = running
            ? $"TLS 1.2/1.3 Active · Private LAN · Cert pinned"
            : "TLS 1.2/1.3 Ready · Private LAN only";
        _tlsStatusVal.Foreground = running ? ThemePalette.Success : ThemePalette.SecondaryText;
    }

    private async Task StartServerAsync()
    {
        _startBtn.IsEnabled = false;
        _actionStatus.Text = "Starting secure LAN server…";
        (bool ok, string msg) = await _controller.StartServerAsync();
        _actionStatus.Text = msg;
        _actionStatus.Foreground = ok ? ThemePalette.Success : ThemePalette.Error;
        Refresh();
    }

    private async Task StopServerAsync()
    {
        _stopBtn.IsEnabled = false;
        await _controller.StopServerAsync();
        _actionStatus.Text = "LAN server stopped.";
        _actionStatus.Foreground = ThemePalette.SecondaryText;
        Refresh();
    }

    private async Task OpenLiveDashboardAsync()
    {
        _liveDashboardBtn.IsEnabled = false;
        (bool ok, string msg) = await _controller.OpenLiveDashboardAsync();
        _actionStatus.Text = msg;
        _actionStatus.Foreground = ok ? ThemePalette.AccentSoft : ThemePalette.Error;
        _liveDashboardBtn.IsEnabled = true;
    }

    private static Border BuildStatTile(string label, out TextBlock valueBlock, int column)
    {
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = ThemePalette.SansFont,
            FontSize = 11,
            Foreground = ThemePalette.SecondaryText
        });
        valueBlock = new TextBlock
        {
            Text = "—",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.PrimaryText,
            Margin = new Thickness(0, 4, 0, 0)
        };
        inner.Children.Add(valueBlock);

        var border = new Border
        {
            Background = ThemePalette.MainBg,
            BorderBrush = ThemePalette.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0),
            Child = inner
        };
        Grid.SetColumn(border, column);
        return border;
    }

    private static Grid BuildMeterRow(string label, out TextBlock pctText, out ProgressBar bar)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });

        var lbl = new TextBlock
        {
            Text = label,
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.SecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(lbl, 0);

        bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Height = 8,
            Background = ThemePalette.MainBg,
            Foreground = ThemePalette.Accent,
            BorderBrush = ThemePalette.BorderBrush,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(bar, 1);

        pctText = new TextBlock
        {
            Text = "N/A",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 12.5,
            Foreground = ThemePalette.PrimaryText,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pctText, 2);

        grid.Children.Add(lbl);
        grid.Children.Add(bar);
        grid.Children.Add(pctText);
        return grid;
    }

    private static void UpdateMeter(double? value, TextBlock label, ProgressBar bar)
    {
        if (value is null)
        {
            label.Text = "N/A";
            bar.Value = 0;
            return;
        }

        double clamped = Math.Clamp(value.Value, 0, 100);
        label.Text = $"{clamped:F0}%";
        bar.Value = clamped;
        bar.Foreground = clamped >= 95 ? ThemePalette.Error
            : clamped >= 80 ? ThemePalette.Warning
            : ThemePalette.Accent;
    }
}
