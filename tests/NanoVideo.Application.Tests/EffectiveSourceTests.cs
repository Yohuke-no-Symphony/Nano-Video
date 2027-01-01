using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class EffectiveSourceTests
{
    [Theory]
    [InlineData("Midi")]
    [InlineData("GraphInput")]
    public void EachInstanceChecksItsActualSource(string kind)
    {
        var input = new VisualNode(Guid.NewGuid(), kind, "输入", 0, 0)
        {
            Ports = [new("value", "谱面", "Notes", true)]
        };
        var graph = new GraphAsset(Guid.NewGuid(), "效果", new([input], [])) { Kind = GraphKind.Generator };
        var midi = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/A.mid");
        var key = input.Id.ToString("N");
        var bound = new EffectInstance(Guid.NewGuid(), graph.Id).Bind(key, midi.Id);
        var unbound = new EffectInstance(Guid.NewGuid(), graph.Id);
        ProjectDocument Project(VisualNode node, params EffectInstance[] instances) => ProjectDocument.CreateDefault("效果") with
        {
            Assets = [midi],
            Graphs = [graph with { Graph = new([node], []) }],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "轨道", TrackKind.Standard) { Effects = instances }] }
        };

        Assert.Single(AssetCatalog.BindingIssues(Project(input, bound, unbound), true));
        var broken = input with { AssetId = Guid.NewGuid() };
        Assert.Empty(AssetCatalog.BindingIssues(Project(broken, bound)));
        Assert.Single(AssetCatalog.BindingIssues(Project(broken, bound, unbound)));
        Assert.Empty(AssetCatalog.BindingIssues(Project(broken, bound, unbound with { Enabled = false })));
        var cleared = bound.Bind(key, Guid.Empty);
        Assert.Empty(AssetCatalog.BindingIssues(Project(broken, cleared)));
        Assert.Single(AssetCatalog.BindingIssues(Project(input with { AssetId = midi.Id }, cleared), true));
    }

    [Fact]
    public void ResolvesAllBoundAssetsWithoutChoosingAnUnrelatedOrDeletedSource()
    {
        var other = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/unrelated.mid");
        var a = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/A.mid");
        var b = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/B.mid");
        var first = new Clip(Guid.NewGuid(), "片段", ClipKind.Midi, 0, 1) { AssetId = a.Id };
        var second = first with { Id = Guid.NewGuid(), AssetId = b.Id };
        var track = new Track(Guid.NewGuid(), "轨道", TrackKind.Standard) { Clips = [first] };
        var project = ProjectDocument.CreateDefault("多来源") with
        {
            Assets = [other, a, b],
            Sequence = new()
            {
                Tracks = [track, new(Guid.NewGuid(), "重叠", TrackKind.Standard) { Clips = [second] }]
            }
        };
        var input = new VisualNode(Guid.NewGuid(), "Midi", "音符", 0, 0);
        var key = input.Id.ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { [key] = track.Id }, AdditionalBindings = new() { [key] = [second.Id, first.Id] }
        };
        Assert.Empty(SourceResolver.Assets(project, null, input));
        input = input with { AssetId = other.Id };
        Assert.Equal(other, Assert.Single(SourceResolver.Assets(project, null, input)));
        Assert.Equal([a, b], SourceResolver.Assets(project, effect, input));
        Assert.Empty(SourceResolver.Assets(project, effect.Bind(key, Guid.Empty), input));
    }

    [Fact]
    public void OnlyTypedScoreIsRegisteredOnImportRelinkAndRefresh()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault("导入"));
            var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Media", "Midi"));
            var config = Path.Combine(folder.FullName, "config.json");
            File.WriteAllText(config, """{"tracks":[],"groups":[1,2]}""");
            var partial = Path.Combine(folder.FullName, "partial.json");
            File.WriteAllText(partial, "{");
            var score = Path.Combine(folder.FullName, "notes.nvasset");
            File.WriteAllText(score, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":1,"TrackNames":["A"],"Notes":[],"BarCount":1,"Tempos":[{"Tick":0,"MicrosecondsPerQuarter":666666.6666666666}],"Meters":[{"Tick":0,"Numerator":3,"Denominator":4}]}}""");
            Assert.Throws<NotSupportedException>(() => AssetCatalog.Import(file, config));
            var asset = Assert.Single(AssetDisk.Refresh(file).Document.Assets);
            Assert.Equal(AssetKind.Midi, asset.Kind);
            Assert.Equal("notes.nvasset", asset.Name);
            Assert.Throws<NotSupportedException>(() => AssetCatalog.Bind(file.DirectoryPath, asset, config));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
