using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    partial void RegisterPropertyTools()
    {
        Register("get_properties", McpAccess.Read, "Inspect one object and optional field. Use timelineId with instancePath " +
            "for nested clip instances, omit timelineId for shared resources, or use graphId for a node. " +
            "For public inputs use the composition clip ID and field from get_timeline_blackboard. " +
            "time accepts frame, seconds, localSeconds or sourceSeconds. Never runs scripts.",
            PageSchema("""
                {"objectId":{"type":"string"},"timelineId":{"type":"string"},"graphId":{"type":"string"},
                 "field":{"type":"string"},"instancePath":{"type":"array","items":{"type":"string"}},
                 "time":{"type":"object","minProperties":1,"maxProperties":1,"additionalProperties":false,
                 "properties":{"frame":{"type":"integer","minimum":0},"seconds":{"type":"number","minimum":0},
                 "localSeconds":{"type":"number","minimum":0},"sourceSeconds":{"type":"number","minimum":0}}}}
                """, "objectId"), McpPropertyTools.ReadAsync);
        Register("list_keyframes", McpAccess.Read, "List the keys of one field with common vector timing, independent " +
            "tangents and interpolation. Each result includes local, timeline, frame and applicable source coordinates.",
            PageSchema("""
                {"objectId":{"type":"string"},"timelineId":{"type":"string"},"field":{"type":"string"},
                 "instancePath":{"type":"array","items":{"type":"string"}},
                 "timeDomain":{"enum":["localSeconds","seconds","frame","sourceSeconds"]}}
                """, "objectId", "timelineId", "field"), McpPropertyTools.ReadAsync);
        Register("list_graphs", McpAccess.Read, "List graph definitions, preset status, references and paths.",
            PageSchema("""{"kind":{"enum":["generator","filter","transition","subgraph","property","script","shader","shaderSubgraph","vfx"]}}"""), McpGraphTools.ReadAsync);
        Register("get_graph", McpAccess.Read, "Inspect graph nodes, settings, ports, wires, inputs and diagnostics.",
            Schema("""{"graphId":{"type":"string"}}""", "graphId"), McpGraphTools.ReadAsync);
        Register("list_node_types", McpAccess.Read, "Discover creatable built-in nodes, available script and subgraph definitions.",
            PageSchema("""{"graphId":{"type":"string"},"stage":{"enum":["vertex","pixel","compute","subgraph"]}}""", "graphId"),
            McpGraphTools.ReadAsync);
        Register("list_connection_targets", McpAccess.Read, "Inspect compatible endpoints and the input's current connection.",
            PageSchema("""
                {"graphId":{"type":"string"},"nodeId":{"type":"string"},"port":{"type":"string"},"isOutput":{"type":"boolean"}}
                """, "graphId", "nodeId", "port"), McpGraphTools.ReadAsync);
    }
}
