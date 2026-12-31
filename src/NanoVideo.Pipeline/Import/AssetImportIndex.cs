using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using static NanoVideo.Pipeline.AssetImportRecord;

namespace NanoVideo.Pipeline;

/// <summary>Reuses editing references for an immutable document snapshot. Runtime and package validation use the original inputs.</summary>
public sealed class AssetImportIndex
{
    private readonly string directory;
    private readonly ProjectDocument document;
    private readonly Dictionary<Guid, string> keys = [];
    private readonly Dictionary<Guid, AssetImportRecord?> records = [];

    public AssetImportIndex(string directory, ProjectDocument document, AssetInfo[] items)
    {
        this.directory = directory;
        this.document = document;
        var current = document.Timelines.Any(t => t.Id == document.TimelineId)
            ? TimelineFiles.Capture(document) : document;
        var inventory = Digest(items);
        var scripts = Digest(new { inventory, document.Scripts, Views = document.Resources.Where(r => r.Extension == ".axaml") });
        foreach (var item in current.Timelines)
        {
            keys[item.Id] = Digest(item);
        }
        foreach (var item in current.Graphs)
        {
            keys[item.Id] = Digest(item);
        }
        foreach (var item in current.Scripts)
        {
            keys[item.Id] = Digest(new { item, scripts });
        }
        foreach (var item in current.Resources)
        {
            var context = item.Extension switch
            {
                ".axaml" => scripts,
                ".hlsli" => inventory,
                _ => null
            };
            keys[item.Id] = Digest(new { item.Source, item.Origin, item.ImportProfile, context });
        }
        foreach (var item in current.Assets)
        {
            keys[item.Id] = Digest(new { item.Icon, item.Origin, item.ImportProfile, item.ImportSettings });
        }
    }

    internal AssetImportRecord? Previous(Guid id)
    {
        if (!records.TryGetValue(id, out var record))
        {
            records[id] = record = Read(directory, id);
        }
        return record;
    }

    internal string Key(Guid id) => keys.GetValueOrDefault(id, "");

    public Guid[] References(AssetInfo owner, bool force = false)
    {
        if (!force && Previous(owner.Id) is { } prior && prior.Asset == owner && prior.ReferenceKey == Key(owner.Id))
        {
            return prior.References;
        }
        return AssetDatabase.Usages(document, owner.Id).Select(usage => usage.AssetId).ToArray();
    }
}
