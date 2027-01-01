using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal sealed class MusicSource(VideoTime duration)
{
    internal VideoTime Duration => duration;
    internal VideoTime Offset { get; private init; }
    internal MusicAudio? Audio { get; private init; }
    internal EventScore? Score { get; private init; }
    internal IReadOnlyList<int>? Channels { get; private init; }
    internal BeatMap? MidiBeats { get; private init; }

    internal static async Task<MusicSource> LoadAsync(string directory, string path, ProjectAsset asset,
        IEnumerable<MusicBinding> bindings, CancellationToken token, bool parallelSpectrum)
    {
        if (asset.Kind == AssetKind.Midi)
        {
            var score = await MediaImporter.OpenScoreAsync(directory, asset, path, token).ConfigureAwait(false);
            var beats = bindings.Any(binding => binding.Controller.BeatsFor(asset.Id) is null &&
                binding.Requests.Any(r => r.Output is MusicOutput.Beat or MusicOutput.BeatPhase or MusicOutput.Pulse));
            return new(score.DurationSeconds)
            {
                Score = score,
                Channels = score.Channels.Length == 0 ? null : score.Channels,
                MidiBeats = beats ? MidiGrid(score) : null
            };
        }

        var audio = bindings.Where(binding => binding.Requests.Any(r => r.NeedsAudio)).ToArray();
        var info = asset.Kind == AssetKind.Video || audio.Length == 0
            ? await MediaProbe.ReadAsync(path, token).ConfigureAwait(false) : null;
        var offset = info?.AudioOffsetSeconds ?? 0;
        if (audio.Length == 0 || info is { HasAudio: false } || asset.Kind == AssetKind.Video && asset.ImportSettings?.VideoAudio == false)
        {
            return new(info!.DurationSeconds) { Offset = offset };
        }
        using var pcm = await new TimelineAnalysisStore(directory, asset.ImportSettings).OpenAsync(path, token).ConfigureAwait(false);
        var features = await MusicAudio.ReadAsync(pcm, asset.Id, offset, audio, token, parallelSpectrum).ConfigureAwait(false);
        return new(info?.DurationSeconds ?? pcm.SampleCount / (double)AudioMix.SAMPLE_RATE)
        {
            Offset = offset,
            Audio = features
        };
    }

    internal static BeatMap MidiGrid(EventScore score)
    {
        if (score.Bars.Length == 0 || score.PositionAt(0) is not { } first)
        {
            return BeatMap.Empty;
        }
        return new(first.Bpm, [.. score.BeatTimes]);
    }
}
