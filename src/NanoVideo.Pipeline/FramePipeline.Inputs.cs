using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<(Guid Effect, Guid Node), SampledSource> combined = [];

    private async Task LoadInputsAsync(AudioSourceCache cache, IReadOnlyDictionary<Guid, MediaInfo> metadata,
        IProgress<SpectrumProgress>? progress, CancellationToken token)
    {
        var document = file.Document;
        var required = new HashSet<Guid>();
        foreach (var effect in ProjectReferences.Effects(document.Sequence).Where(e => e.Enabled && programs.ContainsKey(e.GraphId)))
        {
            var program = programs[effect.GraphId];
            var dual = program.Nodes.Where(n => n.Kind == "DualSpectrum")
                .Select(n => program.InputNode(n, "audio")?.Id).OfType<Guid>().ToHashSet();
            foreach (var node in program.Nodes)
            {
                var kind = SourceResolver.InputKind(node);
                if (kind is not (AssetKind.Audio or AssetKind.Midi))
                {
                    continue;
                }
                token.ThrowIfCancellationRequested();
                var audio = kind == AssetKind.Audio;
                var ids = SourceResolver.Resolve(effect, node);
                if (!audio)
                {
                    foreach (var id in ids.Where(scores.ContainsKey))
                    {
                        if (!directScores.TryGetValue(effect.Id, out var inputs))
                        {
                            directScores.Add(effect.Id, inputs = []);
                        }
                        inputs.Add(id);
                    }
                }
                var selected = SourceResolver.Clips(document.Sequence, ids, kind.Value);
                // When combining direct assets with timeline clips, each asset uses its own clock starting at zero.
                var direct = ids.Length > 1 ? DirectClips(ids, audio).ToArray() : [];
                var clips = selected.Concat(direct).OrderBy(clip => clip.Start).ToArray();
                var combine = direct.Length > 0 || clips.Zip(clips.Skip(1)).Any(pair => pair.First.End > pair.Second.Start);
                var key = (effect.Id, node.Id);
                if (!audio)
                {
                    if (combine)
                    {
                        var inputs = clips.Where(c => c.AssetId is { } id && scores.ContainsKey(id))
                            .Select(c => (c, scores[c.AssetId!.Value]));
                        combined[key] = new(0, Notes: ScorePerformance.Merge(inputs));
                    }
                    continue;
                }
                if (combine || clips.Any(c => c.Kind == ClipKind.Composition))
                {
                    var sequence = new TimelineSequence
                    {
                        Tracks = clips.Select(c => new Track(Guid.NewGuid(), c.Name, TrackKind.Standard)
                        {
                            Clips = [c with { Volume = 1, Muted = false, FadeIn = 0, FadeOut = 0, Curves = [] }]
                        }).ToArray()
                    };
                    var snapshot = CompositionGraph.MixDocument(document with { Sequence = sequence });
                    var mix = await AudioMix.LoadAsync(snapshot, a => AssetCatalog.ResolvePlayback(file, a), token, cache, metadata, tracks)
                        .ConfigureAwait(false);
                    combined[key] = new(0, Mix: mix);
                    if (mix.HasAudio && dual.Contains(node.Id))
                    {
                        var start = clips[0].Start;
                        var duration = clips.Max(c => c.End) - start;
                        var spectrum = await DualWindowSpectrum.FromMixAsync(mix, start, duration, document.FrameRate,
                            progress, token).ConfigureAwait(false);
                        combined[key] = new(0, Mix: mix, Spectrum: spectrum, SpectrumStart: start);
                    }
                }
                else if (dual.Contains(node.Id))
                {
                    required.UnionWith(ids.Concat(clips.Select(c => c.AssetId).OfType<Guid>()).Where(tracks.ContainsKey));
                }
            }
        }
        foreach (var input in document.Assets.Where(a => required.Contains(a.Id)))
        {
            spectra[input.Id] = await DualWindowSpectrum.LoadCachedAsync(AssetCatalog.ResolvePlayback(file, input),
                document.FrameRate, Path.Combine(file.CacheProjectDirectory, "caches", "spectrum"), progress, token,
                input.ImportSettings, cache)
                .ConfigureAwait(false);
        }
    }

    private IEnumerable<Clip> DirectClips(Guid[] ids, bool audio)
    {
        foreach (var id in ids.Distinct())
        {
            if (audio && tracks.TryGetValue(id, out var track))
            {
                var kind = videos.ContainsKey(id) ? ClipKind.Video : ClipKind.Audio;
                yield return new(Guid.NewGuid(), "", kind, 0, track.DurationSeconds + AudioOffset(id)) { AssetId = id };
            }
            else if (!audio && scores.TryGetValue(id, out var score))
            {
                yield return new(Guid.NewGuid(), "", ClipKind.Midi, 0, score.Score.DurationSeconds) { AssetId = id };
            }
        }
    }

    private SampledSource Source(TimelineSample sample, EffectInstance effect, VisualNode node, bool audio)
    {
        SampledSource Read(Guid id, double seconds)
        {
            if (audio && tracks.TryGetValue(id, out var track))
            {
                return new(seconds - AudioOffset(id), track, Spectrum: spectra.GetValueOrDefault(id));
            }
            return !audio && scores.TryGetValue(id, out var score) ? new(seconds, Notes: score) : default;
        }

        var ids = SourceResolver.Resolve(effect, node);
        if (ids.Length == 0)
        {
            return default;
        }
        if (ids.Length == 1 && (tracks.ContainsKey(ids[0]) || scores.ContainsKey(ids[0])))
        {
            return Read(ids[0], sample.Seconds);
        }
        if (ids.Length > 1 && combined.TryGetValue((effect.Id, node.Id), out var direct) &&
            ids.Any(id => tracks.ContainsKey(id) || scores.ContainsKey(id)))
        {
            return direct with { Seconds = sample.Seconds };
        }
        foreach (var track in sample.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if ((!ids.Contains(track.Track.Id) && !ids.Contains(clip.Clip.Id)) ||
                    !SourceCompatibility.Accepts(audio ? AssetKind.Audio : AssetKind.Midi, clip.Clip))
                {
                    continue;
                }
                if (combined.TryGetValue((effect.Id, node.Id), out var source))
                {
                    return source with { Seconds = sample.Seconds };
                }
                if (clip.Clip.AssetId is { } id)
                {
                    return Read(id, clip.SourceSeconds);
                }
            }
        }
        return default;
    }
}
