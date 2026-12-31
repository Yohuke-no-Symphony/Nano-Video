using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal sealed class MusicNotes
{
    private readonly VideoTime[] times;
    private readonly int[] active;

    internal MusicNotes(EventScore score, IReadOnlyList<int>? channels, MusicController controller, CancellationToken token)
    {
        var edges = new List<(VideoTime Time, int Index)>();
        for (var i = 0; i < score.Notes.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var note = score.Notes[i];
            if (note.End <= note.Start || channels != null && controller.MidiChannel is { } channel && channels[i] != channel ||
                controller.MidiTrack is { } track && note.Track != track ||
                controller.Pitch is { } pitch && note.Pitch != pitch)
            {
                continue;
            }
            edges.Add((note.Start, i));
            edges.Add((note.End, ~i));
        }
        edges.Sort();
        // For simultaneous notes, choose the highest velocity and break ties by the latest onset. All outputs use that same note.
        var sounding = new SortedSet<(float Velocity, VideoTime Start, int Index)>();
        var changes = new List<VideoTime>();
        var indices = new List<int>();
        var position = 0;
        while (position < edges.Count)
        {
            token.ThrowIfCancellationRequested();
            var time = edges[position].Time;
            while (position < edges.Count && edges[position].Time == time)
            {
                var edge = edges[position++].Index;
                var index = edge < 0 ? ~edge : edge;
                var note = score.Notes[index];
                var key = (note.Velocity, note.Start, index);
                if (edge < 0)
                {
                    sounding.Remove(key);
                }
                else
                {
                    sounding.Add(key);
                }
            }
            var current = sounding.Count == 0 ? -1 : sounding.Max.Index;
            if (indices.Count == 0 || indices[^1] != current)
            {
                changes.Add(time);
                indices.Add(current);
            }
        }
        times = [.. changes];
        active = [.. indices];
    }

    internal int At(VideoTime time)
    {
        var index = Array.BinarySearch(times, time);
        if (index < 0)
        {
            index = ~index - 1;
        }
        return index < 0 ? -1 : active[index];
    }
}
