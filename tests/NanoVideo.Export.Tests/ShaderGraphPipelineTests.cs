using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class ShaderGraphPipelineTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LinkedShaderGraphUsesTheActiveTextureOverrideAndPreservesDefaultsWhenInherited(bool inherit)
    {
        var directory = Directory.CreateTempSubdirectory("nv-shader-textures-");
        try
        {
            ProjectAsset Image(string label, SKColor color)
            {
                var path = Path.Combine(directory.FullName, label + ".png");
                using var bitmap = new SKBitmap(2, 2);
                bitmap.Erase(color);
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, data.ToArray());
                return new(Guid.NewGuid(), AssetKind.Image, path);
            }
            var red = Image("Default", SKColors.Red);
            var green = Image("Override", SKColors.Lime);
            var graph = ShaderGraphs.Create("Texture");
            var property = ShaderGraphs.Property("Tint", "Texture2D", 10, 20) with { AssetId = red.Id };
            var previous = graph.Graph.Nodes.Single(n => n.Kind == "ShaderTexture");
            graph = graph with
            {
                Graph = new(graph.Graph.Nodes.Select(n => n == previous ? property : n).ToArray(),
                    graph.Graph.Connections.Select(edge => edge.From == previous.Id
                        ? edge with { From = property.Id, Output = "value" } : edge).ToArray())
            };
            var material = new MaterialAsset(Guid.NewGuid(), graph.Id);
            var binding = new MaterialInstance(material.Id);
            if (!inherit)
            {
                binding.SetTexture(ShaderGraphs.UniformName(property), green.Id);
            }
            var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1)
            {
                Shape = new() { Fill = 0xFF0000FF },
                Effects = [new(Guid.NewGuid(), Guid.Empty) { Role = EffectRole.MaterialEffect, Material = binding }]
            };
            var doc = new ProjectDocument("Linked", 16, 16, new(4))
            {
                Assets = [red, green], Graphs = [graph],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
                Resources = [new(material.Id, "Assets/Linked.nvmat", JsonSerializer.Serialize(material))]
            };
            var file = FixtureMedia.Create(directory.FullName, doc);
            File.Delete(FixtureMedia.Resolve(file, inherit ? green : red));
            using var frozen = await VersionExport.FreezeDesignAsync(file, default);
            Assert.Equal(inherit ? red.Id : green.Id, Assert.Single(frozen.File.Document.Assets).Id);
            File.Delete(FixtureMedia.Resolve(file, inherit ? red : green));
            using var pipeline = await FramePipeline.LoadAsync(frozen.File, default, true);
            var actual = Pixel(await pipeline.EvaluateAsync(new(0, doc.FrameRate), default));
            Assert.Equal(inherit ? SKColors.Red : SKColors.Lime, actual);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExtractedHistoryIncludesItsFunctionInSavedAndFrozenVersions(bool linked)
    {
        var directory = Directory.CreateTempSubdirectory("nv-shader-version-");
        try
        {
            var doc = Document(linked);
            var graph = doc.Graphs.Single();
            var function = graph.Graph.Nodes.Single(n => n.Kind == "ShaderFunction");
            var script = new ScriptAsset(Guid.NewGuid(), "Shader", "Helper", function.Source, [])
            {
                Path = "Assets/Helper.hlsl"
            };
            var external = ShaderGraphs.Function(function with { ScriptId = script.Id }, script.Source, "Trail");
            var inputs = external.Ports.Where(port => !port.IsOutput)
                .Select(port => ShaderGraphs.Port(true, port.Id, port.Type, 0, 0)).ToArray();
            var output = ShaderGraphs.Port(false, "Color", "Vector4", 540, 20);
            var helper = new GraphAsset(Guid.NewGuid(), "Trail", new([.. inputs, external, output],
            [
                .. inputs.Select(input => new Connection(input.Id, "value", external.Id, input.Label)),
                new(external.Id, "value", output.Id, "value")
            ])) { Kind = GraphKind.ShaderSubgraph };
            var call = Subgraphs.Instance(helper, 200, 200);
            graph = graph with
            {
                Graph = new(graph.Graph.Nodes.Select(node => node == function ? call : node).ToArray(),
                    graph.Graph.Connections.Select(edge => edge.To == function.Id
                        ? edge with { To = call.Id, Input = inputs.Single(n => n.Label == edge.Input).Id.ToString("N") }
                        : edge.From == function.Id ? edge with { From = call.Id, Output = output.Id.ToString("N") } : edge).ToArray())
            };
            doc = doc with { Scripts = [script], Graphs = [graph, helper] };
            var clip = doc.Sequence.Tracks.Single().Clips.Single();
            var plan = LayerEffectBuilder.Extract(doc, clip.Id, EffectGraphs.Create(GraphKind.Filter, "Wrapper"),
                LayerEffectSelection.From(clip));
            var wrapped = plan.Apply(true);
            Assert.True(ProjectReferences.UsesGraph(wrapped, graph.Id));
            Assert.Contains(helper.Id, ResourceReferences.Dependencies(wrapped, graph.Id));
            Assert.Contains(script.Id, ResourceReferences.Dependencies(wrapped, helper.Id));
            var file = ProjectCreationService.Create(directory.FullName, wrapped);
            var versions = new ProjectVersions(file);
            var saved = await versions.SaveAsync("Snapshot");
            using var reopened = await versions.OpenAsync(saved.Id);
            using var frozen = await VersionExport.FreezeDesignAsync(file, default);
            foreach (var snapshot in new[] { reopened.File, frozen.File })
            {
                Assert.Contains(snapshot.Document.Graphs, g => g.Id == graph.Id);
                Assert.Contains(snapshot.Document.Graphs, g => g.Id == helper.Id);
                Assert.Contains(snapshot.Document.Scripts, s => s.Id == script.Id);
                using var pipeline = await FramePipeline.LoadAsync(snapshot, default, true);
                var four = Pixel(await pipeline.EvaluateAsync(new(4, doc.FrameRate), default));
                Assert.InRange(four.Red, 59, 61);
                Assert.InRange(four.Green, 58, 61);
            }
            var missing = file with { Document = file.Document with { Scripts = [script with { Missing = true }] } };
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeDesignAsync(missing, default));
            Assert.Contains("Helper.hlsl", error.Message);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GraphAndLinkedMaterialReplayRealCurveInputsWithoutAdvancingRepeatedFrames(bool linked)
    {
        var directory = Directory.CreateTempSubdirectory("nv-shader-frames-");
        try
        {
            var doc = Document(linked);
            var file = new ProjectFile(Path.Combine(directory.FullName, "History.nvproj"), doc);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            Assert.False(pipeline.CanScalePreview);
            Assert.False(pipeline.SupportsConcurrentFrames);
            var jumped = await pipeline.EvaluateAsync(new(4, doc.FrameRate), default);
            var four = Pixel(jumped);
            Assert.InRange(four.Red, 59, 61);
            Assert.InRange(four.Green, 58, 61);
            Assert.InRange(four.Blue, 39, 41);
            var repeated = await pipeline.EvaluateAsync(new(4, doc.FrameRate), default);
            Assert.Equal(four, Pixel(repeated));

            var start = await pipeline.EvaluateAsync(new(0, doc.FrameRate), default);
            Assert.InRange(Pixel(start).Red, 3, 5);
            for (var i = 1; i <= 4; i++)
            {
                var next = await pipeline.EvaluateAsync(new(i, doc.FrameRate), default);
                if (i == 4)
                {
                    Assert.Equal(four, Pixel(next));
                }
            }
            var seven = Pixel(await pipeline.EvaluateAsync(new(7, doc.FrameRate), default));
            Assert.NotEqual(four, seven);
            Assert.Equal(four, Pixel(jumped));
            var restored = Pixel(await pipeline.EvaluateAsync(new(5, doc.FrameRate), default));
            using var fresh = await FramePipeline.LoadAsync(file, default, true);
            Assert.Equal(restored, Pixel(await fresh.EvaluateAsync(new(5, doc.FrameRate), default)));

            using var recording = await pipeline.RecordPreviewAsync(new(4, doc.FrameRate), default, new());
            var cached = await pipeline.EvaluateAsync(new(4, doc.FrameRate), default);
            var reduced = new PreviewRender(4) { Exact = true };
            using var repeatedRecording = await pipeline.RecordPreviewAsync(new(4, doc.FrameRate), default, reduced);
            Assert.Equal(4, reduced.OutputDivisor);
            Assert.Equal(1, reduced.Divisor);
            Assert.Equal(0, reduced.ReplayedFrames);
            using var after = await pipeline.RecordPreviewAsync(new(5, doc.FrameRate), default, new());
            Assert.Equal(four, Pixel(canvas => canvas.DrawPicture(recording)));
            Assert.Equal(four, Pixel(canvas => canvas.DrawPicture(repeatedRecording)));
            Assert.Equal(four, Pixel(cached));
            Assert.Equal(restored, Pixel(canvas => canvas.DrawPicture(after)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(60, 1, 8, 15)]
    [InlineData(60, 8, 8, 60)]
    [InlineData(60, 8, 0, 60)]
    [InlineData(60, 0, 32, 60)]
    [InlineData(25, 1, 32, 3)]
    [InlineData(4, 1, 32, 1)]
    public void ScrubCheckpointsAllowRoomForReversePlayback(long interval, long bytes, long budget, long stride)
    {
        Assert.Equal(stride, ShaderPlayback.ScrubStride(interval, bytes, budget));
    }

    [Fact]
    public void LongScrubRetainsSpaceForBothEndsOfTheSweep()
    {
        const long BYTES = 3840L * 2160 * 16;
        const long BUDGET = 2L * 1024 * 1024 * 1024;
        var stride = ShaderPlayback.ScrubStride(60, BYTES, BUDGET, 4);
        Assert.Equal(20, stride);
        Assert.True((240 / stride + 1) * BYTES <= BUDGET);
    }

    [Theory]
    [InlineData(true, 16, 16)]
    [InlineData(false, 16, 16)]
    [InlineData(true, 31, 19)]
    public async Task ImmediateExportPreservesIsolatedFeedbackAndAdvancesOnce(bool transparent, int width, int height)
    {
        var directory = Directory.CreateTempSubdirectory("nv-export-history-");
        try
        {
            var source = Document(true);
            var layers = new[] { 0x7F3698CDu, 0xA3598CD1u }.Select(color =>
                new Track(Guid.NewGuid(), "Tint", TrackKind.Standard)
                {
                    Clips = [new Clip(Guid.NewGuid(), "Overlay", ClipKind.Shape, 0, 3)
                    {
                        Shape = new() { Fill = color }, Transform = new() { Opacity = .71 }
                    }]
                });
            var document = source with
            {
                Range = new(1), Sequence = source.Sequence with { Tracks = [.. layers, .. source.Sequence.Tracks] }
            };
            var file = ProjectCreationService.Create(directory.FullName, document);
            using var reference = await FramePipeline.LoadAsync(file, default, true);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            Assert.False(pipeline.SupportsRecordedExport);
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = SKSurface.Create(info))
            {
                var initial = new FrameContext(0, document.FrameRate);
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    pipeline.DrawExportAsync(initial, transparent, canvas.Canvas, default, new(4)));
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    pipeline.DrawExportAsync(initial, transparent, canvas.Canvas, default, new() { Simplified = true }));
                await pipeline.EvaluateExportAsync(initial, !transparent, default);
            }
            foreach (var index in new[] { 0, 1, 2, 1, 2 })
            {
                var frame = new FrameContext(index, document.FrameRate);
                using var expected = new SKBitmap(info);
                using var target = new SKBitmap(info);
                using var baseline = SKSurface.Create(info, expected.GetPixels());
                using var current = SKSurface.Create(info, target.GetPixels());
                foreach (var surface in new[] { baseline, current })
                {
                    surface.Canvas.Clear(transparent ? SKColors.Transparent : SKColors.Black);
                    surface.Canvas.Scale(width / 16f, height / 16f);
                    surface.Canvas.ClipRect(SKRect.Create(16, 16));
                }
                var draw = await reference.EvaluateExportAsync(frame, transparent, default);
                draw(baseline.Canvas);
                var profile = new PreviewRender { Exact = true };
                await pipeline.DrawExportAsync(frame, transparent, current.Canvas, default, profile);
                Assert.Equal(expected.Bytes, target.Bytes);
                if (index == 2)
                {
                    Assert.Equal(0, profile.ReplayedFrames);
                }
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ChangingOutputScaleAndEffectsToggleKeepsExactHistoryWhenNoParticlesArePresent()
    {
        var directory = Directory.CreateTempSubdirectory("nv-quality-history-");
        try
        {
            var document = Document(true);
            var file = ProjectCreationService.Create(directory.FullName, document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            var frame = new FrameContext(8, document.FrameRate);
            using var first = await pipeline.RecordPreviewAsync(frame, default, new(4) { Simplified = true },
                seek: CancellationToken.None);
            var exact = new PreviewRender(4) { Exact = true };
            using var stopped = await pipeline.RecordPreviewAsync(frame, default, exact, seek: CancellationToken.None);
            Assert.Equal(0, exact.ReplayedFrames);
            Assert.Equal(1, exact.Divisor);
            Assert.Equal(4, exact.OutputDivisor);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ReverseSeekUsesSingleFrameCheckpointsAndMatchesSequentialFeedbackAndParticlePixels()
    {
        var directory = Directory.CreateTempSubdirectory("nv-restore-history-");
        try
        {
            var source = Document(true);
            var particles = new Track(Guid.NewGuid(), "Particles", TrackKind.Standard)
            {
                Clips = [new Clip(Guid.NewGuid(), "Stars", ClipKind.Empty, 0, 3)
                {
                    Effects = [new(Guid.NewGuid(), VfxPresets.All[2].Id) { Role = EffectRole.VisualEffect }]
                }]
            };
            var document = source with
            {
                Width = 160, Height = 90, FrameRate = new(60),
                Sequence = source.Sequence with { Tracks = [particles, .. source.Sequence.Tracks] }
            };
            var file = ProjectCreationService.Create(directory.FullName, document);
            var frameBytes = (long)document.Width * document.Height * 4 * sizeof(float);
            using var cache = new ComponentHistory<ShaderPlayback, ShaderCheckpoint>(8 * frameBytes);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true, shaderCache: cache);
            using var reference = await FramePipeline.LoadAsync(file, default, true);
            var expected = new List<SKColor[]>();
            for (var index = 0; index <= 17; index++)
            {
                expected.Add(Pixels(await reference.EvaluateAsync(new(index, document.FrameRate), default)));
            }
            var background = file with { Document = document with { Sequence = source.Sequence } };
            using var withoutParticles = await FramePipeline.LoadAsync(background, default, true);
            Assert.NotEqual(expected[16], Pixels(await withoutParticles.EvaluateAsync(new(16, document.FrameRate), default)));
            using var initial = await pipeline.RecordPreviewAsync(new(58, document.FrameRate), default, new() { Exact = true },
                seek: CancellationToken.None);
            // Four snapshots fit in half the budget. Seeking to 16 can resume at 15, but drawing 15 itself needs an older state.
            await Check(16, 0);
            await Check(16, 0);
            await Check(17, 0);
            await Check(15, 14);
            await Check(16, 0);
            Assert.Equal(4, cache.Count);
            Assert.Equal(4 * frameBytes, cache.RetainedBytes);

            if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_GPU_TEXTURES") == "1")
            {
                using var straight = await FramePipeline.LoadAsync(file, default, true);
                using var seek = await FramePipeline.LoadAsync(file, default, true);
                var frames = new List<SKColor[]>();
                for (var index = 0; index <= 17; index++)
                {
                    frames.Add(await Display(straight, index));
                }
                await Display(seek, 58);
                foreach (var index in new[] { 16, 17, 15, 16 })
                {
                    Assert.Equal(frames[index], await Display(seek, index));
                }
            }

            async Task<SKColor[]> Display(FramePipeline producer, int index)
            {
                var (commands, frame) = await producer.PrepareDisplayAsync(new(index, document.FrameRate),
                    default, new() { Exact = true }, null, CancellationToken.None);
                using var picture = commands;
                using var texture = frame;
                Assert.NotNull(texture);
                using var image = texture.Readback();
                using var bitmap = SKBitmap.FromImage(image);
                return bitmap.Pixels;
            }

            async Task Check(int index, int replayed)
            {
                var profile = new PreviewRender { Exact = true };
                using var picture = await pipeline.RecordPreviewAsync(new(index, document.FrameRate), default, profile,
                    seek: CancellationToken.None);
                Assert.Equal(expected[index], Pixels(canvas => canvas.DrawPicture(picture)));
                Assert.Equal(replayed, profile.ReplayedFrames);
            }

            SKColor[] Pixels(Action<SKCanvas> draw)
            {
                using var bitmap = new SKBitmap(document.Width, document.Height);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.Pixels;
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordedSeekOnlyOmitsIndependentLayersWhileWarmingHistory(bool interactive)
    {
        var directory = Directory.CreateTempSubdirectory("nv-seek-layers-");
        try
        {
            var doc = Document(true);
            var sibling = new Track(Guid.NewGuid(), "Backing", TrackKind.Standard)
            {
                Clips = [new Clip(Guid.NewGuid(), "Backing", ClipKind.Shape, 0, 3)
                {
                    Shape = new() { Fill = 0xFFAA3366 }
                }]
            };
            doc = doc with { Sequence = doc.Sequence with { Tracks = [.. doc.Sequence.Tracks, sibling] } };
            var file = ProjectCreationService.Create(directory.FullName, doc);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            var profile = new PreviewRender();
            using var superseded = new CancellationTokenSource();
            using var picture = await pipeline.RecordPreviewAsync(new(5, doc.FrameRate), default, profile,
                seek: interactive ? superseded.Token : null);
            Assert.Equal(5, profile.ReplayedFrames);
            Assert.Equal(5, profile.OmittedHistoryLayers);
            using var reference = await FramePipeline.LoadAsync(file, default, true);
            var expected = await reference.EvaluateAsync(new(5, doc.FrameRate), default);
            Assert.Equal(Pixel(expected), Pixel(canvas => canvas.DrawPicture(picture)));
            superseded.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                using var cancelled = await pipeline.RecordPreviewAsync(new(10, doc.FrameRate), default, new(),
                    seek: superseded.Token);
            });
            var resumed = new PreviewRender();
            using var next = await pipeline.RecordPreviewAsync(new(6, doc.FrameRate), default, resumed);
            Assert.Equal(0, resumed.ReplayedFrames);
            Assert.Equal(Pixel(await reference.EvaluateAsync(new(6, doc.FrameRate), default)),
                Pixel(canvas => canvas.DrawPicture(next)));
            var reverse = new PreviewRender();
            using var previous = await pipeline.RecordPreviewAsync(new(4, doc.FrameRate), default, reverse,
                seek: CancellationToken.None);
            Assert.Equal(interactive ? 0 : 3, reverse.ReplayedFrames);
            using var fresh = await FramePipeline.LoadAsync(file, default, true);
            Assert.Equal(Pixel(await fresh.EvaluateAsync(new(4, doc.FrameRate), default)),
                Pixel(canvas => canvas.DrawPicture(previous)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(24, false)]
    [InlineData(15, true)]
    public async Task SparsePreviewRetainsOnlyDisplayedComponentFramesAndMatchesSequentialHistory(int previewRate, bool linked)
    {
        const string SCRIPT = """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Motion/FramePulse")]
            [SimulationRate(60)]
            public sealed class FramePulse : IStatefulComponent
            {
                private int tick;

                [Output("visible", "Visible")]
                public double Visible { get; private set; }

                public void Initialize(FrameContext frame, ComponentInputs inputs) => tick = 0;
                public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds) => tick++;
                public byte[] CaptureState() => BitConverter.GetBytes(tick);
                public void RestoreState(ReadOnlySpan<byte> state) => tick = BitConverter.ToInt32(state);

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    if (frame.FrameRate.Numerator != 60 || frame.FrameRate.Denominator != 1 || frame.FrameIndex != tick)
                    {
                        throw new InvalidOperationException("Unexpected source frame or simulation step.");
                    }
                    Visible = tick % 5 == 3 ? 0 : 1;
                    Debug.Log(tick);
                }
            }
            """;
        var token = CancellationToken.None;
        var directory = Directory.CreateTempSubdirectory("nv-sparse-history-");
        try
        {
            var script = new ScriptAsset(Guid.NewGuid(), "Code", "FramePulse", SCRIPT, []) { Path = "Assets/FramePulse.cs" };
            var component = new ScriptComponent(Guid.NewGuid(), script.Id);
            var document = Document(linked);
            var clip = document.Sequence.Tracks.Single().Clips.Single();
            document = document with
            {
                FrameRate = new(60),
                Scripts = [script],
                Sequence = TimelineProperties.ChangeClip(document.Sequence, clip.Id, original => original with
                {
                    Components = [component],
                    Drivers = new()
                    {
                        [nameof(ClipTransform.Opacity)] = [new(Guid.NewGuid(), DriverOperation.Replace)
                        {
                            ControllerId = component.Id, Output = "visible"
                        }]
                    }
                })
            };
            var file = ProjectCreationService.Create(directory.FullName, document);
            var rate = file.Document.FrameRate;
            // At 24 fps in a 60 fps project, alternate strides of two and three. Seek back after crossing the one-second checkpoint.
            var targets = Enumerable.Range(0, previewRate + 4).Select(i => i * rate.Numerator / previewRate).ToArray();
            static byte[] Pixels(Action<SKCanvas> draw)
            {
                using var bitmap = new SKBitmap(16, 16);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixelSpan().ToArray();
            }
            var expected = new List<byte[]>();
            using (var reference = await FramePipeline.LoadAsync(file, token, true))
            {
                for (var index = 0; index <= targets[^1]; index++)
                {
                    expected.Add(Pixels(await reference.EvaluateAsync(new(index, rate), token)));
                }
            }
            using var pipeline = await FramePipeline.LoadAsync(file, token, true);
            var inputs = pipeline.PropertyInputs(file.Document);
            var evaluated = new List<long>();
            pipeline.ScriptLogged += log =>
            {
                if (log.ComponentId == component.Id)
                {
                    evaluated.Add(log.FrameIndex);
                }
            };
            for (var slot = 0; slot < targets.Length; slot++)
            {
                var index = targets[slot];
                var profile = new PreviewRender();
                using var picture = await pipeline.RecordPreviewAsync(new(index, rate), token, profile);
                Assert.Equal(expected[index], Pixels(canvas => canvas.DrawPicture(picture)));
                Assert.Equal(slot == 0 ? 0 : index - targets[slot - 1] - 1, profile.ReplayedFrames);
                Assert.Equal(index, inputs.LatestEvaluation!.FrameIndex);
                if (slot > 0)
                {
                    Assert.Null(inputs.EvaluationAt((index - 1) / 60d));
                }
                for (var i = Math.Max(0, slot - FramePipeline.PREVIEW_LEAD); i <= slot; i++)
                {
                    var visible = targets[i];
                    var time = visible / 60d;
                    Assert.Equal(visible, Assert.IsType<ComponentFrame>(inputs.EvaluationAt(time)).FrameIndex);
                    Assert.Equal(visible % 5 == 3 ? 0d : 1d, inputs.At(time).Transform(clip.Id).Opacity);
                }
            }
            Assert.Null(inputs.EvaluationAt(0));
            Assert.Equal(Enumerable.Range(0, targets[^1] + 1).Select(i => (long)i), evaluated);
            foreach (var index in new[] { targets[^1], 7, 59, 60, 61, targets[^1], 0 })
            {
                using var picture = await pipeline.RecordPreviewAsync(new(index, rate), token, new());
                Assert.Equal(expected[index], Pixels(canvas => canvas.DrawPicture(picture)));
                Assert.Equal(index, inputs.LatestEvaluation!.FrameIndex);
            }
            Assert.Equal(expected[13], Pixels(await pipeline.EvaluatePreviewAsync(new(13, rate), token, null)));
            Assert.Null(inputs.EvaluationAt(0));
            Assert.Equal(expected[9], Pixels(await pipeline.EvaluateAsync(new(9, rate), token)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task RangeStartAndPreviewRevisionChooseTheRightHistory()
    {
        var dir = Directory.CreateTempSubdirectory("nv-shader-range-");
        try
        {
            var doc = Document(false);
            var file = new ProjectFile(Path.Combine(dir.FullName, "Range.nvproj"), doc);
            using var original = await FramePipeline.LoadAsync(file, default, true);
            var four = Pixel(await original.EvaluateAsync(new(4, doc.FrameRate), default));
            using var continued = await FramePipeline.LoadAsync(file with { Document = doc with { Range = new(1) } }, default, true);
            Assert.Equal(four, Pixel(await continued.EvaluateAsync(new(0, doc.FrameRate), default)));
            using var restart = await FramePipeline.LoadAsync(file with { Document = doc with { Range = new(1, null, true) } },
                default, true);
            var first = Pixel(await restart.EvaluateAsync(new(0, doc.FrameRate), default));
            Assert.InRange(first.Red, 19, 21);
            Assert.InRange(first.Green, 7, 9);
            var effect = doc.Sequence.Tracks.Single().Clips.Single().Effects.Single();
            var edit = TimelineProperties.ChangeEffect(doc.Sequence, effect.Id, item => item with
            {
                Curves = [], Parameters = new() { [item.Curves[0].Property] = .125 }
            });
            Assert.True(original.TryUpdateVisuals(doc with { Sequence = edit }));
            var edited = Pixel(await original.EvaluateAsync(new(4, doc.FrameRate), default));
            Assert.InRange(edited.Red, 158, 161);
            Assert.NotEqual(four, edited);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompositingShaderUsesInstanceColorAndSubgraphDirectionAfterReopening(bool wrap)
    {
        var folder = Directory.CreateTempSubdirectory("nv-shader-ports-");
        try
        {
            var direction = GraphModes.Input("Direction", "Vector3", 0, 0) with { Settings = new() { ["Default"] = "0,0,0.125" } };
            var result = GraphModes.Output("Direction", "Vector3", 0, 0);
            var child = new GraphAsset(Guid.NewGuid(), "Offset", new([direction, result],
                [new(direction.Id, "value", result.Id, "value")]));
            var call = Subgraphs.Instance(child, 0, 0);
            if (wrap)
            {
                call = NodeInputs.WithChannels(call, direction.Id.ToString("N"), "0,0,0.25");
            }
            var color = GraphModes.Input("Pigment", "Vector4", 0, 0) with { Settings = new() { ["Default"] = "1,0,0,1" } };
            var shader = NodeCatalog.Create("Shader", 0, 0);
            shader = shader with
            {
                Source = """
                    float4 pigment;
                    float3 direction;
                    float4 PSMain(float4 position : SV_Position) : SV_Target { return pigment + float4(direction, 0); }
                    """,
                Ports = [.. shader.Ports, new("pigment", "Pigment", "Vector4", false), new("direction", "Direction", "Vector3", false)]
            };
            var output = Subgraphs.Port(false, "Output", "Layer", 0, 0);
            var graph = new GraphAsset(Guid.NewGuid(), "Mix", new([color, call, shader, output],
            [
                new(color.Id, "value", shader.Id, "pigment"),
                new(call.Id, result.Id.ToString("N"), shader.Id, "direction"),
                new(shader.Id, "layer", output.Id, "value")
            ])) { Kind = GraphKind.Filter };
            var effect = EffectInputs.SetValue(graph, new(Guid.NewGuid(), graph.Id), color.Id, new(0, 1, 0, 1));
            var first = new Clip(Guid.NewGuid(), "First", ClipKind.Shape, 0, 1) { Shape = new(), Effects = [effect] };
            var second = first with { Id = Guid.NewGuid(), Name = "Second", Start = 1, Effects = [new(Guid.NewGuid(), graph.Id)] };
            var doc = new ProjectDocument("Colors", 16, 16, new(4))
            {
                Graphs = [graph, child],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [first, second] }] }
            };
            if (wrap)
            {
                var plan = LayerEffectBuilder.Extract(doc, first.Id, EffectGraphs.Create(GraphKind.Filter, "Wrapper"),
                    LayerEffectSelection.From(first));
                var input = Assert.Single(plan.Asset.Graph.Nodes, n => n.Kind == "GraphInput" && n.Ports[0].Type == "Vector4");
                Assert.True(GraphInputDefaults.TryGet(input, out var initial));
                Assert.Equal(new PropertyValue(0, 1, 0, 1), initial);
                var edited = EffectInputs.SetValue(plan.Asset, plan.Instance, input.Id, new(.5, 1, 0, 1));
                doc = (plan with { Instance = edited }).Apply(true);
            }
            var file = ProjectStore.Open(ProjectCreationService.Create(folder.FullName, doc).Path);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            var blue = (byte)(wrap ? 64 : 32);
            Assert.Equal(new SKColor(255, 0, blue), Pixel(await pipeline.EvaluateAsync(new(5, doc.FrameRate), default)));
            Assert.Equal(new SKColor(wrap ? (byte)128 : (byte)0, 255, blue),
                Pixel(await pipeline.EvaluateAsync(new(1, doc.FrameRate), default)));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task FirstSeekIntoDrawCommandHistoryMatchesSequentialAndIndependentWorker()
    {
        var dir = Directory.CreateTempSubdirectory("nv-draw-history-");
        try
        {
            var doc = Document(true);
            var materialId = doc.Resources.Single().Id;
            var draw = NodeCatalog.Create("Draw", 0, 0) with
            {
                Source = $$"""
                    var paint = frame.Materials.CreateInstance(Guid.Parse("{{materialId}}"));
                    return new DrawCommand(0, 0, 16, 16, 0xFFFFFFFF) { Material = paint };
                    """
            };
            var output = Subgraphs.Port(false, "Output", "Layer", 0, 0);
            var graph = new GraphAsset(Guid.NewGuid(), "Card", new([draw, output],
                [new(draw.Id, "layer", output.Id, "value")])) { Kind = GraphKind.Generator };
            var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Effect, 0, 3) { Generator = new(Guid.NewGuid(), graph.Id) };
            doc = doc with
            {
                Graphs = [.. doc.Graphs, graph],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
            };
            var file = ProjectCreationService.Create(dir.FullName, doc);
            using var cold = await FramePipeline.LoadAsync(file, default, true);
            var jumped = Pixel(await cold.EvaluateAsync(new(5, doc.FrameRate), default));
            Assert.InRange(jumped.Blue, 47, 49);
            using var continuous = await FramePipeline.LoadAsync(file, default, true);
            for (var i = 0; i < 5; i++)
            {
                _ = Pixel(await continuous.EvaluateAsync(new(i, doc.FrameRate), default));
            }
            Assert.Equal(jumped, Pixel(await continuous.EvaluateAsync(new(5, doc.FrameRate), default)));
            using var frozen = await VersionExport.FreezeAsync(file, true);
            var target = ExportTarget.Frame(Path.Combine(dir.FullName, "jumped.png"), 5);
            await VideoExport.RunFrozenAsync(frozen, target, default, null, true, false, null, null, null, null);
            using var png = SKBitmap.Decode(target.FullPath);
            Assert.Equal(jumped, png.GetPixel(8, 8));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static SKColor Pixel(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.GetPixel(8, 8);
    }

    private static ProjectDocument Document(bool linked)
    {
        var old = ShaderGraphs.CreateNode("ShaderHistory", 0, 0);
        var history = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var texture = ShaderGraphs.CreateNode("ShaderTexture", 0, 0);
        var source = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var amount = ShaderGraphs.Property("Amount", "Number", 0, 0);
        var clock = ShaderGraphs.CreateNode("ShaderTime", 0, 0);
        var entry = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 0, 0), """
            float4 Trail(float4 before, float4 layerColor, float gain, float t)
            {
                return float4(before.r + layerColor.r * gain, before.g + (t + 1) / 32, before.b + 0.03125, 1);
            }
            """, "Trail");
        var compute = ShaderGraphs.CreateNode("ShaderCompute", 0, 0);
        var sample = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var pixel = ShaderGraphs.CreateNode("ShaderPixel", 0, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Echo", new(
            [old, history, texture, source, amount, clock, entry, compute, sample, pixel],
            [
                new(old.Id, "texture", history.Id, "texture"),
                new(texture.Id, "texture", source.Id, "texture"),
                new(history.Id, "value", entry.Id, "before"),
                new(source.Id, "value", entry.Id, "layerColor"),
                new(amount.Id, "value", entry.Id, "gain"),
                new(clock.Id, "time", entry.Id, "t"),
                new(entry.Id, "value", compute.Id, "color"),
                new(compute.Id, "texture", sample.Id, "texture"),
                new(sample.Id, "value", pixel.Id, "color")
            ])) { Kind = GraphKind.Shader };
        var material = new MaterialAsset(Guid.NewGuid(), graph.Id);
        var key = linked ? ShaderGraphs.UniformName(amount) : amount.Id.ToString("N");
        var effect = new EffectInstance(Guid.NewGuid(), linked ? Guid.Empty : graph.Id)
        {
            Role = linked ? EffectRole.ContentMaterial : EffectRole.ShaderGraph,
            Material = linked ? new(material.Id) : null,
            Curves = [new(key, [new(0, .015625), new(1, .078125)])]
        };
        var clip = new Clip(Guid.NewGuid(), "Input", ClipKind.Shape, 0, 3)
        {
            Shape = new() { Fill = 0xFFFF0000 }, Effects = [effect]
        };
        return new("History", 16, 16, new(4))
        {
            Graphs = [graph],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
            Resources = linked ? [new(material.Id, "Assets/Trail.nvmat", JsonSerializer.Serialize(material))] : []
        };
    }
}
