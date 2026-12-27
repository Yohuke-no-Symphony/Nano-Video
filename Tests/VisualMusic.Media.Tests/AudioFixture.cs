using System.Text;

namespace VisualMusic.Media.Tests;

internal sealed class AudioFixture : IDisposable
{
    internal AudioFixture(double duration = 2, bool silent = false)
    {
        DirectoryPath = Directory.CreateTempSubdirectory("VisualMusic-audio-").FullName;
        Path = System.IO.Path.Combine(DirectoryPath, "立体声 01.wav");
        const int SAMPLE_RATE = 48000;
        var frames = (int)(duration * SAMPLE_RATE);
        using var writer = new BinaryWriter(File.Create(Path), Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 4);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(SAMPLE_RATE);
        writer.Write(SAMPLE_RATE * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 4);
        for (var i = 0; i < frames; i++)
        {
            var sample = silent || i >= frames / 2 ? (short)0 : (short)(16384 * Math.Sin(Math.Tau * 937.5 * i / SAMPLE_RATE));
            writer.Write(sample);
            writer.Write(sample);
        }
    }

    internal string DirectoryPath { get; }
    internal string Path { get; }

    public void Dispose()
    {
        Directory.Delete(DirectoryPath, true);
    }
}
