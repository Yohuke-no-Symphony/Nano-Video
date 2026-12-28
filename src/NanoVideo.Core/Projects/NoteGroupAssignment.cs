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

        // 重链后只迁移能唯一定位的轨道。旧分配无内容指纹时才使用轨名。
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
