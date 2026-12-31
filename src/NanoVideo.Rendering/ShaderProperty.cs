using System.Globalization;
using System.Text.RegularExpressions;

namespace NanoVideo.Rendering;

public sealed record ShaderProperty(string Name, string Type, string Title, string Group, string Widget,
    float[] Defaults, float? Minimum, float? Maximum)
{
    public string[] Options { get; init; } = [];
    public bool IsTextureSlot => Type == "Texture2D" && Widget is not ("gradient" or "curve");
    public bool IsNumeric => Type is not ("Texture2D" or "SamplerState" or "RWTexture2D") && Defaults.Length > 0;

    public bool AcceptsValue(int components) => Type.StartsWith("StructuredBuffer<", StringComparison.Ordinal) ||
        IsNumeric && Defaults.Length == components;

    private static readonly Regex metadata = new("""//\s*@(\w+)\s*(?:"([^"]*)")?([^\r\n]*)""");
    private static readonly Regex declaration = new(@"^\s*(?:uniform\s+)?(?:\w+)(?:<[^>]+>)?\s+(\w+)\s*[;:=]");
    private static readonly HashSet<string> reserved =
    [
        "resolution", "time", "energy", "motion", "tint", "bandCount", "progress", "chapter", "chapterTime",
        "chapterProgress", "anchor", "clipTime", "sourceTime", "inputLayer", "inputLayerB", "score", "spectrum",
        "outputLayer", "input", "inputB", "series", "layer", "elementCount"
    ];

    public static ShaderProperty[] Reflect(string source, RuntimeEffectPass pass)
    {
        var descriptions = new Dictionary<string, (string Group, Match? Info)>();
        var group = "";
        Match? pending = null;
        foreach (var line in source.Split('\n'))
        {
            if (metadata.Match(line) is { Success: true } match)
            {
                if (match.Groups[1].Value == "group")
                {
                    group = match.Groups[2].Value;
                }
                else
                {
                    pending = match;
                }
            }
            if (declaration.Match(line) is { Success: true } property)
            {
                descriptions[property.Groups[1].Value] = (group, pending);
                pending = null;
            }
        }
        List<ShaderProperty> result = [];
        var resources = new ShaderResources();
        resources.Add(pass.Uniforms);
        foreach (var (name, type) in pass.Uniforms.Where(pair => !reserved.Contains(pair.Key) &&
            Core.Frames.TextTimingShader.FieldType(pair.Key) is null))
        {
            if (resources.Source(name, type) is not null)
            {
                continue;
            }
            var (category, info) = descriptions.GetValueOrDefault(name);
            if (type.StartsWith("StructuredBuffer<", StringComparison.Ordinal))
            {
                result.Add(new(name, type, name, category ?? "", "hide", [], null, null));
                continue;
            }
            var widget = info?.Groups[1].Value ?? type;
            var title = info?.Groups[2].Value;
            var args = info?.Groups[3].Value ?? "";
            string Field(string key) => Regex.Match(args, @"\b" + key + @"\s*=\s*(\([^\)]*\)|\S+)").Groups[1].Value;
            float? Number(string text) => float.TryParse(text, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : null;
            var fallback = Field("default");
            var values = new float[type switch { "float2" => 2, "float3" => 3, "float4" => 4, _ => 1 }];
            if (fallback.StartsWith('#') && fallback.Length is 7 or 9 && values.Length >= 3 &&
                uint.TryParse(fallback[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color))
            {
                values[0] = (color >> 16 & 255) / 255f;
                values[1] = (color >> 8 & 255) / 255f;
                values[2] = (color & 255) / 255f;
                if (values.Length == 4)
                {
                    values[3] = fallback.Length == 7 ? 1 : (color >> 24) / 255f;
                }
            }
            else
            {
                var components = fallback.Trim('(', ')').Split(',');
                for (var i = 0; i < Math.Min(components.Length, values.Length); i++)
                {
                    values[i] = Number(components[i]) ?? (components[i] == "true" ? 1 : 0);
                }
            }
            if (name.EndsWith("_ST", StringComparison.Ordinal) && type == "float4" && fallback.Length == 0)
            {
                values = [1, 1, 0, 0];
            }
            result.Add(new(name, type, string.IsNullOrEmpty(title) ? name : title, category ?? "", widget, values,
                Number(Field("min")), Number(Field("max")))
            {
                Options = Field("options").Trim('(', ')').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            });
        }
        return [.. result];
    }
}
