using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal sealed class MusicSource(double duration)
{
    internal double Duration => duration;
    internal double Offset { get; private init; }
    internal MusicAudio? Audio { get; private init; }
    internal EventScore? Score { get; private init; }
    internal IReadOnlyList<int>? Channels { get; private init; }
    internal BeatMap? MidiBeats { get; private init; }

    internal static async Task<MusicSource> LoadAsync(string directory, string path, ProjectAsset asset,
        IEnumerable<MusicBinding> bindings, CancellationToken token)
    {
        if (asset.Kind == AssetKind.Midi)
        {
            var json = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);
            var midi = json ? null : await MidiSource.LoadAsync(path, token: token).ConfigureAwait(false);
            var score = midi == null ? await EventScore.LoadAsync(path, token).ConfigureAwait(false) : EventScore.FromMidi(midi);
            var beats = bindings.Any(binding => binding.Controller.BeatsFor(asset.Id) is null &&
                binding.Requests.Any(r => r.Output is MusicOutput.Beat or MusicOutput.BeatPhase or MusicOutput.Pulse));
            return new(score.DurationSeconds)
            {
                Score = score,
                Channels = midi?.NoteChannels,
                MidiBeats = beats ? MidiGrid(score, midi) : null
            };
        }

        var audio = bindings.Where(binding => binding.Requests.Any(r => r.NeedsAudio)).ToArray();
        var info = asset.Kind == AssetKind.Video || audio.Length == 0
            ? await MediaProbe.ReadAsync(path, token).ConfigureAwait(false) : null;
        var offset = info?.AudioOffsetSeconds ?? 0;
        if (audio.Length == 0 || info is { HasAudio: false })
        {
            return new(info!.DurationSeconds) { Offset = offset };
        }
        using var pcm = await new TimelineAnalysisStore(directory).OpenAsync(path, token).ConfigureAwait(false);
        var features = await MusicAudio.ReadAsync(pcm, asset.Id, offset, audio, token).ConfigureAwait(false);
        return new(info?.DurationSeconds ?? pcm.SampleCount / (double)AudioMix.SAMPLE_RATE)
        {
            Offset = offset,
            Audio = features
        };
    }

    internal static BeatMap MidiGrid(EventScore score, MidiSource? midi)
    {
        if (score.Bars.Length == 0 || score.PositionAt(0) is not { } first)
        {
            return BeatMap.Empty;
        }
        if (midi != null)
        {
            return new(first.Bpm, [.. midi.BeatTimes]);
        }
        var step = 60 / first.Bpm;
        var start = score.Bars[0];
        if (start < 0)
        {
            start += Math.Ceiling(-start / step) * step;
        }
        return BeatMap.Manual(first.Bpm, Math.Max(0, start), score.DurationSeconds);
    }
}
