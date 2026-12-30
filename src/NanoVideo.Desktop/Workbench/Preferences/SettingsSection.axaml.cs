using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class SettingsSection : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<SettingsSection, string>(nameof(Title), "");
    public static readonly StyledProperty<string> HintProperty =
        AvaloniaProperty.Register<SettingsSection, string>(nameof(Hint), "");

    public SettingsSection()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    private void ShowHint(object? sender, RoutedEventArgs e) => ToolTip.SetIsOpen(Info, true);

    private void HideHint(object? sender, RoutedEventArgs e) => ToolTip.SetIsOpen(Info, false);

    private void OnInfoKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ToolTip.GetIsOpen(Info))
        {
            ToolTip.SetIsOpen(Info, false);
            e.Handled = true;
        }
    }
}
