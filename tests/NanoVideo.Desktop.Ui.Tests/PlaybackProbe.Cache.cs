using System.Text.Json;
using Avalonia;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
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
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var view = panel.GetVisualDescendants().OfType<SkiaFrameView>().Single();
        using var pipeline = await FramePipeline.LoadAsync(file, token, true);
        var size = pipeline.Size;
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var expected = new SKBitmap(info);
        using var actual = new SKBitmap(info);
        long? initial = new SkiaOptions().MaxGpuResourceSizeBytes;
        var baseline = initial ?? throw new InvalidOperationException("No default Skia cache budget.");
        await OnWindowGpu(VerifyTextureLifetime);
        MetalPlaybackCompositor? worker = null;
        var reused = 0;
        try
        {
            foreach (var index in new[] { 0, 60, 61, 62, 89 })
            {
                await CompareFrameAsync(index, false);
            }
            await CompareFrameAsync(60, true);
            if (reused == 0)
            {
                throw new InvalidOperationException("No 4K texture was reused during the comparison.");
            }
        }
        finally
        {
            if (worker is not null)
            {
                await worker.FinishAsync();
            }
        }

        async Task CompareFrameAsync(int index, bool stop)
        {
            var profile = new PreviewRender();
            var sample = new PreviewSample(index, profile);
            var request = new PreviewRequest(pipeline, new(index, file.Document.FrameRate), token, 0, profile, sample, 0, false);
            var frame = new PlaybackFrame(request, await PlaybackFrames.PrepareAsync(request));
            try
            {
                if (!frame.CanPrecompose)
                {
                    throw new InvalidOperationException("Expected full resolution and all effects.");
                }
                long configured = 0;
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
                    worker ??= new MetalPlaybackCompositor(device, configured);
                    worker.Submit(frame, request.Slot.Seconds - request.Slot.Interval);
                });
                // Reuse the queue, then read the reverse seek after destroying the producer context.
                if (stop)
                {
                    await worker!.FinishAsync().WaitAsync(token);
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                while (!frame.HasComposite)
                {
                    await Task.Delay(2, timeout.Token);
                }
                if (sample.ReusedTexture)
                {
                    reused++;
                }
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
                    index, size.Width, size.Height, baseline, configured, sample.ReusedTexture, comparedBytes = info.BytesSize,
                    sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(result))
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

    private static void VerifyTextureLifetime(GRContext context)
    {
        var device = PreviewGpuCache.GetDevice(context);
        if (device == 0)
        {
            throw new InvalidOperationException("Texture sharing requires one Metal device.");
        }
        using var pool = new MetalTexturePool(device);
        var size = new SKSizeI(16, 9);
        var first = pool.Rent(size, out _);
        using var window = first.Borrow(context) ?? throw new InvalidOperationException("Window import failed.");
        using var mirror = first.Borrow(context) ?? throw new InvalidOperationException("Mirror import failed.");
        first.ReleaseReference();
        window.Dispose();
        var second = pool.Rent(size, out var busy);
        if (busy || ReferenceEquals(first, second) || first.IsClosed)
        {
            throw new InvalidOperationException("A mirror still owns the first texture.");
        }
        second.ReleaseReference();
        var third = pool.Rent(size, out var reused);
        if (!reused || !ReferenceEquals(second, third))
        {
            throw new InvalidOperationException("An idle texture was not reused.");
        }
        third.ReleaseReference();
        var resized = pool.Rent(new(9, 16), out var wrongShape);
        if (wrongShape || !third.IsClosed)
        {
            throw new InvalidOperationException("The previous canvas survived a size change.");
        }
        pool.Dispose();
        resized.ReleaseReference();
        if (!resized.IsClosed || first.IsClosed)
        {
            throw new InvalidOperationException("Stopping must release idle textures and preserve active readers.");
        }
    }
}
