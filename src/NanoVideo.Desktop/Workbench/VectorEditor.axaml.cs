using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

public sealed partial class VectorEditor : Grid
{
    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<VectorEditor, bool>(nameof(Compact));
    public static readonly StyledProperty<double> XProperty =
        AvaloniaProperty.Register<VectorEditor, double>(nameof(X), defaultBindingMode: BindingMode.TwoWay, validate: double.IsFinite);
    public static readonly StyledProperty<double> YProperty =
        AvaloniaProperty.Register<VectorEditor, double>(nameof(Y), defaultBindingMode: BindingMode.TwoWay, validate: double.IsFinite);
    public static readonly StyledProperty<double> StepProperty =
        AvaloniaProperty.Register<VectorEditor, double>(nameof(Step), 1, validate: value => double.IsFinite(value) && value > 0);
    public static readonly StyledProperty<ICommand?> PreviewCommandProperty =
        AvaloniaProperty.Register<VectorEditor, ICommand?>(nameof(PreviewCommand));
    public static readonly StyledProperty<ICommand?> CommitCommandProperty =
        AvaloniaProperty.Register<VectorEditor, ICommand?>(nameof(CommitCommand));
    public static readonly StyledProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.Register<VectorEditor, ICommand?>(nameof(CancelCommand));

    // Drafts retain incomplete numeric input until the owning form validates the full edit.
    public static readonly StyledProperty<string?> DraftXProperty =
        AvaloniaProperty.Register<VectorEditor, string?>(nameof(DraftX), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> DraftYProperty =
        AvaloniaProperty.Register<VectorEditor, string?>(nameof(DraftY), defaultBindingMode: BindingMode.TwoWay);

    public bool UseTextDrafts { get; set; }

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    private string Format(double value, NumericDragLabel label) =>
        value.ToString(Compact && !UseTextDrafts && !label.Input.IsFocused ? "0.####" : "R", label.Culture);

    public string? DraftX
    {
        get => GetValue(DraftXProperty);
        set => SetValue(DraftXProperty, value);
    }

    public string? DraftY
    {
        get => GetValue(DraftYProperty);
        set => SetValue(DraftYProperty, value);
    }

    public double X
    {
        get => GetValue(XProperty);
        set => SetValue(XProperty, value);
    }

    public double Y
    {
        get => GetValue(YProperty);
        set => SetValue(YProperty, value);
    }

    public double Step
    {
        get => GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public ICommand? PreviewCommand
    {
        get => GetValue(PreviewCommandProperty);
        set => SetValue(PreviewCommandProperty, value);
    }

    public ICommand? CommitCommand
    {
        get => GetValue(CommitCommandProperty);
        set => SetValue(CommitCommandProperty, value);
    }

    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }

    public VectorEditor()
    {
        InitializeComponent();
        Labels = [HorizontalLabel, VerticalLabel];
        BindAxis(HorizontalLabel, HorizontalInput, XProperty);
        BindAxis(VerticalLabel, VerticalInput, YProperty);
    }

    private void BindAxis(NumericDragLabel label, TextBox input, StyledProperty<double> property)
    {
        label.Input = input;
        label.Step = Step;
        input.Text = Format(GetValue(property), label);
        label.ExactValue = () => Compact && !UseTextDrafts && input.Text == Format(GetValue(property), label)
            ? GetValue(property) : null;
        input.GotFocus += (_, _) =>
        {
            if (Compact && !UseTextDrafts)
            {
                input.Text = Format(GetValue(property), label);
            }
        };
        label.Preview = value => Invoke(PreviewCommand, value);
        label.Completed = Commit;
        label.Canceled = () => Invoke(CancelCommand, GetValue(property));
        input.TextChanging += (_, _) =>
        {
            var draft = property == XProperty ? DraftXProperty : DraftYProperty;
            if (UseTextDrafts && GetValue(draft) is { } text && input.Text != text)
            {
                SetCurrentValue(draft, input.Text ?? "");
            }
        };
        input.LostFocus += (_, _) =>
        {
            if (!UseTextDrafts)
            {
                Submit();
            }
        };
        input.KeyDown += (_, e) =>
        {
            if (UseTextDrafts)
            {
                return;
            }
            if (e.Key == Key.Enter)
            {
                Submit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                input.Text = GetValue(property).ToString("R", label.Culture);
                Invoke(CancelCommand, GetValue(property));
                e.Handled = true;
            }
        };

        void Submit()
        {
            if ((double.TryParse(input.Text, NumberStyles.Float, label.Culture, out var value) ||
                double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
                double.IsFinite(value) && value != GetValue(property))
            {
                Commit(value);
            }
            input.Text = Format(GetValue(property), label);
        }

        void Commit(double value)
        {
            if (!UseTextDrafts)
            {
                SetCurrentValue(property, value);
            }
            Invoke(CommitCommand, value);
        }

        void Invoke(ICommand? command, double value)
        {
            var point = property == XProperty ? new Point(value, Y) : new Point(X, value);
            if (command?.CanExecute(point) == true)
            {
                command.Execute(point);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StepProperty && Labels is not null)
        {
            foreach (var label in Labels)
            {
                label.Step = Step;
            }
        }
        if (change.Property == DraftXProperty && DraftX is not null)
        {
            HorizontalInput.Text = DraftX;
        }
        if (change.Property == DraftYProperty && DraftY is not null)
        {
            VerticalInput.Text = DraftY;
        }
        if ((change.Property == XProperty || change.Property == CompactProperty) && HorizontalInput is not null)
        {
            HorizontalInput.Text = Format(X, HorizontalLabel);
        }
        if ((change.Property == YProperty || change.Property == CompactProperty) && VerticalInput is not null)
        {
            VerticalInput.Text = Format(Y, VerticalLabel);
        }
    }

    // Dynamic 2–4 component fields retain the caller's text boxes, drafts and existing validation bindings.
    public VectorEditor(TextBox x, TextBox y, double step = 1) : this([x, y], step, ["X", "Y"])
    {
    }

    public VectorEditor(IReadOnlyList<TextBox> inputs, double step, IReadOnlyList<string> axes)
    {
        if (inputs.Count is < 2 or > 4 || inputs.Count != axes.Count)
        {
            throw new ArgumentException(nameof(axes));
        }
        Step = step;
        ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("Auto,*", inputs.Count)));
        ColumnSpacing = 2;
        string[] classes = ["axisX", "axisY", "axisZ", "axisW"];
        Labels = inputs.Select((input, index) => Axis(input, axes[index], index * 2, classes[index])).ToArray();

        NumericDragLabel Axis(TextBox input, string axis, int column, string axisClass)
        {
            var title = new NumericDragLabel(input, step)
            {
                Text = axis, Classes = { axisClass }, TextAlignment = TextAlignment.Center,
                IsEnabled = input.IsEnabled, MinWidth = 14
            };
            input.MinWidth = 28;
            input.Padding = new Thickness(4, 3);
            input.FontSize = 12;
            input.SetValue(AutomationProperties.NameProperty, axis);
            SetColumn(title, column);
            SetColumn(input, column + 1);
            Children.Add(title);
            Children.Add(input);
            return title;
        }
    }

    internal IReadOnlyList<NumericDragLabel> Labels { get; }
    internal NumericDragLabel XLabel => Labels[0];
    internal NumericDragLabel YLabel => Labels[1];

    internal double MinimumLineWidth => Labels.Sum(label => label.MinWidth + label.Input.MinWidth) +
        (Labels.Count * 2 - 1) * ColumnSpacing;

    internal void StackAxes(bool stacked)
    {
        if (stacked == (RowDefinitions.Count > 1))
        {
            return;
        }
        ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("Auto,*", stacked ? 1 : Labels.Count)));
        RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", stacked ? Labels.Count : 1)));
        for (var i = 0; i < Labels.Count; i++)
        {
            var label = Labels[i];
            SetColumn(label, stacked ? 0 : i * 2);
            SetColumn(label.Input, stacked ? 1 : i * 2 + 1);
            SetRow(label, stacked ? i : 0);
            SetRow(label.Input, stacked ? i : 0);
        }
    }
}
