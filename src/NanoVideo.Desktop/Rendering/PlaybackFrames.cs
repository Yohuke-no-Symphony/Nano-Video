using System.Diagnostics;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

/// <summary>预先录制绘制指令，在合成线程真正获得画布时按音频时钟选择画面。</summary>
internal sealed class PlaybackFrames
{
    private readonly Lock gate = new();
    private readonly Queue<PlaybackFrame> pending = [];
    private PlaybackFrame? active;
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
            return pending.TryPeek(out var next) && (!limited || next.Request.Slot.Seconds <= position + DrawLead);
        }
    }

    internal void Enqueue(PreviewRequest request, SKPicture picture, double position)
    {
        lock (gate)
        {
            if (request.Generation != generation)
            {
                Clear();
                generation = request.Generation;
            }
            // 窗口遮挡时没有绘制回调。仍然回收已过期的图像和原生缓冲。
            pending.Enqueue(new(request, picture));
            Advance(position);
        }
    }

    private void Advance(double deadline)
    {
        // 中间帧尚未到达时保持上一张已到期的画面，避免把队列中的未来帧提前显示。
        while (pending.TryPeek(out var next) && next.Request.Slot.Seconds <= deadline)
        {
            active?.Release();
            active = pending.Dequeue();
        }
    }

    internal void Draw(SKCanvas canvas, GRContext? context, long current, Func<double> clock)
    {
        var position = clock();
        PlaybackFrame borrowed;
        lock (gate)
        {
            if (generation != current)
            {
                return;
            }
            // 以较快的一侧估算完成时间。直接用均值会让低于平均耗时的帧在音频区间之前出现。
            Advance(position + DrawLead);
            if (active is null || active.Request.Token.IsCancellationRequested)
            {
                return;
            }
            borrowed = active;
            borrowed.Retain();
        }
        try
        {
            var request = borrowed.Request;
            var picture = borrowed.Picture;
            var start = Stopwatch.GetTimestamp();
            var sample = request.Sample;
            sample?.BeginDraw();
            canvas.DrawPicture(picture);
            sample?.Complete(context, destination => destination.DrawPicture(picture), clock);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            var interval = request.Slot.Interval;
            // 只按第一次合成该帧的实际成本预测。复用已上传纹理的重绘开销通常小得多。
            lock (gate)
            {
                if (generation == current && !borrowed.Drawn)
                {
                    borrowed.Drawn = true;
                    var cost = Math.Min(interval * 1.5, elapsed);
                    drawDeviation += (Math.Abs(cost - drawSeconds) - drawDeviation) / 8;
                    drawSeconds += (cost - drawSeconds) / 8;
                }
            }
        }
        finally
        {
            borrowed.Release();
        }
    }

    internal void Clear()
    {
        lock (gate)
        {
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
