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

public sealed class VectorLayoutPipelineTests
{
    [Fact]
    public async Task LayoutSizeCombinesAnimationAndGraphDriverInPreviewAndIndependentExport()
    {
        var input = Subgraphs.Port(true, "Padding", "Vector2", 0, 0, new Vector2(8, 4));
        var output = Subgraphs.Port(false, "Size", "Vector2", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Layout", new([input, output],
            [new(input.Id, "value", output.Id, "value")])) { Kind = GraphKind.Property };
        var controller = ComponentCatalog.Get(EffectRole.PropertyGraph).Create(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "Box", ClipKind.Shape, 0, 1)
        {
            Shape = new(), Box = new(120, 74, ImageFit.Contain), Effects = [controller],
            Curves = [new(LayerChannels.LAYOUT_SIZE, [new(0, new Vector2(32, 16)), new(1, new Vector2(64, 32))])],
            Drivers = new()
            {
                [LayerChannels.LAYOUT_SIZE] =
                [
                    new(Guid.NewGuid(), DriverOperation.Add) { ControllerId = controller.Id, Output = output.Id.ToString("N") }
                ]
            }
        };
        var project = Project(clip, graph);
        var frame = new FramePropertySet(project).At(.25);
        Assert.Equal(new Vector2(48, 24), frame.Read(clip.Id, LayerChannels.LAYOUT_SIZE).Vector);
        Assert.Equal(ImageFit.Contain, LayerChannels.At(clip, .25).Box!.Fit);
        await CompareFrames(project, (6, 80, 45, 24, 12), (18, 80, 45, 32, 16));
        Assert.Equal(new LayerBox(120, 74, ImageFit.Contain), clip.Box);
    }

    [Fact]
    public async Task AnimatedBlackboardVector3ReachesCSharpAndShaderWithoutTruncatingZ()
    {
        const string SOURCE = """
            [Input("position", "Point")]
            public Vector3 Position { get; set; }
            [Input("offset", "Offset", 0, 0, 0)]
            public Vector3 Offset { get; set; }
            [Output("result", "Spot")]
            public Vector3 Result { get; set; }
            public void Evaluate(FrameContext frame)
            {
                Result = Position + Offset;
            }
            """;
        var input = GraphModes.Input("Point", "Vector3", 0, 0);
        var read = GraphBlackboard.Read(input, 20, 0);
        var script = NodeCatalog.Create("Code", 200, 0) with
        {
            Source = SOURCE, Ports = ScriptLanguage.Analyze(SOURCE).Ports.Select(p => p.ToNodePort()).ToArray()
        };
        script = NodeInputs.WithChannels(script, "offset", "4,-2,0.5");
        var shader = ScriptSource.Decode("spot.hlsl", """
            float3 spot;
            float4 PSMain(float4 position : SV_Position) : SV_Target {
                float2 d = abs(position.xy - spot.xy);
                float ink = max(d.x, d.y) < spot.z ? 1 : 0;
                return float4(ink, ink, ink, 1);
            }
            """).AsNode();
        var output = Subgraphs.Port(false, "Layer", "Layer", 600, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Spot", new([input, read, script, shader, output],
        [
            new(read.Id, "value", script.Id, "position"),
            new(script.Id, "result", shader.Id, "spot"),
            new(shader.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Generator };
        var key = input.Id.ToString("N");
        var clip = new Clip(Guid.NewGuid(), "Point", ClipKind.Effect, 0, 1)
        {
            Generator = new(Guid.NewGuid(), graph.Id)
            {
                Curves = [new(key, [Keyframe.FromValue(0, new(36, 22, 5.5)), Keyframe.FromValue(1, new(36, 22, 13.5))])]
            }
        };
        await CompareFrames(Project(clip, graph), (6, 40, 20, 8, 8), (18, 40, 20, 12, 12));
    }

    private static ProjectDocument Project(Clip clip, GraphAsset graph) => new("Vectors", 160, 90, new(24))
    {
        Graphs = [graph],
        Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
        Export = new(EncodeMode: HardwareMode.Cpu)
    };

    private static async Task CompareFrames(ProjectDocument document, params (int Index, int X, int Y, int Rx, int Ry)[] checks)
    {
        var root = Directory.CreateTempSubdirectory("nv-layout-vectors-");
        try
        {
            var file = ProjectStore.Open(ProjectCreationService.Create(root.FullName, document).Path);
            using var pipeline = await FramePipeline.LoadAsync(file, default, trusted: true);
            var path = Path.Combine(root.FullName, "vectors.mp4");
            await VideoExport.RunAsync(file, path, default, trusted: true);
            using var decoded = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
            using var bitmap = new SKBitmap(document.Width, document.Height);
            using var canvas = new SKCanvas(bitmap);
            foreach (var (index, x, y, rx, ry) in checks)
            {
                var draw = await pipeline.EvaluateAsync(new(index, document.FrameRate), default);
                draw(canvas);
                var image = await decoded.GetFrameAsync(index / 24d);
                for (var row = 0; row < bitmap.Height; row++)
                {
                    for (var column = 0; column < bitmap.Width; column++)
                    {
                        var inside = Math.Abs(column + .5 - x) < rx && Math.Abs(row + .5 - y) < ry;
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
}
