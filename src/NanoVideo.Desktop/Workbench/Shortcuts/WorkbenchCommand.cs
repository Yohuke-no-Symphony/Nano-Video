using System.Windows.Input;
using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed record WorkbenchCommand(string Group, string Id, ICommand Command, KeyGesture? Default)
    : WorkbenchAction(Group, Id, Default)
{
    public bool StartsSection => Id is "Save" or "Export" or "ProjectSettings" or "ImportScript"
        or "Trust" or "NewTimeline" or "AssetPackageImport";

    public string? Icon => Id switch
    {
        "Welcome" => "Clock",
        "CloseProject" => "Close",
        "UndoProject" => "Undo",
        "RedoProject" => "Redo",
        "New" or "Save" or "SaveAs" or "Import" or "Refresh" or "Restore" or "Settings"
            or "Undo" or "Redo" or "Export" or "Play" or "ToStart" or "Scenes" or "NewTimeline"
            or "OpenWindow" or "OpenIde" or "Trust" or "Revoke" or "About" => Id,
        "EditNode" => "Code",
        "EditorToolChoose" => "EffectStack",
        "MusicSources" => "Note",
        "VersionManage" => "Clock",
        "VariantCreate" => "NewTimeline",
        "VariantReview" => "Refresh",
        "Open" => "FolderOpen",
        "RegenerateIde" or "Asset.ReimportAll" => "Refresh",
        "ImportScript" or "AssetPackageImport" => "Import",
        "ExportScript" or "AssetPackageExport" => "Export",
        "DuplicateTimeline" => "Copy",
        "InsertComposition" => "Layers",
        "ParentComposition" or "TimelineSettings" or "CompositionExtract" => "Timeline",
        "ProjectSettings" => "Properties",
        "DesktopExtensions" => "Code",
        _ => null
    };
}
