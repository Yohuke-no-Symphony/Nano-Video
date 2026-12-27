using System.Diagnostics;
using System.Globalization;

namespace VisualMusic.Media;

internal static class AudioDecoder
{
    internal const int SAMPLE_RATE = 48000;

    internal static async Task DecodeAsync(string path, FileStream destination, CancellationToken token,
        bool stereo = false, int sampleRate = SAMPLE_RATE)
    {
        token.ThrowIfCancellationRequested();
        var source = Path.GetFullPath(path);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("找不到音频文件。", source);
        }

        var start = new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-nostdin", "-hide_banner", "-loglevel", "error", "-xerror", "-i", source, "-map", "0:a:0",
                // 浮点输出默认混合两个同相声道时会增加 3 dB，显式限定混合矩阵的总增益。
                "-vn", "-sn", "-dn", "-af", "aresample=rematrix_maxval=1.0",
                "-ar", sampleRate.ToString(CultureInfo.InvariantCulture), "-ac", stereo ? "2" : "1",
                "-f", "f32le", "pipe:1"
            }
        };
        using var process = Process.Start(start) ?? throw new IOException("无法启动 FFmpeg。");
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.StandardOutput.BaseStream.CopyToAsync(destination, token).ConfigureAwait(false);
            await destination.FlushAsync(token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            var message = (await errors.ConfigureAwait(false)).Trim();
            var frameSize = sizeof(float) * (stereo ? 2 : 1);
            if (process.ExitCode != 0 || destination.Length == 0 || destination.Length % frameSize != 0)
            {
                throw new InvalidDataException($"音频解码失败。{message}");
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            await errors.ConfigureAwait(false);
        }
    }
}
