namespace NanoVideo.Rendering;

internal sealed class ShaderResources
{
    private const string PREVIOUS = "previous_";
    private readonly Dictionary<string, string> formats = [];

    public bool Any => formats.Count > 0;

    public void Add(IReadOnlyDictionary<string, string> uniforms)
    {
        foreach (var (name, type) in uniforms)
        {
            if (name == "outputLayer" || !type.StartsWith("RW", StringComparison.Ordinal))
            {
                continue;
            }
            if (name.StartsWith(PREVIOUS, StringComparison.Ordinal) ||
                formats.TryGetValue(name, out var expected) && type[2..] != expected)
            {
                throw new InvalidDataException($"HLSL {type} {name}");
            }
            formats[name] = type[2..];
        }
    }

    public int? Source(string name, string type)
    {
        var previous = name.StartsWith(PREVIOUS, StringComparison.Ordinal);
        if (!formats.TryGetValue(previous ? name[PREVIOUS.Length..] : name, out var format))
        {
            return null;
        }
        if (format != type && (previous || type != "RW" + format))
        {
            throw new InvalidDataException($"HLSL {type} {name} ({format})");
        }
        return previous ? -3 : -2;
    }
}
