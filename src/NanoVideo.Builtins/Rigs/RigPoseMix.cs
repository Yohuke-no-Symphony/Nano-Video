namespace NanoVideo.Core.Projects;

internal sealed class RigPoseMix
{
    internal Dictionary<string, RigChannelSample> Channels { get; } = [];
    internal Dictionary<Guid, double> Motions { get; } = [];

    internal void Append(RigPoseMix source, double scale)
    {
        if (scale <= 0)
        {
            return;
        }
        foreach (var (motion, amount) in source.Motions)
        {
            Motions[motion] = Motions.GetValueOrDefault(motion) + amount * scale;
        }
        foreach (var (key, sample) in source.Channels)
        {
            var weight = sample.Weight * scale;
            var peak = sample.Peak * scale;
            if (!Channels.TryGetValue(key, out var previous))
            {
                Channels.Add(key, new(sample.Value, weight, peak));
                continue;
            }
            var total = previous.Weight + weight;
            var value = key.EndsWith(".Image", StringComparison.Ordinal)
                ? peak >= previous.Peak ? sample.Value : previous.Value
                : Mix(key, previous.Value, sample.Value, weight / total);
            Channels[key] = new(value, total, Math.Max(previous.Peak, peak));
        }
    }

    internal static PropertyValue Mix(string key, PropertyValue from, PropertyValue to, double weight)
    {
        if (weight == 1)
        {
            return to;
        }
        if (to.Count == 2)
        {
            return from.Vector + (to.Vector - from.Vector) * weight;
        }
        if (key.EndsWith(".Image", StringComparison.Ordinal))
        {
            return weight < .5 ? from : to;
        }
        var delta = to.Scalar - from.Scalar;
        if (key.EndsWith(".Rotation", StringComparison.Ordinal))
        {
            delta = Math.IEEERemainder(delta, 360);
            if (Math.Abs(from.Scalar) <= 180 && Math.Abs(to.Scalar) <= 180)
            {
                // Keep a short-arc blend inside the normal joint limits on both sides of the wrap.
                return Math.IEEERemainder(from.Scalar + delta * weight, 360);
            }
        }
        return from.Scalar + delta * weight;
    }
}
