using System.Runtime.InteropServices;
using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Export;
using VisualMusic.Media;

namespace VisualMusic.Desktop.Playback;

internal static class VideoExport
{
    public static async Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false,
        IProgress<SpectrumProgress>? spectrumProgress = null)
    {
        var destination = Path.GetFullPath(output);
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (snapshot.Document.Assets.Any(asset => destination.Equals(Path.GetFullPath(AssetCatalog.Resolve(snapshot, asset)), comparison)))
        {
            throw new InvalidDataException("不能覆盖工程中的素材，请选择其他导出路径。");
        }
        using var pipeline = await FramePipeline.LoadAsync(snapshot, token, trusted, spectrumProgress).ConfigureAwait(false);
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
            settings.Hevc ? VideoCodec.Hevc : VideoCodec.H264, settings.PreferHardware,
            chapters, settings.CopyCompatibleAudio, overwrite, mix.HasAudio
                ? new(AudioMix.SAMPLE_RATE, (stream, cancellation) => mix.WriteAsync(stream, range.Start, pipeline.Duration, cancellation))
                : null);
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
                    ?? throw new InvalidOperationException("无法初始化离屏画布。");
                var draw = await pipeline.EvaluateAsync(frame, cancellation).ConfigureAwait(false);
                draw(surface.Canvas);
                return buffer;
            }, progress, token, options, parallelism).ConfigureAwait(false);
    }
}
