using NanoVideo.Core.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;

namespace NanoVideo.Media;

/// <summary>Convert to project seconds using the full tempo map and preserve zero-based track indices from the file.</summary>
public sealed class MidiSource
{
    private readonly VideoTime[] latestEnd;
    private readonly int division;
    private readonly long endTick;
    private readonly ScoreTiming clock;
    private readonly EventTempo[] tempos;
    private readonly EventMeter[] meters;

    private MidiSource(MidiFile file, VideoTime offsetSeconds)
    {
        if (!double.IsFinite(offsetSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetSeconds));
        }
        OffsetSeconds = offsetSeconds;
        division = file.Division;
        endTick = file.EndTick;
        Tracks = file.Tracks.AsReadOnly();
        tempos = file.Tempos.Select(pair => new EventTempo(pair.Key, pair.Value)).ToArray();
        meters = file.Meters.Select(pair => new EventMeter(pair.Key, pair.Value.Numerator, pair.Value.Denominator)).ToArray();
        clock = new(division, offsetSeconds, tempos, meters);
        Tempos = Array.AsReadOnly(file.Tempos.Select(pair =>
            new MidiTempo(pair.Key, clock.TimeAt(pair.Key), pair.Value)).ToArray());
        DurationSeconds = clock.TimeAt(endTick) - offsetSeconds;
        Markers = Array.AsReadOnly(file.Markers.OrderBy(marker => marker.Tick)
            .Select(marker => new MidiMarker(clock.TimeAt(marker.Tick), marker.Text, marker.Track)).ToArray());
        var notes = new NoteEvent[file.Notes.Count];
        var channels = new int[notes.Length];
        var noteIndex = 0;
        foreach (var note in file.Notes.OrderBy(note => note.Start))
        {
            notes[noteIndex] = new(clock.TimeAt(note.Start), clock.TimeAt(note.End), note.Track, note.Pitch, note.Velocity / 127f);
            channels[noteIndex++] = note.Channel;
        }
        Notes = Array.AsReadOnly(notes);
        NoteChannels = Array.AsReadOnly(channels);

        latestEnd = new VideoTime[Notes.Count];
        for (var i = 0; i < Notes.Count; i++)
        {
            latestEnd[i] = i == 0 ? Notes[i].End : Math.Max(latestEnd[i - 1], Notes[i].End);
        }
    }

    internal EventScoreAsset ToAsset() => new()
    {
        DurationSeconds = DurationSeconds + OffsetSeconds, OffsetSeconds = OffsetSeconds, Division = division,
        Notes = [.. Notes], Channels = [.. NoteChannels], TrackNames = [.. Tracks.Select(t => t.Name)],
        Tempos = tempos, Meters = meters,
        Markers = [.. Markers.Select(m => new EventMarker(m.Time, m.Text, m.Track))]
    };

    public VideoTime OffsetSeconds { get; }
    public VideoTime DurationSeconds { get; }
    public IReadOnlyList<MidiTrack> Tracks { get; }
    public IReadOnlyList<NoteEvent> Notes { get; }
    public IReadOnlyList<int> NoteChannels { get; }
    public IReadOnlyList<MidiTempo> Tempos { get; }
    public IReadOnlyList<MidiMarker> Markers { get; }

    public IEnumerable<VideoTime> BeatTimes => clock.Grid(endTick, false).Select(item => item.Time);
    public IEnumerable<MidiBar> Bars => clock.Grid(endTick, true);

    public static async Task<MidiSource> LoadAsync(string path, VideoTime offsetSeconds = default, CancellationToken token = default)
    {
        var data = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        return await Task.Run(() => new MidiSource(new(data, token), offsetSeconds), token).ConfigureAwait(false);
    }

    public static MidiSource Parse(byte[] data, VideoTime offsetSeconds = default) =>
        new(new(data, CancellationToken.None), offsetSeconds);

    /// <summary>Return notes intersecting the half-open window, including notes sustained from before its start.</summary>
    public IReadOnlyList<NoteEvent> Query(VideoTime start, VideoTime end, int? track = null)
    {
        if (end <= start)
        {
            return [];
        }
        var first = UpperBound(latestEnd, start, static value => value);
        var notes = new List<NoteEvent>();
        for (var i = first; i < Notes.Count && Notes[i].Start < end; i++)
        {
            var note = Notes[i];
            if (note.End > start && (track is null || note.Track == track))
            {
                notes.Add(note);
            }
        }
        return notes;
    }

    public MidiPosition PositionAt(VideoTime seconds) => clock.PositionAt(seconds);

    private static int UpperBound<T>(IReadOnlyList<T> entries, double target, Func<T, double> selector)
    {
        var low = 0;
        var high = entries.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (selector(entries[middle]) <= target)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low;
    }
}
