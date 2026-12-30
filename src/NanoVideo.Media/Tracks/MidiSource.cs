using NanoVideo.Core.Frames;

namespace NanoVideo.Media;

/// <summary>Convert to project seconds using the full tempo map and preserve zero-based track indices from the file.</summary>
public sealed class MidiSource
{
    private readonly double[] latestEnd;
    private readonly int division;
    private readonly long endTick;
    private readonly (long Tick, int Numerator, int Denominator, int Number)[] meters;

    private MidiSource(MidiFile file, double offsetSeconds)
    {
        if (!double.IsFinite(offsetSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetSeconds));
        }
        OffsetSeconds = offsetSeconds;
        division = file.Division;
        endTick = file.EndTick;
        Tracks = file.Tracks.AsReadOnly();
        var tempos = new List<MidiTempo>();
        foreach (var (tick, speed) in file.Tempos)
        {
            var time = tempos.Count == 0 ? offsetSeconds : ToTime(tick, tempos[^1]);
            tempos.Add(new(tick, time, speed));
        }
        Tempos = tempos.AsReadOnly();
        DurationSeconds = TimeAt(endTick) - offsetSeconds;
        Markers = Array.AsReadOnly(file.Markers.OrderBy(marker => marker.Tick)
            .Select(marker => new MidiMarker(TimeAt(marker.Tick), marker.Text, marker.Track)).ToArray());
        var notes = new NoteEvent[file.Notes.Count];
        var channels = new int[notes.Length];
        var noteIndex = 0;
        foreach (var note in file.Notes.OrderBy(note => note.Start))
        {
            notes[noteIndex] = new(TimeAt(note.Start), TimeAt(note.End), note.Track, note.Pitch, note.Velocity / 127f);
            channels[noteIndex++] = note.Channel;
        }
        Notes = Array.AsReadOnly(notes);
        NoteChannels = Array.AsReadOnly(channels);

        latestEnd = new double[Notes.Count];
        for (var i = 0; i < Notes.Count; i++)
        {
            latestEnd[i] = i == 0 ? Notes[i].End : Math.Max(latestEnd[i - 1], Notes[i].End);
        }
        meters = new (long, int, int, int)[file.Meters.Count];
        var index = 0;
        foreach (var (tick, signature) in file.Meters)
        {
            var number = 1;
            if (index > 0)
            {
                var previous = meters[index - 1];
                var bars = (tick - previous.Tick) / BeatTicks(previous.Denominator) / previous.Numerator;
                number = checked(previous.Number + (int)Math.Ceiling(bars));
            }
            meters[index++] = (tick, signature.Numerator, signature.Denominator, number);
        }
    }

    public double OffsetSeconds { get; }
    public double DurationSeconds { get; }
    public IReadOnlyList<MidiTrack> Tracks { get; }
    public IReadOnlyList<NoteEvent> Notes { get; }
    public IReadOnlyList<int> NoteChannels { get; }
    public IReadOnlyList<MidiTempo> Tempos { get; }
    public IReadOnlyList<MidiMarker> Markers { get; }

    public IEnumerable<double> BeatTimes
    {
        get
        {
            for (var i = 0; i < meters.Length; i++)
            {
                var meter = meters[i];
                var end = i + 1 < meters.Length ? meters[i + 1].Tick : endTick;
                var step = BeatTicks(meter.Denominator);
                for (long beat = 0; meter.Tick + beat * step < end; beat++)
                {
                    yield return TimeAt(meter.Tick + beat * step);
                }
            }
        }
    }

    public IEnumerable<MidiBar> Bars
    {
        get
        {
            for (var i = 0; i < meters.Length; i++)
            {
                var meter = meters[i];
                var end = i + 1 < meters.Length ? meters[i + 1].Tick : endTick;
                var step = meter.Numerator * BeatTicks(meter.Denominator);
                for (var bar = 0; meter.Tick + bar * step < end; bar = checked(bar + 1))
                {
                    yield return new(TimeAt(meter.Tick + bar * step), checked(meter.Number + bar), meter.Numerator, meter.Denominator);
                }
            }
        }
    }

    public static async Task<MidiSource> LoadAsync(string path, double offsetSeconds = 0, CancellationToken token = default)
    {
        var data = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        return await Task.Run(() => new MidiSource(new(data, token), offsetSeconds), token).ConfigureAwait(false);
    }

    public static MidiSource Parse(byte[] data, double offsetSeconds = 0) =>
        new(new(data, CancellationToken.None), offsetSeconds);

    /// <summary>Return notes intersecting the half-open window, including notes sustained from before its start.</summary>
    public IReadOnlyList<NoteEvent> Query(double start, double end, int? track = null)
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

    public MidiPosition PositionAt(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        var tempo = Tempos[Math.Max(0, UpperBound(Tempos, seconds, static change => change.Time) - 1)];
        if (seconds < OffsetSeconds)
        {
            return new(0, 0, tempo.Bpm, meters[0].Numerator, meters[0].Denominator);
        }
        var tick = tempo.Tick + (seconds - tempo.Time) * division * 1000000d / tempo.MicrosecondsPerQuarter;
        // Converting seconds back to ticks can introduce rounding errors at integer boundaries.
        tick = Math.Abs(tick - Math.Round(tick)) < 1e-7 ? Math.Round(tick) : tick;
        var meter = meters[UpperBound(meters, tick, static change => change.Tick) - 1];
        var beats = checked((long)Math.Floor((tick - meter.Tick) / BeatTicks(meter.Denominator)));
        return new(checked(meter.Number + (int)(beats / meter.Numerator)), (int)(beats % meter.Numerator) + 1,
            tempo.Bpm, meter.Numerator, meter.Denominator);
    }

    private double BeatTicks(int denominator) => 4d * division / denominator;

    private double TimeAt(double tick) => ToTime(tick, Tempos[UpperBound(Tempos, tick, static tempo => tempo.Tick) - 1]);

    private double ToTime(double tick, MidiTempo tempo) =>
        tempo.Time + (tick - tempo.Tick) * tempo.MicrosecondsPerQuarter / (division * 1000000d);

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
