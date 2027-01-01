using NanoVideo.Core.Projects;
using NanoVideo.Core.Graph;

namespace NanoVideo.Timeline.Tests;

public sealed class VectorTimelineTests
{
    [Fact]
    public void AddingMovingAndDeletingKeysIsAtomicAndChecksBothComponents()
    {
        var key = new Keyframe(0, new Vector2(10, 20));
        var curves = TimelineProperties.SetKey([], "Position", 0, key);
        curves = TimelineProperties.SetKey(curves, "Position", 2, key with { Time = 2, Vector = new(30, 50) });
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetKey(curves, "Position", 0, key with { Time = 2 }));
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetKey(curves, "Position", 0, key with { InTangentY = double.NaN }));
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetKey(curves, "Position", 0, key with { Vector = new(10, double.PositiveInfinity) }));
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetKey(curves, "Position", 0, new(0, 20)));
        var moved = TimelineProperties.SetKey(curves, "Position", 0, key with { Time = 1 });
        Assert.Equal(new Vector2(20, 35), TimelineEngine.TransformAt(new(), moved, 1.5).Position);
        Assert.Equal(new Vector2(10, 20), TimelineEngine.TransformAt(new(), moved, .5).Position);
        moved = TimelineProperties.SetKey(moved, "Position", 1, null);
        Assert.Equal(new Vector2(30, 50), Assert.Single(moved.Single().Keys).Vector);
        Assert.Empty(TimelineProperties.SetKey(moved, "Position", 2, null));
    }

    [Fact]
    public void EditingNearCoincidentMigratedKeysOnlyChangesOneTime()
    {
        var curve = AnimationCurve.Merge("Position", new("X", [new(1, 8)]), new("Y", [new(1.00000001, 4)]), default);
        var key = curve.Keys[1];
        Assert.Same(key, curve.KeyAt(1.000000009));
        var edited = TimelineProperties.SetKey([curve], "Position", key.Time, key with { Vector = new(5, 6) });
        Assert.Equal(2, edited[0].Keys.Length);
        Assert.Equal(curve.Keys[0], edited[0].Keys[0]);
        Assert.Equal(new Vector2(5, 6), edited[0].Keys[1].Vector);
        var remaining = TimelineProperties.SetKey(edited, "Position", 1, null);
        Assert.Equal(key.Time, Assert.Single(remaining[0].Keys).Time);
    }

    [Fact]
    public void BlackboardVectorOverrideIsTypedAndResetLeavesOtherInputsIntact()
    {
        var input = new VisualNode(Guid.NewGuid(), "GraphInput", "位置", 0, 0)
        {
            Ports = [new("value", "位置", "Vector2", true)]
        };
        var graph = new GraphAsset(Guid.NewGuid(), "移动", new([input], [])) { Kind = GraphKind.Generator };
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id) { Parameters = new() { ["other"] = 4 } };
        var updated = EffectInputs.SetVector(graph, instance, input.Id, new(10, 20));
        Assert.Equal(new Vector2(10, 20), updated.VectorParameters[input.Id.ToString("N")]);
        Assert.True(EffectInputs.HasOverride(updated, input.Id));
        Assert.False(EffectInputs.HasOverride(instance, input.Id));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetNumber(graph, updated, input.Id, 1));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetVector(graph, updated, input.Id, new(2, double.NaN)));
        var reset = EffectInputs.Reset(graph, updated, input.Id);
        Assert.False(EffectInputs.HasOverride(reset, input.Id));
        Assert.Equal(4, reset.Parameters["other"]);
    }

    [Fact]
    public void StretchAndSplitRespectVectorTangentsMaskAndParentTime()
    {
        var curve = new AnimationCurve("Position", [
            new(0, new Vector2(10, 20))
            {
                Interpolation = InterpolationKind.Cubic, OutTangent = 5,
                InterpolationY = InterpolationKind.Cubic, OutTangentY = -8
            },
            new(4, new Vector2(50, 30)) { InTangent = 11, InTangentY = 13 }
        ]);
        var parent = new Track(Guid.NewGuid(), "组", TrackKind.Group) { Curves = [curve with { Property = "Anchor" }] };
        var clip = new Clip(Guid.NewGuid(), "画面", ClipKind.Image, 1, 4)
        {
            Mask = new(), Curves = [curve, curve with { Property = "MaskOffset" }]
        };
        var track = new Track(Guid.NewGuid(), "轨", TrackKind.Standard) { ParentId = parent.Id, Clips = [clip] };
        var sequence = new TimelineSequence { Tracks = [parent, track] };
        var stretched = TimelineEdit.Resize(sequence, clip.Id, 1, 8, true);
        var keys = stretched.Tracks[1].Clips[0].Curves[0].Keys;
        Assert.Equal(-4, keys[0].OutTangentY);
        Assert.Equal(6.5, keys[1].InTangentY);
        var split = TimelineEdit.Split(stretched, clip.Id, 4);
        var engine = new TimelineEngine(split);
        foreach (var t in new[] { 1, 1.5, 3.9, 4, 5, 6.75, 8.9 })
        {
            var frame = engine.At(t);
            var sample = Assert.Single(frame.Tracks.Single(s => s.Track.Id == track.Id).Clips);
            var expected = curve.EvaluateVector((t - 1) / 2);
            Assert.Equal(expected.X, sample.Transform.X, 10);
            Assert.Equal(expected.Y, sample.Transform.Y, 10);
            Assert.Equal(sample.Transform.Position, LayerChannels.At(sample.Clip, sample.LocalSeconds).Mask!.Offset);
            Assert.Equal(curve.EvaluateVector(t), frame.Tracks.Single(s => s.Track.Id == parent.Id).Transform.Anchor);
        }
    }
}
