using SkiaSharp;

namespace NanoVideo.Rendering.Tests.Effects;

internal static class EffectEvidence
{
    internal static void Save(SKBitmap pixels, string name)
    {
        var directory = Environment.GetEnvironmentVariable("NANOVIDEO_EFFECT_FRAMES");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name + ".png");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            Assert.True(pixels.Encode(stream, SKEncodedImageFormat.Png, 100));
        }
    }
}
