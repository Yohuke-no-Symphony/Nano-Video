using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialTexturePreviewTests
{
    [AvaloniaFact]
    public async Task VideoTextureIsSampledInTheMaterialInspectorAndPickerAndReplacedWhenFileChanges()
    {
        var root = Directory.CreateTempSubdirectory("nv-material-poster-");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        try
        {
            var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(root.FullName, "poster.mkv"));
            await InspectorFixtures.MakeVideo(video.Path, false, token);
            var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid()) { Textures = new() { ["detail"] = video.Id } };
            var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1) { Shape = new() };
            var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
            var project = new ProjectDocument("Preview", 160, 90, new(30))
            {
                Assets = [video], Sequence = new() { Tracks = [track] },
                Resources = [new(material.Id, "Assets/Poster.nvmat", JsonSerializer.Serialize(material))],
                Scripts = [new(material.ShaderId, "Shader", "Poster", """
                    Texture2D<float4> detail;
                    SamplerState pointSampler;
                    float4 PSMain() : SV_Target
                    {
                        return detail.Sample(pointSampler, float2(.16, .04));
                    }
                    """, []) { Path = "Assets/Poster.hlsl" }]
            };
            await using var app = new McpStudioFixture(project, trustFixture: true);
            app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
            var studio = app.Studio;
            var window = studio.Window;
            var before = studio.Document;
            await studio.ResourceCommandAsync("Open", material.Id);
            window.ShowPanel(WorkbenchPanel.Properties);
            async Task<AssetChoice> Loaded(Window owner, string name)
            {
                while (true)
                {
                    Dispatcher.UIThread.RunJobs();
                    owner.UpdateLayout();
                    using var frame = owner.CaptureRenderedFrame();
                    if (owner.GetVisualDescendants().OfType<AssetThumbnail>()
                        .FirstOrDefault(item => item.Name == name && item.Source is not null) is { } view)
                    {
                        return Assert.IsType<AssetChoice>(view.DataContext);
                    }
                    await Task.Delay(20, token);
                }
            }
            var sample = await Loaded(window, "MaterialSample");
            var bytes = await Task.Run(() => sample.Preview!(480, token), token);
            Assert.Same(bytes, await Task.Run(() => sample.Preview!(480, token), token));
            using var image = SKBitmap.Decode(bytes);
            Assert.Equal((480, 180), (image.Width, image.Height));
            var color = image.GetPixel(240, 90);
            Assert.True(color.Red > 200 && color.Blue < 45 && color.Green < 45, color.ToString());
            var local = FixtureMedia.Resolve(app.Studio.File!, video);
            File.SetLastWriteTimeUtc(local, File.GetLastWriteTimeUtc(local).AddSeconds(5));
            Assert.NotSame(bytes, await Task.Run(() => sample.Preview!(480, token), token));

            var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(item =>
                item.Panel == WorkbenchPanel.Timeline).Body.Content);
            Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, clip.Id));
            window.UpdateLayout();
            var picker = window.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(item => item.Picker.Name == "ContentMaterial");
            picker.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "BrowseAsset")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
            Assert.IsType<AssetSelectionViewModel>(dialog.DataContext).Query = "Poster.nvmat";
            var entry = await Loaded(dialog, "LargePreview");
            Assert.Equal(material.Id, entry.Id);
            using var square = SKBitmap.Decode(await Task.Run(() => entry.Preview!(480, token), token));
            Assert.Equal((480, 480), (square.Width, square.Height));
            Assert.Equal(color, square.GetPixel(240, 240));
            dialog.Close();
            Assert.Same(before, studio.Document);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
