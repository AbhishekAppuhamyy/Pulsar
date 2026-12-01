using System.Windows;
using System.Windows.Controls;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class ConnectedDevicesView : IDesktopView
{
    private readonly DesktopController _controller;
    private readonly StackPanel _listPanel = new();
    private string _lastSignature = string.Empty;

    public ConnectedDevicesView(DesktopController controller)
    {
        _controller = controller;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        stack.Children.Add(ThemePalette.CreatePageTitle("Connected Devices"));
        stack.Children.Add(ThemePalette.CreatePageSubtitle("Manage paired Android dashboards, rename devices, disconnect active sessions, or revoke access."));
        stack.Children.Add(_listPanel);

        Root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    public UIElement Root { get; }

    public void Refresh()
    {
        IReadOnlyList<ConnectedDeviceSummary> devices = _controller.Host.Security.GetDevices();
        string signature = string.Join("|", devices.Select(d =>
            $"{d.DeviceId}:{d.DeviceName}:{d.ActiveConnections}:{d.Revoked}:{d.LastSeenAt?.ToUnixTimeSeconds()}"));
        if (string.Equals(signature, _lastSignature, StringComparison.Ordinal))
            return;

        _lastSignature = signature;
        _listPanel.Children.Clear();

        if (devices.Count == 0)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 24) };
            empty.Children.Add(new TextBlock
            {
                Text = "No paired devices yet",
                FontFamily = ThemePalette.SansFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.PrimaryText,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            empty.Children.Add(new TextBlock
            {
                Text = "Open Pair Device to generate a single-use QR invitation for your Android phone.",
                FontFamily = ThemePalette.SansFont,
                FontSize = 12.5,
                Foreground = ThemePalette.SecondaryText,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            _listPanel.Children.Add(ThemePalette.CreateCard(empty));
            return;
        }

        foreach (ConnectedDeviceSummary device in devices)
        {
            _listPanel.Children.Add(BuildDeviceCard(device));
        }
    }

    private Border BuildDeviceCard(ConnectedDeviceSummary device)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = device.DeviceName,
            FontFamily = ThemePalette.SansFont,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.PrimaryText,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });

        string statusText = device.Revoked
            ? "REVOKED"
            : device.ActiveConnections > 0
                ? $"ONLINE ({device.ActiveConnections})"
                : "OFFLINE";
        var statusColor = device.Revoked
            ? ThemePalette.Error
            : device.ActiveConnections > 0
                ? ThemePalette.Success
                : ThemePalette.SecondaryText;
        titleRow.Children.Add(ThemePalette.CreateBadge(statusText, statusColor, out _));
        info.Children.Add(titleRow);

        string pairedLocal = device.PairedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        string lastSeenLocal = device.LastSeenAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "Never";
        info.Children.Add(new TextBlock
        {
            Text = $"ID: {device.DeviceId}   ·   Paired: {pairedLocal}   ·   Last seen: {lastSeenLocal}",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 11,
            Foreground = ThemePalette.SecondaryText,
            Margin = new Thickness(0, 6, 0, 0)
        });

        Grid.SetColumn(info, 0);
        grid.Children.Add(info);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (!device.Revoked)
        {
            var renameBtn = ThemePalette.CreateButton("Rename");
            renameBtn.Margin = new Thickness(0, 0, 6, 0);
            renameBtn.Click += (_, _) => PromptRename(device);
            actions.Children.Add(renameBtn);

            var disconnectBtn = ThemePalette.CreateButton("Disconnect");
            disconnectBtn.Margin = new Thickness(0, 0, 6, 0);
            disconnectBtn.IsEnabled = device.ActiveConnections > 0;
            disconnectBtn.Click += (_, _) =>
            {
                _controller.Host.Security.DisconnectDevice(device.DeviceId, _controller.Telemetry.SetSpectrumInterest);
                _lastSignature = string.Empty;
                Refresh();
            };
            actions.Children.Add(disconnectBtn);

            var revokeBtn = ThemePalette.CreateButton("Revoke Access", danger: true);
            revokeBtn.Click += (_, _) =>
            {
                MessageBoxResult confirm = MessageBox.Show(
                    $"Revoke access for \"{device.DeviceName}\"?\n\nActive connections will be terminated immediately and the device will need to be re-paired.",
                    "Confirm Device Revocation",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm == MessageBoxResult.Yes)
                {
                    _controller.Host.Security.RevokeDevice(device.DeviceId, _controller.Telemetry.SetSpectrumInterest);
                    _lastSignature = string.Empty;
                    Refresh();
                }
            };
            actions.Children.Add(revokeBtn);
        }

        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        return ThemePalette.CreateCard(grid);
    }

    private void PromptRename(ConnectedDeviceSummary device)
    {
        var dialog = new Window
        {
            Title = "Rename Device",
            Width = 380,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(Root),
            ResizeMode = ResizeMode.NoResize,
            Background = ThemePalette.MainBg,
            Foreground = ThemePalette.PrimaryText
        };

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Enter a new display name (1–64 characters):",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.SecondaryText,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var input = new TextBox
        {
            Text = device.DeviceName,
            Background = ThemePalette.SurfaceBg,
            Foreground = ThemePalette.PrimaryText,
            BorderBrush = ThemePalette.BorderBrush,
            Padding = new Thickness(8, 6, 8, 6),
            FontFamily = ThemePalette.SansFont,
            FontSize = 13
        };
        root.Children.Add(input);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var cancel = ThemePalette.CreateButton("Cancel");
        cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.Click += (_, _) => dialog.Close();

        var save = ThemePalette.CreateButton("Save", primary: true);
        save.Click += (_, _) =>
        {
            if (_controller.Host.Security.RenameDevice(device.DeviceId, input.Text))
            {
                _lastSignature = string.Empty;
                Refresh();
                dialog.Close();
            }
            else
            {
                MessageBox.Show("Device name must be 1–64 printable characters.", "Invalid Name", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        row.Children.Add(cancel);
        row.Children.Add(save);
        root.Children.Add(row);
        dialog.Content = root;
        dialog.ShowDialog();
    }
}
