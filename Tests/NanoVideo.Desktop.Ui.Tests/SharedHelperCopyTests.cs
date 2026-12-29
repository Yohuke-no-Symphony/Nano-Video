using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SharedHelperCopyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-shared-helper-");

    [Fact]
    public void LocalValuesAliasesAndUnresolvedNamesAreNotRewritten()
    {
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Catalog",
            "namespace Cards; internal static class Catalog { }", []);
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Script", """
            using Source = Cards.Catalog;
            namespace Cards;
            internal class Script
            {
                public string Read()
                {
                    var Catalog = new { Title = "Catalog.Title" };
                    return Catalog.Title + Unresolved.Title + typeof(Source).Name;
                }
            }
            """, []);
        var document = ProjectDocument.CreateDefault("Cards") with { Scripts = [helper, script] };
        var ids = new Dictionary<Guid, Guid> { [script.Id] = Guid.NewGuid() };
        var sources = ScriptCopy.ForIsolation(document, ids, $"Copy{Guid.NewGuid():N}", TestContext.Current.CancellationToken);
        Assert.Empty(sources);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicatingAScriptKeepsAnExternalHelperOrUsesTheSelectedCopy(bool includeHelper)
    {
        var style = Guid.NewGuid();
        var catalog = new ScriptAsset(Guid.NewGuid(), "Code", "Catalog", $$"""
            namespace NanoVideo.ProjectScripts;
            internal static class Catalog
            {
                public static System.Guid Title => System.Guid.Parse("{{style}}");
            }
            """, []);
        var title = new ScriptAsset(Guid.NewGuid(), "Draw", "Title",
            "return new DrawCommand(0, 0, 20, 5, 1) { TextStyleId = Catalog.Title };", []);
        var other = new ScriptAsset(Guid.NewGuid(), "Code", "Other",
            "namespace NanoVideo.ProjectScripts; internal static class Other { }", []);
        var project = ProjectDocument.CreateDefault("Cards") with
        {
            Resources = [new(style, "Assets/Title.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(style, new())))],
            Scripts = [catalog, title, other]
        };
        var file = ProjectCreationService.Create(root.FullName, project);
        var original = ProjectScripts.Compile(file.Document.Scripts, TestContext.Current.CancellationToken);
        Assert.True(original.Success, original.Message);
        var model = new AssetTreeViewModel();
        model.SetContext(file.Document, file);
        using var transfer = new AssetTransfer(file);
        Guid[] selected = includeHelper ? [title.Id, style, catalog.Id] : [title.Id, style];
        var result = transfer.Copy(selected.Select(id => model.Find(id)!).ToArray(), AssetFolders.Root,
            TestContext.Current.CancellationToken);
        ProjectStore.Persist(file with { Document = result });
        transfer.Accept();
        var reopened = ProjectStore.Open(file.Path).Document;
        var build = ProjectScripts.Compile(reopened.Scripts, TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        var copy = reopened.Scripts.Single(s => s.Kind == "Draw" && s.Id != title.Id);
        var duplicateStyle = reopened.Resources.Single(r => r.Id != style);
        var expected = includeHelper ? duplicateStyle.Id : style;
        Assert.Equal(expected, Assert.Single(ResourceReferences.DrawDependencies(reopened, copy.Id)));
        Assert.Equal(style, Assert.Single(ResourceReferences.DrawDependencies(reopened, title.Id)));
        Assert.Equal(catalog.Source, reopened.Scripts.Single(s => s.Id == catalog.Id).Source);
        var port = new VisualNode(Guid.NewGuid(), "GraphOutput", "Layer", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Card", new([copy.AsNode(), port],
            [new(copy.Id, "layer", port.Id, "value")])) { Kind = GraphKind.Generator, Path = "Assets/Card.nvgraph" };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Effect, 0, 1) { Generator = new(Guid.NewGuid(), graph.Id) };
        var layer = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        var standalone = reopened with
        {
            Scripts = reopened.Scripts.Where(s => s.Id != title.Id).ToArray(),
            Graphs = [graph],
            Sequence = new() { Tracks = [layer] }
        };
        Assert.Equal(expected, Assert.Single(ResourceReferences.DrawDependencies(standalone, copy.Id)));
        using var frozen = await new ProjectVersions(file with { Document = standalone })
            .FreezeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.Single(frozen.File.Document.Resources).Id);
        var compile = ProjectScripts.Compile(frozen.File.Document.Scripts, TestContext.Current.CancellationToken);
        Assert.True(compile.Success, compile.Message);

        var library = new LibraryCatalog(root.FullName, Path.Combine(root.FullName, "app"));
        var group = library.SaveGroup("Title", file with { Document = standalone }, graph.Graph, new HashSet<Guid> { copy.Id });
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Target"));
        var inserted = library.InsertGroup(group, target, new([], []));
        Assert.Equal(2, inserted.Scripts.Length);
        Assert.DoesNotContain(inserted.Scripts, s => s.Label == "Other");
        var groupBuild = ProjectScripts.Compile(inserted.Scripts, TestContext.Current.CancellationToken);
        Assert.True(groupBuild.Success, groupBuild.Message);
        var node = Assert.Single(inserted.Graph!.Nodes);
        var resource = Assert.Single(inserted.Resources);
        Assert.NotEqual(expected, resource.Id);
        Assert.Equal(resource.Id, Assert.Single(ResourceReferences.DrawDependencies(inserted, node.ScriptId!.Value)));
    }

    public void Dispose() => root.Delete(true);
}
