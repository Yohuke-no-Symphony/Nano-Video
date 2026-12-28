using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class TransitionPresets
{
    // Copies can retain node IDs and names. Only the original built-in assets own localization metadata.
    private static readonly Dictionary<GraphAsset, GraphAsset> resources = new(ReferenceEqualityComparer.Instance);

    public static IReadOnlyList<GraphAsset> All { get; } = Load();
    public static ILookup<string, GraphAsset> ByCategory { get; } = All.ToLookup(preset => resources[preset].Category);

    public static string? NameId(GraphAsset preset) => resources.GetValueOrDefault(preset)?.Name;
    public static string? CategoryId(GraphAsset preset) => resources.GetValueOrDefault(preset)?.Category;

    /// <summary>Returns the localization ID of a public port produced by Subgraphs.Ports.</summary>
    public static string? PortId(GraphAsset preset, NodePort port)
    {
        if (!resources.TryGetValue(preset, out var definition) || !Guid.TryParseExact(port.Id, "N", out var nodeId))
        {
            return null;
        }
        return definition.Graph.Nodes.FirstOrDefault(node =>
            node.Id == nodeId && node.Kind is "GraphInput" or "GraphOutput")?.Label;
    }

    public static GraphAsset Localize(GraphAsset preset) => resources.TryGetValue(preset, out var definition)
        ? Resolve(definition, LanguageCatalog.Get) : preset;

    private static GraphAsset Resolve(GraphAsset definition, Func<string, string> text) => definition with
    {
        Name = text(definition.Name),
        Category = text(definition.Category),
        Graph = definition.Graph with
        {
            Nodes = definition.Graph.Nodes.Select(node => node with
            {
                Label = text(node.Label),
                Ports = node.Ports.Select(port => port with { Name = text(port.Name) }).ToArray()
            }).ToArray()
        }
    };

    private static IReadOnlyList<GraphAsset> Load()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Presets", "Transitions");
        List<GraphAsset> graphs = [];
        foreach (var path in Directory.EnumerateFiles(directory, "*.nvgraph").Order(StringComparer.Ordinal))
        {
            var definition = JsonSerializer.Deserialize<GraphAsset>(File.ReadAllBytes(path))
                ?? throw new InvalidDataException(LanguageCatalog.Format("TransitionInvalidFile", Path.GetFileName(path)));
            var graph = Resolve(definition, LanguageCatalog.DefaultText);
            resources.Add(graph, definition);
            graphs.Add(graph);
        }
        if (graphs.Count != 30 || graphs.Select(g => g.Id).Distinct().Count() != graphs.Count ||
            graphs.Any(g => g.Kind != GraphKind.Transition || g.Id == Guid.Empty))
        {
            throw new InvalidDataException(LanguageCatalog.Get("TransitionInvalidPresets"));
        }
        return graphs.AsReadOnly();
    }
}
