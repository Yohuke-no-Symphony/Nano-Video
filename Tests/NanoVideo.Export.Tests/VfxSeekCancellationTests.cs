using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class VfxSeekCancellationTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-vfx-seek-");

    [Fact]
    public async Task SupersedingHistoricalSamplesStopsBeforeTheNextCallAndKeepsTheWorker()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Emission", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Timing/Emission")]
            public sealed class Emission
            {
                [Output("amount", "Amount")]
                public double Amount { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    if (frame.SourceSeconds == 0)
                    {
                        Debug.Log("history");
                    }
                    Amount = 8 + frame.SourceSeconds;
                }
            }
            """, []) { Path = "Assets/Emission.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), script.Id);
        var graph = VfxPresets.All[2];
        var rate = Subgraphs.Ports(graph).Single(p => VfxPresets.PortId(graph, p) == "VfxRate");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id)
        {
            Role = EffectRole.VisualEffect,
            Drivers = new()
            {
                [rate.Id] = [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "amount" }]
            }
        };
        var clip = new Clip(Guid.NewGuid(), "Particles", ClipKind.Empty, 0, 3)
        {
            Components = [component], Effects = [effect]
        };
        var file = ProjectCreationService.Create(directory.FullName, new ProjectDocument("Seek", 100, 60, new(30))
        {
            Scripts = [script],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "FX", TrackKind.Standard) { Clips = [clip] }] }
        });
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        using var seek = new CancellationTokenSource();
        pipeline.ScriptLogged += log =>
        {
            if (log.Message == "history")
            {
                seek.Cancel();
            }
        };
        var fps = file.Document.FrameRate;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.RecordPreviewAsync(new(60, fps), default, new(4), seek: seek.Token));
        // The requested frame and the first historical sample have both completed.
        Assert.Equal(2, pipeline.ComponentRequestCount);
        using var final = await pipeline.RecordPreviewAsync(new(3, fps), default, null);
        Assert.True(pipeline.ComponentRequestCount > 2);
        Assert.Equal(1, pipeline.ComponentWorkerStarts);
    }

    public void Dispose() => directory.Delete(true);
}
