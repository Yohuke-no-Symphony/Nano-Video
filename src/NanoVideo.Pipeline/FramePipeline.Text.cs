using System.Collections.Concurrent;
using System.Collections.Immutable;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly ConcurrentDictionary<(Guid Id, string Port, Guid Target), byte> textWarnings = new();

    private void TextWarning(Guid id, string key, Guid target, string label, Guid? script = null, Guid? owner = null)
    {
        if (textWarnings.TryAdd((id, key, target), 0))
        {
            ScriptLogged?.Invoke(new("Warning", LanguageCatalog.Format("TextTimingUnavailable", label),
                null, 0, 0, "", script, TimelineId: file.Document.TimelineId, EffectId: script is null ? id : null,
                ComponentId: script is null ? null : id, ObjectId: owner));
        }
    }

    private static ImmutableArray<TextTimingSnapshot> TextSources(TimelineSequence sequence, Guid id,
        double time, bool? byTrack, out bool valid)
    {
        // Explicit timing references can drive other layers even when the source track is hidden.
        foreach (var track in sequence.Tracks)
        {
            if (byTrack != false && track.Id == id && ComponentObjects.IsTextTrack(track))
            {
                valid = true;
                var active = track.Clips.Where(c => c.Start <= time && time < c.End && ComponentObjects.IsTextClip(c))
                    .OrderByDescending(c => c.Start).ToArray();
                // Match TopPicture's representative side during a crossfade while retaining both samples.
                if (active.Length == 2 && Array.Find(track.Transitions, cut => cut.RightId == active[0].Id &&
                    cut.LeftId == active[1].Id) is { } transition && time < active[0].Start + transition.Duration / 2)
                {
                    (active[0], active[1]) = (active[1], active[0]);
                }
                return [.. active.Select(c => TextTimingSnapshot.At(c, time - c.Start)).OfType<TextTimingSnapshot>()];
            }
            if (byTrack != true && Array.Find(track.Clips, c => c.Id == id) is { } source &&
                ComponentObjects.IsTextClip(source))
            {
                valid = true;
                return source.Start <= time && time < source.End &&
                    TextTimingSnapshot.At(source, time - source.Start) is { } text ? [text] : [];
            }
        }
        valid = false;
        return [];
    }

    private FrameContext EffectText(EffectInstance effect, FrameContext frame, TimelineSample sample)
    {
        const string KEY = "TextTiming";
        if (!effect.Bindings.TryGetValue(KEY, out var id))
        {
            return frame;
        }
        var sequence = (evaluating.Value?.Engine ?? engine).Sequence;
        var valid = false;
        foreach (var target in effect.Sources(KEY))
        {
            var snapshots = TextSources(sequence, target, sample.Seconds, null, out var found);
            valid |= found;
            if (!snapshots.IsEmpty)
            {
                return frame with { Text = snapshots[0] };
            }
        }
        if (!valid)
        {
            TextWarning(effect.Id, KEY, id, LanguageCatalog.Get("TextTimingSource"));
        }
        return frame with { Text = null };
    }

    private SKImage? TextMap(FrameContext frame, TimelineSample sample, EffectInstance effect,
        SKSizeI raster, int? selection = null)
    {
        if (frame.Text is not { Cues.IsEmpty: false } snapshot)
        {
            return null;
        }
        foreach (var row in sample.Tracks)
        {
            if (!row.PictureVisible || Array.Find(row.Clips, c => c.Clip.Id == snapshot.ClipId) is not { } clip ||
                clip.Clip.Text is not { } caption)
            {
                continue;
            }
            var local = effect.Stage is ComponentStage.Local or ComponentStage.ContentMaterial;
            var own = clip.Clip.Effects.Any(item => item.Id == effect.Id);
            var source = clip.Clip with { Text = fonts.Resolve(caption, file.Document.Resources) };
            var layer = sample.Layer(source, clip.LocalSeconds);
            SKMatrix? matrix = null;
            var opacity = 1f;
            if (!own || !local)
            {
                matrix = LayerPass.Matrix(LocalTransform(layer, clip.Transform), Size);
                opacity = (float)clip.Transform.Opacity;
            }
            if (!own)
            {
                // A timing binding alone does not supply a spatial input on a different layer.
                var supplied = programs.TryGetValue(effect.GraphId, out var graph) && graph.Nodes.Any(node =>
                    SourceResolver.InputKind(node) == AssetKind.Image && SourceResolver.Resolve(effect, node)
                        .Any(id => id == snapshot.ClipId || id == row.Track.Id));
                for (var track = row; track is not null; track = Array.Find(sample.Tracks,
                    t => t.Track.Id == track.Track.ParentId))
                {
                    var owner = track.Track.Effects.Any(item => item.Id == effect.Id);
                    if (owner && local || track.Transition?.Effect.Id == effect.Id)
                    {
                        supplied = true;
                        break;
                    }
                    matrix = LayerPass.Matrix(track.Transform, Size).PreConcat(matrix!.Value);
                    opacity *= (float)track.Transform.Opacity;
                    if (owner)
                    {
                        supplied = true;
                        break;
                    }
                }
                if (!supplied)
                {
                    return null;
                }
            }
            return opacity <= 0 ? null : TextPass.CueMap(raster, Size, ContentBounds(layer), layer.Text!, snapshot,
                ComponentMotion.Text(layer, clip.LocalSeconds, sample.Properties), fonts,
                ComponentMotion.Timing(layer, clip.LocalSeconds), matrix, opacity, own && local ? null : layer.Mask, selection);
        }
        return null;
    }
}
