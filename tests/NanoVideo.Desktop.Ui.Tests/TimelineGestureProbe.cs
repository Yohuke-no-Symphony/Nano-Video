using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class TimelineGestureProbe
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1 && args is not [_, "--headless" or "--native"])
        {
            return 2;
        }
        var output = Directory.CreateDirectory(args[0]);
        var app = AppBuilder.Configure<App>();
        if (args is [_, "--headless"])
        {
            app.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
        }
        else
        {
            app.UsePlatformDetect();
        }
        app.SetupWithoutStarting();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var model = new PlaybackViewModel();
        var panel = new TimelinePanel(model);
        var window = new Window { Width = 1200, Height = 520, Content = panel, Title = "NanoVideo · Timeline" };
        var result = 1;
        window.Opened += async (_, _) =>
        {
            try
            {
                await Task.Delay(200, timeout.Token);
                Verify(window, model, output);
                await VerifyMusicAsync(window, output, timeout.Token);
                await VerifyLayerEffectsAsync(window, output, timeout.Token);
                result = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally
            {
                window.Close();
                timeout.Cancel();
            }
        };
        window.Show();
        Dispatcher.UIThread.MainLoop(timeout.Token);
        return result;
    }

    private static async Task VerifyLayerEffectsAsync(Window owner, DirectoryInfo output, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("nv-layer-probe-");
        try
        {
            var file = await NightVoyage.CreateAsync(directory.FullName, includeCode: true, token: token);
            foreach (var extract in new[] { true, false })
            {
                using var edit = LayerEffectExample.Create(file, extract);
                var dialog = new LayerEffectEditorWindow(edit);
                try
                {
                    dialog.Show(owner);
                    await edit.PreviewAsync();
                    await Task.Delay(130, token);
                    dialog.UpdateLayout();
                    Assert.True(edit.Preview != null, edit.PreviewStatus);
                    Assert.True(edit.CanSave, edit.Status);
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(dialog.Bounds.Size, 1), new(96, 96));
                    image.Render(dialog);
                    image.Save(Path.Combine(output.FullName, extract ? "extract-effect.png" : "new-effect.png"),
                        PngBitmapEncoderOptions.Default);
                    Console.WriteLine($"{edit.Title} · {edit.Summary} · {edit.Values.Length}");
                }
                finally
                {
                    dialog.Close();
                }
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static async Task VerifyMusicAsync(Window owner, DirectoryInfo output, CancellationToken token)
    {
        UiLanguage.Use("zh-CN", initialize: true);
        var directory = Directory.CreateTempSubdirectory("nv-timeline-probe-");
        try
        {
            var file = await NightVoyage.CreateAsync(directory.FullName, token: token);
            var document = file.Document;
            var sequence = document.Sequence;
            var clip = sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Kind == ClipKind.Audio);
            var replacement = document.Assets.Single(item => item.Kind == AssetKind.Audio && item.Id != clip.AssetId);
            var chapter = sequence.Markers.Single(marker => marker.Start == 8);
            var calibrated = new MusicController(Guid.NewGuid(), "96 BPM")
            {
                AssetId = replacement.Id, Beats = BeatMap.Manual(96, 0, 24)
            };
            foreach (var conflict in new[] { true, false })
            {
                var copy = sequence with
                {
                    Controllers = [.. sequence.Controllers, calibrated],
                    Markers = sequence.Markers.Where(m => conflict || m.Start != 10).ToArray()
                };
                var example = file with { Document = document with { Sequence = copy } };
                var targets = new BeatFollowTargets([], [chapter.Id], []);
                using var viewModel = new MusicReplacementViewModel(example, clip.Id, new(replacement.Id, 0, 24), targets);
                var dialog = new MusicReplacementWindow(viewModel);
                try
                {
                    dialog.Show(owner);
                    await viewModel.Pending;
                    await Task.Delay(120, token);
                    dialog.UpdateLayout();
                    Assert.True(viewModel.CanReplaceOnly, viewModel.Status);
                    Assert.Equal(!conflict, viewModel.CanSave);
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(dialog.Bounds.Size, 1), new(96, 96));
                    image.Render(dialog);
                    var fileName = conflict ? "chapter-conflict.png" : "replace-music.png";
                    image.Save(Path.Combine(output.FullName, fileName), PngBitmapEncoderOptions.Default);
                    Console.WriteLine($"Music preview · {string.Join(", ", viewModel.Moves)} · {viewModel.Status}");
                }
                finally
                {
                    dialog.Close();
                }
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static void Verify(Window window, PlaybackViewModel model, DirectoryInfo output)
    {
        var clip = new Clip(Guid.NewGuid(), "标题", ClipKind.Shape, 1, 12)
        {
            Shape = new(),
            Curves = [new("Position", [new(2, new Vector2(30, 60)), new(8, new Vector2(90, 0))]),
                new("Scale", [new(3, new Vector2(1, 1.25))])]
        };
        var track = new Track(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] };
        var audio = new Clip(Guid.NewGuid(), "配乐", ClipKind.Audio, 0, 16);
        var second = new Track(Guid.NewGuid(), "声音", TrackKind.Standard) { Clips = [audio] };
        var document = ProjectDocument.CreateDefault("编辑") with
        {
            Sequence = new() { Tracks = [track, second], Markers = [new(Guid.NewGuid(), "开场", 2, MarkerKind.Chapter)] }
        };
        var editor = model.Editor;
        var started = 0;
        var finished = 0;
        var edits = 0;
        var seeks = new List<VideoTime>();
        model.Configure(document, 24);
        model.SetPosition(10);
        editor.Show(document);
        editor.Edited += next =>
        {
            edits++;
            editor.Show(next);
        };
        model.SeekRequested += seeks.Add;
        model.ScrubStarted += () => started++;
        model.ScrubFinished += () => finished++;
        window.UpdateLayout();
        var board = window.GetVisualDescendants().OfType<TimelineBoard>().Single();
        var ruler = window.GetVisualDescendants().OfType<TimelineRuler>().Single();
        Point At(double time, double y) => board.TranslatePoint(new(TimelineBoard.HEADER +
            editor.Range.Pixel(time, ruler.Bounds.Width), y), window)!.Value;
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var up = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
        void Press(Control view, Point p) => view.RaiseEvent(new PointerPressedEventArgs(view, pointer, window, p,
            0, down, KeyModifiers.None, 1));
        void Move(Control view, Point p) => view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
            view, pointer, window, p, 1, down, KeyModifiers.None));
        void Release(Control view, Point p) => view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, window,
            p, 2, up, KeyModifiers.None, MouseButton.Left));
        void Capture(string name)
        {
            window.UpdateLayout();
            using var image = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1), new(96, 96));
            image.Render(window);
            image.Save(Path.Combine(output.FullName, name + ".png"), PngBitmapEncoderOptions.Default);
        }

        Press(board, At(20, 150));
        Move(board, At(2, 9));
        Capture("clips");
        Release(board, At(2, 9));
        Assert.Equal(2, editor.SelectedClips.Count);
        Press(board, At(20, 18));
        Release(board, At(20, 18));
        Assert.Equal(default, editor.Selection);
        editor.ToggleExpanded(track.Id);
        editor.ToggleExpanded(clip.Id);
        window.UpdateLayout();
        var first = editor.Rows.Single(row => row.Property == "Position").Top;
        var last = editor.Rows.Single(row => row.Property == "Scale").Top;
        Press(board, At(5, last + 48));
        Move(board, At(2, first + 4));
        Capture("keys");
        Release(board, At(2, first + 4));
        Assert.Equal(2, editor.SelectedKeys.Count);
        Press(board, At(3, first + 27));
        Move(board, At(4, first + 27));
        Capture("move");
        Assert.Equal(0, edits);
        Release(board, At(4, first + 27));
        Assert.Equal(1, edits);
        Assert.Equal(3, editor.Sequence.Tracks[0].Clips[0].Curves[0].Keys[0].Time, 6);
        Assert.Equal(2, editor.SelectedKeys.Count);
        Assert.Empty(seeks);
        Assert.Equal(10, model.Position);
        var point = ruler.TranslatePoint(new(editor.Range.Pixel(11, ruler.Bounds.Width), 8), window)!.Value;
        Press(ruler, point);
        Move(ruler, At(15, 120));
        Release(ruler, At(12, 15));
        Assert.Equal((1, 1), (started, finished));
        Assert.Equal(12, seeks.Last(), 6);
        Console.WriteLine($"Timeline gestures · scale={window.RenderScaling} · edits={edits} · scrubs={started}/{finished} · ruler={string.Join(',', seeks)}");
    }
}
