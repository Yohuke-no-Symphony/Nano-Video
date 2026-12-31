using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal static class StudioUi
{
    public static Button Button(UiLabel label, Action click, bool primary = false)
    {
        var result = new Button
        {
            Command = new RelayCommand(click),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new(10, 5),
            FontSize = 12
        };
        label.Bind(result, ContentControl.ContentProperty);
        if (primary)
        {
            result.Classes.Add("primary");
        }
        return result;
    }

    public static TextBlock Label(UiLabel text, double size = 13)
    {
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        text.Bind(label, TextBlock.TextProperty);
        return label;
    }

    public static ComboBoxItem Choice(string labelId) => new() { Content = UiLanguage.Resource(labelId) };

    public static StackPanel Row(params Control[] children)
    {
        var row = WorkbenchTemplates.FormRow();
        row.Children.AddRange(children);
        return row;
    }

    public static StackPanel Column(params Control[] children)
    {
        var column = WorkbenchTemplates.FormColumn();
        column.Children.AddRange(children);
        return column;
    }

    public static Window Dialog(string title, Control body, double width = 490) =>
        new FormDialog(title, body, width);

    public static async Task<int> Choose(Window owner, string title, string message, params string[] labels)
    {
        var body = new ReviewView(message);
        var window = Dialog(title, body);
        for (var i = 0; i < labels.Length; i++)
        {
            var choice = i + 1;
            body.Actions.Children.Add(Button(labels[i], () => window.Close(choice), i == 0));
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
            Title = label,
            AllowMultiple = multiple,
            FileTypeFilter = [new FilePickerFileType(label) { Patterns = patterns }]
        });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
    }
}
