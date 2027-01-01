using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class StatefulComponentPipelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-script-replay-");

    private const string INTEGRATOR = """
        using System;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [AddComponentMenu("Motion/Velocity")]
        [SimulationRate(4)]
        public sealed class Velocity : IStatefulComponent
        {
            [Input("speed", "Speed", 2)]
            public double Speed { get; set; }

            [Output("distance", "Distance")]
            public double Distance { get; private set; }

            private double x;

            public void Initialize(FrameContext frame, ComponentInputs inputs) => x = 0;

            public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
            {
                if (frame.FrameRate.Numerator != 4 || deltaSeconds != .25 || Speed != inputs.Parameters["speed"].Scalar)
                {
                    throw new InvalidOperationException("Incorrect step inputs");
                }
                x += Speed * deltaSeconds;
            }

            public byte[] CaptureState() => BitConverter.GetBytes(x);
            public void RestoreState(ReadOnlySpan<byte> state) => x = BitConverter.ToDouble(state);
            public void Evaluate(FrameContext frame, ComponentInputs inputs) => Distance = x;
        }
        """;

    private ProjectFile Create(string source = INTEGRATOR)
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Velocity", source, []) { Path = "Assets/Velocity.cs" };
        var speed = new AnimationCurve("speed", [new(0, 0), new(2, 2)]);
        var component = new ScriptComponent(Guid.NewGuid(), script.Id) { Curves = [speed] };
        var clip = new Clip(Guid.NewGuid(), "Moving", ClipKind.Shape, .5, 2)
        {
            Shape = new(), Components = [component],
            Drivers = new()
            {
                ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = component.Id, Output = "distance"
                }]
            }
        };
        var document = new ProjectDocument("Velocity", 32, 32, new(24))
        {
            Scripts = [script],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        return ProjectCreationService.Create(root.FullName, document);
    }

    private static async Task<double> At(FramePipeline pipeline, ProjectDocument project, long frame, int rate = 24)
    {
        await pipeline.EvaluateAsync(new(frame, new(rate)), default);
        var properties = pipeline.PropertyInputs(project);
        var clip = project.Sequence.Tracks[0].Clips[0];
        var trace = Assert.IsType<ComponentFrame>(properties.Latest);
        return trace.Read(clip.Components[0].Id, "distance")!.Value.Scalar;
    }

    [Fact]
    public async Task TimelineTrimSelectionAndIndependentSamplingPreserveTheSameFixedSteps()
    {
        var file = Create();
        var original = file.Document;
        var clip = original.Sequence.Tracks[0].Clips[0];
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var expected = (.25 + .5 + .75 + 1) / 4;
        for (var frame = 12; frame < 36; frame++)
        {
            await At(pipeline, original, frame);
        }
        Assert.Equal(expected, await At(pipeline, original, 36), 9);
        Assert.Equal(.25 / 4, await At(pipeline, original, 18), 9);
        Assert.Equal(expected, await At(pipeline, original, 90, 60), 9);
        var trimmed = original with { Sequence = TimelineEdit.Resize(original.Sequence, clip.Id, 1.25, 1.25) };
        Assert.Equal(.75, trimmed.Sequence.Tracks[0].Clips[0].LocalOffset.TotalSeconds);
        using var edited = await FramePipeline.LoadAsync(file with { Document = trimmed }, default, true);
        Assert.Equal(expected, await At(edited, trimmed, 36), 9);
        foreach (var reset in new[] { false, true })
        {
            var selected = original with { Range = new(1.25, 2.25, reset) };
            using var part = await FramePipeline.LoadAsync(file with { Document = selected }, default, true);
            Assert.Equal(reset ? .25 : expected, await At(part, selected, 6), 9);
        }
    }

    [Fact]
    public async Task SameFrameAfterAnEarlierCurveEditCannotUseAnOldCheckpoint()
    {
        var file = Create();
        var project = file.Document;
        var clip = project.Sequence.Tracks[0].Clips[0];
        var component = clip.Components[0];
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var initial = await At(pipeline, project, 36);
        var edited = project with
        {
            Sequence = ComponentEdits.Change(project.Sequence, clip.Id, component.Id, current =>
                current with { Curves = [new("speed", [new(0, 4), new(2, 4)])] })
        };
        Assert.True(pipeline.TryUpdateVisuals(edited));
        Assert.Equal(4, await At(pipeline, edited, 36), 9);
        Assert.True(pipeline.TryUpdateVisuals(project));
        Assert.Equal(initial, await At(pipeline, project, 36), 9);
    }

    [Fact]
    public async Task NestedClipsSharingBothChildPipelinesKeepIndependentStateWhenSeeking()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var file = Create(INTEGRATOR.Replace("=> x = 0;", $$"""
            {
                Debug.Log("initialize");
                x = inputs.InstancePath!.StartsWith("{{second:N}}/", StringComparison.Ordinal) ? 100 : 0;
            }
            """));
        var clip = file.Document.Sequence.Tracks[0].Clips[0];
        var inner = new Clip(Guid.NewGuid(), "Inner", ClipKind.Composition, 0, 2.5) { CompositionId = file.Document.TimelineId };
        var middle = TimelineFiles.Create(file.Document, "Middle") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Nested", TrackKind.Standard) { Clips = [inner] }] }
        };
        var a = new Clip(first, "A", ClipKind.Composition, 0, 2) { CompositionId = middle.TimelineId };
        var b = a with { Id = second, Name = "B", SourceIn = .25 };
        var outer = TimelineFiles.Create(middle, "Outer") with
        {
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [a] },
                    new(Guid.NewGuid(), "B", TrackKind.Standard) { Clips = [b] }
                ]
            }
        };
        using var renderer = await FramePipeline.LoadAsync(file with { Document = outer }, default, true);
        var logs = new List<ScriptLog>();
        renderer.ScriptLogged += logs.Add;
        var rotation = new CompositionAddress(new(clip.Id, "Rotation"), inner.Id);
        async Task Verify(int index, double expectedA, double expectedB)
        {
            await renderer.EvaluatePreviewAsync(new(index, outer.FrameRate), default, null);
            Assert.Equal(expectedA, renderer.InstanceResult(outer.Sequence, index / 24d, first, rotation)!.Value.Scalar, 9);
            Assert.Equal(expectedB, renderer.InstanceResult(outer.Sequence, index / 24d, second, rotation)!.Value.Scalar, 9);
        }
        await Verify(12, 0, 100.0625);
        await Verify(36, .625, 100.9375);
        await Verify(18, .0625, 100.1875);
        await Verify(36, .625, 100.9375);
        var paths = logs.Where(log => log.Message == "initialize").Select(log => log.InstancePath).ToArray();
        Assert.Equal(2, paths.Length);
        Assert.Contains($"{first:N}/{inner.Id:N}", paths);
        Assert.Contains($"{second:N}/{inner.Id:N}", paths);
    }

    [Fact]
    public async Task DisablingSkipsTheWorkerAndEnablingReplaysFromTheTimelineOrigin()
    {
        var file = Create();
        var clip = file.Document.Sequence.Tracks[0].Clips[0];
        var component = clip.Components[0];
        var sequence = file.Document.Sequence;
        var rules = new ScriptComponentRules(NanoVideo.Scripting.ProjectScripts.Compile(file.Document.Scripts).Components.Values);
        var disabled = file.Document with { Sequence = rules.Enable(sequence, clip.Id, component.Id, false) };
        using (var original = await FramePipeline.LoadAsync(file, default, true))
        {
            Assert.Equal(.625, await At(original, file.Document, 36), 9);
        }
        using (var suspended = await FramePipeline.LoadAsync(file with { Document = disabled }, default, true))
        {
            await suspended.EvaluateAsync(new(36, disabled.FrameRate), default);
            var trace = Assert.IsType<ComponentFrame>(suspended.PropertyInputs(disabled).Latest);
            Assert.Contains(component.Id, trace.Inactive);
            Assert.Null(trace.WorkerProcessId);
            Assert.Null(trace.Read(component.Id, "distance"));
        }
        var resumed = disabled with { Sequence = rules.Enable(disabled.Sequence, clip.Id, component.Id, true) };
        using var enabled = await FramePipeline.LoadAsync(file with { Document = resumed }, default, true);
        Assert.Equal(.625, await At(enabled, resumed, 36), 9);
    }

    public void Dispose() => root.Delete(true);
}
