using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorHeader : UserControl
{
    private readonly InspectorMenu menu = new("InspectorMenu");

    public InspectorHeader(string icon, string title, string source, bool asset = false)
    {
        InitializeComponent();
        Scope.Kind = icon;
        Scope.Classes.Set("asset", asset);
        InspectorTitle.Text = title;
        ToolTip.SetTip(InspectorTitle, title);
        Actions.Children.Add(menu.Trigger);
        if (!string.IsNullOrWhiteSpace(source))
        {
            ToolTip.SetTip(InspectorTitle, source);
            var copy = AddMenu("Copy", "ProjectCopyPath", () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    _ = clipboard.SetTextAsync(source);
                }
            });
            ToolTip.SetTip(copy, source);
        }
    }

    internal void AppendMenu(Control item) => menu.Append(item);

    public void AddAction(string icon, string key, Action execute)
    {
        var button = WorkbenchIcon.Button(icon, key, execute);
        button.Name = key;
        AddAction(button);
    }

    internal void AddAction(Button button) => Actions.Children.Insert(Actions.Children.Count - 1, button);

    public MenuItem AddMenu(string icon, string key, Action? execute, params object[] args) =>
        menu.Add(icon, key, execute, args);
}
