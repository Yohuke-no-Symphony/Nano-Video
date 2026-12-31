using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class TextFormatBar : UserControl
{
    private readonly List<(ToggleButton Button, Func<bool?> Read)> options = [];

    public TextFormatBar()
    {
        InitializeComponent();
    }

    public ToggleButton Add(string key, Func<bool?> read, Action<bool> change, Button? revert = null)
    {
        var button = new ToggleButton
        {
            Name = key, IsChecked = read(), Command = new RelayCommand(() => change(read() != true)),
            Content = new WorkbenchIcon { Kind = key, Width = 19, Height = 19 }
        };
        UiLanguage.Bind(button, AutomationProperties.NameProperty, key);
        UiLanguage.Bind(button, ToolTip.TipProperty, () => Tip(button));
        options.Add((button, read));
        if (revert is null)
        {
            Formats.Children.Add(button);
            return button;
        }
        revert.Width = 18;
        revert.Height = 22;
        Grid.SetColumn(revert, 1);
        Formats.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), Children = { button, revert } });
        return button;
    }

    public void Refresh()
    {
        foreach (var (button, read) in options)
        {
            button.IsChecked = read();
            button.SetCurrentValue(ToolTip.TipProperty, Tip(button));
        }
    }

    private static string Tip(ToggleButton button) => button.IsChecked is null
        ? $"{UiLanguage.Get(button.Name!)} · {UiLanguage.Get("VectorMixed")}" : UiLanguage.Get(button.Name!);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Source is ToggleButton button && e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right)
        {
            var next = options.FindIndex(item => item.Button == button) + (e.Key == Key.Left ? -1 : 1);
            options[Math.Clamp(next, 0, options.Count - 1)].Button.Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
