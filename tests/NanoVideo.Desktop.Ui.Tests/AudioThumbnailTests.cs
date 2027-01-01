using NanoVideo.Desktop.Assets;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AudioThumbnailTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-audio-thumbnail-");

    [Fact]
    public async Task WholeFileShowsBothChannelsIncludingOppositePolarityAndLastFrame()
    {
        const int COUNT = 131073;
        var path = Path.Combine(root.FullName, "源音频.wav");
        SourceTestAudio.Write(path, COUNT, index => index switch
        {
            0 => (16384, 0),
            COUNT / 2 => (24576, -24576),
            COUNT - 1 => (0, -32768),
            _ => (0, 0)
        });

        var bytes = await AudioThumbnail.RenderAsync(path, 128, TestContext.Current.CancellationToken);
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.Equal((128, 64), (bitmap.Width, bitmap.Height));
        Assert.Equal(255, bitmap.GetPixel(0, 22).Alpha);
        Assert.Equal(0, bitmap.GetPixel(0, 8).Alpha);
        Assert.Equal(255, bitmap.GetPixel(64, 13).Alpha);
        Assert.Equal(255, bitmap.GetPixel(127, 5).Alpha);
        Assert.Equal(0, bitmap.GetPixel(96, 13).Alpha);
        Assert.Equal(0, bitmap.GetPixel(32, 13).Alpha);
    }

    [Fact]
    public async Task ShortSilentSourceHasACenteredBaselineOnTransparentBackground()
    {
        var path = Path.Combine(root.FullName, "silent.wav");
        SourceTestAudio.Write(path, 12, _ => (0, 0));
        var bytes = await AudioThumbnail.RenderAsync(path, 64, TestContext.Current.CancellationToken);
        using var bitmap = SKBitmap.Decode(bytes);
        for (var x = 0; x < bitmap.Width; x++)
        {
            Assert.Equal(0, bitmap.GetPixel(x, 0).Alpha);
            Assert.Equal(new SKColor(102, 221, 166), bitmap.GetPixel(x, bitmap.Height / 2));
            Assert.Equal(0, bitmap.GetPixel(x, bitmap.Height - 1).Alpha);
        }
    }

    [Fact]
    public async Task CanceledRequestDoesNotOpenTheInput()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AudioThumbnail.RenderAsync(Path.Combine(root.FullName, "absent.wav"), 80, new CancellationToken(true)));
    }

    public void Dispose() => root.Delete(true);
}
