using System.Globalization;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

internal sealed record PreparedAudio(string? FilePath, double Duration)
{
    internal static async Task<PreparedAudio> CreateAsync(string executable, string probe, string folder,
        string? input, VideoRange range, double duration, VideoExportOptions options, CancellationToken token)
    {
        var mix = options.Mix;
        if (input == null && mix == null)
        {
            return new(null, duration);
        }
        if (input != null && options.CopyCompatibleAudio && range.Start == 0 && range.End == null)
        {
            var original = await ExportProbe.CopyDurationAsync(probe, input, duration, token).ConfigureAwait(false);
            if (original is { } copyLength && await CanMuxAsync(executable, input, folder, token).ConfigureAwait(false))
            {
                return new(input, copyLength);
            }
        }

        var arguments = new List<string> { "-nostdin", "-n", "-loglevel", "error", "-xerror" };
        if (mix != null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mix.SampleRate);
            var pcm = Path.Combine(folder, "mix.f32");
            await using (var stream = new FileStream(pcm, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await mix.WriteAsync(stream, token).ConfigureAwait(false);
                if (stream.Length == 0 || stream.Length % (2 * sizeof(float)) != 0)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidMix"));
                }
            }
            arguments.AddRange(["-f", "f32le", "-ar", mix.SampleRate.ToString(CultureInfo.InvariantCulture),
                "-ac", "2", "-i", pcm]);
        }
        else
        {
            arguments.AddRange(["-i", input!]);
        }
        var length = duration.ToString("0.#########", CultureInfo.InvariantCulture);
        var offset = range.Start.ToString("0.#########", CultureInfo.InvariantCulture);
        var trim = mix != null || range.Start == 0 ? "" : $"atrim=start={offset},asetpts=PTS-STARTPTS,";
        var audio = Path.Combine(folder, "audio.m4a");
        arguments.AddRange(["-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
            "-af", $"{trim}apad=whole_dur={length},atrim=end={length}", "-c:a", "aac", "-b:a", "256k", audio]);
        await ExportTool.RunAsync(executable, arguments, token).ConfigureAwait(false);
        return new(audio, duration);
    }

    private static async Task<bool> CanMuxAsync(string executable, string input, string folder, CancellationToken token)
    {
        var path = Path.Combine(folder, "check.m4a");
        var result = await ExportTool.RunAsync(executable,
            ["-nostdin", "-n", "-loglevel", "error", "-xerror", "-i", input, "-map", "0:a:0",
                "-map_metadata", "-1", "-map_chapters", "-1", "-frames:a", "1", "-c:a", "copy", "-f", "mp4", path],
            token, allowFailure: true).ConfigureAwait(false);
        return result != null && File.Exists(path) && new FileInfo(path).Length > 0;
    }
}
