using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineBoard : Control
{
    internal const int HEADER = 226;
    internal double HeaderWidth
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateArrange();
                channelValues.InvalidateVisual();
            }
        }
    } = HEADER;
    private static IBrush CanvasFill => WorkbenchTheme.Brush("WorkbenchBackground");
    private static IBrush TrackFill => WorkbenchTheme.Brush("WorkbenchSurface");
    private static IBrush GroupFill => WorkbenchTheme.Brush("WorkbenchSection");
    private static IBrush ChannelFill => WorkbenchTheme.Brush("WorkbenchField");
    private static IBrush SelectedFill => WorkbenchTheme.Brush("WorkbenchSelection");
    private static IBrush TransitionFill => WorkbenchTheme.Brush("WorkbenchTransition");
    private static IBrush EffectFill => WorkbenchTheme.Brush("WorkbenchClipEffect");
    private static IBrush TransformFill => WorkbenchTheme.Brush("WorkbenchClipVideo");
    private static IBrush DormantFill => WorkbenchTheme.Brush("WorkbenchSection");
    private static Pen TransitionPen => WorkbenchTheme.Stroke("WorkbenchWarning");
    private static Pen LinkedPen => WorkbenchTheme.Stroke("WorkbenchGuide");
    private readonly TimelineEditorViewModel editor;
    private readonly TimelineChannelValues channelValues;
    private double offset;
    private double? guide;
    private bool invalid;
    private TimelineRow? hover;
    private double? reorderY;

    public TimelineBoard(TimelineEditorViewModel editor)
    {
        WorkbenchTheme.Watch(this);
        this.editor = editor;
        channelValues = new(this) { IsHitTestVisible = false, ClipToBounds = true };
        WorkbenchTheme.Watch(channelValues);
        LogicalChildren.Add(channelValues);
        VisualChildren.Add(channelValues);
        Focusable = true;
        editor.InteractionCanceled += Reset;
        editor.SelectionChanged += RefreshChannelValues;
        editor.FieldPreviewChanged += RefreshChannelValues;
        editor.ResultsChanged += RefreshChannelValues;
        DetachedFromVisualTree += (_, _) =>
        {
            Reset();
            ClearPing();
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, Drop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Reset());
    }

    public event Action<double>? ScrollRequested;
    public double ContentHeight => editor.Rows.LastOrDefault() is { } row ? row.Top + row.Height + 38 : 38;
    public double Offset
    {
        get => offset;
        set
        {
            offset = value;
            InvalidateVisual();
            channelValues.InvalidateVisual();
        }
    }

    public void Scroll(double delta) => ScrollRequested?.Invoke(delta);

    protected override Size MeasureOverride(Size availableSize)
    {
        channelValues.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        channelValues.Arrange(new Rect(0, 0, Math.Min(HeaderWidth, finalSize.Width), finalSize.Height));
        return finalSize;
    }

    internal void RefreshChannelValues()
    {
        if (HasVisibleChannels)
        {
            channelValues.InvalidateVisual();
        }
    }

    private double WidthInPixels => Math.Max(1, Bounds.Width - HeaderWidth);
    private double Units => editor.Range.Span / WidthInPixels;
    private double Pixel(VideoTime time) => HeaderWidth + editor.Range.Pixel(time, WidthInPixels);
    private double At(Point point) => editor.Range.At((point.X - HeaderWidth) / WidthInPixels);

    private TimelineRow? Row(Point point)
    {
        var i = editor.RowAt(point.Y + offset);
        return i < editor.Rows.Count ? editor.Rows[i] : null;
    }

    private static Clip? ClipAt(Track track, VideoTime time) => track.Clips.LastOrDefault(c => c.Start <= time && c.End > time);

    private double Top(TimelineRow row) => row.Top - offset;

    internal bool HasVisibleChannels
    {
        get
        {
            if (!editor.HasChannels || Bounds.Height <= 0)
            {
                return false;
            }
            var rows = editor.Rows;
            for (var i = editor.RowAt(offset); i < rows.Count && Top(rows[i]) < Bounds.Height; i++)
            {
                if (rows[i].Property is not null)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public override void Render(DrawingContext context)
    {
        editor.AudioView?.BeginFrame();
        var background = CanvasFill;
        context.FillRectangle(background, new(Bounds.Size));
        var rows = editor.Rows;
        for (var i = editor.RowAt(offset); i < rows.Count && Top(rows[i]) < Bounds.Height; i++)
        {
            var row = rows[i];
            var y = Top(row);
            var selected = IsCurrent(row);
            var fill = row.IsTrack ? row.Track.Kind == TrackKind.Group ? GroupFill : TrackFill : ChannelFill;
            context.FillRectangle(selected ? SelectedFill : fill, new(0, y, Bounds.Width, row.Height - 1));
            using (context.PushClip(new Rect(HeaderWidth, y, WidthInPixels, row.Height - 1)))
            {
                DrawGrid(context, y, row.Height);
                if (row.IsTrack)
                {
                    DrawTrack(context, row);
                }
                else if (row.Property is null)
                {
                    DrawEffect(context, row);
                }
                else
                {
                    DrawKeys(context, row);
                }
            }
            DrawHeader(context, row, selected);
            var bottomY = y + row.Height - .5;
            context.DrawLine(TimelinePaint.Edge, new(0, bottomY), new(Bounds.Width, bottomY));
        }
        var bottom = ContentHeight - 38 - offset;
        if (bottom < Bounds.Height)
        {
            TimelinePaint.Label(context, "＋  " + UiLanguage.Get("SequenceNewTrack"), 12, bottom + 18, HeaderWidth - 16,
                TimelinePaint.Muted);
        }
        if (componentTarget is { } target)
        {
            context.DrawRectangle(null, TimelinePaint.Active, target, 3);
        }
        if (selectionBox is { } box)
        {
            using var clip = context.PushClip(new Rect(HeaderWidth, 0, WidthInPixels, Bounds.Height));
            context.DrawRectangle(SelectionFill, TimelinePaint.Active, box.Translate(new Vector(0, -offset)));
        }
        if (guide is { } tick)
        {
            var pen = invalid ? WorkbenchTheme.Stroke("WorkbenchError", 2) : TimelinePaint.Active;
            var x = Pixel(tick);
            var y = hover is null ? Math.Max(0, bottom) : Top(hover);
            var h = hover?.Height ?? 36;
            var previewDuration = gesture == TimelineGesture.Move ? dragged?.Duration : sourceDrop?.Duration ?? compositionDropDuration;
            if (previewDuration is { } duration)
            {
                var start = Math.Max(HeaderWidth, x);
                var end = Math.Min(Bounds.Width, Pixel(tick + duration));
                if (end > start)
                {
                    using var opacity = context.PushOpacity(.4);
                    context.FillRectangle(pen.Brush!, new(start, y + 3, end - start, h - 6), 3);
                }
            }
            if (alignmentOffset is { } marker)
            {
                DrawAlignment(context, tick + marker, y + 3);
            }
            if (alignmentGuide is { } aligned)
            {
                x = Pixel(aligned);
                context.DrawLine(pen, new(x, 0), new(x, Bounds.Height));
            }
            else
            {
                context.DrawLine(pen, new(x, y), new(x, y + h));
            }
            var label = resourceDropHint ?? TimelineRange.Format((alignmentGuide ?? tick) - editor.Origin, microseconds: Units < .001);
            if (sourceDrop is not null)
            {
                label += " – " + TimelineRange.Format(tick + sourceDrop.Duration - editor.Origin, microseconds: Units < .001);
            }
            var labelWidth = Math.Max(90, label.Length * 7 + 8);
            var labelX = Math.Clamp(x + 4, HeaderWidth, Math.Max(HeaderWidth, Bounds.Width - labelWidth - 4));
            context.FillRectangle(background, new(labelX, y + 1, labelWidth, 18), 3);
            TimelinePaint.Label(context, label, labelX + 4, y + 10, labelWidth - 5, pen.Brush, 11);
        }
        if (reorderY is { } line)
        {
            context.DrawLine(TimelinePaint.Active, new(0, line), new(Bounds.Width, line));
        }
    }

    private void DrawGrid(DrawingContext context, double top, double height)
    {
        var range = editor.RulerRange;
        var step = TimelineRuler.Step(range, WidthInPixels);
        var first = (long)Math.Floor(range.Start / step);
        var last = (long)Math.Floor((range.Start + range.Span) / step);
        for (var index = first; index <= last; index++)
        {
            var x = HeaderWidth + Math.Floor(range.Pixel(index * step, WidthInPixels)) + .5;
            context.DrawLine(TimelinePaint.Grid, new(x, top), new(x, top + height));
        }
    }

    private static int FirstEndingAtOrAfter(Clip[] clips, VideoTime time)
    {
        var first = 0;
        var last = clips.Length;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            if (clips[middle].End < time)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }
        return first;
    }

    // At sample zoom a clip can span billions of pixels. Clip drawing coordinates while leaving offscreen corners and strokes outside.
    private double DrawingEdge(double x) => Math.Clamp(x, HeaderWidth - 8, Math.Max(HeaderWidth, Bounds.Width) + 8);

    private void DrawTrack(DrawingContext context, TimelineRow row)
    {
        var track = row.Track;
        var y = Top(row);
        var range = editor.Range;
        var end = range.Start + range.Span;
        var clips = track.Clips;
        if (track.Kind == TrackKind.Group && row.SpanEnd > row.SpanStart)
        {
            var startX = DrawingEdge(Pixel(row.SpanStart));
            var endX = DrawingEdge(Pixel(row.SpanEnd));
            var center = y + row.Height * .5;
            var span = new Rect(startX, center - 4, endX - startX, 8);
            context.FillRectangle(WorkbenchTheme.Brush("WorkbenchSection"), span, 2);
            context.DrawLine(TransitionPen, span.TopLeft, span.TopRight);
            context.DrawLine(TransitionPen, span.TopLeft, new(startX, center + 6));
            context.DrawLine(TransitionPen, span.TopRight, new(endX, center + 6));
            return;
        }
        var first = FirstEndingAtOrAfter(clips, range.Start);
        for (var i = first; i < clips.Length && clips[i].Start <= end; i++)
        {
            var clip = clips[i];
            var active = clip.HasPicture && track.Visible || clip.HasSound && !track.Muted && !clip.Muted ||
                clip.Kind == ClipKind.Midi;
            using var opacity = context.PushOpacity(row.Locked || !active ? .58 : 1);
            var left = Pixel(clip.Start);
            var right = Pixel(clip.End);
            var incoming = i > 0 ? editor.TransitionInto(clip.Id) : null;
            var outgoing = i + 1 < clips.Length ? editor.TransitionInto(clips[i + 1].Id) : null;
            var titleLeft = incoming is null ? left : Pixel(clips[i - 1].End);
            var titleRight = outgoing is null ? right : Pixel(clips[i + 1].Start);
            var bodyLeft = DrawingEdge((left + titleLeft) / 2);
            var bodyRight = DrawingEdge((right + titleRight) / 2);
            const int PADDING = 3;
            var box = new Rect(bodyLeft + 1, y + PADDING, Math.Max(1, bodyRight - bodyLeft - 2),
                row.Height - 2 * PADDING - 1);
            var selected = editor.SelectedClips.Contains(clip.Id) && editor.Selection.EffectId is null &&
                editor.Selection.Property is null;
            var border = clip.Id == PingedId ? TimelinePaint.Playhead : selected ? TimelinePaint.Active : null;
            var fill = selected ? WorkbenchTheme.Brush("WorkbenchClipSelected") : TimelineDrawing.Fill(clip.Kind);
            context.DrawRectangle(fill, border, box, 3, 3);
            var captionStart = Math.Max(HeaderWidth, titleLeft);
            var captionEnd = Math.Min(Bounds.Width, titleRight);
            using (context.PushClip(box))
            {
                TimelineDrawing.DrawMedia(context, editor, clip, y, range, HeaderWidth, WidthInPixels, row);
                var center = CaptionCenter(row, clip);
                if (ClipGrip(captionStart, captionEnd, center) is { } grip)
                {
                    DrawGrip(context, grip);
                    captionEnd -= grip.Width;
                }
                var titleX = captionStart + 8;
                if (captionEnd - captionStart > 56)
                {
                    var icon = clip.Kind switch
                    {
                        ClipKind.Text => "TextLayer",
                        ClipKind.Shape => "ShapeLayer",
                        ClipKind.Adjustment => "AdjustmentLayer",
                        ClipKind.Composition => "Scenes",
                        _ => clip.Kind.ToString()
                    };
                    TimelinePaint.Icon(context, icon, titleX + 6, center, TimelineDrawing.Tint(clip.Kind));
                    titleX += 19;
                }
                var fx = clip.Effects.Length > 0 && captionEnd - captionStart > 64;
                TimelinePaint.Label(context, clip.Name, titleX, center, captionEnd - titleX - (fx ? 25 : 6), size: 12);
                if (fx)
                {
                    TimelinePaint.Icon(context, "EffectStack", captionEnd - 14, center, TimelinePaint.Text);
                }
            }
            if (editor.AlignmentPoint(clip) is { } point)
            {
                DrawAlignment(context, clip.Start + point.Offset, box.Top);
            }
            if (incoming is not null && titleLeft > HeaderWidth)
            {
                var transitionLeft = DrawingEdge(left);
                var span = new Rect(transitionLeft, box.Top, DrawingEdge(titleLeft) - transitionLeft, box.Height);
                TimelineTransitionDrawing.Draw(context, span,
                    HeaderWidth, Bounds.Width, editor.EffectTitle(incoming.Effect), incoming.Effect.Enabled,
                    editor.Selection.TransitionId == incoming.Id);
            }
        }
    }

    private void DrawAlignment(DrawingContext context, VideoTime time, double top)
    {
        var x = Pixel(time);
        if (x < HeaderWidth || x > Bounds.Width)
        {
            return;
        }
        context.DrawLine(TimelinePaint.Active, new(x, top + 4), new(x, top + 14));
        TimelinePaint.Diamond(context, new(x, top + 4), true);
    }

    private void DrawEffect(DrawingContext context, TimelineRow row)
    {
        var left = DrawingEdge(Pixel(row.Start));
        var right = DrawingEdge(Pixel(row.Start + row.Duration(editor.End)));
        if (right <= left || right <= HeaderWidth || left >= Bounds.Width)
        {
            return;
        }
        var selected = IsCurrent(row);
        var center = Top(row) + row.Height / 2;
        var enabled = row.Effect?.Enabled != false;
        var fill = !enabled ? DormantFill : row.Transition is not null ? TransitionFill :
            row.Effect is null ? TransformFill : EffectFill;
        var tint = selected ? TimelinePaint.Accent : enabled ? DetailTint(row) : TimelinePaint.Neutral;
        if (row.Clip is { } host)
        {
            var origin = DrawingEdge(Pixel(host.Start) + 3);
            context.DrawLine(LinkedPen, new(origin, Top(row)), new(origin, center));
            context.DrawLine(LinkedPen, new(origin, center), new(Math.Max(left, origin) + 3, center));
        }
        var area = new Rect(left, center - 8, Math.Max(1, right - left), 16);
        context.DrawRectangle(fill, selected ? TimelinePaint.Active : null, area, 2, 2);
        if (area.Width >= 5)
        {
            context.FillRectangle(tint, new(area.X, area.Y + 1, 2, area.Height - 2), 1);
            context.FillRectangle(tint, new(area.Right - 2, area.Y + 1, 2, area.Height - 2), 1);
        }
        if (row.SummaryKeys.Length > 0)
        {
            var last = double.NegativeInfinity;
            var (first, end) = TimelineDrawing.KeyWindow(row.SummaryKeys, HeaderWidth, Bounds.Width, time => Pixel(row.Start + time));
            for (var i = first; i < end; i++)
            {
                var x = Pixel(row.Start + row.SummaryKeys[i]);
                if (x >= HeaderWidth && x - last >= 6)
                {
                    last = x;
                    TimelinePaint.Diamond(context, new(x, center), false);
                }
            }
        }
    }

    private void DrawKeys(DrawingContext context, TimelineRow row)
    {
        var curve = keyPreview is null ? row.Curve : TimelineEditorViewModel.SelectedCurve(keyPreview, row.Selection);
        var y = Top(row);
        var origin = row.Start;
        var originX = Pixel(origin);
        var start = Math.Max(HeaderWidth, originX);
        var finish = Math.Min(Bounds.Width, Pixel(origin + row.Duration(editor.End)));
        if (start >= finish)
        {
            return;
        }
        if (curve is null || curve.Keys.Length == 0)
        {
            context.DrawLine(TimelinePaint.Edge, new(start, y + row.Height / 2), new(finish, y + row.Height / 2));
            return;
        }
        var metrics = TimelineDrawing.Metrics(curve);
        var (min, span) = metrics.Values;
        double Y(double value) => y + 45 - 36 * (value - min) / span;
        Span<Point> previous = stackalloc Point[3];
        var units = Units;
        var horizontal = TimelinePaint.VectorX;
        var vertical = TimelinePaint.VectorY;
        var depth = TimelinePaint.VectorZ;
        for (var x = start; x <= finish; x += 2)
        {
            var time = (x - originX) * units;
            var value = curve.EvaluateValue(time);
            for (var axis = 0; axis < value.Count; axis++)
            {
                var next = new Point(x, Y(value[axis]));
                if (x > start)
                {
                    var pen = axis switch { 1 => vertical, 2 => depth, _ => horizontal };
                    context.DrawLine(pen, previous[axis], next);
                }
                previous[axis] = next;
            }
        }
        var (first, end) = TimelineDrawing.KeyWindow(curve.Keys, start, finish, key => Pixel(origin + key.Time), metrics.Ordered);
        for (var i = first; i < end; i++)
        {
            var key = curve.Keys[i];
            var x = Pixel(origin + key.Time);
            if (x >= start && x <= finish)
            {
                var point = new Point(x, key.IsVector ? y + 27 : Y(key.Value));
                var selected = (previewKeys ?? editor.SelectedKeys).Contains(row.Selection with { KeyTime = key.Time });
                if (selected && !key.IsVector)
                {
                    void DrawTangent(double slope, int direction)
                    {
                        var delta = new Vector(direction, -direction * 36 * slope * units / span);
                        var tip = point + delta * (16 / delta.Length);
                        var pen = WorkbenchTheme.Stroke("WorkbenchTangent");
                        context.DrawLine(pen, point, tip);
                        context.DrawEllipse(pen.Brush, null, tip, 2, 2);
                    }
                    if (i > 0 && curve.Keys[i - 1].Interpolation == InterpolationKind.Cubic)
                    {
                        DrawTangent(key.InTangent, -1);
                    }
                    if (i + 1 < curve.Keys.Length && key.Interpolation == InterpolationKind.Cubic)
                    {
                        DrawTangent(key.OutTangent, 1);
                    }
                }
                TimelinePaint.Diamond(context, point, selected);
            }
        }
    }
}
