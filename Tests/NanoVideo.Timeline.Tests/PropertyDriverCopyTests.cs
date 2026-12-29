using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class PropertyDriverCopyTests
{
    private const string ANGLE = nameof(ClipTransform.Rotation);
    private const string POSITION = nameof(ClipTransform.Position);
    private const string VOLUME = nameof(Clip.Volume);
    private const string GAIN = "Gain";

    [Fact]
    public void PasteRemapsForwardReferencesGeneratorsAndTransitionInputsButKeepsExternalSources()
    {
        var external = new Track(Guid.NewGuid(), "外部", TrackKind.Standard) { Transform = new() { Rotation = 8 } };
        var peer = new Clip(Guid.NewGuid(), "声音", ClipKind.Audio, 0, 10) { Volume = .5 };
        var controller = Guid.NewGuid();
        var signal = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add)
        {
            ControllerId = controller, Output = "Value", Bypass = [new(2, 3)],
            Mapping = new() { Curve = [new(0, 0), new(1, 1)] }
        };
        var generator = Effect() with { Drivers = new() { [GAIN] = [Reference(peer.Id, VOLUME), signal] } };
        var filter = Effect() with { Drivers = new() { [GAIN] = [Reference(generator.Id, GAIN)] } };
        var left = new Clip(Guid.NewGuid(), "前景", ClipKind.Effect, 0, 5)
        {
            Generator = generator, Effects = [filter],
            Drivers = new() { [ANGLE] = [Reference(filter.Id, GAIN), Reference(external.Id, ANGLE)] }
        };
        var right = new Clip(Guid.NewGuid(), "背景", ClipKind.Image, 4, 6);
        var mix = Effect() with { Drivers = new() { [GAIN] = [Reference(right.Id, ANGLE)] } };
        var cut = new Transition(Guid.NewGuid(), left.Id, right.Id, 1, mix);
        var row = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [left, right], Transitions = [cut] };
        var audio = new Track(Guid.NewGuid(), "音效", TrackKind.Standard) { Clips = [peer] };
        var sequence = new TimelineSequence { Tracks = [row, audio, external] };
        var pasted = TimelineEdit.Paste(sequence, [(row.Id, row.Clips), (audio.Id, audio.Clips)], [cut], 20, out var ids);
        PropertyFrame.Validate(pasted);
        var copy = pasted.Tracks[0].Clips[2];
        var copiedFilter = copy.Effects.Single();
        var copiedCut = pasted.Tracks[0].Transitions[1].Effect;
        Assert.Equal([copy.Id, pasted.Tracks[0].Clips[3].Id, pasted.Tracks[1].Clips[1].Id], ids);
        Assert.NotEqual(left.Drivers[ANGLE][0].Id, copy.Drivers[ANGLE][0].Id);
        Assert.Equal(copiedFilter.Id, copy.Drivers[ANGLE][0].Source!.Value.ObjectId);
        Assert.Equal(external.Id, copy.Drivers[ANGLE][1].Source!.Value.ObjectId);
        Assert.Equal(copy.Generator!.Id, copiedFilter.Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Equal(ids[2], copy.Generator.Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Equal(ids[1], copiedCut.Drivers[GAIN][0].Source!.Value.ObjectId);
        var copiedSignal = copy.Generator.Drivers[GAIN][1];
        Assert.Equal(controller, copiedSignal.ControllerId);
        Assert.NotEqual(signal.Id, copiedSignal.Id);
        Assert.NotSame(signal.Bypass, copiedSignal.Bypass);
        Assert.NotSame(signal.Mapping!.Curve, copiedSignal.Mapping!.Curve);
        Assert.Equal(8.75, new PropertyFrame(pasted, 21, signal: _ => .25).Transform(copy.Id).Rotation);
        Assert.Equal(peer.Id, generator.Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Same(external, pasted.Tracks[2]);
    }

    [Fact]
    public void SimultaneousSplitsRemapOnlyTheRightSideAndRetimeLocalBypassWindows()
    {
        var picture = new Clip(Guid.NewGuid(), "视频", ClipKind.Video, 0, 10) { Transform = new() { Rotation = 2 } };
        var gain = Effect() with
        {
            Start = 1,
            Drivers = new() { [GAIN] = [Reference(picture.Id, ANGLE) with { Bypass = [new(4, 6)] }] }
        };
        var audio = new Clip(Guid.NewGuid(), "同期声", ClipKind.Audio, 0, 10)
        {
            Drivers = new() { [VOLUME] = [Reference(gain.Id, GAIN)] }
        };
        var late = Effect() with { Start = 7, Drivers = new() { [GAIN] = [Reference(audio.Id, VOLUME)] } };
        picture = picture with
        {
            Effects = [gain, late],
            Drivers = new() { [POSITION] = [Reference(audio.Id, VOLUME) with { Bypass = [new(5, 7)] }] }
        };
        var target = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture] };
        var sync = new Track(Guid.NewGuid(), "原声", TrackKind.Standard) { Clips = [audio], SyncLock = true };
        var inserted = TimelineEdit.PlaceSource(new() { Tracks = [target, sync] }, target.Id,
            new(Guid.NewGuid(), "插播", ClipKind.Image, 4, 2), SourcePlacement.Insert);
        PropertyFrame.Validate(inserted);
        var videoTail = inserted.Tracks[0].Clips[2];
        var audioTail = inserted.Tracks[1].Clips[1];
        var effectTail = videoTail.Effects[0];
        Assert.Equal(audioTail.Id, videoTail.Drivers[POSITION][0].Source!.Value.ObjectId);
        Assert.Equal(effectTail.Id, audioTail.Drivers[VOLUME][0].Source!.Value.ObjectId);
        Assert.Equal(videoTail.Id, effectTail.Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.NotEqual(gain.Id, effectTail.Id);
        Assert.NotEqual(gain.Drivers[GAIN][0].Id, effectTail.Drivers[GAIN][0].Id);
        Assert.Equal(late.Id, videoTail.Effects[1].Id);
        Assert.Equal(late.Drivers[GAIN][0].Id, videoTail.Effects[1].Drivers[GAIN][0].Id);
        Assert.Equal(audioTail.Id, videoTail.Effects[1].Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Equal(new DriverInterval(1, 3), Assert.Single(effectTail.Drivers[GAIN][0].Bypass));
        Assert.Equal(new DriverInterval(1, 3), Assert.Single(videoTail.Drivers[POSITION][0].Bypass));
        Assert.Equal(new DriverInterval(5, 7), Assert.Single(picture.Drivers[POSITION][0].Bypass));
        Assert.Equal(new Vector2(3, 3), new PropertyFrame(inserted, 6.5).Transform(videoTail.Id).Position);
        Assert.Equal(default, new PropertyFrame(inserted, 7).Transform(videoTail.Id).Position);
        var stretched = TimelineEdit.Resize(inserted, videoTail.Id, 6, 12, stretch: true);
        var lengthened = stretched.Tracks[0].Clips[2];
        Assert.Equal(new DriverInterval(2, 6), Assert.Single(lengthened.Drivers[POSITION][0].Bypass));
        Assert.Equal(new DriverInterval(2, 6), Assert.Single(lengthened.Effects[0].Drivers[GAIN][0].Bypass));
    }

    [Fact]
    public void DisconnectedOverwriteRangesKeepIndependentEffectReferencesAndMoveTheTransitionToTheLastTail()
    {
        var left = new Clip(Guid.NewGuid(), "主图", ClipKind.Image, 0, 10);
        var effect = Effect() with { Drivers = new() { [GAIN] = [Reference(left.Id, nameof(ClipTransform.Opacity))] } };
        left = left with { Effects = [effect], Drivers = new() { [ANGLE] = [Reference(effect.Id, GAIN)] } };
        var right = new Clip(Guid.NewGuid(), "背景", ClipKind.Image, 9, 4);
        var mix = Effect() with { Drivers = new() { [GAIN] = [Reference(left.Id, ANGLE)] } };
        var row = new Track(Guid.NewGuid(), "主图", TrackKind.Standard)
        {
            Clips = [left, right], Transitions = [new(Guid.NewGuid(), left.Id, right.Id, 1, mix)]
        };
        var result = TimelineEdit.InsertRange(new() { Tracks = [row] }, row.Id,
            [new(Guid.NewGuid(), "A", ClipKind.Image, 2, 1), new(Guid.NewGuid(), "B", ClipKind.Image, 5, 1)], overwrite: true);
        PropertyFrame.Validate(result);
        var edited = result.Tracks.Single();
        var parts = edited.Clips.Where(c => c.Name == left.Name).ToArray();
        Assert.Equal(3, parts.Select(c => c.Drivers[ANGLE][0].Id).Distinct().Count());
        foreach (var part in parts)
        {
            Assert.Equal(part.Id, part.Effects[0].Drivers[GAIN][0].Source!.Value.ObjectId);
            Assert.Equal(part.Effects[0].Id, part.Drivers[ANGLE][0].Source!.Value.ObjectId);
        }
        var transition = edited.Transitions.Single().Effect;
        Assert.Equal(mix.Drivers[GAIN][0].Id, transition.Drivers[GAIN][0].Id);
        Assert.Equal(parts[^1].Id, transition.Drivers[GAIN][0].Source!.Value.ObjectId);
    }

    [Fact]
    public void DetachingAudioKeepsGainDriversAndRedirectsOnlyVolumeReaders()
    {
        var source = new Clip(Guid.NewGuid(), "对白", ClipKind.Video, 0, 3)
        {
            AssetId = Guid.NewGuid(), Transform = new() { Rotation = 2 }
        };
        source = source with
        {
            Drivers = new()
            {
                [VOLUME] = [Reference(source.Id, ANGLE)],
                [POSITION] = [Reference(source.Id, VOLUME)]
            }
        };
        var reader = Effect() with { Drivers = new() { [GAIN] = [Reference(source.Id, VOLUME)] } };
        var track = new Track(Guid.NewGuid(), "视频", TrackKind.Standard)
        {
            Clips = [source], Effects = [reader], Drivers = new() { [VOLUME] = [Reference(source.Id, ANGLE)] }
        };
        var detached = TimelineEdit.DetachAudio(new() { Tracks = [track] }, source.Id);
        PropertyFrame.Validate(detached);
        var picture = detached.Tracks[0].Clips[0];
        var sound = detached.Tracks[1].Clips[0];
        Assert.False(picture.Drivers.ContainsKey(VOLUME));
        Assert.Equal(source.Id, sound.Drivers[VOLUME][0].Source!.Value.ObjectId);
        Assert.Equal(sound.Id, picture.Drivers[POSITION][0].Source!.Value.ObjectId);
        Assert.Equal(sound.Id, detached.Tracks[0].Effects[0].Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.NotEqual(track.Drivers[VOLUME][0].Id, detached.Tracks[1].Drivers[VOLUME][0].Id);
        Assert.Equal(new Vector2(3, 3), new PropertyFrame(detached, 0).Transform(picture.Id).Position);
    }

    private static PropertyDriver Reference(Guid id, string property) =>
        new(Guid.NewGuid(), DriverOperation.Add) { Source = new(id, property) };

    private static EffectInstance Effect() => new(Guid.NewGuid(), Guid.NewGuid()) { Parameters = new() { [GAIN] = 0 } };
}
