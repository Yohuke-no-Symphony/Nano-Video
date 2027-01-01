using NanoVideo.Pipeline;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class FlowPipelineTests
{
    [Fact]
    public async Task ArtworkIsOnlyVisibleOnTheTimelineContainingItsClip()
    {
        var root = Directory.CreateTempSubdirectory("vm-artwork-");
        try
        {
            var document = new ProjectDocument("独立曲绘", 32, 32, new(60));
            var project = ProjectCreationService.Create(root.FullName, document);
            var path = Path.Combine(root.FullName, "封面.png");
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Red);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
            var original = AssetCatalog.Import(project, path);
            Assert.Empty(original.Document.Sequence.Tracks);
            var clip = new Clip(Guid.NewGuid(), "封面", ClipKind.Image, 0, 4)
                { AssetId = Assert.Single(original.Document.Assets).Id };
            var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
            var created = TimelineFiles.Create(original.Document with { Sequence = new() { Tracks = [track] } }, "空白");
            ProjectStore.Save(original with { Document = created });
            var reopened = ProjectStore.Open(original.Path);
            Assert.Empty(reopened.Document.Sequence.Tracks);
            var previous = TimelineFiles.Select(reopened.Document, original.Document.TimelineId);
            using var pipeline = await FramePipeline.LoadAsync(reopened with { Document = previous }, TestContext.Current.CancellationToken);
            using var frame = await RenderAsync(pipeline);
            Assert.Equal(SKColors.Red, frame.GetPixel(16, 16));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task MusicNodesDriveTheSavedLayerWithoutScriptsAndSeekBackToTheSameFrame()
    {
        var spectrum = Node("Spectrum");
        var band = Node("SpectrumBand");
        var beat = Node("Beat");
        var pulse = Node("Pulse", ("width", "0.5"));
        var oscillator = Node("Oscillator");
        var backdrop = Node("Backdrop");
        var transform = Node("Transform");
        var output = Node("Output");
        var graph = new NodeGraph([spectrum, band, beat, pulse, oscillator, backdrop, transform, output],
        [
            new(spectrum.Id, "series", band.Id, "series"),
            new(band.Id, "rms", backdrop.Id, "energy"),
            new(beat.Id, "phase", pulse.Id, "phase"),
            new(oscillator.Id, "triangle", backdrop.Id, "motion"),
            new(backdrop.Id, "layer", transform.Id, "input"),
            new(pulse.Id, "value", transform.Id, "opacity"),
            new(transform.Id, "layer", output.Id, "layer")
        ]);
        var root = Directory.CreateTempSubdirectory("vm-rhythm-");
        try
        {
            var document = GeneratorFixture.Attach(new("节奏", 32, 32, new(60)), graph);
            var path = ProjectCreationService.Create(root.FullName, document).Path;
            using var pipeline = await FramePipeline.LoadAsync(ProjectStore.Open(path), TestContext.Current.CancellationToken);
            using var first = await RenderAsync(pipeline);
            using var off = await RenderAsync(pipeline, 15);
            using var repeated = await RenderAsync(pipeline);
            Assert.Equal(new SKColor(15, 18, 23), off.GetPixel(16, 16));
            Assert.NotEqual(first.GetPixel(16, 16), off.GetPixel(16, 16));
            Assert.Equal(first.Bytes, repeated.Bytes);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ProjectNodesShareOneWorkerAndCreateFreshInstancesForEachFrame()
    {
        const string CALCULATE = """
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;

            [NodeMenu("测试/进程")]
            public sealed class Calculate
            {
                [Output("value", "进程")]
                public double Value { get; set; }

                public void Evaluate(FrameContext frame)
                {
                    Value = System.Environment.ProcessId;
                }
            }
            """;
        const string DRAW = """
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;

            [NodeMenu("测试/绘制")]
            public sealed class Draw
            {
                [Input("id", "进程")]
                public double Id { get; set; }

                [Output("layer", "图层")]
                public DrawCommand[] Layer { get; set; } = [];

                public void Evaluate(FrameContext frame)
                {
                    if (Id == System.Environment.ProcessId && Layer.Length == 0)
                    {
                        Layer = [new DrawCommand(0, 0, 4, 4, 0xFFFF0000)];
                    }
                    else
                    {
                        Layer = [];
                    }
                }
            }
            """;
        var build = ProjectScripts.Compile([new(Guid.NewGuid(), "Code", "进程", CALCULATE, []),
            new(Guid.NewGuid(), "Draw", "绘制", DRAW, [])], TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        var calculate = build.Scripts[0].AsNode();
        var draw = build.Scripts[1].AsNode();
        var output = Node("Output");
        var document = GeneratorFixture.Attach(new("共用脚本工程", 32, 32, new(60)) { Scripts = build.Scripts },
            new([calculate, draw, output],
            [
                new(calculate.Id, "value", draw.Id, "id"), new(draw.Id, "layer", output.Id, "layer")
            ]));
        var file = new ProjectFile(Path.GetFullPath("flow.nvproj"), document);
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken, trusted: true);
        using var first = await RenderAsync(pipeline);
        using var second = await RenderAsync(pipeline, 1);
        Assert.Equal(SKColors.Red, first.GetPixel(1, 1));
        Assert.Equal(first.Bytes, second.Bytes);
    }

    [Fact]
    public async Task LayersAccumulateAtLoopOffsetsAndSkipTheInactiveScript()
    {
        var tile = Tile();
        var loop = Node("For", ("count", "3"), ("initial", "1"));
        var input = Node("LoopInput");
        var increment = Node("Math", ("b", "8"));
        var move = Node("Transform", ("y", "2"), ("opacity", "0.5"));
        var bad = Node("Draw") with { Source = "throw new InvalidOperationException(\"不应执行\");" };
        var branch = Node("LayerBranch", ("condition", "1"));
        var output = Node("Output");
        NodeGraph graph = new([branch, tile, loop, move, increment, input, bad, output],
        [
            new(input.Id, "accumulator", increment.Id, "a"),
            new(increment.Id, "value", loop.Id, "next"),
            new(input.Id, "accumulator", move.Id, "x"),
            new(tile.Id, "layer", move.Id, "input"),
            new(move.Id, "layer", loop.Id, "item"),
            new(loop.Id, "layer", branch.Id, "true"),
            new(bad.Id, "layer", branch.Id, "false"),
            new(branch.Id, "layer", output.Id, "layer")
        ]);
        using var pipeline = await LoadAsync(graph);
        using var bitmap = await RenderAsync(pipeline);
        foreach (var x in new[] { 2, 10, 18 })
        {
            Assert.InRange(bitmap.GetPixel(x, 3).Red, (byte)133, (byte)137);
            Assert.Equal(new SKColor(15, 18, 23), bitmap.GetPixel(x + 4, 3));
        }
        Assert.Equal(new SKColor(15, 18, 23), bitmap.GetPixel(1, 1));
    }

    [Fact]
    public async Task TimeDrivesAnUnwiredNamedVariableAndRotationUsesCanvasCenter()
    {
        var tile = Tile();
        var time = Node("Time");
        var writer = Node("SetVariable", ("Name", "偏移"));
        var reader = Node("GetVariable", ("Name", "偏移"));
        var move = Node("Transform", ("angle", "180"), ("x", "4"));
        var output = Node("Output");
        NodeGraph graph = new([reader, move, tile, output, writer, time],
        [
            new(time.Id, "frame", writer.Id, "value"),
            new(reader.Id, "value", move.Id, "x"),
            new(tile.Id, "layer", move.Id, "input"),
            new(move.Id, "layer", output.Id, "layer")
        ]);
        using var pipeline = await LoadAsync(graph);
        using var initial = await RenderAsync(pipeline);
        using var shifted = await RenderAsync(pipeline, 2);
        using var repeated = await RenderAsync(pipeline);
        Assert.Equal(SKColors.Red, initial.GetPixel(28, 29));
        Assert.NotEqual(SKColors.Red, shifted.GetPixel(28, 29));
        Assert.Equal(SKColors.Red, shifted.GetPixel(31, 30));
        Assert.Equal(initial.Bytes, repeated.Bytes);
    }

    [Fact]
    public async Task CustomScriptPortsKeepDeclaredDefaultsAndRespectExplicitPivotScaleAndAngle()
    {
        const string SOURCE = """
            [Input("Name", "偏移", 2)]
            public double Offset { get; set; }
            [Input("Operation", "宽度", 3)]
            public double Width { get; set; }
            [Output("layer", "矩形")]
            public DrawCommand[] Layer { get; set; } = [];
            public void Evaluate(FrameContext frame)
            {
                Layer = [new DrawCommand((float)Offset, 0, (float)Width, 4, 0xFFFF0000)];
            }
            """;
        var draw = Node("Draw") with
        {
            Source = SOURCE,
            Ports = ScriptLanguage.Analyze(SOURCE, TestContext.Current.CancellationToken).Ports.Select(port => port.ToNodePort()).ToArray()
        };
        draw = NodeInputs.WithValue(draw, "Operation", "4");
        var transform = Node("Transform", ("angle", "90"), ("scaleX", "2"), ("scaleY", "0.5"),
            ("pivotX", "0"), ("pivotY", "0"), ("x", "8"));
        var output = Node("Output");
        NodeGraph graph = new([draw, transform, output],
        [
            new(draw.Id, "layer", transform.Id, "input"), new(transform.Id, "layer", output.Id, "layer")
        ]);
        using var pipeline = await LoadAsync(graph);
        using var bitmap = await RenderAsync(pipeline);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(6, 4));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(7, 11));
        Assert.NotEqual(SKColors.Red, bitmap.GetPixel(6, 3));
        Assert.NotEqual(SKColors.Red, bitmap.GetPixel(6, 12));
        Assert.NotEqual(SKColors.Red, bitmap.GetPixel(5, 8));
    }

    [Fact]
    public async Task ChapterAndSpectrumReachDrawingScriptsAtTheRequestedFrame()
    {
        const string SOURCE = """
            [Input("bands", "频谱")]
            public float[] Bands { get; set; } = [];
            [Output("layer", "矩形")]
            public DrawCommand[] Layer { get; set; } = [];
            public void Evaluate(FrameContext frame)
            {
                var chapter = frame.Chapter;
                if (chapter.Index == 1 && chapter.Title == "片段" &&
                    chapter.ElapsedSeconds == .5 && chapter.DurationSeconds == 2 && Bands.Length == 96)
                {
                    Layer = [new DrawCommand(frame.CanvasWidth * frame.Anchor.X, frame.CanvasHeight * frame.Anchor.Y,
                        3, 3, 0xFFFF0000)];
                }
            }
            """;
        var draw = Node("Draw") with
        {
            Source = SOURCE,
            Ports = ScriptLanguage.Analyze(SOURCE, TestContext.Current.CancellationToken).Ports.Select(p => p.ToNodePort()).ToArray()
        };
        var spectrum = Node("DualSpectrum");
        var output = Node("Output");
        var document = GeneratorFixture.Attach(new("章节输入", 32, 32, new(60))
        {
            Sequence = new()
            {
                Markers = [new(Guid.NewGuid(), "开场", 0, MarkerKind.Chapter),
                    new(Guid.NewGuid(), "片段", 1, MarkerKind.Chapter),
                    new(Guid.NewGuid(), "结尾", 3, MarkerKind.Chapter)]
            }
        }, new([draw, spectrum, output],
            [
                new(spectrum.Id, "series", draw.Id, "bands"), new(draw.Id, "layer", output.Id, "layer")
            ]));
        var file = new ProjectFile(Path.GetFullPath("flow.nvproj"), document);
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken, trusted: true);
        using var actual = await RenderAsync(pipeline, 90);
        using var earlier = await RenderAsync(pipeline, 30);
        Assert.Equal(SKColors.Red, actual.GetPixel(17, 17));
        Assert.NotEqual(SKColors.Red, earlier.GetPixel(17, 17));
    }

    [Fact]
    public async Task GroupOpacityRunsAfterOpaqueFilterAndSharedGraphOverridesStayLocal()
    {
        var shader = Node("Shader") with
        {
            Source = "float motion; float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(motion, 0, 0, 1); }"
        };
        var strength = Subgraphs.Port(true, "强度", "Number", 0, 0, 1);
        var output = Subgraphs.Port(false, "画面", "Layer", 0, 0);
        var input = Subgraphs.Port(true, "输入", "Layer", 0, 0);
        var filter = new GraphAsset(Guid.NewGuid(), "着色", new([input, strength, shader, output],
            [new(strength.Id, "value", shader.Id, "motion"), new(shader.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Filter
        };
        var effect = new EffectInstance(Guid.NewGuid(), filter.Id);
        var low = effect with { Id = Guid.NewGuid(), Parameters = new() { [strength.Id.ToString("N")] = .25 } };
        var group = new Track(Guid.NewGuid(), "组", TrackKind.Group)
        {
            Effects = [effect with { Duration = 1 }, low with { Start = 1 }],
            Transform = new() { Opacity = .5 }
        };
        var layer = new Track(Guid.NewGuid(), "画面", TrackKind.Standard)
        {
            ParentId = group.Id, Clips = [new(Guid.NewGuid(), "空层", ClipKind.Effect, 0, 2)]
        };
        var doc = new ProjectDocument("检查组透明度", 32, 32, new(60))
        {
            Graphs = [filter], Sequence = new() { Tracks = [group, layer] }
        };
        using var pipeline = await FramePipeline.LoadAsync(new(Path.GetFullPath("group.nvproj"), doc),
            TestContext.Current.CancellationToken, trusted: true);
        using var first = await RenderAsync(pipeline, 30);
        using var second = await RenderAsync(pipeline, 90);
        using var again = await RenderAsync(pipeline, 30);
        Assert.InRange(first.GetPixel(0, 0).Red, (byte)134, (byte)136);
        Assert.InRange(second.GetPixel(0, 0).Red, (byte)38, (byte)41);
        Assert.Equal(first.Bytes, again.Bytes);
    }

    private static VisualNode Tile() => Node("Shader") with
    {
        Source = "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return p.x < 4 && p.y < 4 ? float4(1, 0, 0, 1) : (float4)0; }"
    };

    private static VisualNode Node(string kind, params (string Key, string Value)[] settings) =>
        NodeCatalog.Create(kind, 0, 0) with { Settings = settings.ToDictionary(pair => pair.Key, pair => pair.Value) };

    private static Task<FramePipeline> LoadAsync(NodeGraph graph)
    {
        var file = new ProjectFile(Path.GetFullPath("flow.nvproj"), GeneratorFixture.Attach(new("流程", 32, 32, new(60)), graph));
        return FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken, trusted: true);
    }

    private static async Task<SKBitmap> RenderAsync(FramePipeline pipeline, long index = 0)
    {
        var draw = await pipeline.EvaluateAsync(new(index, new(60)), TestContext.Current.CancellationToken);
        var bitmap = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap;
    }
}
