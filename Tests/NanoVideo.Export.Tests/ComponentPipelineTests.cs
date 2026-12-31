using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ComponentPipelineTests
{
    private const string PULSE = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [ComponentMenu("Motion/Pulse")]
        public sealed class Pulse
        {
            [Input("energy", "Energy")]
            public double Energy { get; set; }

            [Input("gain", "Gain", 1)]
            public double Gain { get; set; }

            [Output("level", "Level")]
            public double Level { get; private set; }

            [Output("clock", "Time")]
            public double Time { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Debug.Log(inputs.InstanceId);
                Level = Energy * Gain;
                Time = frame.ClipSeconds;
            }
        }
        """;

    private static ProjectDocument Document()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", PULSE, []) { Path = "Assets/Motion/Pulse.cs" };
        var clock = new MusicController(Guid.NewGuid(), "Beats") { Beats = BeatMap.Manual(120, 0, 2) };
        var owner = Guid.NewGuid();
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Parameters = new() { ["gain"] = .8 },
            Objects = new() { ["owner"] = owner },
            Music = new()
            {
                ["energy"] = new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = clock.Id, Output = "Pulse"
                }
            }
        };
        var clip = new Clip(owner, "Title", ClipKind.Shape, .25, 1.5)
        {
            Shape = new() { Fill = 0xFFFF0000 },
            Transform = new() { Opacity = .25 },
            Components = [component],
            Drivers = new()
            {
                ["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "level" }],
                ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Add) { ControllerId = component.Id, Output = "clock" }]
            }
        };
        return new("Pulse", 48, 32, new(60))
        {
            Scripts = [script],
            Sequence = new()
            {
                Controllers = [clock],
                Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] }]
            }
        };
    }

    [Fact]
    public async Task BeatDisplayDoesNotRequireAVisualComponentEvaluation()
    {
        var folder = Directory.CreateTempSubdirectory("nv-beat-display-");
        try
        {
            var path = Path.Combine(folder.FullName, "clock.json");
            File.WriteAllText(path, """
                {"duration":4,"bpm":120,"beatsPerBar":4,"bars":2,"offset":0,"tracks":[{"name":"Clock","notes":[]}]}
                """);
            var score = FixtureMedia.Import(folder.FullName, path);
            var clip = new Clip(Guid.NewGuid(), "Clock", ClipKind.Midi, 0, 2) { AssetId = score.Id };
            var track = new Track(Guid.NewGuid(), "Clock", TrackKind.Standard) { Clips = [clip] };
            var source = Document();
            var document = source with
            {
                Assets = [score], Sequence = source.Sequence with { Tracks = [.. source.Sequence.Tracks, track] }
            };
            using var pipeline = await FramePipeline.LoadAsync(new(Path.Combine(folder.FullName, "Test.nvproj"),
                document), default, true);
            Assert.Equal(120, pipeline.BeatAt(.5)!.Bpm);
            Assert.Null(pipeline.PropertyInputs(document).LatestEvaluation);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task ComponentWorkerReadsEachInstancesBlackboardByIdAndName()
    {
        var directory = Directory.CreateTempSubdirectory("nv-board-worker-");
        try
        {
            var variable = new TimelineVariable(Guid.NewGuid(), "Label", BlackboardKind.String, new() { Text = "Source" });
            var source = Document();
            var code = PULSE.Replace("Debug.Log(inputs.InstanceId);", $$"""
                if (frame.Blackboard.TryGetString("Label", out var name) &&
                    frame.Blackboard.TryGetString(new System.Guid("{{variable.Id}}"), out var value) && name == value)
                {
                    Debug.Log(name);
                }
                """);
            source = source with
            {
                Scripts = [source.Scripts[0] with { Source = code }],
                Sequence = source.Sequence with { Blackboard = new() { Variables = [variable] } }
            };
            var file = ProjectCreationService.Create(directory.FullName, source);
            var first = new Clip(Guid.NewGuid(), "A", ClipKind.Composition, 0, 1)
            {
                CompositionId = file.Document.TimelineId,
                BlackboardInputs = new() { [variable.Id] = new() { Text = "Override" } }
            };
            var second = first with { Id = Guid.NewGuid(), Start = 1, BlackboardInputs = [] };
            var parent = TimelineFiles.Create(file.Document, "Parent") with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Scenes", TrackKind.Standard) { Clips = [first, second] }] }
            };
            using var renderer = await FramePipeline.LoadAsync(file with { Document = parent }, default, true);
            var logs = new List<ScriptLog>();
            renderer.ScriptLogged += logs.Add;
            foreach (var index in new[] { 30, 90, 30 })
            {
                await renderer.EvaluateAsync(new(index, parent.FrameRate), default);
            }
            Assert.Equal(["Override", "Source", "Override"], logs.Select(log => log.Message));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task TwoClipsSharingOneCompiledTimelineKeepIndependentLogLocations()
    {
        var directory = Directory.CreateTempSubdirectory("nv-nested-component-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, Document());
            var id = file.Document.TimelineId;
            var first = new Clip(Guid.NewGuid(), "A", ClipKind.Composition, 0, 1) { CompositionId = id };
            var second = first with { Id = Guid.NewGuid(), Name = "B", Start = 1 };
            var parent = TimelineFiles.Create(file.Document, "Parent") with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Scenes", TrackKind.Standard) { Clips = [first, second] }] }
            };
            using var renderer = await FramePipeline.LoadAsync(file with { Document = parent }, default, true);
            var logs = new List<ScriptLog>();
            renderer.ScriptLogged += logs.Add;
            foreach (var index in new[] { 30, 90, 30 })
            {
                await renderer.EvaluateAsync(new(index, parent.FrameRate), default);
            }
            Assert.Equal(new[] { first.Id, second.Id, first.Id }.Select(clip => clip.ToString("N")),
                logs.Select(log => log.InstancePath));
            Assert.All(logs, log => Assert.Equal(id, log.TimelineId));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task NestedPreviewSnapshotsKeepSimultaneousInstanceClocksWithoutRunningTheComponentAgain()
    {
        var directory = Directory.CreateTempSubdirectory("nv-instance-results-");
        try
        {
            var file = ProjectCreationService.Create(directory.FullName, Document());
            var layer = file.Document.Sequence.Tracks[0].Clips[0];
            var inner = new Clip(Guid.NewGuid(), "Card", ClipKind.Composition, 0, 1.5)
            {
                CompositionId = file.Document.TimelineId
            };
            var middle = TimelineFiles.Create(file.Document, "Middle") with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Nested", TrackKind.Standard) { Clips = [inner] }] }
            };
            var a = new Clip(Guid.NewGuid(), "A", ClipKind.Composition, 0, 1) { CompositionId = middle.TimelineId };
            var b = a with { Id = Guid.NewGuid(), Name = "B", SourceIn = .25 };
            var parent = TimelineFiles.Create(middle, "Parent") with
            {
                Sequence = new()
                {
                    Tracks =
                    [
                        new(Guid.NewGuid(), "First", TrackKind.Standard) { Clips = [a] },
                        new(Guid.NewGuid(), "Second", TrackKind.Standard) { Clips = [b] }
                    ]
                }
            };
            using var renderer = await FramePipeline.LoadAsync(file with { Document = parent }, default, true);
            var logs = new List<ScriptLog>();
            renderer.ScriptLogged += logs.Add;
            var rotation = new CompositionAddress(new(layer.Id, "Rotation"), inner.Id);
            var opacity = new CompositionAddress(new(layer.Id, "Opacity"), inner.Id);
            PropertyResult? Read(Clip instance, CompositionAddress address, double at = .5) =>
                renderer.InstanceResult(parent.Sequence, at, instance.Id, address);
            Assert.Null(Read(a, rotation));
            await renderer.EvaluatePreviewAsync(new(30, parent.FrameRate), default, null);
            Assert.True(renderer.HasPropertyResults);
            var saved = Read(a, rotation);
            Assert.Equal(.25, saved!.Value.Scalar, 8);
            Assert.Equal(.5, Read(b, rotation)!.Value.Scalar, 8);
            Assert.Equal(.8, Read(a, opacity)!.Value.Scalar, 8);
            Assert.Equal(0, Read(b, opacity)!.Value.Scalar, 8);
            Assert.Null(Read(a, new(rotation.Target, Guid.NewGuid())));
            Assert.Null(Read(a, rotation, .25));
            Assert.Null(renderer.InstanceResult(parent.Sequence with { }, .5, a.Id, rotation));
            Assert.Same(saved, Read(a, rotation));
            Assert.Equal(2, logs.Count);
            await renderer.EvaluatePreviewAsync(new(15, parent.FrameRate), default, null);
            Assert.Null(Read(a, rotation));
            Assert.Equal(0, Read(a, rotation, .25)!.Value.Scalar, 8);
            Assert.Equal(.25, Read(b, rotation, .25)!.Value.Scalar, 8);
            Assert.Equal(.25, saved.Value.Scalar, 8);
            Assert.True(renderer.TryUpdateVisuals(parent));
            Assert.Null(Read(b, rotation, .25));
            await renderer.EvaluatePreviewAsync(new(30, parent.FrameRate), default, null);
            Assert.Equal(.5, Read(b, rotation)!.Value.Scalar, 8);
            Assert.Equal(6, logs.Count);
            for (var index = 30; index <= 30 + FramePipeline.PREVIEW_LEAD; index++)
            {
                using var buffered = await renderer.RecordPreviewAsync(new(index, parent.FrameRate), default, null);
            }
            // A second hit on the prefetched last frame must retain the displayed first frame and both of its instances.
            using var repeated = await renderer.RecordPreviewAsync(new(30 + FramePipeline.PREVIEW_LEAD, parent.FrameRate),
                default, null);
            Assert.Equal(.25, Read(a, rotation)!.Value.Scalar, 8);
            Assert.Equal(.5, Read(b, rotation)!.Value.Scalar, 8);
            Assert.True(renderer.TryUpdateVisuals(parent));
            Assert.Null(Read(a, rotation));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task TrustedComponentRunsOncePerFrameAndPublishesValuesWithoutInspectorExecution()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-pipeline-");
        try
        {
            var file = ProjectCreationService.Create(root.FullName, Document());
            file = ProjectStore.Open(file.Path);
            var project = file.Document;
            var clip = project.Sequence.Tracks[0].Clips[0];
            var component = clip.Components.Single();
            await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(file, default));
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            List<ScriptLog> logs = [];
            pipeline.ScriptLogged += logs.Add;
            Assert.False(pipeline.SupportsConcurrentFrames);
            async Task<SKColor> Sample(long frame)
            {
                var render = await pipeline.EvaluateAsync(new(frame, project.FrameRate), default);
                using var pixels = new SKBitmap(48, 32);
                using var canvas = new SKCanvas(pixels);
                render(canvas);
                return pixels.GetPixel(24, 16);
            }

            var bright = await Sample(30);
            var log = Assert.Single(logs);
            Assert.Equal(project.TimelineId, log.TimelineId);
            Assert.Equal(component.Id, log.ComponentId);
            Assert.Equal(clip.Id, log.ObjectId);
            Assert.Equal(component.ScriptId, log.ScriptId);
            Assert.Equal(30, log.FrameIndex);
            Assert.True(log.Line > 0);
            var inputs = pipeline.PropertyInputs(project);
            var trace = Assert.IsType<ComponentFrame>(inputs.LatestEvaluation);
            Assert.Equal(30L, trace.FrameIndex);
            Assert.Equal(log.WorkerProcessId, trace.WorkerProcessId);
            Assert.NotNull(trace.Compilation);
            Assert.Equal(log.Compilation, trace.Compilation);
            Assert.Equal(.8, trace.Input(component.Id, "gain")!.Value.Scalar, 8);
            Assert.Equal(.8, trace.Read(component.Id, "level")!.Value.Scalar, 8);
            Assert.Null(trace.Error);
            Assert.Equal(.8, inputs.At(.5).Transform(clip.Id).Opacity, 8);
            Assert.Equal(.25, inputs.At(.5).Transform(clip.Id).Rotation, 8);
            Assert.Single(logs);
            var dark = await Sample(21);
            Assert.True(bright.Red > dark.Red + 100);
            Assert.Equal(bright, await Sample(30));
            Assert.Equal(dark, await Sample(21));
            Assert.Equal(4, logs.Count);
            for (var index = 30; index <= 30 + FramePipeline.PREVIEW_LEAD; index++)
            {
                using var buffered = await pipeline.RecordPreviewAsync(new(index, project.FrameRate), default, null);
            }
            var original = Assert.IsType<ComponentFrame>(inputs.EvaluationAt(31d / 60));
            using var repeated = await pipeline.RecordPreviewAsync(new(31, project.FrameRate), default, null);
            var replacement = Assert.IsType<ComponentFrame>(inputs.LatestEvaluation);
            Assert.NotSame(original, replacement);
            Assert.Equal(30, inputs.EvaluationAt(.5)!.FrameIndex);
            Assert.Equal(.25, inputs.At(.5).Transform(clip.Id).Rotation, 8);
            for (var i = 1; i <= 2; i++)
            {
                using var next = await pipeline.RecordPreviewAsync(new(30 + FramePipeline.PREVIEW_LEAD + i, project.FrameRate),
                    default, null);
            }
            Assert.Null(inputs.EvaluationAt(.5));
            Assert.Same(replacement, inputs.EvaluationAt(31d / 60));
            Assert.Equal(8 + FramePipeline.PREVIEW_LEAD, logs.Count);
            var baked = await pipeline.BakeAsync(new(clip.Id, "Opacity"), clip.Start, .2, .3, 60, default);
            Assert.Equal(.8, baked.Tracks[0].Clips[0].Bakes["Opacity"].Single().Evaluate(.25).X, 8);
            var paused = TimelineProperties.ChangeClip(project.Sequence, clip.Id, c =>
                c with { Components = [component with { Enabled = false }] });
            using var disabled = await FramePipeline.LoadAsync(file with { Document = project with { Sequence = paused } }, default, true);
            await disabled.EvaluateAsync(new(30, project.FrameRate), default);
            Assert.Equal(.25, disabled.PropertyInputs(project with { Sequence = paused }).At(.5).Transform(clip.Id).Opacity);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task FailedFrameRetainsItsInputsAndSourceLocationWithoutPublishingPartialOutputs()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-fault-");
        try
        {
            var project = Document();
            var script = project.Scripts[0];
            var source = script.Source.Replace("Level = Energy * Gain;",
                "if (frame.FrameIndex == 30) { throw new System.Exception(\"failed evaluation\"); } Level = Energy * Gain;");
            var file = ProjectCreationService.Create(root.FullName, project with { Scripts = [script with { Source = source }] });
            var id = file.Document.Sequence.Tracks[0].Clips[0].Components.Single().Id;
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            await pipeline.EvaluateAsync(new(27, project.FrameRate), default);
            var input = pipeline.PropertyInputs(file.Document);
            Assert.NotNull(input.Latest);
            var logs = new List<ScriptLog>();
            pipeline.ScriptLogged += logs.Add;
            await Assert.ThrowsAsync<InvalidDataException>(() => pipeline.EvaluateAsync(new(30, project.FrameRate), default));
            Assert.Null(input.Latest);
            var failure = Assert.IsType<ComponentFrame>(input.LatestEvaluation);
            Assert.Equal(.8, failure.Input(id, "gain")!.Value.Scalar);
            Assert.Null(failure.Read(id, "level"));
            Assert.Equal(30, failure.FrameIndex);
            Assert.Equal(script.Id, failure.Error!.ScriptId);
            Assert.Equal(id, failure.Error.ComponentId);
            Assert.True(failure.Error.Line > 0);
            Assert.Equal(failure.Error.Line, Assert.Single(logs, log => log.Level == "Error").Line);
            await pipeline.EvaluateAsync(new(31, project.FrameRate), default);
            Assert.Equal(31, input.Latest!.FrameIndex);
            Assert.Null(input.Latest.Error);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void ComponentReferencesSurviveSplitAndPasteAndProtectTheScript()
    {
        var project = Document();
        var sequence = project.Sequence;
        var track = sequence.Tracks.Single();
        var original = track.Clips.Single();
        var source = original.Components.Single();
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Delete(project, source.ScriptId));
        var split = TimelineEdit.Split(sequence, original.Id, 1);
        var later = split.Tracks[0].Clips[1];
        var pasted = TimelineEdit.Paste(sequence, [(track.Id, track.Clips)], [], 2).Tracks[0].Clips[1];
        foreach (var copy in new[] { later, pasted })
        {
            var component = Assert.Single(copy.Components);
            Assert.NotEqual(source.Id, component.Id);
            Assert.Equal(source.ScriptId, component.ScriptId);
            Assert.Equal(component.Id, copy.Drivers["Opacity"][0].ControllerId);
            Assert.Equal(copy.Id, component.Objects["owner"]);
            Assert.Equal(source.Music["energy"].ControllerId, component.Music["energy"].ControllerId);
            Assert.NotSame(source.Music, component.Music);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositionCopiesRetainInternalBindingsAndOnlyShareCodeOnRequest(bool linked)
    {
        var document = TimelineFiles.Prepare(new("example.nvproj", Document())).Document;
        var original = document.Sequence.Tracks[0].Clips[0].Components[0];
        var copy = TimelineFiles.Create(document, "Copy", document.TimelineId, linked: linked);
        var clip = copy.Sequence.Tracks[0].Clips[0];
        var component = clip.Components.Single();
        Assert.Equal(linked, original.ScriptId == component.ScriptId);
        Assert.NotEqual(original.Id, component.Id);
        Assert.Equal(component.Id, clip.Drivers["Opacity"][0].ControllerId);
        Assert.Equal(copy.Sequence.Controllers.Single().Id, component.Music["energy"].ControllerId);
        Assert.NotEqual(document.Sequence.Controllers.Single().Id, component.Music["energy"].ControllerId);
        Assert.Equal(clip.Id, component.Objects["owner"]);
        Assert.Contains(copy.Scripts, s => s.Id == component.ScriptId);
    }
}
