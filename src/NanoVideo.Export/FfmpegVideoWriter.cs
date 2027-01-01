using System.Diagnostics;
using NanoVideo.Localization;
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
        ExportProfile? profile = null,
        Func<Task<(ExportEncoder Encoder, GpuFrameSource? Frames)>>? bind = null)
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
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            var audioTask = bind is not null && options.Mix is not null
                ? Task.Run(() => PrepareAsync(cancel), cancel.Token) : PrepareAsync(cancel);
            PreparedAudio prepared;
            ChapterMetadata[] metadata;
            long count;
            try
            {
                using var local = bind is null ? ExportEncoder.Open(scratch.FullName, settings, 0, profile) : null;
                var (session, gpu) = bind is null ? (local!, default(GpuFrameSource)) : await bind().ConfigureAwait(false);
                var encoder = session.Handle;
                using var stop = cancel.Token.Register(encoder.Cancel);
                cancel.Token.ThrowIfCancellationRequested();
                options.EncoderSelected?.Invoke(encoder.Backend, encoder.FallbackReason);

                // Only the worker's synchronized AudioMix supports concurrent evaluation. Direct packet
                // copy can trim AAC padding, so its probed duration must precede frame and chapter counts.
                var directCopy = source is not null && settings.Audio == AudioExportMode.CopyCompatible &&
                    document.Range.Start == 0 && document.Range.End is null;
                var overlap = bind is not null && !directCopy;
                var effective = overlap ? duration : (await audioTask.ConfigureAwait(false)).Duration;
                metadata = ChapterMetadata.Build(chapters, effective);
                count = FrameCount(document.Range.Start, effective, document.FrameRate);
                await EncodeAsync(session, document, count, metadata, render, progress, plan, cancel.Token, profile,
                    gpu).ConfigureAwait(false);
                prepared = await audioTask.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var mux = profile is null ? 0 : Stopwatch.GetTimestamp();
                encoder.Complete(temporary, prepared.FilePath);
                if (profile is not null)
                {
                    profile.Mux = Stopwatch.GetElapsedTime(mux);
                    profile.FirstPacketTimestamp = encoder.FirstPacketTimestamp;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && cancel.IsCancellationRequested)
            {
                // A mix failure interrupted rendering. Preserve that error, including the tool's diagnostic.
                await audioTask.ConfigureAwait(false);
                throw;
            }
            finally
            {
                if (!audioTask.IsCompleted)
                {
                    await cancel.CancelAsync().ConfigureAwait(false);
                }
                await ((Task)audioTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            var start = profile is null ? 0 : Stopwatch.GetTimestamp();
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

        async Task<PreparedAudio> PrepareAsync(CancellationTokenSource cancel)
        {
            var started = profile is null ? 0 : Stopwatch.GetTimestamp();
            try
            {
                return await PreparedAudio.CreateAsync(executable, probe, scratch.FullName, source?.FullName,
                    document.Range, duration, options.Mix, settings, cancel.Token).ConfigureAwait(false);
            }
            catch
            {
                await cancel.CancelAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                if (profile is not null)
                {
                    profile.AudioStarted = started;
                    profile.Audio = Stopwatch.GetElapsedTime(started);
                }
            }
        }
    }

    public static long FrameCount(VideoTime start, VideoTime duration, FrameRate rate) => rate.CountFrames(start, duration);

    private static async Task EncodeAsync(ExportEncoder session, ProjectDocument document, long count,
        ChapterMetadata[] chapters, Func<FrameContext, CancellationToken, Task<ReadOnlyMemory<byte>>> render,
        IProgress<double>? progress, ExportBufferPlan plan, CancellationToken token, ExportProfile? profile, GpuFrameSource? gpu)
    {
        token.ThrowIfCancellationRequested();
        var stride = checked(document.Width * 4);
        var frameSize = checked(stride * document.Height);
        var capacity = checked(frameSize + plan.PaddingBytes);
        var rate = document.FrameRate;
        var encoder = session.Handle;
        var start = profile is null ? 0 : Stopwatch.GetTimestamp();
        foreach (var chapter in chapters)
        {
            encoder.AddChapter(chapter.Start, chapter.End, chapter.Title);
        }
        if (profile is not null)
        {
            profile.ActivePlan = gpu?.Plan ?? plan;
            profile.QueueConversion = gpu?.QueueConversion ?? false;
            profile.FramesStarted = start;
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
                await texture.Ready.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var write = profile is null ? 0 : Stopwatch.GetTimestamp();
                if (gpu.QueueConversion)
                {
                    encoder.QueueGpu(texture.Texture, i);
                }
                else
                {
                    encoder.WriteGpu(texture.Texture, i);
                }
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
