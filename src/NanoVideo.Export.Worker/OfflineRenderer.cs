using NanoVideo.Localization;
using NanoVideo.Pipeline;
using System.Runtime.InteropServices;
using SkiaSharp;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Export.Worker;

internal static class OfflineRenderer
{
    internal static async Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        WorkerProgress progress, bool trusted)
    {
        using var pipeline = await FramePipeline.LoadAsync(snapshot, token, trusted, progress,
            snapshot.Document.Export.DecodeMode, progress.Decoder).ConfigureAwait(false);
        pipeline.ScriptLogged += progress.ScriptLogged;
        var size = pipeline.Size;
        var settings = snapshot.Document.Export;
        var range = snapshot.Document.Range;
        var chapters = snapshot.Document.Sequence.Markers
            .Where(marker => marker.Kind == MarkerKind.Chapter && !string.IsNullOrWhiteSpace(marker.Name) &&
                marker.Start < range.Start + pipeline.Duration)
            .OrderBy(marker => marker.Start)
            .Select(marker => new VideoChapter(Math.Max(0, marker.Start - range.Start), marker.Name))
            .GroupBy(chapter => chapter.StartSeconds).Select(group => group.Last()).ToArray();
        var mix = pipeline.Mix;
        var original = mix.DirectSource(range.Start, pipeline.Duration);
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"),
            settings.Hevc ? VideoCodec.Hevc : VideoCodec.H264, settings.EncodeMode,
            chapters, settings.CopyCompatibleAudio, false, mix.HasAudio
                ? new(AudioMix.SAMPLE_RATE, (stream, cancellation) => mix.WriteAsync(stream, range.Start, pipeline.Duration, cancellation))
                : null, progress.Encoder);
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32;
        var parallelism = pipeline.SupportsConcurrentFrames
            ? (int)Math.Clamp(budget / info.BytesSize, 1, Math.Clamp(Environment.ProcessorCount / 2, 1, 6))
            : 1;
        var buffers = Enumerable.Range(0, parallelism)
            .Select(_ => GC.AllocateUninitializedArray<byte>(info.BytesSize, pinned: true)).ToArray();
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), output, original,
            snapshot.Document, pipeline.Duration, async (frame, cancellation) =>
            {
                var buffer = buffers[frame.FrameIndex % parallelism];
                using var surface = SKSurface.Create(info, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), info.RowBytes)
                    ?? throw new InvalidOperationException(LanguageCatalog.Get("ExportSurfaceInitFailed"));
                var draw = await pipeline.EvaluateAsync(frame, cancellation).ConfigureAwait(false);
                draw(surface.Canvas);
                return buffer;
            }, progress, token, options, parallelism).ConfigureAwait(false);
    }
}
