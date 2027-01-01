using System.Diagnostics;
using NanoVideo.Localization;
using NanoVideo.Pipeline;
using System.Runtime.InteropServices;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Media;

namespace NanoVideo.Export.Worker;

internal static class OfflineRenderer
{
    internal static async Task<ExportReport> RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        WorkerProgress progress, bool trusted, long? frameIndex, VideoExportSettings? optionsOverride, ExportProfile? profile)
    {
        var settings = optionsOverride ?? VideoExportSettings.From(snapshot.Document);
        var animatorRate = snapshot.Document.FrameRate;
        if (!frameIndex.HasValue)
        {
            settings.Validate(output);
            // Only the root clock changes. Layout, clip coordinates and nested compositions keep their authored dimensions.
            snapshot = snapshot with
            {
                Document = TimelineFiles.Capture(snapshot.Document with { FrameRate = settings.FrameRate, Range = settings.Range })
            };
        }
        var budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32;
        var deferred = profile is not null && Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_DEFERRED") == "1";
        var warmup = frameIndex.HasValue ? null :
            new ExportWarmup(output, snapshot.Document, settings, budget, deferred, profile, token);
        var preparation = warmup is null ? null : new FrameLoadPreparation();
        var loadStart = profile is null ? 0 : Stopwatch.GetTimestamp();
        IExportSession loaded;
        try
        {
            loaded = await FramePipeline.LoadAsync(snapshot, token, trusted, progress,
                settings.DecodeMode, progress.Decoder,
                fontIssue: issue => throw new InvalidDataException(issue.Message), animatorRate: animatorRate,
                preparePreviewFonts: preparation is not null, preparation: preparation).ConfigureAwait(false);
        }
        catch
        {
            if (warmup is not null)
            {
                await warmup.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
        using var pipeline = loaded;
        await using var prepared = warmup;
        if (profile is not null)
        {
            profile.LoadStarted = loadStart;
            profile.PipelineLoad = preparation;
            profile.Load = Stopwatch.GetElapsedTime(loadStart);
        }
        token.ThrowIfCancellationRequested();
        pipeline.ScriptLogged += progress.ScriptLogged;
        var size = pipeline.Size;
        var range = snapshot.Document.Range;
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (frameIndex is { } index)
        {
            var rate = snapshot.Document.FrameRate;
            if (pipeline.Duration <= 0 || index < 0 ||
                index >= FfmpegVideoWriter.FrameCount(range.Start, pipeline.Duration, rate))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ExportFrameOutOfRange"));
            }
            progress.Report(.25);
            var draw = await pipeline.EvaluateAsync(new(index, rate), token).ConfigureAwait(false);
            using var surface = SKSurface.Create(info)
                ?? throw new InvalidOperationException(LanguageCatalog.Get("ExportSurfaceInitFailed"));
            draw(surface.Canvas);
            progress.Report(.65);
            token.ThrowIfCancellationRequested();
            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidDataException(LanguageCatalog.Get("ExportResultInvalid"));
            using (var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                data.SaveTo(file);
            }
            token.ThrowIfCancellationRequested();
            using var decoded = SKBitmap.Decode(output);
            if (decoded is null || decoded.Width != size.Width || decoded.Height != size.Height)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ExportResultInvalid"));
            }
            return new(decoded.Width, decoded.Height, 1, 0, false, "png", index);
        }
        var geometry = settings.Geometry;
        var placement = geometry.Place(size.Width, size.Height);
        info = new SKImageInfo(geometry.Width, geometry.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var chapters = ChapterMetadata.ForRange(snapshot.Document.Sequence.Markers, range.Start, pipeline.Duration);
        var mix = pipeline.Mix;
        var original = settings.Audio == AudioExportMode.None ? null : mix.DirectSource(range.Start, pipeline.Duration);
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"),
            settings.Codec, settings.EncodeMode,
            chapters, settings.Audio == AudioExportMode.CopyCompatible, false, mix.HasAudio && settings.Audio != AudioExportMode.None
                ? new(AudioMix.SAMPLE_RATE, (stream, cancellation) => mix.WriteAsync(stream, range.Start, pipeline.Duration, cancellation))
                : null, progress.Encoder, settings);
        var record = !deferred && !settings.Alpha && geometry.Width == size.Width && geometry.Height == size.Height &&
            pipeline.SupportsRecordedExport && (profile is null || Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_DIRECT") != "1");
        var plan = ExportBufferPlan.ForWorker(info.BytesSize, pipeline.SupportsConcurrentFrames, budget,
            Environment.ProcessorCount,
            allowOverlap: profile is null || Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_SERIAL") != "1",
            allowPadding: profile is null || Environment.GetEnvironmentVariable("NANOVIDEO_EXPORT_TIGHT") != "1",
            allowRecording: record);
        var buffers = new Lazy<byte[][]>(() => plan.Allocate(info.BytesSize));
        var render = plan.RasterParallelism > 1
            ? OrderedFrames.FromRecordings<SKPicture>(RecordAsync, Rasterize)
            : RenderAsync;
        var report = await FfmpegVideoWriter.ExportVerifiedAsync(MediaTools.Resolve("ffmpeg"), output, original,
            snapshot.Document, pipeline.Duration, render, progress, token, options, plan, profile,
            () => prepared!.BindAsync(RecordAsync)).ConfigureAwait(false);
        if (profile is null)
        {
            return report;
        }
        await prepared!.Transfer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return report with { Timings = profile.Measure(plan) };

        SKSurface Surface(byte[] buffer) =>
            SKSurface.Create(info, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), info.RowBytes)
                ?? throw new InvalidOperationException(LanguageCatalog.Get("ExportSurfaceInitFailed"));

        async Task<SKPicture> RecordAsync(FrameContext frame, CancellationToken cancellation)
        {
            using var recorder = new SKPictureRecorder();
            var canvas = recorder.BeginRecording(SKRect.Create(info.Width, info.Height));
            await DrawAsync(frame, canvas, cancellation).ConfigureAwait(false);
            return recorder.EndRecording();
        }

        ReadOnlyMemory<byte> Rasterize(FrameContext frame, SKPicture picture)
        {
            var start = profile is null ? 0 : Stopwatch.GetTimestamp();
            var buffer = buffers.Value[frame.FrameIndex % plan.BufferCount];
            using var surface = Surface(buffer);
            surface.Canvas.DrawPicture(picture);
            profile?.Rasterized(start);
            return buffer;
        }

        async Task<ReadOnlyMemory<byte>> RenderAsync(FrameContext frame, CancellationToken cancellation)
        {
            var buffer = buffers.Value[frame.FrameIndex % plan.BufferCount];
            using var surface = Surface(buffer);
            await DrawAsync(frame, surface.Canvas, cancellation).ConfigureAwait(false);
            if (settings.Alpha)
            {
                var start = profile is null ? 0 : Stopwatch.GetTimestamp();
                Unpremultiply(buffer.AsSpan(0, info.BytesSize));
                profile?.ConvertedAlpha(start);
            }
            return buffer;
        }

        async Task DrawAsync(FrameContext frame, SKCanvas canvas, CancellationToken cancellation)
        {
            var start = profile is null ? 0 : Stopwatch.GetTimestamp();
            canvas.Clear(settings.Alpha ? SKColors.Transparent : SKColors.Black);
            canvas.Translate((float)placement.X, (float)placement.Y);
            canvas.Scale((float)(placement.Width / size.Width), (float)(placement.Height / size.Height));
            canvas.ClipRect(SKRect.Create(size.Width, size.Height));
            long evaluated;
            if (deferred)
            {
                var draw = await pipeline.EvaluateExportAsync(frame, settings.Alpha, cancellation).ConfigureAwait(false);
                evaluated = Stopwatch.GetTimestamp();
                draw(canvas);
            }
            else
            {
                var timings = profile is null ? null : new PreviewRender { Exact = true };
                await pipeline.DrawExportAsync(frame, settings.Alpha, canvas, cancellation, timings).ConfigureAwait(false);
                evaluated = timings?.ExportDrawStarted ?? 0;
                if (timings is not null)
                {
                    profile!.IncludeTransfers(timings.GpuVideoFrames, timings.CpuVideoFrames,
                        timings.Transfers.SharedInputBytes, timings.Transfers.SharedOutputBytes,
                        timings.Transfers.TextureFallbackReason ?? timings.VideoFallbackReason);
                    profile!.IncludeStages(timings.Video, timings.Script, timings.Simulation, timings.Shader,
                        timings.Transfers.UploadedBytes, timings.Transfers.ReadbackBytes, timings.Transfers.FenceWait);
                }
            }
            profile?.Rendered(start, evaluated, frame.FrameIndex == 0);
        }
    }

    // Blending and scaling require premultiplied channels. The ProRes encoder expects straight RGB.
    private static void Unpremultiply(Span<byte> pixels)
    {
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var alpha = pixels[index + 3];
            if (alpha == 255)
            {
                continue;
            }
            for (var channel = index; channel < index + 3; channel++)
            {
                pixels[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, (pixels[channel] * 255 + alpha / 2) / alpha);
            }
        }
    }
}
