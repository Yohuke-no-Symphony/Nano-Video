using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering.Effects;

namespace NanoVideo.Rendering.Tests.Effects;

public sealed class ArcEffectsTests
{
    [Fact]
    public void FlatteningTheRailMovesTheKeysAndTheFirstSpectrumColumnTogether()
    {
        var frame = Sample(0) with { Spectrum = Enumerable.Repeat(1f, 96).ToArray(), ArcHeight = 0 };
        using var lanes = Render(frame, ArcEffects.DrawLanes);
        using var columns = Render(frame, ArcEffects.DrawSpectrum);
        Assert.True(lanes.GetPixel(223, 871).Alpha > 170);
        Assert.True(columns.GetPixel(208, 922).Alpha > 170);
        Assert.True(columns.GetPixel(208, 814).Alpha < 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(9)]
    public void DistributesLanesAndColorsUsingEveryProjectGroup(int count)
    {
        var definitions = Enumerable.Range(0, count).Select(i => new NoteGroupDefinition(Guid.NewGuid(), $"Group {i}")
        {
            Color = i == count - 1 ? 0xFFFF0000 : 0xFF00FF00, MinimumColumns = 2
        }).ToArray();
        var sample = Sample(60) with
        {
            Definitions = definitions, Groups = [count - 1], ArcHeight = 0,
            Spectrum = Enumerable.Repeat(1f, 32).ToArray()
        };
        using var silent = Render(sample, ArcEffects.DrawLanes);
        using var active = Render(sample with { Notes = [new(1, 1.8, 0, 70, 1)] }, ArcEffects.DrawLanes);
        var x = (int)(1716 - 1512d / count * .75);
        Assert.NotEqual(silent.GetPixel(x, 871), active.GetPixel(x, 871));
        using var spectrum = Render(sample, ArcEffects.DrawSpectrum);
        var end = spectrum.GetPixel(1704, 910);
        Assert.True(end.Red > end.Green);
        if (count > 1)
        {
            var first = spectrum.GetPixel(216, 910);
            Assert.True(first.Green > first.Red);
        }
    }

    [Fact]
    public void SpectrumRespondsWithNoMidiTracks()
    {
        var frame = Sample(0) with { Groups = [], TrackNames = [], Spectrum = new float[12] };
        using var silent = Render(frame, ArcEffects.DrawSpectrum);
        frame.Spectrum[0] = 1;
        using var active = Render(frame, ArcEffects.DrawSpectrum);
        Assert.False(silent.GetPixelSpan().SequenceEqual(active.GetPixelSpan()));
    }

    [Fact]
    public void MirrorsTheLowestBandAndKeepsTheLengthWhenInstrumentActivityChanges()
    {
        var spectrum = new float[96];
        spectrum[0] = 1;
        var frame = Sample(60) with { Spectrum = spectrum };
        using var silent = Render(frame, ArcEffects.DrawSpectrum);
        using var active = Render(frame with { Notes = [new(1, 2, 0, 65, 1)] }, ArcEffects.DrawSpectrum);
        foreach (var x in new[] { 956, 963 })
        {
            Assert.True(silent.GetPixel(x, 945).Alpha > 175);
            Assert.True(active.GetPixel(x, 945).Alpha > 175);
            Assert.True(silent.GetPixel(x, 962).Alpha < 80);
            Assert.True(active.GetPixel(x, 962).Alpha < 80);
        }
        Assert.True(silent.GetPixel(972, 945).Alpha < 80);
        Assert.NotEqual(silent.GetPixel(956, 900), active.GetPixel(956, 900));
    }

    [Fact]
    public void SupportsSeekingAndLongNotesWithoutReassigningColumns()
    {
        NoteEvent[] notes = [new(0.5, 2, 0, 56, 0.8f), new(1, 1.8, 0, 65, 1)];
        var layout = NoteLayout.Create(notes, [0], true);
        var current = Sample(60) with { Notes = notes, Layout = layout };
        using var first = Render(current, ArcEffects.DrawLanes);
        using var prior = Render(current with { Frame = new(59, new(60)) }, ArcEffects.DrawLanes);
        using var seek = Render(current, ArcEffects.DrawLanes);
        Assert.True(first.GetPixelSpan().SequenceEqual(seek.GetPixelSpan()));
        Assert.True(Brightening(prior, first) > 16);
    }

    [Fact]
    public void StageWithoutATitleDoesNotAddSceneSpecificArtwork()
    {
        var sample = Sample(210) with { Spectrum = [1, .7f, .9f] };
        using var initial = Render(sample, ArcEffects.DrawStage);
        foreach (var scene in new[] { 1, 2, 3, 4, 512 })
        {
            using var actual = Render(sample with { Chapter = scene, AnchorX = .28f }, ArcEffects.DrawStage);
            Assert.True(initial.GetPixelSpan().SequenceEqual(actual.GetPixelSpan()));
        }
    }

    [Fact]
    public void UnassignedTracksRemainDistinctWithAPrecomputedLayout()
    {
        NoteEvent[] notes = [new(0, 1, 0, 61, .7f), new(0, 1, 1, 63, 1), new(0, 1, 2, 65, .9f)];
        int[] groups = [-1, 0, -1];
        var sample = Sample(0) with
        {
            TrackNames = ["A", "B", "C"], Groups = groups, Notes = notes,
            Layout = NoteLayout.Create(notes, groups, true)
        };
        using var automatic = Render(sample, ArcEffects.DrawLanes);
        using var explicitGroups = Render(sample with { Groups = [1, 0, 2], Layout = null }, ArcEffects.DrawLanes);
        Assert.True(automatic.GetPixelSpan().SequenceEqual(explicitGroups.GetPixelSpan()));
    }

    [Fact]
    public void ChapterPrefixSplittingIsAnExplicitStyle()
    {
        var sample = Sample(60) with { Title = "MIX Demo" };
        using var literal = Render(sample, ArcEffects.DrawStage);
        using var split = Render(sample with { Style = new() { SplitTitlePrefix = true } }, ArcEffects.DrawStage);
        Assert.False(literal.GetPixelSpan().SequenceEqual(split.GetPixelSpan()));
    }

    private static int Brightening(SKBitmap before, SKBitmap after)
    {
        var peak = 0;
        for (var x = 204; x < 1716; x++)
        {
            var u = (x - 960) / 756d;
            var y = (int)Math.Round(871 - 83 * u * u);
            for (var j = y - 10; j <= y + 10; j++)
            {
                var change = after.GetPixel(x, j).Green - before.GetPixel(x, j).Green;
                peak = Math.Max(peak, change);
            }
        }
        return peak;
    }

    private static EffectFrame Sample(long frame) =>
        new(new(frame, new(60)), [], [], [0, 2], ["Track"], [0], 0, frame / 60d, 10, 0.5f, 0.5f, 1, 0, 0, 300);

    private static SKBitmap Render(EffectFrame frame, Action<SKCanvas, EffectFrame> draw)
    {
        var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        draw(canvas, frame);
        return bitmap;
    }
}
