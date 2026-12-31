using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditTimeline(ProjectDocument document, McpEditArguments input, string op)
    {
        var sequence = document.Sequence;
        var rate = document.FrameRate;
        Track Row(Guid id) => sequence.Tracks.FirstOrDefault(t => t.Id == id) ?? throw Missing("trackId", id);
        void Writable(Track track)
        {
            if (sequence.Hierarchy(track).FirstOrDefault(t => t.Locked) is { } locked)
            {
                throw new McpFailure("track_locked", UiLanguage.Get("SequenceTrackLocked"), new { trackId = locked.Id });
            }
        }
        switch (op)
        {
            case "track_add":
            {
                var track = new Track(Guid.NewGuid(), input.Text("name"),
                    input.Has("kind") ? input.Kind<TrackKind>("kind") : TrackKind.Standard)
                {
                    ParentId = input.MaybeId("parentId")
                };
                Writable(track);
                sequence = TimelineProperties.AddTrack(sequence, track);
                if (input.Has("index"))
                {
                    sequence = MoveTrack(track, track.ParentId);
                }
                results.Add(new { op, trackId = Register(input, track.Id) });
                break;
            }
            case "track_update":
            {
                var row = Row(input.Id("trackId"));
                if (row.Kind != TrackKind.Standard && input.Has("syncLock"))
                {
                    throw McpInputs.Invalid("syncLock");
                }
                if (input.Has("volume"))
                {
                    new McpPropertyTarget(document, row.Id, []).CheckUnbound(nameof(Track.Volume));
                }
                sequence = TimelineProperties.ChangeTrack(sequence, row.Id, t => t with
                {
                    Name = input.Optional("name") ?? t.Name,
                    Muted = input.Flag("muted", t.Muted),
                    Solo = input.Flag("solo", t.Solo),
                    Locked = input.Flag("locked", t.Locked),
                    SyncLock = input.Flag("syncLock", t.SyncLock),
                    Visible = input.Flag("visible", t.Visible),
                    Volume = input.Has("volume") ? input.Number("volume") : t.Volume,
                    RenderQueue = !input.Has("renderQueue") ? t.RenderQueue :
                        input.Get("renderQueue").ValueKind == JsonValueKind.Null ? null : input.Integer("renderQueue")
                });
                results.Add(new { op, trackId = row.Id });
                break;
            }
            case "track_move":
            {
                var row = Row(input.Id("trackId"));
                Writable(row);
                sequence = MoveTrack(row, input.Has("parentId") ? input.MaybeId("parentId") : row.ParentId);
                affected.Add(row.Id);
                results.Add(new { op, trackId = row.Id });
                break;
            }
            case "track_remove":
            {
                var row = Row(input.Id("trackId"));
                Writable(row);
                if (row.Clips.Length > 0 || row.Components.Length > 0 || row.Effects.Length > 0 ||
                    sequence.Tracks.Any(t => t.ParentId == row.Id))
                {
                    throw new McpFailure("track_not_empty", "Remove the listed contents before removing this track.",
                        new { trackId = row.Id, clipIds = row.Clips.Select(c => c.Id), effectIds = row.Effects.Select(e => e.Id),
                            componentIds = row.Components.Select(c => c.Id),
                            children = sequence.Tracks.Where(t => t.ParentId == row.Id).Select(t => t.Id) });
                }
                sequence = TimelineProperties.RemoveTrack(sequence, row.Id);
                results.Add(new { op, trackId = row.Id });
                break;
            }
            case "timeline_configure":
                return Configure(document, input);
            case "clip_empty_add":
            case "clip_insert":
            {
                var track = Row(input.Id("trackId"));
                Writable(track);
                var clip = NewClip(document, input);
                var placement = input.Has("placement") ? input.Kind<SourcePlacement>("placement") : SourcePlacement.Place;
                sequence = TimelineEdit.PlaceSource(sequence, track.Id, clip, placement, rate);
                var actual = sequence.Tracks.Single(t => t.Id == track.Id).Clips.Single(c => c.Id == clip.Id);
                results.Add(new { op, clipId = Register(input, clip.Id), actual.Start, actual.Duration, actual.SourceIn,
                    generatorId = actual.Generator?.Id });
                break;
            }
            case "mask_set":
            case "content_replace":
            case "generator_discard":
            case "override_restore":
            case "override_discard":
            case "transition_apply":
            {
                var id = input.Id("clipId");
                var row = sequence.Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == id)) ?? throw Missing("clipId", id);
                Writable(row);
                var clip = row.Clips.Single(c => c.Id == id);
                if (op == "mask_set")
                {
                    if (input.Has("inverted"))
                    {
                        new McpPropertyTarget(document, id, []).CheckUnbound("Inverted");
                    }
                    var enabled = input.Flag("enabled");
                    if (!enabled && (input.Has("kind") || input.Has("inverted")))
                    {
                        throw McpInputs.Invalid("enabled");
                    }
                    sequence = TimelineProperties.ChangeClip(sequence, id, c =>
                    {
                        var updated = LayerClips.SetMask(document, c, enabled,
                            input.Has("kind") ? input.Kind<VectorKind>("kind") : null,
                            input.Has("inverted") ? input.Flag("inverted") : null);
                        return updated.Mask is { Disabled: true } mask
                            ? updated with { Mask = mask with { Disabled = false } } : updated;
                    });
                    results.Add(new { op, clipId = id, enabled });
                    break;
                }
                if (op == "generator_discard")
                {
                    var generatorId = input.Id("generatorId");
                    sequence = ClipComponents.DiscardGenerator(sequence, id, generatorId);
                    results.Add(new { op, clipId = id, generatorId });
                    break;
                }
                sequence = op switch
                {
                    "content_replace" => ReplaceContent(document, clip, input),
                    "transition_apply" => ApplyTransition(document, row, clip, input),
                    _ => EditSuspendedOverride(document, clip, input, op)
                };
                break;
            }
            case "clip_move":
            case "clip_trim":
            case "clip_split":
            case "clip_delete":
            case "text_set":
            {
                var id = input.Id("clipId");
                var row = sequence.Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == id)) ?? throw Missing("clipId", id);
                Writable(row);
                var clip = row.Clips.Single(c => c.Id == id);
                var ripple = input.Flag("ripple");
                var overwrite = input.Flag("overwrite");
                if (op == "clip_delete")
                {
                    sequence = TimelineEdit.Delete(sequence, [id], ripple);
                    results.Add(new { op, clipId = id });
                    break;
                }
                if (op == "clip_split")
                {
                    var seconds = input.Time("time", rate, clip.Start, clip);
                    var split = TimelineEdit.Split(sequence, id, seconds);
                    var ids = row.Clips.Select(c => c.Id).ToHashSet();
                    var createdClip = split.Tracks.Single(t => t.Id == row.Id).Clips.Single(c => !ids.Contains(c.Id));
                    results.Add(new { op, clipId = id, rightId = Register(input, createdClip.Id), time = createdClip.Start });
                    sequence = split;
                    break;
                }
                if (op == "text_set")
                {
                    if (clip.Text is not { } text)
                    {
                        throw new McpFailure("invalid_reference", "Select a text clip.", new { clipId = id });
                    }
                    new McpPropertyTarget(document, id, []).CheckUnbound(nameof(TextLayer.Content));
                    var value = input.String("text");
                    if (text.Content != value)
                    {
                        sequence = TimelineProperties.ChangeClip(sequence, id, c => c with { Text = TextStyles.Replace(text, value) });
                    }
                }
                else if (op == "clip_move")
                {
                    var track = Row(input.MaybeId("trackId") ?? row.Id);
                    Writable(track);
                    sequence = TimelineEdit.Move(sequence, id, track.Id, input.Time("start", rate), ripple, overwrite);
                }
                else
                {
                    var start = input.Has("start") ? input.Time("start", rate, clip.Start, clip) : clip.Start;
                    sequence = TimelineEdit.Resize(sequence, id, start, input.Time("duration", rate), input.Flag("stretch"),
                        ripple, overwrite);
                }
                var result = sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id);
                results.Add(new { op, clipId = id, result.Start, result.Duration, result.SourceIn, result.Speed });
                break;
            }
            case "marker_set":
            {
                var current = input.MaybeId("markerId") is { } id
                    ? sequence.Markers.SingleOrDefault(m => m.Id == id) ?? throw Missing("markerId", id) : null;
                var marker = new TimelineMarker(current?.Id ?? Guid.NewGuid(), input.Optional("name") ?? current?.Name ??
                    throw McpInputs.Invalid("name"), input.Has("start") ? input.Time("start", rate) :
                        current?.Start ?? throw McpInputs.Invalid("start"),
                    input.Has("kind") ? input.Kind<MarkerKind>("kind") : current?.Kind ?? MarkerKind.Point)
                {
                    Duration = input.Has("duration") ? input.Time("duration", rate) : current?.Duration ?? 0,
                    Color = input.Has("color") ? input.Get("color").GetUInt32() : current?.Color ?? 0xFF73D8C1
                };
                sequence = TimelineProperties.SetMarker(sequence, marker);
                if (input.Has("alignment"))
                {
                    var alignment = input.Flag("alignment");
                    if (alignment || sequence.AlignmentMarkerId == marker.Id)
                    {
                        sequence = TimelineProperties.SetAlignmentMarker(sequence, alignment ? marker.Id : null);
                    }
                }
                results.Add(new { op, markerId = Register(input, marker.Id), marker.Start, marker.Duration,
                    alignment = sequence.AlignmentMarkerId == marker.Id });
                break;
            }
            case "marker_remove":
            {
                var id = input.Id("markerId");
                sequence = TimelineProperties.RemoveMarker(sequence, id);
                results.Add(new { op, markerId = id });
                break;
            }
            case "transition_set":
            case "transition_remove":
            {
                var left = input.Id("leftId");
                var right = input.Id("rightId");
                var track = sequence.Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == left)) ?? throw Missing("leftId", left);
                Writable(track);
                var prior = track.Transitions.SingleOrDefault(t => t.LeftId == left && t.RightId == right);
                var remove = op == "transition_remove";
                if (remove && prior is null || input.Has("transitionId") && input.Id("transitionId") != prior?.Id)
                {
                    throw new McpFailure("invalid_reference", "The specified transition does not exist at this cut.");
                }
                var duration = remove ? 0 : input.Time("duration", rate);
                if (!remove && duration <= 0)
                {
                    throw McpInputs.Invalid("duration");
                }
                var graphId = remove ? prior!.Effect.GraphId : input.MaybeId("graphId") ?? prior?.Effect.GraphId ??
                    throw McpInputs.Invalid("graphId");
                if (!remove)
                {
                    RequireGraph(document, graphId, GraphKind.Transition);
                }
                var effect = prior?.Effect.GraphId == graphId ? prior.Effect : new EffectInstance(Guid.NewGuid(), graphId);
                sequence = TimelineEdit.SetTransition(sequence, left, right, duration, effect, input.Flag("ripple"));
                var transition = remove ? prior! : sequence.Tracks.Single(t => t.Id == track.Id).Transitions
                    .Single(t => t.LeftId == left && t.RightId == right);
                results.Add(new { op, transitionId = Register(input, transition.Id), effectId = effect.Id, duration });
                break;
            }
            default:
                throw McpInputs.Invalid("op");
        }
        return document with { Sequence = sequence };

        TimelineSequence MoveTrack(Track track, Guid? parentId)
        {
            if (parentId is { } parent)
            {
                Writable(Row(parent));
            }
            var at = input.Integer("index");
            if (at < 0 || at > sequence.Tracks.Count(t => t.ParentId == parentId && t.Id != track.Id))
            {
                throw McpInputs.Invalid("index");
            }
            return TimelineEdit.MoveTrack(sequence, track.Id, parentId, at);
        }
    }

    private ProjectDocument Configure(ProjectDocument document, McpEditArguments input)
    {
        var rate = document.FrameRate;
        if (input.Has("frameRate"))
        {
            var change = input.Object("frameRate");
            rate = new(change.Integer("numerator"), change.Has("denominator") ? change.Integer("denominator") : 1);
        }
        var width = input.Has("width") ? input.Integer("width") : document.Width;
        var height = input.Has("height") ? input.Integer("height") : document.Height;
        if (width <= 0 || height <= 0 || width % 2 != 0 || height % 2 != 0)
        {
            throw McpInputs.Invalid("width/height");
        }
        var range = document.Range;
        if (input.Has("range"))
        {
            var update = input.Object("range");
            range = new(update.Has("start") ? update.Time("start", rate) : range.Start,
                !update.Has("end") ? range.End : update.Get("end").ValueKind == JsonValueKind.Null ? null : update.Time("end", rate),
                update.Flag("restartAnimation", range.RestartAnimation));
            _ = range.Duration(new TimelineEngine(document.Sequence).Duration);
        }
        affected.Add(document.TimelineId);
        results.Add(new { op = "timeline_configure", document.TimelineId, width, height, frameRate = rate, range });
        return document with { Width = width, Height = height, FrameRate = rate, Range = range };
    }

    private static ClipKind ContentKind(McpEditArguments input) => input.Text("kind").ToLowerInvariant() switch
    {
        "movie" => ClipKind.Video,
        "generator" => ClipKind.Effect,
        _ => input.Kind<ClipKind>("kind")
    };

    private Clip NewClip(ProjectDocument document, McpEditArguments input, Clip? replace = null)
    {
        var start = replace?.Start ?? input.Time("start", document.FrameRate);
        var duration = input.Has("duration") ? input.Time("duration", document.FrameRate) : replace?.Duration;
        var name = input.Optional("name");
        var sourceIn = input.Has("sourceInSeconds") ? input.Number("sourceInSeconds") : 0;
        if (input.MaybeId("assetId") is { } id)
        {
            var asset = document.Assets.Single(a => a.Id == id);
            var info = probes[id];
            var streams = input.Has("streams") ? input.Kind<SourceStreams>("streams") : SourceStreams.All;
            var speed = input.Has("speed") ? input.Number("speed") : 1;
            var length = duration ?? (info.Duration - sourceIn) / speed;
            double? available = asset.Kind == AssetKind.Image ? null : info.Duration;
            var end = sourceIn + length * speed;
            var selected = new SourceSelection(id, sourceIn,
                replace is not null && available.HasValue ? Math.Min(end, available.Value) : end, streams);
            if (!selected.Accepts(asset, available) || streams == SourceStreams.AudioOnly && !info.HasAudio ||
                asset.Kind == AssetKind.Image && (sourceIn != 0 || speed != 1))
            {
                throw new McpFailure("invalid_reference", "The source range or stream is unavailable.", new { assetId = id });
            }
            var media = asset.Kind switch
            {
                AssetKind.Video when streams == SourceStreams.AudioOnly => ClipKind.Audio,
                AssetKind.Video => ClipKind.Video,
                AssetKind.Audio => ClipKind.Audio,
                AssetKind.Midi => ClipKind.Midi,
                AssetKind.Image => ClipKind.Image,
                _ => throw McpInputs.Invalid("assetId")
            };
            if (input.Has("kind") && ContentKind(input) != media)
            {
                throw McpInputs.Invalid("kind");
            }
            return new(Guid.NewGuid(), name ?? asset.Name, media, start, length)
            {
                AssetId = id, IncludeAudio = info.HasAudio && streams != SourceStreams.VideoOnly,
                SourceIn = sourceIn, Speed = speed, SourceDuration = available
            };
        }
        var kind = input.Text("op") == "clip_empty_add" ? ClipKind.Empty : ContentKind(input);
        if (kind == ClipKind.Composition)
        {
            var source = input.Id("compositionId");
            var line = document.Timelines.SingleOrDefault(t => t.Id == source) ?? throw Missing("compositionId", source);
            var end = line.Range.Duration(new TimelineEngine(line.Sequence).Duration);
            var speed = input.Has("speed") ? input.Number("speed") : 1;
            var streams = input.Has("streams") ? input.Kind<SourceStreams>("streams") : SourceStreams.All;
            if (speed <= 0 || sourceIn < 0 || sourceIn >= end || streams == SourceStreams.AudioOnly)
            {
                throw new McpFailure("invalid_reference", "Invalid source range, speed or stream for this timeline.",
                    new { compositionId = source });
            }
            return new(Guid.NewGuid(), name ?? line.Name, kind, start, duration ?? (end - sourceIn) / speed)
            {
                CompositionId = line.Id, SourceIn = sourceIn, SourceDuration = end, Speed = speed,
                IncludeAudio = streams != SourceStreams.VideoOnly
            };
        }
        var span = duration ?? throw McpInputs.Invalid("duration");
        if (kind == ClipKind.Effect)
        {
            var restored = input.MaybeId("generatorId") is { } savedId
                ? replace?.SuspendedGenerators?.SingleOrDefault(item => item.Id == savedId) ?? throw Missing("generatorId", savedId)
                : null;
            var generator = RequireGraph(document, restored?.GraphId ?? input.Id("graphId"), GraphKind.Generator);
            return new(Guid.NewGuid(), name ?? generator.Name, kind, start, span)
            {
                Generator = restored ?? LayerEffectApplication.Create(document, generator)
            };
        }
        var label = name ?? UiLanguage.Get(kind switch
        {
            ClipKind.Text => "LayerText",
            ClipKind.Shape => "LayerShape",
            ClipKind.Adjustment => "LayerAdjustment",
            ClipKind.Empty => "LayerEmpty",
            _ => throw McpInputs.Invalid("kind")
        });
        var layer = LayerClips.Create(document, kind, label, start, span, input.Has("text") ? input.String("text") : null);
        return kind == ClipKind.Text && replace?.Text is { } text && !input.Has("text")
            ? layer with { Text = text } : layer;
    }

    private static GraphAsset RequireGraph(ProjectDocument document, Guid id, GraphKind kind) =>
        document.Graphs.Concat(GraphPresets.All).FirstOrDefault(graph => graph.Id == id && graph.Kind == kind && graph.HasTimelineOutput)
            ?? throw Missing("graphId", id);
}
