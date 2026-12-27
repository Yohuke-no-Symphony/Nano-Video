using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Scenes;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class SceneEditorTests
{
    [AvaloniaFact]
    public async Task VariantFieldDisplaysCustomNumbersAndRejectsInvalidInputBeforeApplying()
    {
        SceneDefinition scene = new(Guid.NewGuid(), "脚本场景", 0) { Variant = 739 };
        var file = new ProjectFile("variant.vmusic", ProjectDocument.CreateDefault("变体") with { Scenes = [scene] });
        Window owner = new();
        owner.Show();
        SceneEditorWindow dialog = new(file, 0);
        try
        {
            var result = dialog.ShowDialog<SceneDefinition[]?>(owner);
            var view = Assert.IsType<SceneEditorView>(dialog.Content);
            var model = Assert.IsType<SceneEditorViewModel>(dialog.DataContext);
            Render(dialog);
            var field = view.VariantBox;
            Assert.Equal("739", field.Text);
            foreach (var invalid in new[] { "", "-1", "1.5", "2147483648", "abc" })
            {
                field.Text = invalid;
                Click(dialog, view.Apply);
                Render(dialog);
                Assert.False(result.IsCompleted);
                Assert.Contains("变体编号", model.Error);
                Assert.Equal(invalid, field.Text);
            }
            field.Text = "2147483647";
            Click(dialog, view.Apply);
            var saved = Assert.Single((await result.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken))!);
            Assert.Equal(int.MaxValue, saved.Variant);
            Assert.Equal(739, Assert.Single(file.Document.Scenes).Variant);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task NewSceneWithoutArtworkSupportsNumericAndPointerAnchors()
    {
        var file = new ProjectFile("untitled.vmusic", ProjectDocument.CreateDefault("新场景"));
        Window owner = new();
        owner.Show();
        SceneEditorWindow dialog = new(file, 17.25);
        try
        {
            var result = dialog.ShowDialog<SceneDefinition[]?>(owner);
            var view = Assert.IsType<SceneEditorView>(dialog.Content);
            Render(dialog);
            Click(dialog, view.AddScene);
            Render(dialog);
            var model = Assert.IsType<SceneEditorViewModel>(dialog.DataContext);
            var scene = Assert.Single(model.Scenes);
            Assert.Equal(17.25, scene.StartValue);
            view.TitleBox.Text = "第一幕";
            view.AnchorX.Text = "0.1";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0.1, SceneDraft.Parse(scene.AnchorX));
            var area = view.Artwork.ContentBounds;
            var position = view.Artwork.TranslatePoint(new(area.X + area.Width * .75, area.Y + area.Height * .32), dialog)!.Value;
            dialog.MouseDown(position, MouseButton.Left);
            dialog.MouseUp(position, MouseButton.Left);
            Render(dialog);
            Click(dialog, view.Apply);
            var saved = Assert.Single((await result.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken))!);
            Assert.Equal("第一幕", saved.Title);
            Assert.Equal(.75f, saved.AnchorX, 3);
            Assert.Equal(.32f, saved.AnchorY, 3);
            Assert.Null(saved.ImageId);
            Assert.Equal(0, saved.Variant);
            Assert.Empty(file.Document.Scenes);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void ArtworkUsesImageCoordinatesAndDoesNotStretchToTheCanvas()
    {
        var directory = Directory.CreateTempSubdirectory("vm-scene-");
        var path = Path.Combine(directory.FullName, "图案.png");
        using (RenderTargetBitmap image = new(new PixelSize(150, 300)))
        {
            image.Save(path, PngBitmapEncoderOptions.Default);
        }

        ProjectAsset illustration = new(Guid.NewGuid(), AssetKind.Image, path, true);
        SceneDefinition section = new(Guid.NewGuid(), "竖版曲绘", 0) { ImageId = illustration.Id };
        var document = ProjectDocument.CreateDefault("舞台") with { Assets = [illustration], Scenes = [section] };
        SceneEditorWindow window = new(new(Path.Combine(directory.FullName, "舞台.vmusic"), document), 0);
        try
        {
            window.Show();
            Render(window);
            var view = Assert.IsType<SceneEditorView>(window.Content);
            var area = view.Artwork.ContentBounds;
            Assert.Equal(.5, area.Width / area.Height, 2);
            var model = Assert.IsType<SceneEditorViewModel>(window.DataContext);
            var before = Assert.Single(model.Scenes);
            Assert.Equal(illustration.Id, before.Image.Id);
            var start = view.Artwork.TranslatePoint(area.Center, window)!.Value;
            var edge = view.Artwork.TranslatePoint(area.TopRight + new Vector(36, -20), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(edge);
            window.MouseUp(edge, MouseButton.Left);
            Assert.Equal(1, SceneDraft.Parse(before.AnchorX));
            Assert.Equal(0, SceneDraft.Parse(before.AnchorY));
            Assert.Equal(.5f, section.AnchorX);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }

    [Fact]
    public void ValidationProtectsTheOriginalAndAppliesTheChronologicalOrder()
    {
        SceneDefinition original = new(Guid.NewGuid(), "原始场景", 12);
        var document = ProjectDocument.CreateDefault("图案") with { Scenes = [original] };
        SceneEditorViewModel model = new(new("test.vmusic", document), 9);
        SceneDefinition[]? confirmed = null;
        model.CloseRequested += value => confirmed = value;
        model.AddCommand.Execute(null);
        var created = model.Selected!;
        created.Start = "12";
        model.SaveCommand.Execute(null);
        Assert.Null(confirmed);
        Assert.Contains("同一起点", model.Error);
        created.Start = "9";
        created.AnchorX = "NaN";
        model.SaveCommand.Execute(null);
        Assert.Null(confirmed);
        created.AnchorX = "0.25";
        created.Transition = "-1";
        model.SaveCommand.Execute(null);
        Assert.Null(confirmed);
        created.Transition = "1.5";
        created.EndZoom = "0";
        model.SaveCommand.Execute(null);
        Assert.Null(confirmed);
        created.EndZoom = "1.2";
        created.PanY = "-0.4";
        created.Variant = "4";
        model.SaveCommand.Execute(null);
        Assert.NotNull(confirmed);
        Assert.Equal(2, confirmed.Length);
        Assert.Equal(4, confirmed[0].Variant);
        Assert.Equal(1.2f, confirmed[0].EndZoom);
        Assert.Equal(-.4f, confirmed[0].PanY);
        Assert.Equal(original, confirmed[1]);
        model.DeleteCommand.Execute(null);
        Assert.Single(model.Scenes);
        model.CancelCommand.Execute(null);
        Assert.Null(confirmed);
        Assert.Same(original, Assert.Single(document.Scenes));
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static void Click(Window window, Button button)
    {
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }
}
