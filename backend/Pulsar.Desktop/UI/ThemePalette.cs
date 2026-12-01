using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsar.Core;

namespace Pulsar.Desktop.UI;

/// <summary>
/// Centralized dark desktop design tokens and lightweight reusable WPF builders for Pulsar Desktop.
/// Zero heavy blur or high-frequency WPF animations.
/// </summary>
internal static class ThemePalette
{
    public static readonly SolidColorBrush MainBg = Freeze(0x0B, 0x10, 0x17);
    public static readonly SolidColorBrush SidebarBg = Freeze(0x0E, 0x14, 0x1D);
    public static readonly SolidColorBrush SurfaceBg = Freeze(0x13, 0x1D, 0x28);
    public static readonly SolidColorBrush ElevatedBg = Freeze(0x19, 0x25, 0x34);
    public static readonly SolidColorBrush BorderBrush = Freeze(0x29, 0x39, 0x4A);
    public static readonly SolidColorBrush Accent = Freeze(0x38, 0xBD, 0xF8);
    public static readonly SolidColorBrush AccentSoft = Freeze(0x7D, 0xD3, 0xFC);
    public static readonly SolidColorBrush AccentFill = Freeze(0x14, 0x3A, 0x52);
    public static readonly SolidColorBrush PrimaryText = Freeze(0xF1, 0xF5, 0xF9);
    public static readonly SolidColorBrush SecondaryText = Freeze(0x94, 0xA3, 0xB8);
    public static readonly SolidColorBrush Success = Freeze(0x4A, 0xDE, 0x80);
    public static readonly SolidColorBrush Warning = Freeze(0xFB, 0xBF, 0x24);
    public static readonly SolidColorBrush Error = Freeze(0xF8, 0x71, 0x71);

    public static readonly FontFamily SansFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static Border CreateCard(UIElement child, Thickness? padding = null, Thickness? margin = null) =>
        new()
        {
            Background = SurfaceBg,
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = padding ?? new Thickness(16),
            Margin = margin ?? new Thickness(0, 0, 0, 12),
            Child = child
        };

    public static TextBlock CreatePageTitle(string text) =>
        new()
        {
            Text = text,
            FontFamily = SansFont,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryText,
            Margin = new Thickness(0, 0, 0, 4)
        };

    public static TextBlock CreatePageSubtitle(string text) =>
        new()
        {
            Text = text,
            FontFamily = SansFont,
            FontSize = 13,
            Foreground = SecondaryText,
            Margin = new Thickness(0, 0, 0, 16)
        };

    public static TextBlock CreateSectionHeader(string text) =>
        new()
        {
            Text = text,
            FontFamily = SansFont,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryText,
            Margin = new Thickness(0, 0, 0, 10)
        };

    private static readonly ControlTemplate DarkButtonTemplate = BuildDarkButtonTemplate();

    private static ControlTemplate BuildDarkButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.38, "bd"));
        template.Triggers.Add(disabledTrigger);

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, AccentSoft, "bd"));
        template.Triggers.Add(hoverTrigger);

        return template;
    }

    public static Button CreateButton(string label, bool primary = false, bool danger = false)
    {
        var btn = new Button
        {
            Content = label,
            Template = DarkButtonTemplate,
            FontFamily = SansFont,
            FontSize = 12.5,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = danger ? Error : PrimaryText,
            Background = primary ? AccentFill : ElevatedBg,
            BorderBrush = primary ? Accent : danger ? Error : BorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        return btn;
    }

    public static Border CreateBadge(string text, SolidColorBrush color, out TextBlock textBlock)
    {
        textBlock = new TextBlock
        {
            Text = text,
            FontFamily = MonoFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = color
        };

        return new Border
        {
            Background = MainBg,
            BorderBrush = color,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = textBlock
        };
    }

    public static Grid CreateKeyValueRow(string label, out TextBlock valueBlock)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock
        {
            Text = label,
            FontFamily = SansFont,
            FontSize = 12.5,
            Foreground = SecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(lbl, 0);

        valueBlock = new TextBlock
        {
            Text = "—",
            FontFamily = MonoFont,
            FontSize = 12.5,
            Foreground = PrimaryText,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(valueBlock, 1);

        grid.Children.Add(lbl);
        grid.Children.Add(valueBlock);
        return grid;
    }

    public static ImageSource? LoadPulsarLogo()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/pulsar-icon-256.png", UriKind.Absolute);
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = uri;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource? LoadWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Pulsar.ico");
            if (File.Exists(iconPath))
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(iconPath, UriKind.Absolute);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                return img;
            }
            return LoadPulsarLogo();
        }
        catch
        {
            return null;
        }
    }

    public static BitmapSource RenderQrBitmap(string payload, int pixelsPerModule = 6, int quietZone = 3)
    {
        bool[,] matrix = QrCodeEncoder.Encode(payload);
        int modules = matrix.GetLength(0);
        int totalModules = modules + quietZone * 2;
        int dim = totalModules * pixelsPerModule;
        int stride = dim * 4;
        byte[] pixels = new byte[stride * dim];

        // Fill white background (BGRA)
        Array.Fill(pixels, (byte)255);

        for (int r = 0; r < modules; r++)
        {
            for (int c = 0; c < modules; c++)
            {
                if (!matrix[r, c]) continue;
                int py0 = (r + quietZone) * pixelsPerModule;
                int px0 = (c + quietZone) * pixelsPerModule;
                for (int dy = 0; dy < pixelsPerModule; dy++)
                {
                    int rowOff = (py0 + dy) * stride;
                    for (int dx = 0; dx < pixelsPerModule; dx++)
                    {
                        int off = rowOff + (px0 + dx) * 4;
                        pixels[off] = 0x17;     // B
                        pixels[off + 1] = 0x10; // G
                        pixels[off + 2] = 0x0B; // R
                        pixels[off + 3] = 0xFF; // A
                    }
                }
            }
        }

        var bmp = BitmapSource.Create(dim, dim, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }
}
