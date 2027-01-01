using System.Diagnostics;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Export.Worker;

internal sealed class GpuExportFrames : IDisposable
{
    private readonly GpuRenderSession session;
    private readonly SKImageInfo info;
    private readonly GpuTexture?[] ring;
    private readonly ExportProfile? profile;

    private GpuExportFrames(GpuRenderSession session, SKImageInfo info, ExportBufferPlan plan,
        bool queueConversion, ExportProfile? profile)
    {
        this.session = session;
        this.info = info;
        Plan = plan;
        QueueConversion = queueConversion;
        this.profile = profile;
        if (profile is not null)
        {
            profile.GpuAdapter = session.Adapter;
        }
        // The converter borrows the last input until the next push or final drain.
        ring = new GpuTexture[plan.BufferCount + (queueConversion ? 1 : 0)];
    }

    internal nint Device => session.Device;
    internal ExportBufferPlan Plan { get; }
    internal bool QueueConversion { get; }
    internal GpuFrameSource Bind(Func<FrameContext, CancellationToken, Task<SKPicture>> record) =>
        new(Device, Plan, (frame, token) => RenderAsync(frame, record, token), QueueConversion);

    internal static bool SupportsTextures(VideoExportSettings settings) =>
        settings.EncodeMode != HardwareMode.Cpu && !settings.Alpha &&
        settings.RateControl != VideoRateControl.Quality && VideoExportCapabilities.Get(settings.Codec).Hardware;

    internal static GpuExportFrames? Open(VideoExportSettings settings, SKImageInfo info, long budget,
        ExportProfile? profile)
    {
        if (!SupportsTextures(settings))
        {
            return null;
        }
        var session = GpuRenderSession.TryCreate(budget, out var reason);
        if (session is not null)
        {
            try
            {
                // Check actual target format and size before opening a hardware-only frame stream.
                using var target = session.Render(info, static _ => { });
                var plan = new ExportBufferPlan(1, Overlap: budget >= 2L * info.BytesSize &&
                    Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_SERIAL") != "1");
                var queue = plan.Overlap && GpuRenderSession.MaxPendingFrames > 1 &&
                    budget >= (plan.BufferCount + 1L) * info.BytesSize && ExportEncoder.SupportsGpuQueue;
                return new(session, info, plan, queue, profile);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or EntryPointNotFoundException)
            {
                session.Dispose();
                reason = error.Message;
            }
        }
        if (profile is not null)
        {
            profile.GpuFallbackReason = reason;
        }
        return null;
    }

    private async Task<(nint Texture, Task Ready)> RenderAsync(FrameContext frame,
        Func<FrameContext, CancellationToken, Task<SKPicture>> record, CancellationToken token)
    {
        var index = frame.FrameIndex % ring.Length;
        ring[index]?.Dispose();
        ring[index] = null;
        using var scope = session.Activate();
        using var commands = await record(frame, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var start = profile is null ? 0 : Stopwatch.GetTimestamp();
        var result = Plan.Overlap
            ? session.Submit(info, canvas => canvas.DrawPicture(commands))
            : session.Render(info, canvas => canvas.DrawPicture(commands));
        ring[index] = result;
        if (profile is not null)
        {
            profile.GpuCompose += Stopwatch.GetElapsedTime(start);
        }
        return (result.Texture, result.Ready);
    }

    public void Dispose()
    {
        foreach (var frame in ring)
        {
            frame?.Dispose();
        }
        session.Dispose();
    }
}
