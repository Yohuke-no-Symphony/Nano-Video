using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class SourcePlacementTests
{
    private readonly Clip lake = new(Guid.NewGuid(), "蓝调湖面", ClipKind.Video, 40, 12)
    {
        AssetId = Guid.NewGuid(), SourceIn = 3, Speed = 1.5, SourceDuration = 30
    };
    private readonly Clip sunset = new(Guid.NewGuid(), "副歌镜头", ClipKind.Video, 40, 6)
    {
        AssetId = Guid.NewGuid(), SourceIn = 6, SourceDuration = 20
    };

    private Track Picture => new(Guid.NewGuid(), "主画面", TrackKind.Standard)
    {
        Clips = [lake, new(Guid.NewGuid(), "星轨", ClipKind.Image, 52, 10)]
    };

    [Fact]
    public void PlacementModesKeepIndependentTracksAndMarkersInPlace()
    {
        var picture = Picture;
        var music = new Track(Guid.NewGuid(), "音乐", TrackKind.Standard)
        {
            Locked = true, Clips = [new(Guid.NewGuid(), "配乐", ClipKind.Audio, 0, 100)]
        };
        var score = new Track(Guid.NewGuid(), "鼓组", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "鼓组", ClipKind.Midi, 20, 60)]
        };
        var speech = new Track(Guid.NewGuid(), "配音", TrackKind.Standard)
        {
            SyncLock = true, Clips = [new(Guid.NewGuid(), "旁白", ClipKind.Audio, 45, 9)]
        };
        var upper = new Track(Guid.NewGuid(), "空轨", TrackKind.Standard);
        var initial = new TimelineSequence
        {
            Tracks = [picture, music, score, speech, upper],
            Markers = [new(Guid.NewGuid(), "副歌", 43, MarkerKind.Chapter)]
        };

        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(initial, picture.Id, sunset, SourcePlacement.Place));
        var layered = TimelineEdit.PlaceSource(initial, upper.Id, sunset, SourcePlacement.Place);
        Assert.Same(sunset, Assert.Single(layered.Tracks[4].Clips));
        Assert.Same(picture, layered.Tracks[0]);
        Assert.Same(speech, layered.Tracks[3]);

        var inserted = TimelineEdit.PlaceSource(initial, picture.Id, sunset, SourcePlacement.Insert);
        Assert.Equal([40d, 46d, 58d], inserted.Tracks[0].Clips.Select(c => c.Start));
        Assert.Same(sunset, inserted.Tracks[0].Clips[0]);
        Assert.Equal(lake.SourceIn, inserted.Tracks[0].Clips[1].SourceIn);
        Assert.Equal(51, inserted.Tracks[3].Clips[0].Start);
        Assert.Same(music, inserted.Tracks[1]);
        Assert.Same(score, inserted.Tracks[2]);
        Assert.Same(initial.Markers, inserted.Markers);

        var covered = TimelineEdit.PlaceSource(initial, picture.Id, sunset, SourcePlacement.Overwrite);
        Assert.Equal([40d, 46d, 52d], covered.Tracks[0].Clips.Select(c => c.Start));
        Assert.Equal(lake.SourceTime(46), covered.Tracks[0].Clips[1].SourceIn);
        Assert.Same(speech, covered.Tracks[3]);
        Assert.Same(initial.Markers, covered.Markers);
        Assert.Equal([40d, 52d], initial.Tracks[0].Clips.Select(c => c.Start));
    }

    [Fact]
    public void InsertSplitsPictureAndDetachedAudioOnceWithCurvesLinksAndBindingsIntact()
    {
        var material = new MaterialInstance(Guid.NewGuid());
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = material, Start = 1, Duration = 9,
            Curves = [new("Glow", [new(0, 10), new(9, 100)])]
        };
        var original = lake with
        {
            LocalOffset = 2, LocalDuration = 16, FadeIn = 4, FadeOut = 2, Volume = .75,
            QueueSourceId = material.MaterialId, Effects = [effect],
            EffectsLink = Guid.NewGuid(), AnimationLink = Guid.NewGuid(), StyleLink = Guid.NewGuid(),
            Curves =
            [
                new(nameof(Clip.Volume), [new(0, 0), new(8, 1)]),
                new(nameof(ClipTransform.X), [new(0, 1), new(10, 5)])
            ]
        };
        var picture = Picture with { SyncLock = true, Clips = [original] };
        var detached = TimelineEdit.DetachAudio(new() { Tracks = [picture] }, original.Id);
        var audio = detached.Tracks.Single(t => t.Id != picture.Id) with { SyncLock = true };
        var audioId = audio.Clips[0].Id;
        var generator = new EffectInstance(Guid.NewGuid(), Guid.NewGuid())
        {
            Bindings = new() { ["Video"] = original.Id, ["Audio"] = audioId }
        };
        var title = new Track(Guid.NewGuid(), "标题", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "波形", ClipKind.Effect, 0, 80) { Generator = generator }]
        };
        var before = detached with { Tracks = [detached.Tracks[0], audio, title] };
        var edited = TimelineEdit.PlaceSource(before, picture.Id, sunset with { Start = 44 }, SourcePlacement.Insert);
        var after = JsonSerializer.Deserialize<TimelineSequence>(JsonSerializer.Serialize(edited))!;
        Assert.True(after.Tracks[0].SyncLock);
        Assert.True(after.Tracks[1].SyncLock);
        Assert.False(after.Tracks[2].SyncLock);
        Assert.Equal([40d, 44d, 50d], after.Tracks[0].Clips.Select(c => c.Start));
        Assert.Equal([40d, 50d], after.Tracks[1].Clips.Select(c => c.Start));
        var videoTail = after.Tracks[0].Clips[2];
        var audioTail = after.Tracks[1].Clips[1];
        Assert.False(videoTail.IncludeAudio);
        Assert.Equal(ClipKind.Audio, audioTail.Kind);
        Assert.Equal(original.AssetId, audioTail.AssetId);
        Assert.Equal(original.SourceTime(45), audioTail.SourceTime(51));
        Assert.Equal(original.SourceTime(45), videoTail.SourceTime(51));
        Assert.Equal(original.SourceDuration, videoTail.SourceDuration);
        Assert.Equal(6, audioTail.LocalOffset);
        Assert.Equal(16, audioTail.LocalDuration);
        Assert.Equal(4, audioTail.FadeIn);
        Assert.Equal(2, audioTail.FadeOut);
        Assert.Equal(original.Curves[0].Evaluate(5), audioTail.Curves.Single().Evaluate(1));
        Assert.Equal(original.Curves[1].Evaluate(5), videoTail.Curves.Single().Evaluate(1));
        Assert.Equal(original.QueueSourceId, videoTail.QueueSourceId);
        Assert.Equal(original.AnimationLink, videoTail.AnimationLink);
        Assert.Equal(original.EffectsLink, videoTail.EffectsLink);
        Assert.Equal(original.StyleLink, videoTail.StyleLink);
        var glow = Assert.Single(videoTail.Effects);
        Assert.NotEqual(effect.Id, glow.Id);
        Assert.Equal(material.MaterialId, glow.Material!.MaterialId);
        Assert.Equal(effect.Curves[0].Evaluate(4), glow.Curves[0].Evaluate(1));
        var binding = after.Tracks[2].Clips[0].Generator!;
        Assert.Equal([original.Id, videoTail.Id], binding.Sources("Video"));
        Assert.Equal([audioId, audioTail.Id], binding.Sources("Audio"));
        Assert.Equal([audioId], generator.Sources("Audio"));
        Assert.Single(before.Tracks[0].Clips);
    }

    [Theory]
    [InlineData(48, 56, 58)]
    [InlineData(50, 56, 58)]
    [InlineData(52, 50, 52)]
    [InlineData(54, 50, 52)]
    public void TransitionsAtOrOutsideInsertionBoundaryFollowTheirFragments(
        double time, double rightStart, double expectedEnd)
    {
        var picture = Picture;
        var sequence = TimelineEdit.SetTransition(new() { Tracks = [picture] }, lake.Id, picture.Clips[1].Id,
            2, new(Guid.NewGuid(), Guid.NewGuid()));
        var after = TimelineEdit.PlaceSource(sequence, picture.Id, sunset with { Start = time }, SourcePlacement.Insert);
        var track = after.Tracks[0];
        var cut = Assert.Single(track.Transitions);
        var left = track.Clips.Single(c => c.Id == cut.LeftId);
        var right = track.Clips.Single(c => c.Id == cut.RightId);
        Assert.Equal(rightStart, right.Start.TotalSeconds);
        Assert.Equal(expectedEnd, left.End.TotalSeconds);
        Assert.Equal(lake.SourceTime(lake.End - 1), left.SourceTime(left.End - 1));
        Assert.Equal(2, left.End - right.Start);
        Assert.Equal(sequence.Tracks[0].Transitions[0].Effect.Id, cut.Effect.Id);
    }

    [Fact]
    public void TransitionOrLockOnSyncTrackRejectsWholeInsertionAndLeavesOrdinaryRippleAlone()
    {
        var picture = Picture with { SyncLock = true };
        var target = new Track(Guid.NewGuid(), "目标", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "原片", ClipKind.Image, 30, 60)]
        };
        var initial = TimelineEdit.SetTransition(new() { Tracks = [target, picture] },
            lake.Id, picture.Clips[1].Id, 2, new(Guid.NewGuid(), Guid.NewGuid()));
        var inside = sunset with { Start = 51 };
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(initial, target.Id, inside, SourcePlacement.Insert));
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(initial, picture.Id, inside, SourcePlacement.Overwrite));
        Assert.Same(target, initial.Tracks[0]);
        Assert.Single(initial.Tracks[1].Transitions);
        Assert.Same(initial.Tracks[1], TimelineEdit.PlaceSource(initial, target.Id, inside, SourcePlacement.Overwrite).Tracks[1]);

        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group) { Locked = true };
        var locked = new TimelineSequence { Tracks = [target, picture with { ParentId = group.Id }, group] };
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(locked, target.Id, sunset, SourcePlacement.Insert));
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(locked, picture.Id, sunset, SourcePlacement.Overwrite));
        var ordinary = TimelineEdit.Insert(locked, target.Id, sunset with { Start = 30 }, ripple: true);
        Assert.Same(locked.Tracks[1], ordinary.Tracks[1]);
        Assert.Equal(36, ordinary.Tracks[0].Clips[1].Start);
        Assert.Same(target, locked.Tracks[0]);
    }

    [Fact]
    public void SourceBoundsAndClipIdsAreValidatedBeforePublishingPlacement()
    {
        var picture = Picture;
        var sequence = new TimelineSequence { Tracks = [picture] };
        foreach (var mode in Enum.GetValues<SourcePlacement>())
        {
            Assert.Throws<InvalidOperationException>(() =>
                TimelineEdit.PlaceSource(sequence, picture.Id, sunset with { Start = 0, SourceIn = 15 }, mode));
            Assert.Throws<InvalidOperationException>(() =>
                TimelineEdit.PlaceSource(sequence, picture.Id, sunset with { Start = 0, Id = lake.Id }, mode));
        }
        Assert.Same(picture, sequence.Tracks[0]);
        Assert.Equal([40d, 52d], picture.Clips.Select(c => c.Start));
    }

    [Theory]
    [InlineData(SourcePlacement.Insert)]
    [InlineData(SourcePlacement.Overwrite)]
    public void FractionalFrameEdgesAreExclusiveWithoutRoundingOffGridAudio(SourcePlacement mode)
    {
        var rate = new FrameRate(30000, 1001);
        var row = Picture with { Clips = [lake with { Start = 0 }] };
        var sequence = new TimelineSequence { Tracks = [row] };
        var shot = sunset with { Start = 1001d / 30000, Duration = 2002d / 30000 };
        var placed = TimelineEdit.PlaceSource(sequence, row.Id, shot, mode, rate);
        var engine = new TimelineEngine(placed);
        Assert.Equal(shot.Id, engine.AtFrame(1, rate).Tracks[0].Clips[0].Clip.Id);
        Assert.Equal(shot.Id, engine.AtFrame(2, rate).Tracks[0].Clips[0].Clip.Id);
        Assert.Equal(lake.AssetId, engine.AtFrame(3, rate).Tracks[0].Clips[0].Clip.AssetId);

        var audio = shot with { Kind = ClipKind.Audio, Start = 1733d / 48000, Duration = 887d / 48000 };
        var sound = TimelineEdit.PlaceSource(sequence, row.Id, audio, mode, rate);
        Assert.Equal(audio.Start, sound.Tracks[0].Clips[1].Start);
        Assert.Equal(audio.Duration, sound.Tracks[0].Clips[1].Duration);
        Assert.Equal(2620, sound.Tracks[0].Clips[2].Start * 48000, 8);
    }

    [Fact]
    public void FirstInsertedFrameIsClearOfTheSplitSyncTrackAtFractionalRates()
    {
        var rate = new FrameRate(30000, 1001);
        double Frame(int index) => index * (double)rate.Denominator / rate.Numerator;
        var target = new Track(Guid.NewGuid(), "主画面", TrackKind.Standard);
        var sync = Picture with { SyncLock = true, Clips = [lake with { Start = Frame(5) }] };
        var shot = sunset with { Start = Frame(21), Duration = Frame(2) };
        var after = TimelineEdit.PlaceSource(new() { Tracks = [target, sync] }, target.Id, shot, SourcePlacement.Insert, rate);
        var engine = new TimelineEngine(after);
        Assert.Equal(sync.Id, Assert.Single(engine.AtFrame(20, rate).Tracks).Track.Id);
        Assert.Equal(target.Id, Assert.Single(engine.AtFrame(21, rate).Tracks).Track.Id);
        Assert.Equal(target.Id, Assert.Single(engine.AtFrame(22, rate).Tracks).Track.Id);
        Assert.Equal(sync.Id, Assert.Single(engine.AtFrame(23, rate).Tracks).Track.Id);
    }
}
