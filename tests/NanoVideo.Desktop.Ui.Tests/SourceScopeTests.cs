using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SourceScopeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-scope-");

    [AvaloniaFact]
    public async Task PianoRollDrawsNotesAndKeepsThePointerAnchorThroughZoomPanAndScrubbing()
    {
        using var source = await OpenScoreAsync();
        using var scope = new SourceScope();
        var visible = (Start: VideoTime.Zero, End: source.DurationSeconds);
        var seek = -1d;
        var completed = 0;
        scope.SeekRequested += value => seek = value;
        scope.ScrubCompleted += () => ++completed;
        scope.RangeRequested += (start, end) =>
        {
            visible = (start, end);
            scope.SetRange(start, end, false);
        };
        var window = new Window { Width = 600, Height = 280, Content = scope };
        try
        {
            scope.Show(source);
            scope.SetRange(0, 4, false);
            scope.SetPlayhead(1.5, .1, 3.8);
            window.Show();
            using var frame = Capture(window, "midi");
            Assert.Contains(frame.Pixels, p => p.Blue > 225 && p.Red > 175 && p.Blue > p.Green + 30);
            var anchor = new Point(scope.Bounds.Width / 4, 60);
            window.MouseMove(anchor);
            window.MouseDown(anchor, MouseButton.Left);
            Assert.Equal(1, seek, 5);
            var right = new Point(anchor.X * 3, 60);
            window.MouseMove(right);
            window.MouseUp(right, MouseButton.Left);
            Assert.Equal(3, seek, 5);
            Assert.Equal(1, completed);
            window.MouseWheel(anchor, new Vector(0, 2));
            Assert.Equal(1, visible.Start + (visible.End - visible.Start) / 4, 6);
            var zoomed = visible;
            window.MouseWheel(anchor, new Vector(-1, 0));
            Assert.True(visible.Start > zoomed.Start);
            Assert.Equal(zoomed.End - zoomed.Start, visible.End - visible.Start, 6);
            window.MouseDown(anchor, MouseButton.Middle);
            window.MouseMove(right);
            window.MouseUp(right, MouseButton.Middle);
            Assert.Equal(0, visible.Start, 6);
            Assert.Equal(3, seek, 5);
            Assert.Equal(1, completed);
            window.MouseWheel(anchor, new Vector(0, 100));
            Assert.Equal(1d / AudioMix.SAMPLE_RATE, visible.End - visible.Start, 10);
            window.MouseWheel(anchor, new Vector(0, -100));
            Assert.Equal((VideoTime.Zero, VideoTime.FromSeconds(4)), visible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HighDpiPlayheadStaysOnTheSourceTimestamp()
    {
        using var source = await OpenScoreAsync();
        using var scope = new SourceScope();
        var window = new Window { Width = 600, Height = 280, Content = scope };
        try
        {
            scope.Show(source);
            scope.SetPlayhead(1.5, .1, 3.8);
            window.Show();
            window.UpdateLayout();
            var size = PixelSize.FromSize(scope.Bounds.Size, 2);
            using var bitmap = new RenderTargetBitmap(size, new Vector(192, 192));
            bitmap.Render(scope);
            using var output = new MemoryStream();
            bitmap.Save(output, PngBitmapEncoderOptions.Default);
            using var pixels = SKBitmap.Decode(output.ToArray());
            var x = (int)(size.Width * 1.5 / source.DurationSeconds);
            var pixel = pixels.GetPixel(x, size.Height / 2);
            Assert.True(pixel.Red > 230 && pixel.Green > 165 && pixel.Blue < 150, pixel.ToString());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SpectrumStereoAndCompactWaveRenderAndOldRequestsCannotReplaceANewSource()
    {
        var path = Path.Combine(root.FullName, "采样.wav");
        const int RATE = AudioMix.SAMPLE_RATE;
        SourceTestAudio.Write(path, RATE, i =>
        {
            var level = Math.Sin(Math.PI * i / RATE);
            var sample = 27000 * level * Math.Sin(Math.Tau * 1250 * i / RATE);
            return ((short)sample, (short)(-sample / 2));
        });
        using var source = await OpenAsync(path);
        using var score = await OpenScoreAsync();
        using var scope = new SourceScope();
        var failures = new List<string>();
        scope.Failed += failures.Add;
        var window = new Window { Width = 600, Height = 260, Content = scope };
        try
        {
            window.Show();
            scope.Show(source);
            scope.SetRange(.2, .6, false);
            scope.SetRange(0, 1, true);
            scope.SetPlayhead(.3, .1, .75);
            await WaitAsync(scope);
            Assert.Empty(failures);
            using var full = Capture(window, "spectrum");
            Assert.Contains(full.Pixels, p => p.Green > 180 && p.Red < 150 && p.Blue > 165);
            Assert.Contains(full.Pixels, p => p.Blue > p.Red + 50 && p.Blue > 135);
            scope.SetPlayhead(.5, .2, .9);
            Assert.False(scope.IsLoading);
            scope.SetRange(.5, .5 + 64d / RATE, false);
            await WaitAsync(scope);
            using var samples = Capture(window, "samples");
            Assert.Contains(samples.Pixels, p => p.Green > 210 && p.Red < 155);
            Assert.Contains(samples.Pixels, p => p.Blue > 230 && p.Blue > p.Red + 42);
            window.Width = 280;
            window.Height = 68;
            scope.SetRange(0, 1, false);
            window.UpdateLayout();
            await WaitAsync(scope);
            using var compact = Capture(window, "compact");
            Assert.Contains(compact.Pixels, p => p.Green > 180 && p.Red < 150 && p.Blue > 165);

            scope.SetRange(.1, .9, true);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            scope.Show(score);
            source.Dispose();
            await WaitAsync(scope);
            using var switched = Capture(window, "switched");
            Assert.Contains(switched.Pixels, p => p.Blue > 225 && p.Red > 175 && p.Blue > p.Green + 30);
            Assert.Empty(failures);
            scope.Show(null);
            using var empty = Capture(window);
            Assert.Single(empty.Pixels.Distinct());
        }
        finally
        {
            window.Close();
        }
    }

    private async Task<SourcePlayer> OpenScoreAsync()
    {
        var path = Path.Combine(root.FullName, "测试.nvasset");
        await File.WriteAllTextAsync(path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":4,"TrackNames":["Piano"],"Notes":[{"Start":0.25,"End":1.2,"Track":0,"Pitch":60,"Velocity":0.472440945},{"Start":1,"End":1.5,"Track":0,"Pitch":67,"Velocity":0.677165354},{"Start":2,"End":3.25,"Track":0,"Pitch":64,"Velocity":1.0}],"BarCount":2}}""", TestContext.Current.CancellationToken);
        return await OpenAsync(path);
    }

    private Task<SourcePlayer> OpenAsync(string path)
    {
        var asset = FixtureMedia.Import(root.FullName, path);
        var file = new ProjectFile(Path.Combine(root.FullName, "scope.nvproj"), ProjectDocument.CreateDefault("显示"));
        return SourcePlayer.OpenAsync(file, asset, HardwareMode.Cpu, TestContext.Current.CancellationToken);
    }

    private static async Task WaitAsync(SourceScope scope)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(TimeSpan.FromSeconds(15));
        while (scope.IsLoading)
        {
            await Task.Delay(10, wait.Token);
        }
    }

    private static SKBitmap Capture(Window window, string? name = null)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var output = new MemoryStream();
        frame.Save(output, PngBitmapEncoderOptions.Default);
        if (name != null && Environment.GetEnvironmentVariable("NANOVIDEO_SOURCE_SCOPE_CAPTURE") is { } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), output.ToArray());
        }
        return SKBitmap.Decode(output.ToArray());
    }

    public void Dispose() => root.Delete(true);
}
