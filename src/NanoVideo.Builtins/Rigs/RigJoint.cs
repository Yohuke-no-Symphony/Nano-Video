namespace NanoVideo.Core.Projects;

public readonly record struct RigJoint(Vector2 Origin, double Rotation)
{
    public Vector2 Transform(Vector2 point) => Origin + Rotate(point, Rotation);
    public Vector2 Inverse(Vector2 point) => Rotate(point - Origin, -Rotation);

    public static Vector2 Rotate(Vector2 point, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(point.X * cos - point.Y * sin, point.X * sin + point.Y * cos);
    }

    public static double Direction(Vector2 point) => Math.Atan2(point.Y, point.X) * 180 / Math.PI;
    public static double Distance(Vector2 point) => double.Hypot(point.X, point.Y);
}
