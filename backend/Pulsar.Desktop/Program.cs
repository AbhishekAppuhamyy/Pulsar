using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Pulsar.Server;

namespace Pulsar.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var services = new ServiceCollection();
        services.AddPulsarServer();
        using var provider = services.BuildServiceProvider();
        if (args is ["--probe", var output])
        {
            using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(Task.Run(ProviderProbe.ReadAsync).GetAwaiter().GetResult());
            return 0;
        }

        var report = new TextBox { Text = "Ready to inspect local providers.", IsReadOnly = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
        var button = new Button { Content = "Inspect Windows providers", Padding = new Thickness(12) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { report.Text = await Task.Run(ProviderProbe.ReadAsync); }
            finally { button.IsEnabled = true; }
        };
        var panel = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(button, Dock.Top);
        panel.Children.Add(button);
        panel.Children.Add(report);
        return new Application().Run(new Window { Title = "Pulsar · Provider diagnostics",
            Width = 640, Height = 480, Content = panel });
    }
}
