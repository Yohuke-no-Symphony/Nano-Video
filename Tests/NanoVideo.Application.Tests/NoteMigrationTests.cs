using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class NoteMigrationTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void UpgradePreservesUnverifiedAssignmentsAndOriginalsWithoutGuessingAnInstance(int version)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var graph = new GraphAsset(Guid.NewGuid(), "示例", new(
                [new(Guid.NewGuid(), "MarchBars", "用户标签", 1, 2)], []));
            var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("旧文件") with
            {
                Graphs = [graph]
            });
            var manifest = JsonNode.Parse(File.ReadAllText(file.Path))!;
            manifest["FormatVersion"] = version;
            var id = Guid.NewGuid();
            var path = Path.Combine(root.FullName, "local.mid");
            File.WriteAllBytes(path, []);
            manifest["Assets"] = new JsonArray(new JsonObject
            {
                ["Id"] = id, ["Kind"] = "Midi", ["Path"] = path, ["Linked"] = true,
                ["MarchGroups"] = new JsonArray(-1, 3, 1), ["SuiteGroups"] = new JsonArray()
            });
            var original = manifest.ToJsonString();
            File.WriteAllText(file.Path, original);
            var opened = ProjectStore.Open(file.Path);
            Assert.Equal(original, File.ReadAllText(file.Path));
            Assert.Equal(4, opened.Document.FormatVersion);
            var node = opened.Document.Graphs.Single().Graph.Nodes.Single();
            Assert.Equal("GroupedBars", node.Kind);
            Assert.Equal("用户标签", node.Label);
            Assert.Null(node.GroupScheme);
            Assert.Equal("Stretch", node.Settings["Viewport"]);
            var saved = ProjectStore.Persist(opened);
            ProjectStore.Save(ProjectStore.Open(saved.Path));
            var backup = Assert.Single(Directory.GetDirectories(Path.Combine(file.DirectoryPath, "backup"), $"v{version}-*"));
            Assert.Equal(original, File.ReadAllText(Path.Combine(backup, Path.GetFileName(file.Path))));
            var asset = JsonNode.Parse(File.ReadAllText(file.Path))!["Assets"]![0]!;
            Assert.Equal(id, asset["Id"]!.GetValue<Guid>());
            Assert.Equal("[-1,3,1]", asset["MarchGroups"]!.ToJsonString());
            Assert.Null(asset["SuiteGroups"]);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
