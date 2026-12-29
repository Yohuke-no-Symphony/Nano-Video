namespace NanoVideo.Desktop.Automation;

internal static partial class McpEditSchema
{
    private static readonly Dictionary<string, (string[] Required, string[] Optional)> operations = CreateOperations();

    private static Dictionary<string, (string[] Required, string[] Optional)> CreateOperations()
    {
        Dictionary<string, (string[], string[])> commands = new()
        {
            ["track_add"] = (["name"], ["tempId", "kind", "index", "parentId"]),
            ["track_update"] = (["trackId"], ["name", "muted", "solo", "visible", "locked", "syncLock", "volume", "renderQueue"]),
            ["track_move"] = (["trackId", "index"], ["parentId"]),
            ["track_remove"] = (["trackId"], []),
            ["timeline_configure"] = ([], ["width", "height", "frameRate", "range"]),
            ["clip_insert"] = (["trackId", "start"], ["tempId", "assetId", "name", "kind", "duration", "sourceInSeconds",
                "speed", "streams", "text", "graphId", "compositionId", "placement"]),
            ["clip_move"] = (["clipId", "start"], ["trackId", "ripple", "overwrite"]),
            ["clip_trim"] = (["clipId", "duration"], ["start", "stretch", "ripple", "overwrite"]),
            ["clip_split"] = (["clipId", "time"], ["tempId"]),
            ["clip_delete"] = (["clipId"], ["ripple"]),
            ["text_set"] = (["clipId", "text"], []),
            ["marker_set"] = ([], ["markerId", "tempId", "name", "start", "duration", "kind", "color"]),
            ["marker_remove"] = (["markerId"], []),
            ["transition_set"] = (["leftId", "rightId", "duration"], ["transitionId", "graphId", "ripple", "tempId"]),
            ["transition_remove"] = (["leftId", "rightId"], ["transitionId", "ripple"]),
            ["node_add"] = (["graphId", "kind"], ["tempId", "x", "y", "label", "definitionId", "scriptId", "inputId",
                "portType", "defaultValue", "values", "operation", "variable", "collapsed"]),
            ["node_update"] = (["graphId", "nodeId"], ["x", "y", "label", "defaultValue", "values", "operation", "variable", "collapsed"]),
            ["node_remove"] = (["graphId", "nodeId"], []),
            ["edge_connect"] = (["graphId", "from", "output", "to", "input"], ["replace", "expected"]),
            ["edge_disconnect"] = (["graphId", "from", "output", "to", "input"], [])
        };
        AddPropertyCommands(commands);
        return commands;
    }

    static partial void AddPropertyCommands(Dictionary<string, (string[], string[])> commands);

    internal static void Validate(McpEditArguments input, string op)
    {
        if (!operations.TryGetValue(op, out var fields))
        {
            throw McpInputs.Invalid("op");
        }
        foreach (var key in fields.Required)
        {
            if (!input.Has(key))
            {
                throw McpInputs.Invalid(key);
            }
        }
        var seen = new HashSet<string>();
        foreach (var property in input.Data.EnumerateObject())
        {
            var key = property.Name;
            if (!seen.Add(key) || key != "op" && !fields.Required.Contains(key) && !fields.Optional.Contains(key))
            {
                throw McpInputs.Invalid(key);
            }
        }
    }

    internal static object Apply() => new
    {
        type = "object", additionalProperties = false, required = new[] { "scope", "operations" },
        properties = new
        {
            scope = Scope(), dryRun = new { type = "boolean" },
            operations = new { type = "array", minItems = 1, items = new { oneOf = operations.Select(pair =>
            {
                var properties = pair.Value.Required.Concat(pair.Value.Optional).ToDictionary(key => key, key => Field(key, pair.Key));
                properties["op"] = new { type = "string", @const = pair.Key };
                return new { type = "object", properties, additionalProperties = false,
                    required = pair.Value.Required.Prepend("op").ToArray() };
            }).ToArray() } }
        }
    };

    public static object History(bool write)
    {
        var fields = new Dictionary<string, object> { ["scope"] = Scope() };
        if (write)
        {
            fields.Add("expectedEditId", new { type = "string", format = "uuid" });
        }
        return new { type = "object", properties = fields, required = fields.Keys, additionalProperties = false };
    }

    public static object Scope() => new
    {
        type = "object", required = new[] { "kind" }, additionalProperties = false,
        properties = new { kind = new { type = "string", @enum = new[] { "timeline", "project" } },
            timelineId = new { type = "string", format = "uuid", description = "Required only for timeline scope." } }
    };

    internal static object Time() => new
    {
        type = "object", minProperties = 1, maxProperties = 1, additionalProperties = false,
        properties = new { frame = new { type = "integer", minimum = 0 }, seconds = new { type = "number", minimum = 0 },
            localSeconds = new { type = "number", minimum = 0 }, sourceSeconds = new { type = "number", minimum = 0 } }
    };

    private static object Field(string key, string op) => key switch
    {
        "kind" when op == "track_add" => new { type = "string", @enum = new[] { "standard", "group" } },
        "kind" when op == "marker_set" => new { type = "string", @enum = new[] { "point", "region", "chapter" } },
        "kind" when op == "clip_insert" => new { type = "string", description = "Use assetId for media, graphId for effect, compositionId for composition.",
            @enum = new[] { "text", "shape", "adjustment", "audio", "image", "video", "midi", "effect", "composition" } },
        "streams" => new { type = "string", @enum = new[] { "all", "audioOnly", "videoOnly" } },
        "placement" => new { type = "string", @enum = new[] { "place", "insert", "overwrite" } },
        "frameRate" => new { type = "object", properties = new { numerator = new { type = "integer", minimum = 1 },
            denominator = new { type = "integer", minimum = 1 } }, required = new[] { "numerator" } },
        "range" => new { type = "object", properties = new { start = Time(), end = new { anyOf = new[] { Time(), new { type = "null" } } },
            restartAnimation = new { type = "boolean" } } },
        "muted" or "solo" or "visible" or "locked" or "syncLock" or "ripple" or "overwrite" or "stretch" or "replace" or "enabled"
            => new { type = "boolean" },
        "index" or "width" or "height" or "color" => new { type = "integer", minimum = 0 },
        "renderQueue" => new { type = new[] { "integer", "null" } },
        "volume" or "speed" or "sourceInSeconds" or "x" or "y" => new { type = "number" },
        "start" or "time" or "duration" or "oldTime" => Time(),
        "parentId" => new { type = new[] { "string", "null" } },
        "collapsed" => new { type = "boolean" },
        "instancePath" => new { type = "array", items = new { type = "string" }, description = "Outer to inner composition clip IDs." },
        "source" => new { type = "object", properties = new { objectId = new { type = "string" }, field = new { type = "string" } },
            required = new[] { "objectId", "field" } },
        "component" => new { type = "string", @enum = new[] { "x", "y" } },
        "mode" => new { type = "string", @enum = new[] { "override", "inherit", "shared" } },
        "interpolation" or "interpolationY" => new { type = "string", @enum = new[] { "linear", "step", "smooth", "cubic" } },
        "channel" => new { type = "integer", minimum = 0, maximum = 3 },
        "inTangent" or "outTangent" or "inTangentY" or "outTangentY" or "weight" => new { type = "number" },
        "assetId" when op == "property_set" => new { type = new[] { "string", "null" } },
        "expected" => new { type = "object", required = new[] { "from", "output", "to", "input" },
            properties = new { from = new { type = "string" }, output = new { type = "string" },
                to = new { type = "string" }, input = new { type = "string" } } },
        "values" => new { type = "object", description = "Unconnected numeric or vector port ID to value." },
        "defaultValue" or "value" => new { type = new[] { "number", "object", "array" } },
        "tempId" => new { type = "string", description = "Unique non-UUID name for later operations in this batch." },
        _ => new { type = "string" }
    };
}
