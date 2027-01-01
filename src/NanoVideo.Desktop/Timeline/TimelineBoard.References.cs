using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private (PointerPressedEventArgs Press, TimelineObjectDrag Drag)? referencePress;
    private IDisposable? pingTimer;
    internal Guid? PingedId { get; private set; }

    internal void Ping(Guid id)
    {
        ClearPing();
        PingedId = id;
        pingTimer = DispatcherTimer.RunOnce(ClearPing, AssetTreeView.PingDuration);
        InvalidateVisual();
    }

    private void ClearPing()
    {
        pingTimer?.Dispose();
        pingTimer = null;
        PingedId = null;
        InvalidateVisual();
    }

    private Rect TrackGrip(TimelineRow row) =>
        new(ActionsLeft(row.Track) - BUTTON_WIDTH, Top(row) + (row.Height - BUTTON_WIDTH) / 2, BUTTON_WIDTH, BUTTON_WIDTH);

    private double CaptionCenter(TimelineRow row, Clip clip) =>
        Top(row) + (clip.AssetId.HasValue && (clip.HasSound || clip.Kind == ClipKind.Midi) ? 12 : row.Height / 2);

    // Leave the ordinary caption and move target intact when the clip has no space for a separate grip.
    private static Rect? ClipGrip(double left, double right, double center) =>
        right - left > 56 + 16 ? new Rect(right - 23, center - 8, 16, 16) : null;

    private static void DrawGrip(DrawingContext context, Rect bounds) =>
        TimelinePaint.Icon(context, "ReferenceGrip", bounds.Center.X, bounds.Center.Y, TimelinePaint.Muted);

    internal Guid? ReferenceAt(Point point)
    {
        if (Row(point) is not { IsTrack: true } row)
        {
            return null;
        }
        if (point.X < HeaderWidth)
        {
            return TrackGrip(row).Contains(point) ? row.Track.Id : null;
        }
        var time = At(point);
        var clips = row.Track.Clips;
        for (var i = FirstEndingAtOrAfter(clips, time); i < clips.Length && clips[i].Start <= time; i++)
        {
            var clip = clips[i];
            var left = i > 0 && editor.TransitionInto(clip.Id) is not null ? clips[i - 1].End : clip.Start;
            var right = i + 1 < clips.Length && editor.TransitionInto(clips[i + 1].Id) is not null ? clips[i + 1].Start : clip.End;
            if (ClipGrip(Math.Max(HeaderWidth, Pixel(left)), Math.Min(Bounds.Width, Pixel(right)), CaptionCenter(row, clip))
                is { } grip && grip.Contains(point))
            {
                return clip.Id;
            }
        }
        return null;
    }
}
