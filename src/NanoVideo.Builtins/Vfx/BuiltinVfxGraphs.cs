using System.Text.Json;
using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Vfx;

/// <summary>Built-in VFX files use the standard graph format. The editor and version snapshots read stable IDs and public ports from the same definitions.</summary>
public static class BuiltinVfxGraphs
{
    public static IReadOnlyList<GraphAsset> Definitions { get; } = Load();

    public static GraphAsset Resolve(GraphAsset original, Func<string, string> text) => original with
    {
        Name = text(original.Name),
        Category = text(original.Category),
        Graph = original.Graph with
        {
            Nodes = original.Graph.Nodes.Select(node => node with
            {
                Label = text(node.Label),
                Ports = node.Ports.Select(p => p with { Name = text(p.Name) }).ToArray()
            }).ToArray()
        }
    };

    private static IReadOnlyList<GraphAsset> Load()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Presets", "Vfx");
        var ids = new HashSet<Guid>();
        List<GraphAsset> result = [];
        foreach (var path in Directory.EnumerateFiles(directory, "*.nvgraph").Order(StringComparer.Ordinal))
        {
            var definition = JsonSerializer.Deserialize<GraphAsset>(File.ReadAllBytes(path));
            if (definition is not { Kind: GraphKind.Vfx } || definition.Id == Guid.Empty || !ids.Add(definition.Id))
            {
                throw new InvalidDataException(path);
            }
            result.Add(definition);
        }
        return result.AsReadOnly();
    }
}
