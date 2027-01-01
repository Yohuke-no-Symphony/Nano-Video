using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PrecompositionRenderTests
{
    [Theory]
    [InlineData("")]
    [InlineData("namespace Lighting;")]
    [InlineData("using System; namespace Lighting;")]
    public void ClonedNestedScriptCompilesAsAnIndependentType(string declaration)
    {
        var source = $$"""
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            using Controls;
            {{declaration}}
            [NodeMenu("测试/亮度")]
            public sealed class Brightness
            {
                [Output("value", "亮度")]
                public double Value { get; set; }

                public void Evaluate(FrameContext frame)
                {
                    Value = Gain.Default;
                }
            }
            """;
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "亮度", source, []) { Path = "Assets/Scripts/Brightness.cs" };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "辅助",
            "namespace Controls; public static class Gain { public const double Default = 0.5; }", [])
        {
            Path = "Assets/Scripts/Gain.cs"
        };
        var graph = new GraphAsset(Guid.NewGuid(), "灯光", new([code.AsNode()], [])) { Kind = GraphKind.Filter };
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 2)
        {
            Text = new("曲名"), Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var child = TimelineFiles.Prepare(new("", ProjectDocument.CreateDefault("标题"))).Document with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "图层", TrackKind.Standard) { Clips = [clip] }] },
            Graphs = [graph], Scripts = [code, helper]
        };
        var nested = new Clip(Guid.NewGuid(), "预合成", ClipKind.Composition, 0, 2) { CompositionId = child.TimelineId };
        var parent = TimelineFiles.Create(child, "节目") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "图层", TrackKind.Standard) { Clips = [nested] }] }
        };
        var copied = TimelineFiles.Create(parent, "副本", parent.TimelineId);
        var clone = Assert.Single(copied.Scripts, s => s.Id != code.Id && s.Label == code.Label);
        var dependency = Assert.Single(copied.Scripts, s => s.Id != helper.Id && s.Label == helper.Label);
        var changed = dependency with { Source = dependency.Source.Replace("0.5", "0.75") };
        var standalone = ProjectScripts.Compile([clone, changed], TestContext.Current.CancellationToken);
        Assert.True(standalone.Success, standalone.Message);
        var project = ProjectScripts.Compile([code, clone, helper, changed], TestContext.Current.CancellationToken);
        Assert.True(project.Success, project.Message);
        Assert.NotEqual(project.Scripts[0].TypeName, project.Scripts[1].TypeName);
        Assert.Contains("0.5", project.Scripts[2].Source);
    }

    [Fact]
    public async Task ChildCanvasIsTransparentAndEachInstanceKeepsItsOwnFieldsAcrossSeeks()
    {
        var root = Directory.CreateTempSubdirectory("nano-composition-");
        try
        {
            var token = TestContext.Current.CancellationToken;
            var file = ProjectCreationService.Create(root.FullName, new("组合", 16, 16, new(24)));
            foreach (var color in new[] { SKColors.Red, SKColors.Green })
            {
                var path = Path.Combine(root.FullName, color + ".png");
                using var bitmap = new SKBitmap(8, 8);
                bitmap.Erase(color);
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, png.ToArray());
                file = AssetCatalog.Import(file, path);
            }
            var source = new Clip(Guid.NewGuid(), "图片", ClipKind.Image, .5, 2)
            {
                FieldName = "角色", Box = new(8, 8), AssetId = file.Document.Assets[0].Id
            };
            var child = file.Document with
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "图片", TrackKind.Standard) { Clips = [source] }] }
            };
            var parent = TimelineFiles.Create(child, "节目");
            var a = new Clip(Guid.NewGuid(), "甲", ClipKind.Composition, 0, 1)
            {
                CompositionId = child.TimelineId, Speed = 2
            };
            var b = a with
            {
                Id = Guid.NewGuid(), Start = 1, SourceIn = .5,
                ImageOverrides = new() { [source.Id] = file.Document.Assets[1].Id }
            };
            var blue = new Clip(Guid.NewGuid(), "背景", ClipKind.Shape, 0, 2)
            {
                Shape = new() { Fill = 0xFF0000FF }
            };
            parent = parent with
            {
                FrameRate = new(60), Width = 32, Height = 32,
                Sequence = new()
                {
                    Tracks =
                    [
                        new(Guid.NewGuid(), "预合成", TrackKind.Standard) { Clips = [a, b] },
                        new(Guid.NewGuid(), "背景", TrackKind.Standard) { Clips = [blue] }
                    ]
                }
            };
            ProjectStore.Save(file with { Document = parent });
            using var pipeline = await FramePipeline.LoadAsync(ProjectStore.Open(file.Path), token);
            foreach (var (frame, color) in new[] { (14, SKColors.Blue), (15, SKColors.Red), (60, SKColors.Green), (15, SKColors.Red) })
            {
                var draw = await pipeline.EvaluateAsync(new(frame, new(60)), token);
                using var output = new SKBitmap(32, 32);
                using var canvas = new SKCanvas(output);
                draw(canvas);
                Assert.Equal(SKColors.Blue, output.GetPixel(1, 1));
                Assert.Equal(color, output.GetPixel(16, 16));
            }
            Assert.False(pipeline.Mix.HasAudio);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
