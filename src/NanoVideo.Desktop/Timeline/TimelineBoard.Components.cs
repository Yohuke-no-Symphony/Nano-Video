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
        // 轨道头和空隙指向整轨，片段本体指向片段。挂组件不改变播放头或片段时间。
        var clip = row.Clip ?? (point.X < HEADER ? null : ClipAt(row.Track, time));
        if (editor.CanDropComponent?.Invoke(script, new(row.Track.Id, clip?.Id)) != true)
        {
            return null;
        }
        var left = clip is null || !row.IsTrack ? 0 : Math.Max(HEADER, Pixel(clip.Start));
        var right = clip is null || !row.IsTrack ? Bounds.Width : Math.Min(Bounds.Width, Pixel(clip.End));
        componentTarget = new(left + 1, Top(row) + 1, Math.Max(0, right - left - 2), row.Height - 3);
        return new(null, null, [], clip?.Id, ComponentScriptId: script.Id);
    }
}
