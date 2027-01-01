using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class ExampleExtensionView : UserControl
{
    public ExampleExtensionView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void Clicked(object? sender, RoutedEventArgs args)
    {
        ((Button)sender!).Content = "Clicked";
    }
}
