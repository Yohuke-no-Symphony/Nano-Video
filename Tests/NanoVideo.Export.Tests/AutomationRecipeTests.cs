using NanoVideo.Pipeline;
using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class AutomationRecipeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-automation-");
    private const int WIDTH = 640;
    private const int HEIGHT = 360;
    private static readonly SKColor teal = new(42, 216, 192);
    private static readonly SKColor orange = new(255, 152, 66);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SilentCliExportMatchesSeekingAndExpectedPositionsColorsAndOpacity(bool includeSilentAudio)
    {
        var directory = root.FullName;
        var file = ProjectCreationService.Create(directory, new("运动控制", WIDTH, HEIGHT, new(30)));
        if (includeSilentAudio)
        {
            using var fixture = new AudioFixture(3, silent: true);
            var silentAudio = Path.Combine(directory, "静音.wav");
            File.Move(fixture.Path, silentAudio);
            file = ExportTools.AddAudioClip(file, silentAudio, 3);
        }
        file = AssetCatalog.Import(file, Tile(directory, "青块", teal), out var first, null, default);
        file = AssetCatalog.Import(file, Tile(directory, "橙块", orange), out var second, null, default);
        var graph = BuildGraph(first.Id, second.Id);
        Assert.Empty(ScriptSources.Enumerate(graph));
        var generator = new GraphAsset(Guid.NewGuid(), "运动", graph) { Kind = GraphKind.Generator };
        var visual = new Track(Guid.NewGuid(), "运动轨", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "运动控制", ClipKind.Effect, 0, 3) { Generator = new(Guid.NewGuid(), generator.Id) }]
        };
        var sequence = file.Document.Sequence with { Tracks = [visual, .. file.Document.Sequence.Tracks] };
        ProjectStore.Save(file with { Document = file.Document with { Graphs = [generator], Sequence = sequence } });
        file = ProjectStore.Open(file.Path);
        var movie = Path.Combine(directory, "运动控制.mp4");
        await ExportFromCliAsync(file.Path, movie);
        using var probe = await ExportTools.ProbeAsync(movie);
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = Assert.Single(streams, stream => stream.GetProperty("codec_type").GetString() == "video");
        Assert.Equal(WIDTH, video.GetProperty("width").GetInt32());
        Assert.Equal(HEIGHT, video.GetProperty("height").GetInt32());
        Assert.Equal("30/1", video.GetProperty("avg_frame_rate").GetString());
        Assert.Equal("90", video.GetProperty("nb_frames").GetString());
        var audio = streams.Where(stream => stream.GetProperty("codec_type").GetString() == "audio");
        if (includeSilentAudio)
        {
            Assert.Single(audio);
        }
        else
        {
            Assert.Empty(audio);
        }

        int[] samples = [0, 6, 12, 18, 24, 30, 44, 45, 60, 89];
        var select = string.Join("+", samples.Select(n => $"eq(n\\,{n})"));
        var raw = Path.Combine(directory, "frames.bgra");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-xerror", "-i", movie, "-vf", "select=" + select,
            "-fps_mode", "passthrough", "-pix_fmt", "bgra", "-f", "rawvideo", raw);
        var frames = await File.ReadAllBytesAsync(raw);
        Assert.Equal(samples.Length * WIDTH * HEIGHT * 4, frames.Length);
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        using var preview = new SKBitmap(WIDTH, HEIGHT, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(preview);
        var delivery = Environment.GetEnvironmentVariable("NANOVIDEO_AUTOMATION_DIR");
        foreach (var index in samples.Reverse())
        {
            var render = await pipeline.EvaluateAsync(new(index, file.Document.FrameRate), default);
            render(canvas);
            var offset = Array.IndexOf(samples, index) * preview.ByteCount;
            CheckFrame(index, x => preview.GetPixel(x, HEIGHT / 2), 2);
            CheckFrame(index, x =>
            {
                var p = offset + (HEIGHT / 2 * WIDTH + x) * 4;
                return new(frames[p + 2], frames[p + 1], frames[p]);
            }, 12);
        }
        if (includeSilentAudio && !string.IsNullOrWhiteSpace(delivery))
        {
            var render = await pipeline.EvaluateAsync(new(45, file.Document.FrameRate), default);
            render(canvas);
            using var png = preview.Encode(SKEncodedImageFormat.Png, 100);
            var copy = ProjectCreationService.Create(delivery, file.Document, file);
            File.Copy(movie, Path.Combine(copy.DirectoryPath, Path.GetFileName(movie)));
            File.WriteAllBytes(Path.Combine(copy.DirectoryPath, "预览.png"), png.ToArray());
        }
    }

    private static NodeGraph BuildGraph(Guid first, Guid second)
    {
        var time = Node("Time", "时间", 0, 180);
        var ease = Node("Remap", "淡入", 230, 0, ("Operation", "SmoothStep"), ("inMin", "6"), ("inMax", "30"));
        var distance = Node("Math", "位移", 460, 0, ("Operation", "Multiply"), ("b", "192"));
        var a = Node("Image", "青块", 230, 470) with { AssetId = first };
        var b = Node("Image", "橙块", 230, 360) with { AssetId = second };
        var compare = Node("Compare", "换色时刻", 230, 230, ("Operation", "GreaterOrEqual"), ("b", "45"));
        var branch = Node("LayerBranch", "换色", 460, 280);
        var move = Node("Transform", "移动", 690, 80);
        var spacing = Node("Remap", "展开", 230, 600, ("inMin", "30"), ("inMax", "60"), ("outMin", "64"), ("outMax", "94"));
        var write = Node("SetVariable", "写入间距", 460, 620, ("Name", "间距"));
        var read = Node("GetVariable", "读取间距", 690, 540, ("Name", "间距"));
        var loop = Node("LoopInput", "循环输入", 690, 390, ("Name", "队列"));
        var offset = Node("Math", "副本位移", 920, 350, ("Operation", "Multiply"));
        var decrease = Node("Math", "递减不透明度", 920, 520, ("Operation", "Subtract"), ("b", "0.15"));
        var copy = Node("Transform", "复制", 1150, 120);
        var repeat = Node("For", "For 循环", 1380, 120, ("Name", "队列"), ("count", "4"), ("initial", "1"));
        var output = Subgraphs.Port(false, "画面输出", "Layer", 1610, 120);
        return new([time, ease, distance, a, b, compare, branch, move, spacing, write, read, loop, offset, decrease,
            copy, repeat, output],
        [
            new(time.Id, "frame", ease.Id, "value"), new(ease.Id, "value", distance.Id, "a"),
            new(distance.Id, "value", move.Id, "x"), new(ease.Id, "value", move.Id, "opacity"),
            new(time.Id, "frame", compare.Id, "a"), new(compare.Id, "value", branch.Id, "condition"),
            new(a.Id, "layer", branch.Id, "false"), new(b.Id, "layer", branch.Id, "true"),
            new(branch.Id, "layer", move.Id, "input"),
            new(time.Id, "frame", spacing.Id, "value"), new(spacing.Id, "value", write.Id, "value"),
            new(loop.Id, "index", offset.Id, "a"), new(read.Id, "value", offset.Id, "b"),
            new(loop.Id, "accumulator", decrease.Id, "a"), new(decrease.Id, "value", repeat.Id, "next"),
            new(move.Id, "layer", copy.Id, "input"), new(offset.Id, "value", copy.Id, "x"),
            new(loop.Id, "accumulator", copy.Id, "opacity"), new(copy.Id, "layer", repeat.Id, "item"),
            new(repeat.Id, "layer", output.Id, "value")
        ]);
    }

    private static VisualNode Node(string kind, string label, int x, int y, params (string Key, string Value)[] settings) =>
        NodeCatalog.Create(kind, x, y) with { Label = label, Settings = settings.ToDictionary(s => s.Key, s => s.Value) };

    private static void CheckFrame(int frame, Func<int, SKColor> pixel, int tolerance)
    {
        var t = Math.Clamp((frame - 6) / 24d, 0, 1);
        var amount = t * t * (3 - 2 * t);
        var spacing = 64 + Math.Clamp(frame - 30, 0, 30);
        var color = frame < 45 ? teal : orange;
        for (var i = 0; i < 4; i++)
        {
            var x = 64 + (int)(192 * amount) + i * spacing;
            var alpha = amount * (1 - i * .15);
            var sample = pixel(x);
            Assert.InRange(Math.Abs(sample.Red - (15 + (color.Red - 15) * alpha)), 0, tolerance);
            Assert.InRange(Math.Abs(sample.Green - (18 + (color.Green - 18) * alpha)), 0, tolerance);
            Assert.InRange(Math.Abs(sample.Blue - (23 + (color.Blue - 23) * alpha)), 0, tolerance);
            if (alpha > 0)
            {
                double Brightness(int p) => frame < 45 ? pixel(p).Green - 18 : pixel(p).Red - 15;
                var span = Enumerable.Range(x - 30, 61).Where(p => Brightness(p) > Brightness(x) / 2).ToArray();
                Assert.InRange(span.First(), x - 25, x - 23);
                Assert.InRange(span.Last(), x + 22, x + 24);
            }
        }
    }

    private static string Tile(string directory, string name, SKColor color)
    {
        using var bitmap = new SKBitmap(WIDTH, HEIGHT);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        canvas.DrawRoundRect(40, 156, 48, 48, 12, 12, paint);
        var path = Path.Combine(directory, name + ".png");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static async Task ExportFromCliAsync(string project, string output)
    {
        var executable = OperatingSystem.IsWindows() ? "NanoVideo.Desktop.exe" : "NanoVideo.Desktop";
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, executable))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { "--export", project, output }
        };
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
    }

    public void Dispose() => root.Delete(true);
}
