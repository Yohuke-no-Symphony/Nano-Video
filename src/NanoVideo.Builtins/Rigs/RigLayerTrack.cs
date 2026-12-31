namespace NanoVideo.Core.Projects;

internal sealed class RigLayerTrack
{
    private readonly RigStateSample[] samples;
    private readonly RigAnimationLayer layer;

    public RigLayerTrack(RigAnimationLayer layer, Dictionary<Guid, RigAnimation> motions)
    {
        this.layer = layer;
        var states = layer.States.ToDictionary(state => state.Id);
        var active = states[layer.InitialState];
        List<RigStateSample> schedule = [new(active, motions[active.AnimationId], 0, 0)];
        foreach (var transition in layer.Transitions)
        {
            if (transition.From == Guid.Empty || transition.From == active.Id)
            {
                active = states[transition.To];
                schedule.Add(new(active, motions[active.AnimationId], transition.At, transition.Fade));
            }
        }
        samples = [.. schedule];
    }

    public void Apply(double clock, Dictionary<string, PropertyValue> values, Dictionary<string, PropertyValue> defaults)
    {
        if (layer.Muted || layer.Weight == 0)
        {
            return;
        }
        // Resolve from the requested time, never the preceding frame. Export jobs can render out of order.
        var low = 0;
        var high = samples.Length;
        while (low + 1 < high)
        {
            var middle = (low + high) / 2;
            if (samples[middle].Entry <= clock)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        var current = samples[low];
        var time = current.Time(clock);
        if (clock >= current.Entry + current.Fade)
        {
            foreach (var curve in current.Motion.Curves)
            {
                Blend(curve.Property, curve.EvaluateValue(time), layer.Weight);
            }
            return;
        }
        var previous = samples[low - 1];
        var oldTime = previous.Time(clock);
        var amount = (clock - current.Entry) / current.Fade;
        amount *= amount * (3 - 2 * amount);
        var from = previous.Motion.Curves.ToDictionary(curve => curve.Property, curve => curve.EvaluateValue(oldTime));
        foreach (var curve in current.Motion.Curves)
        {
            var value = curve.EvaluateValue(time);
            if (from.Remove(curve.Property, out var start))
            {
                value = Mix(curve.Property, start, value, amount);
                Blend(curve.Property, value, layer.Weight);
            }
            else
            {
                Blend(curve.Property, value, layer.Weight * amount);
            }
        }
        foreach (var (property, value) in from)
        {
            Blend(property, value, layer.Weight * (1 - amount));
        }

        void Blend(string property, PropertyValue target, double weight)
        {
            var start = values[property];
            if (layer.Additive && !property.EndsWith(".Image", StringComparison.Ordinal))
            {
                var basis = defaults[property];
                target = target.Count == 2 ? new PropertyValue(start.Vector + (target.Vector - basis.Vector)) :
                    new PropertyValue(start.Scalar + (target.Scalar - basis.Scalar));
            }
            var result = Mix(property, start, target, weight);
            if (!result.IsValid)
            {
                throw RigBinding.Invalid(property);
            }
            values[property] = result;
        }
    }

    private static PropertyValue Mix(string property, PropertyValue a, PropertyValue b, double weight)
    {
        if (weight == 1)
        {
            return b;
        }
        if (a.Count == 2)
        {
            return a.Vector + (b.Vector - a.Vector) * weight;
        }
        if (property.EndsWith(".Image", StringComparison.Ordinal))
        {
            return weight < .5 ? a : b;
        }
        return a.Scalar + (b.Scalar - a.Scalar) * weight;
    }
}
