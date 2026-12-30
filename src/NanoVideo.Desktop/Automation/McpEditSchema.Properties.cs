namespace NanoVideo.Desktop.Automation;

internal static partial class McpEditSchema
{
    static partial void AddPropertyCommands(Dictionary<string, (string[], string[])> commands)
    {
        commands.Add("effect_attach", (["hostId"], ["graphId", "materialId", "tempId"]));
        commands.Add("effect_reorder", (["hostId", "effectId", "destinationId"], []));
        commands.Add("effect_remove", (["hostId", "effectId"], []));
        commands.Add("component_attach", (["hostId"], ["scriptId", "type", "graphId", "materialId", "tempId"]));
        commands.Add("component_set", (["hostId", "componentId"], ["enabled", "local", "start", "duration"]));
        commands.Add("component_reorder", (["hostId", "componentId", "destinationId"], []));
        commands.Add("component_rebind", (["hostId", "componentId"], ["scriptId", "graphId", "materialId"]));
        commands.Add("component_remove", (["hostId", "componentId"], []));
        commands.Add("property_set", (["objectId", "field"], ["instancePath", "value", "text", "assetId", "mode", "graphId"]));
        commands.Add("key_set", (["objectId", "field", "time", "value"], ["instancePath", "oldTime", "component",
            "interpolation", "interpolationY", "interpolationZ", "inTangent", "outTangent", "inTangentY", "outTangentY",
            "inTangentZ", "outTangentZ"]));
        commands.Add("key_move", (["objectId", "field", "oldTime", "time"], ["instancePath"]));
        commands.Add("key_remove", (["objectId", "field", "time"], ["instancePath"]));
        commands.Add("binding_set", (["objectId", "field"], ["instancePath", "bindingId", "tempId", "source",
            "operation", "value", "controllerId", "output", "channel", "weight", "enabled", "assetId", "mode"]));
        commands.Add("binding_remove", (["objectId", "field"], ["instancePath", "bindingId", "mode"]));
    }
}
