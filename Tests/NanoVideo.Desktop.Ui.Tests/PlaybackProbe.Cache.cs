using System.Text.Json;
using Avalonia;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // Verify pixels separately. Replay the same recording twice and exclude readback and comparison from playback timing.
    private static async Task CompareCacheAsync(MainWindow window, ProjectFile file, CancellationToken token)
    {
        var panel = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body;
        var view = panel.GetVisualDescendants().OfType<SkiaFrameView>().Single();
        using var pipeline = await FramePipeline.LoadAsync(file, token, true);
        var size = pipeline.Size;
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var expected = new SKBitmap(info);
        using var actual = new SKBitmap(info);
        long? initial = new SkiaOptions().MaxGpuResourceSizeBytes;
        var baseline = initial ?? throw new InvalidOperationException("No default Skia cache budget.");
        foreach (var index in new[] { 0, 60, 61, 89, 60 })
        {
            var profile = new PreviewRender();
            var request = new PreviewRequest(pipeline, new(index, file.Document.FrameRate), token, 0, profile, null, 0, false);
            var frame = new PlaybackFrame(request, await PlaybackFrames.PrepareAsync(request));
            try
            {
                if (!frame.CanPrecompose)
                {
                    throw new InvalidOperationException("Expected full resolution and all effects.");
                }
                long configured = 0;
                Task? preparation = null;
                await OnWindowGpu(context =>
                {
                    var device = PreviewGpuCache.GetDevice(context);
                    configured = context.GetResourceCacheLimit();
                    if (device == 0 || configured <= baseline)
                    {
                        throw new InvalidOperationException("A Metal preview with automatic 4K cache sizing is required.");
                    }
                    try
                    {
                        context.SetResourceCacheLimit(baseline);
                        Draw(context, expected, false);
                    }
                    finally
                    {
                        context.SetResourceCacheLimit(configured);
                    }
                    var worker = new MetalPlaybackCompositor(device, configured);
                    worker.Submit(frame);
                    preparation = worker.FinishAsync();
                });
                // Read back on the window context after destroying the producer. Direct drawing would mask failures.
                await preparation!.WaitAsync(token);
                await OnWindowGpu(context => Draw(context, actual, true));
                var reference = expected.GetPixelSpan();
                var result = actual.GetPixelSpan();
                if (!reference.SequenceEqual(result))
                {
                    var changed = 0;
                    var peak = 0;
                    var worst = 0;
                    for (var i = 0; i < reference.Length; i++)
                    {
                        var delta = Math.Abs(reference[i] - result[i]);
                        if (delta > peak)
                        {
                            peak = delta;
                            worst = i;
                        }
                        if (delta > 0)
                        {
                            changed++;
                        }
                    }
                    var x = worst / 4 % info.Width;
                    var y = worst / 4 / info.Width;
                    if (Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE") is { } path)
                    {
                        Directory.CreateDirectory(path);
                        File.WriteAllBytes(Path.Combine(path, "expected.bgra"), reference.ToArray());
                        File.WriteAllBytes(Path.Combine(path, "actual.bgra"), result.ToArray());
                    }
                    throw new InvalidDataException($"Frame {index}: {changed} channel differences, largest {peak} at ({x}, {y}), {expected.GetPixel(x, y)} to {actual.GetPixel(x, y)}.");
                }
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    index, size.Width, size.Height, baseline, configured, comparedBytes = info.BytesSize
                }));
            }
            finally
            {
                frame.Release();
            }

            void Draw(GRContext context, SKBitmap bitmap, bool prepared)
            {
                using var surface = SKSurface.Create(context, false, info)
                    ?? throw new InvalidOperationException("Could not allocate a full-resolution GPU surface.");
                surface.Canvas.Clear();
                if (!prepared)
                {
                    surface.Canvas.DrawPicture(frame.Picture);
                }
                else if (!frame.Draw(surface.Canvas, context))
                {
                    throw new InvalidOperationException("The composited texture was not used.");
                }
                if (!surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
                {
                    throw new InvalidOperationException("Could not read GPU pixels.");
                }
            }
        }

        Task OnWindowGpu(Action<GRContext> draw)
        {
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = 0;
            view.Present(size, (_, context) =>
            {
                if (Interlocked.Exchange(ref started, 1) != 0)
                {
                    return;
                }
                try
                {
                    draw(context ?? throw new InvalidOperationException("Missing GPU context."));
                    finished.SetResult();
                }
                catch (Exception error)
                {
                    finished.SetException(error);
                }
            });
            return finished.Task;
        }
    }
}
