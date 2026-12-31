using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;

namespace NanoVideo.Desktop.Workbench;

internal sealed class ScalarEditor : Grid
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

    private readonly TextBox input = new() { FontSize = 12, MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly NumericDragLabel handle;
    private double original;
    private string? displayed;

    public ScalarEditor()
    {
        ColumnDefinitions = new("Auto,*");
        handle = new(input, Step)
        {
            Text = "↔",
            ExactValue = () => input.Text == displayed ? Value : null,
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
        Children.Add(handle);
        Children.Add(input);
        SetColumn(input, 1);
        input.GotFocus += (_, _) => ShowValue();
        input.LostFocus += (_, _) => Commit();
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
        Refresh();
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
        if (handle is not null && (change.Property == ValueProperty || change.Property == MinimumProperty ||
            change.Property == MaximumProperty || change.Property == StepProperty || change.Property == IntegerProperty))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        handle.Minimum = Minimum;
        handle.Maximum = Math.Max(Minimum, Maximum);
        handle.Step = Integer ? Math.Max(1, Step) : Step;
        handle.SnapToStep = Integer;
        ShowValue();
    }

    private void ShowValue()
    {
        displayed = Value.ToString(input.IsFocused ? "R" : "0.######", CultureInfo.CurrentCulture);
        input.Text = displayed;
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

    private void Commit()
    {
        if (input.Text != displayed &&
            (double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
             double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)))
        {
            SetNumber(value);
        }
        ShowValue();
    }
}
