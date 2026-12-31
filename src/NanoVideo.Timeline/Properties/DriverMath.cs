using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal static class DriverMath
{
    internal static bool IsValid(PropertyDriver driver)
    {
        if (driver.Id == Guid.Empty || !Enum.IsDefined(driver.Operation) || !driver.Value.IsValid ||
            !driver.Minimum.IsValid || !driver.Maximum.IsValid || !double.IsFinite(driver.Weight) ||
            driver.Operation == DriverOperation.Blend && driver.Weight is < 0 or > 1 ||
            driver.Channel is < 0 or > 3 || driver.ControllerId is { } id &&
                (id == Guid.Empty || driver.Source.HasValue || string.IsNullOrWhiteSpace(driver.Output)) ||
            driver.Source is { } source && (source.ObjectId == Guid.Empty || string.IsNullOrWhiteSpace(source.Property)) ||
            driver.Bypass is null || driver.Bypass.Any(range =>
                !double.IsFinite(range.In) || !double.IsFinite(range.Out) || range.Out <= range.In))
        {
            return false;
        }
        if (driver.Mapping is not { } mapping)
        {
            return true;
        }
        var width = mapping.InputMax - mapping.InputMin;
        if (!double.IsFinite(width) || width == 0 || !mapping.OutputMin.IsValid || !mapping.OutputMax.IsValid ||
            mapping.Curve is null || mapping.Attack < 0 || mapping.Release < 0 ||
            !double.IsFinite(mapping.Attack) || !double.IsFinite(mapping.Release))
        {
            return false;
        }
        var previous = double.NegativeInfinity;
        foreach (var key in mapping.Curve)
        {
            if (key is null || !key.IsValid || key.IsVector || key.Position <= previous)
            {
                return false;
            }
            previous = key.Position;
        }
        return true;
    }

    internal static PropertyValue Map(PropertyDriver driver, PropertyValue input)
    {
        if (!input.IsValid)
        {
            throw new ArgumentException(nameof(input));
        }
        if (driver.Channel is { } channel)
        {
            input = input[channel];
        }
        if (driver.Mapping is not { } mapping)
        {
            return input;
        }
        var count = Math.Max(input.Count, Math.Max(mapping.OutputMin.Count, mapping.OutputMax.Count));
        var curve = mapping.Curve.Length == 0 ? null : new AnimationCurve("", mapping.Curve);
        double MapChannel(int axis)
        {
            var sample = Channel(input, axis, count);
            var position = Math.Clamp((sample - mapping.InputMin) / (mapping.InputMax - mapping.InputMin), 0, 1);
            var amount = curve?.EvaluatePosition(position) ?? position;
            return (1 - amount) * Channel(mapping.OutputMin, axis, count) + amount * Channel(mapping.OutputMax, axis, count);
        }
        return new(MapChannel(0), count > 1 ? MapChannel(1) : 0, count > 2 ? MapChannel(2) : 0,
            count > 3 ? MapChannel(3) : 0, count);
    }

    internal static PropertyValue Apply(PropertyDriver driver, PropertyValue current, PropertyValue? input)
    {
        var count = current.Count;
        double ApplyChannel(int axis)
        {
            var before = current[axis];
            if (driver.Operation == DriverOperation.Clamp)
            {
                return Math.Clamp(before, Channel(driver.Minimum, axis, count), Channel(driver.Maximum, axis, count));
            }
            var value = Channel(input!.Value, axis, count);
            return driver.Operation switch
            {
                DriverOperation.Add => before + value,
                DriverOperation.Multiply => before * value,
                DriverOperation.Blend => (1 - driver.Weight) * before + driver.Weight * value,
                DriverOperation.Replace => value,
                _ => throw new ArgumentOutOfRangeException(nameof(driver))
            };
        }
        return new(ApplyChannel(0), count > 1 ? ApplyChannel(1) : 0, count > 2 ? ApplyChannel(2) : 0,
            count > 3 ? ApplyChannel(3) : 0, count);
    }

    private static double Channel(PropertyValue value, int axis, int count) => value.Count switch
    {
        1 => value.X,
        _ when value.Count == count => value[axis],
        _ => throw new ArgumentException(nameof(value))
    };
}
