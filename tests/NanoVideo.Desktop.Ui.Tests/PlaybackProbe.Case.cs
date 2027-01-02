using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static async Task<int> ProfileCaseAsync(string root, CancellationToken token)
    {
        var file = CopyReviewedCase(root, 30);
        using var pipeline = await FramePipeline.LoadAsync(file, token, true);
        var rate = file.Document.FrameRate;
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_RECOVERY") == "1")
        {
            await MeasureRecoveryAsync(pipeline, token);
            return 0;
        }
        var prepared = new List<double>();
        var shader = new List<double>();
        var script = new List<double>();
        var video = new List<double>();
        var raster = new List<double>();
        var directVideoInputs = 0;
        string? decoder = null;
        var snapshots = new List<long>();
        var replayed = new List<long>();
        var recovery = new List<double>();
        using var bitmap = new SKBitmap(pipeline.Size.Width, pipeline.Size.Height);
        using var canvas = new SKCanvas(bitmap);
        var samples = new Dictionary<int, byte[]>();
        foreach (var i in Enumerable.Range(0, 90).Concat([60, 61, 89]))
        {
            var profile = new PreviewRender();
            var request = new PreviewRequest(pipeline, new(i, rate), token, 0, profile, null, Stopwatch.GetTimestamp(), false);
            using var picture = await PlaybackFrames.PrepareAsync(request);
            var elapsed = Stopwatch.GetElapsedTime(request.Requested).TotalMilliseconds;
            if (profile.Divisor != 1)
            {
                throw new InvalidOperationException("The full resolution request was not honored.");
            }
            var repeat = samples.TryGetValue(i, out var previous);
            if (i is 60 or 61 or 89)
            {
                canvas.Clear();
                canvas.DrawPicture(picture);
                var digest = System.Security.Cryptography.SHA256.HashData(bitmap.GetPixelSpan());
                if (repeat && !digest.SequenceEqual(previous!))
                {
                    throw new InvalidDataException($"Frame {i} changed after seeking.");
                }
                samples[i] = digest;
            }
            if (repeat)
            {
                recovery.Add(elapsed);
                replayed.Add(profile.ReplayedFrames);
            }
            else if (i >= 10)
            {
                prepared.Add(elapsed);
                shader.Add(profile.Shader.TotalMilliseconds);
                script.Add(profile.Script.TotalMilliseconds);
                video.Add(profile.Video.TotalMilliseconds);
                raster.Add(profile.RasterInput.TotalMilliseconds);
                directVideoInputs += profile.DirectVideoInputs;
                decoder ??= profile.Decoder;
                snapshots.Add(profile.CheckpointBytes);
            }
        }
        using var reference = await FramePipeline.LoadAsync(file, token, true);
        foreach (var (index, expected) in samples)
        {
            var draw = await reference.EvaluateAsync(new(index, rate), token);
            canvas.Clear();
            draw(canvas);
            var actual = System.Security.Cryptography.SHA256.HashData(bitmap.GetPixelSpan());
            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidDataException($"Recorded frame {index} differs from the independent unbuffered render.");
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            size = $"{pipeline.Size.Width}x{pipeline.Size.Height}",
            tracks = file.Document.Sequence.Tracks.Length,
            time = Distribution(prepared), shaders = Distribution(shader), scripts = Distribution(script),
            rasterInput = Distribution(raster), directVideoInputs,
            decoder, video = Distribution(video), checkpointBytes = snapshots.Max(), replayed, recoveryMs = recovery,
            scope = "Full-resolution frame preparation and recording, excluding window presentation. Repeated and independent unbuffered samples match exactly."
        }));
        return 0;
    }
}
