using System.Globalization;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

internal sealed record PreparedAudio(string? FilePath, VideoTime Duration, string? Codec = null)
{
    internal static async Task<PreparedAudio> CreateAsync(string executable, string probe, string folder,
        string? input, VideoRange range, VideoTime duration, MixedAudioSource? mix, VideoExportSettings settings, CancellationToken token)
    {
        var mode = settings.Audio;
        if (mode == AudioExportMode.None || input == null && mix == null)
        {
            return new(null, duration);
        }
        if (input != null && mode == AudioExportMode.CopyCompatible && range.Start == 0 && range.End == null)
        {
            var original = await ExportProbe.CopySourceAsync(probe, input, duration, settings.Container, token).ConfigureAwait(false);
            if (original is not null && await CanMuxAsync(executable, input, folder, settings.Container, token).ConfigureAwait(false))
            {
                return original;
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
        var (codec, extension) = mode switch
        {
            AudioExportMode.Pcm => ("pcm_s16le", ".wav"),
            AudioExportMode.Opus => ("libopus", ".opus"),
            _ when settings.Container == VideoContainer.WebM => ("libopus", ".opus"),
            _ => ("aac", ".m4a")
        };
        var audio = Path.Combine(folder, "audio" + extension);
        arguments.AddRange(["-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
            "-af", $"{trim}apad=whole_dur={length},atrim=end={length}", "-c:a", codec]);
        if (mode == AudioExportMode.Pcm)
        {
            arguments.AddRange(["-ar", "48000", "-ac", "2"]);
        }
        else
        {
            arguments.AddRange(["-b:a", settings.AudioBitrate.ToString(CultureInfo.InvariantCulture)]);
        }
        if (codec == "libopus" && duration < .020)
        {
            // Keep the encoder delay and end padding on separate packets for short cuts.
            arguments.AddRange(["-frame_duration", "2.5"]);
        }
        arguments.Add(audio);
        await ExportTool.RunAsync(executable, arguments, token).ConfigureAwait(false);
        return new(audio, duration, codec == "libopus" ? "opus" : codec);
    }

    private static async Task<bool> CanMuxAsync(string executable, string input, string folder, VideoContainer container, CancellationToken token)
    {
        var path = Path.Combine(folder, "check" + container.Extension());
        var result = await ExportTool.RunAsync(executable,
            ["-nostdin", "-n", "-loglevel", "error", "-xerror", "-i", input, "-map", "0:a:0",
                "-map_metadata", "-1", "-map_chapters", "-1", "-frames:a", "1", "-c:a", "copy", path],
            token, allowFailure: true).ConfigureAwait(false);
        return result != null && File.Exists(path) && new FileInfo(path).Length > 0;
    }
}
