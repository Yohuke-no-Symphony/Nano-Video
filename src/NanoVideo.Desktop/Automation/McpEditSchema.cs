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
            ["clip_empty_add"] = (["trackId", "start", "duration"], ["tempId", "name", "placement"]),
            ["mask_set"] = (["clipId", "enabled"], ["kind", "inverted"]),
            ["content_replace"] = (["clipId", "kind"], ["assetId", "sourceInSeconds", "speed", "streams", "text",
                "graphId", "generatorId", "compositionId", "detachAudio"]),
            ["generator_discard"] = (["clipId", "generatorId"], []),
            ["override_restore"] = (["clipId", "overrideId"], ["objectId", "field", "instancePath"]),
            ["override_discard"] = (["clipId", "overrideId"], []),
            ["clip_move"] = (["clipId", "start"], ["trackId", "ripple", "overwrite"]),
            ["clip_trim"] = (["clipId", "duration"], ["start", "stretch", "ripple", "overwrite"]),
            ["clip_split"] = (["clipId", "time"], ["tempId"]),
            ["clip_delete"] = (["clipId"], ["ripple"]),
            ["text_set"] = (["clipId", "text"], []),
            ["marker_set"] = ([], ["markerId", "tempId", "name", "start", "duration", "kind", "color", "alignment"]),
            ["variable_add"] = (["name"], ["kind", "value", "text", "assetId", "assetKind", "choices", "isPublic",
                "objectId", "field", "instancePath", "tempId"]),
            ["variable_update"] = (["variableId"], ["name", "kind", "value", "text", "assetId", "assetKind", "choices",
                "isPublic", "index"]),
            ["variable_reset"] = (["clipId"], []),
            ["variable_remove"] = (["variableId"], []),
            ["variable_bind"] = (["variableId", "objectId", "field"], ["instancePath"]),
            ["variable_unbind"] = (["objectId", "field"], ["variableId", "instancePath"]),
            ["marker_remove"] = (["markerId"], []),
            ["transition_set"] = (["leftId", "rightId", "duration"], ["transitionId", "graphId", "ripple", "tempId"]),
            ["transition_apply"] = (["clipId", "time", "graphId"], ["duration", "tolerance", "ripple", "tempId"]),
            ["transition_remove"] = (["leftId", "rightId"], ["transitionId", "ripple"]),
            ["graph_add"] = (["name"], ["kind", "sourceGraphId", "folderId", "tempId"]),
            ["graph_extract"] = (["name", "graphId", "nodeIds"], ["folderId", "tempId"]),
            ["node_add"] = (["graphId", "kind"], ["tempId", "x", "y", "label", "definitionId", "scriptId", "inputId",
                "portType", "defaultValue", "values", "operation", "variable", "collapsed", "shaderSettings"]),
            ["node_update"] = (["graphId", "nodeId"], ["x", "y", "label", "defaultValue", "values", "operation",
                "variable", "collapsed", "shaderSettings"]),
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
        "kind" when op == "graph_add" => new { type = "string", @enum = new[] { "generator", "filter", "transition",
            "property", "script", "shader", "vfx" } },
        "kind" when op is "variable_add" or "variable_update" => new { type = "string",
            @enum = new[] { "number", "vector2", "vector3", "vector4", "color", "boolean", "enum", "string", "asset", "font" },
            description = "Supply kind and one default (value, text or assetId), or infer and bind from objectId and field." },
        "choices" => new { type = "array", minItems = 1, items = new { type = "string" }, uniqueItems = true },
        "assetKind" => new { type = "string", @enum = new[] { "image", "audio", "video", "midi" } },
        "isPublic" or "alignment" => new { type = "boolean" },
        "value" when op is "variable_add" or "variable_update" =>
            new { type = new[] { "number", "object", "array", "boolean", "string" } },
        "kind" when op == "mask_set" => new { type = "string", @enum = new[] { "rectangle", "ellipse", "path" } },
        "kind" when op == "marker_set" => new { type = "string", @enum = new[] { "point", "region", "chapter" } },
        "kind" when op is "clip_insert" or "content_replace" => new { type = "string", description = "Use assetId for media, graphId for effect, compositionId for composition.",
            @enum = new[] { "empty", "text", "shape", "adjustment", "audio", "image", "video", "movie", "midi", "effect", "generator", "composition" } },
        "type" when op == "component_attach" => new { type = "string",
            description = "Use a role with operation=component_attach from list_component_types. Compiled C# components require scriptId." },
        "clipId" when op == "variable_reset" => new { type = "string",
            description = "Reset all public input values, keys, drivers, bakes and parent bindings on this composition clip." },
        "componentId" when op == "component_set" => new { type = "string",
            description = "Use an effect or script instance ID. Use the clip ID to enable or disable its content." },
        "overrideId" => new { type = "string",
            description = "Use the suspended override ID from get_clip. Restore to the original target or supply a compatible objectId, field and instancePath." },
        "generatorId" => new { type = "string",
            description = "Use a suspendedGenerators entry's id from get_clip. For content_replace set kind=generator and omit graphId." },
        "streams" => new { type = "string", @enum = new[] { "all", "audioOnly", "videoOnly" } },
        "placement" => new { type = "string", @enum = new[] { "place", "insert", "overwrite" } },
        "frameRate" => new { type = "object", properties = new { numerator = new { type = "integer", minimum = 1 },
            denominator = new { type = "integer", minimum = 1 } }, required = new[] { "numerator" } },
        "range" => new { type = "object", properties = new { start = Time(), end = new { anyOf = new[] { Time(), new { type = "null" } } },
            restartAnimation = new { type = "boolean" } } },
        "muted" or "solo" or "visible" or "locked" or "syncLock" or "ripple" or "overwrite" or "stretch" or "replace" or "enabled"
            or "local" or "detachAudio" or "inverted"
            => new { type = "boolean" },
        "index" or "width" or "height" or "color" => new { type = "integer", minimum = 0 },
        "renderQueue" => new { type = new[] { "integer", "null" } },
        "volume" or "speed" or "sourceInSeconds" or "x" or "y" => new { type = "number" },
        "start" or "time" or "duration" or "oldTime" or "tolerance" => Time(),
        "parentId" => new { type = new[] { "string", "null" } },
        "collapsed" => new { type = "boolean" },
        "instancePath" => new { type = "array", items = new { type = "string" }, description = "Outer to inner composition clip IDs." },
        "nodeIds" => new { type = "array", minItems = 1, uniqueItems = true, items = new { type = "string" } },
        "source" => new { type = "object", properties = new { objectId = new { type = "string" }, field = new { type = "string" } },
            required = new[] { "objectId", "field" } },
        "component" => new { type = "string", @enum = new[] { "x", "y", "z", "width", "height" } },
        "mode" => new { type = "string", @enum = new[] { "override", "inherit", "shared" } },
        "interpolation" or "interpolationY" or "interpolationZ" => new { type = "string", @enum = new[] { "linear", "step", "smooth", "cubic" } },
        "channel" => new { type = "integer", minimum = 0, maximum = 3 },
        "inTangent" or "outTangent" or "inTangentY" or "outTangentY" or "inTangentZ" or "outTangentZ" or "weight" => new { type = "number" },
        "assetId" when op is "property_set" or "variable_add" or "variable_update" => new { type = new[] { "string", "null" } },
        "graphId" or "materialId" when op == "component_rebind" => new { type = new[] { "string", "null" } },
        "expected" => new { type = "object", required = new[] { "from", "output", "to", "input" },
            properties = new { from = new { type = "string" }, output = new { type = "string" },
                to = new { type = "string" }, input = new { type = "string" } } },
        "values" => new { type = "object", description = "Unconnected numeric or vector port ID to value." },
        "shaderSettings" => new { type = "object", additionalProperties = false,
            description = "Shader graph metadata. Function nodes may refer to a project shader via scriptId.",
            properties = new { name = new { type = "string" }, group = new { type = "string" }, widget = new { type = "string" },
                minimum = new { type = "number" }, maximum = new { type = "number" }, function = new { type = "string" },
                sampler = new { type = "string" }, resource = new { type = "string" }, scriptId = new { type = "string" } } },
        "value" when op == "property_set" => new { type = new[] { "number", "object", "array", "boolean", "string" },
            description = "Script list edits use {action: insert|move|remove, id: stable element UUID, index?: zero-based position}." },
        "defaultValue" or "value" => new { type = new[] { "number", "object", "array" } },
        "tempId" => new { type = "string", description = "Unique non-UUID name for later operations in this batch." },
        _ => new { type = "string" }
    };
}
