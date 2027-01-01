using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

// Published tables are immutable. An analysis worker can keep using its table while the UI edits a preview.
internal sealed class SpectrumGradient
{
    public static readonly string[][] Presets =
    [
        ["#101526", "#138FB5", "#FFF3D5"],
        ["#0C1028", "#A345A7", "#FFF384"],
        ["#0B1A22", "#23836E", "#B7FFF2"],
        ["#000000", "#808080", "#FFFFFF"]
    ];

    private readonly Color low;
    private readonly Color middle;
    private readonly Color high;
    private readonly uint[] colors = new uint[256];

    public SpectrumGradient(Color low, Color middle, Color high)
    {
        this.low = low;
        this.middle = middle;
        this.high = high;
        ReadOnlySpan<uint> stops = Matches(Color.Parse(Presets[0][0]), Color.Parse(Presets[0][1]), Color.Parse(Presets[0][2]))
            ? [0x101526, 0x202249, 0x3B3382, 0x355EAF, 0x138FB5, 0x46CDBD, 0xF5E18B, 0xFF965B, 0xFFF3D5]
            : [low.ToUInt32(), middle.ToUInt32(), high.ToUInt32()];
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
    }

    public uint this[byte intensity] => colors[intensity];

    public bool Matches(Color first, Color midpoint, Color last) => low == first && middle == midpoint && high == last;
}
