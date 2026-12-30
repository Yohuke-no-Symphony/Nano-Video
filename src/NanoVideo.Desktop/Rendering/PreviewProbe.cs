using Avalonia.Controls;
using Avalonia.Threading;
using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Rendering;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rendering;

internal static class PreviewProbe
{
    public static Window Create()
    {
        var view = new SkiaFrameView();
        var window = new Window { Title = "NanoVideo · HLSL", Width = 960, Height = 540, Content = view };
        WindowHeader.Attach(window);
        var frames = new Queue<long>([2388, 2400, 2412]);
        void NextFrame()
        {
            if (!frames.TryDequeue(out var index))
            {
                window.Close();
                return;
            }

            var frame = new FrameContext(index, new(60));
            var completed = 0;
            view.Present(new(1920, 1080), (canvas, context) =>
            {
                if (Interlocked.Exchange(ref completed, 1) != 0)
                {
                    return;
                }

                var info = new SKImageInfo(1920, 1080);
                using var surface = context is null ? SKSurface.Create(info) : SKSurface.Create(context, false, info);
                ScoreProbe.Draw(surface.Canvas, frame);
                surface.Draw(canvas, 0, 0, null);
                using var row = new SKBitmap(1920, 1);
                if (!surface.ReadPixels(row.Info, row.GetPixels(), row.RowBytes, 0, 808))
                {
                    throw new InvalidOperationException(UiLanguage.Get("PreviewReadPixelsFailed"));
                }

                var edge = Array.FindIndex(row.Pixels, color => color.Green > 175 && (color.Red < 90 || color.Blue < 100));
                Console.WriteLine($"preview {context?.Backend.ToString() ?? "CPU"} frame={index} left={edge}");
                if (Math.Abs(edge - (960 + (2400 - index) * 5)) > 1)
                {
                    throw new InvalidOperationException(UiLanguage.Get("PreviewBarPositionMismatch"));
                }

                Dispatcher.UIThread.Post(NextFrame);
            });
        }

        window.Opened += (_, _) => NextFrame();
        return window;
    }
}
