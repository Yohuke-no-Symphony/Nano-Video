using SkiaSharp;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Graph;
using VisualMusic.Media.Tests;
using VisualMusic.Rendering;

namespace VisualMusic.Export.Tests;

public sealed class StarterTemplateTests
{
    [Fact]
    public void ArcTemplateStartsWithOneUnboundSceneAtTheOrigin()
    {
        using var audio = new AudioFixture();
        var library = new LibraryCatalog(audio.DirectoryPath);
        var template = Assert.Single(library.ListTemplates(), item => item.BuiltIn && item.Name == "弧形光轨舞台");
        var project = library.CreateProject(template, audio.DirectoryPath, "新舞台");
        var scene = Assert.Single(project.Document.Scenes);
        Assert.Equal(0, scene.StartSeconds);
        Assert.Null(scene.ImageId);
        Assert.Equal(.5f, scene.AnchorX);
        Assert.Equal(.5f, scene.AnchorY);
        Assert.Empty(project.Document.Scripts);
        Assert.Empty(ScriptTrust.Sources(project.Document.Graph));
    }

    [Theory]
    [InlineData("极光雪岭", "Aurora")]
    [InlineData("霓虹落日", "Sunset")]
    [InlineData("星轨日蚀", "Orbit")]
    [InlineData("棱镜隧道", "Prism")]
    [InlineData("水墨远山", "Ink")]
    [InlineData("声波等高线", "Contour")]
    public async Task ImportingOnlyMasterAudioRendersMotionAndRespondsToAmplitude(string title, string mode)
    {
        using var audio = new AudioFixture();
        using var quiet = new AudioFixture(silent: true);
        AddBroadbandSignal(audio.Path);
        var library = new LibraryCatalog(audio.DirectoryPath);
        var entry = Assert.Single(library.ListTemplates(), item => item.BuiltIn && item.Name == title);
        var empty = library.CreateProject(entry, audio.DirectoryPath, "试听");
        Assert.Empty(empty.Document.Assets);
        var graph = empty.Document.Graph!;
        Assert.Empty(ScriptTrust.Sources(graph));
        Assert.Equal(graph.Nodes.Length, new FlowProgram<object>(graph).Nodes.Length);
        Assert.All(graph.Nodes, node =>
        {
            Assert.Null(node.AssetId);
            Assert.Equal(NodeCatalog.Create(node.Kind, 0, 0).Ports, node.Ports);
        });
        var backdrop = Assert.Single(graph.Nodes, node => node.Kind == "Backdrop");
        Assert.Equal(mode, backdrop.Settings["Mode"]);
        Assert.Contains(mode, Backdrop.Modes.Keys);
        if (mode == "Orbit")
        {
            Assert.Contains(graph.Nodes, node => node.Kind == "SetVariable");
            Assert.Contains(graph.Nodes, node => node.Kind == "GetVariable");
            Assert.Contains(graph.Nodes, node => node.Kind == "LoopInput");
            Assert.Equal(24, NodeInputs.Value(Assert.Single(graph.Nodes, node => node.Kind == "For"), "count"));
        }

        var project = AssetCatalog.Import(empty, audio.Path, true);
        Assert.Empty(AssetCatalog.BindingIssues(project.Document, true));
        Assert.Equal(Assert.Single(project.Document.Assets).Id, project.Document.MasterId);
        using var pipeline = await FramePipeline.LoadAsync(project, default);
        using var silent = await FramePipeline.LoadAsync(AssetCatalog.Import(empty, quiet.Path, true), default);
        using var first = await Render(pipeline, 12);
        using var second = await Render(pipeline, 51);
        using var muted = await Render(silent, 12);
        using var again = await Render(pipeline, 12);
        Assert.True(Differences(first, second) > 100, "时间变化未反映画面运动。");
        Assert.True(Differences(first, muted) > 30, "同帧改变音频后画面变化不足。");
        Assert.Equal(0, Differences(first, again));
        Save(title, first);
    }

    [Theory]
    [InlineData("呼吸缩放")]
    [InlineData("声控微粒")]
    [InlineData("波形倒影")]
    public void ReusableGroupsCanBeInsertedTwiceWithIndependentParameters(string title)
    {
        using var input = new AudioFixture();
        var library = new LibraryCatalog(input.DirectoryPath);
        var item = Assert.Single(library.ListGroups(), entry => entry.BuiltIn && entry.Name == title);
        var first = library.InsertGroup(item, null, new([], [])).Graph!;
        var next = library.InsertGroup(item, null, first).Graph!;
        Assert.Empty(ScriptTrust.Sources(next));
        Assert.Equal(2, next.Nodes.Select(n => n.GroupId).Distinct().Count());
        Assert.Equal(first.Nodes.Length * 2, GraphCompiler.Order(next).Length);
        Assert.Equal(first.Connections.Length * 2, next.Connections.Length);
        Assert.All(next.Nodes, node => Assert.Null(node.AssetId));
    }

    private static async Task<SKBitmap> Render(FramePipeline pipeline, int index)
    {
        var draw = await pipeline.EvaluateAsync(new(index, new(60)), default);
        var pixels = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(pixels);
        draw(canvas);
        canvas.Flush();
        var colors = new HashSet<SKColor>();
        for (var y = 0; y < pixels.Height; y += 13)
        {
            for (var x = 0; x < pixels.Width; x += 13)
            {
                colors.Add(pixels.GetPixel(x, y));
            }
        }
        Assert.True(colors.Count > 100, "渲染结果缺乏可见层次。");
        Assert.Contains(colors, c => c.Alpha == 255 && Math.Max(c.Red, Math.Max(c.Green, c.Blue)) > 140);
        return pixels;
    }

    private static void AddBroadbandSignal(string path)
    {
        // 单频校准信号只点亮一两个频带。用固定种子的宽带噪声覆盖整条频谱，并改变强弱。
        using var file = File.OpenWrite(path);
        using var writer = new BinaryWriter(file);
        file.Position = 44;
        var random = new Random(712);
        var low = 0d;
        var mid = 0d;
        while (file.Position < file.Length)
        {
            var noise = 2 * random.NextDouble() - 1;
            low += .012 * (noise - low);
            mid += .12 * (noise - mid);
            var gain = file.Position < file.Length / 4 ? .91 : .26;
            var value = (short)(short.MaxValue * Math.Clamp(gain * (2.2 * low + .69 * mid + .13 * noise), -1, 1));
            writer.Write(value);
            writer.Write(value);
        }
    }

    private static int Differences(SKBitmap left, SKBitmap right)
    {
        var count = 0;
        for (var y = 0; y < left.Height; y += 7)
        {
            for (var x = 0; x < left.Width; x += 7)
            {
                if (left.GetPixel(x, y) != right.GetPixel(x, y))
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static void Save(string title, SKBitmap pixels)
    {
        if (Environment.GetEnvironmentVariable("VISUAL_MUSIC_STARTER_FRAMES") is not { Length: > 0 } path)
        {
            return;
        }
        Directory.CreateDirectory(path);
        using var image = SKImage.FromBitmap(pixels);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = new FileStream(Path.Combine(path, title + ".png"), FileMode.CreateNew);
        png.SaveTo(file);
    }
}
