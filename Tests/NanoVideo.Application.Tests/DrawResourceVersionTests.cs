using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class DrawResourceVersionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-version-draw-");

    [Fact]
    public async Task NewlyScannedUncompiledSourceProtectsOnlyDeclaredFilesWithoutRunningOrPromotingTheScript()
    {
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Finder"));
        var folder = Path.Combine(project.DirectoryPath, "Assets");
        File.WriteAllBytes(Path.Combine(folder, "Poster.png"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(folder, "Spare.png"), [4, 5, 6]);
        var media = AssetDatabase.Refresh(project, reloadDocuments: false);
        var poster = media.Document.Assets.Single(a => a.Name == "Poster.png");
        var spare = media.Document.Assets.Single(a => a.Name == "Spare.png");
        var marker = Path.Combine(root.FullName, "executed.txt");
        var source = $$"""
            // @resource {{poster.Id}}
            internal static class Shelf
            {
                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Load() => System.IO.File.WriteAllText({{JsonSerializer.Serialize(marker)}}, "executed");
            }
            """;
        var scriptPath = Path.Combine(folder, "Shelf.cs");
        File.WriteAllText(scriptPath, source);
        File.WriteAllText(Path.Combine(folder, "Notes.cs"), $$"""
            // example: @resource {{spare.Id}}
            internal static class Notes
            {
                public const string Example = "// @resource {{spare.Id}}";
                public const string Id = "{{spare.Id}}"; // @resource {{spare.Id}}
            }
            """);
        var scanned = AssetDatabase.Refresh(media, reloadDocuments: false);
        var script = scanned.Document.Scripts.Single(s => s.Label == "Shelf");
        Assert.Equal("Code", script.Kind);
        Assert.False(script.IsNode);
        Assert.Empty(script.Ports);
        Assert.Equal(poster.Id, Assert.Single(ResourceReferences.DrawDependencies(scanned.Document, script.Id)));
        Assert.True(ProjectReferences.UsesAsset(scanned.Document, poster.Id));
        Assert.False(ProjectReferences.UsesAsset(scanned.Document, spare.Id));
        Assert.False(File.Exists(marker));
        Assert.Equal(source, File.ReadAllText(scriptPath));
        using var frozen = await new ProjectVersions(scanned).FreezeAsync();
        Assert.Empty(frozen.File.Document.Assets);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void AuthoringReferencesShareAnIndexUntilTheHelperChangesAndKeepCallersSeparate()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var updated = Guid.NewGuid();
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Catalog", """
            namespace NanoVideo.ProjectScripts;
            internal static class Catalog
            {
                public static System.Guid Pick(string id) => System.Guid.Parse(id);
            }
            """, []) { Path = "Assets/Catalog.cs" };
        ScriptAsset Label(string name, Guid style) => new(Guid.NewGuid(), "Draw", name, $$"""
            return new DrawCommand(0, 0, 2, 2, 1) { TextStyleId = Catalog.Pick("{{style:D}}") };
            """, []);
        var left = Label("Left", first);
        var right = Label("Right", second);
        var document = ProjectDocument.CreateDefault("Cards") with { Scripts = [helper, left, right] };
        var dependencies = ResourceReferences.DrawDependencies(document, left.Id);
        Assert.Equal(first, Assert.Single(dependencies));
        Assert.Equal(second, Assert.Single(ResourceReferences.DrawDependencies(document, right.Id)));
        Assert.Same(dependencies, ResourceReferences.DrawDependencies(document with { Width = 1280 }, left.Id));
        Assert.True(ProjectReferences.UsesAsset(document, first));
        var edit = helper with { Source = helper.Source.Replace("Parse(id)", $"Parse(\"{updated}\")") };
        var changed = ScriptAssets.Update(document, edit);
        Assert.Equal(updated, Assert.Single(ResourceReferences.DrawDependencies(changed, left.Id)));
        Assert.False(ProjectReferences.UsesAsset(changed, first));
        Assert.Equal(first, Assert.Single(ResourceReferences.DrawDependencies(document, left.Id)));
    }

    [Fact]
    public async Task InvalidDeclarationKeepsEditingAvailableButDoesNotSilentlyFreezeIncompleteInputs()
    {
        var id = Guid.NewGuid();
        var project = Project($"// @resource typo\n// @resource {id}\nreturn new DrawCommand(0, 0, 1, 1, 1);", []);
        Assert.True(ProjectReferences.UsesAsset(project.Document, id));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new ProjectVersions(project).FreezeAsync());
        Assert.Contains("@resource typo", error.Message);
    }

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
        Assert.Contains(version.Dependencies, item => item.Id == font.Id && item.Path == font.Path);
        Assert.DoesNotContain(version.Dependencies, item => item.Id == unused.Id);
        Assert.Empty(version.Dependencies.Where(item => item.Kind == "Media").Select(item => item.Id));
    }

    [Fact]
    public async Task TimelineOutputIgnoresUnusedPublishedBranchesOfAnOrdinaryReferencedGraph()
    {
        var project = Project("return new DrawCommand(0, 0, 20, 8, 1);", []);
        var child = project.Document.Graphs.Single(graph => graph.Kind == GraphKind.Subgraph) with { Kind = GraphKind.Filter };
        var parent = project.Document.Graphs.Single(graph => graph.Kind == GraphKind.Generator);
        var call = parent.Graph.Nodes.Single(node => node.Kind == "Subgraph");
        var other = child.Graph.Nodes.Last(node => node.Kind == "GraphOutput");
        var metric = other with { Id = Guid.NewGuid(), Ports = [new("value", "Metric", "Number", false)] };
        parent = parent with { Graph = new([.. parent.Graph.Nodes, metric],
            [.. parent.Graph.Connections, new(call.Id, other.Id.ToString("N"), metric.Id, "value")]) };
        project = project with { Document = project.Document with { Graphs = [parent, child] } };
        var store = new ProjectVersions(project);
        var version = await store.SaveAsync("root");
        Assert.Equal(version.Id, (await store.VerifyAsync(version.Id)).Id);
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

    [Fact]
    public async Task ScriptReadsRetainDataWithoutCopyingUnrelatedFiles()
    {
        var config = new ProjectResource(Guid.NewGuid(), "Assets/config.json");
        var unused = new ProjectResource(Guid.NewGuid(), "Assets/unused.bin");
        Directory.CreateDirectory(Path.Combine(root.FullName, "Assets"));
        var path = Path.Combine(root.FullName, config.Path);
        File.WriteAllText(path, "[1,2]");
        File.WriteAllText(Path.Combine(root.FullName, unused.Path), "other");
        var project = Project("""
            const string path = "Assets/config.json";
            var text = frame.AssetDatabase.ReadAllText(path);
            return new DrawCommand(0, 0, text.Length, 1, 1);
            """, [config, unused]);
        var scriptId = project.Document.Scripts[0].Id;
        Assert.Equal([config.Id], ResourceReferences.DrawDependencies(project.Document, scriptId));
        var versions = new ProjectVersions(project);
        var retained = await versions.SaveAsync("data");
        File.WriteAllText(path, "[3,4]");
        using var snapshot = await versions.OpenAsync(retained.Id);
        Assert.Equal(config.Id, Assert.Single(snapshot.File.Document.Resources).Id);
        Assert.Equal("[1,2]", File.ReadAllText(Path.Combine(snapshot.File.DirectoryPath, config.Path)));
        var reader = AssetDatabase.Open(snapshot.File);
        Assert.Equal("[1,2]", reader.ReadAllText(config.Path));
        Assert.Equal(unused.Id, Assert.Single(reader.FindAssets("ext:bin")));
        Assert.Throws<InvalidDataException>(() => reader.ReadAllBytes(unused.Id));
    }

    [Fact]
    public async Task DirectoryQueriesDoNotPullUnrelatedContentIntoAVersion()
    {
        var config = new ProjectResource(Guid.NewGuid(), "Assets/active.json");
        var other = new ProjectResource(Guid.NewGuid(), "Assets/large.bin");
        Directory.CreateDirectory(Path.Combine(root.FullName, "Assets"));
        File.WriteAllText(Path.Combine(root.FullName, config.Path), "[]");
        File.WriteAllText(Path.Combine(root.FullName, other.Path), "spare");
        var project = Project("""
            var db = frame.AssetDatabase;
            var candidates = db.FindAssets("ext:bin");
            var info = db.AssetPathToGUID("Assets/large.bin");
            var ids = db.FindAssets("ext:json", ["Assets"]);
            var text = db.ReadAllText(ids[0]);
            return new DrawCommand(0, 0, candidates.Length + text.Length, 1, 1);
            """, [config, other]);
        using var snapshot = await new ProjectVersions(project).FreezeAsync();
        Assert.Equal(config.Id, Assert.Single(snapshot.File.Document.Resources).Id);
        Assert.Equal(other.Id, AssetDatabase.Open(snapshot.File).AssetPathToGUID(other.Path));
    }

    [Fact]
    public async Task OptionalLookupOfAnUnknownFileStillWorksInTheFrozenDirectory()
    {
        var project = Project("""
            var known = frame.AssetDatabase.TryLoadAsset<NanoVideo.Core.Projects.ProjectResource>("Assets/optional.txt", out var data);
            return new DrawCommand(0, 0, known ? 2 : 1, 1, 1);
            """, []);
        using var snapshot = await new ProjectVersions(project).FreezeAsync();
        Assert.NotNull(snapshot.File.Document.FrozenAssets);
        Assert.False(AssetDatabase.Open(snapshot.File).TryLoadAsset<ProjectResource>("Assets/optional.txt", out _));
    }

    [Fact]
    public void CopyRewritesFolderDeclarationsAndTypedSearchRootsOnly()
    {
        var palette = new ProjectResource(Guid.NewGuid(), "Assets/Shared/Color.json");
        var script = new ScriptAsset(Guid.NewGuid(), "Draw", "Light", """
            // @resource-folder Assets/Shared
            var label = "Assets/Shared";
            var db = frame.AssetDatabase;
            var ids = db.FindAssets<NanoVideo.Core.Projects.ProjectResource>("ext:json", ["Assets/Shared"]);
            return new DrawCommand(0, 0, db.ReadAllText(ids[0]).Length, 1, 1);
            """, []);
        var project = ProjectDocument.CreateDefault("Light") with { Scripts = [script], Resources = [palette] };
        var copies = new Dictionary<Guid, Guid> { [script.Id] = Guid.NewGuid(), [palette.Id] = Guid.NewGuid() };
        var paths = new Dictionary<string, string> { [palette.Path] = "Assets/Copy/Shared/Color.json" };
        var source = ScriptCopy.ForIsolation(project, copies, null, default, paths: paths)[script.Id];
        Assert.Contains("// @resource-folder Assets/Copy/Shared", source);
        Assert.Contains("var label = \"Assets/Shared\";", source);
        Assert.Contains("[\"Assets/Copy/Shared\"]", source);
    }

    [Fact]
    public void TypedLookupThroughReferenceAndForeachTracksOnlyData()
    {
        var data = new ProjectResource(Guid.NewGuid(), "Assets/Active.json");
        var project = Project("""
            var db = frame.AssetDatabase;
            foreach (var id in db.FindAssets<NanoVideo.Core.Projects.ProjectResource>())
            {
                _ = db.GetReference<NanoVideo.Core.Projects.ProjectResource>(id).Load(db);
            }
            return new DrawCommand(0, 0, 1, 1, 1);
            """, [data]);
        Assert.Equal(data.Id, Assert.Single(ResourceReferences.DrawDependencies(project.Document, project.Document.Scripts[0].Id)));
    }

    [Fact]
    public void TypedMotionSearchExcludesOtherDataAssetsFromFrozenScriptDependencies()
    {
        var action = new RigAnimation(Guid.NewGuid(), Guid.NewGuid(), 1, []);
        var motion = new ProjectResource(action.Id, "Assets/Run.nvanim", RigResources.Write(action));
        var controller = new ProjectResource(Guid.NewGuid(), "Assets/Unused.nvcontroller", "{}");
        var project = Project("""
            var db = frame.AssetDatabase;
            foreach (var id in db.FindAssets<NanoVideo.Core.Projects.RigAnimation>())
            {
                _ = db.LoadAsset<NanoVideo.Core.Projects.RigAnimation>(id);
            }
            return new DrawCommand(0, 0, 1, 1, 1);
            """, [motion, controller]);
        var matches = ResourceReferences.DrawDependencies(project.Document, project.Document.Scripts[0].Id);
        Assert.Equal(action.Id, Assert.Single(matches));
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
