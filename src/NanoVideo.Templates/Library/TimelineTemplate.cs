using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

/// <summary>Visuals and independent dependencies selected when saving a template. Applying it keeps the target timeline's tracks and selections.</summary>
public sealed class TimelineTemplate
{
    private readonly ProjectFile package;

    internal TimelineTemplate(ProjectFile package)
    {
        this.package = package;
    }

    public bool HasCode => package.Document.Scripts.Length > 0;

    internal static ProjectDocument SelectVisuals(string name, ProjectDocument source)
    {
        CompositionGraph.Validate(source);
        var sequence = VisualSequence(source, source.Sequence);
        var timelines = ProjectReferences.Children(source, sequence).Select(t => t with
        {
            Sequence = VisualSequence(source, t.Sequence), MasterId = null
        }).ToArray();
        var graphs = ProjectReferences.Definitions(source, timelines.Select(t => t.Sequence).Prepend(sequence));
        NodeGraph Bind(NodeGraph graph) => graph with
        {
            Nodes = graph.Nodes.Select(node => node with
            {
                AssetId = node.Kind is "Audio" or "Midi" ? null : node.AssetId,
                GroupScheme = node.GroupScheme is { } scheme ? scheme with { Assignments = [] } : null
            }).ToArray()
        };
        return new(name, source.Width, source.Height, source.FrameRate)
        {
            Sequence = sequence, Timelines = timelines,
            Graphs = graphs.Select(child => child with { Graph = Bind(child.Graph) }).ToArray(),
            Export = source.Export
        };
    }

    private static TimelineSequence VisualSequence(ProjectDocument document, TimelineSequence source)
    {
        var visual = SelectBranches(source, clip => clip.HasPicture);
        var ids = ProjectReferences.LocalSources(new() { Tracks = visual }).Concat(document.Assets
            .Where(a => a.Kind is AssetKind.Image or AssetKind.Video).Select(a => a.Id)).ToHashSet();
        // Audio and MIDI clips can host particles. Visual templates remove only the sound source and retain the host and visual components.
        var sounds = visual.SelectMany(track => track.Clips)
            .Where(clip => clip.Kind is ClipKind.Audio or ClipKind.Midi).Select(clip => clip.Id).ToHashSet();
        EffectInstance Unbind(EffectInstance effect)
        {
            var bindings = new Dictionary<string, Guid>();
            var additional = new Dictionary<string, Guid[]>();
            foreach (var key in effect.Bindings.Keys)
            {
                var remaining = effect.Sources(key).Where(id => ids.Contains(id) && !sounds.Contains(id)).ToArray();
                if (remaining.Length > 0)
                {
                    bindings.Add(key, remaining[0]);
                }
                if (remaining.Length > 1)
                {
                    additional.Add(key, remaining[1..]);
                }
            }
            return effect with
            {
                Bindings = bindings, AdditionalBindings = additional,
                GroupOverrides = effect.GroupOverrides.ToDictionary(p => p.Key, p => p.Value with { Assignments = [] })
            };
        }

        Clip VisualClip(Clip clip)
        {
            if (sounds.Contains(clip.Id))
            {
                clip = clip.WithContent(null) with { SourceIn = 0, SourceDuration = null, ExtendSource = false, Speed = 1 };
            }
            else if (clip.Kind != ClipKind.Empty)
            {
                clip = clip with { IncludeAudio = false };
            }
            return clip with
            {
                SuspendedOverrides = null, SuspendedGenerators = null,
                PropertyOverrides = clip.PropertyOverrides.Where(p => p.AssetId is null || ids.Contains(p.AssetId.Value)).ToArray(),
                Components = UnbindObjects(clip.Components),
                Effects = clip.Effects.Select(Unbind).ToArray(),
                Generator = clip.Generator is { } generator ? Unbind(generator) : null
            };
        }

        return new()
        {
            Parameters = ParametersFor(source, visual),
            Controllers = source.Controllers.Select(controller => controller with
            {
                AssetId = null, TrackId = null, AssetBeats = []
            }).ToArray(),
            Tracks = visual.Select(track => track with
            {
                Components = UnbindObjects(track.Components),
                Effects = track.Effects.Select(Unbind).ToArray(),
                Transitions = track.Transitions.Select(t => t with { Effect = Unbind(t.Effect) }).ToArray(),
                Clips = track.Clips.Select(VisualClip).ToArray()
            }).ToArray()
        };

        ScriptComponent[] UnbindObjects(ScriptComponent[] components) =>
            components.Select(component => component with
            {
                Objects = component.Objects.Where(pair => ids.Contains(pair.Value)).ToDictionary()
            }).ToArray();
    }

    private static CompositionParameter[] ParametersFor(TimelineSequence source, Track[] tracks)
    {
        var selected = new TimelineSequence { Tracks = tracks };
        var ids = ProjectReferences.LocalSources(selected).Concat(ProjectReferences.Effects(selected).Select(e => e.Id)).ToHashSet();
        return source.Parameters.Where(p => ids.Contains(p.Address.InstancePath.Length > 0
            ? p.Address.InstancePath[0] : p.Address.Target.ObjectId)).ToArray();
    }

    private static Track[] SelectBranches(TimelineSequence source, Func<Clip, bool> include)
    {
        var selected = source.Tracks.Where(t => t.Clips.Any(include)).SelectMany(source.Hierarchy)
            .Select(t => t.Id).ToHashSet();
        return source.Tracks.Where(t => selected.Contains(t.Id)).Select(track =>
        {
            var clips = track.Clips.Where(include).ToArray();
            var ids = clips.Select(c => c.Id).ToHashSet();
            return track with
            {
                Clips = clips,
                Transitions = track.Transitions.Where(t => ids.Contains(t.LeftId) && ids.Contains(t.RightId)).ToArray()
            };
        }).ToArray();
    }

    /// <summary>Adds and saves a timeline in the current project and returns the project with that timeline active.</summary>
    public ProjectFile CreateTimeline(ProjectFile target, string folder = "Assets")
    {
        var source = package.Document;
        var current = TimelineFiles.Prepare(target).Document;
        var name = AvailableName(target, current, folder);
        var timeline = TimelineFiles.Create(current, name, current.TimelineId, folder, linked: true);
        var assetIds = LibraryResources.NewIds(source);
        var definitions = new GroupInstantiation(source, assetIds);
        definitions.Register(source.Sequence);
        timeline = definitions.CopyChildren(timeline, source.Timelines);
        var visualSequence = definitions.CopySequence(source.Sequence);
        var visuals = visualSequence.Tracks;
        var soundtrack = SelectBranches(timeline.Sequence, clip => clip.Kind is ClipKind.Audio or ClipKind.Midi ||
            clip.Kind == ClipKind.Video && clip.HasSound).Select(track => track with
        {
            Transitions = [],
            Effects = [],
            Clips = track.Clips.Select(clip => clip.Kind == ClipKind.Video ? clip with
            {
                Kind = ClipKind.Audio, Effects = [], Box = null, Mask = null,
                Curves = clip.Curves.Where(c => c.Property == nameof(Clip.Volume)).ToArray()
            } : clip).ToArray()
        }).ToArray();
        var next = definitions.Instantiate(timeline, target.DirectoryPath, independent: true) with
        {
            Width = source.Width,
            Height = source.Height,
            FrameRate = source.FrameRate,
            Export = source.Export,
            Sequence = timeline.Sequence with
            {
                Tracks = [.. visuals, .. soundtrack],
                Parameters = [.. visualSequence.Parameters, .. ParametersFor(timeline.Sequence, soundtrack)],
                Controllers = [.. visualSequence.Controllers, .. timeline.Sequence.Controllers]
            }
        };
        var file = target with { Document = next };
        _ = TimelineFiles.PrepareSave(file);
        var copies = LibraryCatalog.CopyDependencies(package, file, assetIds);
        try
        {
            return ProjectStore.Persist(file with { Document = next with { Assets = [.. next.Assets, .. copies] } });
        }
        catch
        {
            foreach (var copy in copies)
            {
                var path = AssetCatalog.Resolve(file, copy);
                File.Delete(path);
                File.Delete(path + ".meta");
            }
            foreach (var item in next.Resources.Where(r => !r.IsText && assetIds.ContainsValue(r.Id)))
            {
                var path = AssetDisk.Resolve(file.DirectoryPath, item.Path);
                File.Delete(path);
                File.Delete(path + ".meta");
            }
            throw;
        }
    }

    private string AvailableName(ProjectFile file, ProjectDocument document, string folder)
    {
        var names = document.Timelines.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = package.Document.Name;
        for (var suffix = 2; ; suffix++)
        {
            var path = TimelineFiles.RelativeName(folder, name, ".nvtimeline");
            if (!names.Contains(name) && !Path.Exists(TimelineFiles.Resolve(file.DirectoryPath, path, ".nvtimeline")))
            {
                return name;
            }
            name = $"{package.Document.Name} {suffix}";
        }
    }
}
