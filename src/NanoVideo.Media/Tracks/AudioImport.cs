using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Media;

// PCM is always float. Processing takes place before mixing, analysis, clip gain or fades.
internal static class AudioImport
{
    internal static string Identity(string hash, MediaImportSettings? settings)
    {
        if (settings is not { ProcessesAudio: true })
        {
            return hash;
        }
        var recipe = FormattableString.Invariant(
            $"pcm-v1-{hash}-{settings.Channels}-{settings.Resampling}-{settings.GainDb:R}-{settings.NormalizePeak}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(recipe)));
    }

    internal static async Task DecodeAsync(string path, FileStream destination, bool stereo, int sampleRate,
        MediaImportSettings? settings, CancellationToken token)
    {
        if (settings is not { ProcessesAudio: true })
        {
            await AudioDecoder.DecodeAsync(path, destination, token, stereo, sampleRate).ConfigureAwait(false);
            return;
        }
        settings.Validate();
        var rate = settings.Resampling == ResampleQuality.High
            ? (await MediaProbe.ReadAsync(path, token).ConfigureAwait(false)).SampleRate : sampleRate;
        if (rate > 0 && rate != sampleRate)
        {
            // Keep the native decoder's treatment of gaps, negative PTS and channel matrices.
            var raw = destination.Name + ".input";
            try
            {
                await using (var pcm = new FileStream(raw, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await AudioDecoder.DecodeAsync(path, pcm, token, true, rate).ConfigureAwait(false);
                }
                await ResampleAsync(raw, destination, rate, sampleRate, token).ConfigureAwait(false);
            }
            finally
            {
                File.Delete(raw);
            }
        }
        else
        {
            await AudioDecoder.DecodeAsync(path, destination, token, true, sampleRate).ConfigureAwait(false);
        }
        await Task.Run(() => Process(destination, stereo, settings, token), token).ConfigureAwait(false);
    }

    private static async Task ResampleAsync(string raw, FileStream output, int rate, int target, CancellationToken token)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-nostdin", "-v", "error", "-f", "f32le", "-ar", rate.ToString(CultureInfo.InvariantCulture), "-ac", "2",
                "-i", raw, "-af", FormattableString.Invariant($"aresample={target}:filter_size=128:phase_shift=12:cutoff=0.97"),
                "-f", "f32le", "pipe:1"
            }
        };
        using var process = System.Diagnostics.Process.Start(start) ?? throw new IOException(LanguageCatalog.Format("MediaToolStartFailed", "ffmpeg"));
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.StandardOutput.BaseStream.CopyToAsync(output, token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            MediaTools.Stop(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        if (process.ExitCode != 0 || output.Length == 0 || output.Length % 8 != 0)
        {
            throw new InvalidDataException(LanguageCatalog.Format("MediaAudioNoSamples", await error.ConfigureAwait(false)));
        }
    }

    private static void Process(FileStream pcm, bool stereo, MediaImportSettings settings, CancellationToken token)
    {
        var buffer = new float[16384];
        var length = pcm.Length;
        var gain = Math.Pow(10, settings.GainDb / 20);
        if (settings.NormalizePeak)
        {
            var peak = Scan(false);
            if (peak > 0)
            {
                gain /= peak;
            }
        }
        Scan(true);
        if (!stereo)
        {
            pcm.SetLength(length / 2);
        }

        double Scan(bool write)
        {
            double peak = 0;
            for (long offset = 0; offset < length;)
            {
                token.ThrowIfCancellationRequested();
                var samples = buffer.AsSpan(0, (int)Math.Min(buffer.Length, (length - offset) / sizeof(float)));
                pcm.Position = offset;
                pcm.ReadExactly(MemoryMarshal.AsBytes(samples));
                for (var i = 0; i < samples.Length; i += 2)
                {
                    var left = float.IsFinite(samples[i]) ? samples[i] : 0;
                    var right = float.IsFinite(samples[i + 1]) ? samples[i + 1] : 0;
                    switch (settings.Channels)
                    {
                        case AudioChannels.Mono:
                            left = right = .5f * left + .5f * right;
                            break;
                        case AudioChannels.Left:
                            right = left;
                            break;
                        case AudioChannels.Right:
                            left = right;
                            break;
                    }
                    if (!write)
                    {
                        peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
                    }
                    else if (stereo)
                    {
                        samples[i] = (float)(left * gain);
                        samples[i + 1] = (float)(right * gain);
                    }
                    else
                    {
                        samples[i / 2] = (float)((.5d * left + .5d * right) * gain);
                    }
                }
                if (write)
                {
                    pcm.Position = stereo ? offset : offset / 2;
                    pcm.Write(MemoryMarshal.AsBytes(stereo ? samples : samples[..(samples.Length / 2)]));
                }
                offset += samples.Length * sizeof(float);
            }
            return peak;
        }
    }

    internal static void Downmix(FileStream stereo, FileStream mono, CancellationToken token)
    {
        var buffer = new float[16384];
        while (stereo.Position < stereo.Length)
        {
            token.ThrowIfCancellationRequested();
            var samples = buffer.AsSpan(0, (int)Math.Min(buffer.Length, (stereo.Length - stereo.Position) / sizeof(float)));
            stereo.ReadExactly(MemoryMarshal.AsBytes(samples));
            for (var i = 0; i < samples.Length; i += 2)
            {
                samples[i / 2] = .5f * samples[i] + .5f * samples[i + 1];
            }
            mono.Write(MemoryMarshal.AsBytes(samples[..(samples.Length / 2)]));
        }
    }
}
