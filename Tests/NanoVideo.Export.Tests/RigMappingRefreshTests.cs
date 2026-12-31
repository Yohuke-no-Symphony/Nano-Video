using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class RigMappingRefreshTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-rig-remap-");
    private readonly Guid source = Guid.NewGuid();
    private readonly Guid left = Guid.NewGuid();
    private readonly Guid right = Guid.NewGuid();

    private (ProjectFile File, ProjectDocument Remapped) Create()
    {
        var origin = new RigAsset(Guid.NewGuid(), 32, 32) { Bones = [new(source, "Arm", default, 8)] };
        var target = new RigAsset(Guid.NewGuid(), 32, 32)
        {
            Bones = [new(left, "Left", new(8, 8), 8), new(right, "Right", new(24, 8), 8)]
        };
        var motion = new RigAnimation(Guid.NewGuid(), origin.Id, 1, [new(RigChannels.Rotation(source), [new(0, 30)])]);
        var state = new RigState(Guid.NewGuid(), "Reach", motion.Id);
        var controller = new RigAnimator(Guid.NewGuid(), origin.Id, 1,
            [new(Guid.NewGuid(), "Arms", state.Id, [state], [])]);
        var actor = new RigInstance(target.Id) { AnimationId = controller.Id, Mapping = new() { [source] = left } };
        var clip = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 1) { Rig = actor };
        var project = new ProjectDocument("Mapping", 32, 32, new(30))
        {
            Resources =
            [
                new(origin.Id, "Assets/source.nvrig", JsonSerializer.Serialize(origin)),
                new(target.Id, "Assets/actor.nvrig", JsonSerializer.Serialize(target)),
                new(motion.Id, "Assets/reach.nvanim", RigResources.Write(motion)),
                new(controller.Id, "Assets/arms.nvcontroller", RigResources.Write(controller))
            ],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(root.FullName, project);
        var sequence = file.Document.Sequence;
        var track = sequence.Tracks.Single();
        var original = track.Clips.Single();
        var remapped = original with { Rig = original.Rig! with { Mapping = new() { [source] = right } } };
        return (file, file.Document with { Sequence = sequence with { Tracks = [track with { Clips = [remapped] }] } });
    }

    [Fact]
    public async Task ChangingOnlyTheTargetBoneInvalidatesTheVisualSnapshot()
    {
        var (file, remapped) = Create();
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        Assert.True(pipeline.TryUpdateVisuals(file.Document));
        Assert.False(pipeline.TryUpdateVisuals(remapped, draft: true));
        Assert.False(pipeline.TryUpdateVisuals(remapped));
    }

    [Fact]
    public async Task HandlesCannotReuseAControllerCompiledForAnotherMapping()
    {
        var (file, remapped) = Create();
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var original = file.Document.Sequence.Tracks.Single().Clips.Single();
        var before = Assert.IsType<RigPlayback>(pipeline.RigFor(file.Document, original)).Evaluate(original.Rig!, .5);
        Assert.Equal(30, before.Joints[left].Rotation);
        Assert.Equal(0, before.Joints[right].Rotation);

        var edited = remapped.Sequence.Tracks.Single().Clips.Single();
        using var reloaded = await FramePipeline.LoadAsync(file with { Document = remapped }, default);
        var after = Assert.IsType<RigPlayback>(reloaded.RigFor(remapped, edited)).Evaluate(edited.Rig!, .5);
        Assert.Equal(0, after.Joints[left].Rotation);
        Assert.Equal(30, after.Joints[right].Rotation);
        Assert.Null(pipeline.RigFor(remapped, edited));
    }

    public void Dispose() => root.Delete(true);
}
