using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class TimelineEngineTests
{
    [Fact]
    public void TransitionDoesNotMoveMusicOrChapter()
    {
        var left = new Clip(Guid.NewGuid(), "A", ClipKind.Image, 0, 10);
        var right = new Clip(Guid.NewGuid(), "B", ClipKind.Video, 8, 10);
        var cut = new Transition(Guid.NewGuid(), left.Id, right.Id, 2, new(Guid.NewGuid(), Guid.NewGuid()));
        var track = new Track(Guid.NewGuid(), "art", TrackKind.Standard) { Clips = [left, right], Transitions = [cut] };
        var music = new Track(Guid.NewGuid(), "music", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "master", ClipKind.Audio, 0, 18)]
        };
        var engine = new TimelineEngine(new()
        {
            Tracks = [track, music],
            Markers = [new(Guid.NewGuid(), "II", 9, MarkerKind.Chapter)]
        });
        Assert.Equal(18, engine.Duration);
        foreach (var frame in new long[] { 480, 540, 600, 540 })
        {
            var sample = engine.AtFrame(frame, new(60));
            var row = sample.Tracks.Single(x => x.Track == track);
            Assert.Equal(frame / 60d, sample.Tracks.Single(x => x.Track == music).Clips.Single().SourceSeconds.TotalSeconds);
            if (frame == 600)
            {
                Assert.Equal(2, row.Clips.Single().SourceSeconds);
                Assert.Null(row.Transition);
            }
            else
            {
                Assert.Equal(frame / 60d, row.Clips[0].SourceSeconds.TotalSeconds);
                Assert.Equal(frame / 60d - 8, row.Clips[1].SourceSeconds.TotalSeconds);
                Assert.Equal(frame == 480 ? 0 : .5, row.Progress);
            }
            Assert.Equal(frame < 540 ? null : "II", sample.Chapter?.Marker.Name);
        }
    }
}
