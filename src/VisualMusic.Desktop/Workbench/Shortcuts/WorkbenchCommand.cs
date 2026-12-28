using System.Windows.Input;
using Avalonia.Input;

namespace VisualMusic.Desktop.Workbench;

internal sealed record WorkbenchCommand(string Group, string Id, ICommand Command, KeyGesture? Default)
{
    public string Label => UiLanguage.Get(Id);
    public string? Icon => Id switch
    {
        "Welcome" => "Clock",
        "New" or "Save" or "SaveAs" or "Import" or "Collect" or "Refresh" or "Restore" or "Settings"
            or "Undo" or "Redo" or "Export" or "Play" or "ToStart" or "Scenes" => Id,
        "EditNode" => "Code",
        "Trust" => "Play",
        "Revoke" => "Stop",
        "Open" or "OpenWindow" => "FolderOpen",
        "ProjectSettings" => "Properties",
        _ => null
    };
}
