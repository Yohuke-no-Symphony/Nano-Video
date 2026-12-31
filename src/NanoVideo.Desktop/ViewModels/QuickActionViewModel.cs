using System.Windows.Input;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ViewModels;

public sealed partial class QuickActionViewModel : ObservableObject
{
    [ObservableProperty]
    private ICommand? command;

    [ObservableProperty]
    private string label = "";

    [ObservableProperty]
    private string tip = "";

    internal void Refresh(ICommand? command, string label, KeyGesture? shortcut)
    {
        Command = command;
        Label = label;
        Tip = $"{label.TrimEnd('…')}  {ShortcutMap.Display(shortcut)}".Trim();
    }
}
