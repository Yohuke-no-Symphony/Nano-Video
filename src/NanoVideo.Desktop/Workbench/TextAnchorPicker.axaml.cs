using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class TextAnchorPicker : UserControl
{
    private static readonly string[] labels =
    [
        "AnchorTopLeft", "AnchorTopCenter", "AnchorTopRight",
        "AnchorMiddleLeft", "AnchorMiddleCenter", "AnchorMiddleRight",
        "AnchorBottomLeft", "AnchorBottomCenter", "AnchorBottomRight"
    ];

    public TextAnchorPicker(int? selected, Action<int> change)
    {
        InitializeComponent();
        var current = selected is >= 0 and < 9 ? labels[selected.Value] : "VectorMixed";
        UiLanguage.Bind(Position, TextBlock.TextProperty, current);
        UiLanguage.Bind(Position, ToolTip.TipProperty, current);
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                Name = labels[i], IsChecked = selected == i, IsTabStop = i == (selected ?? 4),
                Command = new RelayCommand(() =>
                {
                    if (index != selected)
                    {
                        change(index);
                    }
                })
            };
            UiLanguage.Bind(button, AutomationProperties.NameProperty, labels[i]);
            UiLanguage.Bind(button, ToolTip.TipProperty, labels[i]);
            Anchors.Children.Add(button);
        }
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if (e.Source is not RadioButton button || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        var index = Anchors.Children.IndexOf(button);
        var next = e.Key switch
        {
            Key.Left => index % 3 == 0 ? index : index - 1,
            Key.Right => index % 3 == 2 ? index : index + 1,
            Key.Up => index < 3 ? index : index - 3,
            Key.Down => index >= 6 ? index : index + 3,
            _ => -1
        };
        if (next >= 0)
        {
            e.Handled = true;
            var target = (RadioButton)Anchors.Children[next];
            target.Focus(NavigationMethod.Directional);
            target.Command!.Execute(null);
        }
    }
}
