namespace NanoVideo.Core.Projects;

public sealed record NoteGroupScheme(Guid Id, string Name)
{
    public NoteGroupDefinition[] Groups { get; init; } = [];
    public NoteGroupAssignment[] Assignments { get; init; } = [];

    public Guid?[] Resolve(Guid assetId, string[] trackNames, string[]? trackKeys = null)
    {
        var result = Assignments.FirstOrDefault(item => item.AssetId == assetId)?.Remap(trackNames, trackKeys)
            ?? new Guid?[trackNames.Length];
        var ids = Groups.Select(group => group.Id).ToHashSet();
        for (var i = 0; i < trackNames.Length; i++)
        {
            if (result[i] is { } id && ids.Contains(id))
            {
                continue;
            }
            var name = trackNames[i];
            result[i] = Groups.FirstOrDefault(group => group.MatchNames.Any(pattern =>
                !string.IsNullOrWhiteSpace(pattern) && name.Contains(pattern, StringComparison.OrdinalIgnoreCase)))?.Id;
        }
        return result;
    }

    public NoteGroupScheme RemapAssets(IReadOnlyDictionary<Guid, Guid> ids) => this with
    {
        Assignments = Assignments.Where(item => ids.ContainsKey(item.AssetId))
            .Select(item => item with { AssetId = ids[item.AssetId] }).ToArray()
    };
}
