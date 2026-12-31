namespace NanoVideo.Core.Projects;

public sealed record EffectInstance(Guid Id, Guid GraphId) : ClipComponent
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public EffectRole Role { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MissingDependency { get; init; }

    /// <summary>Local seconds simulated before the clip's in point. Preserved across trims and splits.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public VideoTime SimulationOffset { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesGraph => GraphId != Guid.Empty && (Material is null || Role == EffectRole.VisualEffect);

    public bool ActiveAt(VideoTime local) =>
        Enabled && !MissingDependency && local >= Start && (Duration is null || local < Start + Duration);

    public MaterialInstance? Material { get; init; }
    public bool Local { get; init; }
    public VideoTime Start { get; init; }
    public VideoTime? Duration { get; init; }
    public bool Enabled { get; init; } = true;
    public Dictionary<string, double> Parameters { get; init; } = [];
    public Dictionary<string, Vector2> VectorParameters { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, PropertyValue>? ExtendedParameters { get; init; }
    public Dictionary<string, Guid> Bindings { get; init; } = [];
    public Dictionary<string, Guid[]> AdditionalBindings { get; init; } = [];
    public Dictionary<string, NoteGroupScheme> GroupOverrides { get; init; } = [];
    public AnimationCurve[] Curves { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public Dictionary<string, PropertyBake[]> Bakes { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool RuntimeExpanded { get; init; }

    public bool OverridesInput(Guid inputId)
    {
        var key = inputId.ToString("N");
        return Parameters.ContainsKey(key) || VectorParameters.ContainsKey(key) || ExtendedParameters?.ContainsKey(key) == true ||
            Bindings.ContainsKey(key) || AdditionalBindings.ContainsKey(key) || Bindings.ContainsKey(inputId.ToString()) ||
            Curves.Any(curve => curve.Property == key) || Drivers.ContainsKey(key) || Bakes.ContainsKey(key);
    }

    /// <summary>Reads instance overrides and inherited segments. An empty ID marks a deleted source clip and prevents fallback to the graph's default asset.</summary>
    public Guid[] Sources(string key, Guid? fallback = null)
    {
        var id = Bindings.GetValueOrDefault(key, fallback ?? Guid.Empty);
        if (id == Guid.Empty)
        {
            return [];
        }
        return AdditionalBindings.TryGetValue(key, out var others) ? [id, .. others] : [id];
    }

    /// <summary>Enumerates all sources selected locally on an instance for dependency checks and copying.</summary>
    public IEnumerable<Guid> BindingSources() => Bindings.Values.Where(id => id != Guid.Empty)
        .Concat(AdditionalBindings.Values.SelectMany(ids => ids));

    /// <summary>Reassigning an input clears its other inherited clips. Pass null to restore graph defaults.</summary>
    public EffectInstance Bind(string key, Guid? id)
    {
        if (!AdditionalBindings.ContainsKey(key) &&
            (Bindings.TryGetValue(key, out var current) ? current == id : !id.HasValue))
        {
            return this;
        }
        var bindings = new Dictionary<string, Guid>(Bindings);
        var additional = new Dictionary<string, Guid[]>(AdditionalBindings);
        additional.Remove(key);
        if (id.HasValue)
        {
            bindings[key] = id.Value;
        }
        else
        {
            bindings.Remove(key);
        }
        return this with { Bindings = bindings, AdditionalBindings = additional };
    }
}
