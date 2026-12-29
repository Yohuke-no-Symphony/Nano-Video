using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class DrawResourceVersionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-version-draw-");

    [Fact]
    public async Task NestedDrawKeepsOnlyTheLiveStyleAndItsFontEvenWhenOtherIdsAreMentioned()
    {
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Typeface.ttf", "");
        Directory.CreateDirectory(Path.Combine(root.FullName, "Assets"));
        File.WriteAllBytes(Path.Combine(root.FullName, font.Path), [1, 2, 3]);
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = font.Id });
        var unused = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = Guid.NewGuid() });
        var source = $$"""
            // Other example: TextStyleId = Guid.Parse("{{unused.Id}}")
            _ = Guid.Parse("{{unused.Id}}"); // @resource {{unused.Id}}
            _ = "// @resource {{unused.Id}}";
            const string name = "{{style.Id:D}}";
            var title = new Guid(name);
            return new DrawCommand(0, 0, 20, 8, 1) { TextStyleId = (title) };
            """;
        var project = Project(source, [
            font,
            new(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style)),
            new(unused.Id, "Assets/MissingFont.nvstyle", JsonSerializer.Serialize(unused))
        ]);
        var version = await new ProjectVersions(project).SaveAsync("named");
        Assert.Contains(version.Dependencies, item => item.Id == style.Id);
        Assert.Contains(version.Dependencies, item => item.Id == font.Id && item.Stored);
        Assert.DoesNotContain(version.Dependencies, item => item.Id == unused.Id);
        Assert.Empty(version.Dependencies.Where(item => item.Kind == "Media").Select(item => item.Id));
    }

    [Fact]
    public async Task MissingDeclaredResourceFailsOnlyForAnActiveDrawAndDoesNotReplaceTrustedHistory()
    {
        var id = Guid.NewGuid();
        var source = $"// @resource {id:D}\nreturn new DrawCommand(0, 0, 20, 8, 1);";
        var project = Project(source, []);
        var track = project.Document.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        var disabled = clip with { Generator = clip.Generator! with { Enabled = false } };
        var inactive = project with
        {
            Document = project.Document with { Sequence = new() { Tracks = [track with { Clips = [disabled] }] } }
        };
        var saved = await new ProjectVersions(inactive).SaveAsync("named");
        var store = new ProjectVersions(project);
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("named"));
        Assert.Contains(id.ToString(), failure.Message);
        Assert.Equal(saved.Id, store.References()["named"]);
        Assert.Equal(saved.Id, (await store.VerifyAsync(saved.Id)).Id);
    }

    private ProjectFile Project(string source, ProjectResource[] resources)
    {
        var live = new ScriptAsset(Guid.NewGuid(), "Draw", "Live", source, []);
        var disconnected = new ScriptAsset(Guid.NewGuid(), "Draw", "Disconnected",
            $"// @resource {Guid.NewGuid()}\nreturn new DrawCommand(0, 0, 3, 3, 1);", []);
        var port = new VisualNode(Guid.NewGuid(), "GraphOutput", "Layer", 0, 0);
        var unusedPort = port with { Id = Guid.NewGuid() };
        var child = new GraphAsset(Guid.NewGuid(), "Child", new([live.AsNode(), disconnected.AsNode(), port, unusedPort],
            [new(live.Id, "layer", port.Id, "value"), new(disconnected.Id, "layer", unusedPort.Id, "value")]))
        {
            Kind = GraphKind.Subgraph, Path = "Assets/Child.nvgraph"
        };
        var instance = new VisualNode(Guid.NewGuid(), "Subgraph", "Child", 0, 0) { GraphId = child.Id };
        var output = port with { Id = Guid.NewGuid() };
        var graph = new GraphAsset(Guid.NewGuid(), "Parent", new([instance, output],
            [new(instance.Id, port.Id.ToString("N"), output.Id, "value")]))
        {
            Kind = GraphKind.Generator, Path = "Assets/Parent.nvgraph"
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), graph.Id) };
        var layer = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        return new(Path.Combine(root.FullName, "Draw.nvproj"), new ProjectDocument("Draw", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [layer] },
            Graphs = [child, graph], Scripts = [live, disconnected], Resources = resources
        });
    }

    public void Dispose() => root.Delete(true);
}
