using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal readonly record struct RigEditorDiagnostic(bool Flipped, double Stretch)
{
    public static RigEditorDiagnostic Compare(Vector2 a, Vector2 b, Vector2 c, Vector2 x, Vector2 y, Vector2 z)
    {
        static double Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        var u = b - a;
        var v = c - a;
        var p = y - x;
        var q = z - x;
        var det = Cross(u, v);
        if (Math.Abs(det) < 1e-10)
        {
            return new(true, double.PositiveInfinity);
        }
        // Largest singular value of the local deformation gradient. Rotation alone has unit stretch.
        var dx = (p * v.Y - q * u.Y) * (1 / det);
        var dy = (q * u.X - p * v.X) * (1 / det);
        var stretch = (double.Hypot(dx.X + dy.Y, dx.Y - dy.X) + double.Hypot(dx.X - dy.Y, dx.Y + dy.X)) / 2;
        return new(Cross(p, q) / det <= 0, stretch);
    }

    public static bool Unbound(RigVertex vertex, IReadOnlySet<Guid> ids) =>
        vertex.Weights.Length == 0 || vertex.Weights.Any(w => !ids.Contains(w.BoneId) || w.Weight is not (>= 0 and <= 1)) ||
        Math.Abs(vertex.Weights.Sum(w => w.Weight) - 1) > 1e-6;
}
