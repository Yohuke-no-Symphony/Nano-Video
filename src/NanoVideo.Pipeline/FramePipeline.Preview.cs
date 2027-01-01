using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    internal const int PREVIEW_BATCH = 3;
    // Prime one batch. Retain the current inspector results plus both batches during full playback.
    internal const int PREVIEW_LEAD = 2 * PREVIEW_BATCH;
    private readonly PreviewResults<CompositionFrameResults> recordedInstances = new(frame => frame.Seconds);
    private volatile FramePreview? preview;
    private FramePropertySet? propertySet;
    private readonly AsyncLocal<FramePreview?> evaluating = new();
    private volatile CompositionFrameResults? completed;

    internal FramePreview? PreviewRevision => preview;

    internal bool HasPropertyResults => (preview?.Engine ?? engine).HasDrivers || componentWorker is not null ||
        compositions.Count > 0;

    internal (FramePropertySet? Inputs, CompositionFrameResults? Instances) PropertySourcesAt(VideoTime seconds)
    {
        var snapshot = preview;
        var inputs = snapshot is null ? propertySet : snapshot.Properties;
        var instances = compositions.Count > 0 ? InstancesAt(snapshot, seconds) : null;
        return (inputs, instances?.Children?.Count > 0 ? instances : null);
    }

    private void PublishInstances(CompositionFrameResults frame)
    {
        if (!lifetime.IsClosing && ReferenceEquals(preview, frame.Preview))
        {
            if (RecordingPreview)
            {
                recordedInstances.Remember(frame);
            }
            else
            {
                recordedInstances.Clear();
            }
            completed = frame;
        }
    }

    private CompositionFrameResults? InstancesAt(FramePreview? snapshot, double seconds)
    {
        var frame = completed;
        if (frame is not null && Math.Abs(frame.Seconds - seconds) > 1e-8)
        {
            frame = recordedInstances.Find(seconds);
        }
        return !lifetime.IsClosing && frame is not null && ReferenceEquals(frame.Preview, snapshot) &&
            Math.Abs(frame.Seconds - seconds) <= 1e-8 ? frame : null;
    }

    internal PropertyResult? InstanceResult(TimelineSequence sequence, double seconds, Guid clipId, CompositionAddress address)
    {
        var snapshot = preview;
        if (!ReferenceEquals((snapshot?.Authored ?? authored).Sequence, sequence) ||
            InstancesAt(snapshot, seconds) is not { } frame)
        {
            return null;
        }
        var current = frame.Children?.GetValueOrDefault(clipId);
        foreach (var nested in address.InstancePath)
        {
            current = current?.Children?.GetValueOrDefault(nested);
        }
        return current?.Drivers?.GetValueOrDefault(address.Target);
    }

    // Catalog-only changes can keep the displayed frame, queued frames and audio clock intact.
    internal bool CanKeepPreview(ProjectDocument next) =>
        !lifetime.IsClosing && preview is not { Draft: true } && !scriptUsesDirectory && SameResources(next, keepFrame: true);

    private static bool UnusedChanges(ProjectDocument current, ProjectDocument next)
    {
        if (current.Resources != next.Resources &&
            !current.Resources.Where(AssetDatabase.IsScriptInput).SequenceEqual(next.Resources.Where(AssetDatabase.IsScriptInput)))
        {
            return false;
        }
        HashSet<Guid> changed = [];
        Collect(current.Assets, next.Assets, item => item.Id);
        Collect(current.Resources, next.Resources, item => item.Id);
        Collect(current.Graphs, next.Graphs, item => item.Id);
        if (changed.Count == 0)
        {
            return true;
        }
        // The timeline refers to the source even when playback uses a generated main output.
        foreach (var asset in current.Assets.Concat(next.Assets))
        {
            if (asset.Origin is { Main: true } origin && changed.Contains(asset.Id))
            {
                changed.Add(origin.ParentId);
            }
        }
        var active = new TimelineDocument(next.TimelineId, next.TimelineName, "", next.Width, next.Height, next.FrameRate)
        {
            Sequence = next.Sequence
        };
        var timelines = next.Timelines.Where(item => item.Id != next.TimelineId).Prepend(active);
        if (timelines.SelectMany(AssetDatabase.TimelineUsages).Any(usage => changed.Contains(usage.AssetId)) ||
            next.Graph?.Nodes.Any(node => changed.Contains(node.AssetId ?? Guid.Empty) ||
                changed.Contains(node.GraphId ?? Guid.Empty) || changed.Contains(node.MaterialId ?? Guid.Empty)) == true)
        {
            return false;
        }
        var owners = next.Resources.Select(item => item.Id).Concat(next.Graphs.Select(item => item.Id))
            .Concat(next.Scripts.Where(item => !item.IsEditorOnly).Select(item => item.Id));
        // References inside the edit (e.g. a new style and its imported font) do not make it reachable.
        return !owners.Any(id => !changed.Contains(id) && AssetDatabase.Dependencies(next, id).Any(changed.Contains));

        void Collect<T>(T[] before, T[] after, Func<T, Guid> key) where T : class
        {
            if (before == after || before.SequenceEqual(after))
            {
                return;
            }
            var previous = before.ToDictionary(key);
            foreach (var item in after)
            {
                var id = key(item);
                if (!previous.Remove(id, out var old) || !item.Equals(old))
                {
                    changed.Add(id);
                }
            }
            changed.UnionWith(previous.Keys);
        }
    }

    public bool TryUpdateVisuals(ProjectDocument next, bool draft = false)
    {
        try
        {
            using var lease = lifetime.Enter(default);
            // Scripts can read unsaved timelines, graphs and references. Existing workers and simulation history belong to the entire catalog.
            if (scriptUsesDirectory && (authored.Sequence != next.Sequence ||
                !authored.Timelines.SequenceEqual(next.Timelines) || !authored.Graphs.SequenceEqual(next.Graphs)))
            {
                return false;
            }
            if (!SameResources(next) || !TrySnapshot(next, draft, out var snapshot))
            {
                return false;
            }
            preview = snapshot;
            completed = null;
            recordedInstances.Clear();
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private bool TrySnapshot(ProjectDocument next, bool draft, out FramePreview snapshot)
    {
        snapshot = null!;
        var loaded = file.Document;
        var original = next;
        var before = BlackboardResolver.Apply(authored).Sequence;
        var after = BlackboardResolver.Apply(next);
        next = LayerEffectRuntime.Expand(after);
        if (!CanReuseMusic(loaded.Sequence, next.Sequence) ||
            Mix.HasAudio && before.Blackboard.Bindings != after.Sequence.Blackboard.Bindings &&
            !before.Blackboard.Bindings.Where(AffectsVolume).SequenceEqual(after.Sequence.Blackboard.Bindings.Where(AffectsVolume)))
        {
            return false;
        }
        if (before.Tracks.Length != after.Sequence.Tracks.Length ||
            before.Tracks.Zip(after.Sequence.Tracks).Any(p => !CanReuseTrack(p.First, p.Second, draft)))
        {
            return false;
        }
        var updated = next.Sequence == loaded.Sequence ? engine : new TimelineEngine(next.Sequence);
        if (!draft && updated.Duration != SourceDuration)
        {
            return false;
        }

        var resolved = programs;
        if (!loaded.Graphs.SequenceEqual(next.Graphs))
        {
            resolved = new(programs);
            foreach (var asset in next.Graphs.Where(g => programs.ContainsKey(g.Id)))
            {
                resolved[asset.Id] = EffectProgramCache.Resolve(modules, asset, next.Graphs);
            }
        }
        Dictionary<FramePipeline, FramePreview>? children = null;
        if (compositions.Count > 0)
        {
            children = [];
            foreach (var clip in next.Sequence.Tracks.SelectMany(t => t.Clips).Where(c => c.Kind == ClipKind.Composition))
            {
                var child = compositions[clip.Id];
                if (children.TryGetValue(child, out var shared))
                {
                    // A new public input needs independent sessions for clips that previously shared a definition.
                    if (shared.Engine.Sequence.Blackboard.Variables.Length != 0)
                    {
                        return false;
                    }
                    continue;
                }
                var document = CompositionGraph.Resolve(next, clip);
                if (!child.SameResources(document) || !child.TrySnapshot(document, draft, out var nested))
                {
                    return false;
                }
                children.Add(child, nested);
            }
        }
        snapshot = new(updated, next.Sequence.Markers,
            updated.HasDrivers || ProjectReferences.Components(next.Sequence).Any()
                ? new FramePropertySet(next, materials, materialPasses, MusicAt, updated) : null, resolved, children, original, draft);
        return true;
    }

    internal FramePropertySet PropertyInputs(ProjectDocument document)
    {
        var snapshot = preview;
        var current = snapshot == null ? propertySet : snapshot.Properties;
        var original = snapshot?.Authored ?? authored;
        if (current != null && original.Graphs == document.Graphs && original.Resources == document.Resources &&
            (current.Sequence == document.Sequence || original.Sequence == document.Sequence))
        {
            return current;
        }
        var expanded = document.Sequence == file.Document.Sequence ? document : LayerEffectRuntime.Expand(BlackboardResolver.Apply(document));
        return new(expanded, materials, materialPasses, MusicAt);
    }

    private bool SameResources(ProjectDocument next, bool keepFrame = false)
    {
        // Visual edits must compare against the original loaded resources, even after a new unused asset
        // appeared in an intermediate preview. Its first binding needs fresh decoders, fonts or materials.
        var loaded = keepFrame ? preview?.Authored ?? authored : authored;
        if (keepFrame && (loaded.Sequence != next.Sequence || !loaded.Timelines.SequenceEqual(next.Timelines)))
        {
            return false;
        }
        // Saving regenerates the index. Check each precomposition against the timeline it references.
        var indexed = loaded with
        {
            Sequence = next.Sequence, Timelines = next.Timelines, TimelineFiles = next.TimelineFiles,
            Folders = next.Folders, AssetFolderIds = next.AssetFolderIds, ScriptFolderIds = next.ScriptFolderIds,
            Resources = next.Resources,
            GraphFiles = next.GraphFiles, Assets = next.Assets, Scripts = next.Scripts, Graphs = next.Graphs
        };
        if (indexed != next || !loaded.Scripts.SequenceEqual(next.Scripts))
        {
            return false;
        }
        if (scriptUsesDirectory)
        {
            return loaded.Folders == next.Folders && loaded.AssetFolderIds == next.AssetFolderIds &&
                loaded.ScriptFolderIds == next.ScriptFolderIds && loaded.Resources == next.Resources &&
                loaded.Assets.SequenceEqual(next.Assets) && loaded.Graphs.SequenceEqual(next.Graphs);
        }
        if (loaded.Resources == next.Resources && loaded.Assets.SequenceEqual(next.Assets) &&
            (keepFrame ? loaded.Graphs.SequenceEqual(next.Graphs) : CompatibleGraphs(loaded.Graphs, next.Graphs)))
        {
            return true;
        }
        return (loaded.Graphs == next.Graphs || !ResourceReferences.UsesAssetDirectory(next)) && UnusedChanges(loaded, next);
    }

    private static bool CompatibleGraphs(GraphAsset[] original, GraphAsset[] edited)
    {
        if (original == edited)
        {
            return true;
        }
        if (original.Length != edited.Length)
        {
            return false;
        }
        for (var i = 0; i < original.Length; i++)
        {
            if (original[i] == edited[i])
            {
                continue;
            }
            if (GraphModes.IsShader(original[i].Kind))
            {
                // Port defaults also affect generated HLSL. Update their revision together with passes and history.
                return false;
            }
            var a = original[i].Graph;
            var b = edited[i].Graph;
            if (original[i] with { Graph = b } != edited[i] || a.Nodes.Length != b.Nodes.Length ||
                !a.Connections.SequenceEqual(b.Connections))
            {
                return false;
            }
            for (var j = 0; j < a.Nodes.Length; j++)
            {
                var before = a.Nodes[j];
                var after = b.Nodes[j];
                if (before == after)
                {
                    continue;
                }
                if (before with { Settings = after.Settings, Gain = after.Gain, Ports = after.Ports } != after ||
                    before.Ports.Length != after.Ports.Length ||
                    before.Ports.Zip(after.Ports).Any(p => p.First with
                    {
                        DefaultValue = p.Second.DefaultValue, VectorDefaultValue = p.Second.VectorDefaultValue
                    } != p.Second))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool SameEffect(EffectInstance? a, EffectInstance? b) =>
        a == b || a is not null && b is not null && a with
        {
            Parameters = b.Parameters, VectorParameters = b.VectorParameters, ExtendedParameters = b.ExtendedParameters,
            Curves = b.Curves,
            Start = b.Start, Duration = b.Duration, Drivers = b.Drivers, Bakes = b.Bakes
        } == b;

    private static bool SameEffects(EffectInstance[] a, EffectInstance[] b) =>
        a == b || a.Length == b.Length && a.Zip(b).All(p => SameEffect(p.First, p.Second));

    private static bool SameComponents(ScriptComponent[] a, ScriptComponent[] b) =>
        a == b || a.Length == b.Length && a.Zip(b).All(p =>
            p.First with
            {
                Parameters = p.Second.Parameters, Curves = p.Second.Curves,
                Fields = p.Second.Fields, Series = p.Second.Series
            } == p.Second);

    private bool AffectsVolume(TimelineVariableBinding binding)
    {
        var address = binding.Address;
        if (address.Target.Property == nameof(Clip.Volume))
        {
            return true;
        }
        if (!TimelineBlackboard.TryGetId(address.Target.Property, out var id))
        {
            return false;
        }
        var owner = this;
        foreach (var instance in address.InstancePath)
        {
            if (!owner.compositions.TryGetValue(instance, out var nested))
            {
                return false;
            }
            owner = nested;
        }
        return owner.compositions.TryGetValue(address.Target.ObjectId, out var child) && child.VolumeInput(id);
    }

    private bool VolumeInput(Guid id) => Mix.HasAudio &&
        authored.Sequence.Blackboard.Bindings.Any(b => b.VariableId == id && AffectsVolume(b));

    private bool SameInputVolume(Clip clip, Clip edited)
    {
        if (!Mix.HasAudio || !clip.HasSound || clip.Curves == edited.Curves ||
            !compositions.TryGetValue(clip.Id, out var child))
        {
            return true;
        }
        // The mix is prepared separately from frame snapshots. Changes to visual inputs can still reuse it.
        bool Volume(AnimationCurve curve) => TimelineBlackboard.TryGetId(curve.Property, out var id) && child.VolumeInput(id);
        return clip.Curves.Where(Volume).SequenceEqual(edited.Curves.Where(Volume));
    }

    private bool CanReuseTrack(Track original, Track next, bool draft)
    {
        if (original == next)
        {
            return true;
        }
        var track = original with
        {
            Transform = next.Transform, Curves = next.Curves, Clips = next.Clips, Transitions = next.Transitions,
            Effects = next.Effects, Components = next.Components, Drivers = next.Drivers, Bakes = next.Bakes
        };
        if (track != next || !SameEffects(original.Effects, next.Effects) || !SameComponents(original.Components, next.Components) ||
            original.Transitions.Length != next.Transitions.Length ||
            original.Transitions.Zip(next.Transitions).Any(p => p.First with
                { Effect = p.Second.Effect, Duration = draft ? p.Second.Duration : p.First.Duration } != p.Second ||
                !SameEffect(p.First.Effect, p.Second.Effect)) ||
            !SameVolume(original.Curves, next.Curves) || original.Clips.Length != next.Clips.Length)
        {
            return false;
        }
        for (var i = 0; i < next.Clips.Length; i++)
        {
            var clip = original.Clips[i];
            var edited = next.Clips[i];
            if (clip == edited)
            {
                continue;
            }
            // Overlapping sources and compositions are mixed at load time. A draft can introduce a new overlap.
            if (draft && (clip.Start != edited.Start || clip.Duration != edited.Duration || clip.Speed != edited.Speed) &&
                (clip.HasSound && (componentSources.Contains((original.Id, AssetKind.Audio)) ||
                    componentMixes.ContainsKey((clip.Id, AssetKind.Audio))) ||
                clip.Kind == ClipKind.Midi && componentSources.Contains((original.Id, AssetKind.Midi))))
            {
                return false;
            }
            if (clip.Rig is not null && edited.Rig is { } nextRig &&
                rigs.TryGetValue(clip.Id, out var playback) && playback.CanReuse(nextRig))
            {
                clip = clip with { Rig = nextRig };
            }
            var visual = clip with
            {
                BlackboardInputs = edited.BlackboardInputs,
                Transform = edited.Transform, Curves = edited.Curves, Box = edited.Box, Mask = edited.Mask,
                Text = edited.Text, Shape = edited.Shape, Focus = edited.Focus, Drivers = edited.Drivers, Bakes = edited.Bakes,
                Effects = edited.Effects, Generator = edited.Generator, Components = edited.Components,
                Duration = draft ? edited.Duration : clip.Duration, Speed = draft ? edited.Speed : clip.Speed,
                Start = draft || clip.Kind is ClipKind.Text or ClipKind.Shape or ClipKind.Image ? edited.Start : clip.Start
            };
            if (visual != edited || !SameVolume(clip.Curves, edited.Curves) || !SameInputVolume(clip, edited) ||
                !SameComponents(clip.Components, edited.Components) ||
                !SameEffects(clip.Effects, edited.Effects) || !SameEffect(clip.Generator, edited.Generator))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameVolume(AnimationCurve[] before, AnimationCurve[] after) =>
        before == after || before.Where(c => c.Property == nameof(Clip.Volume))
            .SequenceEqual(after.Where(c => c.Property == nameof(Clip.Volume)));
}
