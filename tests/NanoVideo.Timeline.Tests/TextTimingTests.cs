using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Timeline.Tests;

public sealed class TextTimingTests
{
    [Fact]
    public void UnequalDurationsAndGapsSurviveSplitStretchAndSeek()
    {
        var text = new TextLayer("á bc")
        {
            Timing = [new(0, 3, 0, .25), new(3, 2, 1.25, 3.25)],
            CueMotions = [[new("Rotation", [new(0, 20), new(1, 0)])]]
        };
        var clip = new Clip(Guid.NewGuid(), "sample", ClipKind.Text, 0, 4) { Text = text };
        var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [clip] }] };
        var split = TimelineEdit.Split(sequence, clip.Id, 1).Tracks[0].Clips[1];
        var stretched = TimelineEdit.Resize(sequence, clip.Id, 0, 8, stretch: true).Tracks[0].Clips[0];
        Assert.Equal(10, ComponentMotion.Timing(clip, 2.25)!(3).Rotation, 6);
        Assert.Equal(0, ComponentMotion.Timing(clip, 1)!(4).Opacity);
        Assert.Equal(1, ComponentMotion.Timing(clip, 1)!(0).Opacity);
        Assert.Equal(ComponentMotion.Timing(clip, 2.25)!(3), ComponentMotion.Timing(split, 1.25)!(3));
        Assert.Equal(ComponentMotion.Timing(clip, 2.25)!(3), ComponentMotion.Timing(stretched, 4.5)!(4));
        Assert.Null(ComponentMotion.Timing(clip with { Text = new("plain") }, 2));
    }

    [Fact]
    public void RangeEditsRespectCombiningCharactersAndRetimeAdjacentGroups()
    {
        var layer = new TextLayer("é🎵B") { Timing = [new(0, 4, 0, 1), new(4, 1, 2, 3)] };
        Assert.True(TextTiming.Valid(layer));
        Assert.False(TextTiming.Valid(layer with { Timing = [new(0, 1, 0, 1)] }));
        Assert.False(TextTiming.Valid(layer with { Timing = [new(0, 3, 0, 1)] }));
        Assert.False(TextTiming.Valid(layer with { Timing = [new(0, 4, 0, 1), new(2, 2, 1, 2)] }));
        Assert.False(TextTiming.Valid(layer with { Timing = [new(2, 2, 1, double.NaN)] }));
        var split = TextTiming.Split(layer, 2);
        Assert.Equal(3, split.Timing.Length);
        Assert.Equal(.5, split.Timing[1].StartSeconds.TotalSeconds);
        Assert.Equal(layer.Timing, TextTiming.Set(split, 0, 4, 0, 1).Timing);
        var edited = TextStyles.Replace(layer, "é🎵+B");
        Assert.Equal(5, edited.Timing[1].Start);
        Assert.Equal(2, edited.Timing[1].StartSeconds);
        Assert.True(TextTiming.Valid(edited));
    }
}
