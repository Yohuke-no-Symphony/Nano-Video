using System.Windows.Input;
using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed record WorkbenchCommand(string Group, string Id, ICommand Command, KeyGesture? Default)
{
    public string Label => UiLanguage.Get(Id);
    public bool StartsSection => Id is "Save" or "Export" or "ProjectSettings" or "Collect" or "ImportScript"
        or "Trust" or "NewTimeline";

    public string? Icon => Id switch
    {
        "Welcome" => "Clock",
        "UndoProject" => "Undo",
        "RedoProject" => "Redo",
        "New" or "Save" or "SaveAs" or "Import" or "Collect" or "Refresh" or "Restore" or "Settings"
            or "Undo" or "Redo" or "Export" or "Play" or "ToStart" or "Scenes" or "NewTimeline"
            or "OpenWindow" or "OpenIde" or "Trust" or "Revoke" or "About" => Id,
        "EditNode" => "Code",
        "Open" => "FolderOpen",
        "RegenerateIde" => "Refresh",
        "ImportScript" => "Import",
        "ExportScript" => "Export",
        "DuplicateTimeline" => "Copy",
        "InsertComposition" => "Layers",
        "ParentComposition" => "Timeline",
        "TimelineSettings" => "Timeline",
        "ProjectSettings" => "Properties",
        _ => null
    };
}
