using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class SourceTestAudio
{
    public static void Write(string path, int count, Func<int, (short Left, short Right)> sample)
    {
        const int RATE = AudioMix.SAMPLE_RATE;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + count * 4);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(RATE);
        writer.Write(RATE * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(count * 4);
        for (var i = 0; i < count; i++)
        {
            var (left, right) = sample(i);
            writer.Write(left);
            writer.Write(right);
        }
    }
}
