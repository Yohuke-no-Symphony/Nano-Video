using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class EffectiveSourcePipelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task BeatFollowsSourceTimeAndSpeedAndRejectsAmbiguousOverlaps()
    {
        var first = Score("first", 90);
        var second = Score("second", 60);
        var early = new Clip(Guid.NewGuid(), "前段", ClipKind.Midi, 1, 2)
        {
            AssetId = first.Id, SourceIn = .25, Speed = 2
        };
        var late = new Clip(Guid.NewGuid(), "后段", ClipKind.Midi, 2, 3) { AssetId = second.Id };
        var visual = new Clip(Guid.NewGuid(), "底图", ClipKind.Shape, 0, 6) { Shape = new() };
        var a = Row(early);
        var b = Row(late);
        using var pipeline = await Load([second, first], [], Row(visual), a, b);
        Assert.Equal([a.Id, b.Id], pipeline.BeatTracks.Select(track => track.Id));
        Assert.Equal(180, pipeline.BeatAt(2.25, a.Id)!.Bpm);
        Assert.Equal(60, pipeline.BeatAt(2.25, b.Id)!.Bpm);
        Assert.Null(pipeline.BeatAt(3.25, a.Id));
        Assert.Null(pipeline.BeatAt(1.5, b.Id));
        Assert.Null(pipeline.BeatAt(0));
        Assert.Equal(new MidiPosition(1, 2, 180, 3, 4), pipeline.BeatAt(1.5));
        Assert.Null(pipeline.BeatAt(2));
        Assert.Equal(new MidiPosition(1, 2, 60, 3, 4), pipeline.BeatAt(3.25));
        Assert.Null(pipeline.BeatAt(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveOverrideAvoidsMissingDefaultAndInactiveBindings(bool blackboard)
    {
        var missing = new ProjectAsset(Guid.NewGuid(), AssetKind.Midi, "Assets/missing.mid");
        var actual = Score("bound", 75);
        var input = (blackboard ? Subgraphs.Port(true, "音符", "Notes", 0, 0) : NodeCatalog.Create("Midi", 0, 0))
            with { AssetId = missing.Id };
        var notes = NodeCatalog.Create("Notes", 0, 0);
        var output = Subgraphs.Port(false, "画面", "Layer", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "效果", new([input, notes, output],
        [
            new(input.Id, blackboard ? "value" : "notes", notes.Id, "notes"),
            new(notes.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Generator };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id) { Start = .5, Duration = 1 };
        var clip = new Clip(Guid.NewGuid(), "可见", ClipKind.Effect, 1, 3)
        {
            Generator = effect.Bind(input.Id.ToString("N"), actual.Id),
            Effects = [effect with { Id = Guid.NewGuid(), Enabled = false }]
        };
        using var pipeline = await Load([missing, actual], [graph], Row(clip));
        Assert.Null(pipeline.Performance(missing.Id));
        Assert.NotNull(pipeline.Performance(actual.Id));
        Assert.Null(pipeline.BeatAt(1.25));
        Assert.Equal(75, pipeline.BeatAt(1.5)!.Bpm);
        Assert.Null(pipeline.BeatAt(2.5));

        var other = Score("other", 120);
        var two = clip with
        {
            Effects = [effect.Bind(input.Id.ToString("N"), other.Id) with { Id = Guid.NewGuid() }]
        };
        var row = Row(two);
        using var shared = await Load([missing, actual, other], [graph], row);
        Assert.Equal(row.Id, Assert.Single(shared.BeatTracks).Id);
        Assert.Null(shared.BeatAt(1.5));
        Assert.Null(shared.BeatAt(1.5, row.Id));

        var cleared = clip with { Generator = effect.Bind(input.Id.ToString("N"), Guid.Empty) };
        using var unbound = await Load([missing, actual], [graph], Row(cleared));
        Assert.Null(unbound.Performance(missing.Id));
        Assert.Null(unbound.Performance(actual.Id));
        Assert.Null(unbound.BeatAt(1.5));
    }

    private ProjectAsset Score(string name, int bpm)
    {
        var path = Path.Combine(root.FullName, name + ".nvasset");
        File.WriteAllText(path, $$$"""{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":8,"TrackNames":["弦"],"Notes":[],"BarCount":4,"Tempos":[{"Tick":0,"MicrosecondsPerQuarter":{{{(60000000d / bpm).ToString(System.Globalization.CultureInfo.InvariantCulture)}}} }],"Meters":[{"Tick":0,"Numerator":3,"Denominator":4}],"OffsetSeconds":0.25}}""");
        return FixtureMedia.Import(root.FullName, path);
    }

    private static Track Row(Clip clip) => new(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };

    private Task<FramePipeline> Load(ProjectAsset[] assets, GraphAsset[] graphs, params Track[] tracks)
    {
        var document = new ProjectDocument("节拍", 128, 128, new(30))
        {
            Assets = assets, Graphs = graphs, Sequence = new() { Tracks = tracks }
        };
        return FramePipeline.LoadAsync(new(Path.Combine(root.FullName, "test.nvproj"), document), default);
    }

    public void Dispose() => root.Delete(true);
}
