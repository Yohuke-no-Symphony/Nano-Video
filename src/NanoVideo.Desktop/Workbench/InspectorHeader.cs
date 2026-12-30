using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorHeader : UserControl
{
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };

    private readonly InspectorMenu menu = new("InspectorMenu");

    public InspectorHeader(string icon, string title, string source, bool asset = false)
    {
        var scope = WorkbenchMenu.Icon(icon, asset);
        scope.VerticalAlignment = VerticalAlignment.Center;
        var name = InspectorRow.Description(title);
        name.Name = "InspectorTitle";
        name.FontWeight = FontWeight.SemiBold;
        actions.Children.Add(menu.Trigger);
        if (!string.IsNullOrWhiteSpace(source))
        {
            ToolTip.SetTip(name, source);
            var copy = AddMenu("Copy", "ProjectCopyPath", () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    _ = clipboard.SetTextAsync(source);
                }
            });
            ToolTip.SetTip(copy, source);
        }
        Grid.SetColumn(name, 1);
        Grid.SetColumn(actions, 2);
        Content = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 7, Children = { scope, name, actions }
        };
    }

    public void AddAction(string icon, string key, Action execute)
    {
        var button = WorkbenchIcon.Button(icon, key, execute);
        button.Name = key;
        actions.Children.Insert(actions.Children.Count - 1, button);
    }

    public MenuItem AddMenu(string icon, string key, Action? execute, params object[] args) =>
        menu.Add(icon, key, execute, args);
}
