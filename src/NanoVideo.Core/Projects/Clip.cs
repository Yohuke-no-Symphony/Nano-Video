using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record Clip(Guid Id, string Name, ClipKind Kind, VideoTime Start, VideoTime Duration) : IComponentHost
{
    // The v1 fields serialize component slots. Copies and with expressions update only the corresponding slot.
    [JsonIgnore]
    public ClipComponentStack ComponentStack { get; private init; } = new() { Content = ContentComponent.Create(Kind) };

    [JsonIgnore]
    public IEnumerable<ClipComponent> MountedComponents => ComponentStack.Items;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ComponentOrderKey[]? InspectorOrder { get; init; }

    public T? GetComponent<T>() where T : ClipComponent => MountedComponents.OfType<T>().FirstOrDefault();

    public ClipKind Kind
    {
        get => ComponentStack.Content?.Kind ?? ClipKind.Empty;
        init => ComponentStack = ComponentStack.WithKind(value);
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ContentDisabled
    {
        get => ComponentStack.Content is { Enabled: false };
        init
        {
            if (ComponentStack.Content is { } content && value == content.Enabled)
            {
                ComponentStack = ComponentStack with { Content = content with { Enabled = !value } };
            }
        }
    }

    public Clip WithContent(ContentComponent? source) =>
        this with { ComponentStack = ComponentStack with { Content = source } };

    [JsonIgnore]
    public EffectInstance? ContentMaterial =>
        Effects.FirstOrDefault(effect => effect.Role == EffectRole.ContentMaterial);


    [JsonIgnore]
    public VideoTime End => Start + Duration;
    public int? RenderQueue { get; init; }
    public Guid? QueueSourceId { get; init; }
    public Guid? AssetId
    {
        get => ComponentStack.Content?.AssetId;
        init
        {
            if (ComponentStack.Content is ContentComponent source)
            {
                ComponentStack = ComponentStack with { Content = source with { AssetId = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(AssetId));
            }
        }
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RigInstance? Rig
    {
        get => (ComponentStack.Content as RigContent)?.Instance;
        init
        {
            if (ComponentStack.Content is RigContent source)
            {
                ComponentStack = ComponentStack with { Content = source with { Instance = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(Rig));
            }
        }
    }

    public TextLayer? Text
    {
        get => (ComponentStack.Content as TextContent)?.Text;
        init
        {
            if (ComponentStack.Content is TextContent source)
            {
                ComponentStack = ComponentStack with { Content = source with { Text = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(Text));
            }
        }
    }
    public ShapeLayer? Shape
    {
        get => (ComponentStack.Content as ShapeContent)?.Shape;
        init
        {
            if (ComponentStack.Content is ShapeContent source)
            {
                ComponentStack = ComponentStack with { Content = source with { Shape = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(Shape));
            }
        }
    }
    public LayerBox? Box { get; init; }
    public LayerMask? Mask
    {
        get => ComponentStack.Mask;
        init => ComponentStack = ComponentStack with { Mask = value };
    }
    public Guid? CompositionId
    {
        get => (ComponentStack.Content as CompositionContent)?.CompositionId;
        init
        {
            if (ComponentStack.Content is CompositionContent source)
            {
                ComponentStack = ComponentStack with { Content = source with { CompositionId = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(CompositionId));
            }
        }
    }
    public Dictionary<Guid, BlackboardValue> BlackboardInputs { get; init; } = [];
    public CompositionOverride[] PropertyOverrides { get; init; } = [];
    public Dictionary<Guid, string> TextOverrides { get; init; } = [];
    public Dictionary<Guid, Guid> ImageOverrides { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SuspendedCompositionOverride[]? SuspendedOverrides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EffectInstance[]? SuspendedGenerators { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SuspendedRig[]? SuspendedRigs { get; init; }
    public string? FieldName { get; init; }
    public Guid? StyleLink { get; init; }
    public Guid? AnimationLink { get; init; }
    public Guid? EffectsLink { get; init; }
    public VideoTime LocalOffset { get; init; }
    public VideoTime? LocalDuration { get; init; }
    public bool IncludeAudio
    {
        get => ComponentStack.Content?.IncludeAudio ?? true;
        init
        {
            if (ComponentStack.Content is ContentComponent source)
            {
                ComponentStack = ComponentStack with { Content = source with { IncludeAudio = value } };
            }
            else if (!value)
            {
                throw new ArgumentException(nameof(IncludeAudio));
            }
        }
    }
    [JsonIgnore]
    public bool HasSound => !ContentDisabled && (Kind == ClipKind.Audio || (Kind is ClipKind.Video or ClipKind.Composition && IncludeAudio));
    [JsonIgnore]
    public bool HasPicture => (!ContentDisabled && Kind is ClipKind.Video or ClipKind.Image or ClipKind.Effect or ClipKind.Text
        or ClipKind.Shape or ClipKind.Composition or ClipKind.Adjustment or ClipKind.Rig) ||
        Effects.Any(e => e.Role == EffectRole.VisualEffect && e.Enabled && !e.MissingDependency && e.UsesGraph);
    public EffectInstance? Generator
    {
        get => (ComponentStack.Content as GeneratorContent)?.Generator;
        init
        {
            if (ComponentStack.Content is GeneratorContent source)
            {
                ComponentStack = ComponentStack with { Content = source with { Generator = value } };
            }
            else if (value is not null)
            {
                throw new ArgumentException(nameof(Generator));
            }
        }
    }
    public EffectInstance[] Effects
    {
        get => ComponentStack.Effects;
        init => ComponentStack = ComponentStack with { Effects = value ?? throw new ArgumentNullException(nameof(value)) };
    }
    public ScriptComponent[] Components
    {
        get => ComponentStack.Scripts;
        init => ComponentStack = ComponentStack with { Scripts = value ?? throw new ArgumentNullException(nameof(value)) };
    }
    public ClipTransform Transform
    {
        get => ComponentStack.Transform;
        init => ComponentStack = ComponentStack with { Transform = value ?? throw new ArgumentNullException(nameof(value)) };
    }
    public Vector2 Focus { get; init; } = new(.5, .5);
    [JsonIgnore]
    public double FocusX { get => Focus.X; init => Focus = Focus with { X = value }; }
    [JsonIgnore]
    public double FocusY { get => Focus.Y; init => Focus = Focus with { Y = value }; }
    public AnimationCurve[] Curves { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public Dictionary<string, PropertyBake[]> Bakes { get; init; } = [];
    public VideoTime SourceIn { get; init; }
    public VideoTime? SourceDuration { get; init; }

    /// <summary>Keeps the original clip interval when replacing media with a shorter source. Holds the last frame and silences audio beyond the source range.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExtendSource { get; init; }

    public double Speed { get; init; } = 1;
    public double Volume { get; init; } = 1;
    public bool Muted { get; init; }
    public VideoTime FadeIn { get; init; }
    public VideoTime FadeOut { get; init; }

    public VideoTime SourceTime(VideoTime timelineTime) => SourceIn + (timelineTime - Start) * Speed;
}
