using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private ProjectDocument? importedInputs;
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
        };
        Changed += ScheduleImports;
        Persisted += ScheduleImports;
        Window.Closed += (_, _) => importRun?.Cancel();
        assets.ReimportRequested += ReimportAssets;
        Menu("Assets", "Asset.ReimportAll", () =>
        {
            ReimportAssets(Document.Assets.Select(a => a.Id).Concat(Document.Resources.Select(r => r.Id)));
            return Task.CompletedTask;
        });
    }

    private void ScheduleImports() => QueueImports(null);

    private void ReimportAssets(IEnumerable<Guid> ids) =>
        QueueImports(ids.Select(id => assets.Model.Find(id)?.Origin?.ParentId ?? id).ToHashSet());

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
        if (force is null && importedInputs is { } previous && importerBuild == key && importTrust == trust.Generation &&
            (previous.Assets == doc.Assets || previous.Assets.SequenceEqual(doc.Assets)) &&
            (previous.Resources == doc.Resources || previous.Resources.SequenceEqual(doc.Resources)))
        {
            return;
        }
        importRun?.Cancel();
        importedInputs = doc;
        importerBuild = key;
        importTrust = trust.Generation;
        if (!doc.Assets.Any(a => a.Origin is null) && key is null)
        {
            return;
        }
        var cancellation = importRun = new();
        var project = ProjectId;
        importing = RunAsync(async () =>
        {
            try
            {
                var result = await Operations.RunAsync("Tasks.PrepareAssets", context =>
                {
                    var log = LogSink("Asset", context.Id);
                    return Task.Run(() => ProjectImports.PrepareAsync(file, scripts, trusted, context.CancellationToken,
                        (completed, total, path) => context.ReportProgress(new("Tasks.ReadMedia", completed, total, path)),
                        force, log), context.CancellationToken);
                }, restrictEditing: false, canCancel: true, keepHistory: force is not null, cancellationToken: cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (project != ProjectId || closing || File is null || importTrust != trust.Generation)
                {
                    return;
                }
                foreach (var error in result.Errors)
                {
                    console.Model.Append([new("Error", "Asset", error, ProjectName: Document.Name)]);
                }
                if (result.Errors.Count > 0)
                {
                    transport.Status = result.Errors[0];
                }
                var updated = result.Apply(Document);
                if (updated != Document)
                {
                    historyNeedsRebase = true;
                    importedInputs = updated;
                    Apply(updated, switching: true);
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
