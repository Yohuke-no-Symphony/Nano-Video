using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class MusicReplacementTests
{
    private readonly ProjectAsset before = new(Guid.NewGuid(), AssetKind.Audio, "Assets/old.wav");
    private readonly ProjectAsset after = new(Guid.NewGuid(), AssetKind.Audio, "Assets/new.wav");
    private readonly BeatMap beats = BeatMap.Manual(96, 0, 100);

    [Fact]
    public void ReplacingAClipLeavesDirectInputsAloneUnlessSelected()
    {
        var document = Project();
        var clip = document.Sequence.Tracks[0].Clips[0];
        var plan = new MusicReplacementPlan(document, clip.Id);
        Assert.Contains(plan.Inputs, input => input.Route == MusicInputRoute.Direct);
        var edited = plan.Replace(new(after.Id, 60, 84), 100, beats, new HashSet<MusicReplacementInput>());
        Assert.Equal(after.Id, edited.Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Same(document.Sequence.Tracks[1], edited.Sequence.Tracks[1]);
        var controller = Assert.Single(edited.Sequence.Controllers);
        Assert.Same(document.Sequence.Controllers[0], controller);
        Assert.Equal(before.Id, controller.AssetId);
    }

    [Fact]
    public void OnlyCurrentTimelineAndItsFollowingInputsChangeThenUndoTogether()
    {
        var document = Project();
        var clip = document.Sequence.Tracks[0].Clips[0];
        var original = document.Sequence.Controllers[0];
        var active = document.TimelineId;
        var other = document.Timelines[1];
        var plan = new MusicReplacementPlan(document, clip.Id);
        Assert.Equal(before.Id, plan.PreviousId);
        Assert.Single(plan.Bakes);
        var request = new SourceSelection(after.Id, 60, 84);
        var edited = plan.Replace(request, 100, beats, Follow(plan));
        Assert.Same(document.Sequence.Markers, edited.Sequence.Markers);
        Assert.Same(document.Sequence.Tracks[1], edited.Sequence.Tracks[1]);
        Assert.Equal(clip with { AssetId = after.Id, SourceIn = 60, SourceDuration = 100 },
            edited.Sequence.Tracks[0].Clips[0]);
        Assert.Equal(62, edited.Sequence.Tracks[0].Clips[0].SourceTime(2));
        var routed = Assert.Single(edited.Sequence.Controllers);
        Assert.Equal(original.Id, routed.Id);
        Assert.Null(routed.AssetId);
        Assert.Equal(edited.Sequence.Tracks[0].Id, routed.TrackId);
        Assert.Same(beats, routed.BeatsFor(after.Id));
        Assert.Same(original.Beats, routed.BeatsFor(before.Id));
        Assert.Same(document.Sequence.Tracks[1].Clips[0].Bakes, edited.Sequence.Tracks[1].Clips[0].Bakes);
        var history = new ProjectHistory();
        history.Record(document);
        var alternate = TimelineFiles.Select(edited, other.Id);
        Assert.Equal(before.Id, alternate.Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Same(other.Sequence, alternate.Sequence);
        var back = TimelineFiles.Select(alternate, active);
        Assert.Equal(after.Id, back.Sequence.Tracks[0].Clips[0].AssetId);
        history.Rebase(back);
        var restored = history.Undo(back);
        Assert.Equal(original, Assert.Single(restored.Sequence.Controllers));
        Assert.Equal(clip, restored.Sequence.Tracks[0].Clips[0]);
        Assert.Equal(edited.Sequence.Tracks[0].Clips[0], history.Redo(restored).Sequence.Tracks[0].Clips[0]);
    }

    [Fact]
    public void SharedControllersAreIsolatedAndOnlyChosenInstanceOverridesTheSharedGraph()
    {
        var document = Project();
        var sequence = document.Sequence;
        var controller = sequence.Controllers[0];
        var audio = sequence.Tracks[0];
        var title = sequence.Tracks[1];
        var node = new VisualNode(Guid.NewGuid(), "Audio", "Audio source", 0, 0) { AssetId = before.Id };
        var graph = new GraphAsset(Guid.NewGuid(), "Spectrum", new([node], []));
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id);
        var other = effect with { Id = Guid.NewGuid() };
        var input = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid())
        {
            Music = new() { ["energy"] = Driver(controller) }
        };
        var nested = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, 24)
        {
            CompositionId = document.TimelineId,
            PropertyOverrides = [new(new(new(title.Id, "Opacity"))) { Drivers = [Driver(controller)] }]
        };
        var alternate = document.Timelines[1] with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Other", TrackKind.Standard) { Clips = [nested] }] }
        };
        document = document with
        {
            Graphs = [graph],
            Timelines = [document.Timelines[0], alternate],
            Sequence = sequence with { Tracks = [audio, title with { Components = [input], Effects = [effect, other] }] }
        };
        var plan = new MusicReplacementPlan(document, audio.Clips[0].Id);
        Assert.Single(plan.Inputs, item => item.Route == MusicInputRoute.Nested);
        var selected = plan.Inputs.Where(item => item.OwnerId == input.Id || item.OwnerId == effect.Id).ToHashSet();
        var edited = plan.Replace(new(after.Id, 0, 24), 24, beats, selected);
        var isolated = edited.Sequence.Controllers[1];
        Assert.Same(controller, edited.Sequence.Controllers[0]);
        Assert.Equal(audio.Id, isolated.TrackId);
        Assert.Equal(after.Id, edited.Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Equal(before.Id, edited.Sequence.Controllers[0].AssetId);
        Assert.Same(alternate, edited.Timelines[1]);
        Assert.Same(graph, edited.Graphs[0]);
        var changed = edited.Sequence.Tracks[1];
        Assert.Equal(isolated.Id, changed.Components[0].Music["energy"].ControllerId);
        Assert.Equal(controller.Id, changed.Clips[0].Drivers["Opacity"][0].ControllerId);
        Assert.Equal([audio.Clips[0].Id], SourceResolver.Resolve(changed.Effects[0], node));
        Assert.Equal([before.Id], SourceResolver.Resolve(changed.Effects[1], node));
        Assert.Equal(isolated.Id, plan.Replace(new(after.Id, 0, 24), 24, beats, selected).Sequence.Controllers[1].Id);
    }

    [Fact]
    public void ATrackControllerDoesNotFallBackToTheOldTempoAndAnInsufficientRangeIsRejected()
    {
        var document = Project();
        var old = document.Sequence;
        var track = old.Tracks[0];
        var clip = track.Clips[0] with { Speed = 2 };
        var controller = old.Controllers[0] with { TrackId = track.Id, AssetId = null };
        document = document with
        {
            Sequence = old with { Tracks = [track with { Clips = [clip] }, old.Tracks[1]], Controllers = [controller] }
        };
        var plan = new MusicReplacementPlan(document, clip.Id);
        Assert.Null(plan.ExistingBeats(after.Id));
        var error = Assert.Throws<InvalidOperationException>(() =>
            plan.Replace(new(after.Id, 10, 56), 80, null, Follow(plan)));
        Assert.Contains("1", error.Message);
        Assert.Same(clip, document.Sequence.Tracks[0].Clips[0]);
        Assert.Equal(before.Id, clip.AssetId);
        var changed = plan.Replace(new(after.Id, 10, 58), 80, null, Follow(plan));
        Assert.Equal(14, changed.Sequence.Tracks[0].Clips[0].SourceTime(2));
        Assert.Empty(changed.Sequence.Controllers[0].BeatsFor(after.Id)!.Points);
        Assert.Equal(120, changed.Sequence.Controllers[0].BeatsFor(before.Id)!.Bpm);
    }

    private static HashSet<MusicReplacementInput> Follow(MusicReplacementPlan plan) =>
        plan.Inputs.Where(item => item.Route == MusicInputRoute.Direct).ToHashSet();

    private static PropertyDriver Driver(MusicController controller) => new(Guid.NewGuid(), DriverOperation.Replace)
    {
        ControllerId = controller.Id, Output = nameof(MusicOutput.Pulse)
    };

    private ProjectDocument Project()
    {
        var controller = new MusicController(Guid.NewGuid(), "Pulse")
        {
            AssetId = before.Id, Beats = BeatMap.Manual(120, 0, 60)
        };
        var audio = new Clip(Guid.NewGuid(), "Music", ClipKind.Audio, 0, 24)
        {
            Volume = .45, FadeIn = .15, FadeOut = .5, SourceDuration = 60, AssetId = before.Id
        };
        var title = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 24)
        {
            Shape = new(),
            Drivers = new() { ["Opacity"] = [Driver(controller)] },
            Curves = [new("Rotation", [new(0, 20), new(2, 35)])],
            Bakes = new() { ["Opacity"] = [new(new(2, 3), [new("Opacity", [new(2, .2), new(3, .4)])])] }
        };
        var sequence = new TimelineSequence
        {
            Controllers = [controller],
            Tracks = [new(Guid.NewGuid(), "Music", TrackKind.Standard) { Clips = [audio] },
                new(Guid.NewGuid(), "Picture", TrackKind.Standard) { Clips = [title] }],
            Markers = [new(Guid.NewGuid(), "Moonrise", 8, MarkerKind.Chapter)]
        };
        var first = new TimelineDocument(Guid.NewGuid(), "First", "first.nvtimeline", 64, 48, new(60))
        {
            Sequence = sequence
        };
        var second = first with { Id = Guid.NewGuid(), Name = "Second", Path = "second.nvtimeline" };
        return new("Music", 64, 48, new(60))
        {
            Assets = [before, after],
            TimelineId = first.Id,
            TimelineName = first.Name,
            Sequence = sequence,
            Timelines = [first, second]
        };
    }
}
