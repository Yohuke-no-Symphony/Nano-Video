using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Assets;

// Record only fields the user changes so mixed selections retain unrelated values.
internal sealed class MediaSettingsDraft
{
    private readonly Dictionary<Guid, MediaImportSettings> original;

    public MediaSettingsDraft(IEnumerable<ProjectAsset> assets)
    {
        original = assets.ToDictionary(a => a.Id, a => a.ImportSettings ?? new());
    }

    public MediaSettingsDraft(MediaImportSettings? initial)
    {
        original = new() { [Guid.Empty] = initial ?? new() };
    }
    private readonly Dictionary<string, Func<MediaImportSettings, MediaImportSettings>> changes = [];
    private readonly HashSet<string> invalid = [];

    public IEnumerable<Guid> Ids => original.Keys;
    public bool Valid => invalid.Count == 0;
    public bool Modified => !Valid || changes.Count > 0;

    public T? Common<T>(Func<MediaImportSettings, T> read) where T : struct =>
        original.Values.Select(read).Distinct().Take(2).ToArray() is [var single] ? single : null;

    public void Set(string field, Func<MediaImportSettings, MediaImportSettings>? change, bool valid = true)
    {
        changes.Remove(field);
        invalid.Remove(field);
        if (!valid)
        {
            invalid.Add(field);
        }
        else if (change is not null && original.Values.Any(s => change(s) != s))
        {
            changes.Add(field, change);
        }
    }

    public MediaImportSettings Build(MediaImportSettings current)
    {
        var next = changes.Values.Aggregate(current, (value, change) => change(value));
        next.Validate();
        return next;
    }

    public ProjectDocument Apply(ProjectDocument document)
    {
        if (!Valid || !Modified)
        {
            return document;
        }
        var updated = document.Assets.Select(asset =>
        {
            if (!original.ContainsKey(asset.Id) || asset.Origin is not null)
            {
                return asset;
            }
            var current = asset.ImportSettings ?? new();
            var next = Build(current);
            return current == next ? asset : asset with { ImportSettings = next };
        }).ToArray();
        return updated.SequenceEqual(document.Assets) ? document : document with { Assets = updated };
    }
}
