using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewEditTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-preview-");

    [AvaloniaFact]
    public async Task MovingAnimatedTextAndChangingItsContentReusePreviewUntilAudioChanges()
    {
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Text, 0, 5)
        {
            Text = new("标题"), Curves = [new(nameof(ClipTransform.Position), [new(0, new Vector2())])]
        };
        await WithPreview(clip, async (window, editor, pipeline, host) =>
        {
            editor.Seek(1);
            var track = editor.Sequence.Tracks.Single();
            editor.Transform(track, clip, clip.Transform, clip.Transform with { X = 100 }, 1);
            Assert.Equal(new Vector2(100, 0), editor.Sequence.Tracks.Single().Clips.Single().Curves.Single().Keys.Last().Vector);
            editor.ChangeText(clip.Id, "修改标题");
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Assert.Same(pipeline, editor.Pipeline);
            Assert.Equal(1, editor.Now);
            var model = (PlaybackViewModel)window.GetVisualDescendants().OfType<PreviewPanel>().Single().DataContext!;
            Assert.Null(model.PreviewTask);
            Assert.True(model.CanPlay);
            editor.Commit(s => TimelineProperties.ChangeTrack(s, track.Id, t => t with
            {
                Curves = [new(nameof(Track.Volume), [new(0, .5)])]
            }));
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Assert.NotSame(pipeline, editor.Pipeline);
            Assert.True(model.CanPlay);
        });
    }

    [AvaloniaFact]
    public async Task DragMovesRenderedLayerBeforeReleaseAndCommitsOnce()
    {
        var clip = new Clip(Guid.NewGuid(), "方块", ClipKind.Shape, 0, 5) { Shape = new(), Box = new(60, 60) };
        await WithPreview(clip, async (window, editor, pipeline, host) =>
        {
            editor.Select(new(editor.Sequence.Tracks.Single().Id, clip.Id));
            var commits = 0;
            editor.Edited += _ => commits++;
            var handles = window.GetVisualDescendants().OfType<PreviewHandles>().Single();
            var center = handles.TranslatePoint(new Rect(handles.Bounds.Size).Center, window)!.Value;
            var scale = Math.Min(handles.Bounds.Width / 640, handles.Bounds.Height / 360);
            var end = center + new Vector(120 * scale, 0);
            Assert.Equal(SKColors.White, await Pixel(320));
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove((center + end) / 2);
            window.MouseMove(end);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, commits);
            Assert.Equal(SKColors.White, await Pixel(440));
            Assert.NotEqual(SKColors.White, await Pixel(320));
            window.MouseUp(end, MouseButton.Left);
            Assert.Equal(1, commits);
            Assert.Same(pipeline, editor.Pipeline);
            Assert.Equal(120, editor.Sequence.Tracks.Single().Clips.Single().Transform.X, 4);

            IPointer? captured = null;
            handles.AddHandler(InputElement.PointerMovedEvent, (_, e) => captured = e.Pointer, handledEventsToo: true);
            window.MouseDown(end, MouseButton.Left);
            window.MouseMove(center);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SKColors.White, await Pixel(320));
            Assert.NotNull(captured);
            captured.Capture(null);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal(SKColors.White, await Pixel(440));
            Assert.Equal(1, commits);

            await Execute("Undo");
            Assert.Equal(SKColors.White, await Pixel(320));
            await Execute("Redo");
            Assert.Equal(SKColors.White, await Pixel(440));

            async Task Execute(string id)
            {
                var command = window.Commands.Single(item => item.Id == id).Command;
                await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
                await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
                Assert.Same(pipeline, editor.Pipeline);
            }

            async Task<SKColor> Pixel(int x)
            {
                var draw = await pipeline.EvaluateAsync(new(0, editor.Document.FrameRate), TestContext.Current.CancellationToken);
                using var bitmap = new SKBitmap(640, 360);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixel(x, 180);
            }
        });
    }

    [AvaloniaFact]
    public async Task PositionLabelPreviewsBeforeReleaseAndCommitsOneUndoStep()
    {
        var clip = new Clip(Guid.NewGuid(), "方块", ClipKind.Shape, 0, 5)
        {
            Shape = new(), Box = new(50, 50), Transform = new() { Position = new(0, 30) }
        };
        await WithPreview(clip, async (window, editor, pipeline, host) =>
        {
            var track = editor.Sequence.Tracks.Single();
            editor.Select(new(track.Id, clip.Id));
            var commits = 0;
            editor.Edited += _ => commits++;
            Vector2 Position() => editor.Sequence.Tracks.Single().Clips.Single().Transform.Position;
            async Task<SKColor> Pixel(int x)
            {
                var draw = await pipeline.EvaluateAsync(new(0, editor.Document.FrameRate), TestContext.Current.CancellationToken);
                using var bitmap = new SKBitmap(640, 360);
                using var canvas = new SKCanvas(bitmap);
                draw(canvas);
                return bitmap.GetPixel(x, 210);
            }
            Point Start()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var label = window.GetVisualDescendants().OfType<VectorEditor>().First(v => v.IsEffectivelyVisible).XLabel;
                label.BringIntoView();
                window.UpdateLayout();
                return label.TranslatePoint(new Rect(label.Bounds.Size).Center, window)!.Value;
            }
            var start = Start();
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 80));
            Assert.Equal(SKColors.White, await Pixel(400));
            Assert.Equal(new Vector2(80, 30), PreviewOutline.Resolve(editor, new(640, 360), Matrix.Identity)!.Value.Position);
            Assert.Equal(new Vector2(0, 30), Position());
            Assert.Equal(0, commits);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(start, MouseButton.Left);
            Assert.Equal(SKColors.White, await Pixel(320));
            Assert.NotEqual(SKColors.White, await Pixel(400));
            Assert.Null(editor.FieldPreview);
            Assert.Equal(0, commits);
            start = Start();
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start.WithX(start.X + 40));
            window.MouseMove(start.WithX(start.X + 80));
            window.MouseUp(start.WithX(start.X + 80), MouseButton.Left);
            Assert.Equal(1, commits);
            Assert.Equal(new Vector2(80, 30), Position());
            var command = window.Commands.Single(item => item.Id == "Undo").Command;
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new Vector2(0, 30), Position());
            Assert.Same(pipeline, editor.Pipeline);
        });
    }

    [AvaloniaFact]
    public async Task MovingTextOnSavedTimelineReusesResourcesOnlyWhileDurationIsUnchanged()
    {
        var clip = new Clip(Guid.NewGuid(), "文字", ClipKind.Text, 0, 2) { Text = new("文字") };
        var tail = new Clip(Guid.NewGuid(), "片尾", ClipKind.Shape, 5, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "字幕", TrackKind.Standard) { Clips = [clip, tail] };
        var project = ProjectDocument.CreateDefault("保存") with { Sequence = new() { Tracks = [track] } };
        var file = ProjectCreationService.Create(folder.FullName, project);
        using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
        var saved = ProjectStore.Persist(file).Document;
        var moved = saved with { Sequence = TimelineEdit.Move(saved.Sequence, clip.Id, track.Id, 1) };
        Assert.True(pipeline.TryUpdateVisuals(moved));
        Assert.False(pipeline.TryUpdateVisuals(moved with { Sequence = TimelineEdit.Move(moved.Sequence, tail.Id, track.Id, 8) }));
    }

    private async Task WithPreview(Clip clip, Func<MainWindow, TimelineEditorViewModel, FramePipeline, StudioHost, Task> check)
    {
        var track = new Track(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };
        var project = new ProjectDocument("预览", 640, 360, new(30)) { Sequence = new() { Tracks = [track] } };
        var file = ProjectCreationService.Create(folder.FullName, project);
        var host = new StudioHost(folder.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        try
        {
            window.Show();
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var panel = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
            var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
            await check(window, editor, Assert.IsType<FramePipeline>(editor.Pipeline), host);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }

    public void Dispose() => folder.Delete(true);
}
