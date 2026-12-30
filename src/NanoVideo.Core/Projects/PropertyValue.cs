using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>One to four numeric channels. Two-dimensional properties use project vectors and colors follow the material's RGBA order.</summary>
[method: JsonConstructor]
public readonly record struct PropertyValue(double X, double Y, double Z, double W, int Count)
{
    public PropertyValue(double x) : this(x, 0, 0, 0, 1)
    {
    }

    public PropertyValue(Vector2 vector) : this(vector.X, vector.Y)
    {
    }

    public PropertyValue(Vector3 vector) : this(vector.X, vector.Y, vector.Z)
    {
    }

    public PropertyValue(double x, double y) : this(x, y, 0, 0, 2)
    {
    }

    public PropertyValue(double x, double y, double z) : this(x, y, z, 0, 3)
    {
    }

    public PropertyValue(double x, double y, double z, double w) : this(x, y, z, w, 4)
    {
    }

    [JsonIgnore]
    public double Scalar => Count == 1 ? X : throw new InvalidOperationException(nameof(Scalar));

    [JsonIgnore]
    public Vector2 Vector => Count == 2 ? new(X, Y) : throw new InvalidOperationException(nameof(Vector));

    [JsonIgnore]
    public Vector3 Vector3 => Count == 3 ? new(X, Y, Z) : throw new InvalidOperationException(nameof(Vector3));

    [JsonIgnore]
    public bool IsValid => Count is >= 1 and <= 4 && double.IsFinite(X) && double.IsFinite(Y) &&
        double.IsFinite(Z) && double.IsFinite(W);

    public double this[int channel] => channel switch
    {
        0 when Count >= 1 => X,
        1 when Count >= 2 => Y,
        2 when Count >= 3 => Z,
        3 when Count == 4 => W,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    public static implicit operator PropertyValue(double value) => new(value);
    public static implicit operator PropertyValue(Vector2 value) => new(value);
    public static implicit operator PropertyValue(Vector3 value) => new(value);

    public PropertyValue WithComponent(int axis, double value) => axis switch
    {
        0 when Count >= 1 => this with { X = value },
        1 when Count >= 2 => this with { Y = value },
        2 when Count >= 3 => this with { Z = value },
        3 when Count >= 4 => this with { W = value },
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public static PropertyValue From(float[] values) => values.Length switch
    {
        1 => new(values[0]),
        2 => new(values[0], values[1]),
        3 => new(values[0], values[1], values[2]),
        4 => new(values[0], values[1], values[2], values[3]),
        _ => throw new ArgumentOutOfRangeException(nameof(values))
    };

    public float[] ToFloats() => Count switch
    {
        1 => [(float)X],
        2 => [(float)X, (float)Y],
        3 => [(float)X, (float)Y, (float)Z],
        4 => [(float)X, (float)Y, (float)Z, (float)W],
        _ => throw new InvalidOperationException(nameof(Count))
    };

    public override string ToString() => Count switch
    {
        1 => $"{X:G6}",
        2 => $"{X:G6}, {Y:G6}",
        3 => $"{X:G6}, {Y:G6}, {Z:G6}",
        4 => $"{X:G6}, {Y:G6}, {Z:G6}, {W:G6}",
        _ => ""
    };
}
