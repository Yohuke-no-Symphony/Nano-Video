using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument SetScriptField(McpPropertyTarget target, ScriptPort field, McpEditArguments args, bool inherit)
    {
        var component = target.Component!;
        var sequence = ComponentEdits.Change(target.Document.Sequence, target.Clip?.Id ?? target.Track.Id, component.Id, Edit);
        results.Add(new
        {
            op = "property_set", objectId = component.Id, field = field.Id, mode = inherit ? "inherit" : "override"
        });
        return target.Document with { Sequence = sequence };

        ScriptComponent Edit(ScriptComponent current)
        {
            if (inherit)
            {
                return ComponentValues.Reset(current, field);
            }
            var raw = args.Has("text") ? args.Get("text") : args.Get("value");
            if (field.Type == "List" && args.Has("value"))
            {
                var edit = args.Object("value");
                var id = edit.Id("id");
                var action = edit.Text("action");
                if (edit.Data.EnumerateObject().Any(prop => prop.Name is not ("id" or "action" or "index")))
                {
                    throw McpInputs.Invalid("value");
                }
                return action switch
                {
                    "insert" => ComponentValues.Insert(current, field, id, edit.Has("index") ? edit.Integer("index") : null),
                    "move" => ComponentValues.Move(current, field, id, edit.Integer("index")),
                    "remove" when !edit.Has("index") => ComponentValues.Remove(current, field, id),
                    _ => throw McpInputs.Invalid("value")
                };
            }
            if (field.Type == "Series" && raw.ValueKind == JsonValueKind.Array)
            {
                var data = raw.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Number &&
                    item.TryGetSingle(out var sample) && float.IsFinite(sample) ? sample : throw McpInputs.Invalid("value")).ToArray();
                return current with { Series = new(current.Series) { [field.Id] = data } };
            }
            var text = raw.ValueKind switch
            {
                JsonValueKind.True when field.Type == "Boolean" => "true",
                JsonValueKind.False when field.Type == "Boolean" => "false",
                JsonValueKind.String when field.Type is "Enum" or "String" => raw.GetString()!,
                _ => throw McpInputs.Invalid("value")
            };
            var value = new ComponentLiteral(field.Type, text);
            return ComponentValues.Valid(field, value) ? ComponentValues.Set(current, field, value) :
                throw McpInputs.Invalid("value");
        }
    }
}
