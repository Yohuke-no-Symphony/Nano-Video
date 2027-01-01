using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Rendering.Effects;

namespace NanoVideo.Rendering.Tests.Effects;

[Collection(nameof(RenderingLocalizationCollection))]
public sealed class NoteEffectsTests
{
    [Fact]
    public void OnlyProjectLabelsAndStylesAffectGroupedRows()
    {
        var original = LanguageCatalog.Current;
        var frame = Frame(0, [new(0, .2, 0, 65, .7f)], ["Track A", "Track B"]) with
        {
            Groups = [0, 0],
            Definitions = [new(Guid.NewGuid(), "Custom") { Color = 0xFF44DDCC }]
        };
        using var reference = Render(frame);
        using var changed = Render(frame with { Definitions = [new(Guid.NewGuid(), "Other") { Color = 0xFF44DDCC }] });
        Assert.False(reference.GetPixelSpan().SequenceEqual(changed.GetPixelSpan()));
        try
        {
            foreach (var pack in LanguageCatalog.Packs)
            {
                LanguageCatalog.Use(pack.LanguageID);
                using var localized = Render(frame with { TrackNames = ["Snare", "大鼓"] });
                Assert.True(reference.GetPixelSpan().SequenceEqual(localized.GetPixelSpan()));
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
        var frame = Frame(14406, [], []) with { Bars = Enumerable.Range(0, 146).Select(i => VideoTime.FromSeconds(i * 2d)).ToArray() };
        using var pixels = Render(frame);
        var ink = Enumerable.Range(938, 32)
            .Where(x => Enumerable.Range(869, 17).Any(y => pixels.GetPixel(x, y).Red >= 155)).ToArray();
        Assert.InRange(ink.Last() - ink.First(), 21, 31);
    }

    [Fact]
    public void NoSchemeUsesEveryTrackWithoutInferringAnInstrument()
    {
        var tracks = Enumerable.Range(0, 11).Select(i => $"Track {i}").ToArray();
        var frame = Frame(0, [new(0, .2, 10, 65, 1)], tracks);
        using var automatic = Render(frame);
        using var explicitGroups = Render(frame with { Groups = Enumerable.Range(0, tracks.Length).ToArray() });
        using var silent = Render(frame with { Notes = [] });
        Assert.True(automatic.GetPixelSpan().SequenceEqual(explicitGroups.GetPixelSpan()));
        Assert.False(automatic.GetPixelSpan().SequenceEqual(silent.GetPixelSpan()));
    }

    [Fact]
    public void MeasuresAndBarsMoveLeftWhileThePlayheadStaysFixed()
    {
        var notes = new NoteEvent[] { new(2, 3, 0, 60, 1) };
        var frame = Frame(108, notes, ["Track"]);
        using var before = Render(frame);
        using var hit = Render(frame with { Frame = new(120, new(60)) });
        using var after = Render(frame with { Frame = new(132, new(60)) });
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

    [Fact]
    public void CustomIntroUsesItsOwnTimingAndReleasesRowsAtTheConfiguredCut()
    {
        var config = new Dictionary<string, string>
        {
            ["NoteStyle"] = """
                {
                  "Lift": 20, "LiftStart": 1, "LiftEnd": 2,
                  "IntroLabels": [{"Group": 1, "Name": "Solo", "Y": 60, "Lift": 1}],
                  "Tracks": [{"IntroY": 60, "IntroHalfHeight": 4, "IntroLift": 1, "DurationScale": 2}],
                  "Groups": [{}, {"HideFinished": true}]
                }
                """
        };
        NoteEvent[] notes = [new(0, 3, 0, 64, 1), new(4, 5, 1, 50, 1)];
        var data = Frame(0, notes, ["One", "Two"]) with
        {
            Groups = [1, 0], SwitchTime = 4, Style = NoteStyle.Read(config)
        };
        using var start = Render(data);
        using var middle = Render(data with { Frame = new(90, new(60)) });
        using var end = Render(data with { Frame = new(120, new(60)) });
        using var after = Render(data with { Frame = new(240, new(60)) });
        Assert.True(start.GetPixel(980, 928).Green > 155);
        Assert.True(middle.GetPixel(980, 938).Green > 155);
        Assert.True(end.GetPixel(980, 948).Green > 155);
        Assert.True(after.GetPixel(980, 980).Green > 155);
        Assert.True(start.GetPixel(980, 948).Green < 100);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Bands":0}""")]
    [InlineData("""{"Groups":[null]}""")]
    public void RejectsMalformedStyleInsteadOfChangingTheLayout(string json)
    {
        Assert.Throws<InvalidDataException>(() =>
            NoteStyle.Read(new Dictionary<string, string> { ["NoteStyle"] = json }));
    }

    private static EffectFrame Frame(int index, NoteEvent[] notes, string[] tracks) =>
        new(new(index, new(60)), new float[80], notes, [0, 2, 4], tracks,
            [], 0, index / 60d, 50, 0.5f, 0.5f, 1, 0, 0, 300);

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
        NoteEffects.DrawRing(canvas, frame);
        NoteEffects.DrawBars(canvas, frame);
        return pixels;
    }
}
