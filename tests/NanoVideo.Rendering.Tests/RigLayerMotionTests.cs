using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Tests;

public sealed class RigLayerMotionTests
{
    private readonly Guid bone = Guid.NewGuid();
    private readonly Guid slot = Guid.NewGuid();
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();
    private readonly List<ProjectResource> resources = [];

    private RigState Action(params AnimationCurve[] curves)
    {
        var motion = new RigAnimation(Guid.NewGuid(), rig, 4, curves);
        resources.Add(new(motion.Id, $"Assets/{motion.Id}.nvanim", RigResources.Write(motion)));
        return new(Guid.NewGuid(), "State", motion.Id);
    }

    private RigPlayback Player(params RigAnimationLayer[] layers)
    {
        var model = new RigAsset(rig, 100, 100)
        {
            Bones = [new(bone, "Root", default, 10)],
            Slots = [new(slot, "Face", Guid.NewGuid(), RigMesh.Grid(bone, default, new(50, 50)))
            {
                Alternatives = [Guid.NewGuid(), Guid.NewGuid()]
            }]
        };
        var animator = new RigAnimator(controller, rig, 8, layers);
        var project = ProjectDocument.CreateDefault("Layering") with
        {
            Resources =
            [
                new(rig, "Assets/Actor.nvrig", JsonSerializer.Serialize(model)),
                new(controller, "Assets/Stage.nvcontroller", RigResources.Write(animator)),
                .. resources
            ]
        };
        return new(project, new(rig) { AnimationId = controller });
    }

    [Fact]
    public void CrossFadeUsesTheLowerLayerForMissingChannelsAndKeepsImageSwapsDiscrete()
    {
        var x = RigChannels.Position(bone);
        var angle = RigChannels.Rotation(bone);
        var image = RigChannels.Image(slot);
        var basis = Action(new AnimationCurve(angle, [new(0, 10)]));
        var a = Action(new(angle, [new(0, 50)]), new(image, [new(0, 0)]));
        var b = Action(new(x, [new(0, new Vector2(10, -4))]), new(image, [new(0, 2)]));
        var player = Player(new(Guid.NewGuid(), "Body", basis.Id, [basis], []),
            new(Guid.NewGuid(), "Face", a.Id, [a, b], [new(a.Id, b.Id, 2, 2)]));
        var actor = new RigInstance(rig) { AnimationId = controller };
        var middle = player.Evaluate(actor, 3);
        Assert.Equal(30, middle.Values[angle].Scalar);
        Assert.Equal(new Vector2(5, -2), middle.Values[x].Vector);
        Assert.Equal(2, middle.Values[image].Scalar);
        Assert.Equal(0, player.Evaluate(actor, 2.99).Values[image].Scalar);
        Assert.Equal(10, player.Evaluate(actor, 4).Values[angle].Scalar);
        Assert.Equal(50, player.Evaluate(actor, 2).Values[angle].Scalar);
        Assert.Equal(38, player.Evaluate(actor.With(angle, 38), 3).Values[angle].Scalar);
    }

    [Fact]
    public void TransitionClocksAreSeekableAndIndependentAcrossConcurrentClips()
    {
        var angle = RigChannels.Rotation(bone);
        var idle = Action();
        var grow = Action(new AnimationCurve(angle, [new(0, 0), new(4, 40)])) with { Offset = .5, Speed = 2, Loop = true };
        var absolute = grow with { Id = Guid.NewGuid(), SyncToSource = true };
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Motion", idle.Id, [idle, grow, absolute],
            [new(grow.Id, absolute.Id, 1), new(idle.Id, grow.Id, 2.5), new(Guid.Empty, absolute.Id, 5)]);
        var player = Player(layer);
        var actor = new RigInstance(rig) { AnimationId = controller, Loop = true };
        var samples = new (double Time, double Expected)[] { (4.5, 5), (1.9, 0), (2.5, 5), (3, 15), (5, 25), (-3, 25), (8, 0), (11, 15) };
        Parallel.ForEach(samples, sample =>
        {
            Assert.Equal(sample.Expected, player.Evaluate(actor, sample.Time).Values[angle].Scalar, 8);
        });
    }

    [Fact]
    public void TimedEdgesAtTheSameClockKeepNestedPriorityAndExactBoundaries()
    {
        var angle = RigChannels.Rotation(bone);
        var start = Action();
        var child = Action(new AnimationCurve(angle, [new(0, 15)]));
        var end = Action(new AnimationCurve(angle, [new(0, 40)]));
        var parent = new RigState(Guid.NewGuid(), "Parent", Guid.Empty)
        {
            SubMachine = new(start.Id, [start, child], [new(start.Id, child.Id, .5), new(child.Id, start.Id, 1)])
        };
        var player = Player(new RigAnimationLayer(Guid.NewGuid(), "Nested", parent.Id, [parent, end],
            [new(parent.Id, end.Id, .5), new(Guid.Empty, end.Id, 1)]));
        var actor = new RigInstance(rig) { AnimationId = controller };
        Assert.Equal(0, player.Evaluate(actor, Math.BitDecrement(.5)).Values[angle].Scalar);
        Assert.Equal(15, player.Evaluate(actor, .5).Values[angle].Scalar);
        Assert.Equal(40, player.Evaluate(actor, 1).Values[angle].Scalar);
    }

    [Fact]
    public void InMemoryActionPreviewRejectsDuplicateKeyTimes()
    {
        var binding = new RigBinding(new RigAsset(rig, 100, 100) { Bones = [new(bone, "Root", default, 10)] });
        var animation = new RigAnimation(Guid.NewGuid(), rig, 1, [new(RigChannels.Rotation(bone), [new(0, 1), new(0, 2)])]);
        var instance = new RigInstance(rig) { AnimationId = animation.Id };
        Assert.Throws<InvalidDataException>(() => new RigPlayback(binding, instance, animation, new(30)));
    }

    [Fact]
    public void InvalidTransitionsAndHiddenBadChannelsFailBeforePlayback()
    {
        var a = Action();
        var b = Action(new AnimationCurve(RigChannels.Position(Guid.NewGuid()), [new(0, new Vector2(2, 3))]));
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Base", a.Id, [a], []);
        Assert.Throws<InvalidDataException>(() => Player(layer with { Muted = true, States = [a, b] }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { InitialState = b.Id }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { Weight = -1 }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { Transitions = [new(a.Id, b.Id, 2)] }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { Transitions = [new(a.Id, a.Id, 2, 2), new(a.Id, a.Id, 3)] }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { Transitions = [new(a.Id, a.Id, 7, 2)] }));
        Assert.Throws<InvalidDataException>(() => Player(layer with { States = [a with { Speed = 0 }] }));
    }

    [Fact]
    public void MotionDocumentsCheckTheirTypeAndKeepTheOriginalIcon()
    {
        var id = Guid.NewGuid();
        var value = new RigAnimation(id, rig, 1, []);
        var legacy = new ProjectResource(id, "Assets/Idle.nvanim", JsonSerializer.Serialize(value));
        Assert.Equal(id, RigResources.Read<RigAnimation>(legacy).Id);
        var original = JsonSerializer.Serialize(DataAssetDocument.From(value, RigAnimation.TYPE_ID, "favorite"));
        var next = RigResources.Write(value with { Duration = 2 }, original);
        var data = Assert.IsType<DataAssetDocument>(DataAssetDocument.Parse(next));
        Assert.Equal(RigAnimation.TYPE_ID, data.TypeId);
        Assert.Equal("favorite", data.Icon);
        Assert.Equal(2, data.Read<RigAnimation>().Duration);
        var wrong = JsonSerializer.Serialize(data with { TypeId = RigAnimator.TYPE_ID });
        Assert.Throws<InvalidDataException>(() => RigResources.Read<RigAnimation>(legacy with { Source = wrong }));
        Assert.Throws<InvalidDataException>(() => RigResources.Read<RigAnimation>(legacy with { Source = next, Id = Guid.NewGuid() }));
    }
}
