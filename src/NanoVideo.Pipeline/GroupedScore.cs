using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Rendering.Effects;

namespace NanoVideo.Pipeline;

internal sealed class GroupedScore
{
    private readonly Lazy<NoteLayout> rows;
    private readonly Lazy<NoteLayout> lanes;

    public GroupedScore(EventScore score, IEnumerable<(Guid AssetId, EventScore Score)> sources, NoteGroupScheme scheme)
    {
        var definitions = scheme.Groups.ToList();
        var index = definitions.Select((group, i) => (group.Id, i)).ToDictionary(pair => pair.Id, pair => pair.i);
        var groups = new List<int>();
        foreach (var (assetId, source) in sources)
        {
            var names = source.TrackNames;
            var checkKeys = scheme.Assignments.Any(a => a.AssetId == assetId && a.TrackKeys.Length != 0);
            var assignment = scheme.Resolve(assetId, names, checkKeys ? source.TrackKeys : null);
            for (var i = 0; i < names.Length; i++)
            {
                if (assignment[i] is { } id && index.TryGetValue(id, out var group))
                {
                    groups.Add(group);
                }
                else
                {
                    // Unmatched tracks keep their own row, including when no grouping node is connected.
                    groups.Add(definitions.Count);
                    definitions.Add(new(Guid.Empty, names[i]));
                }
            }
        }
        Definitions = definitions.ToArray();
        Groups = groups.ToArray();
        Names = Definitions.Select(group => group.Name).ToArray();
        rows = new(() => NoteLayout.Create(score.Notes, Groups, false, Definitions));
        lanes = new(() => NoteLayout.Create(score.Notes, Groups, true, Definitions));
    }

    public int[] Groups { get; }
    public NoteGroupDefinition[] Definitions { get; }
    public string[] Names { get; }
    public NoteLayout Rows => rows.Value;
    public NoteLayout Lanes => lanes.Value;
}
