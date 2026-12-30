namespace NanoVideo.Core.Projects;

public sealed record NoteGroupAssignment(Guid AssetId, string[] TrackNames, Guid?[] GroupIds)
{
    public string[] TrackKeys { get; init; } = [];

    public bool NeedsReview(string[] trackNames, string[] trackKeys) =>
        Remap(trackNames, trackKeys).Count(id => id.HasValue) < GroupIds.Count(id => id.HasValue);

    public Guid?[] Remap(string[] trackNames, string[]? trackKeys = null)
    {
        var result = new Guid?[trackNames.Length];
        var hasKeys = TrackKeys.Length != 0;
        if (hasKeys && (trackKeys is null || trackKeys.Length != trackNames.Length))
        {
            return result;
        }
        var from = hasKeys ? TrackKeys : TrackNames;
        var to = hasKeys ? trackKeys! : trackNames;
        if (TrackNames.SequenceEqual(trackNames) && from.SequenceEqual(to))
        {
            Array.Copy(GroupIds, result, Math.Min(result.Length, GroupIds.Length));
            return result;
        }

        // After replacing media, migrate only uniquely matched tracks. Fall back to track names only for assignments without content fingerprints.
        var old = from.Select((key, index) => (key, index)).ToLookup(item => item.key);
        var current = to.ToLookup(key => key);
        for (var i = 0; i < to.Length; i++)
        {
            var key = to[i];
            if (!string.IsNullOrWhiteSpace(key) && current[key].Count() == 1 && old[key].Count() == 1)
            {
                result[i] = GroupIds.ElementAtOrDefault(old[key].Single().index);
            }
        }
        return result;
    }
}
