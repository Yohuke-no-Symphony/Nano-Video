using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private TimelineSequence ReplaceContent(ProjectDocument document, Clip clip, McpEditArguments input)
    {
        var kind = ContentKind(input);
        var media = kind is ClipKind.Image or ClipKind.Video or ClipKind.Audio or ClipKind.Midi;
        if (input.Has("assetId") != media || input.Has("streams") && !media && kind != ClipKind.Composition ||
            (input.Has("graphId") || input.Has("generatorId")) != (kind == ClipKind.Effect) ||
            input.Has("graphId") && input.Has("generatorId") ||
            input.Has("compositionId") != (kind == ClipKind.Composition) ||
            input.Has("text") && kind != ClipKind.Text ||
            (input.Has("sourceInSeconds") || input.Has("speed")) && !media && kind != ClipKind.Composition)
        {
            throw McpInputs.Invalid("kind");
        }
        if (clip.Text is not null || clip.AssetId.HasValue)
        {
            new McpPropertyTarget(document, clip.Id, []).CheckUnbound(
                clip.Text is not null ? nameof(TextLayer.Content) : nameof(Clip.AssetId));
        }
        var source = NewClip(document, input, clip);
        var sequence = ClipComponents.ReplaceContent(document.Sequence, clip.Id, source.ComponentStack.Content,
            input.Flag("detachAudio"), call.Studio.CurrentComponents, source.SourceDuration, graphs: document.Graphs);
        if (input.Has("sourceInSeconds") || input.Has("speed"))
        {
            sequence = TimelineProperties.ChangeClip(sequence, clip.Id, updated =>
            {
                var start = input.Has("sourceInSeconds") ? source.SourceIn : updated.SourceIn;
                var speed = input.Has("speed") ? input.Number("speed") : updated.Speed;
                if (speed <= 0 || start < 0 || start >= source.SourceDuration)
                {
                    throw McpInputs.Invalid("sourceInSeconds");
                }
                return updated with
                {
                    SourceIn = start, Speed = speed, ExtendSource = start + updated.Duration * speed > source.SourceDuration
                };
            });
        }
        var actual = ClipComponents.GetClip(sequence, clip.Id);
        var disabled = actual.Effects.Where(item => item.MissingDependency).Select(item => item.Id)
            .Concat(actual.Components.Where(item => item.MissingDependency).Select(item => item.Id));
        results.Add(new
        {
            op = "content_replace", clipId = clip.Id, actual.Kind, actual.SourceIn, actual.Speed,
            actual.SourceDuration, actual.ExtendSource, missingDependencies = disabled.ToArray(), generatorId = actual.Generator?.Id,
            suspendedOverrideIds = actual.SuspendedOverrides?.Select(item => item.Edit.Id).ToArray() ?? [],
            suspendedGeneratorIds = actual.SuspendedGenerators?.Select(item => item.Id).ToArray() ?? []
        });
        return sequence;
    }

    private TimelineSequence EditSuspendedOverride(ProjectDocument document, Clip clip, McpEditArguments input, string op)
    {
        var id = input.Id("overrideId");
        var saved = clip.SuspendedOverrides?.SingleOrDefault(item => item.Edit.Id == id) ?? throw Missing("overrideId", id);
        if (op == "override_discard")
        {
            results.Add(new { op, clipId = clip.Id, overrideId = id });
            return ClipComponents.DiscardOverride(document.Sequence, clip.Id, id);
        }
        if (saved.IsInput)
        {
            throw new McpFailure("invalid_reference", "Use content_replace with the original compositionId to restore its inputs.",
                new { overrideId = id, saved.CompositionId });
        }
        var rebind = input.Has("objectId") || input.Has("field") || input.Has("instancePath");
        var address = saved.Edit.Address;
        if (rebind)
        {
            var path = input.Has("instancePath") ? McpPropertyTarget.ReadPath(input) : [clip.Id];
            if (path.Length == 0 || path[0] != clip.Id)
            {
                throw McpInputs.Invalid("instancePath");
            }
            address = new(new(input.Id("objectId"), McpPropertyRules.FieldKey(input.Text("field"))), path[1..]);
        }
        var studio = call.Studio;
        if (!rebind && saved.CompositionId != clip.CompositionId ||
            !studio.SuspendedTargets(document, clip).Any(field => field.Address == address &&
                StudioController.AcceptsOverride(document, field, saved.Edit)))
        {
            throw new McpFailure("invalid_reference", "Select an available compatible override target from get_clip.",
                new { clipId = clip.Id, overrideId = id });
        }
        var instancePath = new[] { clip.Id }.Concat(address.InstancePath).ToArray();
        var target = new McpPropertyTarget(document, address.Target.ObjectId, instancePath);
        target.CheckWritable();
        target.CheckUnbound(address.Target.Property);
        var sequence = ClipComponents.RestoreOverride(document.Sequence, clip.Id, id, rebind ? address : null);
        var instance = ClipComponents.GetClip(sequence, clip.Id);
        var context = CompositionProperties.Context(CompositionGraph.Resolve(document, instance), address);
        PropertyFrame.Validate(context.Sequence);
        results.Add(new { op, clipId = clip.Id, overrideId = id, address.Target.ObjectId, field = address.Target.Property, instancePath });
        return sequence;
    }

    private TimelineSequence ApplyTransition(ProjectDocument document, Track track, Clip clip, McpEditArguments input)
    {
        const string OP = "transition_apply";
        var graph = RequireGraph(document, input.Id("graphId"), GraphKind.Transition);
        var rate = document.FrameRate;
        var seconds = input.Time("time", rate, clip.Start, clip);
        var tolerance = input.Has("tolerance") ? input.Time("tolerance", rate) : VideoTime.FromFrames(1, rate);
        var duration = input.Has("duration") ? input.Time("duration", rate) : (double?)null;
        if (duration is <= 0)
        {
            throw McpInputs.Invalid("duration");
        }
        var boundary = ClipComponents.EdgeAt(clip, seconds, tolerance);
        var clips = track.Clips.OrderBy(c => c.Start).ToArray();
        var current = Array.IndexOf(clips, clip);
        var index = boundary switch
        {
            EffectRole.Entrance => current - 1,
            EffectRole.Exit => current,
            _ => -1
        };
        // Match timeline drops by allowing replacement anywhere in an existing two-clip transition.
        if (seconds >= clip.Start && seconds <= clip.End)
        {
            if (current > 0 && seconds <= clips[current - 1].End)
            {
                index = current - 1;
            }
            else if (current + 1 < clips.Length && seconds >= clips[current + 1].Start)
            {
                index = current;
            }
        }
        if (index >= 0 && index + 1 < clips.Length && clips[index].HasPicture && clips[index + 1].HasPicture &&
            clips[index].End >= clips[index + 1].Start - 1e-8)
        {
            var left = clips[index];
            var right = clips[index + 1];
            var prior = track.Transitions.FirstOrDefault(t => t.LeftId == left.Id && t.RightId == right.Id);
            var length = duration ?? prior?.Duration ?? Math.Min(document.Defaults.TransitionSeconds, Math.Min(left.Duration, right.Duration) / 2);
            var effect = prior?.Effect.GraphId == graph.Id ? prior.Effect : new EffectInstance(Guid.NewGuid(), graph.Id);
            var sequence = TimelineEdit.SetTransition(document.Sequence, left.Id, right.Id, length, effect, input.Flag("ripple"));
            var cut = sequence.Tracks.Single(t => t.Id == track.Id).Transitions
                .Single(t => t.LeftId == left.Id && t.RightId == right.Id);
            results.Add(new
            {
                op = OP, placement = "cut", transitionId = cut.Id, leftId = left.Id, rightId = right.Id,
                effectId = Register(input, cut.Effect.Id), cut.Duration
            });
            return sequence;
        }
        var edge = boundary ??
            throw new McpFailure("invalid_time", "Drop the transition on a visual clip boundary.", new { clipId = clip.Id });
        var updated = ClipComponents.SetEdge(document.Sequence, clip.Id, edge, graph.Id, duration);
        var applied = ClipComponents.GetClip(updated, clip.Id).Effects.Single(e => e.Role == edge);
        results.Add(new
        {
            op = OP, placement = edge == EffectRole.Entrance ? "entrance" : "exit", clipId = clip.Id,
            effectId = Register(input, applied.Id), applied.Duration
        });
        return updated;
    }
}
