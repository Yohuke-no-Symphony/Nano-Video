using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

public sealed partial class AssetTreeView
{
    internal Action<ItemsControl, AssetTreeRow?>? AppendScriptMenus { get; set; }
    internal Func<IEnumerable<MenuItem>>? ScriptCreationItems { get; set; }
    internal Func<IEnumerable<MenuItem>>? DataCreationItems { get; set; }

    internal event Action<Guid[]>? ExportAssetPackageRequested;
    internal event Action<Guid[]>? ReimportRequested;
    internal event Action<AssetTreeRow>? ExtractAssetRequested;

    internal Guid[] PackageSelection() => Rows().Where(row => !row.ReadOnly).Select(row => row.Id).ToArray();

    private static MenuItem Submenu(string icon, string text, IEnumerable<MenuItem> children, bool asset = false)
    {
        var parent = WorkbenchMenu.Item(icon, UiLanguage.Get(text), asset: asset);
        foreach (var item in children)
        {
            parent.Items.Add(item);
        }
        return parent;
    }

    internal void RefreshMenus()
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
            ("Include", "Include", "ProjectInclude"), ("Material", "Material", "ProjectMaterial"),
            ("TextStyle", "TextStyle", "ProjectTextStyle"), ("Font", "Font", "ProjectFont"),
            ("Library", "Media", "ProjectMedia"), ("Audio", "Audio", "AssetAudio"),
            ("Midi", "Midi", "AssetMidi"), ("Image", "Image", "AssetImages"), ("Video", "Video", "AssetVideos"),
            ("Warning", "Missing", "Missing")
        })
        {
            filters.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(key), () =>
            {
                var words = (Model.Search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(word => !word.StartsWith("t:", StringComparison.OrdinalIgnoreCase));
                Model.Search = string.Join(' ', words.Prepend("t:" + type));
            }, asset: true));
        }
        FilterButton.Flyout = filters;
    }

    private IEnumerable<MenuItem> CreationItems()
    {
        MenuItem Create(string icon, string key, Action action) => WorkbenchMenu.Item(icon, UiLanguage.Get(key), action, asset: true);
        MenuItem Script(string kind, string key, string icon) =>
            Create(icon, key, () => CreateScriptRequested?.Invoke(kind, Model.CurrentFolder));
        MenuItem Graph(GraphKind kind, string key) =>
            Create(AssetIcons.Graph(kind), key, () => NewEffectRequested?.Invoke(kind));
        MenuItem Resource(string action, string key, string icon) =>
            Create(icon, key, () => ResourceCommandRequested?.Invoke(action, null));

        yield return Create("FolderAdd", "ProjectFolder", () => _ = NameAsync(null));
        yield return Create("NewTimeline", "Timeline", () => NewTimelineRequested?.Invoke(null));
        yield return Submenu("Graph", "ProjectGraph",
        [
            Graph(GraphKind.Generator, "NewGenerator"), Graph(GraphKind.Filter, "NewFilter"),
            Graph(GraphKind.Transition, "NewTransition"),
            Graph(GraphKind.Property, "ComponentPropertyGraph"),
            Graph(GraphKind.Shader, "ComponentShaderGraph"),
            Graph(GraphKind.Vfx, "ComponentVisualEffect"),
            Graph(GraphKind.Script, "ComponentScriptMachine"),
            Create("Layers", "LayerEffectCreate", () => NewLayerEffectRequested?.Invoke())
        ], asset: true);
        yield return Resource("NewMaterial", "ProjectMaterial", "Material");
        yield return Resource("NewRig", "Rig.New", "Rig");
        yield return Resource("NewRigAnimation", "RigAnimator.NewAction", "RigAnimation");
        yield return Resource("NewRigAnimator", "RigAnimator.New", "RigAnimator");
        yield return Resource("NewStyle", "ProjectTextStyle", "TextStyle");
        yield return Submenu("Shader", "ProjectShader",
        [
            Script("Shader", "ProjectShaderFilter", "ShaderFilter"),
            Script("ShaderTransition", "ProjectShaderTransition", "ShaderTransition"),
            Script("ShaderVertex", "ProjectShaderVertex", "ShaderVertex"),
            Script("ShaderCompute", "ProjectShaderCompute", "ShaderCompute"),
            Resource("NewInclude", "ProjectInclude", "Include")
        ], asset: true);
        yield return Submenu("Code", "ProjectScript",
        [
            Script("Code", "CodeItem", "ScriptNode"), Script("Draw", "DrawItem", "Draw"),
            Script("Component", "ComponentNew", "Component"), Script("EditorTool", "EditorToolNew", "EditorTool"),
            Script("Plain", "ProjectPlain", "PlainClass"),
            Resource("NewAssembly", "AssemblyDefinition", "PackageVariantClosed"),
            Resource("NewAssemblyRef", "AssemblyReference", "Link")
        ], asset: true);
        foreach (var item in (ScriptCreationItems?.Invoke() ?? []).Concat(DataCreationItems?.Invoke() ?? []))
        {
            yield return item;
        }
    }

    private void OnReferences(object? sender, RoutedEventArgs e)
    {
        if (Model.DetailRow is { ReferencedBy.Count: > 0 } row)
        {
            var menu = new MenuFlyout();
            foreach (var item in RelatedItems(row.ReferencedBy))
            {
                menu.Items.Add(item);
            }
            menu.ShowAt(ReferencesButton);
        }
    }

    private IEnumerable<MenuItem> RelatedItems(List<AssetTreeRow> rows)
    {
        var names = rows.ToLookup(row => row.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var row in rows)
        {
            var label = names[row.Name].Count() > 1 ? Model.PathOf(row) : row.Name;
            var item = WorkbenchMenu.Item(row.Icon, label, () => FollowReference(row.Id), asset: true);
            ToolTip.SetTip(item, row.Tooltip);
            yield return item;
        }
    }

    private string OpenLabel(AssetTreeRow row)
    {
        if (row.Script || row.Type == "Include")
        {
            return Model.OpenScriptsExternally ? "ProjectOpenExternal" : "ProjectOpenInternal";
        }
        return row.Timeline ? "OpenTimeline" : row.IsEffectGraph ? "OpenEffect" : row.Graph ? "OpenGraph"
            : row.Asset is not null ? "ProjectPreview" : row.Type == "File" ? "RevealProject" : "ProjectOpen";
    }

    internal ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        var rows = Rows();
        var row = rows.Length == 1 ? rows[0] : null;
        var destination = Model.CurrentFolder;
        var isFolder = row is { IsFolder: true } || rows.Length == 0;
        var selectedDirectory = row ?? Model.CurrentDirectory;

        void ActionItem(string icon, string key, Action action, bool enabled = true, string? reason = null)
        {
            var item = WorkbenchMenu.Item(icon, UiLanguage.Get(key), action, enabled);
            if (!enabled && reason is not null)
            {
                ToolTip.SetShowOnDisabled(item, true);
                ToolTip.SetTip(item, reason);
                AutomationProperties.SetHelpText(item, reason);
            }
            menu.Items.Add(item);
        }

        void Resource(string icon, string key, string action, bool enabled = true) =>
            ActionItem(icon, key, () => ResourceCommandRequested?.Invoke(action, row!.Id), enabled);

        void Break()
        {
            if (menu.Items.Count != 0 && menu.Items[^1] is not Separator)
            {
                menu.Items.Add(new Separator());
            }
        }

        void PasteItem() => ActionItem("Paste", "StringTextFlyoutPasteText",
            () => Paste(destination), CanPaste(destination));

        if (isFolder && selectedDirectory?.ReadOnly != true)
        {
            menu.Items.Add(Submenu("Plus", "ProjectCreate", CreationItems()));
            ActionItem("Import", "ProjectImport", () => ImportRequested?.Invoke());
            ActionItem("Folder", "ProjectImportFolder", () => ImportFolderRequested?.Invoke());
            ActionItem("Code", "ImportScript", () => ImportScriptRequested?.Invoke());
            PasteItem();
            Break();
            ActionItem("Refresh", "Refresh", () => RefreshRequested?.Invoke());
            ActionItem("OpenIde", "OpenIde", () => OpenProjectRequested?.Invoke());
        }
        else if (row is { IsFolder: false })
        {
            if (row.Missing)
            {
                if (row.Asset is not null)
                {
                    ActionItem("Relink", "Relink", () => RelinkRequested?.Invoke());
                }
                else
                {
                    ActionItem("Refresh", "ProjectReload", () => RefreshRequested?.Invoke());
                }
            }
            ActionItem("Open", OpenLabel(row), () => Model.Activate(row), !row.Missing, UiLanguage.Get("Missing"));
            if (!row.Missing && row.Origin is not null && (row.Asset is not null || row.Extension == ".nvasset"))
            {
                ActionItem("Copy", "DataAsset.Extract", () => ExtractAssetRequested?.Invoke(row));
            }
            if (!row.Missing && row.Type == "Rig")
            {
                ActionItem("Plus", "Rig.Insert", () => ResourceCommandRequested?.Invoke("InsertRig", row.Id));
                Resource("RigAnimation", "RigAnimator.NewAction", "NewRigAnimation", true);
                Resource("RigAnimator", "RigAnimator.New", "NewRigAnimator", true);
            }
            if (!row.Missing && row.Resource is { } motion && (RigResources.IsMotion(motion) || motion.Extension == ".nvpose"))
            {
                if (RigResources.IsAnimation(motion))
                {
                    Resource("Edit", "RigAnimator.EditAction", "EditMotion", true);
                    Resource("RigAnimator", "RigAnimator.New", "NewRigAnimator", true);
                }
                Resource("Check", "ProjectApply", "Apply", true);
            }
            if (row.Script || row.Type == "Include")
            {
                menu.Items.Add(Submenu("OpenWindow", "ProjectOpenWith",
                [
                    WorkbenchMenu.Item("OpenIde", UiLanguage.Get("ProjectExternal"),
                        () => ResourceCommandRequested?.Invoke("External", row.Id), !row.Missing),
                    WorkbenchMenu.Item("Code", UiLanguage.Get("ProjectInternal"),
                        () => ResourceCommandRequested?.Invoke("Internal", row.Id), !row.Missing)
                ]));
                if (row.Extension == ".hlsl")
                {
                    Resource("Material", "ProjectCreateMaterial", "NewMaterial", !row.Missing);
                }
                if (IsComponent(row.Id))
                {
                    Resource("Plus", "ComponentAttach", "AttachComponent", !row.Missing && CanAttachComponent());
                }
                if (IsEditorTool(row.Id))
                {
                    ActionItem("Play", "EditorToolRun", () => ResourceCommandRequested?.Invoke("RunTool", row.Id),
                        !row.Missing && CanRunTool(), UiLanguage.Get("EditorToolBusy"));
                }
                if (row.CanInsert)
                {
                    ActionItem("Graph", "AddToGraph", () => InsertScriptRequested?.Invoke(row.Id),
                        Model.HasEditableGraph, UiLanguage.Get("GraphOpenFromAssets"));
                }
            }
            if (row.Type is "Material" or "TextStyle" or "Font")
            {
                Resource(row.Type == "TextStyle" ? "Link" : "Check",
                    row.Type == "TextStyle" ? "ProjectLinkStyle" : "ProjectApply", "Apply", !row.Missing);
                if (row.Type == "Material")
                {
                    Resource("Graph", "AddToGraph", "Insert", Model.HasEditableGraph && !row.Missing);
                }
                else if (row.Type == "TextStyle")
                {
                    Resource("Edit", "ProjectCapture", "Capture", !row.Missing);
                }
            }
            if (row.Graph && !row.ReadOnly)
            {
                var reason = GraphInsertionError(row.Id);
                ActionItem("Add", "AddToGraph", () => InsertGraphRequested?.Invoke(row.Id), reason is null, reason);
            }
            if (row.Kind == GraphKind.Shader && row.IsEffectGraph && !row.ReadOnly)
            {
                Resource("Effect", "ProjectCreateMaterial", "NewMaterial", !row.Missing);
            }
            if (row.Asset is not null || row.Timeline || row.IsEffectGraph)
            {
                ActionItem("Timeline", "ProjectPlace", () => PlaceRequested?.Invoke([row]), !row.Missing && !row.ActiveTimeline);
            }
            if (row.Timeline)
            {
                Resource("NewTimeline", "VariantCreate", "NewVariant");
                Resource("Export", "VersionManage", "OutputVersions");
                if (row.Variant is { } variant)
                {
                    Resource("Link", "VariantOpenSource", "OpenVariantSource", Model.Find(variant.SourceId) is not null);
                    Resource("Refresh", "VariantReview", "ReviewVariant");
                    if (variant.Unmatched.Length > 0)
                    {
                        Resource("Restore", "VariantRecover", "RecoverVariant");
                    }
                }
            }
            if (row.Asset is not null && Model.Subclips(row.Id).Any())
            {
                ActionItem("Cut", "SourceSubclips", () => SubclipsRequested?.Invoke(row.Asset));
            }
            if (row.Asset is not null && !row.Missing)
            {
                ActionItem("OpenWindow", "ProjectOpenSystem", () => _ = ApplyAsync(() => ShowFile(row.FilePath, false)));
                ActionItem("Relink", "Relink", () => RelinkRequested?.Invoke());
            }
            if (row.PresetId is not null)
            {
                ActionItem("Copy", "CopyPreset", () => CopyGraphRequested?.Invoke(row.Id));
            }
            if (!row.ReadOnly)
            {
                Break();
                menu.Items.Add(Submenu("Plus", "ProjectCreate", CreationItems()));
            }
        }

        if (rows.Length > 0 && rows.All(item => item.Origin is not null || !item.ReadOnly && !item.Missing))
        {
            ActionItem("Refresh", "Asset.Reimport", () => ReimportRequested?.Invoke(rows.Select(item => item.Id).ToArray()));
        }
        if (rows.Length > 1 && rows.All(item => item.Asset is not null && !item.Missing))
        {
            ActionItem("Timeline", "ProjectPlace", () => PlaceRequested?.Invoke(rows));
        }
        if (rows.Any(item => item.ReadOnly) && CanCopy(rows))
        {
            ActionItem("Copy", "StringTextFlyoutCopyText", () => Copy(rows, false));
        }
        if (Editable(rows))
        {
            if (isFolder || rows.Length > 1)
            {
                Break();
            }
            var canCopy = CanCopy(rows);
            ActionItem("Cut", "StringTextFlyoutCutText", () => Copy(rows, true));
            ActionItem("Copy", "StringTextFlyoutCopyText", () => Copy(rows, false), canCopy, UiLanguage.Get("Missing"));
            if (!isFolder && row is not null && clipboard.Length > 0)
            {
                PasteItem();
            }
            ActionItem("Copy", row is { Timeline: true } ? "DuplicateTimelineLabel" : row is { Graph: true }
                ? "DuplicateEffect" : "ProjectDuplicate", () => Duplicate(rows), canCopy, UiLanguage.Get("Missing"));
            if (row is not null)
            {
                ActionItem("Edit", "Rename", () => _ = NameAsync(row));
            }
            ActionItem("Move", "Move", () => _ = MoveAsync(rows), Model.Destinations(rows).Any());
        }
        if (!rows.Any(item => item.ReadOnly) && (!isFolder || selectedDirectory?.ReadOnly != true))
        {
            var referenced = rows.Length == 0 && selectedDirectory is not null ? [selectedDirectory] : rows;
            if (referenced.Length > 0)
            {
                Break();
                ActionItem("Export", "AssetPackageExport", () =>
                    ExportAssetPackageRequested?.Invoke(referenced.Select(item => item.Id).ToArray()));
                Break();
                if (row is { IsFolder: false })
                {
                    References("ProjectReferences", row.ReferencedBy);
                    if (row.Dependencies.Count > 0)
                    {
                        References("ProjectDependencies", row.Dependencies);
                    }
                }
                if (referenced.Length == 1 && row?.Type != "File")
                {
                    ActionItem("Reveal", "RevealProject", () => _ = ApplyAsync(() => ShowFile(referenced[0].FilePath, true)),
                        referenced[0].FilePath is not null && !referenced[0].Missing);
                }
                ActionItem("Copy", "ProjectCopyPath", () => _ = CopyPathAsync(referenced),
                    referenced.All(item => item.FilePath is not null));
                if (row is { Missing: false, Script: true })
                {
                    ActionItem("Export", "ExportScriptItem", () => ExportScriptRequested?.Invoke(row.Id));
                }
            }
        }

        if (Editable(rows))
        {
            Break();
            if (row is { IsFolder: true, Count: > 0 })
            {
                ActionItem("Remove", "ProjectPromote", () => _ = RemoveAsync(rows, promote: true));
            }
            var block = AssetTreeViewModel.RemovalBlock(rows);
            ActionItem("Trash", "ProjectDelete",
                () => _ = RemoveAsync(rows), block is null, block);
        }
        AppendScriptMenus?.Invoke(menu, row);
        return menu;

        void References(string key, List<AssetTreeRow> items)
        {
            var group = WorkbenchMenu.Item("Link", UiLanguage.Format(key, items.Count), enabled: items.Count != 0);
            foreach (var item in RelatedItems(items))
            {
                group.Items.Add(item);
            }
            menu.Items.Add(group);
        }
    }
}
