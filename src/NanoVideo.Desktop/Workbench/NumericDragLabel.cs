using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class NumericDragLabel : TextBlock
{
    public static readonly StyledProperty<TextBox> InputProperty =
        AvaloniaProperty.Register<NumericDragLabel, TextBox>(nameof(Input));
    public static readonly StyledProperty<ScalarEditor?> EditorProperty =
        AvaloniaProperty.Register<NumericDragLabel, ScalarEditor?>(nameof(Editor));

    public ScalarEditor? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private NumericDragLabel Gesture => Editor?.Drag ?? this;

    public TextBox Input
    {
        get => Editor?.Drag.Input ?? GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    internal double Step { get; set; }
    private IPointer? pointer;
    private Control? owner;
    private TopLevel? root;
    private string? original;
    private double initial;
    private double current;
    private double origin;

    public NumericDragLabel() : this(.01)
    {
    }

    public NumericDragLabel(TextBox input, double step = 1) : this(step)
    {
        Input = input;
    }

    private NumericDragLabel(double step)
    {
        Step = step;
        Background = Brushes.Transparent;
        Cursor = new(StandardCursorType.SizeWestEast);
        Focusable = true;
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Padding = new(0, 5);
        MinWidth = 16;
        FontSize = 12;
        Classes.Add("numericDrag");
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);
    public Action? Started { get; set; }
    public Action<double>? Preview { get; set; }
    public Action<double>? Completed { get; set; }
    public Action? Canceled { get; set; }
    public Func<double?>? Fallback { get; set; }
    internal Func<double?>? ExactValue { get; set; }
    public double Minimum { get; set; } = double.MinValue;
    public double Maximum { get; set; } = double.MaxValue;
    public bool SnapToStep { get; set; }
    public CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Gesture.Begin(this, e);
    }

    internal void Begin(Control target, PointerEventArgs e, double? start = null)
    {
        if (pointer is not null || Input is not { IsEffectivelyEnabled: true, IsEffectivelyVisible: true, IsReadOnly: false } ||
            e is PointerPressedEventArgs && !e.GetCurrentPoint(target).Properties.IsLeftButtonPressed)
        {
            return;
        }
        original = Input is VideoTimeDrawer time ? time.Draft : Input.Text;
        if (ExactValue?.Invoke() is { } exact)
        {
            initial = exact;
        }
        else if (string.IsNullOrWhiteSpace(original) && Fallback?.Invoke() is { } fallback)
        {
            initial = fallback;
        }
        else if (!double.TryParse(original, NumberStyles.Float, Culture, out initial) &&
            !double.TryParse(original, NumberStyles.Float, CultureInfo.InvariantCulture, out initial))
        {
            return;
        }
        if (!double.IsFinite(initial) || initial < Minimum || initial > Maximum)
        {
            return;
        }
        root = TopLevel.GetTopLevel(target);
        current = initial;
        origin = start ?? e.GetPosition(root).X;
        owner = target;
        pointer = e.Pointer;
        e.Handled = true;
        e.Pointer.Capture(target);
        target.Focus();
        Started?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Gesture.Move(e);
    }

    internal void Move(PointerEventArgs e)
    {
        if (e.Pointer != pointer)
        {
            return;
        }
        var delta = e.GetPosition(root).X - origin;
        var value = initial + delta * Step;
        if (SnapToStep && delta != 0)
        {
            value = Math.Round(value / Step) * Step;
        }
        value = Math.Clamp(value, Minimum, Maximum);
        if (value != current)
        {
            current = value;
            SetDraft(current == initial ? original : current.ToString("R", Culture));
            Preview?.Invoke(current);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        Gesture.Release(e);
    }

    internal void Release(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            Finish(true);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Gesture.pointer is not null)
        {
            Gesture.CancelDrag();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Gesture.CancelDrag();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Gesture.CancelDrag();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EditorProperty)
        {
            if (change.OldValue is ScalarEditor previous)
            {
                previous.Drag.CancelDrag();
                previous.DragCaption = null;
            }
            if (Editor is { } editor)
            {
                editor.DragCaption = this;
            }
        }
        else if (change.Property == DataContextProperty || change.Property == IsVisibleProperty && !IsVisible ||
            change.Property == IsEnabledProperty && !IsEnabled)
        {
            Gesture.CancelDrag();
        }
    }

    internal bool IsDragging => pointer is not null;
    internal void CancelDrag() => Finish(false);

    private void SetDraft(string? text)
    {
        if (Input is VideoTimeDrawer drawer)
        {
            drawer.SetCurrentValue(VideoTimeDrawer.DraftProperty, text);
        }
        else
        {
            Input.SetCurrentValue(TextBox.TextProperty, text);
        }
    }

    private void Finish(bool commit)
    {
        if (pointer is not { } active)
        {
            return;
        }
        pointer = null;
        root = null;
        var captured = owner;
        owner = null;
        if (ReferenceEquals(active.Captured, captured))
        {
            active.Capture(null);
        }
        if (commit && current != initial && Input.IsEffectivelyEnabled)
        {
            Completed?.Invoke(current);
        }
        else
        {
            SetDraft(original);
            Canceled?.Invoke();
        }
    }
}
