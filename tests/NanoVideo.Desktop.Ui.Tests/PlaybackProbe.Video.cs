using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // The Worker fixture supplies an opaque one-second video, red then blue. Never load scripts from the fixture directory.
    private static ProjectFile PrepareVideo(string root, string source, int height)
    {
        var width = height / 9 * 16;
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.GetFullPath(source));
        var clip = new Clip(Guid.NewGuid(), "Source", ClipKind.Video, 0, 1) { AssetId = asset.Id, IncludeAudio = false };
        var title = new Clip(Guid.NewGuid(), "Caption", ClipKind.Text, 0, 1)
        {
            Text = new("NanoVideo 60") { FontAssetId = DefaultFonts.SansId, FontSize = height / 9 },
            Box = new(width, height)
        };
        return FixtureMedia.Create(root, new("Window", width, height, new(FPS))
        {
            Assets = [asset],
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "Caption", TrackKind.Standard) { Clips = [title] },
                    new(Guid.NewGuid(), "Source", TrackKind.Standard) { Clips = [clip] }
                ]
            }
        });
    }

    private static async Task VerifyVideoWindowAsync(MainWindow window, StudioController studio, ProjectFile project,
        CancellationToken token)
    {
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var model = (PlaybackViewModel)panel.DataContext!;
        model.SelectQuality(PreviewQuality.Full);
        model.SimplifiedPreview = false;
        var samples = new List<PreviewSample>();
        var desired = 0;
        var pixels = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(PreviewSample sample)
        {
            samples.Add(sample);
            if (sample.Index != desired)
            {
                return;
            }
            var completion = pixels;
            sample.Inspect = (context, render) =>
            {
                try
                {
                    if (context is null || !sample.PreparedTextureUsed || sample.Render.GpuVideoFrames == 0 ||
                        sample.Render.CpuVideoFrames != 0 || sample.Render.GpuCompose == TimeSpan.Zero ||
                        sample.Render.Transfers.ReadbackBytes != 0 || sample.Render.Transfers.UploadedBytes != 0)
                    {
                        throw new InvalidDataException(JsonSerializer.Serialize(SummarizeTransfers([sample])));
                    }
                    var info = new SKImageInfo(project.Document.Width, project.Document.Height, SKColorType.Bgra8888);
                    using var surface = SKSurface.Create(context, false, info);
                    surface.Canvas.Clear();
                    render(surface.Canvas);
                    using var bitmap = new SKBitmap(info);
                    if (!surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
                    {
                        throw new InvalidDataException("Window pixel verification failed");
                    }
                    var data = bitmap.GetPixelSpan();
                    var white = 0;
                    var color = 0;
                    for (var i = 0; i < data.Length; i += 4)
                    {
                        if (data[i] > 210 && data[i + 1] > 210 && data[i + 2] > 210)
                        {
                            white++;
                        }
                        if (data[i + (sample.Index < FPS / 2 ? 2 : 0)] > 195 &&
                            data[i + (sample.Index < FPS / 2 ? 0 : 2)] < 60 && data[i + 1] < 60)
                        {
                            color++;
                        }
                    }
                    if (white < info.Width * info.Height / 1000 || color < info.Width * info.Height * .8)
                    {
                        throw new InvalidDataException($"Missing caption or incorrect source colors at {sample.Index} ({white}, {color})");
                    }
                    completion.TrySetResult(white);
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
            };
        }

        studio.PreviewRequested += Observe;
        try
        {
            foreach (var frame in new[] { 0, 48, 12 })
            {
                desired = frame;
                pixels = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var from = samples.Count;
                if (frame == 0)
                {
                    studio.Attach(project);
                }
                else
                {
                    model.Seek(frame / (double)FPS);
                }
                var sample = await WaitForScrubFrameAsync(model, samples, from, frame, token);
                var white = await pixels.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    phase = "gpu-video", frame, project.Document.Width, project.Document.Height, white,
                    transfers = SummarizeTransfers([sample])
                }));
            }
        }
        finally
        {
            studio.PreviewRequested -= Observe;
        }
    }
}
