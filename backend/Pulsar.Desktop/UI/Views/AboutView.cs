using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Pulsar.Core;
using Pulsar.Desktop.Services;

namespace Pulsar.Desktop.UI.Views;

internal sealed class AboutView : IDesktopView
{
    private readonly DesktopController _controller;
    private readonly TextBlock _versionVal;
    private readonly TextBlock _runtimeVal;
    private readonly TextBlock _frontendVal;

    public AboutView(DesktopController controller)
    {
        _controller = controller;

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

        // Brand Header Card
        var brandRow = new StackPanel { Orientation = Orientation.Horizontal };
        var logoSource = ThemePalette.LoadPulsarLogo();
        if (logoSource is not null)
        {
            brandRow.Children.Add(new Image
            {
                Source = logoSource,
                Width = 64,
                Height = 64,
                Margin = new Thickness(0, 0, 16, 0)
            });
        }

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = "Pulsar",
            FontFamily = ThemePalette.SansFont,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.PrimaryText
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "Local Windows hardware telemetry, media controller, and audio spectrum host for automotive dashboards.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 13,
            Foreground = ThemePalette.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
        brandRow.Children.Add(titleStack);
        stack.Children.Add(ThemePalette.CreateCard(brandRow));

        // Build Info
        var build = new StackPanel();
        build.Children.Add(ThemePalette.CreateSectionHeader("Build & Architecture"));
        build.Children.Add(ThemePalette.CreateKeyValueRow("Application Version", out _versionVal));
        build.Children.Add(ThemePalette.CreateKeyValueRow(".NET Runtime", out _runtimeVal));
        build.Children.Add(ThemePalette.CreateKeyValueRow("Frontend Bundle", out _frontendVal));
        build.Children.Add(new TextBlock
        {
            Text = "Note: Local release builds are currently unsigned. Windows SmartScreen may display an unrecognized-publisher prompt until code signing is configured.",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12,
            Foreground = ThemePalette.Warning,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        });
        stack.Children.Add(ThemePalette.CreateCard(build));

        // Open-Source Acknowledgements
        var oss = new StackPanel();
        oss.Children.Add(ThemePalette.CreateSectionHeader("Open-Source Acknowledgements"));
        oss.Children.Add(new TextBlock
        {
            Text = "• .NET 10, WPF, ASP.NET Core & SignalR — Microsoft (MIT License)\n"
                 + "• LibreHardwareMonitorLib — LibreHardwareMonitor Contributors (MPL-2.0 License)\n"
                 + "• NAudio.Wasapi — Mark Heath & NAudio Contributors (MIT License)\n"
                 + "• React, TypeScript & Vite — Open-source frontend toolchain (MIT License)\n"
                 + "• Lucide Icons — Lucide Contributors (ISC License)\n"
                 + "• Space Grotesk & JetBrains Mono — Fontsource (OFL-1.1 License)",
            FontFamily = ThemePalette.SansFont,
            FontSize = 12.5,
            Foreground = ThemePalette.SecondaryText,
            LineHeight = 22,
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(ThemePalette.CreateCard(oss));

        Root = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    public UIElement Root { get; }

    public void Refresh()
    {
        _versionVal.Text = _controller.ApplicationVersion;
        _runtimeVal.Text = RuntimeInformation.FrameworkDescription;
        FrontendAssetResolution? assets = _controller.FrontendAssets;
        _frontendVal.Text = assets is not null
            ? $"{assets.BuildId} ({assets.SourceKind})"
            : "Not found";
    }
}
