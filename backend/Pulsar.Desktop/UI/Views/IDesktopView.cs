using System.Windows;

namespace Pulsar.Desktop.UI.Views;

internal interface IDesktopView
{
    UIElement Root { get; }
    void Refresh();
}
