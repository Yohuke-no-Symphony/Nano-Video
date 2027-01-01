using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline.Tests;

public sealed class PropertyDriverCopyTests
{
    private const string ANGLE = nameof(ClipTransform.Rotation);
    private const string POSITION = nameof(ClipTransform.Position);
    private const string VOLUME = nameof(Clip.Volume);
    private const string GAIN = "Gain";

    [Fact]
    public void CrossTimelinePasteAndSplitRebindAnimatorInputsAndKeepTheControllerParameterIds()
    {
        var variable = new TimelineVariable(Guid.NewGuid(), "Speed", BlackboardKind.Number, new() { Value = 2 });
        var component = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var animation = Guid.NewGuid();
        var binding = new RigParameterBinding(Guid.NewGuid(), RigParameterSource.Component)
        {
            SourceId = component.Id, Output = "value"
        };
        var variableBinding = new RigParameterBinding(Guid.NewGuid(), RigParameterSource.Blackboard) { SourceId = variable.Id };
        var rig = new RigInstance(Guid.NewGuid()) { AnimationId = animation, Parameters = [binding, variableBinding] };
        var clip = new Clip(Guid.NewGuid(), "Rig", ClipKind.Rig, 0, 3) { Rig = rig, Components = [component] };
        var track = new Track(Guid.NewGuid(), "Actor", TrackKind.Standard);
        var sequence = new TimelineSequence { Tracks = [track] };
        var copy = TimelineEdit.Paste(sequence, [(track.Id, [clip])], [], 0, out var ids,
            clipboard: new() { Variables = [variable] });
        var copiedVariable = Assert.Single(copy.Blackboard.Variables);
        Assert.NotEqual(variable.Id, copiedVariable.Id);
        var split = TimelineEdit.Split(copy, ids.Single(), 1);
        var clips = split.Tracks[0].Clips;
        Assert.NotEqual(clips[0].Components[0].Id, clips[1].Components[0].Id);
        foreach (var item in clips)
        {
            Assert.Equal(animation, item.Rig!.AnimationId);
            Assert.Equal(binding.ParameterId, item.Rig.Parameters[0].ParameterId);
            Assert.Equal(item.Components.Single().Id, item.Rig.Parameters[0].SourceId);
            Assert.Equal(copiedVariable.Id, item.Rig.Parameters[1].SourceId);
        }
    }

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
    public void OverwriteAndDeleteRefuseNewDanglingSourcesButIgnoreExistingMissingOnes()
    {
        var picture = new Clip(Guid.NewGuid(), "景", ClipKind.Image, 0, 4);
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 5, 2)
        {
            Drivers = new() { [ANGLE] = [Reference(picture.Id, ANGLE)] }
        };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture, title] };
        var missing = new Track(Guid.NewGuid(), "旧工程", TrackKind.Group)
        {
            Drivers = new() { [ANGLE] = [Reference(Guid.NewGuid(), ANGLE)] }
        };
        var original = new TimelineSequence { Tracks = [track, missing] };
        var incoming = new Clip(Guid.NewGuid(), "新景", ClipKind.Image, 0, 4);
        var error = Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(original, track.Id, incoming, SourcePlacement.Overwrite));
        Assert.Equal(LanguageCatalog.Get("TimelineSourceInUse"), error.Message);
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Delete(original, [picture.Id]));
        Assert.Equal(picture.Id, title.Drivers[ANGLE][0].Source!.Value.ObjectId);
        var replaced = TimelineEdit.PlaceSource(original, track.Id, incoming with { Duration = 7 }, SourcePlacement.Overwrite);
        Assert.Equal(incoming.Id, Assert.Single(replaced.Tracks[0].Clips).Id);
        Assert.Same(missing, replaced.Tracks[1]);
        Assert.Empty(TimelineEdit.Delete(original, [picture.Id, title.Id]).Tracks[0].Clips);
    }

    [Fact]
    public void MovingBothClipsKeepsAReferencedTransitionButLosingTheTransitionIsRejected()
    {
        var left = new Clip(Guid.NewGuid(), "前景", ClipKind.Image, 0, 5);
        var right = new Clip(Guid.NewGuid(), "后景", ClipKind.Image, 4, 5);
        var mix = Effect();
        var row = new Track(Guid.NewGuid(), "原轨", TrackKind.Standard)
        {
            Clips = [left, right], Transitions = [new(Guid.NewGuid(), left.Id, right.Id, 1, mix)],
            Effects = [Effect() with { Drivers = new() { [GAIN] = [Reference(mix.Id, GAIN)] } }]
        };
        var destination = new Track(Guid.NewGuid(), "目标", TrackKind.Standard);
        var sequence = new TimelineSequence { Tracks = [row, destination] };
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Move(sequence, left.Id, destination.Id, 0));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.SetTransition(sequence, left.Id, right.Id, 0, mix));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.PlaceSource(sequence, row.Id,
            new(Guid.NewGuid(), "替代", ClipKind.Image, 4, 1), SourcePlacement.Overwrite));
        var destinations = new Dictionary<Guid, Guid> { [left.Id] = destination.Id, [right.Id] = destination.Id };
        var moved = TimelineEdit.Move(sequence, destinations, 0, overwrite: true);
        Assert.Equal(mix.Id, Assert.Single(moved.Tracks[1].Transitions).Effect.Id);
        PropertyFrame.Validate(moved);
    }

    [Fact]
    public void TrimmingOrRollingCannotRemoveAnEffectThatStillDrivesAnotherClip()
    {
        var glow = Effect() with { Start = 3, Duration = 1 };
        var left = new Clip(Guid.NewGuid(), "前景", ClipKind.Image, 0, 4) { Effects = [glow] };
        var right = new Clip(Guid.NewGuid(), "后景", ClipKind.Image, 4, 2)
        {
            Drivers = new() { [ANGLE] = [Reference(glow.Id, GAIN)] }
        };
        var row = new Track(Guid.NewGuid(), "原轨", TrackKind.Standard) { Clips = [left, right] };
        var sequence = new TimelineSequence { Tracks = [row] };
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Resize(sequence, left.Id, 0, 2));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Resize(sequence, right.Id, 2, 4, overwrite: true));
        Assert.Throws<InvalidOperationException>(() => TimelineEdit.Roll(sequence, left.Id, right.Id, -2));
        PropertyFrame.Validate(TimelineEdit.Roll(sequence, left.Id, right.Id, -.5));
    }

    [Fact]
    public void OverwritingOnlyTheReferencedEffectIsAtomicEvenWhenBothSidesOfItsClipSurvive()
    {
        var shortEffect = Effect() with { Start = 3, Duration = 1 };
        var picture = new Clip(Guid.NewGuid(), "景", ClipKind.Image, 0, 10) { Effects = [shortEffect] };
        var target = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture] };
        var consumer = new Track(Guid.NewGuid(), "标题", TrackKind.Group)
        {
            Drivers = new() { [ANGLE] = [Reference(shortEffect.Id, GAIN)] }
        };
        var before = new TimelineSequence { Tracks = [target, consumer] };
        var incoming = new Clip(Guid.NewGuid(), "新景", ClipKind.Image, 2, 3);
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(before, target.Id, incoming, SourcePlacement.Overwrite));
        PropertyFrame.Validate(before);
        var after = TimelineEdit.PlaceSource(before, target.Id, incoming with { Duration = 1 }, SourcePlacement.Overwrite);
        Assert.Equal(shortEffect.Id, Assert.Single(after.Tracks[0].Clips[^1].Effects).Id);
        PropertyFrame.Validate(after);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OverwriteProtectsComponentOutputsAndObjectInputs(bool readOutput)
    {
        var provider = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var picture = new Clip(Guid.NewGuid(), "景", ClipKind.Image, 0, 4) { Components = [provider] };
        var target = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture] };
        var consumer = new Track(Guid.NewGuid(), "标题", TrackKind.Group);
        consumer = readOutput ? consumer with
        {
            Drivers = new() { [ANGLE] = [new(Guid.NewGuid(), DriverOperation.Replace)
                { ControllerId = provider.Id, Output = "Angle" }] }
        } : consumer with
        {
            Components = [new(Guid.NewGuid(), Guid.NewGuid()) { Objects = new() { ["Input"] = picture.Id } }]
        };
        var before = new TimelineSequence { Tracks = [target, consumer] };
        var incoming = new Clip(Guid.NewGuid(), "新景", ClipKind.Image, 0, 4);
        Assert.Throws<InvalidOperationException>(() =>
            TimelineEdit.PlaceSource(before, target.Id, incoming, SourcePlacement.Overwrite));
        Assert.Same(picture, Assert.Single(target.Clips));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InsertRetargetsIntactLaterConsumersWithoutChangingTheirIdentity(bool sourceFirst)
    {
        var provider = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var picture = new Clip(Guid.NewGuid(), "景", ClipKind.Image, 0, 10)
        {
            Curves = [new(ANGLE, [new(0, 0), new(10, 100)])], Components = [provider], Effects = [Effect()]
        };
        var source = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [picture], SyncLock = true };
        var input = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid())
        {
            Objects = new() { ["Input"] = picture.Id },
            Music = new() { ["Beat"] = new(Guid.NewGuid(), DriverOperation.Replace)
                { ControllerId = Guid.NewGuid(), Output = "Beat" } }
        };
        var generator = Effect() with
        {
            Drivers = new() { [GAIN] = [new(Guid.NewGuid(), DriverOperation.Replace)
                { ControllerId = provider.Id, Output = "Angle" }] }
        };
        var filter = Effect() with { Drivers = new() { [GAIN] = [Reference(picture.Effects[0].Id, GAIN)] } };
        var title = new Clip(Guid.NewGuid(), "标题", ClipKind.Effect, 6, 3)
        {
            Drivers = new() { [ANGLE] = [Reference(picture.Id, ANGLE)] },
            Components = [input], Generator = generator, Effects = [filter]
        };
        var next = new Clip(Guid.NewGuid(), "落版", ClipKind.Text, 8, 2);
        var mix = Effect() with { Drivers = new() { [GAIN] = [Reference(picture.Id, ANGLE)] } };
        var row = new Track(Guid.NewGuid(), "标题", TrackKind.Standard)
        {
            Clips = [title, next], SyncLock = true, Transitions = [new(Guid.NewGuid(), title.Id, next.Id, 1, mix)]
        };
        var untouched = new Track(Guid.NewGuid(), "独立", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "图", ClipKind.Image, 6, 3)
                { Drivers = new() { [ANGLE] = [Reference(picture.Id, ANGLE)] } }]
        };
        var before = new TimelineSequence { Tracks = sourceFirst ? [source, row, untouched] : [row, source, untouched] };
        var after = TimelineEdit.PlaceSource(before, before.Tracks[0].Id,
            new(Guid.NewGuid(), "插播", ClipKind.Image, 4, 2), SourcePlacement.Insert);
        PropertyFrame.Validate(after);
        var tail = after.Tracks.Single(t => t.Id == source.Id).Clips[^1];
        var moved = after.Tracks.Single(t => t.Id == row.Id);
        var shifted = moved.Clips.Single(c => c.Id == title.Id);
        Assert.Equal(8, shifted.Start);
        Assert.Equal(60, new PropertyFrame(after, shifted.Start).Transform(title.Id).Rotation, 8);
        Assert.Equal(title.Drivers[ANGLE][0].Id, shifted.Drivers[ANGLE][0].Id);
        Assert.Equal(tail.Id, shifted.Drivers[ANGLE][0].Source!.Value.ObjectId);
        Assert.Equal(tail.Effects[0].Id, shifted.Effects[0].Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Equal(tail.Components[0].Id, shifted.Generator!.Drivers[GAIN][0].ControllerId);
        Assert.Equal(tail.Id, shifted.Components[0].Objects["Input"]);
        Assert.Equal(input.Id, shifted.Components[0].Id);
        Assert.Equal(input.Music["Beat"].Id, shifted.Components[0].Music["Beat"].Id);
        Assert.Equal(tail.Id, moved.Transitions[0].Effect.Drivers[GAIN][0].Source!.Value.ObjectId);
        Assert.Equal(mix.Drivers[GAIN][0].Id, moved.Transitions[0].Effect.Drivers[GAIN][0].Id);
        Assert.Same(untouched, after.Tracks[2]);
        Assert.Equal(picture.Id, input.Objects["Input"]);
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
