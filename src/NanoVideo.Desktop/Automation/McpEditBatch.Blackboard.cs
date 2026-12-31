using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditBlackboard(ProjectDocument document, McpEditArguments input, string op)
    {
        var sequence = document.Sequence;
        var board = sequence.Blackboard;
        if (op == "variable_reset")
        {
            var clipId = input.Id("clipId");
            var reset = TimelineBlackboardEditor.ResetInputs(document, clipId);
            affected.Add(clipId);
            affected.UnionWith(board.Bindings.Except(reset.Blackboard.Bindings).Select(binding => binding.VariableId));
            results.Add(new { op, clipId });
            return document with { Sequence = reset };
        }
        var target = input.Has("objectId") ? new McpPropertyTarget(document, input) : null;
        var address = target is null ? null :
            new CompositionAddress(new(target.ObjectId, target.BindingKey(input.Text("field"))), target.InstancePath);
        if (target is not null)
        {
            target.CheckWritable();
            affected.Add(target.Outer?.Id ?? target.ObjectId);
        }
        else if (input.Has("field") || input.Has("instancePath"))
        {
            throw McpInputs.Invalid("objectId");
        }
        var previous = address is null ? null : board.Bindings.SingleOrDefault(b => b.Address == address);
        var id = op switch
        {
            "variable_add" => Register(input, Guid.NewGuid()),
            "variable_unbind" when !input.Has("variableId") => previous?.VariableId ??
                throw McpInputs.Invalid("field"),
            _ => input.Id("variableId")
        };
        var current = op == "variable_add" ? null : board.Variables.SingleOrDefault(v => v.Id == id)
            ?? throw Missing("variableId", id);
        var hasDefault = input.Has("value") || input.Has("text") || input.Has("assetId");
        switch (op)
        {
            case "variable_add":
            {
                var name = input.Text("name");
                TimelineVariable variable;
                CompositionField? source = null;
                if (target is not null)
                {
                    if (input.Has("kind") || input.Has("assetKind") || input.Has("choices"))
                    {
                        throw McpInputs.Invalid("kind");
                    }
                    source = target.BindingField(call.Studio, address!);
                    variable = TimelineBlackboardEditor.Create(source, name) with { Id = id };
                }
                else
                {
                    var kind = input.Kind<BlackboardKind>("kind");
                    if (input.Has("assetKind") != (kind == BlackboardKind.Asset) ||
                        input.Has("choices") != (kind == BlackboardKind.Enum))
                    {
                        throw McpInputs.Invalid("kind");
                    }
                    variable = new(id, name, kind, new())
                    {
                        AssetKind = input.Has("assetKind") ? input.Kind<AssetKind>("assetKind") : null,
                        Choices = input.Has("choices") ? Choices(input.Get("choices")) : []
                    };
                }
                variable = variable with
                {
                    IsPublic = input.Flag("isPublic", true),
                    DefaultValue = hasDefault || source is null ? VariableValue(input, variable) : variable.DefaultValue
                };
                sequence = TimelineBlackboardEditor.Add(document, variable);
                if (source is not null)
                {
                    sequence = TimelineBlackboardEditor.Bind(document with { Sequence = sequence }, id, address!, source);
                }
                break;
            }
            case "variable_update":
            {
                var original = current!;
                var kind = input.Has("kind") ? input.Kind<BlackboardKind>("kind") : original.Kind;
                if (input.Has("choices") && kind != BlackboardKind.Enum ||
                    input.Has("assetKind") && kind != BlackboardKind.Asset || kind != original.Kind && !hasDefault)
                {
                    throw McpInputs.Invalid("kind");
                }
                var variable = original with
                {
                    Name = input.Optional("name") ?? original.Name,
                    IsPublic = input.Flag("isPublic", original.IsPublic),
                    Kind = kind,
                    Choices = input.Has("choices") ? Choices(input.Get("choices")) : kind == original.Kind ? original.Choices : [],
                    AssetKind = input.Has("assetKind") ? input.Kind<AssetKind>("assetKind") :
                        kind == original.Kind ? original.AssetKind : null
                };
                if (hasDefault)
                {
                    variable = variable with { DefaultValue = VariableValue(input, variable) };
                }
                var index = input.Has("index") ? input.Integer("index") : (int?)null;
                if (index < 0 || index >= board.Variables.Length)
                {
                    throw McpInputs.Invalid("index");
                }
                sequence = TimelineBlackboardEditor.Update(document, variable, index);
                break;
            }
            case "variable_remove":
                sequence = TimelineBlackboardEditor.Remove(document, id);
                break;
            case "variable_bind":
                sequence = TimelineBlackboardEditor.Bind(document, id, address!, target!.BindingField(call.Studio, address!));
                break;
            case "variable_unbind":
                if (previous?.VariableId != id)
                {
                    throw McpInputs.Invalid("variableId");
                }
                sequence = TimelineBlackboardEditor.Unbind(document, address!);
                break;
        }
        affected.Add(id);
        if (previous is not null)
        {
            affected.Add(previous.VariableId);
        }
        results.Add(new { op, variableId = id, field = TimelineBlackboard.Key(id), address });
        return document with { Sequence = sequence };
    }

    private static string[] Choices(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() == 0)
        {
            throw McpInputs.Invalid("choices");
        }
        var choices = input.EnumerateArray().Select(item =>
            item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())
                ? item.GetString()! : throw McpInputs.Invalid("choices")).ToArray();
        return choices.Distinct(StringComparer.Ordinal).Count() == choices.Length
            ? choices : throw McpInputs.Invalid("choices");
    }

    private static BlackboardValue VariableValue(McpEditArguments input, TimelineVariable variable)
    {
        if (new[] { "value", "text", "assetId" }.Count(input.Has) != 1)
        {
            throw McpInputs.Invalid("value");
        }
        var value = variable.Kind switch
        {
            BlackboardKind.String => new BlackboardValue { Text = input.String(input.Has("text") ? "text" : "value") },
            BlackboardKind.Asset or BlackboardKind.Font when input.Has("assetId") =>
                new BlackboardValue { AssetId = input.MaybeId("assetId") },
            BlackboardKind.Boolean when input.Get("value").ValueKind is JsonValueKind.True or JsonValueKind.False =>
                new BlackboardValue { Value = input.Flag("value") ? 1 : 0 },
            BlackboardKind.Enum when input.Get("value").ValueKind == JsonValueKind.String =>
                new BlackboardValue { Value = Array.IndexOf(variable.Choices, input.String("value")) },
            _ => new BlackboardValue { Value = input.Value("value") }
        };
        return variable.Accepts(value) ? value : throw McpInputs.Invalid("value");
    }

    private ProjectDocument SetVariableInput(McpPropertyTarget target, McpEditArguments input, TimelineVariable variable, bool inherit)
    {
        var clipId = target.ObjectId;
        var next = inherit ? null : VariableValue(input, variable);
        var sequence = TimelineBlackboardEditor.SetInput(target.Root, clipId, variable.Id, next);
        results.Add(new
        {
            op = "property_set", objectId = clipId, variableId = variable.Id,
            field = TimelineBlackboard.Key(variable.Id), isOverride = !inherit
        });
        return target.Root with { Sequence = sequence };
    }
}
