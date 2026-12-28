using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Media;
using VisualMusic.Rendering.Effects;

namespace VisualMusic.Rendering.Tests.Effects;

public sealed class SuiteEffectsTests
{
    [Fact]
    public void FlatteningTheRailMovesTheKeysAndTheFirstSpectrumColumnTogether()
    {
        var frame = Sample(0) with { Spectrum = Enumerable.Repeat(1f, 96).ToArray(), ArcHeight = 0 };
        using var lanes = Render(frame, SuiteEffects.DrawLanes);
        using var columns = Render(frame, SuiteEffects.DrawSpectrum);
        Assert.True(lanes.GetPixel(223, 871).Alpha > 170);
        Assert.True(columns.GetPixel(208, 922).Alpha > 170);
        Assert.True(columns.GetPixel(208, 814).Alpha < 10);
    }

    [Fact]
    public void OrdersSixFamiliesFromLeftToRight()
    {
        string[] tracks = ["Timpani", "English Horn", "Celli", "手风琴", "Celesta", "Trombone"];
        Assert.Equal([0, 1, 2, 3, 4, 5], InstrumentGroups.Suite(tracks));
        Assert.Equal([2, 1, 2, 3, 4, 5], InstrumentGroups.Suite(tracks, [2]));
    }

    [Fact]
    public void MirrorsTheLowestBandAndKeepsTheLengthWhenInstrumentActivityChanges()
    {
        var spectrum = new float[96];
        spectrum[0] = 1;
        var frame = Sample(60) with { Spectrum = spectrum };
        using var silent = Render(frame, SuiteEffects.DrawSpectrum);
        using var active = Render(frame with { Notes = [new(1, 2, 0, 65, 1)] }, SuiteEffects.DrawSpectrum);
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
        var layout = NoteLayout.Create(notes, [2], true);
        var current = Sample(60) with { Notes = notes, Layout = layout };
        using var first = Render(current, SuiteEffects.DrawLanes);
        using var prior = Render(current with { Frame = new(59, new(60)) }, SuiteEffects.DrawLanes);
        using var seek = Render(current, SuiteEffects.DrawLanes);
        Assert.True(first.GetPixelSpan().SequenceEqual(seek.GetPixelSpan()));
        Assert.True(Brightening(prior, first, 2) > 16);
    }

    [Fact]
    public void StageWithoutATitleDoesNotAddSceneSpecificArtwork()
    {
        var sample = Sample(210) with { Spectrum = [1, .7f, .9f] };
        using var initial = Render(sample, SuiteEffects.DrawStage);
        foreach (var scene in new[] { 1, 2, 3, 4, 512 })
        {
            using var actual = Render(sample with { Chapter = scene, AnchorX = .28f }, SuiteEffects.DrawStage);
            Assert.True(initial.GetPixelSpan().SequenceEqual(actual.GetPixelSpan()));
        }
    }

    [LocalEffectFact("VISUAL_MUSIC_SUITE_MIDI")]
    public async Task RendersAllMovementsAndMeasuresOnsetsInEachLane()
    {
        var file = Environment.GetEnvironmentVariable("VISUAL_MUSIC_SUITE_MIDI")!;
        if (Directory.Exists(file))
        {
            var child = Path.Combine(file, "Remix 终章连弓版");
            file = Directory.EnumerateFiles(Directory.Exists(child) ? child : file, "*Remix.mid").Single();
        }
        var midi = await MidiSource.LoadAsync(file);
        var audioFile = Environment.GetEnvironmentVariable("VISUAL_MUSIC_SUITE_AUDIO");
        using var audio = string.IsNullOrWhiteSpace(audioFile) ? null : await AudioSource.LoadAsync(audioFile);
        var names = midi.Tracks.Select(t => t.Name).ToArray();
        var groups = InstrumentGroups.Suite(names);
        var notes = midi.Notes.ToArray();
        var bars = midi.Bars.Select(b => b.Time).ToArray();
        var starts = midi.Markers.Where(m => m.Text.Split(' ')[0] is "I" or "II" or "III" or "IV" or "V")
            .Select(m => m.Time).Append(midi.DurationSeconds).ToArray();
        Assert.Equal(6, starts.Length);
        Assert.Equal(15545, notes.Length);
        Assert.Equal(21, notes.Select(n => n.Track).Distinct().Count());
        var layout = NoteLayout.Create(notes, groups, true);
        int[] seconds = [8, 203, 395, 547, 927];
        string[] titles = ["天使恶魔和熊", "夜半舞曲", "在红月之下", "吸血鬼和蝙蝠的舞曲", "奇迹之夜"];
        SKPoint[] anchors = [new(0.5f, 0.5f), new(0.676f, 0.292f), new(0.396f, 0.233f), new(0.19f, 0.245f), new(0.4995f, 0.1028f)];
        var frame = Sample(0) with { TrackNames = names, Groups = groups, Bars = bars, Layout = layout };
        for (var i = 0; i < seconds.Length; i++)
        {
            var t = seconds[i];
            Assert.InRange(t, starts[i], starts[i + 1]);
            var sample = frame with
            {
                Frame = new(t * 60, new(60)), Chapter = i, ChapterTime = t - starts[i], ChapterDuration = starts[i + 1] - starts[i],
                Title = titles[i], Notes = midi.Query(t - 0.34, t + 1.58).ToArray(),
                Spectrum = audio?.Analyze(t, 96).Spectrum ?? new float[96], Gain = 12
            };
            using var pixels = Render(sample, (canvas, data) =>
            {
                SuiteEffects.DrawStage(canvas, data with { AnchorX = anchors[i].X, AnchorY = anchors[i].Y });
                SuiteEffects.DrawLanes(canvas, data);
                SuiteEffects.DrawSpectrum(canvas, data);
            });
            EffectEvidence.Save(pixels, $"suite-{i + 1}-{t}");
            Assert.True(pixels.GetPixel(960, 871).Alpha > 175);
            if (audio != null)
            {
                Assert.True(sample.Spectrum.Max() > 0);
            }
        }

        for (var group = 0; group < 6; group++)
        {
            var note = notes.Where(n => groups[n.Track] == group && n.Start >= 2).MaxBy(n => n.Velocity)!;
            var index = (long)Math.Ceiling(note.Start * 60);
            var visible = midi.Query(note.Start - 0.4, note.Start + 1.65).ToArray();
            using var before = Render(frame with { Frame = new(index - 1, new(60)), Notes = visible }, SuiteEffects.DrawLanes);
            using var hit = Render(frame with { Frame = new(index, new(60)), Notes = visible }, SuiteEffects.DrawLanes);
            Assert.True(Brightening(before, hit, group) >= 16, $"第 {group + 1} 组在帧 {index} 没有命中亮度变化。");
        }
    }

    private static int Brightening(SKBitmap before, SKBitmap after, int group)
    {
        var peak = 0;
        var left = 204 + group * 252;
        for (var x = left; x < left + 252; x++)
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
        new(new(frame, new(60)), [], [], [0, 2], ["Viola"], [2], 0, frame / 60d, 10, 0.5f, 0.5f, 1, 0, 0, 300);

    private static SKBitmap Render(EffectFrame frame, Action<SKCanvas, EffectFrame> draw)
    {
        var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        draw(canvas, frame);
        return bitmap;
    }
}
