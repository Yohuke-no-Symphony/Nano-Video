using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VfxPreviewInteractionTests
{
    [AvaloniaTheory]
    [InlineData(nameof(PreviewQuality.Full), 1)]
    [InlineData(nameof(PreviewQuality.Quarter), 4)]
    public async Task MouseScrubReleaseAndPlaybackPauseReplaceSimplifiedParticlesWithExactFrames(string quality, int divisor)
    {
        var root = Directory.CreateTempSubdirectory("nv-vfx-interaction-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, PreviewQuality = quality });
        var studio = new StudioController(window, host);
        var token = TestContext.Current.CancellationToken;
        try
        {
            var effect = ComponentCatalog.Get(EffectRole.VisualEffect).Create(Guid.NewGuid(), VfxPresets.All[2].Id);
            var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 8)
            {
                Text = new("Motion") { FontSize = 24 }, Effects = [effect],
                Curves = [new("Position", [new(0, default(Vector2)), new(5, new Vector2(16, 8))])]
            };
            var project = new ProjectDocument("Preview", 320, 180, new(30))
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] }] }
            };
            window.Show();
            studio.Attach(ProjectCreationService.Create(root.FullName, project));
            await host.Tasks.DrainAsync(token);
            window.ShowPanel(WorkbenchPanel.Preview);
            window.ShowPanel(WorkbenchPanel.Timeline);
            using var initial = window.CaptureRenderedFrame();
            var panel = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
            var model = Assert.IsType<PlaybackViewModel>(panel.DataContext);
            var toggle = panel.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.Name == "SimplifiedPreview");
            var ruler = window.GetVisualDescendants().OfType<TimelineRuler>().Single();
            Point At(double time) => ruler.TranslatePoint(new(model.Editor.Range.Pixel(time, ruler.Bounds.Width), 8), window)!.Value;

            async Task<(long Index, SKColor[] Pixels)> Presented(bool simplified, Action request)
            {
                var result = new TaskCompletionSource<(long, SKColor[])>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Inspect(PreviewSample sample)
                {
                    if (sample.Render.Simplified != simplified)
                    {
                        return;
                    }
                    sample.Inspect = (_, draw) =>
                    {
                        using var bitmap = new SKBitmap(project.Width, project.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                        using var canvas = new SKCanvas(bitmap);
                        draw(canvas);
                        result.TrySetResult((sample.Index, bitmap.Pixels));
                    };
                }
                studio.PreviewRequested += Inspect;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    request();
                    while (!result.Task.IsCompleted)
                    {
                        using var rendered = window.CaptureRenderedFrame();
                        await Task.Delay(10, timeout.Token);
                    }
                    // The render callback posts the displayed quality back to the UI thread.
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(simplified, model.ShowingSimplified);
                    Assert.Equal(divisor, model.PreviewDivisor);
                    return await result.Task;
                }
                finally
                {
                    studio.PreviewRequested -= Inspect;
                }
            }

            Assert.True(model.CanPlay, model.Status);
            Assert.False(model.SimplifiedPreview);
            var samples = new List<PreviewSample>();
            studio.PreviewRequested += samples.Add;
            var released = await Presented(false, () =>
            {
                model.BeginScrub();
                model.Seek(.25);
                model.Seek(.5);
                model.EndScrub();
            });
            studio.PreviewRequested -= samples.Add;
            Assert.Equal(released.Index, samples.Last().Index);
            Assert.All(samples.SkipLast(1), sample => Assert.Equal(0, sample.Submitted));
            var baseline = await Presented(false, () => model.Seek(2));
            var click = toggle.TranslatePoint(new Rect(toggle.Bounds.Size).Center, window)!.Value;
            window.MouseMove(click);
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            Assert.True(model.SimplifiedPreview);
            Assert.False(model.ShowingSimplified);
            var pressed = await Presented(true, () => window.MouseDown(At(1), MouseButton.Left));
            var drag = await Presented(true, () => window.MouseMove(At(2)));
            Assert.NotEqual(pressed.Index, drag.Index);
            var stopped = await Presented(false, () => window.MouseUp(At(2), MouseButton.Left));
            Assert.Equal(drag.Index, stopped.Index);
            Assert.NotEqual(drag.Pixels, stopped.Pixels);
            Assert.Equal(baseline.Index, stopped.Index);
            Assert.Equal(baseline.Pixels, stopped.Pixels);
            await Presented(true, model.Toggle);
            Assert.True(model.Playing);
            await Presented(false, model.Toggle);
            Assert.False(model.Playing);
            Assert.True(model.SimplifiedPreview);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }
}
