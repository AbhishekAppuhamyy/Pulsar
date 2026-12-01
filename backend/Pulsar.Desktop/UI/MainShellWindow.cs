using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pulsar.Core;
using Pulsar.Desktop.Services;
using Pulsar.Desktop.UI.Views;

namespace Pulsar.Desktop.UI;

internal enum DesktopSection
{
    Overview,
    PairDevice,
    ConnectedDevices,
    Diagnostics,
    Settings,
    About
}

internal sealed class MainShellWindow : Window
{
    private readonly DesktopController _controller;
    private readonly TrayIconService _tray;
    private readonly DispatcherTimer _refreshTimer;

    private readonly Dictionary<DesktopSection, IDesktopView> _views = new();
    private readonly Dictionary<DesktopSection, Button> _navButtons = new();
    private readonly ContentControl _contentHost = new();
    private readonly Ellipse _sidebarDot;
    private readonly TextBlock _sidebarStatusText;

    private DesktopSection _activeSection = DesktopSection.Overview;
    private bool _explicitExit;
    private bool _shownCloseToTrayHint;

    public MainShellWindow(DesktopController controller, bool startMinimized = false)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        Title = "Pulsar";
        Width = 1040;
        Height = 720;
        MinWidth = 860;
        MinHeight = 600;
        Background = ThemePalette.MainBg;
        Foreground = ThemePalette.PrimaryText;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = ThemePalette.LoadWindowIcon();

        // Build all 6 sections
        _views[DesktopSection.Overview] = new OverviewView(_controller, () => NavigateTo(DesktopSection.PairDevice));
        _views[DesktopSection.PairDevice] = new PairDeviceView(_controller);
        _views[DesktopSection.ConnectedDevices] = new ConnectedDevicesView(_controller);
        _views[DesktopSection.Diagnostics] = new DiagnosticsView(_controller);
        _views[DesktopSection.Settings] = new SettingsView(_controller);
        _views[DesktopSection.About] = new AboutView(_controller);

        // Root two-column layout: 220px left sidebar + content host
        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left Sidebar
        var sidebarDock = new DockPanel { LastChildFill = true };

        // Top brand header
        var brandPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(18, 18, 16, 20)
        };
        var logo = ThemePalette.LoadPulsarLogo();
        if (logo is not null)
        {
            brandPanel.Children.Add(new Image
            {
                Source = logo,
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 10, 0)
            });
        }
        brandPanel.Children.Add(new TextBlock
        {
            Text = "PULSAR",
            FontFamily = ThemePalette.SansFont,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = ThemePalette.PrimaryText,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(brandPanel, Dock.Top);
        sidebarDock.Children.Add(brandPanel);

        // Bottom sidebar status pill
        var footerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        _sidebarDot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = ThemePalette.Warning,
            Margin = new Thickness(0, 0, 8, 0)
        };
        _sidebarStatusText = new TextBlock
        {
            Text = "Server stopped",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 11.5,
            Foreground = ThemePalette.SecondaryText
        };
        footerRow.Children.Add(_sidebarDot);
        footerRow.Children.Add(_sidebarStatusText);

        var footerBorder = new Border
        {
            Background = ThemePalette.MainBg,
            BorderBrush = ThemePalette.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(12, 12, 12, 14),
            Child = footerRow
        };
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        sidebarDock.Children.Add(footerBorder);

        // Navigation items
        var navStack = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        AddNavButton(navStack, DesktopSection.Overview, "Overview");
        AddNavButton(navStack, DesktopSection.PairDevice, "Pair Device");
        AddNavButton(navStack, DesktopSection.ConnectedDevices, "Connected Devices");
        AddNavButton(navStack, DesktopSection.Diagnostics, "Diagnostics");
        AddNavButton(navStack, DesktopSection.Settings, "Settings");
        AddNavButton(navStack, DesktopSection.About, "About");
        sidebarDock.Children.Add(navStack);

        var sidebarBorder = new Border
        {
            Background = ThemePalette.SidebarBg,
            BorderBrush = ThemePalette.BorderBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = sidebarDock
        };
        Grid.SetColumn(sidebarBorder, 0);
        rootGrid.Children.Add(sidebarBorder);

        Grid.SetColumn(_contentHost, 1);
        rootGrid.Children.Add(_contentHost);
        Content = rootGrid;

        // Native Windows system tray
        _tray = new TrayIconService(
            onOpenWindow: () => Dispatcher.BeginInvoke(RestoreFromTray),
            onStartServer: () => Dispatcher.BeginInvoke(async () =>
            {
                await _controller.StartServerAsync();
                RefreshActiveViewAndTray();
            }),
            onStopServer: () => Dispatcher.BeginInvoke(async () =>
            {
                await _controller.StopServerAsync();
                RefreshActiveViewAndTray();
            }),
            onPairDevice: () => Dispatcher.BeginInvoke(() =>
            {
                RestoreFromTray();
                NavigateTo(DesktopSection.PairDevice);
            }),
            onOpenLiveDashboard: () => Dispatcher.BeginInvoke(async () =>
            {
                await _controller.OpenLiveDashboardAsync();
            }),
            onExit: () => Dispatcher.BeginInvoke(ExplicitExit));

        _controller.StateChanged += OnControllerStateChanged;

        // Refresh ONLY the currently active view while the window is visible (zero work when hidden/minimized).
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized)
                RefreshActiveViewAndTray();
            else
                UpdateTrayAndSidebarStatus();
        };
        _refreshTimer.Start();

        NavigateTo(DesktopSection.Overview);

        // Explicit opt-in server startup on launch (disabled by default)
        Loaded += async (_, _) =>
        {
            if (_controller.Settings.AutoStartServerOnLaunch)
            {
                await _controller.StartServerAsync();
                RefreshActiveViewAndTray();
            }

            if (startMinimized)
                HideToTray(showHint: false);
        };

        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && TrayLifecyclePolicy.ShouldHideOnMinimize(_controller.Settings))
            {
                HideToTray(showHint: false);
            }
        };
    }

    public void NavigateTo(DesktopSection section)
    {
        _activeSection = section;
        _contentHost.Content = _views[section].Root;

        foreach ((DesktopSection key, Button btn) in _navButtons)
        {
            bool active = key == section;
            btn.Background = active ? ThemePalette.AccentFill : System.Windows.Media.Brushes.Transparent;
            btn.BorderBrush = active ? ThemePalette.Accent : System.Windows.Media.Brushes.Transparent;
            btn.Foreground = active ? ThemePalette.PrimaryText : ThemePalette.SecondaryText;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        RefreshActiveViewAndTray();
    }

    public void RestoreFromTray()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        RefreshActiveViewAndTray();
    }

    public void ExplicitExit()
    {
        _explicitExit = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (TrayLifecyclePolicy.ShouldHideOnClose(_controller.Settings, _explicitExit))
        {
            e.Cancel = true;
            HideToTray(showHint: !_shownCloseToTrayHint);
            _shownCloseToTrayHint = true;
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refreshTimer.Stop();
        _controller.StateChanged -= OnControllerStateChanged;
        _tray.Dispose();
        base.OnClosed(e);
    }

    private void HideToTray(bool showHint)
    {
        Hide();
        if (showHint)
        {
            _tray.ShowTrayNotice(
                "Pulsar is still running",
                "Pulsar was minimized to the system tray. Right-click the tray icon and choose Exit Pulsar to quit.");
        }
    }

    private void OnControllerStateChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(RefreshActiveViewAndTray);
    }

    private void RefreshActiveViewAndTray()
    {
        UpdateTrayAndSidebarStatus();
        if (IsVisible && WindowState != WindowState.Minimized)
            _views[_activeSection].Refresh();
    }

    private void UpdateTrayAndSidebarStatus()
    {
        bool running = _controller.Host.IsRunning;
        string? addr = _controller.Host.BoundAddress?.ToString();
        int port = _controller.Host.BoundPort;
        int connected = _controller.Host.Connections.TotalActiveConnections;

        _sidebarDot.Fill = running ? ThemePalette.Success : ThemePalette.Warning;
        _sidebarStatusText.Text = running
            ? $"Running · {connected} online"
            : "Server stopped";

        _tray.UpdateStatus(running, addr, port, connected);
    }

    private void AddNavButton(StackPanel parent, DesktopSection section, string label)
    {
        var btn = new Button
        {
            Content = label,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            FontFamily = ThemePalette.SansFont,
            FontSize = 13,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 2, 0, 2),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += (_, _) => NavigateTo(section);
        _navButtons[section] = btn;
        parent.Children.Add(btn);
    }
}
