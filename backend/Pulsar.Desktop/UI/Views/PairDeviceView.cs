using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class PairDeviceView : IDesktopView
{
    private readonly DesktopController _controller;

    private readonly TextBlock _serverAddrText;
    private readonly TextBlock _countdownText;
    private readonly TextBlock _expiresText;
    private readonly TextBlock _statusNote;
    private readonly Image _qrImage;
    private readonly Border _qrFrame;
    private readonly TextBlock _qrPlaceholder;

    private readonly Button _generateBtn;
    private readonly Button _regenerateBtn;
    private readonly Button _copyCodeBtn;
    private readonly Button _cancelBtn;

    private readonly Border _pendingCard;
    private readonly TextBlock _pendingInfo;
    private string? _pendingDeviceId;
    private string? _renderedQrPayload;

    public PairDeviceView(DesktopController controller)
    {
        _controller = controller;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        stack.Children.Add(ThemePalette.CreatePageTitle("Pair Device"));
        stack.Children.Add(ThemePalette.CreatePageSubtitle("Generate a single-use, 120-second QR invitation to pair an Android Pulsar dashboard over your private LAN."));

        // Main two-column layout: crisp >= 400x400 QR code on left, controls & instructions on right
        var bodyGrid = new Grid();
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: QR Card
        var qrStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        _qrImage = new Image
        {
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(_qrImage, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(_qrImage, EdgeMode.Aliased);

        _qrPlaceholder = new TextBlock
        {
            Text = "No active invitation.\nStart the server and click\nGenerate Invitation.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 13,
            Foreground = ThemePalette.SecondaryText,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var qrBoxGrid = new Grid
        {
            MinWidth = 420,
            MinHeight = 420,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        qrBoxGrid.Children.Add(_qrPlaceholder);
        qrBoxGrid.Children.Add(_qrImage);

        _qrFrame = new Border
        {
            Background = ThemePalette.MainBg,
            BorderBrush = ThemePalette.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Child = qrBoxGrid
        };
        qrStack.Children.Add(_qrFrame);

        _countdownText = new TextBlock
        {
            Text = "No active invitation",
            FontFamily = ThemePalette.MonoFont,
            FontSize = 12,
            Foreground = ThemePalette.SecondaryText,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0)
        };
        qrStack.Children.Add(_countdownText);

        var qrCard = ThemePalette.CreateCard(qrStack, margin: new Thickness(0, 0, 12, 12));
        Grid.SetColumn(qrCard, 0);
        bodyGrid.Children.Add(qrCard);

        // Right: Details + Actions + Instructions
        var rightStack = new StackPanel();
        rightStack.Children.Add(ThemePalette.CreateSectionHeader("Invitation Details"));
        rightStack.Children.Add(ThemePalette.CreateKeyValueRow("Server Address", out _serverAddrText));
        rightStack.Children.Add(ThemePalette.CreateKeyValueRow("Expiration", out _expiresText));

        _generateBtn = ThemePalette.CreateButton("Generate Invitation", primary: true);
        _regenerateBtn = ThemePalette.CreateButton("Regenerate");
        _copyCodeBtn = ThemePalette.CreateButton("Copy Pairing Code");
        _cancelBtn = ThemePalette.CreateButton("Cancel Invitation", danger: true);
        _generateBtn.Margin = new Thickness(0, 12, 8, 0);
        _regenerateBtn.Margin = new Thickness(0, 12, 8, 0);
        _copyCodeBtn.Margin = new Thickness(0, 12, 8, 0);
        _cancelBtn.Margin = new Thickness(0, 12, 0, 0);

        _generateBtn.Click += (_, _) => GenerateInvitation();
        _regenerateBtn.Click += (_, _) => GenerateInvitation();
        _copyCodeBtn.Click += (_, _) => CopyPairingCode();
        _cancelBtn.Click += (_, _) =>
        {
            _controller.Host.Security.CancelInvitation();
            if (_statusNote is not null)
                _statusNote.Text = "Pairing invitation cancelled.";
            Refresh();
        };

        var btnRow = new WrapPanel { Orientation = Orientation.Horizontal };
        btnRow.Children.Add(_generateBtn);
        btnRow.Children.Add(_regenerateBtn);
        btnRow.Children.Add(_copyCodeBtn);
        btnRow.Children.Add(_cancelBtn);
        rightStack.Children.Add(btnRow);

        _statusNote = new TextBlock
        {
            Text = "Invitations are single-use and expire automatically after 120 seconds. Secrets are never written to logs.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 12)
        };
        rightStack.Children.Add(_statusNote);

        rightStack.Children.Add(ThemePalette.CreateSectionHeader("Pairing Steps"));
        rightStack.Children.Add(new TextBlock
        {
            Text = "1. Confirm your PC and Android phone are on the same Private Wi-Fi network.\n"
                 + "2. Start the local LAN server from Overview (if not already running).\n"
                 + "3. Click Generate Invitation and scan the QR code in the Pulsar Android app (or use Copy Pairing Code to paste it manually).\n"
                 + "4. Verify the 8-character confirmation code (XXXX-XXXX) below and click Approve Device.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.SecondaryText,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap
        });

        var infoCard = ThemePalette.CreateCard(rightStack);
        Grid.SetColumn(infoCard, 1);
        bodyGrid.Children.Add(infoCard);
        stack.Children.Add(bodyGrid);

        // Pending Approval Card
        var pendingStack = new StackPanel();
        pendingStack.Children.Add(ThemePalette.CreateSectionHeader("Pending Device Approval"));
        _pendingInfo = new TextBlock
        {
            FontFamily = ThemePalette.SansFont,
            FontSize = 13,
            Foreground = ThemePalette.PrimaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        pendingStack.Children.Add(_pendingInfo);

        var approveBtn = ThemePalette.CreateButton("Approve Device", primary: true);
        var denyBtn = ThemePalette.CreateButton("Deny", danger: true);
        approveBtn.Margin = new Thickness(0, 0, 8, 0);
        approveBtn.Click += (_, _) =>
        {
            if (_pendingDeviceId is not null)
            {
                _controller.Host.Security.ApprovePendingClaim(_pendingDeviceId);
                _statusNote.Text = "Device approved and granted access.";
                Refresh();
            }
        };
        denyBtn.Click += (_, _) =>
        {
            if (_pendingDeviceId is not null)
            {
                _controller.Host.Security.DenyPendingClaim(_pendingDeviceId);
                _statusNote.Text = "Pending pairing request denied.";
                Refresh();
            }
        };

        var pendingRow = new StackPanel { Orientation = Orientation.Horizontal };
        pendingRow.Children.Add(approveBtn);
        pendingRow.Children.Add(denyBtn);
        pendingStack.Children.Add(pendingRow);

        _pendingCard = ThemePalette.CreateCard(pendingStack);
        _pendingCard.BorderBrush = ThemePalette.Warning;
        _pendingCard.Visibility = Visibility.Collapsed;
        stack.Children.Add(_pendingCard);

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
        _serverAddrText.Text = running
            ? $"https://{_controller.Host.BoundAddress}:{_controller.Host.BoundPort}"
            : "Server stopped (start server on Overview first)";

        ActiveInviteView? invite = _controller.Host.Security.GetActiveInvite();
        _generateBtn.IsEnabled = running && invite is null;
        _regenerateBtn.IsEnabled = running && invite is not null;
        _copyCodeBtn.IsEnabled = running && invite is not null;
        _cancelBtn.IsEnabled = invite is not null;

        if (invite is not null && running)
        {
            TimeSpan remaining = invite.ExpiresAt - DateTimeOffset.UtcNow;
            int seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
            _countdownText.Text = $"Expires in {seconds} s";
            _countdownText.Foreground = seconds <= 20 ? ThemePalette.Warning : ThemePalette.AccentSoft;
            _expiresText.Text = invite.ExpiresAt.ToLocalTime().ToString("HH:mm:ss");

            if (!string.Equals(_renderedQrPayload, invite.QrPayloadJson, StringComparison.Ordinal))
            {
                _renderedQrPayload = invite.QrPayloadJson;
                BitmapSource bmp = ThemePalette.RenderQrBitmap(invite.QrPayloadJson, QrCodeEncoder.DefaultMinPixelDimension);
                _qrImage.Width = bmp.PixelWidth;
                _qrImage.Height = bmp.PixelHeight;
                _qrImage.Source = bmp;
            }
            _qrFrame.Background = Brushes.White;
            _qrImage.Visibility = Visibility.Visible;
            _qrPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            _renderedQrPayload = null;
            _qrImage.Source = null;
            _qrFrame.Background = ThemePalette.MainBg;
            _qrImage.Visibility = Visibility.Collapsed;
            _qrPlaceholder.Visibility = Visibility.Visible;
            _countdownText.Text = running ? "Ready to generate invitation" : "Start server to pair a device";
            _countdownText.Foreground = ThemePalette.SecondaryText;
            _expiresText.Text = "—";
        }

        PendingPairingClaim? pending = _controller.Host.Security.GetPendingClaim();
        if (pending is not null)
        {
            _pendingDeviceId = pending.DeviceId;
            TimeSpan rem = pending.ExpiresAt - DateTimeOffset.UtcNow;
            _pendingInfo.Text =
                $"Device \"{pending.DeviceName}\" wants to pair.\n"
                + $"Confirmation code: {pending.ConfirmationCode}   (expires in {Math.Max(0, (int)rem.TotalSeconds)} s)";
            _pendingCard.Visibility = Visibility.Visible;
        }
        else
        {
            _pendingDeviceId = null;
            _pendingCard.Visibility = Visibility.Collapsed;
        }
    }

    private void GenerateInvitation()
    {
        if (!_controller.Host.IsRunning)
        {
            _statusNote.Text = "Start the LAN server before generating a pairing invitation.";
            return;
        }

        try
        {
            _controller.Host.CreatePairingInvitation();
            _statusNote.Text = "New single-use invitation generated. Scan the QR code within 120 seconds.";
            Refresh();
        }
        catch (Exception ex)
        {
            _controller.RecordError($"Pairing invitation error: {ex.Message}");
            _statusNote.Text = ex.Message;
        }
    }

    private void CopyPairingCode()
    {
        ActiveInviteView? invite = _controller.Host.Security.GetActiveInvite();
        if (invite is null || !_controller.Host.IsRunning)
        {
            _statusNote.Text = "No active pairing invitation to copy.";
            return;
        }

        try
        {
            Clipboard.SetText(invite.QrPayloadJson);
            _statusNote.Text = "Single-use pairing code copied to clipboard. Paste it into Pulsar Android (Paste Pairing Code) within 120 seconds.";
        }
        catch (Exception ex)
        {
            _statusNote.Text = $"Failed to copy pairing code: {ex.Message}";
        }
    }
}
