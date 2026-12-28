using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly AssetTreeView assets = new();
    private ProjectAsset? SelectedAsset => assets.Model.Selected?.Asset;

    private Control CreateAssets()
    {
        assets.ImportRequested += () => _ = RunAsync(ImportAsync);
        assets.FilesDropped += (paths, folder) =>
            _ = RunAsync(() => ImportMediaAsync(paths, true, folder));
        UiLanguage.Changed += RefreshAssets;
        Window.Closed += (_, _) => UiLanguage.Changed -= RefreshAssets;
        assets.CollectRequested += () => _ = RunAsync(CollectAsync);
        assets.RelinkRequested += () => _ = RunAsync(RelinkAsync);
        assets.Model.EditRequested += EditAssetTree;
        assets.Model.ScriptRequested += id => _ = RunAsync(() => OpenCodeAsync(id));
        assets.CreateScriptRequested += (kind, folder) => _ = RunAsync(() => CreateScriptAsync(kind, folder));
        assets.InsertScriptRequested += InsertScript;
        assets.DeleteScriptRequested += id => _ = RunAsync(() => DeleteScriptAsync(id));
        Opened += assets.Model.Reset;
        Changed += RefreshAssets;
        Persisted += RefreshAssets;
        Window.Opened += (_, _) => RefreshAssets();
        RefreshAssets();
        return assets;
    }

    private void RefreshAssets() => assets.Model.SetContext(Document, File);

    private async Task CreateScriptAsync(string kind, Guid folder)
    {
        var node = NodeCatalog.Create(kind, 0, 0);
        var script = NewScript(node, Document.Scripts);
        await AddScriptAsync(script, folder);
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

    private async Task DeleteScriptAsync(Guid id)
    {
        var original = Document;
        var next = ScriptAssets.Delete(original, id);
        if (editing == id && !await CanDiscardCode() || Document != original)
        {
            return;
        }
        if (editing == id)
        {
            code.Clear();
            editing = null;
        }
        EditAssetTree(next);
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

        var paths = await Pick(Window, UiLanguage.Get("AddAsset"), true, "*.wav", "*.flac", "*.mp3", "*.m4a", "*.aac", "*.ogg", "*.aiff",
            "*.opus", "*.mid", "*.midi", "*.json", "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp",
            "*.mp4", "*.mov", "*.m4v", "*.mkv", "*.webm", "*.avi", "*.ts", "*.m2ts", "*.mpg", "*.mpeg");
        if (paths.Length == 0)
        {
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
            await ImportMediaAsync(paths, true, assets.Model.Selected?.ReadOnly == true ? null : assets.Model.CurrentFolder,
                decision == 1 ? null : decision == 2);
        }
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
                    Edit(updated.Document);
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
                var replacement = await Task.Run(() => AssetCatalog.Bind(file.DirectoryPath, asset, path, asset.Linked));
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
