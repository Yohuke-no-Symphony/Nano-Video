using NanoVideo.Pipeline;
using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PreviewBenchmarkSampler(
    SkiaFrameView view, FramePipeline pipeline, FrameRate rate, CancellationToken token)
{
    private const double PLAY_SECONDS = 5;
    private readonly double fps = (double)rate.Numerator / rate.Denominator;
    private string? backend;
    private object? readback;

    public long FrameCount { get; } = Math.Max(1,
        (long)Math.Ceiling((pipeline.Duration > 0 ? pipeline.Duration : PLAY_SECONDS) * rate.Numerator / rate.Denominator));
    public string? Backend => backend;
    public object? Readback => readback;

    public async Task<long> PresentAsync(long index, bool readPixels = false)
    {
        var acknowledged = await SubmitAsync(index, readPixels);
        return await acknowledged.WaitAsync(TimeSpan.FromSeconds(30), token);
    }

    public async Task<object> PlayAsync()
    {
        var firstIndex = Math.Max(0, (long)Math.Floor((pipeline.Duration - PLAY_SECONDS) * fps / 2));
        var expected = (long)Math.Ceiling(PLAY_SECONDS * fps);
        var submissions = new List<Task<long>>();
        var start = Stopwatch.GetTimestamp();
        var next = 0L;
        while (true)
        {
            var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            if (seconds >= PLAY_SECONDS)
            {
                break;
            }
            var index = (long)Math.Floor(seconds * fps);
            if (index < next)
            {
                var delay = Math.Min(next / fps, PLAY_SECONDS) - seconds;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(delay * 1000)), token);
                continue;
            }
            submissions.Add(await SubmitAsync((firstIndex + index) % FrameCount, false));
            next = index + 1;
        }

        // 同一刷新周期内的多次 Present 可能合并为一次绘制，只等待最后一帧。
        await submissions[^1].WaitAsync(TimeSpan.FromSeconds(30), token);
        var rendered = 0;
        var late = 0;
        foreach (var submission in submissions.Where(task => task.IsCompleted))
        {
            var completed = await submission;
            rendered++;
            if (Stopwatch.GetElapsedTime(start, completed).TotalSeconds > PLAY_SECONDS)
            {
                late++;
            }
        }
        return new
        {
            seconds = PLAY_SECONDS,
            startSeconds = firstIndex / fps,
            targetFps = fps,
            expected,
            submitted = submissions.Count,
            rendered,
            skippedBeforeSubmit = expected - submissions.Count,
            coalesced = submissions.Count - rendered,
            completedAfterWindow = late,
            dropped = expected - rendered,
            renderedWithinWindow = rendered - late,
            renderedFps = (rendered - late) / PLAY_SECONDS
        };
    }

    private async Task<Task<long>> SubmitAsync(long index, bool readPixels)
    {
        var draw = await pipeline.EvaluateAsync(new(index, rate), token);
        var completion = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Present(pipeline.Size, (canvas, context) =>
        {
            try
            {
                backend ??= context?.Backend.ToString() ?? "CPU";
                if (readPixels)
                {
                    VerifyPixels(canvas, context, draw);
                }
                else
                {
                    draw(canvas);
                }
                context?.Flush(submit: true, synchronous: true);
                completion.TrySetResult(Stopwatch.GetTimestamp());
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        });
        return completion.Task;
    }

    private void VerifyPixels(SKCanvas canvas, GRContext? context, Action<SKCanvas> draw)
    {
        var size = pipeline.Size;
        var info = new SKImageInfo(size.Width, size.Height);
        using var surface = context is null ? SKSurface.Create(info) : SKSurface.Create(context, false, info);
        draw(surface.Canvas);
        surface.Draw(canvas, 0, 0, null);
        using var row = new SKBitmap(size.Width, 1);
        if (!surface.ReadPixels(row.Info, row.GetPixels(), row.RowBytes, 0, size.Height / 2))
        {
            throw new InvalidOperationException(UiLanguage.Get("PreviewReadPixelsFailed"));
        }
        var colors = row.Pixels;
        readback = new { pixels = colors.Length, distinctColors = colors.Distinct().Count() };
    }
}
