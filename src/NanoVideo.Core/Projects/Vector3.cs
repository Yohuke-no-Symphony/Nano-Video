using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A double-precision vector for three-component properties, scripts and graph ports.</summary>
public readonly record struct Vector3(double X, double Y, double Z)
{
    [JsonIgnore]
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);

    public double Component(int axis) => axis switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public Vector3 WithComponent(int axis, double value) => axis switch
    {
        0 => this with { X = value },
        1 => this with { Y = value },
        2 => this with { Z = value },
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3 operator -(Vector3 value) => new(-value.X, -value.Y, -value.Z);
    public static Vector3 operator *(Vector3 a, Vector3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
    public static Vector3 operator /(Vector3 a, Vector3 b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
    public static Vector3 operator *(Vector3 value, double factor) => new(value.X * factor, value.Y * factor, value.Z * factor);
    public static Vector3 operator *(double factor, Vector3 value) => value * factor;
    public static Vector3 operator /(Vector3 value, double divisor) => new(value.X / divisor, value.Y / divisor, value.Z / divisor);
}
