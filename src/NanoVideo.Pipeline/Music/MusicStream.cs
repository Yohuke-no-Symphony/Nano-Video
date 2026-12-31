using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed class MusicStream
{
    private readonly MusicSource source;
    private readonly MusicController controller;
    private readonly BeatMap? beats;
    private readonly MusicNotes? notes;
    private readonly Dictionary<MusicRequest, Func<double, double>> readers = [];

    internal MusicStream(MusicSource source, MusicController controller, MusicRequest[] requests, CancellationToken token)
    {
        this.source = source;
        this.controller = controller;
        beats = controller.Beats ?? source.MidiBeats;
        if (source.Score is { } score && requests.Any(r => r.Output is MusicOutput.MidiGate or MusicOutput.MidiPitch
            or MusicOutput.MidiVelocity or MusicOutput.MidiChannel))
        {
            notes = new(score, source.Channels, controller, token);
        }
        foreach (var request in requests)
        {
            var output = request.Output;
            var basis = new MusicRequest(output, 0, 0);
            if (!readers.TryGetValue(basis, out var raw))
            {
                raw = request.NeedsAudio && source.Audio != null
                    ? source.Audio.Reader(output, controller)
                    : seconds => Read(output, seconds);
                readers.Add(basis, raw);
            }
            if (request != basis)
            {
                var duration = Math.Max(0, source.Duration - source.Offset);
                readers.Add(request, new MusicEnvelope(raw, duration, request, token).At);
            }
        }
    }

    internal double? Sample(MusicRequest request, VideoTime mediaSeconds)
    {
        if (mediaSeconds < 0 || mediaSeconds >= source.Duration || mediaSeconds < source.Offset)
        {
            return 0;
        }
        return readers.TryGetValue(request, out var read) ? read(mediaSeconds - source.Offset) : null;
    }

    private double Read(MusicOutput output, VideoTime seconds)
    {
        switch (output)
        {
            case MusicOutput.Beat:
                return beats?.BeatAt(seconds) ?? 0;
            case MusicOutput.BeatPhase:
                var beat = beats?.BeatAt(seconds) ?? 0;
                return beat - Math.Floor(beat);
            case MusicOutput.Pulse:
                if (beats is null)
                {
                    return 0;
                }
                var index = Array.BinarySearch(beats.Points, seconds);
                index = index < 0 ? ~index - 1 : index;
                return index < 0 ? 0 : Math.Max(0, 1 - (seconds - beats.Points[index]) / controller.PulseSeconds);
            case MusicOutput.Bpm:
                return controller.Beats?.Bpm ?? source.Score?.PositionAt(seconds)?.Bpm ?? 0;
            case MusicOutput.MidiBar:
            case MusicOutput.MidiBeat:
            case MusicOutput.MidiNumerator:
            case MusicOutput.MidiDenominator:
                var meter = source.Score?.PositionAt(seconds);
                return output switch
                {
                    MusicOutput.MidiBar => meter?.Bar ?? 0,
                    MusicOutput.MidiBeat => meter?.Beat ?? 0,
                    MusicOutput.MidiNumerator => meter?.Numerator ?? 0,
                    _ => meter?.Denominator ?? 0
                };
            default:
                var active = notes?.At(seconds) ?? -1;
                if (active < 0)
                {
                    return 0;
                }
                var note = source.Score!.Notes[active];
                return output switch
                {
                    MusicOutput.MidiGate => 1,
                    MusicOutput.MidiPitch => note.Pitch,
                    MusicOutput.MidiVelocity => note.Velocity,
                    MusicOutput.MidiChannel => source.Channels?[active] ?? 0,
                    _ => 0
                };
        }
    }
}
