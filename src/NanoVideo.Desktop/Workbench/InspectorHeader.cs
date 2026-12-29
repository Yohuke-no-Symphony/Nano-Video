using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorHeader : UserControl
{
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };
    private readonly Grid sections = new() { ColumnSpacing = 2, IsVisible = false };

    public InspectorHeader(string scopeKey, string title, string source)
    {
        var scope = InspectorRow.Description(UiLanguage.Resource(scopeKey));
        scope.Foreground = Brush.Parse("#73D8C1");
        scope.FontSize = 11;
        var name = InspectorRow.Description(title);
        name.FontWeight = FontWeight.SemiBold;
        var path = InspectorRow.Description(source);
        path.FontSize = 11;
        path.Foreground = Brush.Parse("#ABB4B9");
        path.IsVisible = source.Length > 0 && source != title;
        Grid.SetColumn(name, 1);
        Grid.SetColumn(actions, 2);
        Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 7, Children = { scope, name, actions } },
                path,
                sections
            }
        };
    }

    public void AddAction(string icon, string key, Action execute)
    {
        var button = WorkbenchIcon.Button(icon, key, execute);
        button.Name = key;
        actions.Children.Add(button);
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
