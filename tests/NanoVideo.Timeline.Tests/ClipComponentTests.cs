using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class ClipComponentTests
{
    [Fact]
    public void MotionComposesWithBaseAndGlyphsWithoutEditingKeys()
    {
        var clip = Title();
        var baseKey = new Keyframe(0, new Vector2(100, 50));
        var original = Sequence(clip with { Curves = [new("Position", [baseKey])] });
        var slide = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        var wave = ComponentCatalog.Get(EffectRole.TextMotion).Create(Guid.NewGuid());
        var scene = ClipComponents.Attach(ClipComponents.Attach(original, clip.Id, slide), clip.Id, wave);
        var at = new TimelineEngine(scene).At(.25).Tracks.Single().Clips.Single();
        Assert.Equal(new Vector2(100, 30), at.Transform.Position);
        var glyph = ComponentMotion.Text(at.Clip, at.LocalSeconds, null)!;
        Assert.Equal(-20, glyph(0).Offset.Y, 6);
        Assert.NotEqual(glyph(0), glyph(1));
        var off = TimelineProperties.ChangeEffect(scene, slide.Id, item => item with { Enabled = false });
        Assert.Equal(baseKey.Vector, new TimelineEngine(off).At(.25).Tracks.Single().Clips.Single().Transform.Position);
        Assert.Same(baseKey, original.Tracks[0].Clips[0].Curves[0].Keys[0]);
        Assert.Empty(original.Tracks[0].Clips[0].Effects);
    }

    [Fact]
    public void SwapKeepsMotionAndMarksTextDependencyForExplicitRebind()
    {
        var clip = Title();
        var wave = ComponentCatalog.Get(EffectRole.TextMotion).Create(Guid.NewGuid());
        var slide = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        var scene = ClipComponents.Attach(ClipComponents.Attach(Sequence(clip), clip.Id, wave), clip.Id, slide);
        var movie = ClipComponents.ReplaceContent(scene, clip.Id, new MovieContent { AssetId = Guid.NewGuid() });
        var replacement = ClipComponents.GetClip(movie, clip.Id);
        Assert.True(replacement.HasSound);
        Assert.Null(replacement.Text);
        Assert.True(replacement.Effects[0].MissingDependency);
        Assert.False(replacement.Effects[0].Enabled);
        Assert.Same(slide, replacement.Effects[1]);
        Assert.Throws<InvalidOperationException>(() => ClipComponents.Rebind(movie, clip.Id, wave.Id));
        Assert.Throws<InvalidOperationException>(() => ClipComponents.Attach(movie, clip.Id, wave with { Id = Guid.NewGuid() }));
        var back = ClipComponents.ReplaceContent(movie, clip.Id, new TextContent { Text = new("Rebound") }, true);
        Assert.Equal(2, back.Tracks.Length);
        Assert.Single(back.Tracks.SelectMany(t => t.Clips), c => c.Kind == ClipKind.Audio);
        Assert.False(ClipComponents.GetClip(back, clip.Id).Effects[0].Enabled);
        var rebound = ClipComponents.Rebind(back, clip.Id, wave.Id);
        Assert.Equal(wave, ClipComponents.GetClip(rebound, clip.Id).Effects[0]);
        Assert.Equal(ClipKind.Text, clip.Kind);
    }

    [Fact]
    public void GraphSlotsAndStagesAreValidatedAndRespectTrackLocks()
    {
        var clip = Title();
        var vfx = ComponentCatalog.Get(EffectRole.VisualEffect).Create(Guid.NewGuid());
        var graph = ComponentCatalog.Get(EffectRole.Graph).Create(Guid.NewGuid());
        var scene = ClipComponents.Attach(ClipComponents.Attach(Sequence(clip), clip.Id, graph), clip.Id, vfx);
        var draft = new GraphAsset(Guid.NewGuid(), "Particles", new([], [])) { Kind = GraphKind.Vfx };
        Assert.Throws<InvalidOperationException>(() => ClipComponents.BindGraph(scene, vfx.Id, draft));
        var output = new VisualNode(Guid.NewGuid(), "GraphOutput", "Particles", 0, 0)
        {
            Ports = [new("value", "Particles", "Layer", false)]
        };
        var asset = draft with { Graph = new([output], []) };
        Assert.Throws<InvalidOperationException>(() => ClipComponents.BindGraph(scene, graph.Id, asset));
        var bound = ClipComponents.BindGraph(scene, vfx.Id, asset);
        Assert.Equal(asset.Id, ClipComponents.GetClip(bound, clip.Id).Effects[1].GraphId);
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.ReorderEffect(scene, clip.Id, vfx.Id, graph.Id));
        var canvas = ClipComponents.SetSpace(bound, vfx.Id, false);
        var moved = TimelineProperties.ReorderEffect(canvas, clip.Id, vfx.Id, graph.Id);
        Assert.Equal(vfx.Id, ClipComponents.GetClip(moved, clip.Id).Effects[0].Id);
        var locked = moved with { Tracks = [moved.Tracks[0] with { Locked = true }] };
        Assert.Throws<InvalidOperationException>(() => ClipComponents.ReplaceContent(locked, clip.Id, null));
    }

    [Fact]
    public void EdgeTransitionsRemainAtOuterEdgesAcrossTrimAndSplit()
    {
        var clip = Title();
        var graph = Guid.NewGuid();
        var scene = ClipComponents.SetEdge(Sequence(clip), clip.Id, EffectRole.Entrance, graph, .5);
        scene = ClipComponents.SetEdge(scene, clip.Id, EffectRole.Exit, graph, .6);
        var trim = TimelineEdit.Resize(scene, clip.Id, 1, 2);
        var edges = ClipComponents.GetClip(trim, clip.Id).Effects;
        Assert.Equal(2, edges.Length);
        Assert.Equal(.5, edges[0].Duration);
        Assert.Equal(.6, edges[1].Duration);
        var split = TimelineEdit.Split(trim, clip.Id, 2).Tracks.Single().Clips;
        Assert.Equal(EffectRole.Entrance, Assert.Single(split[0].Effects).Role);
        Assert.Equal(EffectRole.Exit, Assert.Single(split[1].Effects).Role);
    }

    [Fact]
    public void RawStackEditsCannotBypassMultiplicityOrDetachAnOutputInUse()
    {
        var clip = Title();
        var material = ComponentCatalog.Get(EffectRole.ContentMaterial).Create(Guid.NewGuid());
        var scene = ClipComponents.Attach(Sequence(clip), clip.Id, material);
        var extra = ComponentCatalog.Get(EffectRole.MaterialEffect).Create(Guid.NewGuid());
        var next = ClipComponents.Attach(scene, clip.Id, extra);
        next = ClipComponents.Attach(next, clip.Id, extra with { Id = Guid.NewGuid() });
        Assert.Equal(3, ClipComponents.GetClip(next, clip.Id).Effects.Length);
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.ChangeEffects(next, clip.Id,
            list => [.. list, material with { Id = Guid.NewGuid(), Enabled = false }]));
        Assert.Throws<InvalidOperationException>(() => ClipComponents.Attach(next, clip.Id,
            extra with { Id = Guid.NewGuid(), Start = double.NaN }));
        Assert.Throws<InvalidOperationException>(() => ClipComponents.Attach(next, clip.Id,
            extra with { Id = clip.Id }));
        var bound = TimelineProperties.ChangeClip(next, clip.Id, current => current with
        {
            Drivers = new() { ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Replace) { Source = new(extra.Id, "Mix") }] }
        });
        Assert.Throws<InvalidOperationException>(() => ClipComponents.Remove(bound, clip.Id, extra.Id));
        var extracted = TimelineProperties.ChangeClip(bound, clip.Id, current => current with
        {
            Drivers = [], Effects = current.Effects.Where(component => component.Id != extra.Id).ToArray()
        });
        Assert.Empty(ClipComponents.GetClip(extracted, clip.Id).Drivers);
        Assert.DoesNotContain(ClipComponents.GetClip(extracted, clip.Id).Effects, effect => effect.Id == extra.Id);
        Assert.Equal(2, ClipComponents.GetClip(ClipComponents.Remove(next, clip.Id, extra.Id), clip.Id).Effects.Length);
    }

    [Fact]
    public void SplittingOrRetrimmingDoesNotRestartMotion()
    {
        var clip = Title();
        var motion = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
        var scene = ClipComponents.Attach(Sequence(clip), clip.Id, motion);
        var split = TimelineEdit.Split(scene, clip.Id, 1.25);
        var trim = TimelineEdit.Resize(scene, clip.Id, 1.25, 2.75);
        var restored = TimelineEdit.Resize(trim, clip.Id, 0, 4);
        foreach (var time in new[] { 1.25, 1.5, 2.75 })
        {
            Vector2 Position(TimelineSequence sequence) =>
                new TimelineEngine(sequence).At(time).Tracks.Single().Clips.Single().Transform.Position;
            Assert.Equal(Position(scene), Position(split));
            Assert.Equal(Position(scene), Position(trim));
            Assert.Equal(Position(scene), Position(restored));
        }
    }

    private static Clip Title() => new(Guid.NewGuid(), "Title", ClipKind.Text, 0, 4) { Text = new("Title") };

    private static TimelineSequence Sequence(Clip clip) => new()
    {
        Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
    };
}
