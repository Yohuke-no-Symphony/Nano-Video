using Avalonia;
using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    public void ResizeTrackAt(Point point, double delta)
    {
        if (!new Rect(Bounds.Size).Contains(point) || delta == 0 || pointer is not null ||
            Row(point) is not { IsTrack: true, Track.Kind: TrackKind.Standard } row)
        {
            return;
        }
        var fraction = (point.Y - Top(row)) / row.Height;
        var height = editor.ResizeTrack(row.Track.Id, delta);
        Scroll(row.Top + fraction * height - point.Y - offset);
    }

    private bool AudioButtonHit(TimelineRow row, Point point) =>
        row.IsTrack && Math.Abs(point.X - Left(row) - 26) <= 8 &&
        Math.Abs(point.Y - Top(row) - row.Height / 2) <= 10 && editor.CanShowAudio(row.Track);

    private static string AudioIcon(TimelineAudioMode mode) => mode switch
    {
        TimelineAudioMode.Spectrum => "Library",
        TimelineAudioMode.Split => "Layout",
        TimelineAudioMode.Overlay => "Layers",
        _ => "Waveform"
    };

    private void AddAudioItems(ItemCollection items, Guid trackId)
    {
        var expanded = editor.IsAudioExpanded(trackId);
        var mode = editor.AudioMode(trackId);
        items.Add(WorkbenchMenu.Item(expanded ? "Minus" : "Expand",
            UiLanguage.Get(expanded ? "TimelineAudioCollapse" : "TimelineAudioExpand"),
            () => editor.ToggleAudioView(trackId)));
        items.Add(new Separator());
        foreach (var option in Enum.GetValues<TimelineAudioMode>())
        {
            items.Add(WorkbenchMenu.Item(option == mode ? "Check" : AudioIcon(option),
                UiLanguage.Get("TimelineAudio" + option), () => editor.SetAudioMode(trackId, option)));
        }
        if (editor.CanRetryAudio?.Invoke(trackId) == true && editor.RetryAudio is { } retry)
        {
            items.Add(new Separator());
            items.Add(WorkbenchMenu.Item("Refresh", UiLanguage.Get("TimelineAudioRetry"), () => retry(trackId)));
        }
    }
}
