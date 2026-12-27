using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Startup;
using VisualMusic.Desktop.Studio;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class TemplatePreviewTests
{
    [AvaloniaFact]
    public async Task NativeTemplatesUseRealFramesAndChangingToPersonalClearsThePreview()
    {
        var directory = Directory.CreateTempSubdirectory("vm-preview-");
        var host = new StudioHost(directory.FullName);
        var catalog = new LibraryCatalog(directory.FullName);
        var document = ProjectDocument.CreateDefault("测试") with { Graph = NodeCatalog.Default() };
        var personal = catalog.SaveTemplate("个人", new(Path.Combine(directory.FullName, "测试.vmusic"), document));
        var model = new NewProjectViewModel(host, document, null, false);
        var dialog = new NewProjectDialog(model);
        try
        {
            dialog.Show();
            var templates = model.Choices.Where(choice => choice.Template?.BuiltIn == true).ToArray();
            Assert.NotEmpty(templates);
            var files = new HashSet<string>();
            foreach (var choice in templates)
            {
                dialog.Templates.SelectedItem = choice;
                var source = model.PreviewSource;
                Assert.NotNull(source);
                Assert.Empty(source.Document.Assets);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                while (dialog.Thumbnail.Source is null)
                {
                    await Task.Delay(10, deadline.Token);
                }
                Assert.Equal(new PixelSize(384, 216), Assert.IsType<Bitmap>(dialog.Thumbnail.Source).PixelSize);
                Assert.Contains("主音轨", model.InputSummary);
                if (source.Document.Graph!.Nodes.Any(node => node.Kind == "Midi"))
                {
                    Assert.Contains("MIDI", model.InputSummary);
                }
                if (source.Document.Graph!.Nodes.Any(node => node.Kind == "Image"))
                {
                    Assert.Contains("曲绘", model.InputSummary);
                }
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                using var frame = dialog.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("VISUAL_MUSIC_DIALOG_CAPTURES") is { } path)
                {
                    frame.Save(Path.Combine(path, $"{choice.Name}.png"), PngBitmapEncoderOptions.Default);
                }
                using var image = new MemoryStream();
                Assert.IsType<Bitmap>(dialog.Thumbnail.Source).Save(image, PngBitmapEncoderOptions.Default);
                files.Add(Convert.ToBase64String(image.ToArray()));
            }
            Assert.True(files.Count > 1);
            dialog.Templates.SelectedItem = model.Choices.Single(choice => choice.Template == personal);
            Assert.Null(model.PreviewSource);
            Assert.Null(dialog.Thumbnail.Source);
            Assert.False(dialog.PreviewBox.IsVisible);
            dialog.Templates.SelectedItem = templates[0];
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
        var document = ProjectDocument.CreateDefault("测试") with { Graph = new([script], []) };
        ProjectChoice choice = new("自定义", "Layers", new("自定义", "template.vmusic", true, true));
        Assert.Null(TemplatePreview.Source(choice, new("template.vmusic", document)));
    }
}
