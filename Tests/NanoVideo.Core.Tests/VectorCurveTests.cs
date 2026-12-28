using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class VectorCurveTests
{
    [Fact]
    public void VectorDefaultsAndSerializationKeepBothComponentsAndNoAxisAliases()
    {
        var clip = new Clip(Guid.NewGuid(), "位置", ClipKind.Image, 0, 2);
        Assert.Equal(default, clip.Transform.Position);
        Assert.Equal(new Vector2(1, 1), clip.Transform.Scale);
        Assert.Equal(new Vector2(.5, .5), clip.Transform.Anchor);
        Assert.Equal(new Vector2(.5, .5), clip.Focus);
        var value = new Vector2(123.456789012345, -234.987654321098);
        var key = new Keyframe(0, value)
        {
            Interpolation = InterpolationKind.Smooth,
            InterpolationY = InterpolationKind.Cubic,
            InTangentY = 12.5,
            OutTangentY = -.25
        };
        clip = clip with
        {
            Transform = new() { X = value.X, Y = value.Y }, FocusX = .875,
            Mask = new() { Offset = value }, Curves = [new("Position", [key])]
        };
        var json = JsonSerializer.SerializeToElement(clip);
        Assert.False(json.TryGetProperty("FocusX", out _));
        Assert.False(json.GetProperty("Transform").TryGetProperty("X", out _));
        Assert.False(json.GetProperty("Mask").TryGetProperty("OffsetY", out _));
        var loaded = json.Deserialize<Clip>()!;
        Assert.Equal(value, loaded.Transform.Position);
        Assert.Equal(new Vector2(.875, .5), loaded.Focus);
        Assert.Equal(value, loaded.Mask!.Offset);
        Assert.Equal(key, Assert.Single(loaded.Curves.Single().Keys));
        Assert.Equal(value, loaded.Curves[0].EvaluateVector(-1));
    }

    [Fact]
    public void MergingAndInsertingPreservesUnalignedHermiteSegmentsIncludingBothOutsideKeys()
    {
        var x = new AnimationCurve("X", [
            new(-1, -4) { Interpolation = InterpolationKind.Smooth, OutTangent = 10 },
            new(2, 8) { InTangent = 12, Interpolation = InterpolationKind.Step },
            new(3, 32) { Interpolation = InterpolationKind.Cubic, OutTangent = 5 }
        ]);
        var y = new AnimationCurve("Y", [
            new(0, 12) { Interpolation = InterpolationKind.Cubic, OutTangent = 2 },
            new(4, 20) { InTangent = -1 }
        ]);
        var curve = AnimationCurve.Merge("Position", x, y, default);
        Assert.Equal([-1d, 0, 2, 3, 4], curve.Keys.Select(k => k.Time));
        curve = curve.InsertVectorKey(.5).InsertVectorKey(2.5).InsertVectorKey(4.5).InsertVectorKey(-2);
        Assert.Same(curve, curve.InsertVectorKey(.5));
        var times = Enumerable.Range(-120, 421).Select(i => i / 60d)
            .Concat(curve.Keys.SelectMany(k => new[] { k.Time - 1e-9, k.Time, k.Time + 1e-9 }));
        foreach (var t in times)
        {
            var u = Math.Clamp((t + 1) / 3, 0, 1);
            var v = Math.Clamp(t / 4, 0, 1);
            var expectedX = t < 3 ? -4 + 12 * (3 * u * u - 2 * u * u * u) : 32;
            var expectedY = 12 + 8 * v + 12 * v * v - 12 * v * v * v;
            var actual = curve.EvaluateVector(t);
            Assert.Equal(expectedX, actual.X, 10);
            Assert.Equal(expectedY, actual.Y, 10);
        }
    }

    [Fact]
    public void SplittingAdjacentSmoothSegmentsDoesNotRestoreDormantTangents()
    {
        var x = new AnimationCurve("X", [
            new(0, 0) { Interpolation = InterpolationKind.Smooth },
            new(2, 100) { Interpolation = InterpolationKind.Smooth, InTangent = 32, OutTangent = -8 },
            new(4, 0)
        ]);
        var y = new AnimationCurve("Y", [new(1, 10), new(3, 20)]);
        var merged = AnimationCurve.Merge("Position", x, y, default);
        Assert.Equal(84.375, merged.EvaluateVector(1.5).X, 10);
        Assert.Equal(84.375, merged.EvaluateVector(2.5).X, 10);
    }

    [Fact]
    public void EditingOneComponentKeepsTheOtherTrajectoryAndStaticDefaults()
    {
        var old = new AnimationCurve("Y", [new(0, 0) { Interpolation = InterpolationKind.Smooth }, new(2, 100)]);
        var curve = AnimationCurve.Merge("Position", null, old, new(-20, 40)).InsertVectorKey(1);
        Assert.Equal(new Vector2(-20, 50), curve.Keys[1].Vector);
        var key = curve.Keys[1].WithComponent(0, new(4, 80) { Interpolation = InterpolationKind.Step });
        Assert.Equal(1, key.Time);
        Assert.Equal(80, key.Vector.X);
        Assert.Equal(curve.Keys[1].Component(1), key.Component(1));
        var edited = curve with { Keys = [curve.Keys[0], key, curve.Keys[2]] };
        Assert.Equal(15.625, edited.EvaluateVector(.5).Y, 10);
        Assert.Equal(84.375, edited.Component(1).Evaluate(1.5), 10);
        Assert.Equal(80, edited.EvaluateVector(1.5).X);
    }
}
