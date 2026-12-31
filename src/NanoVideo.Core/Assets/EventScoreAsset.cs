using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Core.Assets;

/// <summary>Score notes use absolute seconds and normalized velocity. Tempo and meter changes use source MIDI ticks.</summary>
public sealed class EventScoreAsset : DataAsset
{
    public const string TYPE_ID = "NanoVideo.EventScore";

    public NoteEvent[] Notes { get; init; } = [];
    public int[] Channels { get; init; } = [];
    public string[] TrackNames { get; init; } = [];
    public string[] TrackKeys { get; init; } = [];
    public VideoTime DurationSeconds { get; init; }
    public VideoTime OffsetSeconds { get; init; }
    public int Division { get; init; } = 480;
    public int? BarCount { get; init; }
    public EventTempo[] Tempos { get; init; } = [new(0, 500000)];
    public EventMeter[] Meters { get; init; } = [new(0, 4, 4)];
    public EventMarker[] Markers { get; init; } = [];

    public void Validate()
    {
        if (!double.IsFinite(DurationSeconds) || DurationSeconds < 0 || !double.IsFinite(OffsetSeconds) ||
            Division <= 0 || BarCount < 0 || Meters is not [{ Tick: 0 }, ..] || Tempos is not [{ Tick: 0 }, ..] ||
            TrackNames is null || TrackKeys is null || Notes is null || Channels is null || Markers is null ||
            TrackKeys.Length != 0 && TrackKeys.Length != TrackNames.Length ||
            Channels.Length != 0 && Channels.Length != Notes.Length || Channels.Any(c => c is < 1 or > 16) ||
            TrackNames.Any(t => t is null) || TrackKeys.Any(t => t is null) ||
            Tempos.Any(t => t is null || !double.IsFinite(t.MicrosecondsPerQuarter) || t.MicrosecondsPerQuarter <= 0) ||
            Meters.Any(m => m is null || m.Numerator <= 0 || m.Denominator <= 0) ||
            !Increasing(Tempos.Select(t => t.Tick)) || !Increasing(Meters.Select(m => m.Tick)) ||
            Markers.Any(m => m is null || !double.IsFinite(m.Time) || m.Text is null || (uint)m.Track >= TrackNames.Length))
        {
            throw new InvalidDataException(LanguageCatalog.Get("EventScoreInvalidTiming"));
        }
        for (var index = 0; index < Notes.Length; index++)
        {
            var note = Notes[index];
            if (note is null || !double.IsFinite(note.Start) || !double.IsFinite(note.End) || note.Start < 0 ||
                note.End < note.Start || note.End > DurationSeconds || (uint)note.Track >= TrackNames.Length ||
                note.Pitch is < 0 or > 127 || !float.IsFinite(note.Velocity) || note.Velocity is < 0 or > 1)
            {
                throw new InvalidDataException(LanguageCatalog.Format("EventScoreInvalidNote", index + 1, note?.Start ?? 0));
            }
        }

        static bool Increasing(IEnumerable<long> ticks)
        {
            var last = -1L;
            foreach (var tick in ticks)
            {
                if (tick <= last)
                {
                    return false;
                }
                last = tick;
            }
            return true;
        }
    }
}
