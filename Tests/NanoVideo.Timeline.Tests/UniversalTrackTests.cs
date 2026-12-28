using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class UniversalTrackTests
{
    private readonly Track row = new(Guid.NewGuid(), "节目", TrackKind.Standard);
    private readonly Track group = new(Guid.NewGuid(), "分组", TrackKind.Group);

    [Fact]
    public void AllClipKindsShareOneFixedRowButTheGroupCannotHoldClips()
    {
        var sequence = new TimelineSequence { Tracks = [group, row with { ParentId = group.Id }] };
        var kinds = Enum.GetValues<ClipKind>();
        for (var i = 0; i < kinds.Length; i++)
        {
            var clip = new Clip(Guid.NewGuid(), kinds[i].ToString(), kinds[i], i, 1);
            sequence = TimelineEdit.Insert(sequence, row.Id, clip);
        }
        Assert.Equal(kinds, sequence.Tracks[1].Clips.Select(c => c.Kind));
        var first = sequence.Tracks[1].Clips[0];
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Move(sequence, first.Id, group.Id, 20));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Insert(sequence, row.Id, first with { Id = Guid.NewGuid() }));
        var deleted = TimelineEdit.Delete(sequence, [first.Id]);
        Assert.Equal(1, deleted.Tracks[1].Clips[0].Start);
        Assert.Equal(2, deleted.Tracks.Length);
        Assert.Empty(deleted.Tracks[0].Clips);
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.AddTrack(new(), group with { Clips = [first] }));
        Assert.Throws<InvalidOperationException>(() =>
            TimelineProperties.ChangeTrack(deleted, group.Id, t => t with { Clips = [first] }));
    }

    [Fact]
    public void HiddenAndMutedFramesKeepTheirAnalysisInputsWithoutExtendingTheOutput()
    {
        var video = new Clip(Guid.NewGuid(), "有声", ClipKind.Video, 1, 3);
        var audio = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 4, 1) { Muted = true };
        var midi = new Clip(Guid.NewGuid(), "演奏", ClipKind.Midi, 5, 3);
        var picture = new Clip(Guid.NewGuid(), "图片", ClipKind.Image, 8, 1);
        var sequence = new TimelineSequence
        {
            Tracks = [group with { Visible = false }, row with { ParentId = group.Id, Clips = [video, audio, midi, picture] }]
        };
        var engine = new TimelineEngine(sequence);
        Assert.Equal(4, engine.Duration);
        Assert.False(engine.At(1).Tracks.Single(t => t.Track.Id == row.Id).PictureVisible);
        Assert.Equal(row.Id, Assert.Single(sequence.AudibleTracks()).Id);
        var muted = TimelineProperties.ChangeTrack(sequence, group.Id, t => t with { Muted = true });
        var silent = new TimelineEngine(muted);
        Assert.Empty(muted.AudibleTracks());
        Assert.Equal(0, silent.Duration);
        foreach (var clip in new[] { video, audio, midi })
        {
            Assert.Equal(clip, silent.At(clip.Start).Tracks.Single(t => t.Track.Id == row.Id).Clips.Single().Clip);
        }
        var visible = TimelineProperties.ChangeTrack(muted, group.Id, t => t with { Visible = true });
        Assert.Equal(9, new TimelineEngine(visible).Duration);
    }

    [Fact]
    public void AdjacentSoundAndPictureCannotBecomeATransition()
    {
        var video = new Clip(Guid.NewGuid(), "视频", ClipKind.Video, 0, 4);
        var audio = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 4, 2);
        var sequence = new TimelineSequence { Tracks = [row with { Clips = [video, audio] }] };
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.SetTransition(sequence, video.Id, audio.Id, 1, new(Guid.NewGuid(), Guid.NewGuid())));
    }

    [Fact]
    public void DetachAudioPreservesTimingAndGainAndLeavesTheOriginalSnapshotIntact()
    {
        var video = new Clip(Guid.NewGuid(), "节目", ClipKind.Video, 3, 6)
        {
            AssetId = Guid.NewGuid(), SourceDuration = 40, SourceIn = 4, Speed = 2, Volume = .7, FadeIn = 2,
            Curves = [new(nameof(Clip.Volume), [new(2, .5)]), new(nameof(ClipTransform.X), [new(0, 4)])]
        };
        var source = row with { Clips = [video], ParentId = group.Id, Volume = .6, Solo = true };
        var sequence = new TimelineSequence { Tracks = [group, source] };
        var result = TimelineEdit.DetachAudio(sequence, video.Id);
        var detached = Assert.Single(result.AudibleTracks());
        var audio = Assert.Single(detached.Clips);
        Assert.Equal(group.Id, detached.ParentId);
        Assert.True(detached.Solo);
        Assert.Equal(.6, detached.Volume);
        Assert.Equal(ClipKind.Audio, audio.Kind);
        Assert.Equal(video.AssetId, audio.AssetId);
        Assert.Equal(video.SourceTime(7), audio.SourceTime(7));
        Assert.Equal(video.Volume, audio.Volume);
        Assert.Equal(video.FadeIn, audio.FadeIn);
        Assert.Equal(nameof(Clip.Volume), Assert.Single(audio.Curves).Property);
        Assert.False(result.Tracks[1].Clips[0].HasSound);
        Assert.True(sequence.Tracks[1].Clips[0].HasSound);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.DetachAudio(result, video.Id));
    }
}
