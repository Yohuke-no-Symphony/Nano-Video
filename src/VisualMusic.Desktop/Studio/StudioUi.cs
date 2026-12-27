using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Studio;

internal static class StudioUi
{
    public static Button Button(string label, Action click, bool primary = false)
    {
        var result = new Button
        {
            Content = UiLanguage.Translate(label),
            Command = new RelayCommand(click),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new(10, 5),
            FontSize = 12
        };
        if (primary)
        {
            result.Classes.Add("primary");
        }
        return result;
    }

    public static TextBlock Label(string text, double size = 13) =>
        new() { Text = UiLanguage.Translate(text), TextWrapping = TextWrapping.Wrap, FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    public static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.AddRange(children);
        return row;
    }

    public static StackPanel Column(params Control[] children)
    {
        var column = new StackPanel { Spacing = 9 };
        column.Children.AddRange(children);
        return column;
    }

    public static Window Dialog(string title, Control body, double width = 490) =>
        new()
        {
            Title = UiLanguage.Translate(title), Content = new Border { Padding = new(20), Child = body },
            CanResize = false, SizeToContent = SizeToContent.Height, Width = width,
            Background = Brush.Parse("#1B1D20"), WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

    public static async Task<int> Choose(Window owner, string title, string message, params string[] labels)
    {
        var actions = Row();
        var window = Dialog(title, Column(Label(message), actions));
        for (var i = 0; i < labels.Length; i++)
        {
            var choice = i + 1;
            actions.Children.Add(Button(labels[i], () => window.Close(choice), i == 0));
        }
        return await window.ShowDialog<int>(owner);
    }

    public static async Task<string?> PickFolder(Window owner)
    {
        var result = await owner.StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false });
        return result.FirstOrDefault()?.TryGetLocalPath();
    }

    public static async Task<string[]> Pick(Window owner, string label, bool multiple, params string[] patterns)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = UiLanguage.Translate(label),
            AllowMultiple = multiple,
            FileTypeFilter = [new FilePickerFileType(UiLanguage.Translate(label)) { Patterns = patterns }]
        });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
    }
}
