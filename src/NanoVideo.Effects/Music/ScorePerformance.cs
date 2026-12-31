using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using System.Runtime.CompilerServices;

namespace NanoVideo.Pipeline;

public sealed class ScorePerformance
{
    private readonly double[] endTimes;

    private static readonly NoteGroupScheme ungrouped = new(Guid.Empty, "");
    private readonly ConditionalWeakTable<NoteGroupScheme, GroupedScore> grouped = new();
    private readonly (Guid AssetId, EventScore Score)[] sources;

    public ScorePerformance(ProjectAsset asset, EventScore score) : this(score, [(asset.Id, score)])
    {
    }

    private ScorePerformance(EventScore score, (Guid AssetId, EventScore Score)[] sources)
    {
        Score = score;
        this.sources = sources;
        endTimes = new double[score.Notes.Length];
        for (var i = 0; i < endTimes.Length; i++)
        {
            endTimes[i] = Math.Max(i > 0 ? endTimes[i - 1] : double.NegativeInfinity, score.Notes[i].End);
        }
    }

    public EventScore Score { get; }

    public GroupedScore Grouped(NoteGroupScheme? scheme)
    {
        var key = scheme ?? ungrouped;
        return grouped.TryGetValue(key, out var result) ? result : grouped.GetValue(key, CreateGroups);
    }

    private GroupedScore CreateGroups(NoteGroupScheme scheme) => new(Score, sources, scheme);

    public static ScorePerformance Merge(IEnumerable<(Clip Clip, ScorePerformance Source)> inputs)
    {
        var notes = new List<NoteEvent>();
        var names = new List<string>();
        var bars = new SortedSet<VideoTime>();
        var sources = new List<(Guid, EventScore)>();
        var duration = 0d;
        foreach (var (clip, source) in inputs)
        {
            var end = clip.SourceTime(clip.End);
            VideoTime Time(VideoTime seconds) => clip.Start + (seconds - clip.SourceIn) / clip.Speed;
            foreach (var note in source.Query(clip.SourceIn, end))
            {
                notes.Add(note with
                {
                    Track = names.Count + note.Track,
                    Start = Math.Max(clip.Start, Time(note.Start)),
                    End = Math.Min(clip.End, Time(note.End))
                });
            }
            bars.UnionWith(source.Score.Bars.Where(t => t >= clip.SourceIn && t < end).Select(Time));
            names.AddRange(source.Score.TrackNames);
            sources.AddRange(source.sources);
            duration = Math.Max(duration, clip.End);
        }
        return new(new(notes.OrderBy(n => n.Start).ToArray(), [.. bars], [.. names], duration), [.. sources]);
    }

    public NoteEvent[] Query(VideoTime start, VideoTime end)
    {
        var left = 0;
        var right = endTimes.Length;
        while (left < right)
        {
            var mid = left + (right - left) / 2;
            if (endTimes[mid] <= start)
            {
                left = mid + 1;
            }
            else
            {
                right = mid;
            }
        }
        var notes = new List<NoteEvent>();
        for (var i = left; i < Score.Notes.Length && Score.Notes[i].Start < end; i++)
        {
            if (Score.Notes[i].End > start)
            {
                notes.Add(Score.Notes[i]);
            }
        }
        return notes.ToArray();
    }
}
