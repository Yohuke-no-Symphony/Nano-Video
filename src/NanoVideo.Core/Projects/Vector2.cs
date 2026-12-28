using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>工程参数、动画和节点端口共用的双精度二维向量。</summary>
public readonly record struct Vector2(double X, double Y)
{
    [JsonIgnore]
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);

    public double Component(int axis) => axis switch
    {
        0 => X,
        1 => Y,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public Vector2 WithComponent(int axis, double value) => axis switch
    {
        0 => this with { X = value },
        1 => this with { Y = value },
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector2 operator -(Vector2 value) => new(-value.X, -value.Y);
    public static Vector2 operator *(Vector2 a, Vector2 b) => new(a.X * b.X, a.Y * b.Y);
    public static Vector2 operator /(Vector2 a, Vector2 b) => new(a.X / b.X, a.Y / b.Y);
    public static Vector2 operator *(Vector2 value, double factor) => new(value.X * factor, value.Y * factor);
    public static Vector2 operator *(double factor, Vector2 value) => value * factor;
    public static Vector2 operator /(Vector2 value, double divisor) => new(value.X / divisor, value.Y / divisor);
}
