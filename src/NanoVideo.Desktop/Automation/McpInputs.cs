using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal static class McpInputs
{
    public static object Schema(string propertiesJson, params string[] required) =>
        new { type = "object", properties = JsonNode.Parse(propertiesJson)!.AsObject(), required, additionalProperties = false };

    public static object PageSchema(string propertiesJson, params string[] required)
    {
        var properties = JsonNode.Parse(propertiesJson)!.AsObject();
        properties.TryAdd("cursor", new JsonObject { ["type"] = "string" });
        properties.TryAdd("limit", new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 500 });
        return new { type = "object", properties, required, additionalProperties = false };
    }

    public static void CheckArguments(McpToolDefinition tool, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("arguments");
        }
        var declared = tool.InputSchema.GetProperty("properties");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in arguments.EnumerateObject())
        {
            var routing = pair.Name is "instanceId" or "projectId" or "windowId" ||
                !tool.ReadOnly && pair.Name is "requestId" or "expectedRevision";
            if (!seen.Add(pair.Name) || !routing && !declared.TryGetProperty(pair.Name, out _))
            {
                throw Invalid(pair.Name);
            }
        }
    }

    public static Guid Id(JsonElement args, string key) => OptionalId(args, key) ?? throw Invalid(key);

    public static Guid? OptionalId(JsonElement args, string key)
    {
        if (!args.TryGetProperty(key, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty)
        {
            throw Invalid(key);
        }
        return id;
    }

    public static string Text(JsonElement args, string key) => OptionalText(args, key) ?? throw Invalid(key);

    public static string? OptionalText(JsonElement args, string key)
    {
        if (!args.TryGetProperty(key, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw Invalid(key);
        }
        return value.GetString();
    }

    public static bool Flag(JsonElement args, string key, bool fallback = false)
    {
        if (!args.TryGetProperty(key, out var value))
        {
            return fallback;
        }
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Invalid(key);
    }

    public static string LocalPath(JsonElement args, string key)
    {
        var path = Text(args, key);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith("//", StringComparison.Ordinal) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw Invalid(key);
        }
        return Path.GetFullPath(path);
    }

    public static McpFailure Invalid(string key) => new("invalid_arguments", $"Invalid or missing argument: {key}.");
}
