using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal static class WorkbenchMenu
{
    public static WorkbenchIcon Icon(string kind) =>
        new() { Kind = kind, Width = 16, Height = 16, IsHitTestVisible = false };

    public static MenuItem Item(string icon, string title, Action? action = null, bool enabled = true) =>
        new()
        {
            Icon = Icon(icon),
            Header = title,
            Command = action is null ? null : new RelayCommand(action),
            IsEnabled = enabled
        };
}
