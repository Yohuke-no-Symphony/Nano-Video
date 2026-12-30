namespace NanoVideo.Core.Projects;

public sealed record EffectInstance(Guid Id, Guid GraphId) : ClipComponent
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public EffectRole Role { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MissingDependency { get; init; }

    /// <summary>片段入点之前已经模拟的局部秒数，裁剪和拆分时保留。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double SimulationOffset { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesGraph => GraphId != Guid.Empty && (Material is null || Role == EffectRole.VisualEffect);

    [System.Text.Json.Serialization.JsonIgnore]
    public ComponentStage Stage
    {
        get
        {
            var descriptor = ComponentCatalog.Get(Role);
            return descriptor.CanChangeSpace ? Local ? ComponentStage.Local : ComponentStage.Canvas : descriptor.Stage;
        }
    }

    public bool ActiveAt(double local) =>
        Enabled && !MissingDependency && local >= Start && (Duration is null || local < Start + Duration);

    public MaterialInstance? Material { get; init; }
    public bool Local { get; init; }
    public double Start { get; init; }
    public double? Duration { get; init; }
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

    /// <summary>读取实例覆盖和继承的各段。空标识明确表示源片段已删除，不再回退到图的默认素材。</summary>
    public Guid[] Sources(string key, Guid? fallback = null)
    {
        var id = Bindings.GetValueOrDefault(key, fallback ?? Guid.Empty);
        if (id == Guid.Empty)
        {
            return [];
        }
        return AdditionalBindings.TryGetValue(key, out var others) ? [id, .. others] : [id];
    }

    /// <summary>枚举实例本地选定的所有来源，供依赖检查和复制使用。</summary>
    public IEnumerable<Guid> BindingSources() => Bindings.Values.Where(id => id != Guid.Empty)
        .Concat(AdditionalBindings.Values.SelectMany(ids => ids));

    /// <summary>重新指定一个输入时解除该输入继承的其他片段，传入 null 恢复图默认值。</summary>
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
