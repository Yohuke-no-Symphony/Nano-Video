using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetGridTests
{
    [AvaloniaFact]
    public void ZoomReflowsVisibleItemsAndPreservesSelectionAndKeyboardNavigation()
    {
        var view = new AssetTreeView();
        var document = ProjectDocument.CreateDefault("Tiles") with
        {
            Resources = Enumerable.Range(0, 500).Select(i => new ProjectResource(Guid.NewGuid(), $"Assets/{i:D3}.txt")).ToArray()
        };
        view.Model.SetContext(document, null);
        view.Model.TwoColumns = true;
        var window = new Window { Width = 560, Height = 480, Content = view };
        try
        {
            window.Show();
            var slider = view.GetVisualDescendants().OfType<Slider>().Single();
            Assert.Equal(64, slider.Value);
            var rows = view.Model.Visible;
            ListBoxItem Cell(int index) => Assert.IsType<ListBoxItem>(view.Tree.ContainerFromItem(rows[index]));
            Point Origin(int index) => Cell(index).TranslatePoint(default, view.Tree)!.Value;
            slider.Value = 16;
            Render(window);
            Assert.True(Origin(1).Y > Origin(0).Y);
            view.Tree.SelectedItems!.Add(rows[0]);
            view.Tree.SelectedItems.Add(rows[1]);
            slider.Value = 64;
            Render(window);
            Assert.Equal(Origin(0).Y, Origin(1).Y);
            Assert.True(Origin(1).X > Origin(0).X);
            Assert.Equal(2, view.Tree.SelectedItems.Count);
            Assert.InRange(view.Tree.GetRealizedContainers().Count(), 2, 100);
            var columns = Enumerable.Range(0, rows.Length).TakeWhile(i => Origin(i).Y == Origin(0).Y).Count();
            var small = Cell(0).Bounds.Height;
            view.Tree.SelectedItems.Clear();
            view.Tree.SelectedItem = rows[0];
            Cell(0).Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.Same(rows[1], view.Tree.SelectedItem);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Assert.Same(rows[columns + 1], view.Tree.SelectedItem);
            var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
            var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
            var end = slider.TranslatePoint(new Point(slider.Bounds.Width, slider.Bounds.Height / 2), window)!.Value;
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Render(window);
            Assert.Equal(128, view.Model.ThumbnailSize);
            Assert.True(Cell(0).Bounds.Height > small);
            Assert.True(Origin(columns - 1).Y > Origin(0).Y);
            view.Ping(rows[^1]);
            Render(window);
            Assert.InRange(Origin(rows.Length - 1).Y, 0, view.Tree.Bounds.Height);
            Assert.Same(rows[columns + 1], view.Tree.SelectedItem);
            slider.Value = 96;
            Render(window);
            Assert.InRange(Origin(rows.Length - 1).Y, 0, view.Tree.Bounds.Height);
            view.Model.Selected = rows[^1];
            slider.Value = 16;
            Render(window);
            Assert.InRange(Origin(rows.Length - 1).Y, 0, view.Tree.Bounds.Height);
            Assert.Same(rows[^1], view.Tree.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AudioImageAndVideoLoadOnlyInGridAndRemainSharpAcrossZoom()
    {
        var root = Directory.CreateTempSubdirectory("nv-grid-");
        var view = new AssetTreeView();
        var window = new Window { Width = 820, Height = 520, Content = view };
        var token = TestContext.Current.CancellationToken;
        ProjectAsset Media(string name, AssetKind kind) => new(Guid.NewGuid(), kind, Path.Combine(root.FullName, name), true);
        try
        {
            var audio = Media("a.wav", AssetKind.Audio);
            var still = Media("b.png", AssetKind.Image);
            var video = Media("c.mkv", AssetKind.Video);
            var bad = Media("d.png", AssetKind.Image);
            SourceTestAudio.Write(audio.Path, 48000, i => ((short)(i % 15000), 0));
            using var image = new SKBitmap(400, 200);
            image.Erase(SKColors.Orange);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(still.Path, data.ToArray(), token);
            await File.WriteAllTextAsync(bad.Path, "not an image", token);
            await InspectorFixtures.MakeVideo(video.Path, false, token);
            view.Model.SetContext(ProjectDocument.CreateDefault("Media") with { Assets = [audio, still, video, bad] }, null);
            view.Model.TwoColumns = true;
            window.Show();
            var slider = view.GetVisualDescendants().OfType<Slider>().Single();
            slider.Value = 16;
            Render(window);
            Assert.DoesNotContain(view.Tree.GetVisualDescendants().OfType<AssetThumbnail>(), t => t.IsEffectivelyVisible);
            slider.Value = 64;
            Render(window);
            AssetThumbnail Thumbnail(ProjectAsset asset) => Assert.Single(view.Tree.ContainerFromItem(view.Model.Find(asset.Id)!)!
                .GetVisualDescendants().OfType<AssetThumbnail>());
            var media = new[] { audio, still, video };
            for (var attempt = 0; attempt < 300 && (media.Any(item => Thumbnail(item).Source is null) ||
                ToolTip.GetTip(Thumbnail(bad)) is null); attempt++)
            {
                await Task.Delay(20, token);
                Render(window);
            }
            Assert.All(media, item => Assert.NotNull(Thumbnail(item).Source));
            Assert.Equal(new Size(64, 32), Thumbnail(still).Bounds.Size);
            Assert.Equal(new Size(256, 128), Thumbnail(still).Source!.Size);
            Assert.Equal(new Size(128, 72), Thumbnail(video).Source!.Size);
            Assert.Null(Thumbnail(bad).Source);
            Assert.NotNull(ToolTip.GetTip(Thumbnail(bad)));
            Assert.Contains(view.Tree.ContainerFromItem(view.Model.Find(bad.Id)!)!.GetVisualDescendants(),
                control => control is WorkbenchIcon { Kind: "Image", IsEffectivelyVisible: true });
            var sources = media.Select(item => Thumbnail(item).Source).ToArray();
            slider.Value = 128;
            Render(window);
            Assert.Equal(sources, media.Select(item => Thumbnail(item).Source));
            Assert.Equal(new Size(128, 64), Thumbnail(still).Bounds.Size);
            view.Model.TwoColumns = false;
            Render(window);
            Assert.False(slider.IsEffectivelyVisible);
            Assert.DoesNotContain(view.Tree.GetVisualDescendants().OfType<AssetThumbnail>(), t => t.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task RecycledCellsUseTheCurrentPreviewAfterScrollingAndFiltering()
    {
        var root = Directory.CreateTempSubdirectory("nv-grid-");
        var view = new AssetTreeView();
        var window = new Window { Width = 460, Height = 350, Content = view };
        var token = TestContext.Current.CancellationToken;
        ProjectAsset CreateImage(string name, int width)
        {
            var path = Path.Combine(root.FullName, name);
            using var bitmap = new SKBitmap(width, 48);
            bitmap.Erase(SKColors.Teal);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
            return new ProjectAsset(Guid.NewGuid(), AssetKind.Image, path, true);
        }
        async Task CheckPreview(ProjectAsset asset, int width)
        {
            Render(window);
            var container = Assert.IsType<ListBoxItem>(view.Tree.ContainerFromItem(view.Model.Find(asset.Id)!));
            var preview = container.GetVisualDescendants().OfType<AssetThumbnail>().Single();
            for (var attempt = 0; attempt < 100 && preview.Source is null; attempt++)
            {
                await Task.Delay(20, token);
                Render(window);
            }
            Assert.True(preview.IsEffectivelyVisible);
            Assert.Equal(new Size(width, 48), preview.Source?.Size);
        }
        try
        {
            var first = CreateImage("a-first.png", 96);
            var last = CreateImage("z-last.png", 32);
            view.Model.SetContext(ProjectDocument.CreateDefault("Scroll") with
            {
                Assets = [first, last],
                Resources = Enumerable.Range(0, 100).Select(i => new ProjectResource(Guid.NewGuid(), $"Assets/b{i:D3}.txt")).ToArray()
            }, null);
            view.Model.TwoColumns = true;
            view.Model.ThumbnailSize = 80;
            window.Show();
            await CheckPreview(first, 96);
            Assert.Null(view.Tree.ContainerFromItem(view.Model.Find(last.Id)!));
            view.Ping(view.Model.Find(last.Id)!);
            await CheckPreview(last, 32);
            Assert.Null(view.Tree.ContainerFromItem(view.Model.Find(first.Id)!));
            view.Model.Search = "a-first";
            await CheckPreview(first, 96);
            view.Model.Search = "b001";
            Render(window);
            Assert.DoesNotContain(view.Tree.GetVisualDescendants().OfType<AssetThumbnail>(), t => t.IsEffectivelyVisible);
            view.Model.Search = "z-last";
            await CheckPreview(last, 32);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var capture = window.CaptureRenderedFrame();
    }
}
