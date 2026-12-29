using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ComponentTraceView : UserControl
{
    public ComponentTraceView()
    {
        InitializeComponent();
        UiLanguage.Bind(CopySymbols, AutomationProperties.NameProperty, "ProjectCopyPath");
    }

    private void CopySymbolPath(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ComponentTraceViewModel { Symbols: { } path } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            _ = clipboard.SetTextAsync(path);
        }
    }
}
