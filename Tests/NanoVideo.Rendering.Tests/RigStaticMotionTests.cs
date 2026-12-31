using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Tests;

public sealed class RigStaticMotionTests
{
    private readonly Guid bone = Guid.NewGuid();
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid still = Guid.NewGuid();

    private ProjectDocument Project(params ProjectResource[] files)
    {
        var actor = new RigAsset(rig, 100, 100) { Bones = [new(bone, "Root", default, 10)] };
        return ProjectDocument.CreateDefault("Actor") with
        {
            Resources = [new(rig, "Assets/Actor.nvrig", JsonSerializer.Serialize(actor)), .. files]
        };
    }

    private ProjectResource StaticMotion(double angle) => new(still, "Assets/Rest.nvanim",
        RigResources.Write(new RigAnimation(still, rig, 0, [new(RigChannels.Rotation(bone), [new(0, angle)])])));

    [Fact]
    public void UpgradePreservesIdentityChannelValuesUnknownDataAndOccupiedPaths()
    {
        var pose = new RigPose(still, rig, new()
        {
            [RigChannels.Rotation(bone)] = 15,
            [RigChannels.Position(bone)] = new(-3, 5)
        })
        {
            ExtensionData = new() { ["Notes"] = JsonSerializer.SerializeToElement("Rest") }
        };
        var original = new ProjectResource(still, "Assets/Rest.nvpose", JsonSerializer.Serialize(pose))
        {
            Revision = "original"
        };
        var occupied = new ProjectResource(Guid.NewGuid(), "Assets/REST.nvanim");
        var missing = new ProjectResource(Guid.NewGuid(), "Assets/Missing.nvpose") { Missing = true };
        var before = Project(original, occupied, missing);
        Assert.True(RigResources.IsPose(original));
        var upgraded = RigResources.UpgradePoses(before, path => path == "Assets/Rest 2.nvanim");
        Assert.Same(original, before.Resources[1]);
        Assert.Same(occupied, upgraded.Resources[2]);
        Assert.Same(missing, upgraded.Resources[3]);
        Assert.Same(upgraded, RigResources.UpgradePoses(upgraded));
        var converted = upgraded.Resources[1];
        Assert.Equal("Assets/Rest 3.nvanim", converted.Path);
        Assert.Null(converted.Revision);
        Assert.True(RigResources.IsPose(converted));
        var data = RigResources.Read<RigAnimation>(converted);
        Assert.Equal(still, data.Id);
        Assert.Equal(rig, data.RigId);
        Assert.Equal(0, data.Duration);
        Assert.Equal("Rest", data.ExtensionData!["Notes"].GetString());
        Assert.Equal(2, data.Curves.Length);
        foreach (var curve in data.Curves)
        {
            var key = Assert.Single(curve.Keys);
            Assert.Equal(0, key.Time);
            Assert.Equal(pose.Values[curve.Property], key.NumericValue);
        }
        var actor = new RigInstance(rig) { PoseId = still };
        var previous = new RigPlayback(before, actor).Evaluate(actor, 2);
        var current = new RigPlayback(upgraded, actor).Evaluate(actor, 2);
        Assert.Equal(previous.Values, current.Values);
    }

    [Fact]
    public void OnlyValidStaticActionsCanBeUsedAsPoses()
    {
        var motion = StaticMotion(42);
        var empty = new RigAnimation(still, rig, 0, []);
        var offTime = empty with { Curves = [new(RigChannels.Rotation(bone), [new(1, 1)])] };
        var missing = JsonSerializer.Serialize(new { Id = still, RigId = rig, Curves = Array.Empty<AnimationCurve>() });
        Assert.True(RigResources.IsPose(motion with { Source = RigResources.Write(empty) }));
        Assert.False(RigResources.IsPose(motion with { Missing = true }));
        Assert.False(RigResources.IsPose(motion with { Id = Guid.NewGuid() }));
        Assert.False(RigResources.IsPose(motion with { Path = "Assets/Rest.nvrig" }));
        Assert.False(RigResources.IsPose(motion with { Source = "{" }));
        Assert.False(RigResources.IsPose(motion with { Source = missing }));
        Assert.False(RigResources.IsPose(motion with { Source = RigResources.Write(empty with { Duration = -1 }) }));
        Assert.False(RigResources.IsPose(motion with { Source = RigResources.Write(empty with { Duration = 1 }) }));
        Assert.False(RigResources.IsPose(motion with { Source = RigResources.Write(offTime) }));
        var invalid = motion with { Path = "Assets/Rest.nvpose", Source = "null" };
        Assert.False(RigResources.IsPose(invalid));
        Assert.Throws<InvalidDataException>(() => RigResources.UpgradePoses(Project(invalid)));
        var collision = JsonSerializer.Serialize(new { Id = still, RigId = rig, Values = new { }, Duration = 2 });
        Assert.Throws<InvalidDataException>(() => RigResources.UpgradePoses(Project(invalid with { Source = collision })));
    }

    [Fact]
    public void ZeroLengthActionLoopsAtZeroAndAlsoWorksAsABasePose()
    {
        var key = RigChannels.Rotation(bone);
        var offset = RigChannels.Position(bone);
        var moving = new RigAnimation(Guid.NewGuid(), rig, 2,
            [new(offset, [new(0, new Vector2(0, 0)), new(2, new Vector2(30, 10))])]);
        var doc = Project(StaticMotion(32), new(moving.Id, "Assets/Move.nvanim", RigResources.Write(moving)));
        var actor = new RigInstance(rig) { AnimationId = still, Loop = true };
        var player = new RigPlayback(doc, actor);
        Assert.Equal(32, player.Evaluate(actor, -1).Values[key].Scalar);
        Assert.Equal(32, player.Evaluate(actor, 10).Values[key].Scalar);
        var layered = actor with { PoseId = still, AnimationId = moving.Id };
        var result = new RigPlayback(doc, layered).Evaluate(layered, 3);
        Assert.Equal(32, result.Values[key].Scalar);
        Assert.Equal(new Vector2(15, 5), result.Values[offset].Vector);
        Assert.Throws<InvalidDataException>(() => RigResources.Get<RigPose>(doc, moving.Id));
    }

    [Fact]
    public void LoopingBlendTreeWithOnlyStaticMotionsHasFiniteStateTime()
    {
        var input = new RigParameter(Guid.NewGuid(), "Weight", RigParameterKind.Float, .5);
        var other = new RigAnimation(Guid.NewGuid(), rig, 0, [new(RigChannels.Rotation(bone), [new(0, 80)])]);
        var state = new RigState(Guid.NewGuid(), "Rest", Guid.Empty)
        {
            Loop = true,
            BlendTree = new(RigBlendMode.Simple1D, [new(still), new(other.Id) { Threshold = 1 }]) { ParameterX = input.Id }
        };
        var controller = new RigAnimator(Guid.NewGuid(), rig, 4,
            [new(Guid.NewGuid(), "Body", state.Id, [state], [])]) { Parameters = [input] };
        var doc = Project(StaticMotion(20), new(other.Id, "Assets/Other.nvanim", RigResources.Write(other)),
            new(controller.Id, "Assets/Body.nvcontroller", RigResources.Write(controller)));
        var actor = new RigInstance(rig) { AnimationId = controller.Id, Loop = true };
        var frame = new RigPlayback(doc, actor).Evaluate(actor, 3);
        Assert.Equal(0, Assert.Single(frame.Layers).NormalizedTime);
        Assert.Equal(50, frame.Values[RigChannels.Rotation(bone)].Scalar);
    }

    [Fact]
    public void StaticBlendChildrenAffectPoseButDoNotAccelerateATimedCycle()
    {
        var input = new RigParameter(Guid.NewGuid(), "Weight", RigParameterKind.Float, .5);
        var key = RigChannels.Rotation(bone);
        var moving = new RigAnimation(Guid.NewGuid(), rig, 2, [new(key, [new(0, 0), new(2, 100)])]);
        var state = new RigState(Guid.NewGuid(), "Move", Guid.Empty)
        {
            Loop = true,
            BlendTree = new(RigBlendMode.Simple1D, [new(still), new(moving.Id) { Threshold = 1 }]) { ParameterX = input.Id }
        };
        var controller = new RigAnimator(Guid.NewGuid(), rig, 4,
            [new(Guid.NewGuid(), "Body", state.Id, [state], [])]) { Parameters = [input] };
        var doc = Project(StaticMotion(20), new(moving.Id, "Assets/Move.nvanim", RigResources.Write(moving)),
            new(controller.Id, "Assets/Body.nvcontroller", RigResources.Write(controller)));
        var actor = new RigInstance(rig) { AnimationId = controller.Id };
        var frame = new RigPlayback(doc, actor).Evaluate(actor, 1);
        Assert.Equal(.5, Assert.Single(frame.Layers).NormalizedTime);
        Assert.Equal(35, frame.Values[key].Scalar);
    }

    [Fact]
    public void AStaticSourceHasNoCycleToWaitForOnNormalizedTransitions()
    {
        var start = new RigState(Guid.NewGuid(), "Rest", still) { Loop = true };
        var next = new RigAnimation(Guid.NewGuid(), rig, 0, [new(RigChannels.Rotation(bone), [new(0, 80)])]);
        var end = new RigState(Guid.NewGuid(), "Turn", next.Id);
        var edge = new RigTransition(start.Id, end.Id, 0, .5) { ExitTime = 1, NormalizedFade = true };
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Body", start.Id, [start, end], [edge])
        {
            Mode = RigLayerMode.Conditional
        };
        var controller = new RigAnimator(Guid.NewGuid(), rig, 4, [layer]);
        var doc = Project(StaticMotion(20), new(next.Id, "Assets/Turn.nvanim", RigResources.Write(next)),
            new(controller.Id, "Assets/Body.nvcontroller", RigResources.Write(controller)));
        var actor = new RigInstance(rig) { AnimationId = controller.Id };
        var frame = new RigPlayback(doc, actor).Evaluate(actor, 0);
        Assert.Equal(end.Id, Assert.Single(frame.Layers).Path.Single());
        Assert.Equal(0, frame.Layers[0].NormalizedTime);
        Assert.Equal(80, frame.Values[RigChannels.Rotation(bone)].Scalar);
    }
}
