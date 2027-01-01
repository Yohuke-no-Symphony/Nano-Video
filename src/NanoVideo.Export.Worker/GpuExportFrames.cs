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
    private readonly Func<FrameContext, CancellationToken, Task<SKPicture>> record;
    private readonly ExportProfile? profile;

    private GpuExportFrames(GpuRenderSession session, SKImageInfo info, ExportBufferPlan plan,
        Func<FrameContext, CancellationToken, Task<SKPicture>> record, ExportProfile? profile)
    {
        this.session = session;
        this.info = info;
        this.record = record;
        this.profile = profile;
        if (profile is not null)
        {
            profile.GpuAdapter = session.Adapter;
        }
        ring = new GpuTexture[plan.BufferCount];
        Source = new(session.Device, plan, RenderAsync);
    }

    internal GpuFrameSource Source { get; }

    internal static GpuExportFrames? Open(VideoExportSettings settings, SKImageInfo info, long budget,
        Func<FrameContext, CancellationToken, Task<SKPicture>> record, ExportProfile? profile)
    {
        if (settings.EncodeMode == HardwareMode.Cpu || settings.Alpha ||
            settings.RateControl == VideoRateControl.Quality || !VideoExportCapabilities.Get(settings.Codec).Hardware)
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
                return new(session, info, plan, record, profile);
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

    private async Task<nint> RenderAsync(FrameContext frame, CancellationToken token)
    {
        var index = frame.FrameIndex % ring.Length;
        ring[index]?.Dispose();
        ring[index] = null;
        using var scope = session.Activate();
        using var commands = await record(frame, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var start = profile is null ? 0 : Stopwatch.GetTimestamp();
        var result = session.Render(info, canvas => canvas.DrawPicture(commands));
        ring[index] = result;
        if (profile is not null)
        {
            profile.GpuCompose += Stopwatch.GetElapsedTime(start);
        }
        return result.Texture;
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
