using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourceScope
{
    private static Pen WavePen => WorkbenchTheme.Stroke("WorkbenchEnvelope");
    private static Pen OverlayPen => WorkbenchTheme.Stroke("WorkbenchWaveOverlay");
    private static Pen LeftChannelPen => WorkbenchTheme.Stroke("WorkbenchWaveLeft", 1.2);
    private static Pen RightChannelPen => WorkbenchTheme.Stroke("WorkbenchWaveRight", 1.2);

    private static uint[] Colorize(SourceAudioPreview data, SpectrumGradient gradient, CancellationToken token)
    {
        const int BINS = TimelineAudioBlock.BINS;
        var width = data.Minimum.Length;
        var pixels = new uint[data.Spectrum.Length];
        for (var x = 0; x < width; x++)
        {
            token.ThrowIfCancellationRequested();
            for (var bin = 0; bin < BINS; bin++)
            {
                pixels[(BINS - 1 - bin) * width + x] = gradient[data.Spectrum[x * BINS + bin]];
            }
        }
        return pixels;
    }

    private static Bitmap CreateSpectrogram(uint[] pixels, int width)
    {
        var data = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, data.AddrOfPinnedObject(),
                new(width, TimelineAudioBlock.BINS), new(96, 96), width * sizeof(uint));
        }
        finally
        {
            data.Free();
        }
    }

    private void DrawAudio(DrawingContext context, Rect content, SourceAudioPreview data, double offset)
    {
        var stacked = spectrogram != null && content.Height >= 104;
        var height = stacked ? Math.Round(content.Height * .4) : content.Height;
        if (spectrogram != null)
        {
            var top = stacked ? height : 0;
            var area = new Rect(0, content.Y + top, content.Width, content.Height - top);
            context.DrawImage(spectrogram, area);
            if (stacked)
            {
                context.DrawLine(TimelinePaint.Edge, area.TopLeft, area.TopRight);
                DrawFrequencies(context, area);
            }
        }
        var center = content.Y + height / 2;
        double Y(float sample) => center - Math.Clamp(sample, -1, 1) * height * .46;
        context.DrawLine(TimelinePaint.Edge, new(0, center), new(content.Width, center));
        if (data.Stereo.Length > 0)
        {
            var step = content.Width / (range.Span * AudioMix.SAMPLE_RATE);
            var first = range.Pixel(offset + data.FirstSample / (double)AudioMix.SAMPLE_RATE, content.Width);
            for (var channel = 0; channel < 2; channel++)
            {
                var pen = channel == 0 ? LeftChannelPen : RightChannelPen;
                for (var i = 0; i + 1 < data.Stereo.Length / 2; i++)
                {
                    var x = first + i * step;
                    var index = 2 * i + channel;
                    var p = new Point(x, Y(data.Stereo[index]));
                    context.DrawLine(pen, p, new(x + step, Y(data.Stereo[index + 2])));
                    if (step >= 4)
                    {
                        context.DrawEllipse(pen.Brush, null, p, 1.8, 1.8);
                    }
                }
            }
            return;
        }
        var stroke = stacked || spectrogram == null ? WavePen : OverlayPen;
        var scale = content.Width / data.Minimum.Length;
        for (var i = 0; i < data.Minimum.Length; i++)
        {
            var x = (i + .5) * scale;
            context.DrawLine(stroke, new(x, Y(data.Maximum[i]) - .4), new(x, Y(data.Minimum[i]) + .4));
        }
    }

    private static void DrawFrequencies(DrawingContext context, Rect area)
    {
        var bottom = TimelineAudioBlock.Frequency(0);
        var top = TimelineAudioBlock.Frequency(TimelineAudioBlock.BINS - 1);
        ReadOnlySpan<int> frequencies = [100, 1000, 10000];
        foreach (var frequency in frequencies)
        {
            var y = area.Bottom - area.Height * Math.Log(frequency / bottom, top / bottom);
            var label = frequency < 1000 ? $"{frequency} Hz" : $"{frequency / 1000} kHz";
            context.DrawLine(TimelinePaint.Grid, new(0, y), new(area.Width, y));
            context.FillRectangle(AxisBadgeBrush, new(1, y - 6, 38, 12), 2);
            TimelinePaint.Label(context, label, 4, y, 35, TimelinePaint.Muted, 9);
        }
    }
}
