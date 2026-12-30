using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>Immutable per-pixel coverage. Emission samples by coverage and continuous collision detection traverses each cell along the path.</summary>
public sealed class VfxMask
{
    private readonly byte[] coverage;
    private readonly Lazy<long[]> filled;
    private readonly Lazy<long[]> outline;

    public VfxMask(int width, int height, ReadOnlySpan<byte> alpha)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (checked(width * height) != alpha.Length)
        {
            throw new ArgumentException(nameof(alpha));
        }
        Width = width;
        Height = height;
        coverage = alpha.ToArray();
        filled = new(() => Cumulative(false));
        outline = new(() => Cumulative(true));
    }

    public int Width { get; }
    public int Height { get; }

    private bool Solid(int x, int y) =>
        (uint)x < Width && (uint)y < Height && coverage[y * Width + x] > 0;

    private bool Edge(int x, int y) =>
        !Solid(x - 1, y) || !Solid(x + 1, y) || !Solid(x, y - 1) || !Solid(x, y + 1);

    // Store cumulative values per row to avoid a large per-pixel index on high-resolution canvases.
    private long[] Cumulative(bool edge)
    {
        var rows = new long[Height];
        long sum = 0;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                if (!edge || Edge(x, y))
                {
                    sum += coverage[y * Width + x];
                }
            }
            rows[y] = sum;
        }
        return rows;
    }

    internal Vector2? Sample(double random, double u, double v, bool edge)
    {
        var rows = (edge ? outline : filled).Value;
        if (rows[^1] == 0)
        {
            return null;
        }
        var target = (long)(random * rows[^1]);
        var low = 0;
        var high = Height - 1;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (rows[mid] > target)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }
        var y = low;
        target -= y == 0 ? 0 : rows[y - 1];
        for (var x = 0; x < Width; x++)
        {
            if (!edge || Edge(x, y))
            {
                target -= coverage[y * Width + x];
                if (target < 0)
                {
                    return new((x + u) / Width, (y + v) / Height);
                }
            }
        }
        return null;
    }

    internal bool Hit(Vector2 start, Vector2 travel, out double fraction, out Vector2 normal)
    {
        fraction = 0;
        normal = default;
        var enter = 0d;
        var exit = 1d;
        static bool Clip(double p, double delta, ref double a, ref double b)
        {
            if (delta == 0)
            {
                return p is >= 0 and <= 1;
            }
            var t0 = -p / delta;
            var t1 = (1 - p) / delta;
            a = Math.Max(a, Math.Min(t0, t1));
            b = Math.Min(b, Math.Max(t0, t1));
            return a <= b;
        }
        if (!Clip(start.X, travel.X, ref enter, ref exit) || !Clip(start.Y, travel.Y, ref enter, ref exit))
        {
            return false;
        }
        var point = start + travel * enter;
        var sx = Math.Sign(travel.X);
        var sy = Math.Sign(travel.Y);
        var x = Math.Clamp((int)Math.Floor(point.X * Width), 0, Width - 1);
        var y = Math.Clamp((int)Math.Floor(point.Y * Height), 0, Height - 1);
        var tx = sx == 0 ? double.PositiveInfinity : ((x + (sx > 0 ? 1d : 0)) / Width - start.X) / travel.X;
        var ty = sy == 0 ? double.PositiveInfinity : ((y + (sy > 0 ? 1d : 0)) / Height - start.Y) / travel.Y;
        var dx = sx == 0 ? double.PositiveInfinity : 1 / Math.Abs(travel.X * Width);
        var dy = sy == 0 ? double.PositiveInfinity : 1 / Math.Abs(travel.Y * Height);
        fraction = enter;
        normal = point.X is <= 0 or >= 1 ? new(-sx, 0) : new(0, -sy);
        while ((uint)x < Width && (uint)y < Height && fraction <= exit)
        {
            if (Solid(x, y))
            {
                // Let the solver remove particles born inside an obstacle to avoid endless collisions at the same point.
                if (enter == 0 && fraction == 0)
                {
                    normal = default;
                }
                return true;
            }
            if (tx < ty)
            {
                x += sx;
                fraction = tx;
                tx += dx;
                normal = new(-sx, 0);
            }
            else
            {
                y += sy;
                fraction = ty;
                ty += dy;
                normal = new(0, -sy);
            }
        }
        return false;
    }
}
