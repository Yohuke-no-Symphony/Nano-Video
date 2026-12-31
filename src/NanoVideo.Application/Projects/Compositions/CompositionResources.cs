using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Converts a timeline selection or existing instance into an independently editable composition and reports which sources will remain shared.</summary>
public static partial class CompositionResources
{
    public static CompositionResourcePlan Detach(ProjectDocument document, Guid clipId, string name,
        string folder = "Assets", bool deep = false, string? projectPath = null)
    {
        var parent = TimelineFiles.Capture(document);
        var track = parent.Sequence.Tracks.SingleOrDefault(t => t.Clips.Any(c => c.Id == clipId)) ?? throw Changed();
        EnsureUnlocked(parent.Sequence, track);
        var clip = track.Clips.Single(c => c.Id == clipId);
        var source = parent.Timelines.SingleOrDefault(t => t.Id == clip.CompositionId);
        if (clip.Kind != ClipKind.Composition || source is null)
        {
            throw Changed();
        }
        EnsureInstancePaths(parent, clip);
        var created = TimelineFiles.Create(parent, name, folder: folder);
        var target = created.Timelines.Single(t => t.Id == created.TimelineId);
        Clip instance;
        ProjectDocument copied;
        if (deep)
        {
            // Only duplicate the referenced design. Outer clip effects, automation and transitions are still local.
            var reference = new Clip(clip.Id, clip.Name, clip.Kind, clip.Start, clip.Duration)
            {
                CompositionId = source.Id,
                ImageOverrides = clip.ImageOverrides, TextOverrides = clip.TextOverrides, PropertyOverrides = clip.PropertyOverrides
            };
            var request = new TimelineSequence
            {
                Tracks = [new(Guid.NewGuid(), track.Name, TrackKind.Standard) { Clips = [reference] }]
            };
            copied = CompositionCopy.Duplicate(parent, request, true, out var result, name);
            var paths = ScriptFiles.PlannedPaths(copied, projectPath);
            copied = copied with
            {
                Scripts = copied.Scripts.Select((script, index) => script.Path is null
                    ? script with { Path = paths[index] } : script).ToArray()
            };
            var changed = result.Tracks[0].Clips[0];
            instance = clip with
            {
                CompositionId = changed.CompositionId, TextOverrides = changed.TextOverrides,
                ImageOverrides = changed.ImageOverrides, PropertyOverrides = changed.PropertyOverrides
            };
            var child = copied.Timelines.Single(t => t.Id == changed.CompositionId);
            target = child with { Name = name, Path = target.Path };
            copied = copied with { Timelines = copied.Timelines.Select(t => t.Id == child.Id ? target : t).ToArray() };
        }
        else
        {
            var ids = ProjectReferences.LocalSources(source.Sequence)
                .Concat(ProjectReferences.Effects(source.Sequence).Select(effect => effect.Id))
                .Concat(ProjectReferences.Drivers(source.Sequence).Select(driver => driver.Id))
                .Distinct().ToDictionary(id => id, _ => Guid.NewGuid());
            var sequence = SequenceCopy.Duplicate(source.Sequence, sources: ids);
            target = source with { Id = target.Id, Name = name, Path = target.Path, Variant = null, Sequence = sequence };
            copied = parent with { Timelines = [.. parent.Timelines, target] };
            instance = clip with
            {
                CompositionId = target.Id,
                TextOverrides = clip.TextOverrides.ToDictionary(p => ids.GetValueOrDefault(p.Key, p.Key), p => p.Value),
                ImageOverrides = clip.ImageOverrides.ToDictionary(p => ids.GetValueOrDefault(p.Key, p.Key), p => p.Value),
                PropertyOverrides = clip.PropertyOverrides.Select(p => p.Copy(ids, preserveIds: true)).ToArray()
            };
        }
        var updated = track with { Clips = track.Clips.Select(c => c.Id == clip.Id ? instance : c).ToArray() };
        var outer = parent.Sequence with
        {
            Tracks = parent.Sequence.Tracks.Select(t => t.Id == track.Id ? updated : t).ToArray()
        };
        outer = RemapInputs(outer, instance.Id, source.Sequence.Blackboard, target.Sequence.Blackboard);
        return Review(parent, copied with { Sequence = outer }, target, track.Id, instance);
    }

    private static CompositionResourcePlan Review(ProjectDocument before, ProjectDocument changed, TimelineDocument target,
        Guid trackId, Clip instance)
    {
        var document = TimelineFiles.Capture(changed);
        CompositionGraph.Validate(document);
        var children = ProjectReferences.Children(document, target.Sequence);
        var timelines = children.Prepend(target).ToArray();
        var sequences = timelines.Select(t => t.Sequence).ToArray();
        var graphs = ProjectReferences.Definitions(document, sequences);
        var nodes = graphs.SelectMany(g => g.Graph.Nodes).ToArray();
        var shared = sequences.SelectMany(ProjectReferences.Media)
            .Concat(instance.ImageOverrides.Values)
            .Concat(instance.BlackboardInputs.Values.Select(v => v.AssetId).OfType<Guid>())
            .Concat(instance.PropertyOverrides.Select(p => p.AssetId).OfType<Guid>())
            .Concat(instance.PropertyOverrides.Select(p => p.FontAssetId).OfType<Guid>())
            .Concat(graphs.Select(g => g.Id)).Concat(timelines.Select(t => t.Id))
            .Concat(nodes.Select(n => n.AssetId).OfType<Guid>())
            .Concat(ProjectReferences.Scripts(document, nodes, sequences).Select(s => s.Id)).ToHashSet();
        var pending = new Queue<Guid>(shared);
        while (pending.TryDequeue(out var id))
        {
            foreach (var dependency in ResourceReferences.Dependencies(document, id))
            {
                if (shared.Add(dependency))
                {
                    pending.Enqueue(dependency);
                }
            }
        }
        var timelinesBefore = before.Timelines.Select(t => t.Id).ToHashSet();
        var graphsBefore = before.Graphs.Select(g => g.Id).ToHashSet();
        var scriptsBefore = before.Scripts.Select(s => s.Id).ToHashSet();
        var files = document.Timelines.Where(t => !timelinesBefore.Contains(t.Id))
            .OrderByDescending(t => t.Id == target.Id).Select(t => t.Path)
            .Concat(document.Graphs.Where(g => !graphsBefore.Contains(g.Id)).Select(g => g.Path))
            .Concat(document.Scripts.Where(s => !scriptsBefore.Contains(s.Id)).Select(s => s.Path ?? s.Label));
        var effects = before.Graphs.Where(g => shared.Contains(g.Id)).Select(g => string.IsNullOrEmpty(g.Path) ? g.Name : g.Path)
            .Concat(before.Resources.Where(r => shared.Contains(r.Id)).Select(r => r.Path))
            .Concat(before.Scripts.Where(s => shared.Contains(s.Id)).Select(s => s.Path ?? s.Label));
        return new(document, target.Id, trackId, instance.Id, instance.Start, instance.Duration, files.ToArray(),
            before.Assets.Where(a => shared.Contains(a.Id)).Select(a => a.Name).ToArray(), effects.ToArray(),
            children.Where(t => timelinesBefore.Contains(t.Id)).Select(t => t.Path).ToArray());
    }

    private static void EnsureUnlocked(TimelineSequence sequence, Track track)
    {
        if (sequence.Hierarchy(track).Any(t => t.Locked))
        {
            throw Error("SequenceLockedTrack");
        }
    }

    private static InvalidOperationException Changed() => Error("CompositionChanged");
    private static InvalidOperationException Error(string key) => new(LanguageCatalog.Get(key));
    private static InvalidOperationException Binding(string name) => new(LanguageCatalog.Format("CompositionExtractBinding", name));
    private static InvalidOperationException Rendering(string name) => new(LanguageCatalog.Format("CompositionExtractRender", name));
}
