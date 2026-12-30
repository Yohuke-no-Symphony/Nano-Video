using NanoVideo.Core.Vfx;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>内置图保持稳定的资源及端口 ID。复制到工程后采用副本自己的名称。</summary>
public static class VfxPresets
{
    private static readonly Dictionary<GraphAsset, GraphAsset> resources = new(ReferenceEqualityComparer.Instance);
    public static IReadOnlyList<GraphAsset> All { get; } = Load();

    public static string? NameId(GraphAsset asset) => resources.GetValueOrDefault(asset)?.Name;

    public static string? CategoryId(GraphAsset asset) => resources.GetValueOrDefault(asset)?.Category;

    public static string? PortId(GraphAsset asset, NodePort port) =>
        resources.TryGetValue(asset, out var original) && Guid.TryParseExact(port.Id, "N", out var id)
            ? original.Graph.Nodes.FirstOrDefault(n => n.Id == id && n.Kind is "GraphInput" or "GraphOutput")?.Label : null;

    public static GraphAsset Localize(GraphAsset asset) => resources.TryGetValue(asset, out var original)
        ? BuiltinVfxGraphs.Resolve(original, LanguageCatalog.Get) : asset;

    private static IReadOnlyList<GraphAsset> Load()
    {
        List<GraphAsset> result = [];
        foreach (var definition in BuiltinVfxGraphs.Definitions)
        {
            var asset = BuiltinVfxGraphs.Resolve(definition, LanguageCatalog.DefaultText);
            resources.Add(asset, definition);
            result.Add(asset);
        }
        return result.AsReadOnly();
    }
}
