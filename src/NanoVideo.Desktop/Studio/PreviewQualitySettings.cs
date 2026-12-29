using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Studio;

internal static class PreviewQualitySettings
{
    public static PreviewQuality Parse(string? value) => value switch
    {
        nameof(PreviewQuality.Half) => PreviewQuality.Half,
        nameof(PreviewQuality.Quarter) => PreviewQuality.Quarter,
        nameof(PreviewQuality.Auto) => PreviewQuality.Auto,
        _ => PreviewQuality.Full
    };
}
