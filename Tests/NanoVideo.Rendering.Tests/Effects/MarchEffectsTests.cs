using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using NanoVideo.Rendering.Effects;

namespace NanoVideo.Rendering.Tests.Effects;

[Collection(nameof(RenderingLocalizationCollection))]
public sealed class MarchEffectsTests
{
    [Fact]
    public void GroupNamesFollowTheEditorLanguageWithoutChangingTrackMatchingOrRenderedCaptions()
    {
        var original = LanguageCatalog.Current;
        string[] tracks = ["Trumpet", "法国号", "Trombone", "低音号", "小军鼓", "Flute"];
        var frame = Frame(0, [], tracks);
        using var reference = Render(frame);
        using var intro = Render(frame with { SwitchTime = 5 });
        try
        {
            foreach (var pack in LanguageCatalog.Packs)
            {
                LanguageCatalog.Use(pack.LanguageID);
                Assert.Equal(pack.Strings["InstrumentTrumpet"], InstrumentGroups.MarchNames[0]);
                Assert.Equal(pack.Strings["InstrumentPercussion"], InstrumentGroups.SuiteNames[0]);
                Assert.Equal([0, 1, 2, 3, 4, 5], InstrumentGroups.March(tracks));
                Assert.Equal([5, 5, 5, 5, 0, 1], InstrumentGroups.Suite(tracks));
                using var localized = Render(frame);
                using var localizedIntro = Render(frame with { SwitchTime = 5 });
                Assert.True(reference.GetPixelSpan().SequenceEqual(localized.GetPixelSpan()));
                Assert.True(intro.GetPixelSpan().SequenceEqual(localizedIntro.GetPixelSpan()));
            }
        }
        finally
        {
            LanguageCatalog.Use(original);
        }
    }

    [Fact]
    public void NarrowDigitsRemainLegibleAfterTheMeasurePassesThePlayhead()
    {
        var frame = Frame(14406, [], []) with { Bars = Enumerable.Range(0, 146).Select(i => i * 2d).ToArray() };
        using var pixels = Render(frame);
        var ink = Enumerable.Range(938, 32)
            .Where(x => Enumerable.Range(869, 17).Any(y => pixels.GetPixel(x, y).Red >= 155)).ToArray();
        Assert.InRange(ink.Last() - ink.First(), 21, 31);
    }

    [Fact]
    public void UsesExplicitGroupsAndRecognizesEnglishOrChineseNames()
    {
        string[] tracks = ["Trumpet", "French Horn", "次中音长号", "大号", "大鼓", "Flute"];
        Assert.Equal([0, 1, 2, 3, 4, 5], InstrumentGroups.March(tracks));
        Assert.Equal([2, 1, 2, 3, 4, 5], InstrumentGroups.March(tracks, [2, -1]));
    }

    [Fact]
    public void MeasuresAndBarsMoveLeftWhileThePlayheadStaysFixed()
    {
        var notes = new NoteEvent[] { new(40, 41, 0, 60, 1) };
        var frame = Frame(2388, notes, ["小号"]);
        using var before = Render(frame);
        using var hit = Render(frame with { Frame = new(2400, new(60)) });
        using var after = Render(frame with { Frame = new(2412, new(60)) });
        Assert.InRange(FirstLit(before, 980) - FirstLit(after, 980), 119, 121);
        Assert.InRange(FirstLit(hit, 980), 959, 961);
        Assert.InRange(FirstLit(hit, 980) - FirstLit(after, 980), 59, 61);
        Assert.True(before.GetPixel(960, 906).Green > 180);
        Assert.True(after.GetPixel(960, 906).Green > 180);
        Assert.True(hit.GetPixel(975, 980).Green > before.GetPixel(1035, 980).Green);
    }

    [Fact]
    public void RingRespondsToTheSelectedBandAndTracksItsAnchor()
    {
        var frame = Frame(0, [], []) with { AnchorX = 0.25f };
        using var silent = Render(frame);
        frame.Spectrum[0] = 1;
        using var loud = Render(frame);
        Assert.True(loud.GetPixel(480, 452).Red > silent.GetPixel(480, 452).Red + 90);
        Assert.Equal(loud.GetPixel(568, 540), silent.GetPixel(568, 540));
    }

    [LocalEffectFact("NANOVIDEO_MARCH_SCORE")]
    public void ChecksLeadInAndEnsembleAgainstLocalScore()
    {
        var score = MarchScore.Load(Environment.GetEnvironmentVariable("NANOVIDEO_MARCH_SCORE")!);
        Assert.Equal(16, score.TrackNames.Length);
        var example = Environment.GetEnvironmentVariable("NANOVIDEO_MARCH_VARIANT") == "Example";
        Assert.Equal(example ? 6214 : 6295, score.Notes.Length);
        Assert.Equal(291, score.DurationSeconds);
        Assert.Equal(8, score.Bars[4]);
        Assert.Equal(40, score.Bars[20]);
        var groups = InstrumentGroups.March(score.TrackNames);
        var layout = NoteLayout.Create(score.Notes, groups, false);
        var frame = Frame(0, [], score.TrackNames) with
        {
            SwitchTime = 40, Bars = score.Bars, Layout = layout,
            LowPitches = score.LowPitches, HighPitches = score.HighPitches
        };
        SKBitmap Sample(int index)
        {
            var time = index / 60d;
            return Render(frame with
            {
                Frame = new(index, new(60)),
                Notes = score.Notes.Where(n => n.Start < time + 3.3 && n.End > time - 3.3).ToArray()
            });
        }
        using var intro = Sample(0);
        using var flute = Sample(480);
        using var brass = Sample(2400);
        using var horn = Sample(2430);
        using var tail = Sample(17400);
        using var ensemble = Sample(2900);
        EffectEvidence.Save(ensemble, "march-2900");
        Assert.True(IsLit(intro, 75));
        Assert.True(IsLit(flute, 65));
        Assert.True(IsLit(brass, 14));
        Assert.True(IsLit(horn, 66) && IsLit(horn, 76));
        Assert.True(IsLit(tail, 13) && IsLit(tail, 171));
    }

    private static bool IsLit(SKBitmap pixels, int y)
    {
        for (var row = 888 + y - 3; row <= 888 + y + 3; row++)
        {
            for (var x = 964; x < 969; x++)
            {
                if (pixels.GetPixel(x, row).Green > 165)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static EffectFrame Frame(int index, NoteEvent[] notes, string[] tracks) =>
        new(new(index, new(60)), new float[80], notes, [0, 40, 42], tracks,
            InstrumentGroups.March(tracks), 0, index / 60d, 50, 0.5f, 0.5f, 1, 0, 0, 300);

    private static int FirstLit(SKBitmap pixels, int y)
    {
        for (var x = 200; x < pixels.Width; x++)
        {
            if ((x < 959 || x > 960) && pixels.GetPixel(x, y).Green > 175)
            {
                return x;
            }
        }
        return -1;
    }

    private static SKBitmap Render(EffectFrame frame)
    {
        var pixels = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Black);
        MarchEffects.DrawRing(canvas, frame);
        MarchEffects.DrawBars(canvas, frame);
        return pixels;
    }
}
