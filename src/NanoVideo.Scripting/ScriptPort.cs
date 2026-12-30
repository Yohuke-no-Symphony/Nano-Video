using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

public sealed record ScriptPort(string Id, string Name, string Type, bool IsOutput, string Member, double DefaultValue = 0,
    double? Minimum = null, double? Maximum = null)
{
    public bool IsNumericInput => !IsOutput && Type == "Number";
    public bool IsVectorInput => !IsOutput && Type == "Vector2";
    public Vector2? VectorDefaultValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PropertyValue? ExtendedDefaultValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Widget { get; init; }

    public string? Group { get; init; }
    public int Order { get; init; }
    public string? Unit { get; init; }
    public ComponentObjectKind ObjectKind { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Unit is null ? Name : $"{Name} ({Unit})";

    [System.Text.Json.Serialization.JsonIgnore]
    public PropertyValue? ComponentDefault => IsOutput ? null : Type switch
    {
        "Number" => new PropertyValue(DefaultValue),
        "Vector2" => new PropertyValue(VectorDefaultValue.GetValueOrDefault()),
        "Color" => ComponentColor.Unpack((uint)DefaultValue),
        _ => null
    };

    public NodePort ToNodePort() => new(Id, Name, Type, IsOutput)
    {
        VectorDefaultValue = VectorDefaultValue, ExtendedDefaultValue = ExtendedDefaultValue,
        Widget = Widget, Minimum = Minimum, Maximum = Maximum
    };
}
