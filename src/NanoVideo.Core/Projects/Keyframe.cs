using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

[method: JsonConstructor]
public sealed record Keyframe(VideoTime Time, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Value)
{
    public Keyframe(VideoTime time, Vector2 vector) : this(time, 0)
    {
        Vector = vector;
    }

    public Keyframe(VideoTime time, Vector3 vector) : this(time, 0)
    {
        Vector3Value = vector;
    }

    [JsonPropertyName("Vector")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector2? VectorValue { get; init; }

    [JsonPropertyName("Vector3")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector3? Vector3Value { get; init; }

    // Normalized curves use the same on-disk abscissa without a video clock.
    [JsonIgnore]
    public double Position => Time.TotalSeconds;

    [JsonIgnore]
    public int Channels => Vector3Value.HasValue ? 3 : VectorValue.HasValue ? 2 : 1;

    [JsonIgnore]
    public bool IsVector => Channels > 1;

    [JsonIgnore]
    public PropertyValue NumericValue => Vector3Value is { } vector ? new(vector) :
        VectorValue is { } pair ? new(pair) : new(Value);

    public static Keyframe FromValue(VideoTime time, PropertyValue value) => value.Count switch
    {
        1 => new(time, value.Scalar),
        2 => new(time, value.Vector),
        3 => new(time, value.Vector3),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public Keyframe WithValue(PropertyValue value) => value.Count == Channels ? Channels switch
    {
        1 => this with { Value = value.Scalar },
        2 => this with { Vector = value.Vector },
        _ => this with { Vector3Value = value.Vector3 }
    } : throw new ArgumentException(nameof(value));

    [JsonIgnore]
    public bool IsValid => double.IsFinite(Time) && double.IsFinite(Value) &&
        double.IsFinite(InTangent) && double.IsFinite(OutTangent) && Enum.IsDefined(Interpolation) &&
        double.IsFinite(InTangentY) && double.IsFinite(OutTangentY) && Enum.IsDefined(InterpolationY) &&
        double.IsFinite(InTangentZ) && double.IsFinite(OutTangentZ) && Enum.IsDefined(InterpolationZ) &&
        !(VectorValue.HasValue && Vector3Value.HasValue) && (!IsVector || NumericValue.IsValid && Value == 0);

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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public InterpolationKind InterpolationZ { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double InTangentZ { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OutTangentZ { get; init; }

    public Keyframe Component(int axis) => new(Time, NumericValue[axis])
    {
        Interpolation = axis == 0 ? Interpolation : axis == 1 ? InterpolationY : InterpolationZ,
        InTangent = axis == 0 ? InTangent : axis == 1 ? InTangentY : InTangentZ,
        OutTangent = axis == 0 ? OutTangent : axis == 1 ? OutTangentY : OutTangentZ
    };

    public Keyframe WithComponent(int axis, Keyframe scalar)
    {
        if (scalar.IsVector)
        {
            throw new ArgumentException(nameof(scalar));
        }
        var key = WithValue(NumericValue.WithComponent(axis, scalar.Value));
        return axis switch
        {
            0 => key with { Interpolation = scalar.Interpolation, InTangent = scalar.InTangent, OutTangent = scalar.OutTangent },
            1 => key with { InterpolationY = scalar.Interpolation, InTangentY = scalar.InTangent, OutTangentY = scalar.OutTangent },
            _ => key with { InterpolationZ = scalar.Interpolation, InTangentZ = scalar.InTangent, OutTangentZ = scalar.OutTangent }
        };
    }

    public override string ToString() => $"{Time} → {NumericValue}";
}
