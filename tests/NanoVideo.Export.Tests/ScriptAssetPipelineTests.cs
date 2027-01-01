using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class ScriptAssetPipelineTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-script-assets-");

    private const string SOURCE = """
        using System;
        using System.IO;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [AddComponentMenu("Tools/Lookup")]
        [SimulationRate(4)]
        public sealed class Lookup : IStatefulComponent, IComponentPreparation
        {
            [Input("data", "Data")]
            public Guid Data { get; set; }

            [Output("result", "Result")]
            public double Result { get; private set; }

            private double sum;

            public IDisposable Prepare(ComponentPreparationContext context)
            {
                var content = context.AssetDatabase.ReadAllBytes(context.Objects["data"]);
                return new MemoryStream(content, false);
            }

            public void Initialize(FrameContext frame, ComponentInputs inputs)
            {
                frame.PingObject(Data);
                sum = frame.AssetDatabase.GetFileSize(Data);
            }

            public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
            {
                frame.PingObject(Data);
                sum += frame.AssetDatabase.GetFileSize(Data);
            }

            public byte[] CaptureState() => BitConverter.GetBytes(sum);
            public void RestoreState(ReadOnlySpan<byte> state) => sum = BitConverter.ToDouble(state);

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Result = sum + ((MemoryStream)inputs.Resources).Length;
                if (frame.FrameIndex >= 12)
                {
                    frame.PingObject(Data);
                    frame.PingObject(frame.AssetDatabase.AssetPathToGUID("Assets/table.hlsli"));
                }
            }
        }
        """;

    [Fact]
    public async Task PreparationSimulationAndFrameShareOneSnapshotAndOnlyPresentedPreviewPings()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Lookup", SOURCE, []) { Path = "Assets/Lookup.cs" };
        var table = new ProjectResource(Guid.NewGuid(), "Assets/table.hlsli", "abc");
        var component = new ScriptComponent(Guid.NewGuid(), script.Id) { Objects = new() { ["data"] = table.Id } };
        var clip = new Clip(Guid.NewGuid(), "Moving", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Components = [component]
        };
        var document = new ProjectDocument("Lookup", 32, 32, new(24))
        {
            Scripts = [script], Resources = [table],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(root.FullName, document);
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var pings = new List<Guid>();
        pipeline.AssetPingRequested += pings.Add;
        await pipeline.EvaluatePreviewAsync(new(6, document.FrameRate), default, null);
        Assert.Empty(pings);
        await pipeline.EvaluateExportAsync(new(24, document.FrameRate), false, default);
        Assert.Empty(pings);
        await pipeline.EvaluatePreviewAsync(new(12, document.FrameRate), default, null);
        Assert.Equal(table.Id, Assert.Single(pings));
        var results = Assert.IsType<ComponentFrame>(pipeline.PropertyInputs(file.Document).Latest);
        Assert.Equal(12d, results.Read(component.Id, "result")!.Value.Scalar);

        Assert.False(pipeline.TryUpdateVisuals(file.Document with
        {
            Sequence = file.Document.Sequence with { Markers = [new(Guid.NewGuid(), "Changed", 0, MarkerKind.Point)] }
        }));
        var updated = file.Document with { Resources = [table with { Source = "abcde" }] };
        Assert.False(pipeline.TryUpdateVisuals(updated));
        using var rebuilt = await FramePipeline.LoadAsync(file with { Document = updated }, default, true);
        await rebuilt.EvaluatePreviewAsync(new(12, document.FrameRate), default, null);
        var next = Assert.IsType<ComponentFrame>(rebuilt.PropertyInputs(updated).Latest);
        Assert.Equal(20d, next.Read(component.Id, "result")!.Value.Scalar);
    }

    public void Dispose() => root.Delete(true);
}
