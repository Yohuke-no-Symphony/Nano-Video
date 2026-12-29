using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests.Library;

public sealed class LibraryRoundTripTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-library-");
    private readonly LibraryCatalog catalog;

    public LibraryRoundTripTests()
    {
        catalog = new(root.FullName, Path.Combine(root.FullName, "app"));
    }

    [Fact]
    public void PersonalTemplateRemainsPortableAfterDeletingTheSourceDirectoryAndLibraryCopy()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原工程"));
        var wave = Path.Combine(project.DirectoryPath, "外部音频.wav");
        File.WriteAllBytes(wave, [1, 2, 3]);
        project = AssetCatalog.Import(project, wave, link: true);
        var chapter = new TimelineMarker(Guid.NewGuid(), "章节", 4.5, MarkerKind.Chapter);
        project = project with
        {
            Document = project.Document with { Sequence = new() { Markers = [chapter] }, MasterId = project.Document.Assets[0].Id, Export = new(Hevc: true) }
        };
        var template = catalog.SaveTemplate("个人舞台", project);
        Assert.True(Assert.Single(project.Document.Assets).Linked);
        Assert.DoesNotContain(root.FullName, File.ReadAllText(template.Path));
        Directory.Delete(project.DirectoryPath, true);
        Assert.Equal(template, Assert.Single(catalog.ListTemplates()));
        var created = catalog.CreateProject(template, root.FullName, "独立副本");
        catalog.Delete(template);
        var opened = ProjectStore.Open(created.Path);
        Assert.Equal(chapter, Assert.Single(opened.Document.Sequence.Markers));
        Assert.True(opened.Document.Export.Hevc);
        var audio = Assert.Single(opened.Document.Assets);
        Assert.False(audio.Linked);
        Assert.Equal(audio.Id, opened.Document.MasterId);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(AssetCatalog.Resolve(opened, audio)));
        Assert.Empty(catalog.ListTemplates());
    }

    [Fact]
    public void GroupRetainsSourceBindingsAndInternalEdgesButUsesFreshIdentitiesOnEachInsertion()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("制作"));
        var image = Path.Combine(root.FullName, "曲绘.png");
        var wave = Path.Combine(root.FullName, "音频.wav");
        File.WriteAllBytes(image, [4, 5, 6]);
        File.WriteAllBytes(wave, [0]);
        file = AssetCatalog.Import(AssetCatalog.Import(file, image), wave);
        var asset = file.Document.Assets[0];
        var group = Guid.NewGuid();
        VisualNode input = new(Guid.NewGuid(), "Image", "背景", 5, 10) { GroupId = group, AssetId = asset.Id };
        VisualNode shader = new(Guid.NewGuid(), "Shader", "色彩", 205, 10)
        {
            GroupId = group,
            Gain = 0.75,
            Source = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return (float4)1; }",
            Ports = [new("input", "画面", "Layer", false)],
            Settings = new() { ["mode"] = "linear" }
        };
        VisualNode output = new(Guid.NewGuid(), "Output", "输出", 500, 10);
        NodeGraph graph = new([input, shader, output],
            [new(input.Id, "layer", shader.Id, "input"), new(shader.Id, "layer", output.Id, "layer")]);
        var entry = catalog.SaveGroup("颜色处理", file, graph, new HashSet<Guid> { input.Id, shader.Id });
        Assert.Equal(entry, Assert.Single(catalog.ListGroups()));
        Directory.Delete(file.DirectoryPath, true);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("目标"));
        var first = catalog.InsertGroup(entry, target, new([], []), 400, 200);
        Assert.Null(first.MasterId);
        Assert.Single(first.Assets);
        Assert.NotEqual(asset.Id, first.Assets[0].Id);
        var source = first.Graph!.Nodes[0];
        var effect = first.Graph.Nodes[1];
        Assert.Equal(first.Assets[0].Id, source.AssetId);
        Assert.Equal(400, source.X);
        Assert.Equal(200, source.Y);
        Assert.Equal(600, effect.X);
        Assert.Equal(shader.Source, effect.Source);
        Assert.Equal(shader.Gain, effect.Gain);
        Assert.Equal(shader.Ports, effect.Ports);
        Assert.Equal(source.GroupId, effect.GroupId);
        Assert.NotEqual(group, source.GroupId);
        Assert.Equal(new Connection(source.Id, "layer", effect.Id, "input"), Assert.Single(first.Graph.Connections));
        effect.Settings["mode"] = "new";
        var second = catalog.InsertGroup(entry, target with { Document = first }, first.Graph);
        Assert.Equal(4, second.Graph!.Nodes.DistinctBy(node => node.Id).Count());
        Assert.Equal(2, second.Graph.Nodes.DistinctBy(node => node.GroupId).Count());
        Assert.Equal(2, second.Assets.DistinctBy(item => item.Id).Count());
        Assert.Equal("linear", second.Graph.Nodes[^1].Settings["mode"]);
        Assert.Equal(2, second.Graph.Connections.Length);
        catalog.Delete(entry);
        Assert.All(second.Assets, item => Assert.True(File.Exists(AssetCatalog.Resolve(target, item))));
    }

    [Fact]
    public void BuiltInEntriesAreReadOnlyAndLocalAssetLinksAreRejected()
    {
        var folder = Path.Combine(root.FullName, "app", "Templates", "Builtin");
        JsonFile.Write(Path.Combine(folder, "舞台.nvproj"), ProjectDocument.CreateDefault("舞台"));
        var legacy = Path.Combine(folder, "旧舞台.nvproj");
        File.WriteAllText(legacy, """{"FormatVersion":2}""");
        var entry = Assert.Single(catalog.ListTemplates());
        Assert.Equal("""{"FormatVersion":2}""", File.ReadAllText(legacy));
        Assert.True(entry.BuiltIn);
        Assert.Throws<InvalidOperationException>(() => catalog.Delete(entry));
        Assert.Throws<InvalidDataException>(() => catalog.Delete(entry with { BuiltIn = false }));
        var loaded = catalog.OpenTemplate(entry);
        ProjectAsset link = new(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "a.wav"), true);
        JsonFile.Write(entry.Path, loaded.Document with { Assets = [link] });
        Assert.Throws<InvalidDataException>(() => catalog.OpenTemplate(entry));
        Assert.True(File.Exists(entry.Path));
    }

    [Fact]
    public void MissingInputsDoNotLeaveHalfSavedPackagesOrOverwritePresets()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("空工程"));
        var saved = catalog.SaveTemplate("同名", project);
        Assert.Throws<IOException>(() => catalog.SaveTemplate("同名", project));
        var missing = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, Path.Combine(root.FullName, "丢失.mid"), true);
        var broken = project with { Document = project.Document with { Assets = [missing] } };
        Assert.Throws<FileNotFoundException>(() => catalog.SaveTemplate("未完成", broken));
        Assert.Equal(saved, Assert.Single(catalog.ListTemplates()));
        Assert.False(Directory.EnumerateDirectories(root.FullName, ".saving-*", SearchOption.AllDirectories).Any());
    }

    public void Dispose()
    {
        root.Delete(true);
    }
}
