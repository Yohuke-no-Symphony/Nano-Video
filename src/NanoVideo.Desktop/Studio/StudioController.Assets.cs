using Avalonia.Controls;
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
    private readonly AssetTreeView assets = new();
    private readonly HashSet<Guid> generatedAssets = [];
    private ProjectAsset? SelectedAsset => assets.Model.Selected?.Asset;

    // 外部导入、整组复制和系统废纸篓没有可靠的逆操作。不能只恢复索引而遗留或伪造文件。
    private void ResetAssetHistory()
    {
        history = new();
        generatedAssets.Clear();
    }

    private Control CreateAssets()
    {
        assets.ImportRequested += () => _ = RunAsync(ImportAsync);
        assets.Model.TwoColumns = host.Settings.ProjectTwoColumns;
        assets.Model.ThumbnailSize = Math.Clamp(host.Settings.ProjectThumbnailSize, 0, 96);
        assets.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(assets.Model.TwoColumns) or nameof(assets.Model.ThumbnailSize))
            {
                host.Configure(host.Settings with
                {
                    ProjectTwoColumns = assets.Model.TwoColumns,
                    ProjectThumbnailSize = assets.Model.ThumbnailSize
                });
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
        assets.CollectRequested += () => _ = RunAsync(CollectAsync);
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

    private void RefreshAssets() => assets.Model.SetContext(Document, File);

    private async Task CreateScriptAsync(string kind, Guid folder)
    {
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

    private void InsertScript(Guid id)
    {
        if (CurrentDefinition is null || IsPreset ||
            Document.Scripts.FirstOrDefault(item => item.Id == id) is not { IsNode: true } script)
        {
            return;
        }
        var scene = editor.Canvas.Scene;
        var node = script.AsNode() with { Id = Guid.NewGuid() };
        var size = new GraphScene(new([node], [])).Bounds.Size;
        var position = scene.Cards.Select(card => card.Bounds.BottomLeft + new Avalonia.Vector(0, 36))
            .OrderBy(point => point.Y).ThenBy(point => point.X)
            .FirstOrDefault(point => scene.Cards.All(card => !card.Bounds.Inflate(12).Intersects(new(point, size))),
                scene.Bounds.BottomLeft + new Avalonia.Vector(0, 36));
        node = node with { X = position.X, Y = position.Y };
        ChangeGraph(GraphData with { Nodes = [.. GraphData.Nodes, node] });
        editor.SelectNode(node.Id);
        Window.ShowPanel(WorkbenchPanel.Graph);
        editor.Canvas.Fit();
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
                transport.Status = UiLanguage.Get("ProjectTransitionTarget");
                return;
            }
            SequenceEditor.Drop(track!.Id, clips[index + 1].Start,
                new(null, row.Id, [], LeftId: clips[index].Id, RightId: clips[index + 1].Id));
            return;
        }
        if (row.Kind == GraphKind.Filter && track?.Kind != TrackKind.Group &&
            track?.Clips.Any(clip => clip.Id == selected.ClipId && clip.HasPicture) != true)
        {
            transport.Status = UiLanguage.Get("ProjectFilterTarget");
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
        var destination = assets.Model.CurrentFolder;
        if (!paths.All(AssetTransfer.IsMedia))
        {
            await ImportProjectFilesAsync(paths, destination);
            return;
        }
        var decision = await Choose(Window, UiLanguage.Get("AssetMode"),
            UiLanguage.Format("ImportAssetDefaults", paths.Length, Mode(host.Settings.LinkAudio), Mode(host.Settings.LinkOther)),
            UiLanguage.Get("UseDefaults"), UiLanguage.Get("LinkAll"), UiLanguage.Get("CopyAll"), UiLanguage.Get("Cancel"));
        if (decision is < 1 or > 3)
        {
            return;
        }
        if (file == File)
        {
            await ImportMediaAsync(paths, true, destination,
                decision == 1 ? null : decision == 2);
        }
    }

    internal async Task ImportProjectFilesAsync(string[] paths, Guid folder)
    {
        if (paths.All(AssetTransfer.IsMedia))
        {
            await ImportMediaAsync(paths, true, folder);
            return;
        }
        if (File is null)
        {
            await CreateAsync(true);
        }
        if (File is not { } file || !await CanDiscardCode() ||
            paths.Any(path => Directory.Exists(path) || Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".nvgraph")
                && !await ConfirmExternalCodeAsync() || !ReferenceEquals(File, file))
        {
            return;
        }
        await Operations.RunAsync("Tasks.ImportMedia", async context =>
        {
            if (!ReferenceEquals(File, file))
            {
                return;
            }
            var settings = host.Settings;
            using var transfer = new AssetTransfer(file);
            var next = await Task.Run(() => transfer.Import(paths, folder, settings, context.CancellationToken));
            if (ReferenceEquals(file, File))
            {
                context.EnterCommit();
                Edit(next);
                transfer.Accept();
                ResetAssetHistory();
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
                Edit(next);
                transfer.Accept();
                ResetAssetHistory();
                RememberAssetState();
                if (transfer.FirstId is { } id)
                {
                    assets.SelectResource(id);
                }
            }
        }, canCancel: true);
    }

    internal async Task<ProjectAsset[]> ImportMediaAsync(IReadOnlyList<string> paths, bool toLibraryOnly,
        Guid? preferredFolder = null, bool? link = null,
        Func<ProjectFile, ProjectAsset[], StudioTaskContext, Task<ProjectDocument>>? place = null)
    {
        if (File is null)
        {
            await CreateAsync(true);
        }
        if (File is not { } file || paths.Count == 0)
        {
            return [];
        }
        var settings = host.Settings;
        var sources = paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
        return await Operations.RunAsync("Tasks.ImportMedia", ImportFilesAsync, canCancel: true);

        async Task<ProjectAsset[]> ImportFilesAsync(StudioTaskContext context)
        {
            if (!ReferenceEquals(file, File))
            {
                return [];
            }
            var token = context.CancellationToken;
            var copies = new List<ProjectAsset>();
            var imported = new List<ProjectAsset>();
            var accepted = false;
            try
            {
                var updated = await Task.Run(() =>
                {
                    var result = file;
                    foreach (var path in sources)
                    {
                        context.ReportProgress(new(Completed: imported.Count, Total: sources.Length, Detail: Path.GetFileName(path)));
                        token.ThrowIfCancellationRequested();
                        var existing = file.Document.Assets.FirstOrDefault(a => AssetCatalog.Resolve(file, a) == path);
                        if (existing is not null)
                        {
                            imported.Add(existing);
                            continue;
                        }
                        var audio = AssetCatalog.CandidateKind(path) == AssetKind.Audio;
                        result = AssetCatalog.Import(result, path, link ?? (audio ? settings.LinkAudio : settings.LinkOther),
                            toLibraryOnly ? preferredFolder : null);
                        var asset = result.Document.Assets[^1];
                        imported.Add(asset);
                        if (!asset.Linked)
                        {
                            copies.Add(asset);
                        }
                    }
                    return result;
                }, token);
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(file, File))
                {
                    return [];
                }
                var media = imported.ToArray();
                var beforePlacement = updated.Document;
                if (place is not null)
                {
                    updated = updated with { Document = await place(updated, media, context) };
                    if (!ReferenceEquals(file, File))
                    {
                        return [];
                    }
                }
                context.EnterCommit();
                if (file != updated)
                {
                    AssetDatabase.WriteMetadata(updated);
                    Edit(updated.Document);
                    if (copies.Count != 0)
                    {
                        ResetAssetHistory();
                        if (beforePlacement != updated.Document)
                        {
                            history.Record(beforePlacement);
                        }
                    }
                }
                accepted = true;
                if (file != updated)
                {
                    RememberAssetState();
                }
                return media;
            }
            finally
            {
                if (!accepted)
                {
                    foreach (var copy in copies)
                    {
                        System.IO.File.Delete(AssetCatalog.Resolve(file, copy));
                        System.IO.File.Delete(AssetCatalog.Resolve(file, copy) + ".meta");
                    }
                }
            }
        }
    }

    private static string Mode(bool linked) => UiLanguage.Get(linked ? "ImportLink" : "ImportCopy");

    private async Task RelinkAsync()
    {
        if (SelectedAsset is not { } asset || File is not { } file)
        {
            return;
        }
        if ((await Pick(Window, UiLanguage.Get("RelinkAsset"), false, "*")).FirstOrDefault() is { } path)
        {
            await Operations.RunAsync("Tasks.RelinkMedia", async _ =>
            {
                if (!ReferenceEquals(file, File))
                {
                    return;
                }
                var replacement = await Task.Run(() => AssetCatalog.Bind(file.DirectoryPath, asset, path, asset.Linked,
                    AssetFolders.RelativePath(file.Document, AssetFolders.FolderOf(file.Document, asset))));
                if (ReferenceEquals(file, File))
                {
                    ReplaceAsset(replacement);
                }
                else if (!replacement.Linked)
                {
                    System.IO.File.Delete(AssetCatalog.Resolve(file, replacement));
                }
            });
        }
    }

    private void ReplaceAsset(ProjectAsset asset)
    {
        Edit(Document with { Assets = Document.Assets.Select(a => a.Id == asset.Id ? asset : a).ToArray() });
    }

    private async Task CollectAsync()
    {
        if (File is not { } file)
        {
            return;
        }
        var collected = await Operations.RunAsync("Tasks.CollectMedia", async _ =>
        {
            if (!ReferenceEquals(file, File))
            {
                return false;
            }
            var updated = await Task.Run(() => AssetCatalog.Collect(file));
            if (!ReferenceEquals(file, File))
            {
                return false;
            }
            Edit(updated.Document);
            return true;
        });
        if (collected)
        {
            await SaveAsync();
        }
    }
}
