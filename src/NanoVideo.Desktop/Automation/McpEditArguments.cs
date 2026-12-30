using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Automation;

internal sealed class McpEditArguments(JsonElement data, IReadOnlyDictionary<string, Guid>? names = null)
{
    public JsonElement Data => data;

    public bool Has(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out _);

    public JsonElement Get(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value)
        ? value : throw McpInputs.Invalid(key);

    public McpEditArguments Object(string key) => Get(key) is { ValueKind: JsonValueKind.Object } value
        ? new(value, names) : throw McpInputs.Invalid(key);

    public string String(string key) => Get(key) is { ValueKind: JsonValueKind.String } value
        ? value.GetString()! : throw McpInputs.Invalid(key);

    public string Text(string key) => McpInputs.Text(data, key);

    public string? Optional(string key) => McpInputs.OptionalText(data, key);

    public bool Flag(string key, bool fallback = false) => McpInputs.Flag(data, key, fallback);

    public int Integer(string key) => Get(key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number)
        ? number : throw McpInputs.Invalid(key);

    public double Number(string key) => Get(key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) &&
        double.IsFinite(number) ? number : throw McpInputs.Invalid(key);

    public PropertyValue Value(string key)
    {
        var field = Get(key);
        if (field.ValueKind == JsonValueKind.Number)
        {
            return new(Number(key));
        }
        if (field.ValueKind == JsonValueKind.Object)
        {
            var vector = Object(key);
            return field.EnumerateObject().Count() switch
            {
                2 => new(vector.Number("x"), vector.Number("y")),
                3 => new(vector.Number("x"), vector.Number("y"), vector.Number("z")),
                4 => new(vector.Number("x"), vector.Number("y"), vector.Number("z"), vector.Number("w")),
                _ => throw McpInputs.Invalid(key)
            };
        }
        if (field.ValueKind != JsonValueKind.Array || field.GetArrayLength() is < 1 or > 4)
        {
            throw McpInputs.Invalid(key);
        }
        Span<double> channels = stackalloc double[4];
        channels.Clear();
        var count = 0;
        foreach (var item in field.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out var value) || !double.IsFinite(value))
            {
                throw McpInputs.Invalid(key);
            }
            channels[count++] = value;
        }
        return new(channels[0], channels[1], channels[2], channels[3], count);
    }

    public T Kind<T>(string key) where T : struct, Enum
    {
        var raw = Text(key);
        return Enum.TryParse<T>(raw, true, out var value) && Enum.IsDefined(value) &&
            string.Equals(value.ToString(), raw, StringComparison.OrdinalIgnoreCase) ? value : throw McpInputs.Invalid(key);
    }

    public Guid Id(string key) => Resolve(Get(key), key);

    public Guid Resolve(JsonElement value, string key)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var name = value.GetString()!;
            if ((value.TryGetGuid(out var id) || Guid.TryParseExact(name, "N", out id)) && id != Guid.Empty)
            {
                return id;
            }
            if (names is not null && names.TryGetValue(name, out var created))
            {
                return created;
            }
        }
        throw new McpFailure("invalid_reference", $"Unknown identifier in {key}.", new { field = key });
    }

    public Guid? MaybeId(string key) => Has(key) && Get(key).ValueKind != JsonValueKind.Null ? Id(key) : null;

    public double Time(string key, FrameRate rate, double? origin = null, Clip? source = null)
    {
        var time = Object(key);
        if (time.Data.EnumerateObject().Count() != 1)
        {
            throw McpInputs.Invalid(key);
        }
        double seconds;
        if (time.Has("frame") && time.Get("frame") is { ValueKind: JsonValueKind.Number } number &&
            number.TryGetInt64(out var frame))
        {
            seconds = frame * (double)rate.Denominator / rate.Numerator;
        }
        else if (time.Has("seconds"))
        {
            seconds = time.Number("seconds");
        }
        else if (time.Has("localSeconds") && origin.HasValue)
        {
            seconds = origin.Value + time.Number("localSeconds");
        }
        else if (time.Has("sourceSeconds") && source is not null)
        {
            seconds = source.Start + (time.Number("sourceSeconds") - source.SourceIn) / source.Speed;
        }
        else
        {
            throw McpInputs.Invalid(key);
        }
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw McpInputs.Invalid(key);
        }
        return seconds;
    }

    public static Guid? Scope(JsonElement args)
    {
        var scope = new McpEditArguments(args).Object("scope");
        var id = scope.Text("kind") switch
        {
            "timeline" => (Guid?)scope.Id("timelineId"),
            "project" when !scope.Has("timelineId") => null,
            _ => throw McpInputs.Invalid("scope")
        };
        if (args.TryGetProperty("timelineId", out _) && McpInputs.Id(args, "timelineId") != id)
        {
            throw new McpFailure("mixed_history_scope", "Use a single timeline or the project for each batch.");
        }
        return id;
    }
}
