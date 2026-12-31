using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineSettingsViewModel : ObservableObject
{
    private readonly ProjectDocument source;
    private readonly Action<ProjectDocument> commit;

    public TimelineSettingsViewModel(ProjectDocument source, Action<ProjectDocument> commit)
    {
        this.source = source;
        this.commit = commit;
        Revert();
    }

    public static (int Width, int Height)[] Sizes { get; } =
    [
        (1280, 720), (1920, 1080), (3840, 2160),
        (720, 1280), (1080, 1920), (2160, 3840)
    ];

    [ObservableProperty]
    private string width = "";

    [ObservableProperty]
    private string height = "";

    [ObservableProperty]
    private string rate = "";

    [ObservableProperty]
    private string start = "";

    [ObservableProperty]
    private string? end;

    [ObservableProperty]
    private bool restartAnimation;

    [ObservableProperty]
    private string error = "";

    public void SetSize(int width, int height)
    {
        Width = width.ToString();
        Height = height.ToString();
    }

    [RelayCommand]
    private void SwapSize()
    {
        (Width, Height) = (Height, Width);
    }

    [RelayCommand]
    private void FullTrack()
    {
        Start = "0";
        End = null;
        RestartAnimation = false;
    }

    [RelayCommand]
    private void Revert()
    {
        SetSize(source.Width, source.Height);
        Rate = VideoFormats.FormatRate(source.FrameRate);
        Start = source.Range.Start.ToString("R");
        End = source.Range.End?.ToString("R");
        RestartAnimation = source.Range.RestartAnimation;
        Error = "";
    }

    [RelayCommand]
    private void Apply()
    {
        if (!int.TryParse(Width, out var w) || w <= 0 || !int.TryParse(Height, out var h) || h <= 0 ||
            (w != source.Width || h != source.Height) && (w % 2 != 0 || h % 2 != 0) ||
            !VideoFormats.TryParseRate(Rate, out var fps))
        {
            Error = UiLanguage.Get("InvalidCanvasRate");
            return;
        }
        var hasEnd = !string.IsNullOrWhiteSpace(End);
        var finish = VideoTime.Zero;
        if (!VideoTime.TryParse(Start, fps, out var begin) || hasEnd && !VideoTime.TryParse(End, fps, out finish))
        {
            Error = UiLanguage.Get("VideoRangeInvalid");
            return;
        }
        var range = new VideoRange(begin, hasEnd ? finish : null, RestartAnimation);
        try
        {
            if (range != source.Range)
            {
                _ = range.Duration(new TimelineEngine(source.Sequence).Duration);
            }
            Error = "";
            commit(source with { Width = w, Height = h, FrameRate = fps, Range = range });
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
        {
            Error = ex.Message;
        }
    }
}
