using System.Diagnostics;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // An import can publish a second document after the first frame has already reached the window.
    private static async Task<PreviewSample> WaitForStablePreviewAsync(StudioController studio, PlaybackViewModel model,
        List<PreviewSample> samples, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            if (!studio.PreparingPreview)
            {
                if (model.CanPlay && model.Editor.Pipeline is not null &&
                    samples.LastOrDefault() is { Index: 0, Completed: > 0 } frame &&
                    frame.Render.Exact && frame.Render.OutputDivisor == PausedDivisor(model.Quality))
                {
                    return frame;
                }
                if (model.CanRetryPreview)
                {
                    throw new InvalidOperationException($"Startup reload failed. {model.Status} {model.EmptyPreview}");
                }
            }
            if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromMinutes(3))
            {
                throw new TimeoutException($"No stable startup frame after {samples.Count} attempts. {model.Status} {model.EmptyPreview}");
            }
            await Task.Delay(10, token);
        }
    }
}
