using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigActionTimeline : TemplatedControl
{
    public static readonly StyledProperty<IBrush> AccentProperty =
        AvaloniaProperty.Register<RigActionTimeline, IBrush>(nameof(Accent), TimelinePaint.Accent);

    public static readonly StyledProperty<double> HeaderWidthProperty =
        AvaloniaProperty.Register<RigActionTimeline, double>(nameof(HeaderWidth));
    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<RigActionTimeline, double>(nameof(RowHeight), 26,
            validate: value => double.IsFinite(value) && value > 0);

    private const int RULER = 24;
    private readonly List<(RigActionKey Key, Point Point, int Axis)> markers = [];
    private RigAnimatorViewModel? model;
    private TimelineRange range;
    private int firstRow;
    private double unitsPerPixel;

    static RigActionTimeline()
    {
        AffectsRender<RigActionTimeline>(AccentProperty, ForegroundProperty, BackgroundProperty, BorderBrushProperty,
            HeaderWidthProperty, RowHeightProperty);
    }

    public RigActionTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
        ViewportPan.Attach(this, _ =>
        {
            if (pointer is not null || model is not { } vm)
            {
                return null;
            }
            var initial = range;
            var row = firstRow;
            return delta =>
            {
                range = initial.PanPixels(delta.X, WidthForTime);
                if (!vm.ShowCurves)
                {
                    firstRow = Math.Clamp(row - (int)Math.Round(delta.Y / RowHeight), 0, Math.Max(0, vm.ActionRows.Length - RowsVisible));
                }
                InvalidateVisual();
            };
        });
        DataContextChanged += (_, _) =>
        {
            pointer?.Capture(null);
            if (model is not null)
            {
                model.Redraw -= InvalidateVisual;
            }
            model = DataContext as RigAnimatorViewModel;
            if (model is not null)
            {
                model.Redraw += InvalidateVisual;
            }
            Fit();
        };
        DetachedFromVisualTree += (_, _) => pointer?.Capture(null);
    }

    public IBrush Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    public double HeaderWidth
    {
        get => GetValue(HeaderWidthProperty);
        set => SetValue(HeaderWidthProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    private double Header => Math.Clamp(HeaderWidth, 0, Bounds.Width);
    private double WidthForTime => Math.Max(1, Bounds.Width - Header - 12);
    private double X(double time) => Header + 6 + range.Pixel(time, WidthForTime);
    private double Time(double x) => range.At((x - Header - 6) / WidthForTime);
    private int RowsVisible => Math.Max(1, (int)((Bounds.Height - RULER) / RowHeight));

    public void Fit()
    {
        firstRow = 0;
        range = model is null ? default : new(model.Duration, 0, model.Duration);
        InvalidateVisual();
    }

    public void Zoom(double factor, double? anchor = null)
    {
        range = range.Zoom(factor, anchor ?? model?.PreviewTime ?? 0);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        markers.Clear();
        if (model is not { IsDisposed: false, Draft.Animation: { } animation } vm ||
            Bounds.Height < RULER || WidthForTime <= 1)
        {
            return;
        }
        if (range.Duration != vm.Duration)
        {
            range = new(vm.Duration, 0, vm.Duration);
        }
        var edge = new Pen(BorderBrush);
        context.FillRectangle(Background ?? Brushes.Transparent, new(Bounds.Size));
        context.DrawLine(edge, new(Header, 0), new(Header, Bounds.Height));
        context.DrawLine(edge, new(0, RULER), new(Bounds.Width, RULER));
        TimelinePaint.Label(context, $"{vm.PreviewTime:0.000} s", 8, RULER / 2, Header - 10, Accent);
        var frames = range.Span * 68 / (WidthForTime * vm.FrameStep);
        var unit = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, frames))));
        var tick = unit * vm.FrameStep * (frames <= unit ? 1 : frames <= 2 * unit ? 2 : frames <= 5 * unit ? 5 : 10);
        for (var t = Math.Ceiling(range.Start / tick) * tick; t <= range.Start + range.Span && t + tick > t; t += tick)
        {
            var x = X(t);
            context.DrawLine(edge, new(x, RULER - 6), new(x, Bounds.Height));
            TimelinePaint.Label(context, $"{t:0.###}", x + 3, 10, 68, Foreground, 11);
        }
        using (context.PushClip(new Rect(0, RULER, Bounds.Width, Bounds.Height - RULER)))
        {
            if (vm.ShowCurves && animation.Curves.FirstOrDefault(c => c.Property == vm.Channel) is { } channel)
            {
                DrawCurve(context, channel);
            }
            else if (!vm.ShowCurves)
            {
                DrawDopesheet(context, vm, animation, edge);
            }
            else
            {
                TimelinePaint.Label(context, vm.ChannelLabel, 8, RULER + RowHeight / 2, Header - 10, Foreground);
            }
            using var tracks = context.PushClip(new Rect(Header, RULER, Bounds.Width - Header, Bounds.Height - RULER));
            foreach (var (key, point, axis) in markers)
            {
                var selected = vm.SelectedKeys.Contains(key);
                var position = selected ? point + new Point(shiftX, axis == dragAxis ? shiftY : 0) : point;
                using var turn = context.PushTransform(Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(position));
                var radius = selected ? 4.5 : 3.5;
                context.DrawRectangle(selected ? Accent : Foreground, selected ? new Pen(Foreground) : null,
                    new Rect(-radius, -radius, radius * 2, radius * 2));
            }
            if (marquee is { } rect)
            {
                using (context.PushOpacity(.16))
                {
                    context.FillRectangle(Accent, rect);
                }
                context.DrawRectangle(null, new Pen(Accent), rect);
            }
        }
        var positionX = X(vm.PreviewTime);
        if (positionX >= Header)
        {
            context.DrawLine(TimelinePaint.Playhead, new(positionX, 0), new(positionX, Bounds.Height));
        }
    }

    private void DrawDopesheet(DrawingContext context, RigAnimatorViewModel vm, RigAnimation animation, Pen edge)
    {
        var curves = animation.Curves;
        firstRow = Math.Clamp(firstRow, 0, Math.Max(0, vm.ActionRows.Length - RowsVisible));
        var count = Math.Min(vm.ActionRows.Length, firstRow + RowsVisible + 1);
        for (var i = firstRow; i < count; i++)
        {
            var property = vm.ActionRows[i];
            var curve = curves.First(c => c.Property == property);
            var top = RULER + (i - firstRow) * RowHeight;
            var y = top + RowHeight / 2;
            if (property == vm.Channel)
            {
                using var shade = context.PushOpacity(.12);
                context.FillRectangle(Accent, new(0, top, Bounds.Width, RowHeight));
            }
            TimelinePaint.Label(context, vm.LabelFor(property), 8, y, Header - 10, property == vm.Channel ? Accent : Foreground);
            context.DrawLine(edge, new(0, top + RowHeight), new(Bounds.Width, top + RowHeight));
            foreach (var key in curve.Keys)
            {
                if (key.Time >= range.Start && key.Time <= range.Start + range.Span)
                {
                    markers.Add((new(property, key.Time), new(X(key.Time), y), -1));
                }
            }
        }
        if (vm.ActionRows.Length == 0)
        {
            TimelinePaint.Label(context, UiLanguage.Get("Rig.NoCurves"), 8, RULER + RowHeight / 2, Bounds.Width - 16, Foreground);
        }
    }

    private void DrawCurve(DrawingContext context, AnimationCurve curve)
    {
        var (min, span) = TimelineDrawing.ValueRange(curve);
        var height = Math.Max(1, Bounds.Height - RULER - 24);
        unitsPerPixel = span / height;
        double Y(double value) => Bounds.Height - 12 - (value - min) / unitsPerPixel;
        for (var axis = 0; axis < curve.Channels; axis++)
        {
            var pen = axis == 0 ? new Pen(Accent, 1.6) : TimelinePaint.VectorY;
            var sample = curve.EvaluateValue(model!.PreviewTime);
            var label = $"{(axis == 0 ? "X" : "Y")}   {sample[axis]:0.###}";
            TimelinePaint.Label(context, label, 8, RULER + RowHeight * axis + RowHeight / 2, Header - 10, pen.Brush);
            var start = new Point(X(range.Start), Y(curve.EvaluateValue(range.Start)[axis]));
            var stroke = new StreamGeometry();
            using (var path = stroke.Open())
            {
                path.BeginFigure(start, false);
                for (var x = start.X + 1; x <= Bounds.Width; x++)
                {
                    path.LineTo(new(x, Y(curve.EvaluateValue(Time(x))[axis])));
                }
                path.EndFigure(false);
            }
            context.DrawGeometry(null, pen, stroke);
            foreach (var key in curve.Keys)
            {
                if (key.Time >= range.Start && key.Time <= range.Start + range.Span)
                {
                    markers.Add((new(curve.Property, key.Time), new(X(key.Time), Y(key.NumericValue[axis])), axis));
                }
            }
        }
    }
}
