using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record PropertyResult(PropertyValue Base, PropertyValue Value, DriverStep[] Steps)
{
    /// <summary>Adjusts only original manual values when dragging the displayed result on the canvas. Steps independent of those values, such as replacement, preserve the corresponding components.</summary>
    public PropertyValue ManualFor(PropertyValue desired)
    {
        if (desired.Count != Value.Count)
        {
            throw new ArgumentException(nameof(desired));
        }
        double Component(int axis)
        {
            var value = desired[axis];
            if (value == Value[axis])
            {
                return Base[axis];
            }
            double Part(PropertyValue input) => input.Count == 1 ? input.X : input[axis];
            for (var i = Steps.Length - 1; i >= 0; i--)
            {
                var step = Steps[i];
                if (!step.Applied)
                {
                    continue;
                }
                var input = step.Input is { } actual ? Part(actual) : 0;
                var driver = step.Driver;
                switch (driver.Operation)
                {
                    case DriverOperation.Add:
                        value -= input;
                        break;
                    case DriverOperation.Multiply when input != 0:
                        value /= input;
                        break;
                    case DriverOperation.Blend when driver.Weight != 1:
                        value = (value - driver.Weight * input) / (1 - driver.Weight);
                        break;
                    case DriverOperation.Clamp:
                        value = Math.Clamp(value, Part(driver.Minimum), Part(driver.Maximum));
                        break;
                    default:
                        return Base[axis];
                }
            }
            return double.IsFinite(value) ? value : Base[axis];
        }
        return new(Component(0), Base.Count > 1 ? Component(1) : 0, Base.Count > 2 ? Component(2) : 0,
            Base.Count > 3 ? Component(3) : 0, Base.Count);
    }
}
