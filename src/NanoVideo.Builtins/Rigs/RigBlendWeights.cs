namespace NanoVideo.Core.Projects;

/// <summary>Calculates child weights in authored order for both the graph inspector and motion sampler.</summary>
public static class RigBlendWeights
{
    public static double[] Evaluate(RigBlendTree tree, IReadOnlyDictionary<Guid, double> parameters)
    {
        var children = tree.Children;
        var weights = new double[children.Length];
        if (tree.Mode == RigBlendMode.Direct)
        {
            for (var i = 0; i < children.Length; i++)
            {
                weights[i] = Math.Max(0, parameters.GetValueOrDefault(children[i].ParameterId));
            }
            if (tree.Normalize)
            {
                Normalize(weights);
            }
            return weights;
        }
        if (children.Length == 0)
        {
            return weights;
        }
        var point = new Vector2(parameters.GetValueOrDefault(tree.ParameterX), parameters.GetValueOrDefault(tree.ParameterY));
        if (tree.Mode == RigBlendMode.Simple1D)
        {
            var left = -1;
            var right = -1;
            for (var i = 0; i < children.Length; i++)
            {
                var threshold = children[i].Threshold;
                if (threshold <= point.X && (left == -1 || threshold > children[left].Threshold))
                {
                    left = i;
                }
                if (threshold > point.X && (right == -1 || threshold < children[right].Threshold))
                {
                    right = i;
                }
            }
            if (left >= 0 && right >= 0)
            {
                weights[right] = (point.X - children[left].Threshold) / (children[right].Threshold - children[left].Threshold);
                weights[left] = 1 - weights[right];
            }
            else
            {
                weights[Math.Max(left, right)] = 1;
            }
            return weights;
        }
        var closest = 0;
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i].Position == point)
            {
                weights[i] = 1;
                return weights;
            }
            if (RigJoint.Distance(children[i].Position - point) < RigJoint.Distance(children[closest].Position - point))
            {
                closest = i;
            }
        }
        if (tree.Mode == RigBlendMode.SimpleDirectional2D)
        {
            Directional(children, point, weights);
        }
        else
        {
            // Gradient bands intersect all pairwise influence half-planes. The polar form
            // distinguishes e.g. walking and running clips pointing along the same ray.
            var directional = tree.Mode == RigBlendMode.FreeformDirectional2D;
            for (var i = 0; i < children.Length; i++)
            {
                var a = children[i].Position;
                var influence = 1d;
                for (var j = 0; j < children.Length && influence > 0; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }
                    var b = children[j].Position;
                    var separation = b - a;
                    var delta = point - a;
                    if (directional)
                    {
                        var ra = RigJoint.Distance(a);
                        var rb = RigJoint.Distance(b);
                        var mean = (ra + rb) * .5;
                        if (mean == 0)
                        {
                            continue;
                        }
                        separation = new((rb - ra) / mean, Angle(a, b));
                        delta = new((RigJoint.Distance(point) - ra) / mean, Angle(a, point));
                    }
                    var length = Dot(separation, separation);
                    if (length > 0)
                    {
                        influence = Math.Min(influence, 1 - Dot(delta, separation) / length);
                    }
                }
                weights[i] = Math.Max(0, influence);
            }
        }
        if (!Normalize(weights))
        {
            weights[closest] = 1;
        }
        return weights;
    }

    private static void Directional(RigBlendChild[] children, Vector2 point, double[] weights)
    {
        var center = -1;
        var cw = -1;
        var ccw = -1;
        var right = double.PositiveInfinity;
        var left = double.PositiveInfinity;
        for (var i = 0; i < children.Length; i++)
        {
            var position = children[i].Position;
            if (position == default)
            {
                center = i;
                continue;
            }
            if (point == default)
            {
                weights[i] = 1;
                continue;
            }
            var angle = Angle(point, position);
            var positive = angle < 0 ? angle + Math.Tau : angle;
            var negative = angle > 0 ? Math.Tau - angle : -angle;
            if (positive < left)
            {
                ccw = i;
                left = positive;
            }
            if (negative < right)
            {
                cw = i;
                right = negative;
            }
        }
        if (cw < 0)
        {
            if (center >= 0)
            {
                weights[center] = 1;
            }
            return;
        }
        var a = children[cw].Position;
        var b = children[ccw].Position;
        var area = Cross(a, b);
        if (cw == ccw || area <= 0 || left + right >= Math.PI)
        {
            var nearest = left < right ? ccw : cw;
            var axis = children[nearest].Position;
            weights[nearest] = Math.Max(0, Dot(point, axis) / Dot(axis, axis));
        }
        else
        {
            weights[cw] = Math.Max(0, Cross(point, b) / area);
            weights[ccw] = Math.Max(0, Cross(a, point) / area);
        }
        if (center >= 0)
        {
            weights[center] = Math.Max(0, 1 - weights.Sum());
        }
    }

    private static double Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;
    private static double Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private static double Angle(Vector2 a, Vector2 b) => a == default || b == default ? 0 :
        Math.Atan2(Cross(a, b), Dot(a, b));

    private static bool Normalize(double[] values)
    {
        var sum = values.Sum();
        if (sum <= 0)
        {
            return false;
        }
        for (var i = 0; i < values.Length; i++)
        {
            values[i] /= sum;
        }
        return true;
    }
}
