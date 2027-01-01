using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class EffectInputsTests
{
    [Fact]
    public void RestoringInheritanceUnbindingRemovingKeysAndResettingAreDistinctActions()
    {
        var number = Input("Number");
        var asset = Guid.NewGuid();
        var audio = Input("Audio") with { AssetId = asset };
        var graph = Generator(number, audio);
        var key = number.Id.ToString("N");
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Parameters = new() { [key] = .25 },
            Curves = [new(key, [new(0, .3)])],
            Drivers = new() { [key] = [new(Guid.NewGuid(), DriverOperation.Add) { Value = new(.2) }] },
            Bakes = new() { [key] = [new(new(0, 1), [new(key, [new(0, .8), new(1, .7)])])] }
        };
        var inherited = EffectInputs.RestoreDefault(graph, instance, number.Id);
        Assert.Empty(inherited.Parameters);
        Assert.Same(instance.Curves, inherited.Curves);
        Assert.Same(instance.Drivers, inherited.Drivers);
        Assert.Same(instance.Bakes, inherited.Bakes);
        var noKeys = EffectInputs.RemoveAnimation(graph, inherited, number.Id);
        Assert.Empty(noKeys.Curves);
        Assert.True(EffectInputs.HasOverride(noKeys with { Bakes = [] }, number.Id));
        var noDrivers = EffectInputs.ClearBinding(graph, noKeys, number.Id);
        Assert.Empty(noDrivers.Drivers);
        Assert.True(EffectInputs.HasOverride(noDrivers, number.Id));
        Assert.False(EffectInputs.HasOverride(EffectInputs.Reset(graph, instance, number.Id), number.Id));
        var missing = EffectInputs.ClearBinding(graph, instance, audio.Id);
        Assert.Empty(SourceResolver.Resolve(missing, audio));
        Assert.True(EffectInputs.HasOverride(missing, audio.Id));
        var restored = EffectInputs.RestoreDefault(graph, missing, audio.Id);
        Assert.Equal([asset], SourceResolver.Resolve(restored, audio));
        Assert.False(EffectInputs.HasOverride(restored, audio.Id));
    }

    [Fact]
    public void NumberOverridesAreLocalAndResetRemovesOnlyTheSelectedAnimation()
    {
        var number = Input("Number");
        var other = Input("Number");
        var graph = Generator(number, other);
        var key = number.Id.ToString("N");
        var otherKey = other.Id.ToString("N");
        var original = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Parameters = new() { [otherKey] = 7 },
            Curves = [new(key, [new(0, 2)]), new(otherKey, [new(0, 4)])]
        };
        var sibling = new EffectInstance(Guid.NewGuid(), graph.Id);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            Clips =
            [
                new(Guid.NewGuid(), "甲", ClipKind.Effect, 0, 2) { Generator = original },
                new(Guid.NewGuid(), "乙", ClipKind.Effect, 2, 2) { Generator = sibling }
            ]
        };
        var project = ProjectDocument.CreateDefault("节目") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }
        };
        var changed = EffectInputs.SetNumber(project, original.Id, number.Id, -1.25);
        var written = changed.Sequence.Tracks[0].Clips[0].Generator!;
        Assert.DoesNotContain(key, original.Parameters);
        Assert.Same(sibling, changed.Sequence.Tracks[0].Clips[1].Generator);
        Assert.Equal(-1.25, written.Parameters[key]);
        Assert.Equal(2, AnimationCurve.Sample(written.Curves, key, 0, written.Parameters[key]));

        var reset = EffectInputs.Reset(changed, original.Id, number.Id).Sequence.Tracks[0].Clips[0].Generator!;
        Assert.DoesNotContain(key, reset.Parameters);
        Assert.Equal(7, reset.Parameters[otherKey]);
        Assert.Equal(otherKey, Assert.Single(reset.Curves).Property);
        Assert.Equal(2, written.Curves.Length);
    }

    [Fact]
    public void BindChecksProjectSourcesAndReplacesInheritedSegments()
    {
        var audio = Input("Audio");
        var notes = Input("Notes");
        var layer = Input("Layer");
        var graph = Generator(audio, notes, layer);
        var key = audio.Id.ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Bindings = new() { [key] = Guid.NewGuid() },
            AdditionalBindings = new() { [key] = [Guid.NewGuid()] }
        };
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/video.mp4");
        var midi = new Clip(Guid.NewGuid(), "音符", ClipKind.Midi, 0, 3);
        var track = new Track(Guid.NewGuid(), "源", TrackKind.Standard) { Clips = [midi] };
        var clip = new Clip(Guid.NewGuid(), "画面", ClipKind.Effect, 0, 3) { Generator = effect };
        var visual = new Track(Guid.NewGuid(), "特效", TrackKind.Standard) { Clips = [clip] };
        var project = ProjectDocument.CreateDefault("节目") with
        {
            Graphs = [graph], Assets = [video], Sequence = new() { Tracks = [track, visual] }
        };
        var next = EffectInputs.Bind(project, effect.Id, audio.Id, video.Id);
        next = EffectInputs.Bind(next, effect.Id, notes.Id, track.Id);
        next = EffectInputs.Bind(next, effect.Id, notes.Id, midi.Id);
        next = EffectInputs.Bind(next, effect.Id, layer.Id, video.Id);
        var updated = next.Sequence.Tracks[1].Clips[0].Generator!;
        Assert.Equal(video.Id, Assert.Single(updated.Sources(key)));
        Assert.Equal(midi.Id, Assert.Single(updated.Sources(notes.Id.ToString("N"))));
        Assert.Equal(video.Id, Assert.Single(updated.Sources(layer.Id.ToString("N"))));
        Assert.Empty(EffectInputs.Bind(graph, updated, audio.Id, null).Sources(key));
        Assert.Empty(EffectInputs.Reset(graph, effect, audio.Id).AdditionalBindings);
        Assert.Equal(2, effect.Sources(key).Length);
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Bind(project, effect.Id, audio.Id, midi.Id));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Bind(project, effect.Id, notes.Id, video.Id));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Bind(project, effect.Id, layer.Id, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Bind(graph, effect, audio.Id, Guid.Empty));
    }

    [Fact]
    public void OnlyDeclaredUserInputsOfTheMatchingGraphCanBeWritten()
    {
        var number = Input("Number");
        var audio = Input("Audio");
        var role = Input("Number") with { Settings = new() { ["Role"] = "Progress" } };
        var read = Input("Number") with { Kind = "BlackboardRead" };
        var graph = Generator(number, audio, role, read);
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id);
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetNumber(graph, instance, number.Id, double.NaN));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetNumber(graph, instance, number.Id, double.PositiveInfinity));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetNumber(graph, instance, audio.Id, 1));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Bind(graph, instance, number.Id, null));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Reset(graph, instance, role.Id));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Reset(graph, instance, read.Id));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Reset(graph, instance, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Reset(Generator(number), instance, number.Id));
        Assert.Empty(instance.Parameters);
    }

    [Fact]
    public void PresetTransitionsUseTheSuppliedDefinitionAndRespectLockedParents()
    {
        var number = Input("Number");
        var preset = Generator(number) with { Kind = GraphKind.Transition };
        var instance = new EffectInstance(Guid.NewGuid(), preset.Id);
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group);
        var left = new Clip(Guid.NewGuid(), "甲", ClipKind.Image, 0, 2);
        var right = new Clip(Guid.NewGuid(), "乙", ClipKind.Image, 1, 2);
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            ParentId = group.Id, Clips = [left, right],
            Transitions = [new(Guid.NewGuid(), left.Id, right.Id, 1, instance)]
        };
        var project = ProjectDocument.CreateDefault("节目") with { Sequence = new() { Tracks = [group, track] } };
        Assert.Throws<InvalidOperationException>(() => EffectInputs.SetNumber(project, instance.Id, number.Id, .5));
        var changed = EffectInputs.SetNumber(project, instance.Id, number.Id, .5, [preset]);
        Assert.Equal(.5, changed.Sequence.Tracks[1].Transitions[0].Effect.Parameters[number.Id.ToString("N")]);
        var locked = changed with
        {
            Sequence = TimelineProperties.ChangeTrack(changed.Sequence, group.Id, t => t with { Locked = true })
        };
        Assert.Throws<InvalidOperationException>(() => EffectInputs.Reset(locked, instance.Id, number.Id, [preset]));
    }

    private static VisualNode Input(string type) => new(Guid.NewGuid(), "GraphInput", type, 0, 0)
    {
        Ports = [new("value", type, type, true)]
    };

    private static GraphAsset Generator(params VisualNode[] inputs) =>
        new(Guid.NewGuid(), "特效", new(inputs, [])) { Kind = GraphKind.Generator };
}
