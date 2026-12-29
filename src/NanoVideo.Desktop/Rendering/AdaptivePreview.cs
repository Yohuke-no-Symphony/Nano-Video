namespace NanoVideo.Desktop.Rendering;

internal sealed class AdaptivePreview
{
    private readonly Lock gate = new();
    private int divisor = 1;
    private int over;
    private int under;

    internal int Select(PreviewQuality quality, bool playing, bool scrubbing, bool scalable)
    {
        if (!scalable || !playing && !scrubbing)
        {
            return 1;
        }
        return quality switch
        {
            PreviewQuality.Full => 1,
            PreviewQuality.Half => 2,
            PreviewQuality.Quarter => 4,
            _ => Math.Max(scrubbing ? 2 : 1, Volatile.Read(ref divisor))
        };
    }

    internal void Reset()
    {
        lock (gate)
        {
            Volatile.Write(ref divisor, 1);
            over = under = 0;
        }
    }

    internal void Observe(int actual, double workSeconds, double frameSeconds)
    {
        lock (gate)
        {
            if (actual != divisor)
            {
                return;
            }
            // 留下约 20% 帧预算给界面和调度。回升一级需要能承担约四倍像素，采用较长窗口避免来回切换。
            over = workSeconds > frameSeconds * .8 ? over + 1 : 0;
            under = workSeconds < frameSeconds * .2 ? under + 1 : 0;
            if (over >= 3 && divisor < 4)
            {
                Volatile.Write(ref divisor, divisor * 2);
                over = under = 0;
            }
            else if (under >= 30 && divisor > 1)
            {
                Volatile.Write(ref divisor, divisor / 2);
                over = under = 0;
            }
        }
    }
}
