using System.Diagnostics;
using NanoVideo.Localization;
using NanoVideo.Media.Interop;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Export.Worker;

namespace NanoVideo.Export;

/// <summary>Submits BGRA frames in order, encodes and muxes them natively and commits the output after validation.</summary>
public static class FfmpegVideoWriter
{
    /// <summary>Exports the requested range and reports completion only after successfully replacing the destination.</summary>
    public static Task ExportAsync(string executable, string destination, string? audio,
        ProjectDocument document, VideoTime duration, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress = null, CancellationToken token = default, VideoExportOptions? options = null,
        int parallelism = 1) =>
        ExportVerifiedAsync(executable, destination, audio, document, duration, render, progress, token, options,
            new(parallelism));

    internal static async Task<ExportReport> ExportVerifiedAsync(string executable, string destination, string? audio,
        ProjectDocument document, VideoTime duration, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress, CancellationToken token, VideoExportOptions? options, ExportBufferPlan plan,
        ExportProfile? profile = null, GpuFrameSource? gpu = null)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plan.Parallelism);
        options ??= new();
        var output = new FileInfo(Path.GetFullPath(destination));
        var source = audio == null ? null : new FileInfo(Path.GetFullPath(audio));
        CheckDestination(output, source, document, options);
        if (!double.IsFinite(duration) || duration <= 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidDimensionsOrRange"));
        }
        var settings = options.Settings ?? VideoExportSettings.From(document) with
        {
            Codec = options.Codec, EncodeMode = options.EncodeMode,
            Audio = options.CopyCompatibleAudio ? AudioExportMode.CopyCompatible : AudioExportMode.Aac
        };
        settings.Validate(destination);
        document = document with
        {
            Width = settings.Geometry.Width, Height = settings.Geometry.Height,
            FrameRate = settings.FrameRate, Range = settings.Range
        };
        var sourceVersion = source == null ? default : (source.Length, source.LastWriteTimeUtc);
        var existed = output.Exists;
        var previous = existed ? (output.Length, output.LastWriteTimeUtc) : default;
        var chapters = options.Chapters?.ToArray();
        var probe = options.FfprobePath ?? ProbePath(executable);
        var scratch = Directory.CreateDirectory(Path.Combine(output.DirectoryName!, $".nanovideo-{Guid.NewGuid():N}"));
        var temporary = Path.Combine(scratch.FullName, "result" + settings.Container.Extension());
        try
        {
            var start = profile is null ? 0 : Stopwatch.GetTimestamp();
            var prepared = await PreparedAudio.CreateAsync(executable, probe, scratch.FullName, source?.FullName,
                document.Range, duration, options.Mix, settings, token).ConfigureAwait(false);
            if (profile is not null)
            {
                profile.Audio = Stopwatch.GetElapsedTime(start);
            }
            var metadata = ChapterMetadata.Build(chapters, prepared.Duration);
            var count = FrameCount(document.Range.Start, prepared.Duration, document.FrameRate);
            await EncodeAsync(scratch.FullName, temporary, prepared.FilePath, document, count, options, settings, metadata,
                render, progress, plan, token, profile, gpu).ConfigureAwait(false);
            start = profile is null ? 0 : Stopwatch.GetTimestamp();
            await ExportProbe.VerifyAsync(probe, temporary, document, settings, count, prepared, metadata, token)
                .ConfigureAwait(false);
            if (profile is not null)
            {
                profile.Verify = Stopwatch.GetElapsedTime(start);
            }
            source?.Refresh();
            output.Refresh();
            if (source != null && (!source.Exists || (source.Length, source.LastWriteTimeUtc) != sourceVersion))
            {
                throw new IOException(LanguageCatalog.Get("ExportSourceAudioChanged"));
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
                document.FrameRate.Numerator, prepared.FilePath is not null, VideoExportCapabilities.Get(settings.Codec).Name,
                FrameRate: settings.FrameRate, Container: settings.Container, Alpha: settings.Alpha);
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    public static long FrameCount(VideoTime start, VideoTime duration, FrameRate rate) => rate.CountFrames(start, duration);

    private static async Task EncodeAsync(string folder, string temporary, string? audio, ProjectDocument document,
        long count, VideoExportOptions options, VideoExportSettings settings, ChapterMetadata[] chapters,
        Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render, IProgress<double>? progress,
        ExportBufferPlan plan, CancellationToken token, ExportProfile? profile, GpuFrameSource? gpu)
    {
        token.ThrowIfCancellationRequested();
        var stride = checked(document.Width * 4);
        var frameSize = checked(stride * document.Height);
        var capacity = checked(frameSize + plan.PaddingBytes);
        var rate = document.FrameRate;
        var start = profile is null ? 0 : Stopwatch.GetTimestamp();
        VideoEncoderHandle Open()
        {
            if (gpu is not null)
            {
                try
                {
                    return VideoEncoderHandle.OpenGpu(Path.Combine(folder, "gpu.nut"), document.Width,
                        document.Height, rate.Numerator, rate.Denominator, (int)settings.Codec, (int)settings.EncodeMode,
                        (int)settings.Container, (int)settings.RateControl, settings.Quality, settings.VideoBitrate,
                        settings.Speed, settings.Alpha, gpu.Device);
                }
                catch (Exception error) when (error is InvalidDataException or EntryPointNotFoundException)
                {
                    // No frame has been evaluated. Preserve the requested encoder policy on the pixel input path.
                    gpu = null;
                    if (profile is not null)
                    {
                        profile.GpuFallbackReason = error.Message;
                    }
                }
            }
            return VideoEncoderHandle.Open(Path.Combine(folder, "video.nut"), document.Width,
                document.Height, rate.Numerator, rate.Denominator, (int)settings.Codec, (int)settings.EncodeMode,
                (int)settings.Container, (int)settings.RateControl, settings.Quality, settings.VideoBitrate, settings.Speed, settings.Alpha);
        }
        using var encoder = Open();
        using var stop = token.Register(encoder.Cancel);
        token.ThrowIfCancellationRequested();
        options.EncoderSelected?.Invoke(encoder.Backend, encoder.FallbackReason);
        foreach (var chapter in chapters)
        {
            encoder.AddChapter(chapter.Start, chapter.End, chapter.Title);
        }
        if (profile is not null)
        {
            profile.Encoder = encoder.Backend;
            profile.ActivePlan = gpu?.Plan ?? plan;
            profile.Open = Stopwatch.GetElapsedTime(start);
            start = Stopwatch.GetTimestamp();
        }
        var i = 0L;
        void Written(long write)
        {
            profile?.Written(write);
            if (i % 12 == 0)
            {
                progress?.Report((double)i / count);
            }
            i++;
        }
        if (gpu is not null)
        {
            await foreach (var texture in OrderedFrames.Render(rate, count, gpu.Plan, gpu.Render, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var write = profile is null ? 0 : Stopwatch.GetTimestamp();
                encoder.WriteGpu(texture, i);
                if (profile is not null)
                {
                    profile.GpuFrames++;
                }
                Written(write);
            }
        }
        else
        {
            await foreach (var bytes in OrderedFrames.Render(rate, count, plan, render, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                if (bytes.Length != capacity)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("ExportFrameSizeMismatch"));
                }
                var write = profile is null ? 0 : Stopwatch.GetTimestamp();
                encoder.Write(bytes.Span, stride, i);
                Written(write);
            }
        }
        token.ThrowIfCancellationRequested();
        if (profile is not null)
        {
            profile.Frames = Stopwatch.GetElapsedTime(start);
            start = Stopwatch.GetTimestamp();
        }
        encoder.Complete(temporary, audio);
        if (profile is not null)
        {
            profile.Mux = Stopwatch.GetElapsedTime(start);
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
            throw new FileNotFoundException(LanguageCatalog.Get("ExportSourceAudioMissing"), source.FullName);
        }
        if (!Enum.IsDefined(options.Codec) || !Enum.IsDefined(options.EncodeMode))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!VideoContainers.IsVideo(output.FullName) ||
            output.FullName.Equals(source?.FullName, comparison) || output.LinkTarget != null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportSeparateFileRequired"));
        }
        if (output.Exists && !options.Overwrite)
        {
            throw new IOException(LanguageCatalog.Get("ExportVideoExists"));
        }
    }
}
