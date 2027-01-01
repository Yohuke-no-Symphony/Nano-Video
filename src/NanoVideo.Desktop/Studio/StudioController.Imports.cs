using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ProjectDocument? importedInputs;
    private ImportBatch? completedImports;
    private CancellationTokenSource? importRun;
    private string? importerBuild;
    private long importTrust;
    private Task importing = Task.CompletedTask;

    private void InitializeImports()
    {
        Opened += () =>
        {
            importRun?.Cancel();
            importedInputs = null;
            completedImports = null;
        };
        Changed += ScheduleImports;
        Persisted += ScheduleImports;
        Window.Closed += (_, _) => importRun?.Cancel();
        assets.ReimportRequested += ReimportAssets;
        Menu("Assets", "Asset.ReimportAll", () => ReimportAssetsAsync([AssetFolders.Root]));
    }

    private void ScheduleImports() => QueueImports(null);

    private void ReimportAssets(IEnumerable<Guid> ids) => _ = RunAsync(() => ReimportAssetsAsync(ids.ToArray()));

    private async Task ReimportAssetsAsync(Guid[] ids)
    {
        if (File is not { } file || closing)
        {
            return;
        }
        var project = ProjectId;
        // A manual request can arrive before the next file poll, including with automatic refresh disabled.
        if (!model.Modified && !code.HasUnappliedChanges)
        {
            var previous = observedFiles;
            var changed = pendingRefresh || pendingScripts || await Operations.RunAsync("Tasks.CheckAssets",
                context => Task.Run(() => ChangedPaths(previous, Observe(file)).Any(), context.CancellationToken),
                restrictEditing: false, keepHistory: false);
            if (changed && project == ProjectId && !closing && !model.Modified && !code.HasUnappliedChanges)
            {
                await RefreshAssetsAsync();
            }
        }
        await compilation;
        if (project != ProjectId || closing)
        {
            return;
        }
        if (ids.Contains(AssetFolders.Root) && File is { } current)
        {
            // Serialize IDE writes with saves, then release the project before preparing large media.
            await Operations.RunAsync("Tasks.SyncScripts", _ => project == ProjectId && File is { } latest
                ? SyncScriptProjectAsync(latest) : Task.CompletedTask, restrictEditing: false, keepHistory: false,
                resource: current.Path);
            if (project != ProjectId || closing)
            {
                return;
            }
        }
        var force = ids.Select(assets.Model.Find).OfType<AssetTreeRow>()
            .SelectMany(row => row.DescendantsAndSelf()).Select(row => row.Origin?.ParentId ?? row.Id).ToHashSet();
        if (force.Count > 0)
        {
            QueueImports(force);
            await importing;
        }
    }

    // Observe disk revisions and import settings. Drafts, generated ports and keyframe drags must not restart preparation.
    private static bool SameImportInputs(ProjectDocument previous, ProjectDocument next) =>
        Same(previous.Assets, next.Assets) && Same(previous.Folders, next.Folders) &&
        Same(previous.TimelineFiles, next.TimelineFiles) && Same(previous.GraphFiles, next.GraphFiles) &&
        SameSource(previous.Scripts, next.Scripts, item => (item.Id, item.Path, item.SourceHash, item.Missing)) &&
        SameSource(previous.Resources, next.Resources, item =>
            (item.Id, item.Path, item.Revision, item.Missing, item.ImportProfile, item.Origin, item.Plugin));

    private static bool Same<T>(T[] previous, T[] next) => previous == next || previous.SequenceEqual(next);

    private static bool SameSource<T, TKey>(T[] previous, T[] next, Func<T, TKey> key) =>
        previous == next || previous.Length == next.Length && previous.Select(key).SequenceEqual(next.Select(key));

    private void QueueImports(HashSet<Guid>? force)
    {
        if (File is not { } file || closing)
        {
            return;
        }
        var scripts = InspectorVersion?.AvailableEditors;
        var trusted = trust.IsTrusted;
        var key = trusted && scripts?.Importers.Count > 0 ? scripts.CacheKey : null;
        var doc = file.Document;
        var incremental = force is null && importedInputs is not null && importerBuild == key && importTrust == trust.Generation;
        // Opening can finish rendering before initial imports publish their children. Let TryRefreshFrame
        // check dependencies in that case too. Explicit reimports and importer/trust changes still reload.
        var reusePreview = incremental || force is null && importedInputs is null;
        if (incremental && SameImportInputs(importedInputs!, doc))
        {
            return;
        }
        importRun?.Cancel();
        // Consecutive edits may cancel an unfinished index update. Reuse the last complete media stamps.
        if (!incremental)
        {
            completedImports = null;
        }
        var prior = completedImports;
        importedInputs = doc;
        importerBuild = key;
        var generation = importTrust = trust.Generation;
        var all = force?.Contains(AssetFolders.Root) == true;
        var compile = force is not null && ScriptVersion.RequiresCompilation(doc) &&
            (all || doc.Scripts.Any(s => force.Contains(s.Id)) ||
             doc.Resources.Any(r => force.Contains(r.Id) && (ScriptAssemblyPlan.IsInput(r) || r.Extension == ".hlsli")));
        var cancellation = importRun = new();
        var project = ProjectId;
        importing = RunAsync(async () =>
        {
            try
            {
                ScriptVersion? rebuilt = null;
                var task = incremental ? "Tasks.IndexAssets" : "Tasks.PrepareAssets";
                var result = await Operations.RunAsync(task, async context =>
                {
                    var token = context.CancellationToken;
                    if (compile)
                    {
                        context.ReportProgress(new("Tasks.CompileScripts"));
                        rebuilt = await Task.Run(() => ScriptVersion.Compile(doc.Scripts, token, doc.Resources, doc.Graphs,
                            file.DirectoryPath, force: force), token);
                        token.ThrowIfCancellationRequested();
                        scripts = trusted && rebuilt.Blocks(doc) && workingVersion is not null
                            ? workingVersion.AvailableEditors : rebuilt.AvailableEditors;
                    }
                    var log = LogSink("Asset", context.Id);
                    return await Task.Run(() => ProjectImports.PrepareAsync(file, scripts, trusted, token,
                        (completed, total, path) => context.ReportProgress(new("Tasks.ReadMedia", completed, total, path)),
                        force, log, previous: prior), token);
                }, restrictEditing: false, canCancel: true, keepHistory: force is not null, cancellationToken: cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (project != ProjectId || closing || File is null || generation != trust.Generation)
                {
                    return;
                }
                completedImports = result;
                if (rebuilt is not null && rebuilt.Matches(Document.Scripts, Document.Resources, Document.Graphs))
                {
                    currentVersion = rebuilt;
                    importerBuild = trusted && scripts?.Importers.Count > 0 ? scripts.CacheKey : null;
                }
                foreach (var error in result.Errors)
                {
                    FlushConsole(new("Error", "Asset", error, ProjectName: Document.Name));
                }
                var updated = result.Apply(Document);
                if (updated != Document)
                {
                    historyNeedsRebase = true;
                    importedInputs = updated;
                    Apply(updated, reusePreview: reusePreview, switching: true);
                }
                else if (rebuilt is not null && currentVersion == rebuilt)
                {
                    Changed?.Invoke();
                    host.NotifySessionChanged();
                    _ = ReloadAsync();
                }
            }
            finally
            {
                if (importRun == cancellation)
                {
                    importRun = null;
                }
                cancellation.Dispose();
            }
        });
    }

    private void InspectImporter(AssetTreeRow row)
    {
        var build = InspectorVersion?.AvailableEditors;
        if (build?.Importers.Values.FirstOrDefault(item => item.Extensions.Contains(row.Extension)) is not { } importer)
        {
            return;
        }
        var profile = row.Asset?.ImportProfile ?? row.Resource?.ImportProfile;
        var initial = profile?.Importer == importer.Id ? JsonSerializer.Deserialize<JsonElement>(profile.Settings)
            : DataAssetFields.Defaults(importer.Fields);
        var schema = new DataAssetSchema(importer.ScriptId, importer.Id, importer.TypeName, null, null, null, 0,
            importer.Fields, []);
        var fields = new StackPanel { Spacing = 4 };
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("Asset.ImportSettings"), importer.TypeName));
        properties.Children.Add(fields);
        var draft = initial;
        void Draw(JsonElement data)
        {
            draft = data;
            fields.Children.Clear();
            InspectAssetFields(fields, row.Id, schema, draft, Draw);
        }
        Draw(initial);
        void Commit()
        {
            if (assets.Model.Find(row.Id) is not { } current || current.Origin is not null ||
                InspectorVersion?.AvailableEditors.CacheKey != build.CacheKey)
            {
                return;
            }
            var next = new ImportProfile(importer.Id, draft.GetRawText());
            Edit(Document with
            {
                Assets = Document.Assets.Select(a => a.Id == row.Id ? a with { ImportProfile = next } : a).ToArray(),
                Resources = Document.Resources.Select(r => r.Id == row.Id ? r with { ImportProfile = next } : r).ToArray()
            }, "Asset.ImportSettings");
        }
        properties.Children.Add(new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Button(UiLanguage.Resource("Asset.Reimport"), () => ReimportAssets([row.Id])),
                Button(UiLanguage.Resource("Discard"), () => Draw(initial)),
                Button(UiLanguage.Resource("Apply"), Commit, true)
            }
        });
    }
}
