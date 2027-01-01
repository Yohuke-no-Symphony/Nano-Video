using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using Xunit.Abstractions;

namespace NanoVideo.Export.Tests;

public sealed class RigParameterPipelineTests(ITestOutputHelper output) : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-rig-parameters-");
    private readonly Guid owner = Guid.NewGuid();
    private readonly Guid on = Guid.NewGuid();
    private readonly Guid off = Guid.NewGuid();
    private readonly Guid gain = Guid.NewGuid();
    private readonly Guid gate = Guid.NewGuid();
    private readonly Guid board = Guid.NewGuid();
    private readonly Guid hit = Guid.NewGuid();
    private readonly Guid index = Guid.NewGuid();

    private const string DRIVER = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [ComponentMenu("Motion/Step")]
        public sealed class Step
        {
            [Output("value", "Value")]
            public double Value { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Value = frame.FrameIndex == 4 ? 1 : 0;
                if (frame.FrameIndex == 4 && inputs.Objects.TryGetValue("actor", out var actor))
                {
                    inputs.Animator.For(actor).SetTrigger("Hit");
                }
                if (frame.FrameIndex == 1)
                {
                    inputs.Animator.SetTrigger("Hit");
                    inputs.Animator.ResetTrigger("Hit");
                    inputs.Animator.SetInteger("Index", 7);
                }
                if (frame.FrameIndex == 2)
                {
                    inputs.Animator.SetTrigger("Hit");
                }
            }
        }
        """;

    private ProjectFile Create(bool scripts = true, int fps = 10, double start = 0)
    {
        var rig = new RigAsset(Guid.NewGuid(), 32, 32) { Bones = [new(Guid.NewGuid(), "Root", default, 10)] };
        var motion = new RigAnimation(Guid.NewGuid(), rig.Id, 2, []);
        var edge = new RigTransition(off, on, 0)
        {
            Conditions = scripts
                ? [new(gain, RigComparison.Greater, .5), new(gate, RigComparison.True),
                    new(hit, RigComparison.True), new(index, RigComparison.Equal, 7)]
                : [new(gate, RigComparison.True)]
        };
        var layer = new RigAnimationLayer(Guid.NewGuid(), "Base", off,
            [new(off, "Off", motion.Id), new(on, "On", motion.Id)], [edge]) { Mode = RigLayerMode.Conditional };
        var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 2, [layer])
        {
            Parameters =
            [
                new(gain, "Value", RigParameterKind.Float), new(gate, "Gate", RigParameterKind.Bool),
                new(hit, "Hit", RigParameterKind.Trigger), new(index, "Index", RigParameterKind.Int)
            ]
        };
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Step", DRIVER, []) { Path = "Assets/Step.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id);
        var enabled = new RigParameterBinding(gate, RigParameterSource.Blackboard) { SourceId = board };
        var input = new RigParameterBinding(gain, RigParameterSource.Component) { SourceId = component.Id, Output = "value" };
        var instance = new RigInstance(rig.Id) { AnimationId = controller.Id, Parameters = scripts ? [enabled, input] : [enabled] };
        var clip = new Clip(owner, "Actor", ClipKind.Rig, 0, 2) { Rig = instance, Components = scripts ? [component] : [] };
        var document = new ProjectDocument("Animator", 32, 32, new(fps))
        {
            Range = new(start),
            Scripts = scripts ? [script] : [],
            Resources =
            [
                new(rig.Id, "Assets/Actor.nvrig", JsonSerializer.Serialize(rig)),
                new(motion.Id, "Assets/Act.nvanim", RigResources.Write(motion)),
                new(controller.Id, "Assets/Controller.nvcontroller", RigResources.Write(controller))
            ],
            Sequence = new()
            {
                Blackboard = new() { Variables = [new(board, "Switch", BlackboardKind.Boolean, new() { Value = 1 })] },
                Tracks = [new(Guid.NewGuid(), "Body", TrackKind.Standard) { Clips = [clip] }]
            }
        };
        return new(Path.Combine(folder.FullName, "Motion.nvproj"), document);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(25, .6)]
    public async Task ComponentPulsesAndWritesUseTheAuthoredRateAndNeverPublishHistory(int fps, double start)
    {
        var file = Create(true, fps, start);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true, animatorRate: new(10));
        async Task<RigFrame> At(int tick)
        {
            await pipeline.EvaluatePreviewAsync(new(tick, new(fps)), default, null);
            var time = start + tick / (double)fps;
            var result = pipeline.RigFrameAt(owner, time);
            Assert.NotNull(result);
            Assert.Equal(time, pipeline.PropertyInputs(file.Document).LatestEvaluation!.Time, 8);
            return result;
        }
        var late = await At(fps);
        Assert.Equal(on, Assert.Single(late.Layers).Path.Single());
        Assert.Equal(0, late.Parameters[hit]);
        Assert.Equal(7, late.Parameters[index]);
        if (start == 0)
        {
            Assert.Equal(0, (await At(1)).Parameters[hit]);
            var early = await At(3);
            Assert.Equal(off, early.Layers[0].Path.Single());
            Assert.Equal(1, early.Parameters[hit]);
            Assert.Equal(on, (await At(4)).Layers[0].Path.Single());
        }
        Assert.Equal(on, (await At(fps)).Layers[0].Path.Single());
    }

    [Theory]
    [InlineData(10.6, 1)]
    [InlineData(340, 1)]
    [InlineData(340, 2)]
    public async Task LocalOutputsDoNotEvaluateUnrelatedScriptsBeforeALateSourceInPoint(double start, double speed)
    {
        var file = LateShot(start, speed, false, false);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var rate = file.Document.FrameRate;
        await pipeline.EvaluatePreviewAsync(new(0, rate), default, null);
        var before = pipeline.ComponentRequestCount;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await pipeline.EvaluatePreviewAsync(new((long)(start * rate.Numerator), rate), default, null);
        var requests = pipeline.ComponentRequestCount - before;
        output.WriteLine($"SourceIn={start}, Speed={speed}, requests={requests}, elapsed={watch.Elapsed.TotalMilliseconds:F2} ms");
        var result = pipeline.RigFrameAt(owner, start);
        Assert.NotNull(result);
        Assert.Equal(on, result.Layers[0].Path.Single());
        Assert.Equal((start - .2) / 2, result.Layers[0].NormalizedTime, 8);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task IgnoredAnimatorWritesWarnOncePerComponentAndTargetWithoutBlockingPlaybackOrExport()
    {
        var file = Create();
        var document = file.Document;
        var script = Assert.Single(document.Scripts);
        var original = Assert.Single(document.Sequence.Tracks);
        var actor = Assert.Single(original.Clips);
        var controller = RigResources.Read<RigAnimator>(document.Resources.Single(RigResources.IsAnimator));
        var empty = controller with
        {
            Id = Guid.NewGuid(), Parameters = [], Layers = [controller.Layers[0] with { Transitions = [] }]
        };
        var shape = new Clip(Guid.NewGuid(), "Backdrop", ClipKind.Shape, 0, 2) { Shape = new() };
        var writer = actor.Components[0] with { Objects = new() { ["actor"] = shape.Id } };
        var trackWriter = new ScriptComponent(Guid.NewGuid(), script.Id) { Objects = new() { ["actor"] = shape.Id } };
        Clip Character(string name, Guid? animation) => new(Guid.NewGuid(), name, ClipKind.Rig, 0, 2)
        {
            Rig = new(controller.RigId) { AnimationId = animation }, Components = [new(Guid.NewGuid(), script.Id)]
        };
        var unbound = Character("Unbound", null);
        var noInputs = Character("No inputs", empty.Id);
        Track Row(Clip clip) => new(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };
        document = document with
        {
            Resources = [.. document.Resources, new(empty.Id, "Assets/Empty.nvcontroller", RigResources.Write(empty))],
            Sequence = document.Sequence with
            {
                Tracks = [original with { Components = [trackWriter], Clips = [actor with { Components = [writer] }] },
                    Row(shape), Row(unbound), Row(noInputs)]
            }
        };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = document }, default, true);
        List<ScriptLog> logs = [];
        pipeline.ScriptLogged += logs.Add;
        await pipeline.EvaluatePreviewAsync(new(0, new(10)), default, null);
        Assert.Empty(logs);
        foreach (var tick in new[] { 1, 2, 4, 1, 4 })
        {
            await pipeline.EvaluatePreviewAsync(new(tick, new(10)), default, null);
        }
        Assert.Equal(on, pipeline.RigFrameAt(owner, .4)!.Layers[0].Path.Single());
        await pipeline.EvaluateExportAsync(new(4, new(10)), false, default);
        Assert.Equal(5, logs.Count);
        Check(trackWriter, original.Id, original.Id, 1);
        Check(trackWriter, original.Id, shape.Id, 4);
        Check(unbound.Components[0], unbound.Id, unbound.Id, 1);
        Check(noInputs.Components[0], noInputs.Id, noInputs.Id, 1);
        Check(writer, owner, shape.Id, 4);

        void Check(ScriptComponent component, Guid source, Guid target, long tick)
        {
            var warning = Assert.Single(logs, log => log.ComponentId == component.Id && log.Message.Contains(target.ToString()));
            Assert.Equal("Warning", warning.Level);
            Assert.Equal(document.TimelineId, warning.TimelineId);
            Assert.Equal(script.Id, warning.ScriptId);
            Assert.EndsWith("Step.cs", warning.Path);
            Assert.Equal(source, warning.ObjectId);
            Assert.Equal(tick, warning.FrameIndex);
            Assert.Contains("Hit", warning.Message);
        }
    }

    [Theory]
    [InlineData("SetInteger(\"Unknown\", 7)", "Unknown")]
    [InlineData("SetBool(\"Index\", true)", "Index")]
    public async Task ActiveAnimatorStillRejectsMissingOrMistypedParameters(string command, string parameter)
    {
        var file = Create();
        var script = Assert.Single(file.Document.Scripts);
        var updated = script with { Source = DRIVER.Replace("SetInteger(\"Index\", 7)", command) };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = file.Document with { Scripts = [updated] } }, default, true);
        List<ScriptLog> logs = [];
        pipeline.ScriptLogged += logs.Add;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            pipeline.EvaluatePreviewAsync(new(1, new(10)), default, null));
        Assert.Contains(parameter, error.Message);
        Assert.DoesNotContain(logs, log => log.Level == "Warning");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ExternalOutputsAndBoundWritersStillReplayBeforeTheClipStarts(bool foreignOutput, bool foreignWriter)
    {
        var file = LateShot(1, 1, foreignOutput, foreignWriter);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        await pipeline.EvaluatePreviewAsync(new(10, file.Document.FrameRate), default, null);
        var result = pipeline.RigFrameAt(owner, 1);
        Assert.NotNull(result);
        Assert.Equal(on, result.Layers[0].Path.Single());
        Assert.Equal(.3, result.Layers[0].NormalizedTime, 8);
    }

    private ProjectFile LateShot(double start, double speed, bool foreignOutput, bool foreignWriter)
    {
        var file = Create();
        var document = file.Document;
        var track = document.Sequence.Tracks[0];
        var original = track.Clips[0];
        var component = new ScriptComponent(Guid.NewGuid(), document.Scripts[0].Id)
        {
            Objects = foreignWriter ? new() { ["actor"] = owner } : []
        };
        var earlier = new Clip(Guid.NewGuid(), "Earlier", ClipKind.Shape, 0, start) { Shape = new(), Components = [component] };
        var bindings = original.Rig!.Parameters;
        var curve = new RigParameterBinding(hit, RigParameterSource.Curve) { Keys = [new(.2, 1), new(.3, 0)] };
        var actor = original with
        {
            Start = start, SourceIn = start, Speed = speed,
            Rig = original.Rig with
            {
                Parameters = [bindings[0], foreignOutput ? bindings[1] with { SourceId = component.Id } : bindings[1],
                    .. foreignWriter ? Array.Empty<RigParameterBinding>() : [curve]]
            }
        };
        var resource = document.Resources.Single(RigResources.IsAnimator);
        var controller = RigResources.Read<RigAnimator>(resource);
        var layer = controller.Layers[0];
        var edge = layer.Transitions[0] with
        {
            Conditions = [new(gate, RigComparison.True), new(hit, RigComparison.True),
                .. foreignOutput ? new RigCondition[] { new(gain, RigComparison.Greater, .5) } : []]
        };
        controller = controller with { Duration = 350, Layers = [layer with { Transitions = [edge] }] };
        return file with
        {
            Document = document with
            {
                Resources = [.. document.Resources.Where(r => r.Id != resource.Id), resource with { Source = RigResources.Write(controller) }],
                Sequence = document.Sequence with { Tracks = [track with { Clips = [earlier, actor] }] }
            }
        };
    }

    [Fact]
    public async Task RightSideOfASplitReplaysTheTrimmedComponentsBeforeItsInPoint()
    {
        var file = Create();
        var split = TimelineEdit.Split(file.Document.Sequence, owner, .8);
        var right = split.Tracks[0].Clips[1];
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = file.Document with { Sequence = split } },
            default, true);
        await pipeline.EvaluatePreviewAsync(new(12, new(10)), default, null);
        var result = pipeline.RigFrameAt(right.Id, 1.2);
        Assert.NotNull(result);
        Assert.Equal(on, result.Layers[0].Path.Single());
        Assert.Equal(7, result.Parameters[index]);
    }

    [Fact]
    public async Task NestedBlackboardPulseReplaysFromItsOwnParentAndCannotLeakBetweenInstances()
    {
        var file = Create(false);
        var variable = new TimelineVariable(board, "Gate", BlackboardKind.Number, new() { Value = 0 });
        var child = new TimelineDocument(Guid.NewGuid(), "Child", "", 32, 32, new(10))
        {
            Sequence = file.Document.Sequence with { Blackboard = new() { Variables = [variable] } }
        };
        var sub = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 0, 2) { CompositionId = child.Id };
        var control = variable with { Id = Guid.NewGuid() };
        var overlay = new TimelineDocument(Guid.NewGuid(), "Overlay", "", 32, 32, new(10))
        {
            Sequence = new()
            {
                Blackboard = new()
                {
                    Variables = [control],
                    Bindings = [new(control.Id, new(new(sub.Id, TimelineBlackboard.Key(board))))]
                },
                Tracks = [new(Guid.NewGuid(), "Nested", TrackKind.Standard) { Clips = [sub] }]
            }
        };
        var pulse = new Clip(Guid.NewGuid(), "Pulse", ClipKind.Composition, 0, 2)
        {
            CompositionId = overlay.Id,
            Curves = [new(TimelineBlackboard.Key(control.Id), [new(0, 0) { Interpolation = InterpolationKind.Step },
                new(.2, 1) { Interpolation = InterpolationKind.Step }, new(.3, 0)])]
        };
        var idle = pulse with { Id = Guid.NewGuid(), Curves = [] };
        var main = new TimelineDocument(Guid.NewGuid(), "Main", "", 32, 32, new(10))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Enabled", TrackKind.Standard) { Clips = [pulse] },
                    new(Guid.NewGuid(), "Idle", TrackKind.Standard) { Clips = [idle] }]
            }
        };
        var document = file.Document with
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, overlay, child], Sequence = main.Sequence
        };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = document }, default);
        await pipeline.EvaluatePreviewAsync(new(13, main.FrameRate), default, null);
        Assert.Equal(on, pipeline.RigFrameAt(owner, 1.3, pulse.Id, sub.Id)!.Layers[0].Path.Single());
        Assert.Equal(off, pipeline.RigFrameAt(owner, 1.3, idle.Id, sub.Id)!.Layers[0].Path.Single());
        await pipeline.EvaluatePreviewAsync(new(1, main.FrameRate), default, null);
        Assert.Equal(off, pipeline.RigFrameAt(owner, .1, pulse.Id, sub.Id)!.Layers[0].Path.Single());
    }

    [Fact]
    public async Task ChangingABlackboardValueDropsThePreviousRevisionsCheckpoints()
    {
        var file = Create(false);
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        await pipeline.EvaluatePreviewAsync(new(15, new(10)), default, null);
        Assert.Equal(on, pipeline.RigFrameAt(owner, 1.5)!.Layers[0].Path.Single());
        var sequence = file.Document.Sequence;
        var variables = sequence.Blackboard.Variables;
        var next = sequence.Blackboard with { Variables = [variables[0] with { DefaultValue = new() { Value = 0 } }] };
        Assert.True(pipeline.TryUpdateVisuals(file.Document with { Sequence = sequence with { Blackboard = next } }));
        Assert.Null(pipeline.RigFrameAt(owner, 1.5));
        await pipeline.EvaluatePreviewAsync(new(15, new(10)), default, null);
        Assert.Equal(off, pipeline.RigFrameAt(owner, 1.5)!.Layers[0].Path.Single());
    }

    public void Dispose() => folder.Delete(true);
}
