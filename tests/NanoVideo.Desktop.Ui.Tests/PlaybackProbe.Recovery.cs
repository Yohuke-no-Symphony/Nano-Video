using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // Reproduce missed deadlines without scheduling a competing workload. Include one
    // regular frame after each jump so an incorrect history affects the recorded digest.
    private static async Task MeasureRecoveryAsync(FramePipeline pipeline, CancellationToken token)
    {
        using var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var index = 0;
        for (var i = 0; i < 15; i++)
        {
            await Measure(index++, 0);
            var gap = (i % 3) switch { 0 => 24, 1 => 65, _ => 82 };
            index += gap;
            await Measure(index++, gap);
        }
        await Measure(index, 0);

        async Task Measure(int frame, int gap)
        {
            var profile = new PreviewRender();
            var start = Stopwatch.GetTimestamp();
            var (picture, output) = await pipeline.PrepareDisplayAsync(new(frame, new(FPS)), token, profile,
                frame + 1, null).ConfigureAwait(false);
            if (output is null)
            {
                picture.Dispose();
                throw new InvalidOperationException("Recovery measurements require GPU composition.");
            }
            try
            {
                await output.Ready.ConfigureAwait(false);
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                using var image = output.Readback();
                if (profile.OutputDivisor != 1 || profile.Simplified ||
                    !image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
                {
                    throw new InvalidOperationException("Full-resolution recovery readback failed.");
                }
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    phase = "recovery", frame, gap, elapsed, profile.FeedbackSteps, profile.FeedbackScriptCalls,
                    profile.PrefetchReadyOnDemand, videoMs = profile.Video.TotalMilliseconds,
                    feedbackMs = profile.FeedbackReplay.TotalMilliseconds, scriptMs = profile.Script.TotalMilliseconds,
                    digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bitmap.GetPixelSpan()))
                }));
            }
            finally
            {
                output.ReleaseFrame(picture);
            }
        }
    }
}
