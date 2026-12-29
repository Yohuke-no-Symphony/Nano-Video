using NanoVideo.Localization;
using NanoVideo.Media.Interop;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Export.Worker;

namespace NanoVideo.Export;

/// <summary>有序提交 BGRA 画面，原生编码封装，再经成片校验提交。</summary>
public static class FfmpegVideoWriter
{
    /// <summary>导出指定范围。只在成功替换目标后报告完成。</summary>
    public static Task ExportAsync(string executable, string destination, string? audio,
        ProjectDocument document, double duration, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress = null, CancellationToken token = default, VideoExportOptions? options = null,
        int parallelism = 1) =>
        ExportVerifiedAsync(executable, destination, audio, document, duration, render, progress, token, options, parallelism);

    internal static async Task<ExportReport> ExportVerifiedAsync(string executable, string destination, string? audio,
        ProjectDocument document, double duration, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress, CancellationToken token, VideoExportOptions? options, int parallelism)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parallelism);
        options ??= new();
        var output = new FileInfo(Path.GetFullPath(destination));
        var source = audio == null ? null : new FileInfo(Path.GetFullPath(audio));
        CheckDestination(output, source, document, options);
        if (!double.IsFinite(duration) || duration <= 0 || document.Width % 2 != 0 || document.Height % 2 != 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidDimensionsOrRange"));
        }
        var sourceVersion = source == null ? default : (source.Length, source.LastWriteTimeUtc);
        var existed = output.Exists;
        var previous = existed ? (output.Length, output.LastWriteTimeUtc) : default;
        var chapters = options.Chapters?.ToArray();
        var probe = options.FfprobePath ?? ProbePath(executable);
        var scratch = Directory.CreateDirectory(Path.Combine(output.DirectoryName!, $".nanovideo-{Guid.NewGuid():N}"));
        var temporary = Path.Combine(scratch.FullName, "result.mp4");
        try
        {
            var prepared = await PreparedAudio.CreateAsync(executable, probe, scratch.FullName, source?.FullName,
                document.Range, duration, options, token).ConfigureAwait(false);
            var metadata = ChapterMetadata.Build(chapters, prepared.Duration);
            var count = FrameCount(document.Range.Start, prepared.Duration, document.FrameRate);
            await EncodeAsync(scratch.FullName, temporary, prepared.FilePath, document, count, options, metadata,
                render, progress, parallelism, token).ConfigureAwait(false);
            await ExportProbe.VerifyAsync(probe, temporary, document, options.Codec, count, prepared, metadata, token)
                .ConfigureAwait(false);
            source?.Refresh();
            output.Refresh();
            if (source != null && (!source.Exists || (source.Length, source.LastWriteTimeUtc) != sourceVersion))
            {
                throw new IOException(LanguageCatalog.Get("ExportMasterChanged"));
            }
            if (output.LinkTarget != null || output.Exists != existed ||
                existed && (output.Length, output.LastWriteTimeUtc) != previous)
            {
                throw new IOException(LanguageCatalog.Get("ExportTargetChanged"));
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output.FullName, existed);
            progress?.Report(1);
            return new(document.Width, document.Height, count, count * (double)document.FrameRate.Denominator /
                document.FrameRate.Numerator, prepared.FilePath is not null, options.Codec == VideoCodec.Hevc ? "hevc" : "h264");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    public static long FrameCount(double start, double duration, FrameRate rate)
    {
        var end = start + duration;
        var rounding = start > 0 ? Math.BitIncrement(end) - end : 0;
        var frames = (duration - rounding) * rate.Numerator / rate.Denominator;
        return Math.Max(1, checked((long)Math.Ceiling(Math.BitDecrement(frames))));
    }

    private static async Task EncodeAsync(string folder, string temporary, string? audio, ProjectDocument document,
        long count, VideoExportOptions options, ChapterMetadata[] chapters,
        Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render, IProgress<double>? progress,
        int parallelism, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stride = checked(document.Width * 4);
        var frameSize = checked(stride * document.Height);
        var rate = document.FrameRate;
        using var encoder = VideoEncoderHandle.Open(Path.Combine(folder, "video.nut"), document.Width,
            document.Height, rate.Numerator, rate.Denominator, options.Codec == VideoCodec.Hevc, (int)options.EncodeMode);
        using var stop = token.Register(encoder.Cancel);
        token.ThrowIfCancellationRequested();
        options.EncoderSelected?.Invoke(encoder.Backend, encoder.FallbackReason);
        foreach (var chapter in chapters)
        {
            encoder.AddChapter(chapter.Start, chapter.End, chapter.Title);
        }
        var i = 0L;
        await foreach (var bytes in OrderedFrames.Render(rate, count, parallelism, render, token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (bytes.Length != frameSize)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ExportFrameSizeMismatch"));
            }
            encoder.Write(bytes.Span, stride, i);
            if (i % 12 == 0)
            {
                progress?.Report((double)i / count);
            }
            i++;
        }
        token.ThrowIfCancellationRequested();
        encoder.Complete(temporary, audio);
    }

    private static string ProbePath(string executable)
    {
        var name = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";
        var path = Path.Combine(Path.GetDirectoryName(executable) ?? string.Empty, name);
        return File.Exists(path) ? path : name;
    }

    private static void CheckDestination(FileInfo output, FileInfo? source, ProjectDocument document, VideoExportOptions options)
    {
        if (source is { Exists: false })
        {
            throw new FileNotFoundException(LanguageCatalog.Get("ExportMasterMissing"), source.FullName);
        }
        if (!Enum.IsDefined(options.Codec) || !Enum.IsDefined(options.EncodeMode))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!output.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            output.FullName.Equals(source?.FullName, comparison) || output.LinkTarget != null ||
            document.Assets.Any(asset => asset.Linked && output.FullName.Equals(Path.GetFullPath(asset.Path), comparison)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportSeparateFileRequired"));
        }
        if (output.Exists && !options.Overwrite)
        {
            throw new IOException(LanguageCatalog.Get("ExportVideoExists"));
        }
    }
}
