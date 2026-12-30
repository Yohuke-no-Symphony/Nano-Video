using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Effects;

/// <summary>Lays out voices and chords over the full score so seeking and cropping the view preserve note rows and hit positions.</summary>
public sealed class NoteLayout
{
    private readonly Dictionary<NoteEvent, int> seats = [];
    private readonly Dictionary<NoteEvent, double> next = [];
    private readonly double[] lastStart;
    private readonly int[] low;
    private readonly int[] high;
    private readonly int[] voices;
    private readonly int[] columns;

    private NoteLayout(int[] groups, NoteGroupDefinition[]? definitions)
    {
        var count = groups.Length;
        var groupCount = GroupCount(groups, definitions);
        lastStart = Enumerable.Repeat(double.NegativeInfinity, groupCount).ToArray();
        columns = Enumerable.Repeat(1, groupCount).ToArray();
        if (definitions is not null)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                columns[i] = Math.Max(1, definitions[i].MinimumColumns);
            }
        }
        low = Enumerable.Repeat(127, count).ToArray();
        high = new int[count];
        voices = Enumerable.Repeat(1, count).ToArray();
    }

    internal static int GroupCount(int[] groups, NoteGroupDefinition[]? definitions) =>
        Math.Max(definitions?.Length ?? 0, groups.Length == 0 ? 0 : checked(groups.Max() + 1));

    internal static int[] TrackGroups(int[] groups, NoteGroupDefinition[]? definitions, int trackCount)
    {
        if (groups.Length >= trackCount && !groups.Any(group => group < 0))
        {
            return groups;
        }

        // Give each unbound track its own row without inferring an instrument or joining an existing group.
        var result = new int[Math.Max(groups.Length, trackCount)];
        var next = GroupCount(groups, definitions);
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = i < groups.Length && groups[i] >= 0 ? groups[i] : next++;
        }
        return result;
    }

    public static NoteLayout Create(NoteEvent[] notes, int[] groups, bool lanes, NoteGroupDefinition[]? definitions = null)
    {
        groups = TrackGroups(groups, definitions, groups.Length);
        var layout = new NoteLayout(groups, definitions);
        var valid = notes.Where(n => n.Track >= 0 && n.Track < groups.Length)
            .OrderBy(n => n.Start).ThenByDescending(n => n.Pitch).ToArray();
        foreach (var track in valid.GroupBy(n => n.Track))
        {
            var id = track.Key;
            layout.lastStart[groups[id]] = Math.Max(layout.lastStart[groups[id]], track.Last().Start);
            layout.low[id] = track.Min(n => n.Pitch);
            layout.high[id] = track.Max(n => n.Pitch);
            if (!lanes)
            {
                layout.ArrangeTrack(id, track.ToArray());
            }
        }
        if (lanes)
        {
            foreach (var group in valid.GroupBy(n => groups[n.Track]))
            {
                layout.ArrangeGroup(group.Key, group.ToArray());
            }
        }
        return layout;
    }

    internal double LastStart(int group) => lastStart[group];
    internal int Seat(NoteEvent note) => seats.GetValueOrDefault(note);
    internal int Voices(int track) => voices[track];
    internal int Columns(int group) => columns[group];
    internal double NextStart(NoteEvent note) => next.GetValueOrDefault(note, double.PositiveInfinity);

    internal float PitchPosition(NoteEvent note, int[]? lowPitches, int[]? highPitches)
    {
        var id = note.Track;
        var min = lowPitches != null && id < lowPitches.Length ? lowPitches[id] : low[id];
        var max = highPitches != null && id < highPitches.Length ? highPitches[id] : high[id];
        return max <= min ? 0 : Math.Clamp(2f * (note.Pitch - min) / (max - min) - 1, -1, 1);
    }

    private void ArrangeTrack(int id, NoteEvent[] notes)
    {
        var free = new List<double>();
        for (var i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            var seat = free.FindIndex(end => end <= note.Start);
            if (seat < 0)
            {
                seat = free.Count;
                free.Add(note.End);
            }
            else
            {
                free[seat] = note.End;
            }
            seats[note] = seat;
            if (i + 1 < notes.Length)
            {
                next[note] = notes[i + 1].Start;
            }
        }
        voices[id] = free.Count;
    }

    private void ArrangeGroup(int group, NoteEvent[] notes)
    {
        var min = notes.Min(note => note.Pitch);
        var range = Math.Max(1, notes.Max(note => note.Pitch) - min);
        // A short hit occupies its target for 76 ms. Allocate columns by peak concurrency to keep dense chords separate.
        var ends = new PriorityQueue<double, double>();
        foreach (var note in notes)
        {
            while (ends.TryPeek(out var end, out _) && end <= note.Start)
            {
                ends.Dequeue();
            }
            var release = Math.Max(note.End, note.Start + 0.076);
            ends.Enqueue(release, release);
            columns[group] = Math.Max(columns[group], ends.Count);
        }
        var free = new double[columns[group]];
        for (var first = 0; first < notes.Length;)
        {
            var end = first + 1;
            while (end < notes.Length && notes[end].Start - notes[first].Start < 0.024)
            {
                end++;
            }
            var chord = notes[first..end];
            Array.Sort(chord, (a, b) => a.Pitch.CompareTo(b.Pitch));
            for (var i = 0; i < chord.Length; i++)
            {
                var note = chord[i];
                var pitch = (note.Pitch - min) / (float)range;
                var spread = chord.Length == 1 ? pitch : i / (float)(chord.Length - 1);
                var desired = (0.75f * spread + 0.25f * pitch) * (free.Length - 1);
                var cost = double.PositiveInfinity;
                var seat = 0;
                for (var column = 0; column < free.Length; column++)
                {
                    var overlap = Math.Max(0, free[column] - note.Start);
                    var value = Math.Abs(column - desired) + (overlap > 0 ? free.Length + Math.Min(7, overlap * 50) : 0);
                    if (value < cost)
                    {
                        seat = column;
                        cost = value;
                    }
                }
                free[seat] = Math.Max(free[seat], Math.Max(note.Start + 0.076, note.End));
                seats[note] = seat;
            }
            first = end;
        }
    }
}
