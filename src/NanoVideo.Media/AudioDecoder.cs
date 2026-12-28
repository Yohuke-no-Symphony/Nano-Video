using System.Runtime.InteropServices;
using NanoVideo.Localization;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal static class AudioDecoder
{
    internal const int SAMPLE_RATE = 48000;

    internal static Task DecodeAsync(string path, FileStream destination, CancellationToken token,
        bool stereo = false, int sampleRate = SAMPLE_RATE)
    {
        token.ThrowIfCancellationRequested();
        var source = Path.GetFullPath(path);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(LanguageCatalog.Get("MediaAudioMissing"), source);
        }
        return Task.Run(() =>
        {
            using var decoder = new NativeAudioDecoder(source, stereo);
            using var interrupt = token.Register(decoder.Cancel);
            decoder.Open(sampleRate);
            var samples = new float[16384];
            while (decoder.Read(samples) is > 0 and var length)
            {
                token.ThrowIfCancellationRequested();
                destination.Write(MemoryMarshal.AsBytes(samples.AsSpan(0, length)));
            }
            token.ThrowIfCancellationRequested();
            destination.Flush();
            if (destination.Length == 0)
            {
                throw new InvalidDataException(LanguageCatalog.Format("MediaAudioNoSamples", source));
            }
        }, token);
    }
}
