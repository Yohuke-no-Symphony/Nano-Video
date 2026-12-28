using Avalonia;
using Avalonia.Media;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private const int BUTTON_WIDTH = 21;
    private const int ACTIONS_LEFT = HEADER - BUTTON_WIDTH * 4 - 3;
    private const int DETAIL_ACTION = HEADER - 26;
    private static readonly IBrush trackHeader = Brush.Parse("#2C2F34");
    private static readonly IBrush groupHeader = Brush.Parse("#34373C");
    private static readonly IBrush detailHeader = Brush.Parse("#24272C");
    private static readonly IBrush propertyHeader = Brush.Parse("#202327");
    private static readonly IBrush selectedHeader = Brush.Parse("#294442");
    private static readonly IBrush buttonActive = Brush.Parse("#28554F");

    private static double Left(TimelineRow row) => 6 + 12 * Math.Min(TimelineRow.GUIDE_DEPTH, row.Depth);
    private static int HeaderAction(Point point) => Math.Clamp((int)((point.X - ACTIONS_LEFT) / BUTTON_WIDTH), 0, 3);
    private static bool AudioOrGroup(TimelineRow row) => row.Track.Kind is TrackKind.Audio or TrackKind.Group;

    private bool IsCurrent(TimelineRow row)
    {
        var selection = editor.Selection with { KeyTime = null };
        return row.IsTrack ? row.Track.Id == selection.TrackId && selection.EffectId is null && selection.Property is null
            : row.Selection == selection && (row.Property is not null || row.Effect is not null);
    }

    private Keyframe? CurrentKey(TimelineRow row) =>
        row.Curve?.Keys.FirstOrDefault(k => Math.Abs(k.Time + row.Start - editor.Now) < 1e-7);

    private static IBrush DetailTint(TimelineRow row) => row.Transition is not null ? TimelinePaint.Transition :
        row.Effect is not null ? TimelinePaint.Effect : TimelineDrawing.Tint(row.Track.Kind);

    private void DrawHeader(DrawingContext context, TimelineRow row, bool selected)
    {
        var top = Top(row);
        var middle = top + row.Height / 2;
        var track = row.Track;
        var group = track.Kind == TrackKind.Group;
        var background = row.IsTrack ? group ? groupHeader : trackHeader :
            row.Property is null ? detailHeader : propertyHeader;
        context.FillRectangle(selected ? selectedHeader : background, new(0, top, HEADER - 1, row.Height - 1));
        var left = Left(row);
        var tint = selected ? TimelinePaint.Accent : row.IsTrack ? TimelineDrawing.Tint(track.Kind) : DetailTint(row);
        var depth = Math.Min(row.Depth, TimelineRow.GUIDE_DEPTH);
        for (var level = 1; level <= depth; level++)
        {
            if ((row.Branches & (1 << level)) != 0)
            {
                var x = 2 + 12 * level;
                context.DrawLine(TimelinePaint.Connector, new(x, level == depth ? middle : top),
                    new(x, top + row.Height));
            }
        }
        if (depth > 0)
        {
            var branch = left - 4;
            context.DrawLine(TimelinePaint.Connector, new(branch, top), new(branch, middle));
            context.DrawLine(TimelinePaint.Connector, new(branch, middle), new(left, middle));
        }
        if (row.CanExpand)
        {
            var expanded = row.IsTrack ? group ? !editor.GroupClosed(track.Id) : editor.IsExpanded(track.Id)
                : editor.ChannelsOpen(row);
            if (expanded && row.Depth < TimelineRow.GUIDE_DEPTH)
            {
                context.DrawLine(TimelinePaint.Connector, new(left + 8, middle + 8), new(left + 8, top + row.Height));
            }
            TimelinePaint.Icon(context, expanded ? "ChevronDown" : "ChevronRight", left + 8, middle,
                expanded ? TimelinePaint.Text : TimelinePaint.Muted, 16);
        }
        if (!row.IsTrack)
        {
            DrawDetailHeader(context, row, left, middle, tint, selected);
            return;
        }
        var audio = track.Kind == TrackKind.Audio;
        var kind = track.Kind switch
        {
            TrackKind.Group => "Folder",
            TrackKind.Audio => "Audio",
            TrackKind.Midi => "Midi",
            _ => track.Clips.FirstOrDefault()?.Kind switch
            {
                ClipKind.Effect => "Effect",
                ClipKind.Image => "Image",
                _ => "Video"
            }
        };
        if (kind == "Effect" && !selected)
        {
            tint = TimelinePaint.Effect;
        }
        context.FillRectangle(tint, new(0, top + 1, 3, row.Height - 3));
        TimelinePaint.Icon(context, kind, left + 26, middle, tint, 16);
        TimelinePaint.Label(context, track.Name, left + 39, middle, ACTIONS_LEFT - left - 41,
            selected ? TimelinePaint.Accent : TimelinePaint.Text);
        void Action(int index, string icon, bool active)
        {
            var x = ACTIONS_LEFT + index * BUTTON_WIDTH + BUTTON_WIDTH / 2;
            if (active)
            {
                context.FillRectangle(buttonActive, new(x - 9, middle - 9, 18, 18), 3);
            }
            TimelinePaint.Icon(context, icon, x, middle, active ? TimelinePaint.Accent : TimelinePaint.Muted, 14);
        }
        Action(0, audio ? track.Muted ? "Mute" : "Volume" : track.Visible ? "Eye" : "EyeOff",
            audio ? track.Muted : !track.Visible);
        Action(1, "FilterTrack", editor.FilterId == track.Id);
        Action(2, row.Locked ? "Lock" : "Unlock", row.Locked);
        Action(3, AudioOrGroup(row) ? "Headphones" : "More", track.Solo);
    }

    private void DrawDetailHeader(DrawingContext context, TimelineRow row, double left, double middle,
        IBrush tint, bool selected)
    {
        var color = selected ? TimelinePaint.Accent : TimelinePaint.Muted;
        if (row.Property is not null)
        {
            var local = editor.Now - row.Start;
            var active = local >= 0 && local <= row.Duration(editor.End);
            var value = row.Curve?.Evaluate(local) ?? row.DefaultValue;
            TimelinePaint.Label(context, row.Label!, left + 8, middle, HEADER - left - 98, color, 11);
            TimelinePaint.Label(context, value.ToString("0.###"), HEADER - 78, middle, 49,
                row.Curve is null ? TimelinePaint.Neutral : TimelinePaint.Accent, 11);
            if (active && CurrentKey(row) is not null)
            {
                TimelinePaint.Diamond(context, new(HEADER - 14, middle), true);
            }
            else
            {
                TimelinePaint.Icon(context, "Keyframe", HEADER - 14, middle,
                    active ? color : TimelinePaint.Connector.Brush!, 13);
            }
            return;
        }
        var icon = row.Transition is not null ? "Transition" : row.Effect is not null ? "EffectStack" :
            row.Track.Kind == TrackKind.Audio ? "Volume" : "ClipTransform";
        using var opacity = context.PushOpacity(row.Effect?.Enabled == false ? .55 : 1);
        TimelinePaint.Icon(context, icon, left + 25, middle, tint);
        TimelinePaint.Label(context, row.Label!, left + 38, middle, DETAIL_ACTION - left - 42, color, 11.5);
        if (row.Effect is { } effect)
        {
            TimelinePaint.Icon(context, effect.Enabled ? "Eye" : "EyeOff", HEADER - 14, middle, color, 13);
        }
    }
}
