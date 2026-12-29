using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Tests;

public sealed class LibraryDrawResourcesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-library-draw-");
    private readonly LibraryCatalog catalog;

    public LibraryDrawResourcesTests()
    {
        catalog = new(root.FullName, Path.Combine(root.FullName, "app"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawOnlyInputsSurviveTwoIndependentImportsWithoutTheOriginalOrLibrary(bool template)
    {
        var source = CreateSource();
        var document = source.Document;
        var draw = document.Scripts.Single(s => s.Kind == "Draw" && s.Label == "Poster");
        var unused = document.Assets.Single(a => a.Name == "Unused.png");
        var originalIds = ResourceIds(document).ToHashSet();
        Assert.Equal(3, ResourceReferences.DrawDependencies(document, draw.Id).Count);
        var entry = template ? catalog.SaveTemplate("模板", source) : SaveGroup(source);
        Directory.Delete(source.DirectoryPath, true);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("目标"));
        for (var i = 0; i < 2; i++)
        {
            if (template)
            {
                target = catalog.OpenTimelineTemplate(entry).CreateTimeline(target);
            }
            else
            {
                var definition = target.Document.Graphs.SingleOrDefault() ?? new GraphAsset(Guid.NewGuid(), "节点", new([], []));
                var combined = catalog.InsertGroup(entry, target, definition.Graph);
                var next = combined with { Graph = null, Graphs = [definition with { Graph = combined.Graph! }] };
                target = ProjectStore.Persist(target with { Document = next });
            }
            target = ProjectStore.Open(target.Path);
        }
        catalog.Delete(entry);
        var reopened = ProjectStore.Open(target.Path);
        var restored = reopened.Document;
        Assert.Equal(4, restored.Assets.Length);
        Assert.Equal(8, restored.Resources.Length);
        Assert.Equal(6, restored.Scripts.Length);
        Assert.DoesNotContain(restored.Assets, a => a.Name == unused.Name);
        var ids = ResourceIds(restored).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Empty(originalIds.Intersect(ids));
        var nodes = restored.Graphs.SelectMany(g => g.Graph.Nodes).Where(n => n.Kind == "Draw").ToArray();
        Assert.Equal(2, nodes.Length);
        var used = new HashSet<Guid>();
        foreach (var node in nodes)
        {
            var script = restored.Scripts.Single(s => s.Id == node.ScriptId);
            Assert.True(used.Add(script.Id));
            Assert.Equal(script.Source, node.Source);
            Assert.Contains($"// Example {unused.Id}", script.Source);
            var references = ResourceReferences.DrawDependencies(restored, script.Id);
            Assert.Equal(3, references.Count);
            Assert.All(references, id => Assert.True(used.Add(id)));
            var art = restored.Assets.Single(a => references.Contains(a.Id));
            Assert.Equal("Poster", File.ReadAllText(AssetCatalog.Resolve(reopened, art)));
            var materialFile = restored.Resources.Single(r => references.Contains(r.Id) && r.Extension == ".nvmat");
            var material = JsonSerializer.Deserialize<MaterialAsset>(materialFile.Source)!;
            Assert.Equal(materialFile.Id, material.Id);
            var fallback = restored.Assets.Single(a => a.Id == material.Textures["photo"]);
            Assert.True(used.Add(fallback.Id));
            Assert.Equal("Fallback", File.ReadAllText(AssetCatalog.Resolve(reopened, fallback)));
            var shader = restored.Scripts.Single(s => s.Id == material.ShaderId);
            Assert.True(used.Add(shader.Id));
            Assert.Contains("intensity", ShaderIncludes.Expand(restored.Resources, shader.Path!, shader.Source));
            var styleFile = restored.Resources.Single(r => references.Contains(r.Id) && r.Extension == ".nvstyle");
            var style = JsonSerializer.Deserialize<TextStyleAsset>(styleFile.Source)!;
            Assert.Equal(styleFile.Id, style.Id);
            var font = restored.Resources.Single(r => r.Id == style.Style.FontAssetId);
            Assert.True(used.Add(font.Id));
            Assert.Equal("Typeface", File.ReadAllText(Path.Combine(reopened.DirectoryPath, font.Path)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupInOriginalProjectRebindsItsOwnClassAndHelperWithoutMutatingTheOriginals(bool helperOnly)
    {
        var source = CreateSource(helperOnly);
        var original = source.Document.Scripts.Single(s => s.Label == "Poster");
        var helper = source.Document.Scripts.Single(s => s.Label == "Brand");
        var entry = SaveGroup(source);
        var inserted = catalog.InsertGroup(entry, source, new([], []));
        var node = Assert.Single(inserted.Graph!.Nodes);
        var copy = inserted.Scripts.Single(s => s.Id == node.ScriptId);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.NotEqual(original.TypeName, copy.TypeName);
        Assert.Equal(original.Source, inserted.Scripts.Single(s => s.Id == original.Id).Source);
        Assert.Equal(helper.Source, inserted.Scripts.Single(s => s.Id == helper.Id).Source);
        var newResources = ResourceReferences.DrawDependencies(inserted, copy.Id);
        Assert.Equal(helperOnly ? 1 : 3, newResources.Count);
        Assert.Empty(ResourceIds(source.Document).Intersect(newResources));
        Assert.Equal(source.Document.Assets.Length + (helperOnly ? 0 : 2), inserted.Assets.Length);
        Assert.Equal(original.Source, File.ReadAllText(ScriptFiles.Resolve(source, original.Path!)));
        Assert.Equal(helper.Source, File.ReadAllText(ScriptFiles.Resolve(source, helper.Path!)));
    }

    [Fact]
    public void GeneratedDrawClassKeepsBothTheStandaloneDeclarationAndStyleInItsNewScope()
    {
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("旧模板"));
        var path = Path.Combine(root.FullName, "Poster.png");
        File.WriteAllText(path, "Poster");
        source = AssetCatalog.Import(source, path, false);
        var poster = Assert.Single(source.Document.Assets);
        var style = new TextStyleAsset(Guid.NewGuid(), new());
        var draw = new ScriptAsset(Guid.NewGuid(), "Draw", "Badge", $$"""
            // @resource {{poster.Id:N}}
            return new DrawCommand(0, 0, 1, 1, 1) { TextStyleId = Guid.Parse("{{style.Id}}") };
            """, []);
        source = source with
        {
            Document = source.Document with
            {
                Resources = [new(style.Id, "Assets/Badge.nvstyle", JsonSerializer.Serialize(style))],
                Scripts = [draw]
            }
        };
        var entry = catalog.SaveGroup("徽标", source, new([draw.AsNode()], []), new HashSet<Guid> { draw.Id });
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("目标"));
        var inserted = catalog.InsertGroup(entry, target, new([], []));
        var script = Assert.Single(inserted.Scripts);
        var artwork = Assert.Single(inserted.Assets);
        var badge = Assert.Single(inserted.Resources);
        Assert.NotEqual(style.Id, badge.Id);
        Assert.NotEqual(poster.Id, artwork.Id);
        Assert.Contains($"// @resource {artwork.Id:N}", script.Source);
        Assert.Contains(badge.Id.ToString(), script.Source);
        Assert.True(ResourceReferences.DrawDependencies(inserted, script.Id).ToHashSet().SetEquals([badge.Id, artwork.Id]));
    }

    [Fact]
    public void MissingDeclaredFilePreventsPublishingAnIncompleteGroup()
    {
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原作"));
        var draw = new VisualNode(Guid.NewGuid(), "Draw", "标题", 0, 0)
        {
            Source = $"// @resource {Guid.NewGuid()}\nreturn new DrawCommand(0, 0, 1, 1, 1);"
        };
        var error = Assert.Throws<InvalidDataException>(() =>
            catalog.SaveGroup("未完成", source, new([draw], []), new HashSet<Guid> { draw.Id }));
        Assert.Equal(LanguageCatalog.Get("LibraryMissingAsset"), error.Message);
        Assert.Empty(catalog.ListGroups());
    }

    [Fact]
    public void UnrelatedClassWithTheSameNameStillFailsBeforeCopyingAnyFiles()
    {
        var source = CreateSource();
        var entry = SaveGroup(source);
        var original = source.Document.Scripts.Single(s => s.Label == "Poster");
        var different = original with { Id = Guid.NewGuid(), Path = null, Source = original.Source + "\n// unrelated" };
        var target = ProjectCreationService.Create(root.FullName,
            ProjectDocument.CreateDefault("冲突") with { Scripts = [different] });
        var paths = Directory.GetFiles(target.DirectoryPath, "*", SearchOption.AllDirectories).Order().ToArray();
        var error = Assert.Throws<InvalidDataException>(() => catalog.InsertGroup(entry, target, new([], [])));
        Assert.Equal(LanguageCatalog.Format("LibraryClassConflict", original.TypeName!), error.Message);
        Assert.Equal(paths, Directory.GetFiles(target.DirectoryPath, "*", SearchOption.AllDirectories).Order());
    }

    private LibraryEntry SaveGroup(ProjectFile source)
    {
        var graph = source.Document.Graphs.Single(g => g.Name == "Title").Graph;
        return catalog.SaveGroup("节点组", source, graph, new HashSet<Guid> { graph.Nodes[0].Id });
    }

    private ProjectFile CreateSource(bool helperOnly = false)
    {
        var source = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原作"));
        foreach (var name in new[] { "Poster", "Fallback", "Unused" })
        {
            var path = Path.Combine(root.FullName, name + ".png");
            File.WriteAllText(path, name);
            source = AssetCatalog.Import(source, path, false);
        }
        var assets = source.Document.Assets;
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Brand.ttf");
        File.WriteAllText(Path.Combine(source.DirectoryPath, font.Path), "Typeface");
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = font.Id });
        var include = new ProjectResource(Guid.NewGuid(), "Assets/Light.hlsli", "float intensity = 1;");
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Surface", "#include \"Light.hlsli\"", []);
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id) { Textures = new() { ["photo"] = assets[1].Id } };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Brand", $$"""
            namespace Art;
            internal static class Brand
            {
                internal static System.Guid Style => System.Guid.Parse("{{style.Id:D}}");
            }
            """, []) { TypeName = "Art.Brand" };
        var content = helperOnly ? "Layer = [new DrawCommand(0, 0, 50, 10, 1) { TextStyleId = Brand.Style }];" : $$"""
            var material = frame.Materials.CreateInstance(Guid.Parse("{{material.Id}}"));
            material.SetTexture("photo", new Guid("{{assets[0].Id}}"));
            Layer = [new DrawCommand(0, 0, 50, 10, 1) { Material = material, TextStyleId = Brand.Style }];
            """;
        var draw = new ScriptAsset(Guid.NewGuid(), "Draw", "Poster", $$"""
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            namespace Art;
            [NodeMenu("Graphics/Poster")]
            public sealed class Poster
            {
                [Output("layer", "Layer")]
                public DrawCommand[] Layer { get; set; } = [];
                public void Evaluate(FrameContext frame)
                {
                    // Example {{assets[2].Id}}
                    {{content}}
                }
            }
            """, [new("layer", "Layer", "Layer", true)]) { TypeName = "Art.Poster", MenuPath = "Graphics/Poster" };
        var spare = new ScriptAsset(Guid.NewGuid(), "Draw", "Spare",
            $"// @resource {assets[2].Id}\nreturn new DrawCommand(0, 0, 1, 1, 1);", []);
        var output = new VisualNode(Guid.NewGuid(), "GraphOutput", "Layer", 120, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Title", new([draw.AsNode(), output],
            [new(draw.Id, "layer", output.Id, "value")])) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Effect, 0, 5) { Generator = new(Guid.NewGuid(), graph.Id) };
        var document = source.Document with
        {
            Scripts = [draw, shader, helper, spare],
            Resources =
            [
                font, new(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style)),
                include, new(material.Id, "Assets/Poster.nvmat", JsonSerializer.Serialize(material))
            ],
            Graphs = [graph, new(Guid.NewGuid(), "Spare", new([spare.AsNode()], []))],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] }] }
        };
        return ProjectStore.Open(ProjectStore.Persist(source with { Document = document }).Path);
    }

    private static IEnumerable<Guid> ResourceIds(ProjectDocument document) => document.Assets.Select(a => a.Id)
        .Concat(document.Resources.Select(r => r.Id)).Concat(document.Scripts.Select(s => s.Id));

    public void Dispose() => root.Delete(true);
}
