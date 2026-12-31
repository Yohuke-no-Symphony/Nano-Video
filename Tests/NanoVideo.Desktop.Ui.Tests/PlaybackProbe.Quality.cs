using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private const int CHECK_FRAMES = 6;
    private const string FILTER = """
        Texture2D<float4> inputLayer;
        float4 PSMain(float4 pos : SV_Position) : SV_Target
        {
            float4 pixel = inputLayer.Load(int3(pos.xy, 0));
            return float4(pixel.gbr * 0.8 + 0.05, pixel.a);
        }
        """;

    private static ProjectDocument QualityProject(ProjectDocument template, int passes, int? duration = null)
    {
        var generator = new ScriptAsset(Guid.NewGuid(), "Shader", "Gradient", SHADER, []) { Path = "Assets/Gradient.hlsl" };
        var filter = new ScriptAsset(Guid.NewGuid(), "Shader", "Filter", FILTER, []) { Path = "Assets/Filter.hlsl" };
        var material = new MaterialAsset(Guid.NewGuid(), generator.Id)
        {
            Passes = Enumerable.Range(0, passes).Select(i => new MaterialPass(i == 0 ? generator.Id : filter.Id)).ToArray()
        };
        var background = new Clip(Guid.NewGuid(), "Gradient", ClipKind.Shape, 0, duration ?? 1)
        {
            Shape = new(),
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        return template with
        {
            Name = $"Quality-{passes}",
            Width = passes == 1 ? 1920 : 3840,
            Height = passes == 1 ? 1080 : 2160,
            Scripts = [.. template.Scripts, generator, filter],
            Resources = [new(material.Id, "Assets/Gradient.nvmat", JsonSerializer.Serialize(material))],
            Graphs = [],
            Sequence = new()
            {
                Tracks =
                [
                    template.Sequence.Tracks[0],
                    new(Guid.NewGuid(), "Material", TrackKind.Standard) { Clips = [background] }
                ]
            },
            Range = duration.HasValue ? new() : new(0, CHECK_FRAMES / (double)FPS),
            Export = new(EncodeMode: HardwareMode.Cpu, DecodeMode: HardwareMode.Cpu)
        };
    }

    private static async Task<int> VerifyQualityAsync(string root, CancellationToken token)
    {
        var valid = true;
        foreach (var passes in new[] { 1, 3 })
        {
            var file = ProjectStore.Open(Prepare(root, passes).Path);
            var document = file.Document;
            var before = Path.Combine(root, $"before-{passes}.mp4");
            var after = Path.Combine(root, $"after-{passes}.mp4");
            var beforeMs = await ExportAsync(before);
            using var pipeline = await FramePipeline.LoadAsync(file, token, true);
            using var pixels = new SKBitmap(document.Width, document.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(pixels);
            var frame = new FrameContext(CHECK_FRAMES / 2, document.FrameRate);
            (await pipeline.EvaluateAsync(frame, token))(canvas);
            var full = pixels.GetPixelSpan().ToArray();
            var previewMs = new List<double>();
            var shaderMs = new List<double>();
            var previewDelta = 0;
            var request = new PreviewRender(4);
            for (var i = 0; i <= 20; i++)
            {
                var current = frame with { FrameIndex = i % CHECK_FRAMES };
                request = new(4);
                var start = Stopwatch.GetTimestamp();
                (await pipeline.EvaluatePreviewAsync(current, token, request))(canvas);
                if (i > 0)
                {
                    previewMs.Add(Milliseconds(start, Stopwatch.GetTimestamp()));
                    shaderMs.Add(request.Shader.TotalMilliseconds);
                }
                if (i == frame.FrameIndex)
                {
                    previewDelta = Differences(full, pixels.GetPixelSpan());
                }
            }
            (await pipeline.EvaluateAsync(frame, token))(canvas);
            var originalDelta = Differences(full, pixels.GetPixelSpan());
            var afterMs = await ExportAsync(after);
            using var first = await VideoSource.OpenAsync(before, token, 0, HardwareMode.Cpu);
            using var second = await VideoSource.OpenAsync(after, token, 0, HardwareMode.Cpu);
            var encodedDelta = 0L;
            var codecError = 0d;
            var ptsError = 0d;
            for (var i = 0; i < CHECK_FRAMES; i++)
            {
                var seconds = i / (double)FPS;
                var a = await first.GetFrameAsync(seconds, token);
                var b = await second.GetFrameAsync(seconds, token);
                ptsError = Math.Max(ptsError, Math.Max(Math.Abs(a.Seconds - seconds), Math.Abs(b.Seconds - seconds)));
                encodedDelta += Differences(a.Bgra, b.Bgra);
                if (i == frame.FrameIndex)
                {
                    codecError = MeanRgbError(full, b.Bgra);
                }
            }
            var passed = originalDelta == 0 && encodedDelta == 0 && ptsError < 1e-8 &&
                (passes == 1 ? request.Divisor == 4 && previewDelta > 0 : request.Divisor == 1 && previewDelta == 0);
            valid &= passed;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                passed, passes, canvas = $"{document.Width}x{document.Height}", backend = request.Backend?.ToString(),
                requestedScale = .25, actualScale = 1d / request.Divisor, outputScale = 1d / request.OutputDivisor,
                offscreenPreviewMs = Distribution(previewMs), shaderUploadRenderCopyMs = Distribution(shaderMs),
                previewVsOriginalChangedPixels = previewDelta, originalAfterPreviewChangedPixels = originalDelta,
                exportBeforeMs = beforeMs, exportAfterMs = afterMs, exportedFrames = CHECK_FRAMES,
                decodedExportChangedPixels = encodedDelta, decodedExportTotalPixels = (long)CHECK_FRAMES * pixels.Width * pixels.Height,
                maxSourceTimeErrorSeconds = ptsError, meanRgbErrorAfterEncoding = codecError,
                scope = "Offscreen script and material. Full frame before/after preview and decoded CPU H.264 exports compared " +
                    "pixel by pixel. Mean absolute RGB error on the middle frame is against the uncompressed original " +
                    "and includes limited-range BT.709 encoding, chroma subsampling, compression and sRGB decoding."
            }));

            async Task<double> ExportAsync(string output)
            {
                var start = Stopwatch.GetTimestamp();
                await VideoExport.RunAsync(file, output, token, trusted: true);
                return Milliseconds(start, Stopwatch.GetTimestamp());
            }
        }
        return valid ? 0 : 1;
    }

    private static int Differences(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        if (first.Length != second.Length)
        {
            throw new InvalidDataException("Different output sizes");
        }
        var a = MemoryMarshal.Cast<byte, uint>(first);
        var b = MemoryMarshal.Cast<byte, uint>(second);
        var count = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                count++;
            }
        }
        return count;
    }

    private static double MeanRgbError(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var difference = 0L;
        for (var i = 0; i < first.Length; i += 4)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                difference += Math.Abs(first[i + channel] - second[i + channel]);
            }
        }
        return Math.Round(difference / (first.Length * .75), 4);
    }
}
