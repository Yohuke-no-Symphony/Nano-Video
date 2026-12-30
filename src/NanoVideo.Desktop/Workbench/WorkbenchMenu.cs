using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal static class WorkbenchMenu
{
    public static WorkbenchIcon Icon(string kind, bool asset = false)
    {
        var icon = new WorkbenchIcon { Kind = kind, Width = 16, Height = 16, IsHitTestVisible = false };
        icon.Classes.Set("asset", asset);
        return icon;
    }

    public static MenuItem Item(string icon, string title, Action? action = null, bool enabled = true, bool asset = false) =>
        new()
        {
            Icon = Icon(icon, asset),
            Header = title,
            Command = action is null ? null : new RelayCommand(action),
            IsEnabled = enabled
        };
}
