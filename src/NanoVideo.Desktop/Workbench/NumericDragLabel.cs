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

    public TextBox Input
    {
        get => GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    internal double Step { get; set; }
    private IPointer? pointer;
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
        if (pointer is not null || !Input.IsEffectivelyEnabled || Input.IsReadOnly ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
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
        root = TopLevel.GetTopLevel(this);
        current = initial;
        origin = e.GetPosition(root).X;
        pointer = e.Pointer;
        e.Handled = true;
        e.Pointer.Capture(this);
        Focus();
        Started?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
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
        if (pointer == e.Pointer)
        {
            Finish(true);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pointer is not null)
        {
            Finish(false);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Finish(false);
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Finish(false);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty || change.Property == IsVisibleProperty && !IsVisible ||
            change.Property == IsEnabledProperty && !IsEnabled)
        {
            Finish(false);
        }
    }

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
        if (active.Captured == this)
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
