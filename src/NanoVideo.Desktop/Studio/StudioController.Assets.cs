using Avalonia.Controls;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly AssetTreeView assets;
    private readonly HashSet<Guid> generatedAssets = [];
    private ProjectAsset? SelectedAsset => assets.Model.Selected?.Asset;

    private Control CreateAssets()
    {
        assets.ImportRequested += () => _ = RunAsync(ImportAsync);
        assets.ExtractAssetRequested += row => _ = RunAsync(() => ExtractDataAssetAsync(row));
        assets.ExportAssetPackageRequested += id => _ = RunAsync(() => ExportAssetPackageAsync(id));
        assets.NewLayerEffectRequested += () => _ = RunAsync(() => ShowLayerEffectAsync());
        assets.Model.TypeIcon = type => InspectorVersion?.AvailableEditors.DataAssets.GetValueOrDefault(type)?.Icon;
        assets.Model.PluginTypeRequested += row => _ = RunAsync(() => OpenPluginTypeAsync(row));
        assets.CanOpen = row => !row.Missing && (!row.IsRigMask || MaskControllers(row).Any()) &&
            (row.PluginType is null || CanOpenPluginType(row)) && (row.Resource is null || !PluginLibraries.IsPlugin(row.Resource) || row.HasOutputs);
        var restoringView = false;
        void RestoreAssetView()
        {
            // Column and size changes arrive together. Never publish the intermediate pair to other windows.
            restoringView = true;
            try
            {
                assets.Model.TwoColumns = host.WindowState.ProjectTwoColumns;
                if (host.WindowState.ProjectThumbnailSize > 0)
                {
                    assets.Model.ThumbnailSize = Math.Clamp(host.WindowState.ProjectThumbnailSize,
                        AssetTreeViewModel.LIST_SIZE, AssetTreeViewModel.MAX_THUMBNAIL_SIZE);
                }
            }
            finally
            {
                restoringView = false;
            }
        }
        RestoreAssetView();
        host.WindowState.AssetViewChanged += RestoreAssetView;
        Window.Closed += (_, _) => host.WindowState.AssetViewChanged -= RestoreAssetView;
        assets.Model.PropertyChanged += (_, e) =>
        {
            if (!restoringView && e.PropertyName is nameof(assets.Model.TwoColumns) or nameof(assets.Model.ThumbnailSize))
            {
                host.WindowState.SetAssetView(assets.Model.TwoColumns, assets.Model.ThumbnailSize);
            }
        };
        assets.ImportFolderRequested += () => _ = RunAsync(async () =>
        {
            if (await PickFolder(Window) is { } folder)
            {
                await ImportProjectFilesAsync([folder], assets.Model.CurrentFolder);
            }
        });
        assets.FilesDropped += (paths, folder) =>
            _ = RunAsync(() => ImportProjectFilesAsync(paths, folder ?? assets.Model.CurrentFolder));
        assets.CopyRequested += (rows, folder) => _ = RunAsync(() => CopyAssetsAsync(rows, folder));
        assets.PlaceRequested += PlaceAsset;
        UiLanguage.Changed += RefreshAssets;
        Window.Closed += (_, _) => UiLanguage.Changed -= RefreshAssets;
        assets.RelinkRequested += () => _ = RunAsync(RelinkAsync);
        assets.Model.EditRequested += EditAssetTree;
        assets.Model.ScriptRequested += id => _ = RunAsync(() => OpenCodeAsync(id));
        assets.CreateScriptRequested += (kind, folder) => _ = RunAsync(() => CreateScriptAsync(kind, folder));
        assets.InsertScriptRequested += InsertScript;
        assets.RemovalRequested += next => _ = RunAsync(() => DeleteAssetsAsync(next));
        Opened += assets.Reset;
        Opened += generatedAssets.Clear;
        Changed += RefreshAssets;
        Persisted += RefreshAssets;
        Window.Opened += (_, _) => RefreshAssets();
        RefreshAssets();
        return assets;
    }

    private void RefreshAssets()
    {
        assets.Model.OpenScriptsExternally = host.Settings.OpenScriptsExternally;
        assets.Model.SetContext(Document, File);
    }

    private async Task CreateScriptAsync(string kind, Guid folder)
    {
        if (kind is "Component" or "EditorTool")
        {
            var name = ScriptLanguage.NextClassName(kind, Document.Scripts);
            var id = Guid.NewGuid();
            var source = ScriptLanguage.CreateClass(kind, name, id, Document.ScriptNamespace);
            await AddScriptAsync(new(id, "Code", name, source, []), folder);
            return;
        }
        if (kind == "Plain")
        {
            var name = "Utility";
            for (var number = 2; Document.Scripts.Any(script => script.Label.Equals(name, StringComparison.OrdinalIgnoreCase)); number++)
            {
                name = $"Utility{number}";
            }
            var source = $"namespace {Document.ScriptNamespace};\n\npublic static class {name}\n{{\n}}\n";
            await AddScriptAsync(new(Guid.NewGuid(), "Code", name, source, []), folder);
            return;
        }
        if (kind.StartsWith("Shader", StringComparison.Ordinal))
        {
            var source = kind switch
            {
                "ShaderTransition" => HlslTemplates.TRANSITION,
                "ShaderVertex" => HlslTemplates.VERTEX_PIXEL,
                "ShaderCompute" => HlslTemplates.COMPUTE,
                _ => HlslTemplates.FILTER
            };
            var template = NodeCatalog.Create("Shader", 0, 0);
            await AddScriptAsync(new(template.Id, "Shader", kind, source, template.Ports), folder);
            return;
        }
        var node = NodeCatalog.Create(kind, 0, 0);
        await AddScriptAsync(NewScript(node, Document.Scripts), folder);
    }

    private ScriptAsset NewScript(VisualNode node, IEnumerable<ScriptAsset> scripts)
    {
        if (node.Kind == "Shader")
        {
            return new(node.Id, node.Kind, node.Label, node.Source, node.Ports);
        }
        var name = ScriptLanguage.NextClassName(node.Kind, scripts);
        var source = ScriptLanguage.CreateClass(node.Kind, name, node.Id, Document.ScriptNamespace);
        return new(node.Id, node.Kind, name, source, node.Ports);
    }

    private async Task AddScriptAsync(ScriptAsset script, Guid folder)
    {
        if (!await CanDiscardCode())
        {
            return;
        }
        var original = Document;
        var names = original.Scripts.Select(item => item.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var label = script.Label;
        for (var suffix = 2; names.Contains(label); suffix++)
        {
            label = $"{script.Label} {suffix}";
        }
        var document = ScriptAssets.Add(original, script with { Label = label }, folder);
        if (code.HasUnappliedChanges)
        {
            code.Clear();
            editing = null;
        }
        Edit(document);
        assets.SelectScript(script.Id);
        await OpenCodeAsync(script.Id);
    }

    private void InsertScript(Guid id) => InsertScript(id, null);

    private void InsertScript(Guid id, Avalonia.Point? drop)
    {
        if (CurrentDefinition is null || IsPreset ||
            Document.Scripts.FirstOrDefault(item => item.Id == id) is not { IsNode: true } script)
        {
            return;
        }
        var scene = editor.Canvas.Scene;
        var node = script.AsNode() with { Id = Guid.NewGuid() };
        var size = new GraphScene(new([node], [])).Bounds.Size;
        var position = drop ?? scene.Cards.Select(card => card.Bounds.BottomLeft + new Avalonia.Vector(0, 36))
            .OrderBy(point => point.Y).ThenBy(point => point.X)
            .FirstOrDefault(point => scene.Cards.All(card => !card.Bounds.Inflate(12).Intersects(new(point, size))),
                scene.Bounds.BottomLeft + new Avalonia.Vector(0, 36));
        node = node with { X = position.X, Y = position.Y };
        ChangeGraph(GraphData with { Nodes = [.. GraphData.Nodes, node] });
        editor.SelectNode(node.Id);
        Window.ShowPanel(WorkbenchPanel.Graph);
        if (!drop.HasValue)
        {
            editor.Canvas.Fit();
        }
    }

    private async Task DeleteAssetsAsync(ProjectDocument next)
    {
        var original = Document;
        var closesEditor = editing is { } id && next.Scripts.All(item => item.Id != id) &&
            next.Resources.All(item => item.Id != id);
        if (closesEditor && !await CanDiscardCode() || Document != original)
        {
            return;
        }
        EditAssetTree(next);
        if (closesEditor)
        {
            code.Clear();
            editing = null;
        }
    }

    private void PlaceAsset(AssetTreeRow[] rows)
    {
        if (rows.All(item => item.Asset is not null))
        {
            SequenceEditor.Drop(null, SequenceEditor.Now, new(rows.Select(item => item.Asset!).ToArray(), null, []));
            return;
        }
        var row = rows.Single();
        var selected = SequenceEditor.Selection;
        var track = Document.Sequence.Tracks.FirstOrDefault(item => item.Id == selected.TrackId);
        if (row.Kind == GraphKind.Transition)
        {
            var clips = track?.Clips ?? [];
            var index = Array.FindIndex(clips, clip => clip.Id == selected.ClipId);
            if (index < 0 || index + 1 >= clips.Length)
            {
                LogTimelineWarning(UiLanguage.Get("ProjectTransitionTarget"));
                return;
            }
            SequenceEditor.Drop(track!.Id, clips[index + 1].Start,
                new(null, row.Id, [], LeftId: clips[index].Id, RightId: clips[index + 1].Id));
            return;
        }
        if (row.Kind == GraphKind.Filter && track?.Kind != TrackKind.Group &&
            track?.Clips.Any(clip => clip.Id == selected.ClipId && clip.HasPicture) != true)
        {
            LogTimelineWarning(UiLanguage.Get("ProjectFilterTarget"));
            return;
        }
        if (row.Kind is GraphKind.Vfx or GraphKind.Property or GraphKind.Shader or GraphKind.Script)
        {
            if (track is not null && track.Clips.Any(clip => clip.Id == selected.ClipId))
            {
                SequenceEditor.Drop(track.Id, SequenceEditor.Now, new(null, row.Id, [], ClipId: selected.ClipId));
            }
            else if (row.Kind == GraphKind.Vfx)
            {
                SequenceEditor.Drop(null, SequenceEditor.Now, new(null, row.Id, []));
            }
            else
            {
                LogTimelineWarning(UiLanguage.Get("ComponentTarget"));
            }
            return;
        }
        SequenceEditor.Drop(row.Kind == GraphKind.Filter ? track?.Id : null, SequenceEditor.Now,
            new(null, row.Graph ? row.Id : null, [], ClipId: selected.ClipId, CompositionId: row.Timeline ? row.Id : null));
    }

    private async Task ImportAsync()
    {
        if (File is null)
        {
            await CreateAsync(true);
        }
        if (File is not { } file)
        {
            return;
        }

        var paths = await Pick(Window, UiLanguage.Get("ProjectImport"), true, "*");
        if (paths.Length == 0)
        {
            return;
        }
        if (file == File)
        {
            await ImportProjectFilesAsync(paths, assets.Model.CurrentFolder);
        }
    }

    internal async Task ImportProjectFilesAsync(string[] paths, Guid folder)
    {
        if (paths.Any(item => item.EndsWith(AssetPackage.EXTENSION, StringComparison.OrdinalIgnoreCase)))
        {
            if (paths is not [var path])
            {
                throw new InvalidOperationException(UiLanguage.Get("AssetPackageMixed"));
            }
            await ImportAssetPackageAsync(path);
            return;
        }
        if (paths.All(AssetTransfer.IsMedia))
        {
            await ImportMediaAsync(paths, true, folder);
            return;
        }
        if (File is null)
        {
            await CreateAsync(true);
        }
        if (File is not { } file || !await CanDiscardCode() || !ReferenceEquals(File, file))
        {
            return;
        }
        await Operations.RunAsync("Tasks.ImportMedia", async context =>
        {
            if (!ReferenceEquals(File, file))
            {
                return;
            }
            using var transfer = new AssetTransfer(file);
            var next = await Task.Run(() => transfer.Import(paths, folder, context.CancellationToken));
            if (ReferenceEquals(file, File))
            {
                context.EnterCommit();
                var owned = new ImportedFiles(file, transfer.CreatedPaths, transfer.CreatedDirectories);
                Edit(next, "Import", owned, record: paths.Any(path => !AssetCatalog.IsProjectPath(file, path)));
                transfer.Accept();
                RememberAssetState();
                if (transfer.FirstId is { } id)
                {
                    assets.SelectResource(id);
                }
            }
        }, canCancel: true);
    }

    private async Task CopyAssetsAsync(AssetTreeRow[] rows, Guid folder)
    {
        if (File is not { } file || !await CanDiscardCode() || !ReferenceEquals(File, file))
        {
            return;
        }
        await Operations.RunAsync("Tasks.ImportMedia", async context =>
        {
            if (!ReferenceEquals(file, File))
            {
                return;
            }
            using var transfer = new AssetTransfer(file);
            var next = await Task.Run(() => transfer.Copy(rows, folder, context.CancellationToken));
            if (ReferenceEquals(file, File))
            {
                context.EnterCommit();
                Edit(next, "HistoryCopy", new(file, transfer.CreatedPaths, transfer.CreatedDirectories));
                transfer.Accept();
                RememberAssetState();
                if (transfer.FirstId is { } id)
                {
                    assets.SelectResource(id);
                }
            }
        }, canCancel: true);
    }

    internal async Task<ProjectAsset[]> ImportMediaAsync(IReadOnlyList<string> paths, bool toLibraryOnly,
        Guid? preferredFolder = null,
        Func<ProjectFile, ProjectAsset[], StudioTaskContext, IReadOnlyDictionary<Guid, string>?, Task<ProjectDocument>>? place = null)
    {
        if (File is null)
        {
            await CreateAsync(true);
        }
        if (File is not { } file || paths.Count == 0)
        {
            return [];
        }
        var sources = paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
        return await Operations.RunAsync("Tasks.ImportMedia", ImportFilesAsync, canCancel: true);

        async Task<ProjectAsset[]> ImportFilesAsync(StudioTaskContext context)
        {
            if (!ReferenceEquals(file, File))
            {
                return [];
            }
            var token = context.CancellationToken;
            var bindings = new MediaBindingPlan(file);
            var folder = toLibraryOnly && preferredFolder is { } id &&
                AssetFolders.RootOf(file.Document, id) == AssetFolders.Root ? id : AssetFolders.Root;
            var media = await Task.Run(() =>
            {
                var imported = new List<ProjectAsset>();
                foreach (var path in sources)
                {
                    context.ReportProgress(new(Completed: imported.Count, Total: sources.Length, Detail: Path.GetFileName(path)));
                    token.ThrowIfCancellationRequested();
                    imported.Add(bindings.Import(path, folder));
                }
                return imported.ToArray();
            }, token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(file, File))
            {
                return [];
            }
            var placement = place is null ? null : await place(bindings.Target, media, context, bindings.Copies);
            if (!ReferenceEquals(file, File))
            {
                return [];
            }
            await PublishMediaAsync(bindings, "Import", context.EnterCommit, token, placement);
            var resolved = Document.Assets.ToDictionary(asset => asset.Id);
            return media.Select(asset => resolved[asset.Id]).ToArray();
        }
    }


    private async Task RelinkAsync()
    {
        if (SelectedAsset is not { } asset || File is not { } file)
        {
            return;
        }
        if ((await Pick(Window, UiLanguage.Get("RelinkAsset"), false, "*")).FirstOrDefault() is { } path)
        {
            await RelinkMediaAsync(file, asset, path);
        }
    }

    internal Task RelinkMediaAsync(ProjectFile file, ProjectAsset asset, string path) =>
        Operations.RunAsync("Tasks.RelinkMedia", async context =>
        {
            if (!ReferenceEquals(file, File) || AssetCatalog.Resolve(file, asset) == Path.GetFullPath(path))
            {
                return;
            }
            var token = context.CancellationToken;
            var bindings = new MediaBindingPlan(file);
            await Task.Run(() => bindings.Relink(asset, path), token);
            await PublishMediaAsync(bindings, "RelinkAsset", context.EnterCommit, token);
        }, canCancel: true);
}
