using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

[method: JsonConstructor]
public sealed record Keyframe(double Time, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Value)
{
    public Keyframe(double time, Vector2 vector) : this(time, 0)
    {
        Vector = vector;
    }

    [JsonPropertyName("Vector")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector2? VectorValue { get; init; }

    [JsonIgnore]
    public bool IsVector => VectorValue.HasValue;

    [JsonIgnore]
    public bool IsValid => double.IsFinite(Time) && double.IsFinite(Value) &&
        double.IsFinite(InTangent) && double.IsFinite(OutTangent) && Enum.IsDefined(Interpolation) &&
        double.IsFinite(InTangentY) && double.IsFinite(OutTangentY) && Enum.IsDefined(InterpolationY) &&
        (!IsVector || Vector.IsFinite && Value == 0);

    [JsonIgnore]
    public Vector2 Vector
    {
        get => VectorValue ?? throw new InvalidOperationException();
        init => VectorValue = value;
    }

    public InterpolationKind Interpolation { get; init; }
    public double InTangent { get; init; }
    public double OutTangent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public InterpolationKind InterpolationY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double InTangentY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OutTangentY { get; init; }

    public Keyframe Component(int axis) => new(Time, Vector.Component(axis))
    {
        Interpolation = axis == 0 ? Interpolation : InterpolationY,
        InTangent = axis == 0 ? InTangent : InTangentY,
        OutTangent = axis == 0 ? OutTangent : OutTangentY
    };

    public Keyframe WithComponent(int axis, Keyframe scalar)
    {
        if (scalar.IsVector)
        {
            throw new ArgumentException(nameof(scalar));
        }
        var vector = Vector.WithComponent(axis, scalar.Value);
        return axis == 0 ? this with
        {
            Vector = vector, Interpolation = scalar.Interpolation,
            InTangent = scalar.InTangent, OutTangent = scalar.OutTangent
        } : this with
        {
            Vector = vector, InterpolationY = scalar.Interpolation,
            InTangentY = scalar.InTangent, OutTangentY = scalar.OutTangent
        };
    }

    public override string ToString() => IsVector ? $"{Time} → {Vector}" : $"{Time} → {Value}";
}
