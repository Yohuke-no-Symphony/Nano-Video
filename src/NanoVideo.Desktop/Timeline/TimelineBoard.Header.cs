using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard
{
    private const int BUTTON_WIDTH = 18;
    private double FirstAction => HeaderWidth - BUTTON_WIDTH * 6 - 3;
    private const int SYNC = 0;
    private const int VISIBLE = 1;
    private const int MUTE = 2;
    private const int SOLO = 3;
    private const int FILTER = 4;
    private const int LOCK = 5;
    private double DetailAction => HeaderWidth - 26;
    private static IBrush TrackHeader => WorkbenchTheme.Brush("WorkbenchSurface");
    private static IBrush GroupHeader => WorkbenchTheme.Brush("WorkbenchSection");
    private static IBrush DetailHeader => WorkbenchTheme.Brush("WorkbenchField");
    private static IBrush PropertyHeader => WorkbenchTheme.Brush("WorkbenchBackground");
    private static IBrush SelectedHeader => WorkbenchTheme.Brush("WorkbenchSelection");
    private static IBrush ButtonActiveBrush => WorkbenchTheme.Brush("WorkbenchMenuPressed");

    private static double Left(TimelineRow row) => 6 + 12 * Math.Min(TimelineRow.GUIDE_DEPTH, row.Depth);
    private double ActionsLeft(Track track) => track.Kind == TrackKind.Group ? FirstAction + BUTTON_WIDTH : FirstAction;
    private int HeaderAction(Point point) => Math.Clamp((int)((point.X - FirstAction) / BUTTON_WIDTH), SYNC, LOCK);

    private bool IsCurrent(TimelineRow row)
    {
        var selection = editor.Selection with { KeyTime = null };
        return row.IsTrack ? row.Track.Id == selection.TrackId && selection.EffectId is null && selection.Property is null
            : row.Selection == selection && (row.Property is not null || row.Effect is not null);
    }

    private Keyframe? CurrentKey(TimelineRow row) =>
        row.Curve?.KeyAt(editor.Now - row.Start);

    private static IBrush DetailTint(TimelineRow row) => row.Transition is not null ? TimelinePaint.Transition :
        row.Effect is not null ? TimelinePaint.Effect : TimelineDrawing.Tint(row.Track.Kind);

    private void DrawHeader(DrawingContext context, TimelineRow row, bool selected)
    {
        var top = Top(row);
        var middle = top + row.Height / 2;
        var track = row.Track;
        var group = track.Kind == TrackKind.Group;
        var background = row.IsTrack ? group ? GroupHeader : TrackHeader :
            row.Property is null ? DetailHeader : PropertyHeader;
        context.FillRectangle(selected ? SelectedHeader : background, new(0, top, HeaderWidth, row.Height - 1));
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
        var audio = editor.CanShowAudio(track);
        var kind = group ? "Folder" : audio ? AudioIcon(editor.AudioMode(track.Id)) : "Layers";
        context.FillRectangle(tint, new(0, top + 1, 3, row.Height - 3));
        if (audio && editor.IsAudioExpanded(track.Id))
        {
            context.FillRectangle(ButtonActiveBrush, new(left + 17, middle - 9, 18, 18), 3);
        }
        TimelinePaint.Icon(context, kind, left + 26, middle, audio ? TimelinePaint.Accent : tint, 16);
        var grip = TrackGrip(row);
        DrawGrip(context, grip);
        TimelinePaint.Label(context, track.Name, left + 39, middle, grip.Left - left - 41,
            selected ? TimelinePaint.Accent : TimelinePaint.Text);
        if (track.Id == PingedId)
        {
            context.DrawRectangle(null, TimelinePaint.Playhead, new Rect(2, top + 1, HeaderWidth - 4, row.Height - 3), 3);
        }
        void Action(int index, string icon, bool active)
        {
            var x = FirstAction + index * BUTTON_WIDTH + BUTTON_WIDTH / 2;
            if (active)
            {
                context.FillRectangle(ButtonActiveBrush, new(x - 9, middle - 9, 18, 18), 3);
            }
            TimelinePaint.Icon(context, icon, x, middle, active ? TimelinePaint.Accent : TimelinePaint.Muted, 14);
        }
        if (!group)
        {
            Action(SYNC, "Link", track.SyncLock);
        }
        Action(VISIBLE, track.Visible ? "Eye" : "EyeOff", !track.Visible);
        Action(MUTE, track.Muted ? "Mute" : "Volume", track.Muted);
        Action(SOLO, "Headphones", track.Solo);
        Action(FILTER, "FilterTrack", editor.FilterId == track.Id);
        Action(LOCK, row.Locked ? "Lock" : "Unlock", row.Locked);
    }

    private void DrawDetailHeader(DrawingContext context, TimelineRow row, double left, double middle,
        IBrush tint, bool selected)
    {
        var color = selected ? TimelinePaint.Accent : TimelinePaint.Muted;
        if (row.Property is not null)
        {
            TimelinePaint.Label(context, row.Label!, left + 8, middle, HeaderWidth - left - ValueWidth(row) - 49, color, 11);
            return;
        }
        var icon = row.Transition is not null ? "Transition" : row.Effect is not null ? "EffectStack" :
            (row.Clip?.HasPicture ?? row.Track.Kind == TrackKind.Group) ? "ClipTransform" : "Volume";
        using var opacity = context.PushOpacity(row.Effect?.Enabled == false ? .55 : 1);
        TimelinePaint.Icon(context, icon, left + 25, middle, tint);
        TimelinePaint.Label(context, row.Label!, left + 38, middle, DetailAction - left - 42, color, 11.5);
        if (row.Effect is { } effect)
        {
            TimelinePaint.Icon(context, effect.Enabled ? "Eye" : "EyeOff", HeaderWidth - 14, middle, color, 13);
        }
    }

    private static int ValueWidth(TimelineRow row) => row.DefaultVector?.Count switch { 3 => 96, 2 => 72, _ => 49 };

    internal void DrawChannelValues(DrawingContext context)
    {
        var rows = editor.Rows;
        for (var i = editor.RowAt(offset); i < rows.Count && Top(rows[i]) < Bounds.Height; i++)
        {
            var row = rows[i];
            if (row.Property is null)
            {
                continue;
            }
            var middle = Top(row) + row.Height / 2;
            var local = editor.Now - row.Start;
            var active = local >= 0 && local <= row.Duration(editor.End);
            var driven = (row.Effect?.Drivers ?? row.Clip?.Drivers ?? row.Track.Drivers).ContainsKey(row.Property) ||
                (row.Effect?.Bakes ?? row.Clip?.Bakes ?? row.Track.Bakes).ContainsKey(row.Property);
            string value;
            if (driven)
            {
                var result = editor.Result(row, out var error).Value;
                value = error is not null ? "!" : result.Count > 1 ? FormatVector(result) : result.X.ToString("0.###");
            }
            else
            {
                value = row.DefaultVector is { } fallback
                    ? FormatVector(row.Curve?.EvaluateValue(local) ?? fallback)
                    : (row.Curve?.Evaluate(local) ?? row.DefaultValue).ToString("0.###");
            }
            static string FormatVector(PropertyValue v) => v.Count == 3
                ? $"{v.X:0.##}, {v.Y:0.##}, {v.Z:0.##}" : $"{v.X:0.##}, {v.Y:0.##}";
            var width = ValueWidth(row);
            TimelinePaint.Label(context, value, HeaderWidth - width - 29, middle, width,
                driven ? TimelinePaint.Effect : row.Curve is null ? TimelinePaint.Neutral : TimelinePaint.Accent, 11);
            if (active && CurrentKey(row) is not null)
            {
                TimelinePaint.Diamond(context, new(HeaderWidth - 14, middle), true);
            }
            else
            {
                var color = IsCurrent(row) ? TimelinePaint.Accent : TimelinePaint.Muted;
                TimelinePaint.Icon(context, "Keyframe", HeaderWidth - 14, middle,
                    active ? color : TimelinePaint.Connector.Brush!, 13);
            }
        }
    }
}
