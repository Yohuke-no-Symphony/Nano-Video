using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Tests;

public sealed class RigConditionalMotionTests
{
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();
    private readonly Guid root = Guid.NewGuid();
    private readonly Guid hand = Guid.NewGuid();
    private readonly Guid eye = Guid.NewGuid();
    private readonly Guid ik = Guid.NewGuid();
    private readonly RigParameter trigger = new(Guid.NewGuid(), "Hit", RigParameterKind.Trigger);
    private readonly RigParameter speed = new(Guid.NewGuid(), "Speed", RigParameterKind.Float);
    private readonly RigParameter mode = new(Guid.NewGuid(), "Mode", RigParameterKind.Int);
    private readonly RigParameter active = new(Guid.NewGuid(), "Active", RigParameterKind.Bool);
    private readonly List<ProjectResource> resources = [];

    private RigInstance Instance => new(rig) { AnimationId = controller };

    private RigState State(double angle, params AnimationCurve[] curves)
    {
        var motion = new RigAnimation(Guid.NewGuid(), rig, 2, [new(RigChannels.Rotation(root), [new(0, angle)]), .. curves]);
        resources.Add(new(motion.Id, $"Assets/{motion.Id}.nvanim", RigResources.Write(motion)));
        return new(Guid.NewGuid(), "State", motion.Id);
    }

    private RigPlayback Build(params RigAnimationLayer[] layers)
    {
        var asset = new RigAsset(rig, 200, 200)
        {
            Bones = [new(root, "Upper", default, 10), new(hand, "Hand", new(10, 0), 10) { ParentId = root }],
            Slots = [new(eye, "Eye", Guid.NewGuid(), RigMesh.Grid(root, default, new(10, 10))) { Alternatives = [Guid.NewGuid()] }],
            Constraints = [new(ik, "IK", hand, new(20, 0)) { Weight = 0 }]
        };
        var animator = new RigAnimator(controller, rig, 5, layers) { Parameters = [trigger, speed, mode, active] };
        var document = new ProjectDocument("Player", 200, 200, new(10))
        {
            Resources =
            [
                new(rig, "Assets/Actor.nvrig", JsonSerializer.Serialize(asset)),
                new(controller, "Assets/Stage.nvcontroller", RigResources.Write(animator)),
                .. resources
            ]
        };
        return new(document, Instance);
    }

    private static RigAnimationLayer Layer(RigState[] states, params RigTransition[] edges) =>
        new(Guid.NewGuid(), "Layer", states[0].Id, states, edges) { Mode = RigLayerMode.Conditional };

    [Fact]
    public async Task PulseAndScriptWritesReplayAtAuthoredTicksWhenScrubbingAndLooping()
    {
        var a = State(0);
        var b = State(100);
        var c = State(-80);
        var edge = new RigTransition(a.Id, b.Id, 0, .5)
        {
            Id = Guid.NewGuid(),
            ExitTime = .5, NormalizedFade = true, Linear = true, Offset = .2,
            Conditions = [new(trigger.Id, RigComparison.True), new(active.Id, RigComparison.True),
                new(speed.Id, RigComparison.Greater, .2), new(mode.Id, RigComparison.Equal, 2)]
        };
        var player = Build(Layer([a, b, c], edge, edge with { Id = Guid.NewGuid(), To = c.Id },
            new(b.Id, c.Id, 0) { Conditions = [new(trigger.Id, RigComparison.True)] }));
        var actor = Instance with
        {
            Loop = true,
            Parameters =
            [
                new(mode.Id, RigParameterSource.Constant, 2),
                new(speed.Id, RigParameterSource.Curve) { Keys = [new(0, 0), new(1, .5)] }
            ]
        };
        var count = 0;
        ValueTask<RigParameterInput> Input(double time, CancellationToken token)
        {
            count++;
            var writes = time switch
            {
                .1 => new RigParameterWrite[] { new(default, default, "active", RigParameterKind.Bool, 1) },
                .2 => [new(default, trigger.Id, null, RigParameterKind.Trigger, 1)],
                _ => []
            };
            return ValueTask.FromResult(new RigParameterInput(new Dictionary<Guid, double>(), writes));
        }
        using var session = player.CreateSession(actor, Input);
        var later = await session.EvaluateAsync(4.7);
        Assert.Equal(b.Id, later.Layers[0].Path.Single());
        var replay = await session.EvaluateAsync(1.5);
        Assert.Equal(53, count);
        Assert.Equal(edge.Id, replay.Layers[0].TransitionId);
        Assert.Equal(.5, replay.Layers[0].TransitionWeight, 8);
        Assert.Equal(.35, replay.Layers[0].NormalizedTime, 8);
        Assert.Equal(50, replay.Values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(0, replay.Parameters[trigger.Id]);
        Assert.Equal(1, (await session.EvaluateAsync(.8)).Parameters[trigger.Id]);
        Assert.Equal(a.Id, (await session.EvaluateAsync(6.5)).Layers[0].Path.Single());
        Assert.Equal(50, (await session.EvaluateAsync(1.5)).Values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(a.Id, player.Evaluate(actor, 4).Layers[0].Path.Single());
    }

    [Fact]
    public void MultiLevelEntryExitAndAnyStateHonorDescendantConstraintsAndNestedOrdering()
    {
        var a = State(0);
        var b = State(10);
        var c = State(20);
        var d = State(30);
        var nested = new RigState(Guid.NewGuid(), "Inner", Guid.Empty)
        {
            SubMachine = new(b.Id, [b, c], [new(c.Id, Guid.Empty, 0) { ExitTime = .5 }])
        };
        var outer = new RigState(Guid.NewGuid(), "Outer", Guid.Empty)
        {
            SubMachine = new(nested.Id, [nested], [new(nested.Id, Guid.Empty, 0)])
        };
        var enter = new RigTransition(a.Id, outer.Id, 0) { DestinationStateId = c.Id };
        var leave = new RigTransition(outer.Id, d.Id, 0);
        var any = new RigTransition(Guid.Empty, outer.Id, 0)
        {
            DestinationStateId = b.Id, Conditions = [new(active.Id, RigComparison.True)]
        };
        var player = Build(Layer([a, outer, d], any, enter, leave));
        Assert.Equal([outer.Id, nested.Id, c.Id], player.Evaluate(Instance, .9).Layers[0].Path);
        Assert.Equal([d.Id], player.Evaluate(Instance, 1).Layers[0].Path);
        var changed = Instance with
        {
            Parameters = [new(active.Id, RigParameterSource.Curve) { Keys = [new(.6, 1)] }]
        };
        Assert.Equal([outer.Id, nested.Id, b.Id], player.Evaluate(changed, 1).Layers[0].Path);
        var direct = Build(Layer([a, outer, d], enter, leave with { SourceStateId = c.Id }));
        Assert.Equal([d.Id], direct.Evaluate(Instance, .1).Layers[0].Path);
    }

    [Fact]
    public void InterruptionBlendsFromVisiblePoseAndHonorsExplicitPriority()
    {
        var a = State(0);
        var b = State(80);
        var c = State(140);
        var high = new RigTransition(a.Id, c.Id, 0, 1)
        {
            Id = Guid.NewGuid(), Conditions = [new(active.Id, RigComparison.True)], Linear = true
        };
        var begin = new RigTransition(a.Id, b.Id, 0, 2)
        {
            Id = Guid.NewGuid(), Interruption = RigInterruption.Source, OrderedInterruption = true, Linear = true
        };
        var actor = Instance with { Parameters = [new(active.Id, RigParameterSource.Curve) { Keys = [new(1, 1)] }] };
        var player = Build(Layer([a, b, c], high, begin));
        Assert.Equal(40, player.Evaluate(actor, 1).Values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(90, player.Evaluate(actor, 1.5).Values[RigChannels.Rotation(root)].Scalar, 8);
        var ordered = Build(Layer([a, b, c], begin, high));
        Assert.Equal(60, ordered.Evaluate(actor, 1.5).Values[RigChannels.Rotation(root)].Scalar, 8);
    }

    [Fact]
    public void MaskPropagatesToDescendantsAndSingleChannelsOverrideBoneSlotAndIkWeights()
    {
        var mask = new RigMask(Guid.NewGuid(), rig)
        {
            Bones = new() { [root] = .5 }, Slots = new() { [eye] = .8 }, Constraints = new() { [ik] = .4 },
            Channels = new() { [RigChannels.Rotation(root)] = .2, [RigChannels.Image(eye)] = 0 }
        };
        resources.Add(new(mask.Id, "Assets/Mask.nvasset", RigResources.Write(mask)));
        var a = State(100, new(RigChannels.Rotation(hand), [new(0, 40)]),
            new(RigChannels.Opacity(eye), [new(0, 0)]), new(RigChannels.Image(eye), [new(0, 1)]),
            new(RigChannels.Weight(ik), [new(0, 1)]));
        var player = Build(Layer([a]) with { MaskId = mask.Id, Weight = .5 });
        var values = player.Evaluate(Instance, 1).Values;
        Assert.Equal(10, values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(10, values[RigChannels.Rotation(hand)].Scalar, 8);
        Assert.Equal(.6, values[RigChannels.Opacity(eye)].Scalar, 8);
        Assert.Equal(0, values[RigChannels.Image(eye)].Scalar);
        Assert.Equal(.2, values[RigChannels.Weight(ik)].Scalar, 8);
    }

    [Fact]
    public void NestedTreesMixAcrossAngleWrapAndPreserveSparseChannelsAndDiscreteImages()
    {
        var image = RigChannels.Image(eye);
        var a = State(170, new(image, [new(0, 0)]), new(RigChannels.Opacity(eye), [new(0, 0)]));
        var b = State(-170, new AnimationCurve(image, [new(0, 1)]));
        var tree = new RigBlendTree(RigBlendMode.Simple1D,
            [new(a.AnimationId), new(b.AnimationId) { Threshold = 1 }]) { ParameterX = speed.Id };
        var state = new RigState(Guid.NewGuid(), "Mix", Guid.Empty)
        {
            BlendTree = new(RigBlendMode.Direct, [new(Guid.Empty) { BlendTree = tree, ParameterId = mode.Id }])
        };
        var player = Build(Layer([state]));
        var actor = Instance with
        {
            Parameters = [new(mode.Id, RigParameterSource.Constant, 1), new(speed.Id, RigParameterSource.Constant, .5)]
        };
        var result = player.Evaluate(actor, .5);
        Assert.Equal(180, result.Values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(1, result.Values[image].Scalar);
        Assert.Equal(.5, result.Values[RigChannels.Opacity(eye)].Scalar, 8);
        Assert.Equal(.5, result.Layers[0].MotionWeights[a.AnimationId], 8);
        Assert.Equal(.5, result.Layers[0].MotionWeights[b.AnimationId], 8);
        var further = actor with { Parameters = [actor.Parameters[0], actor.Parameters[1] with { Value = .75 }] };
        Assert.Equal(-175, player.Evaluate(further, .6).Joints[root].Rotation, 8);
    }

    [Fact]
    public void PhaseSyncUsesWeightedCycleTimeAndUnsyncedChildrenKeepTheirOwnSpeeds()
    {
        var position = RigChannels.Position(root);
        var still = State(0);
        var action = State(0, new AnimationCurve(position,
            [new(0, new Vector2(0, 0)), new(2, new Vector2(20, 0))]));
        var tree = new RigBlendTree(RigBlendMode.Simple1D,
            [new(still.AnimationId), new(action.AnimationId) { Threshold = 1, Speed = 2, Offset = .1 }])
        {
            ParameterX = speed.Id
        };
        var state = new RigState(Guid.NewGuid(), "Mix", Guid.Empty) { BlendTree = tree };
        var actor = Instance with { Parameters = [new(speed.Id, RigParameterSource.Constant, .5)] };
        var synced = Build(Layer([state])).Evaluate(actor, .75);
        var free = Build(Layer([state with { BlendTree = tree with { SyncPhase = false } }])).Evaluate(actor, .75);
        Assert.Equal(5.5, synced.Values[position].X, 8);
        Assert.Equal(8, free.Values[position].X, 8);
    }

    [Fact]
    public void SelfTransitionTakesOneRisingEdgeAndLoopTicksDoNotDriftAfterSeeking()
    {
        var state = State(0);
        var edge = new RigTransition(state.Id, state.Id, 0)
        {
            CanTransitionToSelf = true,
            Conditions = [new(trigger.Id, RigComparison.True)]
        };
        var actor = Instance with
        {
            Loop = true,
            Parameters = [new(trigger.Id, RigParameterSource.Curve) { Keys = [new(.3, 1)] }]
        };
        using var session = Build(Layer([state], edge)).CreateSession(actor);
        Assert.Equal(0, session.Evaluate(105.3).Layers[0].NormalizedTime, 8);
        Assert.Equal(.3, session.Evaluate(.9).Layers[0].NormalizedTime, 8);
        Assert.Equal(.3, session.Evaluate(105.9).Layers[0].NormalizedTime, 8);
        Assert.Equal(.1, session.Evaluate(105.2).Layers[0].NormalizedTime, 8);
    }

    [Fact]
    public void RootExitFreezesTheMixedPoseWhenTheBlendParameterChangesLater()
    {
        var left = State(20);
        var right = State(60);
        var tree = new RigBlendTree(RigBlendMode.Simple1D, [new(left.AnimationId), new(right.AnimationId) { Threshold = 1 }])
        {
            ParameterX = speed.Id
        };
        var state = new RigState(Guid.NewGuid(), "State", Guid.Empty) { BlendTree = tree };
        var player = Build(Layer([state], new RigTransition(state.Id, Guid.Empty, 0) { ExitTime = .25 }));
        var actor = Instance with { Parameters = [new(speed.Id, RigParameterSource.Curve) { Keys = [new(0, 0), new(1, 1)] }] };
        var frozen = player.Evaluate(actor, 2);
        Assert.True(frozen.Layers[0].Exited);
        Assert.Equal(40, frozen.Values[RigChannels.Rotation(root)].Scalar, 8);
        Assert.Equal(1, frozen.Parameters[speed.Id]);
    }

    [Theory]
    [InlineData(RigBlendMode.FreeformCartesian2D)]
    [InlineData(RigBlendMode.SimpleDirectional2D)]
    [InlineData(RigBlendMode.FreeformDirectional2D)]
    public void DirectionalTreesInterpolateOnAxisAndNormalize(RigBlendMode kind)
    {
        var tree = new RigBlendTree(kind, [new(Guid.NewGuid()), new(Guid.NewGuid()) { Position = new(1, 0) }])
        {
            ParameterX = speed.Id, ParameterY = mode.Id
        };
        var weights = RigBlendWeights.Evaluate(tree, new Dictionary<Guid, double> { [speed.Id] = .25 });
        Assert.Equal(.75, weights[0], 8);
        Assert.Equal(.25, weights[1], 8);
    }
}
