using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Pulsar.Core;

namespace Pulsar.Desktop.Services;

/// <summary>
/// Native Windows system tray integration using System.Windows.Forms.NotifyIcon.
/// Guarantees clean icon disposal on exit so no ghost tray icons remain.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _startServerItem;
    private readonly ToolStripMenuItem _stopServerItem;
    private readonly Icon? _ownedIcon;
    private bool _disposed;

    public TrayIconService(
        Action onOpenWindow,
        Action onStartServer,
        Action onStopServer,
        Action onPairDevice,
        Action onOpenLiveDashboard,
        Action onExit)
    {
        _ownedIcon = LoadTrayIcon();
        _startServerItem = new ToolStripMenuItem("Start Server", null, (_, _) => onStartServer());
        _stopServerItem = new ToolStripMenuItem("Stop Server", null, (_, _) => onStopServer()) { Enabled = false };

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Open Pulsar", null, (_, _) => onOpenWindow())
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startServerItem);
        menu.Items.Add(_stopServerItem);
        menu.Items.Add(new ToolStripMenuItem("Pair New Device", null, (_, _) => onPairDevice()));
        menu.Items.Add(new ToolStripMenuItem("Open Live Dashboard", null, (_, _) => onOpenLiveDashboard()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit Pulsar", null, (_, _) => onExit()));

        _notifyIcon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = TrayLifecyclePolicy.BuildTooltip(false, null, 0, 0),
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => onOpenWindow();
    }

    public void UpdateStatus(bool serverRunning, string? address, int port, int connectedDevices)
    {
        if (_disposed)
            return;

        _notifyIcon.Text = TrayLifecyclePolicy.BuildTooltip(serverRunning, address, port, connectedDevices);
        _startServerItem.Enabled = !serverRunning;
        _stopServerItem.Enabled = serverRunning;
    }

    public void ShowTrayNotice(string title, string message)
    {
        if (_disposed)
            return;

        try
        {
            _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.Info);
        }
        catch
        {
            // Ignore OS balloon failures.
        }
    }

    private static Icon? LoadTrayIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Pulsar.ico");
            if (File.Exists(iconPath))
                return new Icon(iconPath);

            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                return Icon.ExtractAssociatedIcon(exePath);
        }
        catch
        {
            // Fall back to default icon.
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
        }
        catch
        {
        }

        _ownedIcon?.Dispose();
    }
}
