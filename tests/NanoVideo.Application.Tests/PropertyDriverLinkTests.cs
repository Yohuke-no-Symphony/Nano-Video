using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class PropertyDriverLinkTests
{
    private const string ANGLE = nameof(ClipTransform.Rotation);
    private const string OPACITY = nameof(ClipTransform.Opacity);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompositionCopiesMatchNewInstanceAndInputIdsWhileKeepingExternalControllers(bool linked)
    {
        var original = Document();
        var source = original.Sequence.Tracks[0];
        var copy = TimelineFiles.Create(original, "副本", original.TimelineId, linked: linked);
        var track = copy.Sequence.Tracks[0];
        var shot = track.Clips[0];
        var effect = shot.Effects[0];
        var port = copy.Graphs.Single(g => g.Id == effect.GraphId).Graph.Nodes.Single().Id.ToString("N");
        Assert.NotEqual(source.Id, track.Id);
        Assert.NotEqual(source.Clips[0].Id, shot.Id);
        Assert.NotEqual(source.Clips[0].Effects[0].Id, effect.Id);
        Assert.Equal(linked, source.Clips[0].Effects[0].GraphId == effect.GraphId);
        Assert.Equal(linked, source.Clips[0].Effects[0].Parameters.Keys.Single() == port);
        Assert.Equal(new PropertyReference(shot.Id, ANGLE), track.Drivers[ANGLE][0].Source);
        Assert.Equal(new PropertyReference(effect.Id, port), shot.Drivers[ANGLE][0].Source);
        Assert.Equal(new PropertyReference(shot.Id, OPACITY), effect.Drivers[port][0].Source);
        Assert.NotEqual(source.Drivers[ANGLE][0].Id, track.Drivers[ANGLE][0].Id);
        Assert.NotEqual(source.Clips[0].Drivers[ANGLE][0].Id, shot.Drivers[ANGLE][0].Id);
        Assert.Equal(source.Clips[0].Drivers[ANGLE][1].ControllerId, shot.Drivers[ANGLE][1].ControllerId);
        Assert.Equal(2, effect.Parameters[port]);
    }

    [Fact]
    public void IndependentPasteRetainsFreshDriverIdsAndRewritesTheCopiedGraphPort()
    {
        var original = Document();
        var shot = original.Sequence.Tracks[0].Clips[0];
        var cloned = CompositionGraph.CloneAssets(original, [shot.Id]);
        var copy = cloned.Sequence.Tracks[0].Clips[0];
        var effect = copy.Effects[0];
        Assert.Equal(shot.Id, copy.Id);
        Assert.Equal(shot.Effects[0].Id, effect.Id);
        Assert.NotEqual(shot.Effects[0].GraphId, effect.GraphId);
        Assert.Equal(shot.Drivers[ANGLE][0].Id, copy.Drivers[ANGLE][0].Id);
        Assert.NotEqual(shot.Drivers[ANGLE][0].Source!.Value.Property, effect.Parameters.Keys.Single());
        Assert.Equal(effect.Parameters.Keys.Single(), copy.Drivers[ANGLE][0].Source!.Value.Property);
        Assert.Equal(effect.Parameters.Keys.Single(), effect.Drivers.Keys.Single());
    }

    [Fact]
    public void LinkedMotionRetainsLocalIdsAcrossReorderAndStillResolvesAfterDisconnectingEffects()
    {
        var document = Document();
        var source = document.Sequence.Tracks[0].Clips[0];
        var target = new Clip(Guid.NewGuid(), "副本", ClipKind.Image, 5, 5);
        document = Pair(document, source, target);
        var effects = ClipLinks.Connect(document, target.Id, source.Id, ClipLinkKind.Effects);
        var linked = ClipLinks.Connect(effects, target.Id, source.Id, ClipLinkKind.Animation);
        var clips = linked.Sequence.Tracks[0].Clips;
        var local = clips[1].Drivers[ANGLE];
        var localEffect = clips[1].Effects.Single();
        var port = localEffect.Parameters.Keys.Single();
        Assert.NotEqual(source.Effects[0].Id, localEffect.Id);
        Assert.Equal(new PropertyReference(localEffect.Id, port), local[0].Source);
        Assert.Equal(new PropertyReference(target.Id, OPACITY), localEffect.Drivers[port][0].Source);
        Assert.NotEqual(source.Drivers[ANGLE][0].Id, local[0].Id);
        var change = clips[0] with
        {
            Drivers = new()
            {
                [ANGLE] = [source.Drivers[ANGLE][1] with { Enabled = false }, source.Drivers[ANGLE][0]]
            }
        };
        var updated = ClipLinks.Propagate(linked, Pair(linked, change, clips[1]));
        var targetDrivers = updated.Sequence.Tracks[0].Clips[1].Drivers[ANGLE];
        Assert.Equal([local[1].Id, local[0].Id], targetDrivers.Select(driver => driver.Id));
        Assert.False(targetDrivers[0].Enabled);
        Assert.Equal(local[0].Source, targetDrivers[1].Source);
        var unlinked = ClipLinks.Disconnect(updated, target.Id, ClipLinkKind.Effects);
        var independent = unlinked.Sequence.Tracks[0].Clips[1];
        var ownEffect = independent.Effects.Single();
        var ownPort = ownEffect.Parameters.Keys.Single();
        Assert.NotEqual(port, ownPort);
        Assert.Equal(new PropertyReference(ownEffect.Id, ownPort), independent.Drivers[ANGLE][1].Source);
        Assert.Equal(new PropertyReference(target.Id, OPACITY), ownEffect.Drivers[ownPort][0].Source);
    }

    [Fact]
    public void LinkedPasteKeepsGroupLocalReferencesWhenAnUnrelatedStepChanges()
    {
        var document = Document();
        var source = document.Sequence.Tracks[0].Clips[0];
        var peer = new Clip(Guid.NewGuid(), "同组", ClipKind.Image, 5, 5);
        var target = new Clip(Guid.NewGuid(), "复制", ClipKind.Image, 10, 5);
        var copiedPeer = peer with { Id = Guid.NewGuid(), Start = 15 };
        var original = source.Drivers[ANGLE];
        source = source with
        {
            Drivers = new() { [ANGLE] = [original[0] with { Source = new(peer.Id, ANGLE) }, original[1]] }
        };
        target = target with
        {
            Drivers = PropertyDriver.Remap(source.Drivers, new Dictionary<Guid, Guid> { [peer.Id] = copiedPeer.Id })
        };
        var first = Pair(document, source, target, peer, copiedPeer);
        var linked = ClipLinks.Connect(first, target.Id, source.Id, ClipLinkKind.Animation, keepCopiedDrivers: true);
        var live = linked.Sequence.Tracks[0].Clips;
        var edited = live[0] with
        {
            Drivers = new() { [ANGLE] = [source.Drivers[ANGLE][0], original[1] with { Enabled = false }] }
        };
        var result = ClipLinks.Propagate(linked, Pair(linked, edited, live[1], peer, copiedPeer));
        var drivers = result.Sequence.Tracks[0].Clips[1].Drivers[ANGLE];
        Assert.Equal(copiedPeer.Id, drivers[0].Source!.Value.ObjectId);
        Assert.Equal(target.Drivers[ANGLE][0].Id, drivers[0].Id);
        Assert.False(drivers[1].Enabled);
    }

    private static ProjectDocument Pair(ProjectDocument document, params Clip[] clips) => document with
    {
        Sequence = new() { Tracks = [document.Sequence.Tracks[0] with { Clips = clips }] }
    };

    private static ProjectDocument Document()
    {
        var node = new VisualNode(Guid.NewGuid(), "EffectInput", "增益", 0, 0)
        {
            Ports = [new("value", "增益", "Number", true)]
        };
        var graph = new GraphAsset(Guid.NewGuid(), "曝光", new([node], [])) { Kind = GraphKind.Filter };
        var key = node.Id.ToString("N");
        var clip = new Clip(Guid.NewGuid(), "原图", ClipKind.Image, 0, 5);
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Parameters = new() { [key] = 2 },
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Add) { Source = new(clip.Id, OPACITY) }] }
        };
        clip = clip with
        {
            Effects = [effect],
            Drivers = new()
            {
                [ANGLE] =
                [
                    new(Guid.NewGuid(), DriverOperation.Add) { Source = new(effect.Id, key) },
                    new(Guid.NewGuid(), DriverOperation.Multiply) { ControllerId = Guid.NewGuid(), Output = "Speed" }
                ]
            }
        };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips = [clip],
            Drivers = new() { [ANGLE] = [new(Guid.NewGuid(), DriverOperation.Add) { Source = new(clip.Id, ANGLE) }] }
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
