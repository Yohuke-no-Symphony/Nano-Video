using NanoVideo.Pipeline;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rendering;

internal static class PreviewBenchmark
{
    private const int SEEK_COUNT = 37;

    public static Window Create(IClassicDesktopStyleApplicationLifetime desktop, string path, long entryTime,
        bool simplified = false)
    {
        var view = new SkiaFrameView();
        var window = new Window
        {
            Title = UiLanguage.Get("PreviewBenchmarkTitle"),
            Width = 960, Height = 540, CanResize = false, Content = view
        };
        WindowHeader.Attach(window);
        var cancel = new CancellationTokenSource();
        window.Closed += (_, _) => cancel.Cancel();
        window.Opened += async (_, _) =>
        {
            var opened = Stopwatch.GetTimestamp();
            var exitCode = 0;
            try
            {
                using var memory = new PreviewBenchmarkMemory();
                var started = Stopwatch.GetTimestamp();
                var file = await Task.Run(() => ProjectStore.Open(path), cancel.Token);
                var loaded = Stopwatch.GetTimestamp();
                using var pipeline = await Task.Run(() => FramePipeline.LoadAsync(file, cancel.Token), cancel.Token);
                var ready = Stopwatch.GetTimestamp();
                var rate = file.Document.FrameRate;
                var sampler = new PreviewBenchmarkSampler(view, pipeline, rate, cancel.Token, simplified);
                var first = await sampler.PresentAsync(0);
                var playback = await sampler.PlayAsync();
                var latencies = new double[SEEK_COUNT];
                for (var i = 0; i < SEEK_COUNT; i++)
                {
                    // Alternate seeks in both directions with a stride coprime to the sample count to cover the entire track.
                    var fraction = ((17 * i) % SEEK_COUNT + .5) / SEEK_COUNT;
                    var index = (long)(fraction * sampler.FrameCount);
                    var requested = Stopwatch.GetTimestamp();
                    var completed = await sampler.PresentAsync(index, interacting: true);
                    latencies[i] = Milliseconds(requested, completed);
                }
                Array.Sort(latencies);
                await sampler.PresentAsync(sampler.FrameCount / 2, readPixels: true);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    success = true,
                    project = Path.GetFileName(path),
                    simplified,
                    backend = sampler.Backend,
                    width = pipeline.Size.Width, height = pipeline.Size.Height,
                    previewWidth = view.Bounds.Width, previewHeight = view.Bounds.Height, scale = window.RenderScaling,
                    durationSeconds = pipeline.Duration,
                    mainToWindowOpenedMs = Milliseconds(entryTime, opened),
                    projectOpenMs = Milliseconds(started, loaded),
                    loadAndAnalysisMs = Milliseconds(loaded, ready),
                    firstFrameAfterLoadMs = Milliseconds(ready, first),
                    mainToFirstFrameMs = Milliseconds(entryTime, first),
                    playback,
                    seek = new
                    {
                        count = SEEK_COUNT,
                        p50Ms = latencies[SEEK_COUNT / 2],
                        p95Ms = latencies[(int)Math.Ceiling(SEEK_COUNT * .95) - 1],
                        maxMs = latencies[^1]
                    },
                    readback = sampler.Readback,
                    memory = memory.Report(),
                    scope = "Managed Main to preview-only window. Existing project caches retained. " +
                        "Monotonic playback and sequential seeks include evaluation, Avalonia dispatch and synchronous " +
                        "Skia completion. No audio output, pointer dispatch or display scan-out. " +
                        "Simplification applies only during playback and seeking. " +
                        "First frame and final pixel verification use exact rendering."
                }));
            }
            catch (Exception error)
            {
                exitCode = 1;
                Console.WriteLine(JsonSerializer.Serialize(new { success = false, error = error.Message }));
            }
            finally
            {
                desktop.Shutdown(exitCode);
                cancel.Dispose();
            }
        };
        return window;
    }

    internal static double Milliseconds(long start, long end) =>
        Math.Round(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds, 3);
}
