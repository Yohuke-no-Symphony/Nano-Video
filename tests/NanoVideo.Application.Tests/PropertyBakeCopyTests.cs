using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class PropertyBakeCopyTests
{
    private const string ANGLE = nameof(ClipTransform.Rotation);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompositionCopyRekeysTheLayerAndAllChannelsIndependentlyOfGraphSharing(bool linked)
    {
        var original = Project();
        var document = TimelineFiles.Create(original, "副本", original.TimelineId, linked: linked);
        var row = document.Sequence.Tracks[0];
        var shot = row.Clips[0];
        var effect = shot.Effects[0];
        var port = document.Graphs.Single(asset => asset.Id == effect.GraphId).Graph.Nodes.Single().Id.ToString("N");
        var source = original.Sequence.Tracks[0];
        Assert.Equal(linked, source.Clips[0].Effects[0].Bakes.ContainsKey(port));
        Assert.Equal(port, Assert.Single(effect.Bakes).Key);
        Assert.Equal(port, Assert.Single(effect.Bakes[port][0].Channels).Property);
        Assert.Equal(5.5, effect.Bakes[port][0].Evaluate(.5).Scalar);
        Assert.NotSame(row.Bakes[ANGLE], source.Bakes[ANGLE]);
        Assert.NotSame(shot.Bakes[ANGLE][0].Channels[0].Keys, source.Clips[0].Bakes[ANGLE][0].Channels[0].Keys);
        Assert.NotSame(effect.Bakes[port], source.Clips[0].Effects[0].Bakes.Single().Value);
    }

    [Fact]
    public void AKeyOnlyEditPropagatesToLinkedClipsAndUnlinkRemapsTheEffectPort()
    {
        var original = Project();
        var source = original.Sequence.Tracks[0].Clips[0];
        var target = original.Sequence.Tracks[0].Clips[1];
        var effects = ClipLinks.Connect(original, target.Id, source.Id, ClipLinkKind.Effects);
        var linked = ClipLinks.Connect(effects, target.Id, source.Id, ClipLinkKind.Animation);
        var track = linked.Sequence.Tracks[0];
        var edit = track.Clips[0] with { Bakes = Layers(ANGLE, 42) };
        var updated = ClipLinks.Propagate(linked, linked with
        {
            Sequence = linked.Sequence with { Tracks = [track with { Clips = [edit, track.Clips[1]] }] }
        });
        var copied = updated.Sequence.Tracks[0].Clips[1];
        Assert.Equal(42, copied.Bakes[ANGLE][0].Evaluate(0).Scalar);
        Assert.NotSame(edit.Bakes[ANGLE], copied.Bakes[ANGLE]);
        Assert.Equal(3, track.Clips[1].Bakes[ANGLE][0].Evaluate(0).Scalar);
        var detached = ClipLinks.Disconnect(updated, target.Id, ClipLinkKind.Effects);
        var own = detached.Sequence.Tracks[0].Clips[1].Effects[0];
        var port = own.Parameters.Keys.Single();
        Assert.NotEqual(source.Effects[0].Bakes.Keys.Single(), port);
        Assert.Equal(port, own.Bakes.Keys.Single());
        Assert.Equal(port, own.Bakes[port][0].Channels[0].Property);
        Assert.Equal(5, own.Bakes[port][0].Evaluate(0).Scalar);
    }

    private static Dictionary<string, PropertyBake[]> Layers(string key, double value) =>
        new() { [key] = [new(new(0, 1), [new(key, [new(0, value), new(1, value + 1)])])] };

    private static ProjectDocument Project()
    {
        var node = new VisualNode(Guid.NewGuid(), "EffectInput", "数量", 0, 0)
        {
            Ports = [new("value", "数量", "Number", true)]
        };
        var port = node.Id.ToString("N");
        var graph = new GraphAsset(Guid.NewGuid(), "光照", new([node], [])) { Kind = GraphKind.Filter };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Parameters = new() { [port] = 1 }, Bakes = Layers(port, 5)
        };
        var first = new Clip(Guid.NewGuid(), "原图", ClipKind.Image, 0, 2)
        {
            Bakes = Layers(ANGLE, 3), Effects = [effect]
        };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [first, new(Guid.NewGuid(), "副本", ClipKind.Image, 2, 2)], Bakes = Layers(ANGLE, 1)
        };
        var sequence = new TimelineSequence { Tracks = [track] };
        var project = ProjectDocument.CreateDefault("关联");
        var timeline = new TimelineDocument(Guid.NewGuid(), "主合成", "Assets/Main.nvtimeline", project.Width,
            project.Height, project.FrameRate) { Sequence = sequence };
        return project with
        {
            Sequence = sequence, TimelineId = timeline.Id, TimelineName = timeline.Name, Timelines = [timeline], Graphs = [graph]
        };
    }
}
