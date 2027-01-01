using Avalonia;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private Rect? componentTarget;

    private AssetTreeDrop? ResolveComponentDrop(AssetTreeRow script, Point point, double time)
    {
        if (hover is not { Locked: false, Property: null, Effect: null, Transition: null } row ||
            !row.IsTrack && row.Clip is null)
        {
            return null;
        }
        // Headers and gaps target the track. Clip bodies target the clip. Attaching components preserves timing and playhead position.
        var clip = row.Clip ?? (point.X < HeaderWidth ? null : ClipAt(row.Track, time));
        if (editor.CanDropComponent?.Invoke(script, new(row.Track.Id, clip?.Id)) != true)
        {
            return null;
        }
        var left = clip is null || !row.IsTrack ? 0 : Math.Max(HeaderWidth, Pixel(clip.Start));
        var right = clip is null || !row.IsTrack ? Bounds.Width : Math.Min(Bounds.Width, Pixel(clip.End));
        componentTarget = new(left + 1, Top(row) + 1, Math.Max(0, right - left - 2), row.Height - 3);
        return new(null, null, [], clip?.Id, ComponentScriptId: script.Id);
    }
}
