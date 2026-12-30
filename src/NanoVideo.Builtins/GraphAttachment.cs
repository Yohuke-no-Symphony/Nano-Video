namespace NanoVideo.Core.Graph;

/// <summary>Defines which graph interfaces the timeline can provide without a parent graph.</summary>
public static class GraphAttachment
{
    extension(GraphAsset asset)
    {
        // A graph's creation template does not limit references. Only timeline attachments require a matching root output.
        public bool HasTimelineOutput => asset.Kind switch
        {
            GraphKind.Shader => asset.Graph.Nodes.Count(node => node.Kind == "ShaderPixel") == 1 &&
                asset.Graph.Nodes.Count(node => node.Kind == "ShaderVertex") <= 1,
            GraphKind.Property or GraphKind.Script => asset.Graph.Nodes.Any(node => node.Kind == "GraphOutput"),
            GraphKind.Generator or GraphKind.Filter or GraphKind.Transition or GraphKind.Vfx =>
                asset.Graph.Nodes.Count(node => node.Kind == "GraphOutput" && node.Ports is [{ Type: "Layer", IsOutput: false }]) == 1 &&
                asset.Graph.Nodes.All(node => node.Kind != "GraphInput" ||
                    node.Ports is [{ Type: var type }] && asset.SupportsTimelineInput(type)),
            _ => false
        };

        // Materials, sequences and intermediate particle stages require parent graph wiring that the timeline cannot supply.
        public bool SupportsTimelineInput(string type) => asset.Kind == GraphKind.Vfx
            ? type is "Number" or "Vector2" or "Layer" or "Notes"
            : type is "Number" or "Vector2" or "Vector3" or "Vector4" or "Layer" or "Audio" or "Notes";
    }
}
