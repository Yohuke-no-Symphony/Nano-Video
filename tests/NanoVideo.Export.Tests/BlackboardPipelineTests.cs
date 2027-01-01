using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class BlackboardPipelineTests
{
    [Fact]
    public async Task ReaderUsesInstanceValueThenSharedDefaultInPreviewAndExport()
    {
        var input = Subgraphs.Port(true, "亮度", "Number", 0, 0, .25);
        var read = GraphBlackboard.Read(input, 0, 0);
        var shader = NodeCatalog.Create("Shader", 0, 0) with
        {
            Source = "float motion; float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return float4(motion,motion,motion,1); }"
        };
        var output = Subgraphs.Port(false, "画面", "Layer", 0, 0);
        var nodes = new NodeGraph([input, read, shader, output],
        [
            new(read.Id, "value", shader.Id, "motion"),
            new(shader.Id, "layer", output.Id, "value")
        ]);
        var graph = new GraphAsset(Guid.NewGuid(), "灰度", nodes) { Kind = GraphKind.Generator };
        Clip MakeClip(double start) => new(Guid.NewGuid(), "实例", ClipKind.Effect, start, .5)
        {
            Generator = new(Guid.NewGuid(), graph.Id)
        };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [MakeClip(0), MakeClip(.5)] };
        var project = new ProjectDocument("黑板", 64, 36, new(24))
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }, Export = new(EncodeMode: HardwareMode.Cpu)
        };
        project = EffectInputs.SetNumber(project, track.Clips[0].Generator!.Id, input.Id, .75);
        var folder = Directory.CreateTempSubdirectory("nv-board-export-");
        try
        {
            var file = ProjectStore.Open(ProjectCreationService.Create(folder.FullName, project).Path);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            async Task<int> Preview(long index)
            {
                var draw = await pipeline.EvaluateAsync(new(index, new(24)), default);
                using var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixel(32, 16).Red;
            }
            Assert.InRange(await Preview(6), 190, 192);
            Assert.InRange(await Preview(18), 63, 65);
            Assert.InRange(await Preview(6), 190, 192);
            var path = Path.Combine(folder.FullName, "out.mp4");
            await VideoExport.RunAsync(file, path, default, trusted: true);
            // Read grayscale using the declared video range to avoid the player's display transfer function.
            var decoded = Path.Combine(folder.FullName, "decoded.gray");
            await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", path, "-pix_fmt", "gray", "-f", "rawvideo", decoded);
            var frames = await File.ReadAllBytesAsync(decoded);
            Assert.Equal(24 * 64 * 36, frames.Length);
            Assert.InRange((int)frames[6 * 64 * 36], 188, 194);
            Assert.InRange((int)frames[18 * 64 * 36], 61, 67);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
