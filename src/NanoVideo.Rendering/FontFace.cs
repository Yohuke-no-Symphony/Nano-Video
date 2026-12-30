using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace NanoVideo.Rendering;

// An evicted face may still be leased by a concurrent frame.
internal sealed class FontFace(SKTypeface typeface) : IDisposable
{
    private int references = 1;
    private readonly Lazy<SKShaper> shaper = new(() => new(typeface));
    internal SKTypeface Typeface { get; } = typeface;
    internal SKShaper Shaper => shaper.Value;
    internal long LastUse { get; set; }

    internal FontFace Retain()
    {
        Interlocked.Increment(ref references);
        return this;
    }

    public void Dispose()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            if (shaper.IsValueCreated)
            {
                shaper.Value.Dispose();
            }
            Typeface.Dispose();
        }
    }
}
