using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>All entry points perform structural clip edits in a single timeline transaction.</summary>
public static class ClipComponents
{
    public static TimelineSequence Attach(TimelineSequence sequence, Guid hostId, EffectInstance component)
    {
        if (sequence.Tracks.FirstOrDefault(item => item.Id == hostId) is { } track)
        {
            if (!Enum.IsDefined(component.Role) || !ComponentCatalog.Get(component.Role).CanAttach(track))
            {
                throw Invalid();
            }
            return TimelineProperties.ChangeEffects(sequence, hostId, effects => [.. effects, component]);
        }
        return TimelineProperties.ChangeClip(sequence, hostId, clip =>
            clip with { Effects = [.. clip.Effects, ComponentLifecycle.OnAttach(clip, component)] });
    }

    public static TimelineSequence Remove(TimelineSequence sequence, Guid hostId, Guid id, ScriptComponentRules? rules = null)
    {
        var changed = TimelineProperties.ChangeEffects(sequence, hostId, list =>
        {
            if (!list.Any(effect => effect.Id == id))
            {
                throw Invalid();
            }
            return list.Where(effect => effect.Id != id).ToArray();
        });
        var track = changed.Tracks.FirstOrDefault(t => t.Id == hostId);
        rules?.Validate(track is not null ? track : GetClip(changed, hostId));
        return changed with { Blackboard = changed.Blackboard.WithoutOwners(new HashSet<Guid> { id }) };
    }

    public static EffectRole? EdgeAt(Clip clip, VideoTime time, VideoTime tolerance)
    {
        if (!clip.HasPicture || time < clip.Start || time > clip.End)
        {
            return null;
        }
        var range = Math.Min(tolerance, clip.Duration / 3);
        return time - clip.Start <= range ? EffectRole.Entrance : clip.End - time <= range ? EffectRole.Exit : null;
    }

    public static TimelineSequence SetEdge(TimelineSequence sequence, Guid hostId, EffectRole role, Guid graphId,
        VideoTime? duration = null)
    {
        if (role is not (EffectRole.Entrance or EffectRole.Exit) || duration <= 0 ||
            !double.IsFinite(duration ?? 0))
        {
            throw Invalid();
        }
        var clip = GetClip(sequence, hostId);
        var existing = clip.Effects.FirstOrDefault(e => e.Role == role);
        if (existing is null)
        {
            return Attach(sequence, hostId, ComponentCatalog.Get(role).Create(Guid.NewGuid(), graphId) with
            {
                Duration = duration
            });
        }
        return TimelineProperties.ChangeEffect(sequence, existing.Id, e => e with
        {
            GraphId = graphId, Duration = Math.Min(clip.Duration, duration ?? e.Duration ?? .5)
        });
    }

    public static TimelineSequence BindGraph(TimelineSequence sequence, Guid id, GraphAsset? graph)
    {
        return TimelineProperties.ChangeEffect(sequence, id, current =>
        {
            var descriptor = ComponentCatalog.Get(current.Role);
            if (descriptor.Graph is null || graph is not null && (!graph.HasTimelineOutput || descriptor.Graph != graph.Kind ||
                !CanRebindOutputs(sequence, current, null, graph)) ||
                current.Material is not null && current.Role != EffectRole.VisualEffect)
            {
                throw Invalid();
            }
            return current with { GraphId = graph?.Id ?? Guid.Empty };
        });
    }

    public static TimelineSequence AssignMaterial(TimelineSequence sequence, Guid hostId, MaterialInstance? material)
    {
        var clip = GetClip(sequence, hostId);
        if (clip.ContentMaterial is { } slot)
        {
            return TimelineProperties.ChangeEffect(sequence, slot.Id, old => old with { Material = material });
        }
        return Attach(sequence, hostId, ComponentCatalog.Get(EffectRole.ContentMaterial)
            .Create(Guid.NewGuid()) with { Material = material });
    }

    public static TimelineSequence SetSpace(TimelineSequence sequence, Guid id, bool local) =>
        TimelineProperties.ChangeEffect(sequence, id, effect =>
            ComponentCatalog.Get(effect.Role).CanChangeSpace ? effect with { Local = local } : throw Invalid());

    public static TimelineSequence ReplaceContent(TimelineSequence sequence, Guid hostId, ContentComponent? next,
        bool detachSound = false, IEnumerable<IComponentDeclaration>? scripts = null, double? sourceDuration = null,
        IReadOnlyList<GraphAsset>? graphs = null)
    {
        var original = GetClip(sequence, hostId);
        if (detachSound)
        {
            sequence = TimelineEdit.DetachAudio(sequence, hostId);
        }
        var track = sequence.Tracks.First(t => t.Clips.Any(c => c.Id == hostId));
        var board = sequence.Blackboard;
        var result = TimelineProperties.ChangeTrack(sequence, track.Id, current =>
        {
            var clip = current.Clips.First(c => c.Id == hostId);
            var kind = next?.Kind ?? ClipKind.Empty;
            var preserveTrim = clip.Kind == kind && (kind == ClipKind.Rig || clip.SourceIn < sourceDuration);
            var sourceIn = preserveTrim ? clip.SourceIn : 0;
            var speed = preserveTrim ? clip.Speed : 1;
            var effects = clip.Effects.Select(effect => ComponentCatalog.Get(effect.Role).Compatible(kind)
                ? effect : effect with { Enabled = false, MissingDependency = true }).ToArray();
            if (next is TextContent { Text: { } title } text && clip.Text is { } previous)
            {
                next = text with { Text = TextStyles.Replace(previous, title.Content) };
            }
            var saved = clip.SuspendedGenerators;
            if (next is GeneratorContent { Generator: { } graph } generator)
            {
                if (saved?.SingleOrDefault(item => item.Id == graph.Id) is { } restored)
                {
                    next = generator with { Generator = restored };
                    saved = RemoveGenerator(clip, restored.Id);
                }
                else if (clip.Generator is { } old)
                {
                    if (old.GraphId == graph.GraphId)
                    {
                        next = generator with { Generator = old };
                    }
                    else if (graphs?.FirstOrDefault(item => item.Id == old.GraphId) is { } prior &&
                        graphs.FirstOrDefault(item => item.Id == graph.GraphId) is { Kind: GraphKind.Generator } target &&
                        CanRebindGraph(old, prior, target))
                    {
                        next = generator with { Generator = old with { GraphId = target.Id } };
                    }
                }
            }
            if (clip.Generator is { } detached && detached.Id != (next as GeneratorContent)?.Generator?.Id &&
                HasGeneratorEdits(sequence, detached))
            {
                saved = [.. saved ?? [], detached];
            }
            var replacement = clip.WithContent(next) with
            {
                Effects = effects,
                SuspendedGenerators = saved,
                SourceIn = sourceIn,
                SourceDuration = sourceDuration,
                Speed = speed,
                ExtendSource = sourceIn + clip.Duration * speed > sourceDuration
            };
            if (clip.Rig is not null || replacement.Rig is not null)
            {
                replacement = ReplaceRig(clip, replacement);
            }
            if (clip.CompositionId is { } source && source != replacement.CompositionId &&
                clip.TextOverrides.Count + clip.ImageOverrides.Count + clip.PropertyOverrides.Length > 0)
            {
                replacement = replacement with
                {
                    TextOverrides = [], ImageOverrides = [], PropertyOverrides = [],
                    SuspendedOverrides =
                    [
                        .. clip.SuspendedOverrides ?? [],
                        .. clip.PropertyOverrides.Select(edit => new SuspendedCompositionOverride(source, edit)),
                        .. clip.TextOverrides.Select(pair => new SuspendedCompositionOverride(source,
                            new(new(new(pair.Key, nameof(TextLayer.Content)))) { Text = pair.Value }, true)),
                        .. clip.ImageOverrides.Select(pair => new SuspendedCompositionOverride(source,
                            new(new(new(pair.Key, nameof(Clip.AssetId)))) { AssetId = pair.Value }, true))
                    ]
                };
            }
            if (clip.CompositionId != replacement.CompositionId)
            {
                (replacement, board) = CompositionInputEdits.Replace(clip.CompositionId, replacement, board);
            }
            if (scripts is not null && replacement.Components.Length != 0)
            {
                replacement = new ScriptComponentRules(scripts).DeactivateMissing(replacement);
            }
            return current with { Clips = current.Clips.Select(c => c.Id == original.Id ? replacement : c).ToArray() };
        });
        return result with { Blackboard = board };
    }

    private static Clip ReplaceRig(Clip clip, Clip replacement)
    {
        if (clip.Rig?.RigId == replacement.Rig?.RigId)
        {
            return replacement with { Rig = clip.Rig };
        }
        static Dictionary<string, T> Filter<T>(Dictionary<string, T> properties, bool rig) =>
            properties.Where(pair => RigChannels.IsChannel(pair.Key) == rig).ToDictionary();
        var saved = clip.SuspendedRigs?.ToList() ?? [];
        var prior = saved.FirstOrDefault(r => r.Instance.RigId == replacement.Rig?.RigId);
        if (prior is not null)
        {
            saved.Remove(prior);
        }
        if (clip.Rig is { } old)
        {
            var curves = clip.Curves.Where(c => RigChannels.IsChannel(c.Property)).ToArray();
            var drivers = Filter(clip.Drivers, true);
            var bakes = Filter(clip.Bakes, true);
            if (curves.Length + drivers.Count + bakes.Count + old.Overrides.Count > 0 || old.PoseId.HasValue ||
                old.AnimationId.HasValue || old.Loop || clip.SourceIn != 0 || clip.Speed != 1)
            {
                saved.Add(new(old, clip.SourceIn, clip.Speed, curves, drivers, bakes));
            }
        }
        return replacement with
        {
            Rig = prior?.Instance ?? replacement.Rig,
            SuspendedRigs = saved.Count == 0 ? null : [.. saved],
            SourceIn = prior?.SourceIn ?? replacement.SourceIn,
            Speed = prior?.Speed ?? replacement.Speed,
            Curves = [.. clip.Curves.Where(c => !RigChannels.IsChannel(c.Property)), .. prior?.Curves ?? []],
            Drivers = Filter(clip.Drivers, false).Concat(prior?.Drivers ?? []).ToDictionary(),
            Bakes = Filter(clip.Bakes, false).Concat(prior?.Bakes ?? []).ToDictionary()
        };
    }

    private static bool HasGeneratorEdits(TimelineSequence sequence, EffectInstance effect) =>
        effect.Parameters.Count > 0 || effect.VectorParameters.Count > 0 || effect.ExtendedParameters?.Count > 0 ||
        effect.Bindings.Count > 0 || effect.AdditionalBindings.Count > 0 || effect.GroupOverrides.Count > 0 ||
        effect.Curves.Length > 0 || effect.Drivers.Count > 0 || effect.Bakes.Count > 0 || effect.Material is not null ||
        effect.Start != 0 || effect.Duration.HasValue || !effect.Enabled ||
        sequence.Parameters.Any(field => field.Address.Target.ObjectId == effect.Id);

    /// <summary>Allows direct graph replacement only when every overridden input retains its stable ID, direction and type.</summary>
    public static bool CanRebindOutputs(TimelineSequence sequence, EffectInstance effect, GraphAsset? graph, GraphAsset next)
    {
        if (effect.Role is not (EffectRole.ScriptMachine or EffectRole.PropertyGraph))
        {
            return true;
        }
        foreach (var driver in ComponentEdits.References(sequence, effect.Id).Where(d => d.ControllerId == effect.Id))
        {
            if (!Guid.TryParseExact(driver.Output, "N", out var id))
            {
                return false;
            }
            var previous = graph?.Graph.Nodes.FirstOrDefault(n => n.Kind == "GraphOutput" && n.Id == id);
            var output = next.Graph.Nodes.FirstOrDefault(n => n.Kind == "GraphOutput" && n.Id == id);
            if (output is null || previous is not null && previous.Ports.Single().Type != output.Ports.Single().Type)
            {
                return false;
            }
        }
        return true;
    }

    public static bool CanRebindGraph(EffectInstance effect, GraphAsset? graph, GraphAsset next) =>
        graph?.Definition?.Ports.Any(port => effect.OverridesInput(port.Id) &&
            next.Definition?.Ports.Any(item => item.Id == port.Id && item.Kind == port.Kind) != true) != true &&
        next.Definition?.Ports.Any(port => port.Kind != LayerEffectPortKind.Value &&
            !effect.Bindings.ContainsKey(port.Id.ToString("N"))) != true &&
        (graph is null || !graph.Graph.Nodes.Any(previous => effect.OverridesInput(previous.Id) &&
            !next.Graph.Nodes.Any(node => node.Id == previous.Id && node.Kind == previous.Kind &&
                previous.Ports.Select(port => (port.Id, port.IsOutput, port.Type)).ToHashSet()
                    .SetEquals(node.Ports.Select(port => (port.Id, port.IsOutput, port.Type))))));

    public static TimelineSequence DiscardGenerator(TimelineSequence sequence, Guid hostId, Guid id) =>
        TimelineProperties.ChangeClip(sequence, hostId, clip => clip with { SuspendedGenerators = RemoveGenerator(clip, id) });

    private static EffectInstance[]? RemoveGenerator(Clip clip, Guid id)
    {
        if (clip.SuspendedGenerators is not { } saved || !saved.Any(entry => entry.Id == id))
        {
            throw Invalid();
        }
        return saved.Length == 1 ? null : saved.Where(entry => entry.Id != id).ToArray();
    }

    /// <summary>Restores to the original composition and address unless a target is specified. A manually selected target must preserve existing edits.</summary>
    public static TimelineSequence RestoreOverride(TimelineSequence sequence, Guid hostId, Guid id,
        CompositionAddress? target = null)
    {
        return TimelineProperties.ChangeClip(sequence, hostId, clip =>
        {
            var item = clip.SuspendedOverrides?.SingleOrDefault(entry => entry.Edit.Id == id) ?? throw Invalid();
            var address = target ?? item.Edit.Address;
            var layer = address.Target.ObjectId;
            var text = address.Target.Property == nameof(TextLayer.Content);
            var media = address.Target.Property == nameof(Clip.AssetId);
            if (item.IsInput || clip.CompositionId is not { } source || target is null && source != item.CompositionId ||
                clip.PropertyOverrides.Any(edit => edit.Address == address) ||
                address.InstancePath.Length == 0 &&
                (text && clip.TextOverrides.ContainsKey(layer) || media && clip.ImageOverrides.ContainsKey(layer)))
            {
                throw Invalid();
            }
            clip = RemoveSuspended(clip, id);
            if (item.Legacy && address.InstancePath.Length == 0)
            {
                if (text && item.Edit.Text is { } content)
                {
                    return clip with { TextOverrides = new(clip.TextOverrides) { [layer] = content } };
                }
                if (media && item.Edit.AssetId is { } asset)
                {
                    return clip with { ImageOverrides = new(clip.ImageOverrides) { [layer] = asset } };
                }
            }
            return clip with { PropertyOverrides = [.. clip.PropertyOverrides, item.Edit with { Address = address }] };
        });
    }

    public static TimelineSequence DiscardOverride(TimelineSequence sequence, Guid hostId, Guid id) =>
        TimelineProperties.ChangeClip(sequence, hostId, clip => RemoveSuspended(clip, id));

    private static Clip RemoveSuspended(Clip clip, Guid id)
    {
        if (clip.SuspendedOverrides is not { } saved || !saved.Any(entry => entry.Edit.Id == id))
        {
            throw Invalid();
        }
        return clip with { SuspendedOverrides = saved.Length == 1 ? null : saved.Where(entry => entry.Edit.Id != id).ToArray() };
    }

    public static TimelineSequence Rebind(TimelineSequence sequence, Guid hostId, Guid id)
    {
        if (sequence.Tracks.FirstOrDefault(item => item.Id == hostId) is { } track)
        {
            var attached = track.Effects.SingleOrDefault(item => item.Id == id);
            if (attached is null || !ComponentCatalog.Get(attached.Role).CanAttach(track))
            {
                throw Invalid();
            }
            return TimelineProperties.ChangeEffect(sequence, id, item => item with { MissingDependency = false, Enabled = true });
        }
        var clip = GetClip(sequence, hostId);
        var effect = clip.Effects.SingleOrDefault(e => e.Id == id);
        if (effect is null || !ComponentCatalog.Get(effect.Role).Compatible(clip.Kind))
        {
            throw Invalid();
        }
        return TimelineProperties.ChangeEffect(sequence, id, e => e with { MissingDependency = false, Enabled = true });
    }

    public static Clip GetClip(TimelineSequence sequence, Guid id) =>
        sequence.Tracks.SelectMany(track => track.Clips).FirstOrDefault(clip => clip.Id == id)
        ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));

    private static InvalidOperationException Invalid() => new(LanguageCatalog.Get("ComponentConflict"));
}
