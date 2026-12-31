using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal class ScalarEditor : Grid
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ScalarEditor, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<ScalarEditor, double>(nameof(Minimum), double.MinValue);
    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<ScalarEditor, double>(nameof(Maximum), double.MaxValue);
    public static readonly StyledProperty<double> StepProperty =
        AvaloniaProperty.Register<ScalarEditor, double>(nameof(Step), .01, validate: x => x > 0 && double.IsFinite(x));
    public static readonly StyledProperty<bool> IntegerProperty =
        AvaloniaProperty.Register<ScalarEditor, bool>(nameof(Integer));

    private readonly TextBox input;
    private IPointer? pending;
    private Point pressed;
    private double original;
    private string? displayed;

    internal NumericDragLabel Drag { get; }
    internal NumericDragLabel? DragCaption
    {
        get;
        set
        {
            field = value;
            pending = null;
            RefreshCursor();
        }
    }

    public ScalarEditor() : this(new TextBox { FontSize = 12, MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center })
    {
    }

    protected ScalarEditor(TextBox input)
    {
        this.input = input;
        Focusable = true;
        IsTabStop = false;
        Drag = new(input, Step)
        {
            ExactValue = () => Draft == displayed ? Value : null,
            Fallback = () => Value,
            Started = () =>
            {
                original = Value;
                DragStarted?.Invoke();
            },
            Preview = value =>
            {
                SetNumber(value);
                DragPreview?.Invoke(Value);
            },
            Completed = x => Finish(x, true),
            Canceled = () => Finish(original, false)
        };
        if (input is VideoTimeDrawer drawer)
        {
            drawer.Drag = Drag;
        }
        else
        {
            input.GotFocus += (_, _) => ShowValue();
        }
        Children.Add(input);
        input.AddHandler(PointerPressedEvent, PrepareDrag, RoutingStrategies.Tunnel);
        input.AddHandler(PointerMovedEvent, StartDrag, RoutingStrategies.Tunnel);
        input.AddHandler(PointerReleasedEvent, (_, _) => pending = null, RoutingStrategies.Tunnel);
        input.PointerCaptureLost += (_, _) => pending = null;
        input.GotFocus += (_, _) => RefreshCursor();
        input.LostFocus += (_, _) =>
        {
            RefreshCursor();
            if (input is not VideoTimeDrawer { SelectingFormat: true })
            {
                Commit();
            }
        };
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ShowValue();
                e.Handled = true;
            }
        };
        RefreshCursor();
        Refresh();
    }

    private void RefreshCursor()
    {
        if (DragCaption is null && !input.IsFocused && input is not VideoTimeDrawer)
        {
            input.Cursor = Drag.Cursor;
        }
        else
        {
            input.ClearValue(CursorProperty);
        }
    }

    private void PrepareDrag(object? sender, PointerPressedEventArgs e)
    {
        // Once the user has clicked into the field, leave selection and editing to the text box.
        pending = null;
        if (DragCaption is not null || input.IsFocused || input.IsReadOnly || e.KeyModifiers != KeyModifiers.None ||
            !e.GetCurrentPoint(input).Properties.IsLeftButtonPressed ||
            input is VideoTimeDrawer && (input.Text?.Contains(':') == true ||
                (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null))
        {
            return;
        }
        pending = e.Pointer;
        pressed = e.GetPosition(TopLevel.GetTopLevel(this));
    }

    private void StartDrag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != pending)
        {
            return;
        }
        var delta = e.GetPosition(TopLevel.GetTopLevel(this)) - pressed;
        if (Math.Abs(delta.X) < 4 || Math.Abs(delta.X) < Math.Abs(delta.Y))
        {
            return;
        }
        pending = null;
        Drag.Begin(this, e, pressed.X);
        Drag.Move(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Drag.Move(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        Drag.Release(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Drag.IsDragging)
        {
            Drag.CancelDrag();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(e.Source, this))
        {
            Drag.CancelDrag();
        }
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        pending = null;
        Drag.CancelDrag();
        base.OnDetachedFromVisualTree(e);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public bool Integer { get => GetValue(IntegerProperty); set => SetValue(IntegerProperty, value); }
    public event Action? DragStarted;
    public event Action<bool>? DragFinished;
    internal event Action<double>? DragPreview;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Drag is null)
        {
            return;
        }
        if (change.Property == ValueProperty || change.Property == MinimumProperty ||
            change.Property == MaximumProperty || change.Property == StepProperty || change.Property == IntegerProperty)
        {
            Refresh();
        }
        else if (change.Property == DataContextProperty || change.Property == IsVisibleProperty && !IsVisible ||
            change.Property == IsEnabledProperty && !IsEnabled)
        {
            pending = null;
            Drag.CancelDrag();
        }
    }

    private void Refresh()
    {
        Drag.Minimum = Minimum;
        Drag.Maximum = Math.Max(Minimum, Maximum);
        Drag.Step = Integer ? Math.Max(1, Step) : Step;
        Drag.SnapToStep = Integer;
        ShowValue();
    }

    private void ShowValue()
    {
        displayed = Value.ToString(input is VideoTimeDrawer || input.IsFocused ? "R" : "0.######", CultureInfo.CurrentCulture);
        if (input is VideoTimeDrawer drawer)
        {
            drawer.Draft = displayed;
        }
        else
        {
            input.Text = displayed;
        }
    }

    private void Finish(double value, bool commit)
    {
        SetNumber(value);
        ShowValue();
        DragFinished?.Invoke(commit);
    }

    private void SetNumber(double value)
    {
        if (double.IsFinite(value) && Minimum <= Maximum)
        {
            SetCurrentValue(ValueProperty, Math.Clamp(Integer ? Math.Round(value) : value, Minimum, Maximum));
        }
    }

    private string? Draft => input is VideoTimeDrawer drawer ? drawer.Draft : input.Text;

    private void Commit()
    {
        if (Draft != displayed &&
            (double.TryParse(Draft, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
             double.TryParse(Draft, NumberStyles.Float, CultureInfo.InvariantCulture, out value)))
        {
            SetNumber(value);
        }
        ShowValue();
    }
}
