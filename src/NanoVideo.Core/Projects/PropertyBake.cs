using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>保存一个局部时间段内属性求值的完整结果。各分量共享键时间，保留原始曲线和驱动供恢复。</summary>
public sealed record PropertyBake(DriverInterval Range, AnimationCurve[] Channels)
{
    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (!double.IsFinite(Range.In) || !double.IsFinite(Range.Out) || Range.Out <= Range.In ||
                Channels is not { Length: >= 1 and <= 4 } || Channels[0]?.Keys is not { Length: >= 2 } first)
            {
                return false;
            }
            foreach (var channel in Channels)
            {
                if (channel?.Keys is not { } keys || keys.Length != first.Length)
                {
                    return false;
                }
                for (var index = 0; index < keys.Length; index++)
                {
                    var key = keys[index];
                    if (key is not { IsValid: true, IsVector: false } || key.Time != first[index].Time ||
                        index > 0 && key.Time <= keys[index - 1].Time)
                    {
                        return false;
                    }
                }
            }
            return first[0].Time <= Range.In && first[^1].Time >= Range.Out;
        }
    }

    public PropertyValue Evaluate(double localTime) => new(Channels[0].Evaluate(localTime),
        Channels.Length > 1 ? Channels[1].Evaluate(localTime) : 0,
        Channels.Length > 2 ? Channels[2].Evaluate(localTime) : 0,
        Channels.Length > 3 ? Channels[3].Evaluate(localTime) : 0, Channels.Length);

    public static Dictionary<string, PropertyBake[]> Copy(IEnumerable<KeyValuePair<string, PropertyBake[]>> bakes,
        Func<string, string>? propertyKey = null, double shift = 0, double factor = 1)
    {
        double At(double time) => (time - shift) * factor;
        var result = new Dictionary<string, PropertyBake[]>();
        foreach (var (name, layers) in bakes)
        {
            var property = propertyKey?.Invoke(name) ?? name;
            result.Add(property, layers.Select(layer => new PropertyBake(
                new(At(layer.Range.In), At(layer.Range.Out)), layer.Channels.Select(curve =>
                    new AnimationCurve(property, curve.Keys.Select(key => key with
                    {
                        Time = At(key.Time),
                        InTangent = key.InTangent / factor,
                        OutTangent = key.OutTangent / factor
                    }).ToArray())).ToArray())).ToArray());
        }
        return result;
    }
}
