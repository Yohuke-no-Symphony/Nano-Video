using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class DriverBakeTests
{
    private const string ANGLE = nameof(ClipTransform.Rotation);
    private const string POSITION = nameof(ClipTransform.Position);
    private const string VOLUME = nameof(Clip.Volume);

    [Fact]
    public void BakeReadsLocalSecondsOnlyOnceAndOutsideReferencesSeeFrozenValuesInBothDirections()
    {
        var curve = new AnimationCurve(ANGLE, [new(0, 0), new(4, 40)]);
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add)
        {
            ControllerId = Guid.NewGuid(), Output = "Pulse", Bypass = [new(3, 4)]
        };
        var clip = Shot() with { Start = 10, Curves = [curve], Drivers = new() { [ANGLE] = [driver] } };
        var address = new PropertyReference(clip.Id, ANGLE);
        var track = TrackFor(clip) with
        {
            Drivers = new() { [ANGLE] = [new(Guid.NewGuid(), DriverOperation.Replace) { Source = address }] }
        };
        var original = new TimelineSequence { Tracks = [track] };
        var samples = new List<double>();
        var baked = DriverBake.Apply(original, address, .25, 1.875, 2, time =>
        {
            samples.Add(time);
            return new PropertyFrame(original, clip.Start + time, signal: _ => 5).Evaluate(address).Value;
        });
        Assert.Equal([.25, .75, 1.25, 1.75, 1.875], samples);
        Assert.False(DriverBake.CanRestore(original, address));
        Assert.True(DriverBake.CanRestore(baked, address));
        Assert.Equal(new DriverInterval(.25, 1.875), Assert.Single(DriverBake.Get(baked, address)).Range);
        foreach (var time in new[] { Math.BitDecrement(11.875), 10.25, 11.5, 10.75 })
        {
            var frame = new PropertyFrame(baked, time, signal: _ => throw new InvalidOperationException());
            var manual = (time - clip.Start) * 10;
            Assert.Equal(5 + manual, frame.Transform(track.Id).Rotation, 10);
            var result = frame.Evaluate(address);
            Assert.False(Assert.Single(result.Steps).Applied);
            Assert.Equal(manual, result.Base.Scalar, 10);
            Assert.Equal(5 + manual, result.Value.Scalar, 10);
        }
        foreach (var time in new[] { Math.BitDecrement(10.25), 11.875, 12.5, 13.5 })
        {
            var live = new PropertyFrame(original, time, signal: _ => 123).Evaluate(address);
            var output = new PropertyFrame(baked, time, signal: _ => 123).Evaluate(address);
            Assert.Equal(live.Value, output.Value);
            Assert.Equal(live.Steps, output.Steps);
        }
        var restored = DriverBake.Restore(baked, address);
        Assert.Same(clip.Curves, restored.Tracks[0].Clips[0].Curves);
        Assert.Same(clip.Drivers, restored.Tracks[0].Clips[0].Drivers);
        Assert.Same(restored, DriverBake.Restore(restored, address));
        Assert.Equal(133, new PropertyFrame(restored, 11, signal: _ => 123).Transform(track.Id).Rotation);
    }

    [Fact]
    public void NonBinaryLocalTimesSelectExactStartAndReturnToLiveValueAtExactOut()
    {
        var clip = Shot() with { Start = 2 };
        var sequence = DriverBake.Apply(new() { Tracks = [TrackFor(clip)] }, new(clip.Id, ANGLE), .1, .3, 60, _ => 42);
        double At(double time) => new PropertyFrame(sequence, time).Transform(clip.Id).Rotation;
        Assert.Equal(0, At(Math.BitDecrement(2.1)));
        Assert.Equal(42, At(2.1));
        Assert.Equal(42, At(Math.BitDecrement(2.3)));
        Assert.Equal(0, At(2.3));
    }

    [Fact]
    public void OverlapKeepsTheOtherIntervalsAndVectorKeyEditsAreAtomicAcrossAllComponents()
    {
        var clip = Shot();
        var address = new PropertyReference(clip.Id, POSITION);
        var first = DriverBake.Apply(new() { Tracks = [TrackFor(clip)] }, address, 0, 4, 1, t => new(t, 2 * t));
        var next = DriverBake.Apply(first, address, .25, 2.75, 1, t => new(100 - t, 200 + t));
        Assert.Equal([new DriverInterval(0, .25), new(.25, 2.75), new(2.75, 4)],
            DriverBake.Get(next, address).Select(bake => bake.Range));
        Vector2 At(TimelineSequence source, double time) => new PropertyFrame(source, time).Transform(clip.Id).Position;
        foreach (var time in new[] { 0, .125, 2.75, 3.125, 3.999 })
        {
            Assert.Equal(At(first, time), At(next, time));
        }
        var inserted = DriverBake.SetKey(next, address, .75, new(2, 4));
        var replaced = DriverBake.SetKey(inserted, address, .75, new(10, 20));
        var edited = DriverBake.Get(replaced, address)[1];
        Assert.All(edited.Channels, curve =>
            Assert.Equal([.25, .75, 1.25, 2.25, 2.75], curve.Keys.Select(key => key.Time)));
        Assert.Equal(new Vector2(99.25, 200.75), At(next, .75));
        Assert.Equal(new Vector2(2, 4), At(inserted, .75));
        Assert.Equal(new Vector2(10, 20), At(replaced, .75));
        Assert.Equal(At(next, .75), At(DriverBake.RemoveKey(replaced, address, .75), .75));
        Assert.Throws<InvalidOperationException>(() => DriverBake.RemoveKey(replaced, address, 4));
        Assert.Throws<InvalidOperationException>(() => DriverBake.SetKey(replaced, address, .75, 2));
        Assert.Equal(3, DriverBake.Enumerate(replaced).Count());
        Assert.Empty(DriverBake.Enumerate(DriverBake.Restore(replaced, address)));
    }

    [Fact]
    public void StandaloneBakesReachTheTimelineAndKeepMaterialChannelsAndAllEffectOriginsAfterJsonRoundTrip()
    {
        var material = new MaterialInstance(Guid.NewGuid());
        material.SetVector("Tint", 1, 1, 1, 1);
        var generator = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Start = .5, Material = material };
        var first = Shot() with { Start = 1, Kind = ClipKind.Effect, Generator = generator };
        var second = Shot() with { Start = 10 };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid()) { Parameters = new() { ["Amount"] = 0 } };
        var track = TrackFor(first) with
        {
            Clips = [first, second],
            Transitions = [new(Guid.NewGuid(), first.Id, second.Id, 1, effect)],
            Effects = [effect with { Id = Guid.NewGuid(), Start = 2 }]
        };
        var color = new PropertyReference(generator.Id, "Tint");
        var baked = DriverBake.Apply(new() { Tracks = [track] }, color, 0, 4, 4, t => new(t, 2 * t, 3 * t, 4 * t));
        baked = DriverBake.Apply(baked, new(track.Id, ANGLE), 2, 4, 2, t => t);
        baked = DriverBake.Apply(baked, new(track.Effects[0].Id, "Amount"), 0, 3, 2, t => t * 9);
        baked = DriverBake.Apply(baked, new(first.Id, POSITION), 0, 2, 2, t => new(t, 4));
        baked = DriverBake.Apply(baked, new(second.Id, nameof(Clip.Focus)), 0, 1, 2, t => new(.1, t));
        baked = DriverBake.Apply(baked, new(effect.Id, "Amount"), 0, 1, 2, t => t * 100);
        var loaded = JsonSerializer.Deserialize<TimelineSequence>(JsonSerializer.Serialize(baked))!;
        PropertyFrame.Validate(loaded);
        var engine = new TimelineEngine(loaded);
        Assert.True(engine.HasDrivers);
        Assert.Equal(6, DriverBake.Enumerate(loaded).Count());
        var sample = engine.At(2.5);
        Assert.Equal(2.5, sample.Tracks[0].Transform.Rotation);
        Assert.Equal(new Vector2(1.5, 4), sample.Tracks[0].Clips[0].Transform.Position);
        Assert.Equal(new PropertyValue(1, 2, 3, 4), sample.Properties!.Evaluate(color).Value);
        Assert.Equal(4.5, sample.Properties.Read(track.Effects[0].Id, "Amount").Scalar);
        var transition = engine.At(10.25);
        Assert.Equal(25, transition.Properties!.Read(effect.Id, "Amount").Scalar);
        Assert.Equal(new Vector2(.1, .25), transition.Layer(loaded.Tracks[0].Clips[1], .25).Focus);
        Assert.Equal(5, DriverBake.Enumerate(DriverBake.Restore(loaded, color)).Count());
    }

    [Fact]
    public void SplitRetimePasteAndDetachKeepSeparateLocalKeysOnEffectsClipsAndAudio()
    {
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid()) { Start = 1, Parameters = new() { ["Gain"] = 0 } };
        var clip = Shot() with { AssetId = Guid.NewGuid(), Effects = [effect] };
        var row = TrackFor(clip);
        var original = DriverBake.Apply(new() { Tracks = [row] }, new(clip.Id, ANGLE), 5, 7, 2, t => t);
        original = DriverBake.Apply(original, new(effect.Id, "Gain"), 4, 6, 2, t => 3 * t);
        original = DriverBake.Apply(original, new(clip.Id, VOLUME), 0, 10, 1, _ => .25);
        original = DriverBake.Apply(original, new(row.Id, VOLUME), 0, 10, 1, _ => .75);
        var split = TimelineEdit.Split(original, clip.Id, 4);
        var tail = split.Tracks[0].Clips[1];
        Assert.Equal(new DriverInterval(1, 3), tail.Bakes[ANGLE][0].Range);
        Assert.Equal(new DriverInterval(1, 3), tail.Effects[0].Bakes["Gain"][0].Range);
        var stretched = TimelineEdit.Resize(split, tail.Id, 4, 12, stretch: true);
        var longTail = stretched.Tracks[0].Clips[1];
        Assert.Equal(new DriverInterval(2, 6), longTail.Bakes[ANGLE][0].Range);
        Assert.Equal(new DriverInterval(2, 6), longTail.Effects[0].Bakes["Gain"][0].Range);
        var pasted = TimelineEdit.Paste(stretched, [(row.Id, new[] { longTail })], [], 20, out var ids);
        var copy = pasted.Tracks[0].Clips.Single(item => item.Id == ids.Single());
        var frame = new PropertyFrame(pasted, 24);
        Assert.Equal(6, frame.Transform(copy.Id).Rotation);
        Assert.Equal(15, frame.Read(copy.Effects[0].Id, "Gain").Scalar);
        Assert.NotSame(longTail.Bakes[ANGLE][0].Channels[0].Keys, copy.Bakes[ANGLE][0].Channels[0].Keys);
        Assert.NotSame(longTail.Effects[0].Bakes["Gain"], copy.Effects[0].Bakes["Gain"]);
        var detached = TimelineEdit.DetachAudio(original, clip.Id);
        var audio = detached.Tracks[1];
        Assert.False(detached.Tracks[0].Clips[0].Bakes.ContainsKey(VOLUME));
        Assert.True(detached.Tracks[0].Clips[0].Bakes.ContainsKey(ANGLE));
        Assert.NotSame(row.Bakes, audio.Bakes);
        var mix = new PropertyFrame(detached, 5);
        Assert.Equal(.25, mix.Read(audio.Clips[0].Id, VOLUME).Scalar);
        Assert.Equal(.75, mix.Read(audio.Id, VOLUME).Scalar);
    }

    [Fact]
    public void FaultedSamplesInvalidDimensionsAndLockedTracksLeaveTheOriginalUntouched()
    {
        var clip = Shot();
        var parent = new Track(Guid.NewGuid(), "组", TrackKind.Group) { Locked = true };
        var track = TrackFor(clip) with { ParentId = parent.Id };
        var sequence = new TimelineSequence { Tracks = [parent, track] };
        var address = new PropertyReference(clip.Id, ANGLE);
        Assert.Throws<InvalidOperationException>(() =>
            DriverBake.Apply(sequence, address, 0, 2, 1, _ => throw new OperationCanceledException()));
        sequence = sequence with { Tracks = [parent with { Locked = false }, track] };
        Assert.Throws<OperationCanceledException>(() =>
            DriverBake.Apply(sequence, address, 0, 2, 1, t => t == 2 ? throw new OperationCanceledException() : 1));
        Assert.Throws<InvalidOperationException>(() =>
            DriverBake.Apply(sequence, address, 0, 2, 1, t => t == 0 ? new(1) : new(1, 2)));
        Assert.Throws<InvalidDataException>(() => DriverBake.Apply(sequence, address, 0, 2, 1, _ => new(1, 2)));
        Assert.Throws<InvalidOperationException>(() => DriverBake.Apply(sequence, address, 0, 2, 1, _ => double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => DriverBake.Apply(sequence, address, 0, 2, 0, _ => 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DriverBake.Apply(sequence, address, 0, 0, 1, _ => 1));
        Assert.Empty(DriverBake.Enumerate(sequence));
    }

    private static Clip Shot() => new(Guid.NewGuid(), "视频", ClipKind.Video, 0, 10);

    private static Track TrackFor(Clip clip) => new(Guid.NewGuid(), "轨道", TrackKind.Standard) { Clips = [clip] };
}
