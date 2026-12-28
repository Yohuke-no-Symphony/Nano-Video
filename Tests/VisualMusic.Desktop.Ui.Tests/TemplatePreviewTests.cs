using Avalonia;
using Avalonia.Headless.XUnit;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Startup;
using VisualMusic.Desktop.Studio;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class TemplatePreviewTests
{
    [AvaloniaFact]
    public async Task BlankAndPersonalTemplatesHideLegacyChoicesAndDoNotRunCode()
    {
        var directory = Directory.CreateTempSubdirectory("vm-preview-");
        var host = new StudioHost(directory.FullName);
        var catalog = new LibraryCatalog(directory.FullName);
        var graph = EffectGraphs.Create(GraphKind.Generator, "粒子");
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id);
        var clip = new Clip(Guid.NewGuid(), "发光", ClipKind.Effect, 0, 10) { Generator = effect };
        var track = new Track(Guid.NewGuid(), "主视觉", TrackKind.Visual) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("测试") with
        {
            Graphs = [graph], Sequence = new() { Tracks = [track] }
        };
        var personal = catalog.SaveTemplate("个人", new(Path.Combine(directory.FullName, "测试.vmusic"), document));
        var model = new NewProjectViewModel(host, document, null, false);
        var dialog = new NewProjectDialog(model);
        try
        {
            dialog.Show();
            Assert.True(model.Selected!.Blank);
            Assert.DoesNotContain(model.Choices, choice => choice.Template?.BuiltIn == true);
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
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "脚本", TrackKind.Visual)] }
        };
        ProjectChoice choice = new("自定义", "Layers", new("自定义", "template.vmusic", true, true));
        Assert.Null(TemplatePreview.Source(choice, new("template.vmusic", document)));
    }
}
