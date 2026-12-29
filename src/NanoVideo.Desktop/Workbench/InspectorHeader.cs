using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorHeader : UserControl
{
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };
    private readonly Grid sections = new() { ColumnSpacing = 2, IsVisible = false };

    private readonly MenuFlyout menu = new();
    private readonly Button more = new() { Name = "InspectorMenu", Classes = { "tool" }, Content = WorkbenchMenu.Icon("More") };

    public InspectorHeader(string icon, string title, string source)
    {
        var scope = WorkbenchMenu.Icon(icon);
        scope.VerticalAlignment = VerticalAlignment.Center;
        var name = InspectorRow.Description(title);
        name.Name = "InspectorTitle";
        name.FontWeight = FontWeight.SemiBold;
        more.Flyout = menu;
        more.IsVisible = false;
        UiLanguage.Bind(more, ToolTip.TipProperty, "ShortcutAction");
        UiLanguage.Bind(more, Avalonia.Automation.AutomationProperties.NameProperty, "ShortcutAction");
        actions.Children.Add(more);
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
        Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 7, Children = { scope, name, actions } },
                sections
            }
        };
    }

    public void AddAction(string icon, string key, Action execute)
    {
        var button = WorkbenchIcon.Button(icon, key, execute);
        button.Name = key;
        actions.Children.Insert(actions.Children.Count - 1, button);
    }

    public MenuItem AddMenu(string icon, string key, Action? execute, params object[] args)
    {
        var item = WorkbenchMenu.Item(icon, "", execute);
        item.Name = key;
        UiLanguage.Bind(item, MenuItem.HeaderProperty, key, args);
        menu.Items.Add(item);
        more.IsVisible = true;
        return item;
    }

    public void AddSection(WorkbenchPanel panel, string title, bool active, Action show)
    {
        var button = new Button
        {
            Name = "Inspector" + panel, HorizontalAlignment = HorizontalAlignment.Stretch,
            Command = new RelayCommand(show), MinHeight = 25, Padding = new(4, 2), FontSize = 12
        };
        UiLanguage.Bind(button, ContentControl.ContentProperty, title);
        button.Classes.Add(active ? "primary" : "flat");
        Grid.SetColumn(button, sections.ColumnDefinitions.Count);
        sections.ColumnDefinitions.Add(new(GridLength.Star));
        sections.Children.Add(button);
        sections.IsVisible = true;
    }
}
