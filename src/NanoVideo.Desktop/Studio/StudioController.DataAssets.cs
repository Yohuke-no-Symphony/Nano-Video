using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private string InspectorTargetName(AssetTreeRow item)
    {
        var id = assets.Model.Describe(item.Id)?.DataType;
        if (id == EventScoreAsset.TYPE_ID)
        {
            return typeof(EventScoreAsset).FullName!;
        }
        return id is not null && InspectorVersion?.AvailableEditors.DataAssets.TryGetValue(id, out var schema) == true
            ? schema.TypeName : item.Type;
    }

    private IEnumerable<MenuItem> DataCreationItems()
    {
        var build = InspectorVersion?.AvailableEditors;
        var types = build?.DataAssets.Values ?? [];
        var items = new List<MenuItem>
        {
            WorkbenchMenu.Item("Note", UiLanguage.Get("DataAsset.Score"), () => _ = RunAsync(() =>
            {
                CreateDataAsset(UiLanguage.Get("DataAsset.Score"),
                    DataAssetDocument.From(new EventScoreAsset { TrackNames = ["1"] }, EventScoreAsset.TYPE_ID));
                return Task.CompletedTask;
            }))
        };
        foreach (var type in types.Where(item => item.MenuPath is not null).OrderBy(item => item.Order)
            .ThenBy(item => item.MenuPath, StringComparer.Ordinal))
        {
            var parts = type.MenuPath!.Split('/');
            var list = items;
            MenuItem? parent = null;
            foreach (var segment in parts.SkipLast(1))
            {
                var children = parent is null ? list : parent.Items.OfType<MenuItem>();
                var folder = children.FirstOrDefault(item => Equals(item.Header, segment) && item.Command is null);
                if (folder is null)
                {
                    folder = WorkbenchMenu.Item("Folder", segment);
                    Append(folder);
                }
                parent = folder;
            }
            var name = type.FileName ?? parts[^1];
            Append(WorkbenchMenu.Item(AssetIcons.ResolveIcon(File, type.Icon, ReferencePreviews), parts[^1], () => _ = RunAsync(() =>
            {
                if (InspectorVersion?.AvailableEditors.CacheKey == build?.CacheKey)
                {
                    CreateDataAsset(name, new(type.Id, DataAssetFields.Defaults(type.Fields)));
                }
                return Task.CompletedTask;
            }), asset: true));

            void Append(MenuItem item)
            {
                if (parent is null)
                {
                    list.Add(item);
                }
                else
                {
                    parent.Items.Add(item);
                }
            }
        }
        return items;
    }

    internal Guid CreateDataAsset(string name, DataAssetDocument document)
    {
        var file = File ?? throw new InvalidOperationException(UiLanguage.Get("ProjectInvalidAsset"));
        var label = name.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase) ? name[..^8] : name;
        if (string.IsNullOrWhiteSpace(label) || label[0] == '.' || label.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            throw new InvalidDataException(UiLanguage.Get("ScriptExtension.AssetInvalid"));
        }
        var folder = AssetFolders.RelativePath(Document, assets.Model.CurrentFolder);
        var path = AssetDisk.AvailablePath(file.DirectoryPath, folder, label + ".nvasset");
        var id = Guid.NewGuid();
        CommitDataAsset(file, new(EditorAssetOperation.CreateText, id, path, JsonSerializer.Serialize(document, resourceJson)));
        assets.SelectResource(id);
        return id;
    }

    private void CommitDataAsset(ProjectFile file, EditorAssetEdit edit)
    {
        if (File != file || Closing || Operations.IsEditingRestricted || HasDraft || pendingDocuments ||
            AssetDisk.IsImportOutput(edit.Path ?? ""))
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        if (edit is { Operation: EditorAssetOperation.SaveText, Text: { } text } &&
            file.Document.Resources.FirstOrDefault(r => r.Id == edit.Id) is { SubAsset: not null } member)
        {
            SaveResource(member with { Source = text });
            return;
        }
        var plan = new EditorAssetPlan(file, [edit]);
        var (document, historyFiles) = plan.Apply();
        RecordProject(file.Document, document, "HistoryBatch", historyFiles);
        Apply(document, reusePreview: true);
        RememberAssetState();
    }

    private bool InspectDataAsset(AssetTreeRow row)
    {
        if (File is not { } file)
        {
            return false;
        }
        if (row.Extension != ".nvasset")
        {
            return false;
        }
        var source = ReadDataAsset(file, row);
        if (row.IsRigMask)
        {
            InspectRigMask(row, RigResources.Read<RigMask>(row.Resource!));
        }
        var body = Column();
        body.Spacing = 5;
        body.IsEnabled = row.Origin is null && !row.ReadOnly;
        properties.Children.Add(body);
        void Save(DataAssetDocument next)
        {
            if (body.IsEnabled && body.IsAttachedToVisualTree())
            {
                CommitDataAsset(file, new(EditorAssetOperation.SaveText, row.Id, Text: JsonSerializer.Serialize(next, resourceJson)));
            }
        }
        SequenceText(UiLanguage.Resource("DataAsset.Icon"), source.Icon ?? "",
            icon => Save(source with { Icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim() }), panel: body);
        var images = Document.Assets.Where(media => media.Kind == AssetKind.Image).ToArray();
        var imageId = images.FirstOrDefault(media => media.Path == source.Icon ||
            Guid.TryParse(source.Icon, out var id) && id == media.Id)?.Id;
        var iconPicker = ReferencePicker(new(row.Id, "Icon", ["Image"], imageId, true),
            [(null, UiLanguage.Get("InspectorNoAsset")), .. images.Select(item => ((Guid?)item.Id, item.Name))],
            imageId, "DataAssetIcon", selected => Save(source with { Icon = selected?.ToString() }));
        body.Children.Add(new InspectorRow(UiLanguage.Resource("AssetImages"), iconPicker));
        if (row.IsRigMask)
        {
            return true;
        }
        if (source.TypeId == EventScoreAsset.TYPE_ID)
        {
            var score = source.Read<EventScoreAsset>();
            score.Validate();
            InspectScore(properties, row.Id, score, body.IsEnabled,
                value => Save(DataAssetDocument.From(value, source.TypeId, source.Icon)));
        }
        else if (InspectorVersion?.AvailableEditors.DataAssets.TryGetValue(source.TypeId, out var type) == true)
        {
            InspectAssetFields(body, row.Id, type, source.Data, data => Save(source with { Data = data }));
        }
        else
        {
            body.Children.Add(InspectorRow.Description(UiLanguage.Resource("DataAsset.Missing", source.TypeId)));
        }
        return true;
    }

    private static DataAssetDocument ReadDataAsset(ProjectFile file, AssetTreeRow row)
    {
        var text = row.Resource?.Source ?? System.IO.File.ReadAllText(AssetCatalog.Resolve(file, row.Asset!));
        return DataAssetDocument.Parse(text) ?? throw new InvalidDataException(UiLanguage.Get("ScriptExtension.AssetInvalid"));
    }

    private async Task ExtractDataAssetAsync(AssetTreeRow row)
    {
        if (File is not { } file || Closing || Operations.IsEditingRestricted || row.Origin is null || row.Missing ||
            assets.Model.DetailRow != row || assets.Model.Find(row.Id) != row)
        {
            return;
        }
        var name = Path.GetFileName(row.Origin.Name);
        if (row.Extension == ".nvasset")
        {
            CreateDataAsset(name, ReadDataAsset(file, row));
            return;
        }
        if (row.Asset is not { } asset)
        {
            return;
        }
        var folder = assets.Model.CurrentFolder;
        await Operations.RunAsync("Tasks.ImportMedia", async context =>
        {
            var bindings = new MediaBindingPlan(file);
            var copy = bindings.Extract(asset, folder);
            await PublishMediaAsync(bindings, "Import", context.EnterCommit, context.CancellationToken);
            assets.SelectResource(copy.Id);
        }, canCancel: true);
    }
}
