using System.Text.Json.Nodes;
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
    public void InstalledAndBundledTemplatesReadTheSameCategoryMetadataWithoutSharingTrust()
    {
        const string NAME = "Builtin.LibraryRingAndBars";
        var project = ProjectCreationService.Create(Path.Combine(root.FullName, "Library", "Templates"),
            ProjectDocument.CreateDefault(NAME));
        var manifest = JsonNode.Parse(File.ReadAllText(project.Path))!.AsObject();
        manifest["TemplateCategory"] = new JsonArray(" 视觉 ", "", " / ", "包装", " 片头 ");
        manifest["TemplateOrder"] = -10;
        manifest["TemplateHint"] = "  自定义文字  ";
        manifest["PreviewSeconds"] = 0;
        manifest["BuiltIn"] = true;
        JsonFile.Write(project.Path, manifest);
        var builtin = Path.Combine(root.FullName, "app", "Templates", "Builtin", "Title.nvproj");
        manifest["TemplateCategory"] = " /视觉 / 包装// 片头 /";
        manifest["TemplateHint"] = "VideoReplaceHint";
        JsonFile.Write(builtin, manifest);

        var entries = catalog.ListTemplates();
        Assert.Equal(2, entries.Count);
        Assert.Equal(entries, catalog.ListTemplates());
        Assert.All(entries, entry =>
        {
            Assert.Equal("视觉/包装/片头", entry.TemplateCategory);
            Assert.Equal(-10, entry.TemplateOrder);
            Assert.Equal(0, entry.PreviewSeconds);
        });
        var personal = entries.Single(entry => !entry.BuiltIn);
        Assert.Equal(NAME, personal.Name);
        Assert.Equal("自定义文字", personal.TemplateHint);
        Assert.Equal("VideoReplaceHint", entries.Single(entry => entry.BuiltIn).TemplateHint);
        Assert.Throws<InvalidDataException>(() => catalog.OpenTemplate(personal with { BuiltIn = true }));
        var created = catalog.CreateProject(personal, root.FullName, "新工程");
        Assert.Equal("新工程", ProjectStore.Open(created.Path).Document.Name);
    }

    [Fact]
    public void InvalidOptionalMetadataFallsBackWithoutHidingValidProjectsOrAffectingGroups()
    {
        var path = catalog.TargetPath("已安装", true);
        var group = catalog.TargetPath("节点组", false);
        JsonFile.Write(path, new
        {
            FormatVersion = ProjectDocument.CURRENT_VERSION, TemplateCategory = 42, TemplateOrder = double.MaxValue,
            TemplateHint = "   ", PreviewSeconds = -1
        });
        JsonFile.Write(group, new
        {
            FormatVersion = ProjectDocument.CURRENT_VERSION, TemplateCategory = "无效/分组", TemplateOrder = 1,
            TemplateHint = "不适用", PreviewSeconds = 2
        });
        JsonFile.Write(catalog.TargetPath("旧版本", true), new { FormatVersion = -1 });
        var broken = catalog.TargetPath("损坏", true);
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        File.WriteAllText(broken, "{");
        Assert.Equal(new LibraryEntry("已安装", path, false, true), Assert.Single(catalog.ListTemplates()));
        Assert.Equal(new LibraryEntry("节点组", group, false, false), Assert.Single(catalog.ListGroups()));
    }

    [Fact]
    public void InstalledTemplateLinksCannotRedirectListingOpeningOrDeletion()
    {
        var original = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("外部"));
        var path = catalog.TargetPath("外部", true);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        try
        {
            Directory.CreateSymbolicLink(folder, original.DirectoryPath);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            // Symlink creation requires an explicit privilege on Windows without Developer Mode.
            return;
        }
        Assert.Empty(catalog.ListTemplates());
        Directory.Delete(folder);
        Directory.CreateDirectory(folder);
        File.CreateSymbolicLink(path, original.Path);
        Assert.Empty(catalog.ListTemplates());
        var entry = new LibraryEntry("外部", path, false, true);
        Assert.Throws<InvalidDataException>(() => catalog.OpenTemplate(entry));
        Assert.Throws<InvalidDataException>(() => catalog.Delete(entry));
        Assert.True(File.Exists(original.Path));
    }

    [Fact]
    public void PersonalTemplateRemainsPortableAfterDeletingTheSourceDirectoryAndLibraryCopy()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原工程"));
        var wave = Path.Combine(project.DirectoryPath, "外部音频.wav");
        File.WriteAllBytes(wave, [1, 2, 3]);
        project = AssetCatalog.Import(project, wave);
        var chapter = new TimelineMarker(Guid.NewGuid(), "章节", 4.5, MarkerKind.Chapter);
        var sound = new Clip(Guid.NewGuid(), "环境声", ClipKind.Audio, 0, 5) { AssetId = project.Document.Assets[0].Id };
        var track = new Track(Guid.NewGuid(), "声音", TrackKind.Standard) { Clips = [sound] };
        project = project with
        {
            Document = project.Document with { Sequence = new() { Tracks = [track], Markers = [chapter] }, Export = new(Hevc: true) }
        };
        var template = catalog.SaveTemplate("个人舞台", project);
        Assert.StartsWith("Assets/", Assert.Single(project.Document.Assets).Path);
        Assert.DoesNotContain(root.FullName, File.ReadAllText(template.Path));
        Directory.Delete(project.DirectoryPath, true);
        Assert.Equal(template, Assert.Single(catalog.ListTemplates()));
        var created = catalog.CreateProject(template, root.FullName, "独立副本");
        catalog.Delete(template);
        var opened = ProjectStore.Open(created.Path);
        Assert.Equal(chapter, Assert.Single(opened.Document.Sequence.Markers));
        Assert.True(opened.Document.Export.Hevc);
        var audio = Assert.Single(opened.Document.Assets);
        Assert.StartsWith("Assets/", audio.Path);
        Assert.Equal(audio.Id, Assert.Single(Assert.Single(opened.Document.Sequence.Tracks).Clips).AssetId);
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
        Assert.Empty(first.Sequence.Tracks);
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
    public void BuiltInEntriesAreReadOnlyAndExternalPathsAreRejected()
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
        ProjectAsset link = new(Guid.NewGuid(), AssetKind.Audio, Path.Combine(root.FullName, "a.wav"));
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
        var missing = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/丢失.mid");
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
