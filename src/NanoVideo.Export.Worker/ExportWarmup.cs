using System.Diagnostics;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Worker;

// Private to one frozen job. Do not retain a codec, a render context or script state between exports.
internal sealed class ExportWarmup : IAsyncDisposable
{
    private readonly DirectoryInfo scratch;
    private readonly CancellationTokenSource stop;
    private readonly Task<ExportEncoder> encoder;
    private GpuExportFrames? gpu;

    internal ExportWarmup(string output, ProjectDocument document, VideoExportSettings settings, long budget,
        bool deferred, ExportProfile? profile, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Prepare the shared color table only. The first actual frame still follows the timeline's exact mapping.
        var transfer = !deferred && GpuExportFrames.SupportsTextures(settings) && settings.DecodeMode != HardwareMode.Cpu &&
            Environment.GetEnvironmentVariable("NANOVIDEO_GPU_PIPELINE") != "0" &&
            FrameLoadPreparation.FirstVideo(document).HasValue;
        scratch = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(output)!, $".nanovideo-{Guid.NewGuid():N}"));
        stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        encoder = Task.Run(() =>
        {
            var start = Stopwatch.GetTimestamp();
            var info = new SKImageInfo(settings.Geometry.Width, settings.Geometry.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            gpu = deferred ? null : GpuExportFrames.Open(settings, info, budget, profile);
            if (profile is not null)
            {
                profile.Device = Stopwatch.GetElapsedTime(start);
            }
            stop.Token.ThrowIfCancellationRequested();
            return ExportEncoder.Open(scratch.FullName, settings, gpu?.Device ?? 0, profile);
        }, stop.Token);

        Transfer = transfer ? Task.Run(() => ExportEncoder.PrepareTransfer(profile), stop.Token) : Task.CompletedTask;
    }

    internal Task Transfer { get; }

    internal async Task<(ExportEncoder Encoder, GpuFrameSource? Frames)> BindAsync(
        Func<FrameContext, CancellationToken, Task<SKPicture>> record)
    {
        var ready = await encoder.ConfigureAwait(false);
        return (ready, ready.UsesTextures ? gpu!.Bind(record) : null);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(encoder, Transfer).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        stop.Dispose();
        // A queued native conversion can still be reading a frame owned by the ring.
        if (encoder.IsCompletedSuccessfully)
        {
            encoder.Result.Dispose();
        }
        gpu?.Dispose();
        scratch.Delete(recursive: true);
    }
}
