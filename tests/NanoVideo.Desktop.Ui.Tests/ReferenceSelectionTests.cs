using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ReferenceSelectionTests
{
    [AvaloniaFact]
    public void FiltersNarrowTheAllowedTypesAndKeepActionsDistinctFromReferences()
    {
        var font = new AssetChoice(0, Guid.NewGuid(), "Heading", "Assets/One.ttf", "Font") { Type = "Font" };
        var style = new AssetChoice(1, Guid.NewGuid(), "Heading", "Assets/Two.nvstyle", "TextStyle") { Type = "TextStyle" };
        var image = new AssetChoice(2, Guid.NewGuid(), "Heading", "Assets/Three.png", "Image") { Type = "Image" };
        var clear = new AssetChoice(3, null, "Clear", "", "Close") { Kind = AssetChoiceKind.Clear };
        var inherit = new AssetChoice(4, null, "Reset", "", "Refresh") { Kind = AssetChoiceKind.Inherit };
        AssetChoice[] choices = [font, style, image, clear, inherit];
        var all = new AssetSelectionViewModel(choices, 0) { Query = "t:font Heading" };
        Assert.Equal(font.Id, Assert.Single(all.Matches).Id);
        Assert.True(all.ShowFilters);
        Assert.False(clear.SameValue(inherit));
        var single = new AssetSelectionViewModel(choices, 4, ["TextStyle"]);
        Assert.False(single.ShowFilters);
        Assert.Equal(AssetChoiceKind.Inherit, single.Selected?.Kind);
        Assert.Equal([style.Id, null, null], single.Matches.Select(option => option.Id));
        single.Query = "t:Font";
        Assert.False(single.CanChoose);
        var multiple = new AssetSelectionViewModel(choices, 1, ["Font", "TextStyle"]);
        Assert.True(multiple.ShowFilters);
        multiple.Query = "t:Font t:TextStyle";
        Assert.Equal(style.Id, multiple.Selected?.Id);
        multiple.ActiveFilter = multiple.Filters.Single(filter => filter.Type == "Font");
        Assert.Equal(font.Id, Assert.Single(multiple.Matches).Id);
        multiple.ActiveFilter = multiple.Filters[0];
        multiple.Query = "";
        Assert.DoesNotContain(multiple.Matches, item => item.Id == image.Id);
        Assert.Equal(AssetChoiceKind.Inherit, multiple.Matches[^1].Kind);
    }

    [AvaloniaFact]
    public async Task ImageVideoAndMaterialFieldsOnlyApplyConfirmedCurrentSelections()
    {
        var root = Directory.CreateTempSubdirectory("nv-selection-preview-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var token = TestContext.Current.CancellationToken;
        ProjectAsset Still(string name, SKColor color)
        {
            var path = Path.Combine(root.CreateSubdirectory(name).FullName, "still.png");
            using var bitmap = new SKBitmap(80, 40);
            bitmap.Erase(color);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
            return new(Guid.NewGuid(), AssetKind.Image, path);
        }
        try
        {
            var first = Still("One", SKColors.DarkRed);
            var second = Still("Two", SKColors.Aquamarine);
            var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(root.FullName, "movie.mkv"));
            await InspectorFixtures.MakeVideo(video.Path, false, token);
            var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Standard", NodeCatalog.Create("Shader", 0, 0).Source!, [])
            {
                Path = "Assets/Standard.hlsl"
            };
            var mat = new MaterialAsset(Guid.NewGuid(), shader.Id);
            var clip = new Clip(Guid.NewGuid(), "Artwork", ClipKind.Image, 0, 1) { AssetId = first.Id };
            var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
            var hierarchy = AssetFolders.Create(ProjectDocument.CreateDefault("Preview"), AssetFolders.Root, "One");
            hierarchy = AssetFolders.Create(hierarchy, AssetFolders.Root, "Two");
            hierarchy = AssetFolders.MoveAsset(hierarchy with { Assets = [first, second] }, first.Id, hierarchy.Folders[0].Id);
            hierarchy = AssetFolders.MoveAsset(hierarchy, second.Id, hierarchy.Folders[1].Id);
            var file = FixtureMedia.Create(root.FullName, new ProjectDocument("Preview", 320, 180, new(30))
            {
                Sequence = new() { Tracks = [track] }, Assets = [first, second, video], Scripts = [shader],
                Folders = hierarchy.Folders, AssetFolderIds = hierarchy.AssetFolderIds,
                Resources = [new(mat.Id, "Assets/Standard.nvmat", JsonSerializer.Serialize(mat))]
            });
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
            var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            AssetReferencePicker Field(string name) => Assert.Single(inspector.GetVisualDescendants().OfType<AssetReferencePicker>(),
                picker => picker.Picker.Name == name);
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);

            void Click(string field, string name)
            {
                var control = Field(field);
                control.BringIntoView();
                Render(window);
                var button = control.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Render(window);
            }

            AssetSelectionWindow Open(string field)
            {
                Click(field, "BrowseAsset");
                var dialog = Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
                Render(dialog);
                WindowHeaderAssertions.Check(dialog);
                return dialog;
            }

            const string SOURCE = "InspectorClipSource";
            var original = studio.Document;
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            assets.Model.Search = "t:Shader";
            assets.Model.Selected = assets.Model.Find(shader.Id);
            window.Workbench.Hide(WorkbenchPanel.Assets);
            var source = Field(SOURCE);
            Click("ContentMaterial", "AssetPreviewField");
            Assert.Empty(window.OwnedWindows.OfType<AssetSelectionWindow>());
            Assert.Equal("t:Shader", assets.Model.Search);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Assets));
            Click(SOURCE, "AssetPreviewField");
            Assert.True(assets.IsEffectivelyVisible);
            Assert.Empty(window.OwnedWindows.OfType<AssetSelectionWindow>());
            Assert.Same(source, Field(SOURCE));
            Assert.Same(original, studio.Document);
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.Equal(shader.Id, assets.Model.Selected?.Id);
            Assert.False(assets.Model.Searching);
            Assert.True(assets.Model.Find(first.Id)!.IsPinged);
            var dialog = Open(SOURCE);
            var model = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            var options = model.Matches.Where(item => item.Name == "still.png").ToArray();
            Assert.Equal(2, options.Length);
            Assert.NotEqual(options[0].Path, options[1].Path);
            Assert.NotEqual(options[0].ShortDetail, options[1].ShortDetail);
            Assert.Equal(first.Id, model.Selected?.Id);
            var preview = dialog.FindControl<AssetThumbnail>("LargePreview")!;
            await Until(dialog, () => preview.Source is not null, token);
            Assert.Equal(80, preview.Source!.Size.Width);
            Assert.False(Assert.Single(((Panel)preview.Parent!).Children.OfType<WorkbenchIcon>()).IsVisible);
            dialog.Width = dialog.MinWidth;
            Render(dialog);
            WindowHeaderAssertions.Check(dialog);
            Assert.True(dialog.Search.IsFocused);
            dialog.Search.Text = "movie";
            Render(dialog);
            Assert.Equal(video.Id, Assert.Single(model.Matches).Id);
            await Until(dialog, () => preview.Source?.Size.Width == 128, token);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Render(window);
            Assert.Same(original, studio.Document);
            Assert.Empty(window.OwnedWindows.OfType<AssetSelectionWindow>());

            var field = Field(SOURCE);
            var small = Assert.Single(field.GetVisualDescendants().OfType<AssetThumbnail>());
            await Until(window, () => small.Source is not null, token);
            Assert.Equal(first.Id, Assert.IsType<AssetChoice>(small.DataContext).Id);
            Assert.False(Assert.Single(((Panel)small.Parent!).Children.OfType<WorkbenchIcon>()).IsVisible);
            dialog = Open(SOURCE);
            model = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            model.Query = "Two" + Path.DirectorySeparatorChar;
            Render(dialog);
            Assert.Equal(second.Id, model.Selected?.Id);
            Assert.Same(original, studio.Document);
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(window, () => Current().AssetId == second.Id, token);
            Assert.Null(small.Source);
            var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
            await undo.ExecuteAsync(null);
            Render(window);
            Assert.Equal(first.Id, Current().AssetId);

            dialog = Open("ContentMaterial");
            model = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            Assert.DoesNotContain(model.Matches, item => item.Id == video.Id);
            model.Query = ".nvmat";
            Render(dialog);
            Assert.Equal(mat.Id, model.Selected?.Id);
            var sphere = dialog.FindControl<AssetThumbnail>("LargePreview")!;
            await Until(dialog, () => sphere.Source is not null, token);
            Assert.Equal(sphere.Source!.Size.Width, sphere.Source.Size.Height);
            dialog.FindControl<Button>("Confirm")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(window, () => Current().ContentMaterial?.Material?.MaterialId == mat.Id, token);
            await undo.ExecuteAsync(null);
            Render(window);
            Assert.Null(Current().ContentMaterial);

            dialog = Open(SOURCE);
            model = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            model.Query = "Two" + Path.DirectorySeparatorChar;
            Render(dialog);
            editor.Select(new(track.Id));
            Render(window);
            dialog.FindControl<Button>("Confirm")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(window);
            Assert.Equal(first.Id, Current().AssetId);
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }

    [Fact]
    public async Task PreviewCacheUsesVersionAndSizeAndNeverKeepsACanceledOrFailedDecode()
    {
        var cache = new ReferencePreviewCache();
        var token = TestContext.Current.CancellationToken;
        var count = 0;
        Task<byte[]> RenderBytes() => Task.FromResult(new byte[] { checked((byte)++count) });
        var first = await cache.ReadAsync("one", 96, RenderBytes, token);
        Assert.Same(first, await cache.ReadAsync("one", 96, RenderBytes, token));
        Assert.NotSame(first, await cache.ReadAsync("two", 96, RenderBytes, token));
        Assert.NotSame(first, await cache.ReadAsync("one", 512, RenderBytes, token));
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.ReadAsync("failed", 96,
            () => throw new InvalidDataException(), token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.ReadAsync("canceled", 96, () =>
        {
            canceled.Cancel();
            return RenderBytes();
        }, canceled.Token));
        await cache.ReadAsync("canceled", 96, RenderBytes, token);
        await cache.ReadAsync("failed", 96, RenderBytes, token);
        Assert.Equal(6, count);
    }

    private static async Task Until(Window window, Func<bool> done, CancellationToken token)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            Render(window);
            if (done())
            {
                return;
            }
            await Task.Delay(15, token);
        }
        var preview = window.FindControl<AssetThumbnail>("LargePreview");
        Assert.Fail(preview is null ? "Field did not update" : $"Preview failed: {ToolTip.GetTip(preview)}");
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
    }
}
