using NanoVideo.Pipeline;
using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PreviewBenchmarkSampler(
    SkiaFrameView view, IPreviewSession pipeline, FrameRate rate, CancellationToken token, bool simplified = false)
{
    private const double PLAY_SECONDS = 5;
    private readonly double fps = (double)rate.Numerator / rate.Denominator;
    private string? backend;
    private object? readback;

    public long FrameCount { get; } = Math.Max(1,
        (long)Math.Ceiling((pipeline.Duration > 0 ? pipeline.Duration : PLAY_SECONDS) * rate.Numerator / rate.Denominator));
    public string? Backend => backend;
    public object? Readback => readback;

    public async Task<long> PresentAsync(long index, bool readPixels = false, bool interacting = false)
    {
        var acknowledged = await SubmitAsync(index, readPixels, interacting);
        return await acknowledged.WaitAsync(TimeSpan.FromSeconds(30), token);
    }

    public async Task<object> PlayAsync()
    {
        var firstIndex = Math.Max(0, (long)Math.Floor((pipeline.Duration - PLAY_SECONDS) * fps / 2));
        var expected = (long)Math.Ceiling(PLAY_SECONDS * fps);
        var submissions = new List<(long Requested, Task<long> Completion)>();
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
            var requested = Stopwatch.GetTimestamp();
            var submitted = await SubmitAsync((firstIndex + index) % FrameCount, false, true);
            submissions.Add((requested, submitted));
            next = index + 1;
        }

        // Multiple Present calls may coalesce into a single draw per refresh. Wait only for the last frame.
        await submissions[^1].Completion.WaitAsync(TimeSpan.FromSeconds(30), token);
        var latencies = new List<double>(submissions.Count);
        var late = 0;
        foreach (var (requested, submission) in submissions.Where(item => item.Completion.IsCompleted))
        {
            var completed = await submission;
            latencies.Add(PreviewBenchmark.Milliseconds(requested, completed));
            if (Stopwatch.GetElapsedTime(start, completed).TotalSeconds > PLAY_SECONDS)
            {
                late++;
            }
        }
        latencies.Sort();
        var rendered = latencies.Count;
        return new
        {
            seconds = PLAY_SECONDS,
            startSeconds = firstIndex / fps,
            targetFps = fps,
            expected,
            submitted = submissions.Count,
            rendered,
            p50Ms = latencies[(int)Math.Ceiling(rendered * .5) - 1],
            p95Ms = latencies[(int)Math.Ceiling(rendered * .95) - 1],
            maxMs = latencies[^1],
            skippedBeforeSubmit = expected - submissions.Count,
            coalesced = submissions.Count - rendered,
            completedAfterWindow = late,
            dropped = expected - rendered,
            renderedWithinWindow = rendered - late,
            renderedFps = (rendered - late) / PLAY_SECONDS
        };
    }

    private async Task<Task<long>> SubmitAsync(long index, bool readPixels, bool interacting)
    {
        var request = simplified && interacting ? new PreviewRender { Simplified = true } : null;
        var draw = await pipeline.EvaluatePreviewAsync(new(index, rate), token, request);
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
        var checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(row.GetPixelSpan()));
        readback = new { pixels = colors.Length, distinctColors = colors.Distinct().Count(), checksum };
    }
}
