using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class SettingsView : IDesktopView
{
    private readonly DesktopController _controller;

    private readonly CheckBox _startWithWindowsCheck;
    private readonly CheckBox _startMinimizedCheck;
    private readonly CheckBox _minimizeToTrayCheck;
    private readonly CheckBox _closeToTrayCheck;

    private readonly CheckBox _autoStartServerCheck;
    private readonly ComboBox _interfaceCombo;
    private readonly TextBox _portBox;
    private readonly TextBlock _privateNetStatus;

    private readonly ComboBox _gpuCombo;
    private readonly ComboBox _nicCombo;
    private readonly ComboBox _mediaSessionCombo;
    private readonly CheckBox _diagLoggingCheck;
    private readonly TextBlock _saveFeedback;

    private bool _loading;

    public SettingsView(DesktopController controller)
    {
        _controller = controller;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        stack.Children.Add(ThemePalette.CreatePageTitle("Settings"));
        stack.Children.Add(ThemePalette.CreatePageSubtitle("Configure startup behavior, explicit LAN server preferences, and monitored hardware/media sources."));

        // 1. General
        var gen = new StackPanel();
        gen.Children.Add(ThemePalette.CreateSectionHeader("General & System Tray"));
        _startWithWindowsCheck = CreateCheck("Start Pulsar when I sign in to Windows (per-user, disabled by default)");
        _startMinimizedCheck = CreateCheck("Start minimized to system tray");
        _minimizeToTrayCheck = CreateCheck("Minimize to system tray");
        _closeToTrayCheck = CreateCheck("Close button hides to system tray instead of exiting");

        _startWithWindowsCheck.Checked += (_, _) => PersistToggles();
        _startWithWindowsCheck.Unchecked += (_, _) => PersistToggles();
        _startMinimizedCheck.Checked += (_, _) => PersistToggles();
        _startMinimizedCheck.Unchecked += (_, _) => PersistToggles();
        _minimizeToTrayCheck.Checked += (_, _) => PersistToggles();
        _minimizeToTrayCheck.Unchecked += (_, _) => PersistToggles();
        _closeToTrayCheck.Checked += (_, _) => PersistToggles();
        _closeToTrayCheck.Unchecked += (_, _) => PersistToggles();

        gen.Children.Add(_startWithWindowsCheck);
        gen.Children.Add(_startMinimizedCheck);
        gen.Children.Add(_minimizeToTrayCheck);
        gen.Children.Add(_closeToTrayCheck);
        stack.Children.Add(ThemePalette.CreateCard(gen));

        // 2. Server
        var srv = new StackPanel();
        srv.Children.Add(ThemePalette.CreateSectionHeader("Local LAN Server"));
        _autoStartServerCheck = CreateCheck("Explicit opt-in: start LAN server automatically when Pulsar launches (Private networks only)");
        _autoStartServerCheck.Checked += (_, _) => PersistToggles();
        _autoStartServerCheck.Unchecked += (_, _) => PersistToggles();
        srv.Children.Add(_autoStartServerCheck);

        _interfaceCombo = CreateDarkCombo(nameof(LanInterfaceCandidate.DisplayLabel));
        _interfaceCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _interfaceCombo.SelectedItem is LanInterfaceCandidate nic)
                _controller.UpdateSettings(_controller.Settings with { PreferredInterfaceId = nic.AdapterId });
        };

        _portBox = new TextBox
        {
            Width = 90,
            Background = ThemePalette.MainBg,
            Foreground = ThemePalette.PrimaryText,
            BorderBrush = ThemePalette.BorderBrush,
            Padding = new Thickness(8, 5, 8, 5),
            FontFamily = ThemePalette.MonoFont,
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var applyPortBtn = ThemePalette.CreateButton("Save Port");
        applyPortBtn.Click += (_, _) =>
        {
            if (DesktopSettingsValidator.TryValidatePort(_portBox.Text, out int port))
            {
                _controller.UpdateSettings(_controller.Settings with { PreferredPort = port });
                ShowFeedback($"Saved listening port {port}. Restart server if currently running.", false);
            }
            else
            {
                ShowFeedback("Port must be between 1024 and 65535.", true);
            }
        };

        var refreshIfBtn = ThemePalette.CreateButton("Refresh Interfaces");
        refreshIfBtn.Margin = new Thickness(8, 0, 0, 0);
        refreshIfBtn.Click += (_, _) =>
        {
            _controller.RefreshInterfaces();
            Refresh();
        };

        var rotateBtn = ThemePalette.CreateButton("Rotate TLS Certificate", danger: true);
        rotateBtn.Margin = new Thickness(8, 0, 0, 0);
        rotateBtn.Click += async (_, _) =>
        {
            MessageBoxResult res = MessageBox.Show(
                "Rotating the TLS certificate resets the host identity and revokes all paired devices. Continue?",
                "Rotate TLS Certificate",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
            {
                (bool ok, string msg) = await _controller.RotateCertificateAsync();
                ShowFeedback(msg, !ok);
            }
        };

        srv.Children.Add(LabeledRow("LAN Interface", _interfaceCombo));
        var portRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        portRow.Children.Add(_portBox);
        portRow.Children.Add(applyPortBtn);
        portRow.Children.Add(refreshIfBtn);
        portRow.Children.Add(rotateBtn);
        srv.Children.Add(LabeledRow("Listening Port", portRow));

        _privateNetStatus = new TextBlock
        {
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        srv.Children.Add(_privateNetStatus);
        stack.Children.Add(ThemePalette.CreateCard(srv));

        // 3. Hardware & Media
        var hw = new StackPanel();
        hw.Children.Add(ThemePalette.CreateSectionHeader("Hardware, Audio & Media"));
        _gpuCombo = CreateDarkCombo(nameof(GpuAdapterInfo.DisplayLabel));
        _gpuCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _gpuCombo.SelectedItem is GpuAdapterInfo gpu)
                _controller.UpdateSettings(_controller.Settings with { PreferredGpuId = gpu.Id });
        };

        _nicCombo = CreateDarkCombo(nameof(NetworkAdapterInfo.Name));
        _nicCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _nicCombo.SelectedItem is NetworkAdapterInfo nic)
                _controller.UpdateSettings(_controller.Settings with { PreferredNetworkAdapterId = nic.Id });
        };

        _mediaSessionCombo = CreateDarkCombo("Label");
        _mediaSessionCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _mediaSessionCombo.SelectedItem is MediaChoice choice)
                _controller.UpdateSettings(_controller.Settings with { PreferredMediaSessionId = choice.Id });
        };

        hw.Children.Add(LabeledRow("Preferred GPU", _gpuCombo));
        hw.Children.Add(LabeledRow("Monitored NIC", _nicCombo));
        hw.Children.Add(LabeledRow("Media Session", _mediaSessionCombo));
        hw.Children.Add(new TextBlock
        {
            Text = "Audio capture automatically follows the default Windows playback endpoint via WASAPI loopback.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.SecondaryText,
            Margin = new Thickness(0, 6, 0, 0)
        });
        stack.Children.Add(ThemePalette.CreateCard(hw));

        // 4. Diagnostics & Storage
        var diag = new StackPanel();
        diag.Children.Add(ThemePalette.CreateSectionHeader("Diagnostics & Data Storage"));
        _diagLoggingCheck = CreateCheck("Enable diagnostic event capture in memory (never stores tokens or secrets)");
        _diagLoggingCheck.Checked += (_, _) => PersistToggles();
        _diagLoggingCheck.Unchecked += (_, _) => PersistToggles();
        diag.Children.Add(_diagLoggingCheck);

        var diagBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var exportBtn = ThemePalette.CreateButton("Export Sanitized Diagnostics", primary: true);
        exportBtn.Margin = new Thickness(0, 0, 8, 0);
        exportBtn.Click += (_, _) => ExportDiagnostics();

        var openFolderBtn = ThemePalette.CreateButton("Open App Data Directory");
        openFolderBtn.Click += (_, _) => _controller.OpenAppDataFolder();

        diagBtns.Children.Add(exportBtn);
        diagBtns.Children.Add(openFolderBtn);
        diag.Children.Add(diagBtns);

        diag.Children.Add(new TextBlock
        {
            Text = $"Settings file: {_controller.SettingsStore.FilePath}  (Paired credentials stay encrypted in DPAPI grants.dpapi)",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 11,
            Foreground = ThemePalette.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });
        stack.Children.Add(ThemePalette.CreateCard(diag));

        _saveFeedback = new TextBlock
        {
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.Success,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed
        };
        stack.Children.Add(_saveFeedback);

        Root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    public UIElement Root { get; }

    public void Refresh()
    {
        _loading = true;
        try
        {
            DesktopSettings s = _controller.Settings;
            _startWithWindowsCheck.IsChecked = s.StartWithWindows;
            _startMinimizedCheck.IsChecked = s.StartMinimized;
            _minimizeToTrayCheck.IsChecked = s.MinimizeToTray;
            _closeToTrayCheck.IsChecked = s.CloseToTray;
            _autoStartServerCheck.IsChecked = s.AutoStartServerOnLaunch;
            _diagLoggingCheck.IsChecked = s.EnableDiagnosticLogging;

            if (!_portBox.IsFocused)
                _portBox.Text = s.PreferredPort.ToString();

            var ifaces = _controller.Interfaces;
            _interfaceCombo.ItemsSource = ifaces;
            _interfaceCombo.SelectedItem = ifaces.FirstOrDefault(i => i.AdapterId == s.PreferredInterfaceId)
                ?? _controller.GetPreferredOrFirstEligibleInterface()
                ?? ifaces.FirstOrDefault();

            int eligibleCount = ifaces.Count(i => i.IsEligible);
            _privateNetStatus.Text = eligibleCount > 0
                ? $"{eligibleCount} eligible Private LAN interface(s) detected."
                : "No Private LAN interface currently detected. Set your Windows network profile to Private to start the server.";

            HardwareTelemetrySample? hw = _controller.Telemetry.LatestHardwareSample;
            if (hw is not null)
            {
                _gpuCombo.ItemsSource = hw.AvailableGpus;
                _gpuCombo.SelectedItem = hw.AvailableGpus.FirstOrDefault(g => g.Id == hw.SelectedGpuId)
                    ?? hw.AvailableGpus.FirstOrDefault();

                _nicCombo.ItemsSource = hw.AvailableNetworkAdapters;
                _nicCombo.SelectedItem = hw.AvailableNetworkAdapters.FirstOrDefault(n => n.Id == hw.SelectedNetworkAdapterId)
                    ?? hw.AvailableNetworkAdapters.FirstOrDefault();
            }

            MediaStateSnapshot media = _controller.Telemetry.LatestMediaState;
            var choices = new List<MediaChoice> { new(null, "Auto (active Windows session)") };
            choices.AddRange(media.AvailableSessions.Select(ms => new MediaChoice(ms.SessionId, ms.DisplayLabel)));
            _mediaSessionCombo.ItemsSource = choices;
            _mediaSessionCombo.SelectedItem = choices.FirstOrDefault(c => c.Id == media.SelectedSessionId)
                ?? choices[0];
        }
        finally
        {
            _loading = false;
        }
    }

    private void PersistToggles()
    {
        if (_loading) return;
        _controller.UpdateSettings(_controller.Settings with
        {
            StartWithWindows = _startWithWindowsCheck.IsChecked == true,
            StartMinimized = _startMinimizedCheck.IsChecked == true,
            MinimizeToTray = _minimizeToTrayCheck.IsChecked == true,
            CloseToTray = _closeToTrayCheck.IsChecked == true,
            AutoStartServerOnLaunch = _autoStartServerCheck.IsChecked == true,
            EnableDiagnosticLogging = _diagLoggingCheck.IsChecked == true
        });
        ShowFeedback("Settings saved.", false);
    }

    private void ExportDiagnostics()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Sanitized Pulsar Diagnostics",
            Filter = "JSON Diagnostics (*.json)|*.json",
            FileName = $"pulsar-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            string saved = _controller.ExportSanitizedDiagnostics(dialog.FileName);
            ShowFeedback($"Sanitized diagnostics saved to {saved}.", false);
        }
        catch (Exception ex)
        {
            ShowFeedback($"Export failed: {ex.Message}", true);
        }
    }

    private void ShowFeedback(string message, bool isError)
    {
        _saveFeedback.Text = message;
        _saveFeedback.Foreground = isError ? ThemePalette.Error : ThemePalette.Success;
        _saveFeedback.Visibility = Visibility.Visible;
    }

    private static CheckBox CreateCheck(string text) =>
        new()
        {
            Content = text,
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.PrimaryText,
            Margin = new Thickness(0, 5, 0, 5)
        };

    private static ComboBox CreateDarkCombo(string displayMemberPath) =>
        new()
        {
            DisplayMemberPath = displayMemberPath,
            MinWidth = 300,
            Padding = new Thickness(8, 5, 8, 5),
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5
        };

    private static Grid LabeledRow(string label, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock
        {
            Text = label,
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.SecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(lbl);
        g.Children.Add(control);
        return g;
    }

    private sealed record MediaChoice(string? Id, string Label);
}
