using NanoVideo.Application.Library;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Export.Tests;

public sealed class BuiltinGroupCompilationTests
{
    [Fact]
    public void EachBuiltinGroupCompilesAsAnIndependentLayerWithoutProjectAssets()
    {
        var directory = Directory.CreateTempSubdirectory("nv-builtin-groups-");
        try
        {
            var library = new LibraryCatalog(directory.FullName);
            var groups = library.ListGroups().Where(item => item.BuiltIn).ToArray();
            Assert.Equal(8, groups.Length);
            foreach (var entry in groups)
            {
                var inserted = library.InsertGroup(entry, null, new([], []));
                Assert.Empty(inserted.Assets);
                var graph = inserted.Graph!;
                Assert.All(graph.Nodes, node =>
                {
                    Assert.Null(node.AssetId);
                    Assert.Empty(node.GroupScheme?.Assignments ?? []);
                });
                var open = Assert.Single(from node in graph.Nodes
                                         from port in node.Ports
                                         where port.IsOutput && port.Type == "Layer" &&
                                             !graph.Connections.Any(edge => edge.From == node.Id && edge.Output == port.Id)
                                         select (Node: node.Id, Port: port.Id));
                var output = Subgraphs.Port(false, "Output", "Layer", 0, 0);
                var generator = new GraphAsset(Guid.NewGuid(), entry.Name, new([.. graph.Nodes, output],
                    [.. graph.Connections, new(open.Node, open.Port, output.Id, "value")])) { Kind = GraphKind.Generator };
                var program = EffectGraphs.Compile<object>(generator, []);
                Assert.Equal(graph.Nodes.Length + 1, program.Nodes.Length);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
