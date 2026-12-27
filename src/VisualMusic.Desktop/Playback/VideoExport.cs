using System.Runtime.InteropServices;
using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Export;
using VisualMusic.Media;

namespace VisualMusic.Desktop.Playback;

internal static class VideoExport
{
    public static async Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false)
    {
        if (snapshot.Document.MasterId is null)
        {
            throw new InvalidOperationException("请先选择主音轨。");
        }
        using var pipeline = await FramePipeline.LoadAsync(snapshot, token, trusted).ConfigureAwait(false);
        var size = pipeline.Size;
        var settings = snapshot.Document.Export;
        var range = snapshot.Document.Range;
        var start = range.RestartAnimation ? 0 : range.Start;
        var chapters = snapshot.Document.Scenes.Where(scene => !string.IsNullOrWhiteSpace(scene.Title) &&
                scene.StartSeconds < start + pipeline.Duration)
            .Select(scene => new VideoChapter(Math.Max(0, scene.StartSeconds - start), scene.Title))
            .GroupBy(chapter => chapter.StartSeconds).Select(group => group.Last()).ToArray();
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"),
            settings.Hevc ? VideoCodec.Hevc : VideoCodec.H264, settings.PreferHardware,
            chapters, settings.CopyCompatibleAudio, overwrite);
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32;
        var parallelism = pipeline.SupportsConcurrentFrames
            ? (int)Math.Clamp(budget / info.BytesSize, 1, Math.Clamp(Environment.ProcessorCount / 2, 1, 6))
            : 1;
        var buffers = Enumerable.Range(0, parallelism)
            .Select(_ => GC.AllocateUninitializedArray<byte>(info.BytesSize, pinned: true)).ToArray();
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), output, pipeline.MasterPath,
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
