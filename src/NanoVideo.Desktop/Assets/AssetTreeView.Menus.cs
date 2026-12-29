using Avalonia.Controls;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

public sealed partial class AssetTreeView
{
    private static MenuItem Submenu(string icon, string text, IEnumerable<MenuItem> children)
    {
        var parent = WorkbenchMenu.Item(icon, UiLanguage.Get(text));
        foreach (var item in children)
        {
            parent.Items.Add(item);
        }
        return parent;
    }

    private void RefreshMenus()
    {
        var create = new MenuFlyout();
        foreach (var item in CreationItems())
        {
            create.Items.Add(item);
        }
        CreateButton.Flyout = create;
        var filters = new MenuFlyout();
        foreach (var (icon, type, key) in new[]
        {
            ("Timeline", "Timeline", "Timeline"), ("Graph", "Graph", "ProjectGraph"),
            ("Code", "Script", "ProjectScript"), ("Shader", "Shader", "ProjectShader"),
            ("Shader", "Include", "ProjectInclude"), ("Effect", "Material", "ProjectMaterial"),
            ("TextLayer", "TextStyle", "ProjectTextStyle"), ("TextLayer", "Font", "ProjectFont"),
            ("Library", "Media", "ProjectMedia"), ("Link", "Linked", "AssetLinked"),
            ("Warning", "Missing", "Missing")
        })
        {
            filters.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(key), () =>
            {
                var words = (Model.Search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(word => !word.StartsWith("t:", StringComparison.OrdinalIgnoreCase));
                Model.Search = string.Join(' ', words.Prepend("t:" + type));
            }));
        }
        FilterButton.Flyout = filters;
    }

    private IEnumerable<MenuItem> CreationItems()
    {
        MenuItem Script(string kind, string key, string icon) => WorkbenchMenu.Item(icon, UiLanguage.Get(key),
            () => CreateScriptRequested?.Invoke(kind, Model.CurrentFolder));
        MenuItem Graph(GraphKind kind, string key, string icon) =>
            WorkbenchMenu.Item(icon, UiLanguage.Get(key), () => NewEffectRequested?.Invoke(kind));
        MenuItem Resource(string action, string key, string icon) =>
            WorkbenchMenu.Item(icon, UiLanguage.Get(key), () => ResourceCommandRequested?.Invoke(action, null));

        yield return WorkbenchMenu.Item("FolderAdd", UiLanguage.Get("ProjectFolder"), () => _ = NameAsync(null));
        yield return WorkbenchMenu.Item("NewTimeline", UiLanguage.Get("Timeline"), () => NewTimelineRequested?.Invoke(null));
        yield return Submenu("Graph", "ProjectGraph",
        [
            Graph(GraphKind.Generator, "NewGenerator", "Effect"), Graph(GraphKind.Filter, "NewFilter", "Filter"),
            Graph(GraphKind.Transition, "NewTransition", "Transition"), Graph(GraphKind.Subgraph, "CreateGraph", "Graph")
        ]);
        yield return Resource("NewMaterial", "ProjectMaterial", "Effect");
        yield return Resource("NewStyle", "ProjectTextStyle", "TextLayer");
        yield return Submenu("Shader", "ProjectShader",
        [
            Script("Shader", "ProjectShaderFilter", "Shader"),
            Script("ShaderTransition", "ProjectShaderTransition", "Transition"),
            Script("ShaderVertex", "ProjectShaderVertex", "Shader"),
            Script("ShaderCompute", "ProjectShaderCompute", "Code"),
            Resource("NewInclude", "ProjectInclude", "File")
        ]);
        yield return Submenu("Code", "ProjectScript",
        [
            Script("Code", "CodeItem", "Code"), Script("Draw", "DrawItem", "Draw"), Script("Plain", "ProjectPlain", "File")
        ]);
    }

    internal ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        var rows = Rows();
        var row = rows.Length == 1 ? rows[0] : null;
        var destination = Model.CurrentFolder;
        var isFolder = row is { IsFolder: true } || rows.Length == 0;
        var selectedDirectory = row ?? Model.CurrentDirectory;

        void ActionItem(string icon, string key, Action action, bool enabled = true) =>
            menu.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(key), action, enabled));

        void Resource(string icon, string key, string action, bool enabled = true) =>
            ActionItem(icon, key, () => ResourceCommandRequested?.Invoke(action, row!.Id), enabled);

        void Break()
        {
            if (menu.Items.Count != 0 && menu.Items[^1] is not Separator)
            {
                menu.Items.Add(new Separator());
            }
        }

        void PasteItem()
        {
            var enabled = clipboard.Length > 0 && clipboard.All(id => Model.Find(id) is { } source &&
                (!cut || Model.CanMove(source, destination)));
            ActionItem("Paste", "StringTextFlyoutPasteText", () => Paste(destination), enabled);
        }

        if (isFolder && selectedDirectory?.ReadOnly != true)
        {
            menu.Items.Add(Submenu("Plus", "ProjectCreate", CreationItems()));
            ActionItem("Import", "ProjectImport", () => ImportRequested?.Invoke());
            ActionItem("Code", "ImportScript", () => ImportScriptRequested?.Invoke());
            ActionItem("Folder", "ProjectImportFolder", () => ImportFolderRequested?.Invoke());
            PasteItem();
            Break();
            ActionItem("Refresh", "Refresh", () => RefreshRequested?.Invoke());
            ActionItem("OpenIde", "OpenIde", () => OpenProjectRequested?.Invoke());
            if (Model.CanCollect)
            {
                ActionItem("Collect", "CollectLink", () => CollectRequested?.Invoke());
            }
        }
        else if (row is { IsFolder: false })
        {
            var openKey = row.Timeline ? "OpenTimeline" : row.IsEffectGraph ? "OpenEffect" : row.Graph ? "OpenGraph"
                : row.Asset is not null ? "ProjectPreview" : row.Type == "File" ? "RevealProject" : "ProjectOpen";
            ActionItem("Open", openKey, () => Model.Activate(row), !row.Missing);
            if (row.Script || row.Type == "Include")
            {
                menu.Items.Add(Submenu("OpenWindow", "ProjectOpenWith",
                [
                    WorkbenchMenu.Item("OpenIde", UiLanguage.Get("ProjectExternal"),
                        () => ResourceCommandRequested?.Invoke("External", row.Id), !row.Missing),
                    WorkbenchMenu.Item("Code", UiLanguage.Get("ProjectInternal"),
                        () => ResourceCommandRequested?.Invoke("Internal", row.Id), !row.Missing)
                ]));
                if (row.CanInsert)
                {
                    ActionItem("Graph", "AddToGraph", () => InsertScriptRequested?.Invoke(row.Id), Model.HasEditableGraph);
                }
                if (row.Extension == ".hlsl")
                {
                    Resource("Effect", "ProjectCreateMaterial", "NewMaterial", !row.Missing);
                }
                ActionItem("Refresh", "ProjectReload", () => RefreshRequested?.Invoke());
                if (row.Script)
                {
                    ActionItem("Export", "ExportScriptItem", () => ExportScriptRequested?.Invoke(row.Id), !row.Missing);
                }
            }
            if (row.Type is "Material" or "TextStyle" or "Font")
            {
                Resource("Check", "ProjectApply", "Apply", !row.Missing);
                if (row.Type == "Material")
                {
                    Resource("Graph", "AddToGraph", "Insert", Model.HasEditableGraph && !row.Missing);
                }
                else if (row.Type == "TextStyle")
                {
                    Resource("Link", "ProjectLinkStyle", "Link", !row.Missing);
                    Resource("Edit", "ProjectCapture", "Capture", !row.Missing);
                }
            }
            if (row.Kind == GraphKind.Subgraph)
            {
                ActionItem("Add", "AddToGraph", () => InsertGraphRequested?.Invoke(row.Id), Model.HasEditableGraph);
            }
            if (row.Asset is not null || row.Timeline || row.IsEffectGraph)
            {
                ActionItem("Timeline", "ProjectPlace", () => PlaceRequested?.Invoke([row]), !row.Missing && !row.ActiveTimeline);
            }
            if (row.Asset?.Kind == AssetKind.Audio)
            {
                ActionItem("Star", "SetMaster", Model.SetMaster, Model.CanSetMaster);
            }
            if (row.Asset is not null)
            {
                ActionItem("Relink", "Relink", () => RelinkRequested?.Invoke());
                if (row.Linked)
                {
                    ActionItem("Collect", "CollectLink", () => CollectRequested?.Invoke());
                }
            }
            if (row.PresetId is not null)
            {
                ActionItem("Copy", "CopyPreset", () => CopyGraphRequested?.Invoke(row.Id));
            }
            if (!row.ReadOnly)
            {
                Break();
                References("ProjectReferences", row.ReferencedBy);
                References("ProjectDependencies", row.Dependencies);
            }
        }

        if (rows.Length > 1 && rows.All(item => item.Asset is not null && !item.Missing))
        {
            ActionItem("Timeline", "ProjectPlace", () => PlaceRequested?.Invoke(rows));
        }
        if (!rows.Any(item => item.ReadOnly) && (!isFolder || selectedDirectory?.ReadOnly != true))
        {
            var referenced = rows.Length == 0 && selectedDirectory is not null ? [selectedDirectory] : rows;
            if (referenced.Length > 0)
            {
                if (referenced.Length == 1 && row?.Type != "File")
                {
                    ActionItem("Reveal", "RevealProject", () => _ = ApplyAsync(() => ShowFile(referenced[0].FilePath, true)),
                        referenced[0].FilePath is not null);
                }
                ActionItem("Copy", "ProjectCopyPath", () => _ = CopyPathAsync(referenced),
                    referenced.All(item => item.FilePath is not null));
            }
        }

        if (Editable(rows))
        {
            Break();
            ActionItem("Cut", "StringTextFlyoutCutText", () => Copy(rows, true));
            ActionItem("Copy", "StringTextFlyoutCopyText", () => Copy(rows, false));
            if (!isFolder)
            {
                PasteItem();
            }
            ActionItem("Copy", row is { Timeline: true } ? "DuplicateTimelineLabel" : row is { Graph: true }
                ? "DuplicateEffect" : "ProjectDuplicate", () => Duplicate(rows), rows.All(item => !item.Missing));
            if (row is not null)
            {
                ActionItem("Edit", "Rename", () => _ = NameAsync(row));
            }
            ActionItem("Move", "Move", () => _ = MoveAsync(rows), Model.Destinations(rows).Any());
            Break();
            if (row is { IsFolder: true, Count: > 0 })
            {
                ActionItem("Remove", "ProjectPromote", () => _ = RemoveAsync(rows, promote: true));
            }
            ActionItem("Trash", rows.All(item => item.Linked) ? "ProjectUnlink" : "ProjectDelete", () => _ = RemoveAsync(rows),
                rows.All(item => !item.ActiveTimeline) && row is not { References: > 0 });
        }
        return menu;

        void References(string key, List<AssetTreeRow> items)
        {
            var group = WorkbenchMenu.Item("Link", UiLanguage.Format(key, items.Count), enabled: items.Count != 0);
            foreach (var item in items)
            {
                group.Items.Add(WorkbenchMenu.Item(item.Icon, item.Name, () => SelectResource(item.Id)));
            }
            menu.Items.Add(group);
        }
    }
}
