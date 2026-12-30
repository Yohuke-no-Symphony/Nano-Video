using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class RenderPreferencesViewModel : ObservableObject
{
    private static readonly PreviewQuality[] qualities =
        [PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto];
    private static readonly int[] rates = [.. PreviewFrameRates.Choices];
    private readonly UserSettings original;

    public RenderPreferencesViewModel(UserSettings settings)
    {
        original = settings;
        DecodeMode = (int)settings.PreviewDecodeMode;
        QualityIndex = Array.IndexOf(qualities, PreviewQualitySettings.Parse(settings.PreviewQuality));
        FrameRateIndex = Array.IndexOf(rates, PreviewFrameRates.Normalize(settings.PreviewFrameRate));
        var cache = PreviewGpuCache.Normalize(settings.PreviewGpuCacheMiB);
        CacheMode = cache == 0 ? 0 : 1;
        CacheMiB = cache == 0 ? Math.Min(2048, PreviewGpuCache.MaximumMiB) : cache;
    }

    public string[] QualityLabels => qualities.Select(value => UiLanguage.Get($"Preview{value}")).ToArray();
    public string[] FrameRateLabels => rates.Select(value => value == 0
        ? UiLanguage.Get("Settings.MatchTimeline") : $"{value} fps").ToArray();
    public int DecodeMode { get; set; }
    public int QualityIndex { get; set; }
    public int FrameRateIndex { get; set; }
    public decimal? CacheMiB { get; set; }
    public decimal MaximumMiB => PreviewGpuCache.MaximumMiB;
    public string CacheMaximum => UiLanguage.Format("Settings.CacheMaximum", MaximumMiB);
    public string CacheHint => UiLanguage.Get(CustomCache ? "Settings.CacheCustomHint" : "Settings.CacheAutomaticHint");
    public bool CustomCache => CacheMode == 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomCache))]
    [NotifyPropertyChangedFor(nameof(CacheHint))]
    private int cacheMode;

    internal void RefreshLabels()
    {
        var (quality, rate) = (QualityIndex, FrameRateIndex);
        OnPropertyChanged(nameof(QualityLabels));
        OnPropertyChanged(nameof(FrameRateLabels));
        OnPropertyChanged(nameof(CacheMaximum));
        OnPropertyChanged(nameof(CacheHint));
        QualityIndex = quality;
        FrameRateIndex = rate;
        OnPropertyChanged(nameof(QualityIndex));
        OnPropertyChanged(nameof(FrameRateIndex));
    }

    internal UserSettings Build(UserSettings current)
    {
        var cache = 0;
        if (CustomCache)
        {
            if (CacheMiB is not { } value || value < 1 || value > MaximumMiB || decimal.Truncate(value) != value)
            {
                throw new InvalidDataException(UiLanguage.Format("Settings.InvalidGpuCache", MaximumMiB));
            }
            cache = (int)value;
        }

        // Other windows can change settings through the preview toolbar. Commit only fields edited on this page.
        var quality = qualities[QualityIndex].ToString();
        var rate = rates[FrameRateIndex];
        var decode = (HardwareMode)DecodeMode;
        return current with
        {
            PreviewDecodeMode = decode == original.PreviewDecodeMode ? current.PreviewDecodeMode : decode,
            PreviewQuality = quality == original.PreviewQuality ? current.PreviewQuality : quality,
            PreviewFrameRate = rate == original.PreviewFrameRate ? current.PreviewFrameRate : rate,
            PreviewGpuCacheMiB = cache == original.PreviewGpuCacheMiB ? current.PreviewGpuCacheMiB : cache
        };
    }
}
