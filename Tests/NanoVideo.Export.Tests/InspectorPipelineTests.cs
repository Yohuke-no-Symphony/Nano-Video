using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class InspectorPipelineTests
{
    private const string SOURCE = """
        using System;
        using System.Collections.Generic;
        using System.IO;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [Serializable]
        public sealed class Part
        {
            [Input("speed", "Speed", 1)]
            public double Speed { get; set; }
        }

        [AddComponentMenu("Motion/Integrate"), SimulationRate(4)]
        public sealed class Integrate : IStatefulComponent, IComponentPreparation
        {
            private double x;

            [Input("reverse", "Reverse", false)]
            public bool Reverse { get; set; }
            [Input("parts", "Parts")]
            public List<Part> Parts { get; set; } = [];
            [Input("weights", "Weights")]
            public float[] Weights { get; set; } = [];
            [Output("distance", "Distance")]
            public double Distance { get; private set; }

            public IDisposable Prepare(ComponentPreparationContext context)
            {
                Debug.Log("prepare");
                return new MemoryStream();
            }

            public void Initialize(FrameContext frame, ComponentInputs inputs) => x = 0;
            public void Advance(FrameContext frame, ComponentInputs inputs, double dt)
            {
                if (inputs.Resources is not MemoryStream)
                {
                    throw new InvalidOperationException("Missing resources");
                }
                x += (Reverse ? -1 : 1) * Parts[0].Speed * Weights[0] * dt;
            }

            public byte[] CaptureState() => BitConverter.GetBytes(x);
            public void RestoreState(ReadOnlySpan<byte> state) => x = BitConverter.ToDouble(state);
            public void Evaluate(FrameContext frame, ComponentInputs inputs) => Distance = x;
        }
        """;

    [Fact]
    public async Task EditingListAndFlagsRecomputesFixedStepsWithoutRestartingPreparedResources()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-replay-");
        try
        {
            var script = new ScriptAsset(Guid.NewGuid(), "Code", "Integrate", SOURCE, []) { Path = "Assets/Motion.cs" };
            var schema = ProjectScripts.Compile([script]).Components[script.Id];
            var list = schema.Inputs.Single(item => item.Id == "parts");
            var reverse = schema.Inputs.Single(item => item.Id == "reverse");
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var initial = new ScriptComponent(Guid.NewGuid(), script.Id)
            {
                Fields = new() { Lists = new() { ["parts"] = [first, second] } },
                Series = new() { ["weights"] = [1] },
                Parameters = new() { [$"parts/{second:N}/speed"] = .5 },
                Curves = [new($"parts/{first:N}/speed", [new(0, 1), new(1, 3)])]
            };
            var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 2) { Shape = new(), Components = [initial] };
            var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Replay", 32, 24, new(24))
            {
                Scripts = [script], Sequence = new() { Tracks = [track] }
            });
            using var preview = await FramePipeline.LoadAsync(file, default, true);
            var logs = new List<ScriptLog>();
            preview.ScriptLogged += logs.Add;
            async Task<double> Sample(FramePipeline pipeline, ProjectDocument current, int index = 24)
            {
                await pipeline.EvaluatePreviewAsync(new(index, current.FrameRate), default, null);
                return pipeline.PropertyInputs(current).Latest!.Read(initial.Id, "distance")!.Value.Scalar;
            }
            Assert.Equal(2.25, await Sample(preview, file.Document));
            var edited = file.Document with
            {
                Sequence = ComponentEdits.Change(file.Document.Sequence, clip.Id, initial.Id, source =>
                {
                    var moved = ComponentValues.Move(source, list, second, 0);
                    var next = ComponentValues.Set(moved, reverse, new("Boolean", "true"));
                    return next with { Series = new() { ["weights"] = [2] } };
                })
            };
            Assert.True(preview.TryUpdateVisuals(edited));
            Assert.Equal(-1, await Sample(preview, edited));
            Assert.Equal(-.5, await Sample(preview, edited, 12));
            Assert.Equal(-1, await Sample(preview, edited));
            Assert.True(preview.TryUpdateVisuals(file.Document));
            Assert.Equal(2.25, await Sample(preview, file.Document));
            Assert.Single(logs, log => log.Message == "prepare");

            using var export = await FramePipeline.LoadAsync(file with { Document = edited }, default, true);
            export.ScriptLogged += logs.Add;
            await export.EvaluateAsync(new(60, new(60)), default);
            Assert.Equal(-1, export.PropertyInputs(edited).Latest!.Read(initial.Id, "distance")!.Value.Scalar);
            Assert.Equal(2, logs.Count(log => log.Message == "prepare"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
