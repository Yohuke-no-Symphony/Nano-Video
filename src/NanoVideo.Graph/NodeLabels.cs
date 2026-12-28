using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class NodeLabels
{
    public static string KindId(string kind) => kind switch
    {
        "GraphInput" or "GraphOutput" => kind,
        "Subgraph" => "SubgraphInstance",
        "Number" => "SequenceValue",
        "Time" => "NodeTime",
        "Transform" => "SequenceLayerTransform",
        "Image" => "NodeInputPicture",
        "LayerProperties" => "NodeInputLayerProperties",
        "Code" or "Draw" or "Shader" => kind + "Item",
        _ => NodeCatalog.IsBuiltIn(kind) ? "NodeKind" + kind : kind
    };

    public static string OperationId(string kind, string key) =>
        kind == "Remap" && key == "Linear" ? "InterpolationLinear" : "Node" + kind + key;

    public static string? VariableId(VisualNode node)
    {
        if (!NodeInputs.HasName(node.Kind) || !string.IsNullOrWhiteSpace(node.Settings.GetValueOrDefault("Name")))
        {
            return null;
        }
        return node.Kind is "LoopInput" or "For" ? "NodeLoopNameDefault" : "NodeVariableNameDefault";
    }

    public static string? TitleId(VisualNode node) =>
        node.ScriptId is null && NodeCatalog.Kinds.TryGetValue(node.Kind, out var original) && node.Label == original
            ? KindId(node.Kind) : null;

    public static string? PortId(VisualNode node, NodePort port)
    {
        // Shader sockets are fixed even after the source has been registered as a project script.
        if (node.Kind is "Code" or "Draw" || (node.ScriptId is not null && node.Kind != "Shader"))
        {
            return null;
        }
        foreach (var (original, labelId) in NodeCatalog.PortsFor(node.Kind))
        {
            if (port.Id == original.Id && port.IsOutput == original.IsOutput &&
                port.Type == original.Type && port.Name == original.Name)
            {
                return labelId;
            }
        }
        return null;
    }

    public static string Title(VisualNode node) =>
        TitleId(node) is { } id ? LanguageCatalog.Get(id) : node.Label;

    public static string Variable(VisualNode node) =>
        VariableId(node) is { } id ? LanguageCatalog.Get(id) : NodeInputs.Name(node);

    public static string Port(VisualNode node, NodePort port) =>
        PortId(node, port) is { } id ? LanguageCatalog.Get(id) : port.Name;
}
