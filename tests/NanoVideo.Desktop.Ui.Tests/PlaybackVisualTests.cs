using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using NanoVideo.Desktop.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackVisualTests
{
    [AvaloniaFact]
    public void PlaybackAndMirrorFollowTheClockAcrossReattachmentAndReturnToStaticFrames()
    {
        var source = new SkiaFrameView();
        var mirror = source.CreateMirror();
        var main = new Window { Width = 160, Height = 90, Content = source };
        var secondary = new Window { Width = 100, Height = 100, Content = mirror };
        long slot = 0;
        try
        {
            source.Present(new(16, 9), (canvas, _) => canvas.DrawColor(slot == 0 ? SKColors.Red : SKColors.Blue),
                slot: _ => (slot, false));
            main.Show();
            secondary.Show();
            Assert.Equal(SKColors.Red, Center(main));
            Assert.Equal(SKColors.Red, Center(secondary));
            Assert.NotNull(ElementComposition.GetElementChildVisual(source));
            Assert.NotNull(ElementComposition.GetElementChildVisual(mirror));

            slot = 1;
            Assert.Equal(SKColors.Blue, Center(main));
            Assert.Equal(SKColors.Blue, Center(secondary));
            secondary.Content = null;
            using var detached = secondary.CaptureRenderedFrame();
            main.Width = 240;
            slot = 0;
            Assert.Equal(SKColors.Red, Center(main));
            secondary.Content = mirror;
            Assert.Equal(SKColors.Red, Center(secondary));

            source.Present(new(16, 9), (canvas, _) => canvas.DrawColor(SKColors.Green));
            slot = 1;
            Assert.Equal(SKColors.Green, Center(main));
            Assert.Equal(SKColors.Green, Center(secondary));
            Assert.Null(ElementComposition.GetElementChildVisual(source));
            Assert.Null(ElementComposition.GetElementChildVisual(mirror));
        }
        finally
        {
            secondary.Close();
            main.Close();
        }
    }

    private static SKColor Center(Window window)
    {
        using var capture = window.CaptureRenderedFrame();
        using var memory = new MemoryStream();
        capture!.Save(memory, PngBitmapEncoderOptions.Default);
        using var pixels = SKBitmap.Decode(memory.ToArray());
        return pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);
    }
}
