using Xunit.Abstractions;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class VectorScriptPipelineTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BlackboardVectorsRoundTripThroughProjectScriptsShaderPreviewAndWorker()
    {
        var root = Directory.CreateTempSubdirectory("nv-script-vectors-");
        try
        {
            var file = ProjectStore.Open(ProjectCreationService.Create(root.FullName, CreateProject()).Path);
            await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(file, default));
            using var preview = await FramePipeline.LoadAsync(file, default, trusted: true);
            var path = Path.Combine(root.FullName, "vectors.mp4");
            await VideoExport.RunAsync(file, path, default, trusted: true);
            using var decoded = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
            // Use animated and static overrides for two instances and the blackboard default for the third. Override X and inherit Y from the script.
            await Check(6, .375, .375);
            await Check(18, .625, .25);
            await Check(30, .25, .625);

            async Task Check(int frame, double x, double y)
            {
                using var bitmap = new SKBitmap(160, 90);
                using var canvas = new SKCanvas(bitmap);
                var draw = await preview.EvaluateAsync(new(frame, file.Document.FrameRate), default);
                draw(canvas);
                var image = await decoded.GetFrameAsync(frame / 24d);
                // Compare shape boundaries to avoid interpreting BT.709 to sRGB midtone conversion as motion.
                for (var row = 0; row < bitmap.Height; row++)
                {
                    for (var column = 0; column < bitmap.Width; column++)
                    {
                        var inside = Math.Abs(column + .5 - x * bitmap.Width) < 8 &&
                            Math.Abs(row + .5 - y * bitmap.Height) < 8;
                        Assert.Equal(inside, bitmap.GetPixel(column, row).Red > 127);
                        Assert.Equal(inside, image.Bgra[(row * bitmap.Width + column) * 4 + 2] > 127);
                    }
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveBlackboardAndScriptEditsKeepInstanceOverridesAndDiscardCanceledDrafts(bool nested)
    {
        var root = Directory.CreateTempSubdirectory("nv-live-vectors-");
        try
        {
            var project = CreateProject();
            if (nested)
            {
                var child = TimelineFiles.Prepare(new("", project)).Document;
                var composition = new Clip(Guid.NewGuid(), "嵌套", ClipKind.Composition, 0, 1.5)
                {
                    CompositionId = child.TimelineId
                };
                project = TimelineFiles.Create(child, "合成预览") with
                {
                    Sequence = new() { Tracks = [new(Guid.NewGuid(), "合成", TrackKind.Standard) { Clips = [composition] }] }
                };
            }
            var file = ProjectStore.Open(ProjectCreationService.Create(root.FullName, project).Path);
            var original = file.Document;
            var asset = original.Graphs.Single();
            var input = GraphBlackboard.Inputs(asset.Graph).Single();
            var code = asset.Graph.Nodes.Single(n => n.Kind == "Code");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using var pipeline = await FramePipeline.LoadAsync(file, default, trusted: true);
            await Check(30, 40, 56);
            output.WriteLine($"Load and first rendered frame {timer.Elapsed.TotalMilliseconds:F1} ms");
            timer.Restart();
            foreach (var x in new[] { .25, .375, .5 })
            {
                Preview(input with { Ports = [input.Ports[0] with { VectorDefaultValue = new(x, .5) }] });
                await Check(30, (int)((x + .125) * 160), 56);
            }
            output.WriteLine($"Three rendered drafts {timer.Elapsed.TotalMilliseconds:F1} ms");
            await Check(6, 60, 33);
            await Check(18, 100, 22);
            Preview(NodeInputs.WithValue(code, "offset.X", "0.25"));
            await Check(30, 60, 56);
            Assert.True(pipeline.TryUpdateVisuals(original));
            await Check(30, 40, 56);

            void Preview(VisualNode node)
            {
                var graph = GraphBlackboard.Refresh(asset.Graph with
                {
                    Nodes = asset.Graph.Nodes.Select(n => n.Id == node.Id ? node : n).ToArray()
                });
                Assert.True(pipeline.TryUpdateVisuals(original with { Graphs = [asset with { Graph = graph }] }, true));
            }

            async Task Check(int index, int x, int y)
            {
                var draw = await pipeline.EvaluateAsync(new(index, original.FrameRate), default);
                using var bitmap = new SKBitmap(160, 90);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                Assert.Equal(SKColors.White, bitmap.GetPixel(x, y));
                Assert.Equal(SKColors.Black, bitmap.GetPixel(x + 9, y));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static ProjectDocument CreateProject()
    {
        const string SOURCE = """
            [Input("position", "位置")]
            public Vector2 Position { get; set; }
            [Input("offset", "偏移", .2, .125)]
            public Vector2 Offset { get; set; }
            [Output("result", "结果")]
            public Vector2 Result { get; set; }
            public void Evaluate(FrameContext frame)
            {
                Result = Position + Offset;
            }
            """;
        var input = Subgraphs.Port(true, "位置", "Vector2", 0, 0, new Vector2(.125, .5));
        var reader = GraphBlackboard.Read(input, 20, 0);
        var script = NodeCatalog.Create("Code", 200, 0) with
        {
            Source = SOURCE, Ports = ScriptLanguage.Analyze(SOURCE).Ports.Select(p => p.ToNodePort()).ToArray()
        };
        script = NodeInputs.WithValue(script, "offset.X", "0.125");
        var shader = ScriptSource.Decode("paint.hlsl", """
            float2 resolution;
            float2 offset;
            float4 PSMain(float4 position : SV_Position) : SV_Target {
                float2 p = position.xy;
                float2 d = abs(p - resolution * offset);
                float ink = max(d.x, d.y) < 8 ? 1 : 0;
                return float4(ink, ink, ink, 1);
            }
            """).AsNode();
        var output = Subgraphs.Port(false, "图层", "Layer", 600, 0);
        var graph = new NodeGraph([input, reader, script, shader, output],
        [
            new(reader.Id, "value", script.Id, "position"),
            new(script.Id, "result", shader.Id, "offset"),
            new(shader.Id, "layer", output.Id, "value")
        ]);
        var asset = new GraphAsset(Guid.NewGuid(), "着色", graph) { Kind = GraphKind.Generator };
        var id = input.Id.ToString("N");
        var animated = new EffectInstance(Guid.NewGuid(), asset.Id)
        {
            VectorParameters = new() { [id] = new(.75, .75) },
            Curves = [new(id,
            [
                new(0, new Vector2(0, .25)) { InterpolationY = InterpolationKind.Step },
                new(.5, new Vector2(.5, 0))
            ])]
        };
        var overridden = new EffectInstance(Guid.NewGuid(), asset.Id) { VectorParameters = new() { [id] = new(.5, .125) } };
        var track = new Track(Guid.NewGuid(), "合成", TrackKind.Standard)
        {
            Clips =
            [
                new(Guid.NewGuid(), "动画", ClipKind.Effect, 0, .5) { Generator = animated },
                new(Guid.NewGuid(), "实例", ClipKind.Effect, .5, .5) { Generator = overridden },
                new(Guid.NewGuid(), "默认", ClipKind.Effect, 1, .5) { Generator = new(Guid.NewGuid(), asset.Id) }
            ]
        };
        return new("向量脚本", 160, 90, new(24))
        {
            Graphs = [asset], Sequence = new() { Tracks = [track] }, Export = new(EncodeMode: HardwareMode.Cpu)
        };
    }
}
