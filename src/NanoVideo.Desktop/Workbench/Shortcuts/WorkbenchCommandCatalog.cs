using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal static class WorkbenchCommandCatalog
{
    public static IReadOnlyList<WorkbenchAction> Actions { get; } =
    [
        .. Group("File", "Welcome", "New", "Open", "OpenWindow", "CloseProject", "Save", "SaveAs", "Restore", "VersionManage",
            "AssetPackageImport", "AssetPackageExport"),
        .. Group("Edit", "Undo", "Redo", "UndoProject", "RedoProject", "ProjectSettings", "DesktopExtensions", "Settings"),
        .. Group("Assets", "Import", "Refresh"),
        .. Group("Code", "EditNode", "OpenIde", "EditorToolChoose", "RegenerateIde", "ImportScript", "ExportScript", "Trust", "Revoke"),
        .. Group("File", "Export"),
        .. Group("Playback", "Play", "MusicSources", "ToStart"),
        .. Group("Visual", "NewTimeline", "DuplicateTimeline", "VariantCreate", "VariantReview", "TimelineSettings",
            "InsertComposition", "CompositionExtract", "ParentComposition"),
        .. Group("Assets", "Asset.ReimportAll"),
        .. Group("Help", "About")
    ];

    public static KeyGesture? Default(string id)
    {
        var primary = ShortcutMap.PrimaryModifier;
        return id switch
        {
            "New" => new(Key.N, primary),
            "Open" => new(Key.O, primary),
            "CloseProject" => new(Key.W, primary),
            "Save" => new(Key.S, primary),
            "SaveAs" => new(Key.S, primary | KeyModifiers.Shift),
            "Undo" => new(Key.Z, primary),
            "Redo" => new(Key.Z, primary | KeyModifiers.Shift),
            "Import" => new(Key.I, primary),
            "Refresh" => new(Key.R, primary),
            "Export" => new(Key.E, primary),
            "Play" => new(Key.Space),
            _ => null
        };
    }

    private static IEnumerable<WorkbenchAction> Group(string group, params string[] items) =>
        items.Select(id => new WorkbenchAction(group, id, Default(id)));
}
