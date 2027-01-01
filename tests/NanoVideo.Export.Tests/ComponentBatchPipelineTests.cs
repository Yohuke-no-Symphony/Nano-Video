using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class ComponentBatchPipelineTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-batch-pipeline-");

    private static ScriptAsset Source(string name, string declaration = "") =>
        new(Guid.NewGuid(), "Code", name, $$"""
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/{{name}}")]
            {{declaration}}
            public sealed class {{name}}
            {
                [Input("gain", "Gain", 1)]
                public double Gain { get; set; }
                [Output("value", "Value")]
                public double Value { get; private set; }
                [Output("source", "Source")]
                public double Source { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    if (Gain == 13)
                    {
                        throw new System.InvalidOperationException("invalid gain");
                    }
                    if (Gain == 14)
                    {
                        Debug.Log(inputs.InstancePath);
                    }
                    Value = Gain + frame.ClipSeconds;
                    Source = frame.ClipSourceSeconds;
                }
            }
            """, []) { Path = $"Assets/{name}.cs" };

    private static ScriptComponent Instance(ScriptAsset script, double gain = 1) =>
        new(Guid.NewGuid(), script.Id) { Parameters = new() { ["gain"] = gain } };

    private static Track Layer(double start, params ScriptComponent[] components) =>
        new(Guid.NewGuid(), "Track", TrackKind.Standard)
        {
            Clips =
            [
                new(Guid.NewGuid(), "Layer", ClipKind.Shape, start, 2)
                {
                    Shape = new(), Components = components
                }
            ]
        };

    private ProjectFile Create(ScriptAsset[] scripts, params Track[] tracks) =>
        ProjectCreationService.Create(directory.FullName, new ProjectDocument("Batch", 48, 32, new(60))
        {
            Scripts = scripts, Sequence = new() { Tracks = tracks }
        });

    [Fact]
    public async Task AdjacentTrackAndClipInstancesShareOneRequestPerSourceFrame()
    {
        var amount = Source("Amount");
        var speed = Source("Speed");
        var tracks = Enumerable.Range(0, 3).Select(index =>
            Layer(index / 8d, Instance(amount, index + 3), Instance(speed, index + 6)) with
            {
                Components = [Instance(amount, index)]
            }).ToArray();
        var file = Create([amount, speed], tracks);
        await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(file, default));
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var properties = pipeline.PropertyInputs(file.Document);
        await pipeline.EvaluateAsync(new(30, file.Document.FrameRate), default);
        Assert.Equal(1, pipeline.ComponentRequestCount);
        var frame = Assert.IsType<ComponentFrame>(properties.Latest);
        Assert.Equal(30, frame.FrameIndex);
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var clip = Assert.Single(track.Clips);
            var host = Assert.Single(track.Components);
            Assert.Equal(track.Id, frame.Inputs(host.Id)!.ObjectId);
            Assert.Equal(i + .5, frame.Read(host.Id, "value")!.Value.Scalar);
            foreach (var component in clip.Components)
            {
                var saved = component.Parameters["gain"].Scalar;
                Assert.Equal(clip.Id, frame.Inputs(component.Id)!.ObjectId);
                Assert.Equal(saved, frame.Input(component.Id, "gain")!.Value.Scalar);
                Assert.Equal(saved + .5 - clip.Start.TotalSeconds, frame.Read(component.Id, "value")!.Value.Scalar);
                Assert.Equal(clip.SourceTime(.5).TotalSeconds, frame.Read(component.Id, "source")!.Value.Scalar);
            }
        }
        using var recorded = await pipeline.RecordPreviewAsync(new(31, file.Document.FrameRate), default, null);
        Assert.Equal(2, pipeline.ComponentRequestCount);
        var next = Assert.IsType<ComponentFrame>(properties.Latest);
        Assert.Equal(31, next.FrameIndex);
        Assert.Equal(frame.WorkerProcessId, next.WorkerProcessId);
        Assert.Equal(6 + 31d / 60, next.Read(tracks[0].Clips[0].Components[1].Id, "value")!.Value.Scalar, 10);
    }

    [Fact]
    public async Task DependenciesInactiveInstancesCurvesAndSimulationSplitAdjacentGroups()
    {
        var plain = Source("Plain");
        var dependent = Source("Dependent", "[RequireComponent(typeof(Plain))]");
        var state = new ScriptAsset(Guid.NewGuid(), "Code", "Accumulator", """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/Accumulator"), SimulationRate(4)]
            public sealed class Accumulator : IStatefulComponent
            {
                [Input("gain", "Gain", 1)] public double Gain { get; set; }
                [Output("value", "Value")] public double Value { get; private set; }
                private double sum;

                public void Initialize(FrameContext frame, ComponentInputs inputs) => sum = 0;
                public void Advance(FrameContext frame, ComponentInputs inputs, double dt) => sum += Gain * dt;
                public byte[] CaptureState() => BitConverter.GetBytes(sum);
                public void RestoreState(ReadOnlySpan<byte> state) => sum = BitConverter.ToDouble(state);
                public void Evaluate(FrameContext frame, ComponentInputs inputs) => Value = sum;
            }
            """, []) { Path = "Assets/Accumulator.cs" };
        var curve = Instance(plain) with { Curves = [new("gain", [new(0, 3), new(1, 5)])] };
        var simulation = Instance(state, 8);
        var disabled = Instance(plain, 13) with { Enabled = false };
        var track = Layer(0, Instance(plain), Instance(plain), Instance(dependent),
            Instance(plain), Instance(plain), curve, Instance(plain), Instance(plain),
            simulation, Instance(plain), Instance(plain), disabled, Instance(plain), Instance(plain));
        var file = Create([plain, dependent, state], track);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        await pipeline.EvaluateAsync(new(30, file.Document.FrameRate), default);
        // Expect one request per ordinary input segment and one each for dependencies, curves and simulation. Disabled instances issue none.
        Assert.Equal(8, pipeline.ComponentRequestCount);
        var trace = Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(file.Document).Latest);
        Assert.Equal(4.5, trace.Read(curve.Id, "value")!.Value.Scalar, 10);
        Assert.Equal(4, trace.Read(simulation.Id, "value")!.Value.Scalar);
        Assert.Contains(disabled.Id, trace.Inactive);
        Assert.Null(trace.Inputs(disabled.Id));
        await pipeline.EvaluateAsync(new(15, file.Document.FrameRate), default);
        var previous = Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(file.Document).Latest);
        Assert.Equal(2, previous.Read(simulation.Id, "value")!.Value.Scalar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureRetainsTraceAndLogsOnlyForTheExecutedPrefix(bool malformedTail)
    {
        var first = Source("Prefix");
        var failing = Source("Failing");
        var prefix = Instance(first, 2);
        var error = Instance(failing, 13);
        var skipped = Instance(first, 14);
        if (malformedTail)
        {
            // Report the earlier script error first even if later inputs no longer match the new declaration.
            skipped = skipped with { Parameters = new() { ["gain"] = new PropertyValue(1, 2) } };
        }
        var track = Layer(0, prefix, error, skipped);
        var file = Create([first, failing], track);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var logs = new List<ScriptLog>();
        pipeline.ScriptLogged += logs.Add;
        var thrown = await Assert.ThrowsAsync<InvalidDataException>(() =>
            pipeline.EvaluateAsync(new(30, file.Document.FrameRate), default));
        Assert.Contains("Timing/Failing", thrown.Message);
        Assert.Equal(1, pipeline.ComponentRequestCount);
        var properties = pipeline.PropertyInputs(file.Document);
        Assert.Null(properties.Latest);
        var trace = Assert.IsType<ComponentFrame>(properties.LatestEvaluation);
        Assert.Equal(2.5, trace.Read(prefix.Id, "value")!.Value.Scalar);
        Assert.Equal(13, trace.Input(error.Id, "gain")!.Value.Scalar);
        Assert.Null(trace.Inputs(skipped.Id));
        var log = Assert.Single(logs);
        Assert.Equal("Error", log.Level);
        Assert.Equal(failing.Id, log.ScriptId);
        Assert.Equal(error.Id, log.ComponentId);
        Assert.Equal(track.Clips[0].Id, log.ObjectId);
        Assert.Equal(file.Document.TimelineId, log.TimelineId);
        Assert.Equal(30, log.FrameIndex);
        Assert.Equal(failing.Path, trace.Error!.FilePath);
        Assert.Equal(log.Line, trace.Error.Line);
        Assert.Equal(log.ComponentId, trace.Error.ComponentId);
        Assert.Equal(log.WorkerProcessId, trace.WorkerProcessId);
    }

    [Fact]
    public async Task SharedChildTimelinePassesEachInstancePathToItsOwnBatchedCallsAndLogs()
    {
        var script = Source("Locate");
        var logged = Instance(script, 14);
        var file = Create([script], Layer(0, Instance(script), logged));
        var id = file.Document.TimelineId;
        var first = new Clip(Guid.NewGuid(), "A", ClipKind.Composition, 0, 1) { CompositionId = id };
        var second = first with { Id = Guid.NewGuid(), Name = "B", Start = 1 };
        var parent = TimelineFiles.Create(file.Document, "Parent") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Scenes", TrackKind.Standard) { Clips = [first, second] }] }
        };
        using var pipeline = await FramePipeline.LoadAsync(file with { Document = parent }, default, true);
        var logs = new List<ScriptLog>();
        pipeline.ScriptLogged += logs.Add;
        foreach (var index in new[] { 30, 90, 30 })
        {
            await pipeline.EvaluateAsync(new(index, parent.FrameRate), default);
        }
        Assert.Equal(new[] { first.Id, second.Id, first.Id }.Select(value => value.ToString("N")),
            logs.Select(log => log.InstancePath));
        Assert.All(logs, log =>
        {
            Assert.Equal(logged.Id, log.ComponentId);
            Assert.Equal(id, log.TimelineId);
            Assert.Equal(log.InstancePath, log.Message);
        });
    }

    public void Dispose() => directory.Delete(true);
}
