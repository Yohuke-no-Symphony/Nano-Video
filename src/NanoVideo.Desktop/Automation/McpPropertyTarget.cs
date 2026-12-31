using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed class McpPropertyTarget
{
    private readonly List<TimelineBlackboard> boards = [];
    private readonly VideoTime offset;
    private readonly double rate = 1;

    public McpPropertyTarget(ProjectDocument root, McpEditArguments args)
        : this(root, args.Id("objectId"), ReadPath(args))
    {
    }

    internal static Guid[] ReadPath(McpEditArguments args)
    {
        if (!args.Has("instancePath"))
        {
            return [];
        }
        if (args.Get("instancePath").ValueKind != JsonValueKind.Array)
        {
            throw McpInputs.Invalid("instancePath");
        }
        return args.Get("instancePath").EnumerateArray().Select(id => args.Resolve(id, "instancePath")).ToArray();
    }

    internal McpPropertyTarget(ProjectDocument root, Guid objectId, Guid[] instancePath)
    {
        Root = root;
        ObjectId = objectId;
        InstancePath = instancePath;
        var document = root;
        boards.Add(document.Sequence.Blackboard);
        foreach (var clipId in InstancePath)
        {
            var track = document.Sequence.Tracks.SingleOrDefault(t => t.Clips.Any(c => c.Id == clipId))
                ?? throw Missing(clipId);
            Locked |= TimelineProperties.IsLocked(document.Sequence, track);
            var instance = track.Clips.Single(c => c.Id == clipId);
            Outer ??= instance;
            document = CompositionGraph.Resolve(document, instance);
            boards.Add(document.Sequence.Blackboard);
            offset = instance.SourceTime(offset) + document.Range.Start;
            rate *= instance.Speed;
            if (!double.IsFinite(rate) || rate <= 0 || !double.IsFinite(offset))
            {
                throw McpInputs.Invalid("instancePath");
            }
        }
        Document = document;
        Track = document.Sequence.Tracks.SingleOrDefault(track => track.Id == ObjectId ||
            track.Components.Any(c => c.Id == ObjectId) || track.Clips.Any(c => c.Id == ObjectId ||
                c.Components.Any(s => s.Id == ObjectId)) || TimelineProperties.Instances(track).Any(e => e.Id == ObjectId))
            ?? throw Missing(ObjectId);
        Locked |= TimelineProperties.IsLocked(document.Sequence, Track);
        var transition = Track.Transitions.FirstOrDefault(t => t.Effect.Id == ObjectId);
        Clip = Track.Clips.SingleOrDefault(c => c.Id == ObjectId || c.Id == transition?.RightId || c.Generator?.Id == ObjectId ||
            c.Effects.Any(e => e.Id == ObjectId) || c.Components.Any(s => s.Id == ObjectId));
        Effect = TimelineProperties.Instances(Track).SingleOrDefault(effect => effect.Id == ObjectId);
        Component = (Clip?.Components ?? Track.Components).SingleOrDefault(component => component.Id == ObjectId);
        Start = (Clip?.Start ?? 0) + (Effect?.Start ?? 0);
        Duration = transition?.Duration ?? Effect?.Duration ??
            (Clip?.Duration ?? new TimelineEngine(Document.Sequence).Duration) - (Effect?.Start ?? 0);
    }

    public ProjectDocument Root { get; }
    public ProjectDocument Document { get; }
    public Guid ObjectId { get; }
    public Guid[] InstancePath { get; } = [];
    public Clip? Outer { get; }
    public Track Track { get; }
    public Clip? Clip { get; }
    public EffectInstance? Effect { get; }
    public ScriptComponent? Component { get; }
    public VideoTime Start { get; }
    public VideoTime Duration { get; }
    public bool Locked { get; }

    public ComponentParameter? Parameter(string key) => Effect is null ? null :
        ComponentCatalog.Get(Effect.Role).Parameters.FirstOrDefault(item => item.Key == key);

    public VisualNode? GraphInput(string key)
    {
        if (Effect is not { UsesGraph: true } effect || !Guid.TryParse(key, out var id))
        {
            return null;
        }
        var graph = Document.Graphs.Concat(GraphPresets.All).FirstOrDefault(g => g.Id == effect.GraphId);
        return graph?.Graph.Nodes.FirstOrDefault(n => n.Id == id);
    }

    public bool IsMaterial(string key) =>
        Effect?.Material is not null && (Effect.Role != EffectRole.VisualEffect || GraphInput(key) is null);

    public void CheckEffectValue(string key, PropertyValue value)
    {
        var parameter = Parameter(key);
        var port = GraphInput(key)?.Ports.FirstOrDefault();
        var minimum = parameter?.Minimum ?? port?.Minimum;
        var maximum = parameter?.Maximum ?? port?.Maximum;
        if (Enumerable.Range(0, value.Count).Any(i => value[i] < minimum || value[i] > maximum))
        {
            throw McpInputs.Invalid("value");
        }
    }

    public void CheckWritable()
    {
        if (Locked)
        {
            throw new McpFailure("track_locked", "The selected object or an enclosing track is locked.",
                new { trackId = Track.Id, ObjectId, InstancePath });
        }
        if (Component is not null && Outer is not null)
        {
            throw new McpFailure("read_only", "Nested component parameters require a published composition property.");
        }
    }

    public string BindingKey(string key) => Component is not null && key.StartsWith("Objects.", StringComparison.Ordinal)
        ? key["Objects.".Length..] : McpPropertyRules.FieldKey(key);

    public Guid? BoundVariable(string key)
    {
        var reference = new PropertyReference(ObjectId, BindingKey(key));
        for (var i = 0; i < boards.Count; i++)
        {
            foreach (var binding in boards[i].Bindings)
            {
                if (binding.Address.Target == reference &&
                    binding.Address.InstancePath.AsSpan().SequenceEqual(InstancePath.AsSpan(i)))
                {
                    return binding.VariableId;
                }
            }
        }
        return null;
    }

    public void CheckUnbound(string key)
    {
        if (BoundVariable(key) is { } id)
        {
            throw new McpFailure("read_only", "This property is controlled by a timeline variable. Edit its input or unbind it.",
                new { ObjectId, InstancePath, field = key, variableId = id });
        }
    }

    public CompositionField BindingField(StudioController studio, CompositionAddress address)
    {
        var key = address.Target.Property;
        if (Component is { } component)
        {
            var port = studio.ComponentDescriptor(component.ScriptId).ExpandInputs(component).SingleOrDefault(p => p.Id == key);
            if (port is null || ComponentBlackboard.Field(component, port, Document) is not { } item)
            {
                throw McpInputs.Invalid("field");
            }
            return item with { Address = address };
        }
        return Field(studio, key) with { Address = address };
    }

    public VideoTime TimelineSeconds(VideoTime local) => (Start + local - offset) / rate;

    public VideoTime LocalTime(McpEditArguments args, string key)
    {
        var input = args.Object(key);
        VideoTime local;
        if (input.Has("localSeconds"))
        {
            local = args.Time(key, Root.FrameRate, 0);
        }
        else if (input.Has("sourceSeconds") && Clip is not null)
        {
            local = args.Time(key, Document.FrameRate, source: Clip) - Start;
        }
        else
        {
            local = args.Time(key, Root.FrameRate) * rate + offset - Start;
        }
        if (!double.IsFinite(local) || local < -1e-8 || local > Duration + 1e-8 || Duration < 0)
        {
            throw new McpFailure("invalid_time", "Time is outside the target interval.", new { ObjectId, Start, Duration, local });
        }
        return Math.Clamp(local, 0, Duration);
    }

    public object Position(VideoTime local)
    {
        var seconds = TimelineSeconds(local);
        return new { localSeconds = local, seconds, frame = seconds * Root.FrameRate.Numerator / Root.FrameRate.Denominator,
            sourceSeconds = Clip?.SourceTime(local + Start) };
    }

    public CompositionAddress Address(string field) => new(new(ObjectId, field), InstancePath.Skip(1).ToArray());

    public ProjectDocument Override(string field, Func<CompositionOverride, CompositionOverride> update)
    {
        var sequence = TimelineProperties.ChangeClip(Root.Sequence, Outer!.Id,
            clip => CompositionProperties.Change(clip, Address(field), update));
        var result = Root with { Sequence = sequence };
        PropertyFrame.Validate(CompositionProperties.Context(result, new(new(ObjectId, field), InstancePath)).Sequence);
        return result;
    }

    public IEnumerable<CompositionField> Fields(StudioController studio)
    {
        if (Component is not { } component)
        {
            return studio.CompositionFields(Document, objectId: ObjectId);
        }
        var schema = studio.ComponentDescriptor(component.ScriptId);
        return schema.ExpandInputs(component).Where(p => p.ComponentDefault.HasValue)
            .Select(port => ComponentBlackboard.Field(component, port, Document)!).Select(item => item with { Owner = schema.TypeName });
    }

    public CompositionField Field(StudioController studio, string field) =>
        Fields(studio).FirstOrDefault(f => f.Address.Target.Property == field) ??
            throw new McpFailure("invalid_reference", "This property is not available on the selected object.", new { ObjectId, field });

    private static McpFailure Missing(Guid id) =>
        new("invalid_reference", "Unknown object or composition instance.", new { objectId = id });
}
