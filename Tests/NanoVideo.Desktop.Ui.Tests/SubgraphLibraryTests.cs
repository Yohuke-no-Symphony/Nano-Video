using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SubgraphLibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-graph-library-");

    [Fact]
    public void TemplateAndGroupRemainPortableAndTwoCopiesOfTheSameGraphCompileTogether()
    {
        var library = new LibraryCatalog(root.FullName);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原作"));
        var image = Path.Combine(file.DirectoryPath, "测试.png");
        File.WriteAllBytes(image, [1, 2, 3]);
        file = AssetCatalog.Import(file, image, true);
        var document = AssetFolders.Create(file.Document, AssetFolders.GraphRoot, "效果");
        var script = NodeCatalog.Create("Code", 0, 0);
        var code = ScriptLanguage.CreateClass("Code", script.Label, script.Id)
            .Replace("Energy * Energy", "global::Gain.Twice(Energy)", StringComparison.Ordinal);
        script = script with { Source = code };
        ScriptAsset helper = new(Guid.NewGuid(), "Code", "Gain",
            "public static class Gain { public static double Twice(double x) => 2 * x; }", []);
        var backdrop = NodeCatalog.Create("Image", 0, 0) with { AssetId = document.Assets[0].Id };
        var input = Subgraphs.Port(true, "开度", "Number", 0, 0, 3);
        var output = Subgraphs.Port(false, "结果", "Number", 0, 0);
        GraphAsset leaf = new(Guid.NewGuid(), "计算", new([input, script, output, backdrop],
        [
            new(input.Id, "value", script.Id, "energy"), new(script.Id, "value", output.Id, "value")
        ])) { Path = "Assets/Graphs/效果/计算.nvgraph" };
        var nested = Subgraphs.Instance(leaf, 0, 0);
        GraphAsset parent = new(Guid.NewGuid(), "总控", new([input, nested, output],
        [
            new(input.Id, "value", nested.Id, input.Id.ToString("N")),
            new(nested.Id, output.Id.ToString("N"), output.Id, "value")
        ]));
        var first = NodeInputs.WithValue(Subgraphs.Instance(parent, 0, 0), input.Id.ToString("N"), "8");
        var second = Subgraphs.Instance(parent, 0, 0);
        var sum = NodeCatalog.Create("Math", 0, 0);
        var unused = Subgraphs.Create("未选择");
        var unselected = Subgraphs.Instance(unused, 0, 0);
        NodeGraph main = new([first, second, sum, unselected],
        [
            new(first.Id, output.Id.ToString("N"), sum.Id, "a"),
            new(second.Id, output.Id.ToString("N"), sum.Id, "b")
        ]);
        file = ProjectStore.Persist(file with
        {
            Document = document with { Scripts = [helper], Graphs = [parent, leaf, unused, new(Guid.NewGuid(), "编辑图", main)] }
        });
        var template = library.SaveTemplate("完整模板", file);
        var entry = library.SaveGroup("可移植", file, main, new HashSet<Guid> { first.Id, second.Id, sum.Id });
        Assert.True(library.GroupHasCode(entry));
        Directory.Delete(file.DirectoryPath, true);
        var created = library.CreateProject(template, root.FullName, "模板副本");
        library.Delete(template);
        var clone = ProjectStore.Open(created.Path);
        Assert.Equal(4, clone.Document.Graphs.Length);
        Assert.Empty(GraphCompiler.Validate(Subgraphs.Expand(clone.Document.Graphs.Single(g => g.Name == "编辑图").Graph, clone.Document.Graphs)));
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("引用工程"));
        var once = library.InsertGroup(entry, target, new([], []));
        Assert.Equal(2, once.Graphs.Length);
        Assert.Equal(2, once.Scripts.Length);
        Assert.Single(once.Assets);
        var twice = library.InsertGroup(entry, target with { Document = once }, once.Graph!);
        Assert.All(twice.Assets, asset => Assert.StartsWith("Assets/Media/Images/", asset.Path, StringComparison.Ordinal));
        Assert.Equal(2, twice.Assets.DistinctBy(asset => asset.Path).Count());
        Assert.Equal(3, twice.Scripts.Length);
        CheckCompilation(twice);
        var edited = new GraphAsset(Guid.NewGuid(), "编辑图", twice.Graph!);
        ProjectStore.Save(target with { Document = twice with { Graphs = [.. twice.Graphs, edited] } });
        library.Delete(entry);
        var reopened = ProjectStore.Open(target.Path);
        var actual = reopened.Document;
        CheckCompilation(actual);
        Assert.Equal(5, actual.Graphs.DistinctBy(g => g.Id).Count());
        Assert.Equal(5, actual.Graphs.DistinctBy(g => g.Path).Count());
        Assert.Equal(2, actual.Graphs.Count(g => g.Path.StartsWith("Assets/Graphs/效果/", StringComparison.Ordinal)));
        Assert.DoesNotContain(actual.Graphs, g => file.Document.Graphs.Any(original => original.Id == g.Id));
        Assert.All(actual.Assets, item =>
        {
            Assert.False(item.Linked);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(AssetCatalog.Resolve(reopened, item)));
        });
        var flat = Subgraphs.Expand(actual.Graphs.Single(g => g.Id == edited.Id).Graph, actual.Graphs);
        Assert.Empty(GraphCompiler.Validate(flat));
        Assert.Equal(4, flat.Nodes.Count(node => node.Kind == "Code"));
        Assert.Equal(2, flat.Nodes.Where(node => node.Kind == "Code").DistinctBy(node => node.ScriptId).Count());
        Assert.Equal(2, flat.Nodes.Where(node => node.Kind == "Image").DistinctBy(node => node.AssetId).Count());
        var values = flat.Nodes.Where(node => node.Kind == "Number").Select(n => NodeInputs.Value(n, "value")).Order();
        Assert.Equal([3d, 3d, 8d, 8d], values);
    }

    [Fact]
    public void CustomClassAndNamespaceAreReusedUnmodifiedAcrossInsertions()
    {
        var library = new LibraryCatalog(root.FullName);
        var code = NodeCatalog.Create("Code", 0, 0);
        var text = ScriptLanguage.CreateClass(code.Kind, code.Label, code.Id, "Custom.MyNodes");
        code = code with { Source = text };
        NodeGraph source = new([code], []);
        var entry = library.SaveGroup("作者定义", null, source, new HashSet<Guid> { code.Id });
        var once = library.InsertGroup(entry, null, new([], []));
        var twice = library.InsertGroup(entry, null, once.Graph!, unsaved: once);
        var script = Assert.Single(twice.Scripts);
        Assert.Equal(text, script.Source);
        Assert.Equal(text, ScriptClassSource.Upgrade(script));
        Assert.Equal(2, twice.Graph!.Nodes.Length);
        Assert.All(twice.Graph.Nodes, n => Assert.Equal(script.Id, n.ScriptId));
        var compiled = ProjectScripts.Compile(twice.Scripts, TestContext.Current.CancellationToken);
        Assert.True(compiled.Success, compiled.Message);
        Assert.StartsWith("Custom.MyNodes.", Assert.Single(compiled.Scripts).TypeName, StringComparison.Ordinal);
    }

    [Fact]
    public void BrokenRecursiveReferencesAreRejectedBeforePublishing()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var asset = Subgraphs.Create("循环");
        var reference = Subgraphs.Instance(asset, 0, 0);
        NodeGraph graph = new([reference], []);
        var doc = ProjectDocument.CreateDefault("测试") with { Graph = graph, Graphs = [asset with { Graph = graph }] };
        var selected = new HashSet<Guid> { reference.Id };
        // UI tests can switch the process language while this library operation runs.
        var cycle = Assert.Throws<InvalidDataException>(() => catalog.SaveGroup("未完成", null, graph, selected, doc));
        Assert.Contains(cycle.Message, LanguageCatalog.Packs.Select(pack =>
            string.Format(pack.Strings["SubgraphCircularReference"], $"{asset.Name} → {asset.Name}")));
        var missing = Assert.Throws<InvalidDataException>(() =>
            catalog.SaveGroup("缺少定义", null, graph, selected, doc with { Graphs = [] }));
        Assert.Contains(missing.Message, LanguageCatalog.Packs.Select(pack =>
            string.Format(pack.Strings["SubgraphReferenceMissing"], reference.Label)));
        Assert.DoesNotContain(catalog.ListGroups(), item => !item.BuiltIn);
    }

    private static void CheckCompilation(ProjectDocument document)
    {
        var evaluation = ProjectScripts.Compile(document.Scripts, TestContext.Current.CancellationToken);
        Assert.True(evaluation.Success, evaluation.Message);
        Assert.Equal(2, evaluation.Scripts.Where(s => s.IsNode).DistinctBy(s => s.TypeName).Count());
    }

    public void Dispose() => root.Delete(true);
}
