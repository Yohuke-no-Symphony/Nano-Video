namespace NanoVideo.Core.Projects;

/// <summary>Describes numeric channel semantics. Fields with the same dimensions may have different axis names and editing constraints.</summary>
public sealed class NumericLayout
{
    private NumericLayout(string semantic, bool animatable, params string[] axes)
    {
        Semantic = semantic;
        CanAnimate = animatable;
        Axes = Array.AsReadOnly(axes);
    }

    public string Semantic { get; }
    public bool CanAnimate { get; }
    public IReadOnlyList<string> Axes { get; }
    public int Count => Axes.Count;

    public static NumericLayout Scalar { get; } = new("number", true, "value");
    public static NumericLayout XY { get; } = new("vector", true, "x", "y");
    public static NumericLayout XYZ { get; } = new("vector", true, "x", "y", "z");
    public static NumericLayout XYZW { get; } = new("vector", false, "x", "y", "z", "w");
    public static NumericLayout Size { get; } = new("size", true, "width", "height");
    public static NumericLayout Color { get; } = new("color", false, "r", "g", "b", "a");
    public static NumericLayout PackedColor { get; } = new("color", false, "argb");

    public static NumericLayout For(int count) => count switch
    {
        1 => Scalar,
        2 => XY,
        3 => XYZ,
        4 => XYZW,
        _ => throw new ArgumentOutOfRangeException(nameof(count))
    };
}
