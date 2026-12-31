using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

/// <summary>Replaces only successful sets of outputs. Unrelated edits can continue during transcoding.</summary>
public sealed class ImportBatch
{
    internal Dictionary<Guid, ImportReceipt> Results { get; } = [];
    internal Dictionary<string, (string Stamp, string Hash)> MediaHashes { get; } = [];
    internal HashSet<Guid> FailedSources { get; } = [];
    internal List<string> Failures { get; } = [];
    public IReadOnlyList<string> Errors => Failures;
    public int RebuiltAssets { get; internal set; }
    public int ReusedAssets { get; internal set; }
    public int CacheHits { get; internal set; }

    public ProjectDocument Apply(ProjectDocument document)
    {
        if (Results.Count == 0)
        {
            return document;
        }
        bool Keep(AssetOrigin? origin) => origin is null || !Results.ContainsKey(origin.ParentId);
        var assets = document.Assets.Where(a => Keep(a.Origin)).Concat(Results.Values.SelectMany(r => r.Assets)).ToArray();
        var resources = document.Resources.Where(a => Keep(a.Origin)).Concat(Results.Values.SelectMany(r => r.Resources)).ToArray();
        return assets.SequenceEqual(document.Assets) && resources.SequenceEqual(document.Resources)
            ? document : document with { Assets = assets, Resources = resources };
    }
}
