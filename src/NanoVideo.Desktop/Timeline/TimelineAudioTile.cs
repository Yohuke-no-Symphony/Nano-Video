using System.Buffers;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineAudioTile : IDisposable
{
    private const int BINS = TimelineAudioBlock.BINS;
    private static readonly uint[] palette = MakePalette();
    private static readonly ImmutablePen left = new(0xFF85F5D6, 1.1);
    private static readonly ImmutablePen right = new(0xFFB2CCFF, 1.1);
    private static readonly ImmutablePen envelope = new(0xFF77D9BE);
    private static readonly ImmutablePen overlay = new(0xC6E9FFFD);
    private readonly float[] samples;
    private readonly bool endsAtSource;
    private uint[] pixels;
    private Bitmap? bitmap;

    public TimelineAudioTile(TimelineTileKey key, long count)
    {
        Key = key;
        Width = (int)Math.Min(key.Width, (count - key.Start + key.Step - 1) / key.Step);
        endsAtSource = key.Start + key.Length >= count;
        samples = key.Spectrum ? [] : new float[2 * (Width + 1)];
        pixels = key.Spectrum ? new uint[BINS * Width] : [];
        if (!key.Spectrum && key.Step > 1)
        {
            // Preserve both actual bounds of the envelope even for unipolar signals.
            for (var i = 0; i < Width; i++)
            {
                samples[2 * i] = float.PositiveInfinity;
                samples[2 * i + 1] = float.NegativeInfinity;
            }
        }
    }

    public TimelineTileKey Key { get; }
    public int Width { get; }
    public long Bytes => 128 + samples.Length * sizeof(float) + (Key.Spectrum ? BINS * Width * sizeof(uint) : 0);

    public void ReadFine(TimelineAudioSource source)
    {
        if (Key.Step == 1)
        {
            source.ReadSamples(Key.Start, samples);
            return;
        }
        var length = checked((int)Math.Min(Width * Key.Step, source.SampleCount - Key.Start) * 2);
        var buffer = ArrayPool<float>.Shared.Rent(length);
        try
        {
            source.ReadSamples(Key.Start, buffer.AsSpan(0, length));
            var stride = (int)Key.Step * 2;
            for (var i = 0; i < length; i++)
            {
                var pair = i / stride * 2;
                samples[pair] = Math.Min(samples[pair], buffer[i]);
                samples[pair + 1] = Math.Max(samples[pair + 1], buffer[i]);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    public void Merge(TimelineAudioBlock block)
    {
        var start = (int)Math.Max(0, (block.FirstSample - Key.Start) / Key.Step);
        var end = block.FirstSample + block.SampleCount;
        Span<byte> bins = stackalloc byte[BINS];
        for (var x = start; x < Width; x++)
        {
            var first = Key.Start + x * Key.Step;
            if (first >= end)
            {
                break;
            }
            if (!Key.Spectrum)
            {
                block.Accumulate(first, first + Key.Step, ref samples[2 * x], ref samples[2 * x + 1]);
                continue;
            }
            bins.Clear();
            block.Accumulate(first, first + Key.Step, bins);
            for (var y = 0; y < BINS; y++)
            {
                var index = (BINS - y - 1) * Width + x;
                pixels[index] = Math.Max(pixels[index], bins[y]);
            }
        }
    }

    public void Colorize()
    {
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = palette[pixels[i]];
        }
    }

    internal static uint SpectrumColor(byte value) => palette[value];

    private static uint[] MakePalette()
    {
        ReadOnlySpan<uint> stops = [0x101526, 0x202249, 0x3B3382, 0x355EAF, 0x138FB5, 0x46CDBD, 0xF5E18B, 0xFF965B, 0xFFF3D5];
        var colors = new uint[256];
        for (var i = 0; i < colors.Length; i++)
        {
            var t = i * (stops.Length - 1d) / 255;
            var a = (int)t;
            var b = Math.Min(stops.Length - 1, a + 1);
            colors[i] = 0xff000000;
            for (var shift = 0; shift <= 16; shift += 8)
            {
                var from = (stops[a] >> shift) & 255;
                var to = (stops[b] >> shift) & 255;
                colors[i] |= (uint)double.Lerp(from, to, t - a) << shift;
            }
        }
        return colors;
    }

    public void DrawSpectrum(DrawingContext context, Rect rect, double from, double until)
    {
        if (bitmap is null)
        {
            var data = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, data.AddrOfPinnedObject(),
                    new(Width, BINS), new(96, 96), Width * sizeof(uint));
                pixels = [];
            }
            finally
            {
                data.Free();
            }
        }
        // At extreme zoom, submit only visible columns to avoid losing precision in oversized destination rectangles.
        var step = rect.Width / Width;
        var start = Math.Max(0, Math.Floor((from - rect.X) / step));
        var end = Math.Min(Width, Math.Ceiling((until - rect.X) / step));
        context.DrawImage(bitmap, new Rect(start, 0, end - start, BINS),
            new Rect(rect.X + start * step, rect.Y, step * (end - start), rect.Height));
    }

    public void DrawWave(DrawingContext context, Rect rect, bool over, double from, double until)
    {
        var step = rect.Width / Width;
        var center = rect.Center.Y;
        var scale = rect.Height * .46;
        double Y(float sample) => center - Math.Clamp(sample, -1, 1) * scale;
        var pen = over ? overlay : envelope;
        if (Key.Step > 1)
        {
            for (var i = 0; i < Width; i++)
            {
                var x = rect.X + (i + .5) * step;
                context.DrawLine(pen, new(x, Y(samples[2 * i + 1]) - .4), new(x, Y(samples[2 * i]) + .4));
            }
            return;
        }
        var first = Math.Max(0, (int)Math.Floor((from - rect.X) / step));
        var end = Math.Min(Width, (int)Math.Ceiling((until - rect.X) / step));
        for (var channel = 0; channel < 2; channel++)
        {
            var stroke = channel == 0 ? left : right;
            for (var i = first; i < end; i++)
            {
                var x = rect.X + i * step;
                var index = 2 * i + channel;
                var p = new Point(x, Y(samples[index]));
                var next = endsAtSource && i + 1 == Width ? p.Y : Y(samples[index + 2]);
                context.DrawLine(stroke, p, new(x + step, next));
                if (step >= 4)
                {
                    context.DrawEllipse(stroke.Brush, null, p, 1.7, 1.7);
                }
            }
        }
    }

    public void Dispose() => bitmap?.Dispose();
}
