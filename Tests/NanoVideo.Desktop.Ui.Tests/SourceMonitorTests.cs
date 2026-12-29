using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SourceMonitorTests
{
    [AvaloniaTheory]
    [InlineData(1700, true)]
    [InlineData(960, false)]
    public Task DoubleClickOpensASilentSourceAndItsOwnKeysWithoutMovingTheProgram(int width, bool split) =>
        WithStudio(width, async (studio, program, image, _) =>
        {
            var window = studio.Window;
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            var model = view.Model;
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Source));
            var row = tree.Model.Find(image.Id)!;
            tree.Tree.ScrollIntoView(row);
            Render(window);
            var item = Assert.IsType<ListBoxItem>(tree.Tree.ContainerFromItem(row));
            var center = item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Source));
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            for (var i = 0; i < 100 && model.Player is null && model.Error == ""; i++)
            {
                await Task.Delay(15, TestContext.Current.CancellationToken);
            }
            Render(window);
            Assert.Equal("", model.Error);
            Assert.Equal(image.Id, model.Asset?.Id);
            Assert.True(view.IsEffectivelyVisible);
            Assert.Same(window, TopLevel.GetTopLevel(view));
            var preview = Tool<PreviewPanel>(studio, WorkbenchPanel.Preview);
            Assert.Equal(split, preview.IsEffectivelyVisible && TopLevel.GetTopLevel(preview) == window);
            Assert.True(window.Workbench.Capture().IsValid());
            Assert.False(model.Playing);
            Assert.NotNull(view.Picture.Source);
            Assert.True(view.IsKeyboardFocusWithin, $"Focus {window.FocusManager.GetFocusedElement()} / {view.Bounds} / focusable {view.Focusable}");
            var old = program.Position;
            model.Seek(1.25);
            KeyTap(window, Key.I);
            model.Seek(3.25);
            KeyTap(window, Key.O);
            Assert.Equal(new SourceSelection(image.Id, 1.25, 3.25), model.Selection);
            KeyTap(window, Key.Space);
            Assert.True(model.Playing);
            Assert.False(program.Playing);
            KeyTap(window, Key.Space);
            Assert.False(model.Playing);
            Assert.Equal(old, program.Position);
            window.Workbench.Hide(WorkbenchPanel.Source);
            Render(window);
            window.ShowPanel(WorkbenchPanel.Source);
            Render(window);
            Assert.Equal(1.25, model.Selection!.In);
            Assert.True(view.IsEffectivelyVisible);
        });

    [AvaloniaFact]
    public Task NamedSelectionPlacesWithHandlesAndHasIndependentUndoAndLocalState() =>
        WithStudio(1650, async (studio, program, image, _) =>
        {
            await studio.OpenSourceAsync(image);
            var model = studio.SourceMonitor;
            model.MarkIn(1.5);
            model.MarkOut(3.25);
            var saved = studio.SaveSubclip("桥下");
            var assetCount = studio.Document.Assets.Length;
            model.ClearMarks();
            Assert.Equal(5, model.Selection!.Duration);
            Assert.Equal(saved, Assert.Single(studio.Document.Subclips));
            model.Select(saved);
            var track = studio.Document.Sequence.Tracks[0];
            program.Editor.Select(new(track.Id, track.Clips[0].Id));
            program.Seek(1);
            Assert.Equal(1, program.Position);
            await studio.PlaceSourceAsync(SourcePlacement.Insert);
            var clips = studio.Document.Sequence.Tracks.Single().Clips.OrderBy(c => c.Start).ToArray();
            Assert.Equal(3, clips.Length);
            Assert.Equal(image.Id, clips[1].AssetId);
            Assert.Equal(1.5, clips[1].SourceIn);
            Assert.Equal(1.75, clips[1].Duration);
            Assert.Equal(1, clips[1].Start);
            Assert.Equal(2.75, clips[2].Start);
            Assert.Equal(clips[1].Id, program.Editor.Selection.ClipId);
            model.ClearMarks();
            Assert.Equal(1.75, clips[1].Duration);
            Assert.Equal(assetCount, studio.Document.Assets.Length);
            await Execute(studio, "Undo");
            Assert.Single(studio.Document.Sequence.Tracks.Single().Clips);
            await Execute(studio, "UndoProject");
            Assert.Empty(studio.Document.Subclips);
            await Execute(studio, "RedoProject");
            await Execute(studio, "Save");
            model.MarkIn(.125);
            model.MarkOut(4);
            model.Seek(2);
            model.Scale = 2;
            studio.Attach(ProjectStore.Open(studio.File!.Path));
            await studio.OpenSourceAsync(studio.Document.Assets.Single(item => item.Id == image.Id));
            Assert.Equal(saved, Assert.Single(model.Subclips));
            Assert.Equal(2, model.Position);
            Assert.Equal(2, model.Scale);
            Assert.Equal(new SourceSelection(image.Id, .125, 4), model.Selection);
            model.Select(saved);
            Assert.Equal(saved.Selection, model.Selection);
        });

    [AvaloniaFact]
    public Task RapidSwitchDoesNotPublishAStaleFrameAndAudioStepsStayOnSampleBoundaries() =>
        WithStudio(1550, async (studio, _, image, audio) =>
        {
            var first = studio.OpenSourceAsync(image);
            await studio.OpenSourceAsync(audio);
            await first;
            var model = studio.SourceMonitor;
            Assert.Equal(audio.Id, model.Asset?.Id);
            Assert.Null(Tool<SourcePreviewView>(studio, WorkbenchPanel.Source).Picture.Source);
            model.Seek(100.3 / AudioMix.SAMPLE_RATE);
            model.MarkIn();
            await model.StepAsync(1);
            model.MarkOut();
            Assert.Equal(1d / AudioMix.SAMPLE_RATE, model.Selection!.Duration, 10);
            model.SetView(0, 0.001);
            model.Spectrum = true;
            await studio.OpenSourceAsync(image);
            Assert.Equal(0, model.Selection.In);
            await studio.OpenSourceAsync(audio);
            Assert.Equal(.001, model.VisibleEnd, 10);
            Assert.True(model.Spectrum);
            Assert.Equal(101d / AudioMix.SAMPLE_RATE, model.Position, 10);
        });

    [AvaloniaFact]
    public Task VideoOriginalAndAudioOnlyEditsUseOneSourceAndExclusivePlayback() =>
        WithStudio(1640, async (studio, program, _, _) =>
        {
            var path = Path.Combine(Path.GetDirectoryName(studio.File!.DirectoryPath)!, "水面.mkv");
            using var process = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
            {
                UseShellExecute = false,
                ArgumentList =
                {
                    "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=128x72:rate=10:duration=3",
                    "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=3", "-c:v", "ffv1", "-c:a", "pcm_s16le", path
                }
            })!;
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, process.ExitCode);
            var video = Assert.Single(await studio.ImportMediaAsync([path], true));
            await studio.OpenSourceAsync(video);
            var source = studio.SourceMonitor;
            Assert.True(source.MultipleStreams);
            var panel = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Assert.NotNull(panel.Picture.Source);
            source.Seek(.2);
            await source.StepAsync(1);
            Assert.Equal(.3, source.Position, 8);
            source.MarkIn();
            source.MarkOut(1.3);
            source.Muted = true;
            await source.PlayAsync(true);
            Assert.True(source.Playing);
            await Execute(studio, "Play");
            Assert.False(source.Playing);
            Assert.True(program.Playing);
            await source.PlayAsync(true);
            Assert.False(program.Playing);
            Assert.True(source.Playing);
            source.Pause();
            program.Seek(.5);
            source.Streams(SourceStreams.AudioOnly);
            await studio.PlaceSourceAsync(SourcePlacement.Place);
            var placed = Assert.Single(studio.Document.Sequence.Tracks[0].Clips);
            Assert.Equal(ClipKind.Audio, placed.Kind);
            Assert.Equal(video.Id, placed.AssetId);
            Assert.Equal(.3, placed.SourceIn, 8);
            Assert.Equal(1, placed.Duration, 8);
            Assert.Equal(3, placed.SourceDuration);
            await studio.PlaceAsync(null, 0, new([video], null, []));
            var original = Assert.Single(studio.Document.Sequence.Tracks[0].Clips);
            Assert.Equal(ClipKind.Video, original.Kind);
            Assert.True(original.IncludeAudio);
            Assert.Equal(0, original.SourceIn);
            Assert.Equal(3, original.Duration, 8);
        });

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(tool => tool.Panel == panel).Body.Content);

    private static Task Execute(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(command => command.Id == id).Command)
            .ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private static void KeyTap(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static async Task WithStudio(int width, Func<StudioController, PlaybackViewModel, ProjectAsset, ProjectAsset, Task> test)
    {
        var root = Directory.CreateTempSubdirectory("nv-source-view-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        window.Width = width;
        window.Height = 860;
        var studio = new StudioController(window, host);
        var initial = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source"));
        var path = Path.Combine(root.FullName, "街口.png");
        using (var bitmap = new RenderTargetBitmap(new(240, 135)))
        {
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
        }
        var sound = Path.Combine(root.FullName, "空镜.wav");
        SourceTestAudio.Write(sound, AudioMix.SAMPLE_RATE * 3, _ => (0, 0));
        var file = AssetCatalog.Import(AssetCatalog.Import(initial, path), sound);
        var image = file.Document.Assets.Single(a => a.Kind == AssetKind.Image);
        var audio = file.Document.Assets.Single(a => a.Kind == AssetKind.Audio);
        var clip = new Clip(Guid.NewGuid(), image.Name, ClipKind.Image, 0, 5) { AssetId = image.Id };
        var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
        ProjectStore.Save(file with { Document = file.Document with { Sequence = new() { Tracks = [track] } } });
        var saved = ProjectStore.Open(file.Path);
        try
        {
            studio.Attach(saved);
            window.Show();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Render(window);
            var program = Assert.IsType<PlaybackViewModel>(Tool<PreviewPanel>(studio, WorkbenchPanel.Preview).DataContext);
            await test(studio, program, image, audio);
        }
        finally
        {
            studio.Attach(saved);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
}
