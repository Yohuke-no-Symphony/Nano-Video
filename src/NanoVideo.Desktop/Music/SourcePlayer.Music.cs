using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePlayer
{
    internal TimelineAudioSource? PreviewPcm => audio;
    internal BeatMap? MidiGrid { get; private init; }

    internal static async Task<SourcePlayer> OpenMusicAsync(ProjectFile file, ProjectAsset asset, CancellationToken token)
    {
        var path = AssetCatalog.Resolve(file, asset);
        if (asset.Kind == AssetKind.Midi)
        {
            var midi = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? null : await MidiSource.LoadAsync(path, token: token).ConfigureAwait(false);
            var score = midi == null ? await EventScore.LoadAsync(path, token).ConfigureAwait(false) : EventScore.FromMidi(midi);
            token.ThrowIfCancellationRequested();
            return new(file, asset, path, score.DurationSeconds, score: score)
            {
                MidiGrid = MusicSource.MidiGrid(score, midi)
            };
        }
        if (asset.Kind == AssetKind.Video && !(await MediaProbe.ReadAsync(path, token).ConfigureAwait(false)).HasAudio)
        {
            throw new InvalidDataException(UiLanguage.Get("SourceNoAudio"));
        }
        // 校正窗口的零点始终是音轨的第一个采样。画面相对音轨的延迟只在合成求值时换算。
        var pcm = await new TimelineAnalysisStore(file.DirectoryPath).OpenAsync(path, token).ConfigureAwait(false);
        return new(file, asset with { Kind = AssetKind.Audio }, path, pcm.SampleCount / (double)AudioMix.SAMPLE_RATE)
        {
            audio = pcm
        };
    }
}
