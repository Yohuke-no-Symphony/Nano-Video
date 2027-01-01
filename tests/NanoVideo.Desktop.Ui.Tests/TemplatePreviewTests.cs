using Avalonia;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TemplatePreviewTests
{
    [AvaloniaFact]
    public async Task OnlyPackagedTemplatesAreEligibleForAutomaticPreview()
    {
        var directory = Directory.CreateTempSubdirectory("vm-preview-");
        var host = new StudioHost(directory.FullName);
        var catalog = new LibraryCatalog(directory.FullName);
        var graph = EffectGraphs.Create(GraphKind.Generator, "粒子");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "发光", ClipKind.Effect, 0, 10) { Generator = effect };
        var track = new Track(Guid.NewGuid(), "主视觉", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("测试") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }
        };
        var personal = catalog.SaveTemplate("个人", new(Path.Combine(directory.FullName, "测试.nvproj"), document));
        var model = new NewProjectViewModel(host, document, null, false);
        var dialog = new NewProjectDialog(model);
        try
        {
            dialog.Show();
            Assert.True(model.Selected!.Blank);
            Assert.Equal(4, model.Choices.Count(choice => choice.Template?.TemplateCategory == "VideoEffects"));
            Assert.Equal(8, model.Choices.Count(choice => choice.Template?.TemplateCategory == "MusicVisualization"));
            Assert.Equal(personal, Assert.Single(model.GeneralChoices, choice => choice.Template is not null).Template);
            var template = catalog.OpenTemplate(personal);
            var preview = TemplatePreview.Source(new("安全预览", "Layers", personal with { BuiltIn = true }), template);
            Assert.NotNull(preview);
            using var image = SkiaSharp.SKBitmap.Decode(await TemplatePreview.RenderAsync(preview,
                TestContext.Current.CancellationToken));
            Assert.Equal((384, 216), (image.Width, image.Height));
            dialog.Templates.SelectedItem = model.Choices.Single(choice => choice.Template == personal);
            Assert.Null(model.PreviewSource);
            Assert.Null(dialog.Thumbnail.Source);
            Assert.False(dialog.PreviewBox.IsVisible);
            dialog.Templates.SelectedItem = model.Choices.Single(choice => choice.Blank);
            Assert.Null(model.PreviewSource);
            Assert.False(dialog.PreviewBox.IsVisible);
        }
        finally
        {
            dialog.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task VideoEffectTemplatesRenderDistinctThumbnailsWithoutExternalMedia()
    {
        var directory = Directory.CreateTempSubdirectory("nv-video-thumbnails-");
        try
        {
            var catalog = new LibraryCatalog(directory.FullName);
            var videos = catalog.ListTemplates().Where(entry => entry.BuiltIn && entry.TemplateCategory == "VideoEffects").ToArray();
            Assert.Equal(4, videos.Length);
            var thumbnails = new List<byte[]>();
            foreach (var entry in videos)
            {
                var file = catalog.OpenTemplate(entry);
                Assert.Empty(file.Document.Assets);
                Assert.Empty(file.Document.Scripts);
                var preview = TemplatePreview.Source(new(entry.Name, "Layers", entry), file);
                Assert.NotNull(preview);
                var bytes = await TemplatePreview.RenderAsync(preview, TestContext.Current.CancellationToken, entry.PreviewSeconds);
                using var image = SkiaSharp.SKBitmap.Decode(bytes);
                Assert.Equal((384, 216), (image.Width, image.Height));
                var corner = image.GetPixel(0, 0);
                Assert.Contains(image.Pixels, color => color.Alpha > 0 && color != corner);
                Assert.DoesNotContain(thumbnails, previous => previous.SequenceEqual(bytes));
                thumbnails.Add(bytes);
                if (Environment.GetEnvironmentVariable("NANOVIDEO_DIALOG_CAPTURES") is { } path)
                {
                    var name = Path.GetFileNameWithoutExtension(entry.Path);
                    await File.WriteAllBytesAsync(Path.Combine(path, name + ".png"), bytes, TestContext.Current.CancellationToken);
                }
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData("Code")]
    [InlineData("Draw")]
    [InlineData("Shader")]
    public void BuiltInEntryWithCustomScriptNeverReachesTheRenderer(string kind)
    {
        var script = NodeCatalog.Create(kind, 0, 0) with { Source = "custom source" };
        var graph = EffectGraphs.Create(GraphKind.Generator, "脚本");
        var document = ProjectDocument.CreateDefault("测试") with
        {
            Graphs = [graph with { Graph = new([script], []) }],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "脚本", TrackKind.Standard)] }
        };
        ProjectChoice choice = new("自定义", "Layers", new("自定义", "template.nvproj", true, true));
        Assert.Null(TemplatePreview.Source(choice, new("template.nvproj", document)));
    }
}
