using System.Diagnostics;
using System.Globalization;
using System.Text;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Export;

public static class FfmpegVideoWriter
{
    public static async Task ExportAsync(string executable, string destination, string? audio,
        ProjectDocument document, double duration, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress = null, CancellationToken token = default, VideoExportOptions? options = null,
        int parallelism = 1)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parallelism);
        options ??= new();
        var output = new FileInfo(Path.GetFullPath(destination));
        var source = audio == null ? null : new FileInfo(Path.GetFullPath(audio));
        CheckDestination(output, source, document, options);
        if (!double.IsFinite(duration) || duration <= 0 || document.Width % 2 != 0 || document.Height % 2 != 0)
        {
            throw new InvalidDataException("导出需要有效的时间范围和偶数宽高的画布。");
        }
        var sourceVersion = source == null ? default : (source.Length, source.LastWriteTimeUtc);
        var existed = output.Exists;
        var previous = existed ? (output.Length, output.LastWriteTimeUtc) : default;
        var chapters = options.Chapters?.ToArray();
        var copyDuration = source != null && options.CopyCompatibleAudio && document.Range.Start == 0 && document.Range.End is null
            ? await ExportProbe.CopyDurationAsync(options.FfprobePath ?? ProbePath(executable),
                source.FullName, duration, token).ConfigureAwait(false)
            : null;
        duration = copyDuration ?? duration;
        var mix = copyDuration.HasValue ? null : options.Mix;
        var hasAudio = source != null || mix != null;
        var metadata = ChapterMetadata.Build(chapters, duration);
        var fps = document.FrameRate;
        var count = FrameCount(document.Range.Start, duration, fps);
        var size = $"{document.Width}x{document.Height}";
        var hardware = options.Codec == VideoCodec.Hevc ? "hevc_videotoolbox" : "h264_videotoolbox";
        var useHardware = options.PreferHardware && OperatingSystem.IsMacOS() &&
            await ExportProbe.CanEncodeAsync(executable, hardware, size, token).ConfigureAwait(false);
        Directory.CreateDirectory(output.DirectoryName!);
        var temporary = Path.Combine(output.DirectoryName!, $".visualmusic-{Guid.NewGuid():N}.mp4");
        var chapterFile = temporary + ".ffmetadata";
        var pcmFile = temporary + ".f32";
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };
            void Add(params ReadOnlySpan<string> arguments)
            {
                foreach (var argument in arguments)
                {
                    start.ArgumentList.Add(argument);
                }
            }
            Add("-nostdin", "-n", "-hide_banner", "-loglevel", "error", "-xerror", "-f", "rawvideo",
                "-pix_fmt", "bgra", "-s", size, "-framerate", $"{fps.Numerator}/{fps.Denominator}",
                "-i", "pipe:0");
            if (mix != null)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mix.SampleRate);
                await using (var stream = new FileStream(pcmFile, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await mix.WriteAsync(stream, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                Add("-f", "f32le", "-ar", mix.SampleRate.ToString(CultureInfo.InvariantCulture), "-ac", "2", "-i", pcmFile);
            }
            else if (source != null)
            {
                Add("-i", source.FullName);
            }
            if (metadata != null)
            {
                await File.WriteAllTextAsync(chapterFile, metadata, new UTF8Encoding(false), token).ConfigureAwait(false);
                Add("-f", "ffmetadata", "-i", chapterFile);
            }
            var metadataIndex = metadata == null ? "-1" : hasAudio ? "2" : "1";
            Add("-map", "0:v:0");
            if (hasAudio)
            {
                Add("-map", "1:a:0");
            }
            Add("-map_metadata", metadataIndex, "-map_chapters", metadataIndex);
            if (useHardware)
            {
                Add("-c:v", hardware, "-pix_fmt", "nv12", "-q:v", "73");
            }
            else
            {
                Add("-c:v", options.Codec == VideoCodec.Hevc ? "libx265" : "libx264", "-preset", "veryfast",
                    "-crf", "17", "-pix_fmt", "yuv420p");
            }
            if (options.Codec == VideoCodec.Hevc)
            {
                Add("-tag:v", "hvc1");
            }
            Add("-vf", "scale=out_color_matrix=bt709:out_range=tv", "-colorspace", "bt709",
                "-color_primaries", "bt709", "-color_trc", "bt709");
            if (copyDuration.HasValue)
            {
                Add("-c:a", "copy");
            }
            else if (hasAudio)
            {
                var length = duration.ToString("0.#########", CultureInfo.InvariantCulture);
                var offset = document.Range.Start.ToString("R", CultureInfo.InvariantCulture);
                var seek = mix != null || document.Range.Start == 0 ? "" : $"atrim=start={offset},asetpts=PTS-STARTPTS,";
                Add("-af", $"{seek}apad=whole_dur={length},atrim=end={length}", "-c:a", "aac", "-b:a", "256k");
            }
            Add("-movflags", "+faststart", temporary);
            await EncodeAsync(start, document, count, render, progress, parallelism, token).ConfigureAwait(false);
            source?.Refresh();
            output.Refresh();
            if (source != null && (!source.Exists || (source.Length, source.LastWriteTimeUtc) != sourceVersion))
            {
                throw new IOException("导出期间主音轨已被修改，请重新载入工程。");
            }
            if (existed && (!output.Exists || (output.Length, output.LastWriteTimeUtc) != previous))
            {
                throw new IOException("导出期间目标已被修改，保留原文件。");
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output.FullName, existed);
            progress?.Report(1);
        }
        finally
        {
            File.Delete(temporary);
            File.Delete(chapterFile);
            File.Delete(pcmFile);
        }
    }

    private static long FrameCount(double start, double duration, FrameRate rate)
    {
        var end = start + duration;
        var rounding = start > 0 ? Math.BitIncrement(end) - end : 0;
        var frames = (duration - rounding) * rate.Numerator / rate.Denominator;
        return Math.Max(1, checked((long)Math.Ceiling(Math.BitDecrement(frames))));
    }

    private static async Task EncodeAsync(ProcessStartInfo start, ProjectDocument document, long count,
        Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render, IProgress<double>? progress,
        int parallelism, CancellationToken token)
    {
        var frameSize = checked(document.Width * document.Height * 4);
        using var process = Process.Start(start) ?? throw new IOException("无法启动 FFmpeg。");
        using var stop = token.Register(() => ExportProbe.Stop(process));
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await using (var stream = process.StandardInput.BaseStream)
            {
                var i = 0L;
                await foreach (var bytes in OrderedFrames.Render(document.FrameRate, count, parallelism, render, token)
                    .ConfigureAwait(false))
                {
                    if (bytes.Length != frameSize)
                    {
                        throw new InvalidDataException("渲染帧的尺寸与画布不符。");
                    }
                    await stream.WriteAsync(bytes, token).ConfigureAwait(false);
                    if (i % 12 == 0)
                    {
                        progress?.Report((double)i / count);
                    }
                    i++;
                }
            }
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException(await errors.ConfigureAwait(false));
            }
        }
        catch (IOException ex)
        {
            ExportProbe.Stop(process);
            token.ThrowIfCancellationRequested();
            throw new IOException($"{ex.Message} {await errors.ConfigureAwait(false)}", ex);
        }
        finally
        {
            ExportProbe.Stop(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            await errors.ConfigureAwait(false);
        }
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
            throw new FileNotFoundException("找不到主音轨。", source.FullName);
        }
        if (!Enum.IsDefined(options.Codec))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!output.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            output.FullName.Equals(source?.FullName, comparison) || output.LinkTarget != null ||
            document.Assets.Any(asset => asset.Linked && output.FullName.Equals(Path.GetFullPath(asset.Path), comparison)))
        {
            throw new InvalidDataException("请选择独立的 MP4 输出文件。");
        }
        if (output.Exists && !options.Overwrite)
        {
            throw new IOException("目标视频已存在，请确认覆盖或选择其他名称。");
        }
    }
}
