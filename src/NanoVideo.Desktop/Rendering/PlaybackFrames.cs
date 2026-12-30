using System.Diagnostics;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

/// <summary>预先录制绘制指令，在合成线程真正获得画布时按音频时钟选择画面。</summary>
internal sealed class PlaybackFrames
{
    private readonly Lock gate = new();
    private readonly Queue<PlaybackFrame> pending = [];
    private PlaybackFrame? active;
    private MetalPlaybackCompositor? compositor;
    private double drawSeconds;
    private double drawDeviation;
    private long generation;

    internal static Task<SKPicture> PrepareAsync(PreviewRequest request) =>
        request.Pipeline.RecordPreviewAsync(request.Frame, request.Token, request.Profile, request.NextSourceFrame);

    private double DrawLead => Math.Max(0, drawSeconds - 2 * drawDeviation);

    internal bool NeedsRefresh(double position, bool limited)
    {
        lock (gate)
        {
            // 入队也会淘汰过期帧。即使队首是未来帧，也要让窗口先画出已到期的 active。
            if (active is { Drawn: false } && active.Request.Slot.Seconds <= position)
            {
                return true;
            }
            return pending.TryPeek(out var next) && (!limited || next.Request.Slot.Seconds <= position + DrawLead);
        }
    }

    internal void Enqueue(PreviewRequest request, SKPicture picture, double position)
    {
        PlaybackFrame? retired;
        lock (gate)
        {
            if (request.Generation != generation)
            {
                Clear();
                generation = request.Generation;
            }
            // 窗口遮挡时没有绘制回调。仍然回收已过期的图像和原生缓冲。
            var entry = new PlaybackFrame(request, picture);
            pending.Enqueue(entry);
            compositor?.Submit(entry);
            retired = Advance(position);
        }
        retired?.Release();
    }

    private PlaybackFrame? Advance(double deadline)
    {
        PlaybackFrame? retired = null;
        // 中间帧尚未到达时保持上一张已到期的画面，避免把队列中的未来帧提前显示。
        while (pending.TryPeek(out var next) && next.Request.Slot.Seconds <= deadline)
        {
            if (retired is null)
            {
                retired = active;
            }
            else
            {
                // 同一次追帧中略过的图片没有进入绘制，及时归还缓冲。
                active?.Release();
            }
            active = pending.Dequeue();
        }
        return retired;
    }

    internal void Draw(SKCanvas canvas, GRContext? context, long current, Func<double> clock)
    {
        var position = clock();
        PlaybackFrame? retired = null;
        PlaybackFrame? borrowed = null;
        try
        {
            lock (gate)
            {
                if (generation != current)
                {
                    return;
                }
                // 以较快的一侧估算完成时间。直接用均值会让低于平均耗时的帧在音频区间之前出现。
                retired = Advance(position + DrawLead);
                if (active is null || active.Request.Token.IsCancellationRequested)
                {
                    return;
                }
                borrowed = active;
                borrowed.Retain();
                var device = PreviewGpuCache.GetDevice(context);
                if (device != 0 && context is not null && borrowed.CanPrecompose && PlaybackFrame.FitsCanvas(canvas.TotalMatrix))
                {
                    var budget = context.GetResourceCacheLimit();
                    if (compositor is null)
                    {
                        compositor = new(device, budget);
                        foreach (var entry in pending)
                        {
                            compositor.Submit(entry);
                        }
                    }
                    else
                    {
                        compositor.SetBudget(budget);
                    }
                }
            }
            var request = borrowed.Request;
            var start = Stopwatch.GetTimestamp();
            var sample = request.Sample;
            sample?.BeginDraw();
            var prepared = borrowed.Draw(canvas, context);
            if (sample is { Draws: 0 })
            {
                sample.PreparedTextureUsed = prepared;
            }
            sample?.Complete(context, destination => borrowed.Draw(destination, context), clock);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            var interval = request.Slot.Interval;
            // 只按第一次合成该帧的实际成本预测。复用已上传纹理的重绘开销通常小得多。
            lock (gate)
            {
                if (generation == current && !borrowed.Drawn)
                {
                    borrowed.Drawn = true;
                    // 纹理已经合成完成。不可把诊断用的 GPU 等待计入下一帧的提前量。
                    if (prepared)
                    {
                        drawSeconds = 0;
                        drawDeviation = 0;
                        return;
                    }
                    var cost = Math.Min(interval * 1.5, elapsed);
                    drawDeviation += (Math.Abs(cost - drawSeconds) - drawDeviation) / 8;
                    drawSeconds += (cost - drawSeconds) / 8;
                }
            }
        }
        finally
        {
            borrowed?.Release();
            // 最后一次释放可能归还整帧图像或原生材质缓冲。不要阻塞选帧锁或推迟新画面的绘制。
            retired?.Release();
        }
    }

    internal void Clear()
    {
        lock (gate)
        {
            compositor?.Stop();
            compositor = null;
            active?.Release();
            active = null;
            while (pending.TryDequeue(out var entry))
            {
                entry.Release();
            }
            drawSeconds = 0;
            drawDeviation = 0;
        }
    }
}
