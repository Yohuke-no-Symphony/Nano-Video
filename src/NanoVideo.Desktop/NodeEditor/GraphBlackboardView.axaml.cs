using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphBlackboardView : UserControl
{
    private BlackboardInputViewModel[] rows = [];
    private bool refreshing;
    private IPointer? dragPointer;
    private Guid dragId;
    private Control? dropTarget;

    public GraphBlackboardView()
    {
        InitializeComponent();
    }

    public event Action? DragStarted;
    public event Action? DragCanceled;
    public event Action<Guid, int, double, bool>? LiteralChanged;
    public event Action? AddRequested;
    public event Action<Guid>? RemoveRequested;
    public event Action<Guid, int>? MoveRequested;
    public event Action<Guid, Point?>? ReadRequested;
    public event Action<Guid, string, string, double?>? EditRequested;

    public void Refresh(IReadOnlyList<VisualNode> inputs, IReadOnlyList<string> types)
    {
        refreshing = true;
        try
        {
            if (!rows.Select(row => row.Id).SequenceEqual(inputs.Select(input => input.Id)) ||
                rows.Length > 0 && !rows[0].Types.SequenceEqual(types))
            {
                rows = inputs.Select(input => new BlackboardInputViewModel(input, types)).ToArray();
                BlackboardRows.ItemsSource = rows;
                return;
            }
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i].Refresh(inputs[i]);
            }
        }
        finally
        {
            refreshing = false;
        }
    }

    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        var length = rows.Length;
        AddRequested?.Invoke();
        if (rows.Length > length)
        {
            BlackboardRows.ScrollIntoView(rows[^1]);
        }
    }

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BlackboardInputViewModel row })
        {
            RemoveRequested?.Invoke(row.Id);
        }
    }

    private void OnRead(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BlackboardInputViewModel row })
        {
            ReadRequested?.Invoke(row.Id, null);
        }
    }

    private void OnTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!refreshing && sender is ComboBox { DataContext: BlackboardInputViewModel row, SelectedItem: string type } field &&
            type != row.Type && rows.Contains(row))
        {
            EditRequested?.Invoke(row.Id, row.Name, type, type == "Number" ? 0 : null);
            field.SetCurrentValue(ComboBox.SelectedItemProperty, row.Type);
        }
    }

    private static int Component(TextBox field) => field.Name switch
    {
        "BlackboardX" => 0,
        "BlackboardY" => 1,
        "BlackboardZ" => 2,
        _ => -1
    };

    private void OnLabelLoaded(object? sender, RoutedEventArgs e)
    {
        var label = (NumericDragLabel)sender!;
        label.Culture = System.Globalization.CultureInfo.InvariantCulture;
        label.Started = () => DragStarted?.Invoke();
        label.Preview = value => Change(value, true);
        label.Completed = value => Change(value, false);
        label.Canceled = () => DragCanceled?.Invoke();
        void Change(double value, bool preview)
        {
            if (label.DataContext is BlackboardInputViewModel row && rows.Contains(row))
            {
                LiteralChanged?.Invoke(row.Id, Component(label.Input), value, preview);
            }
        }
    }

    private void OnFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is TextBox field && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            FinishField(field, e.Key);
        }
    }

    private void OnFieldLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox field)
        {
            FinishField(field, Key.None);
        }
    }

    private void FinishField(TextBox field, Key key)
    {
        if (refreshing || field.DataContext is not BlackboardInputViewModel row || !rows.Contains(row))
        {
            return;
        }
        var axis = Component(field);
        if (axis >= 0)
        {
            var parsed = BlackboardInputViewModel.TryNumber(field.Text, out var component) &&
                (!row.IsTriple || float.IsFinite((float)component));
            var error = !parsed && key == Key.Enter;
            field.Classes.Set("invalid", error);
            ToolTip.SetIsOpen(field, error);
            if (!error)
            {
                if (parsed && row.IsVector && key != Key.Escape && axis < row.Vector.Count && component != row.Vector[axis])
                {
                    LiteralChanged?.Invoke(row.Id, axis, component, false);
                }
                field.SetCurrentValue(TextBox.TextProperty, axis switch { 0 => row.X, 1 => row.Y, _ => row.Z });
            }
            return;
        }
        var isName = field.Name == "BlackboardName";
        var name = isName ? field.Text?.Trim() ?? "" : row.Name;
        var number = row.Number;
        var valid = name.Length > 0;
        if (!isName)
        {
            valid = BlackboardInputViewModel.TryNumber(field.Text, out var value);
            number = value;
        }
        var showError = !valid && key == Key.Enter;
        field.Classes.Set("invalid", showError);
        ToolTip.SetIsOpen(field, showError);
        if (showError)
        {
            return;
        }
        if (valid && key != Key.Escape && (row.Name != name || row.Number != number))
        {
            EditRequested?.Invoke(row.Id, name, row.Type, number);
        }
        field.SetCurrentValue(TextBox.TextProperty, isName ? row.Name : row.Literal);
    }

    private void OnDragPressed(object? sender, PointerPressedEventArgs e)
    {
        if (dragPointer is not null || sender is not Border { DataContext: BlackboardInputViewModel row } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        e.Handled = true;
        BlackboardRows.Focus();
        e.Pointer.Capture(this);
        dragPointer = e.Pointer;
        dragId = row.Id;
    }

    private Control? TargetAt(PointerEventArgs e)
    {
        if (!new Rect(BlackboardRows.Bounds.Size).Contains(e.GetPosition(BlackboardRows)))
        {
            return null;
        }
        return BlackboardRows.GetRealizedContainers().FirstOrDefault(item =>
            item.DataContext is BlackboardInputViewModel row && row.Id != dragId &&
            new Rect(item.Bounds.Size).Contains(e.GetPosition(item)));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer != dragPointer)
        {
            return;
        }
        e.Handled = true;
        var target = TargetAt(e);
        if (target != dropTarget)
        {
            dropTarget?.Classes.Remove("drop");
            dropTarget = target;
            dropTarget?.Classes.Add("drop");
        }
        var point = e.GetPosition(BlackboardRows);
        if (new Rect(BlackboardRows.Bounds.Size).Contains(point) &&
            BlackboardRows.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll)
        {
            if (point.Y < 12)
            {
                scroll.LineUp();
            }
            else if (point.Y > BlackboardRows.Bounds.Height - 12)
            {
                scroll.LineDown();
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer != dragPointer)
        {
            return;
        }
        e.Handled = true;
        var point = e.GetPosition(this);
        var target = TargetAt(e);
        e.Pointer.Capture(null);
        if (!new Rect(Bounds.Size).Contains(point))
        {
            ReadRequested?.Invoke(dragId, point);
        }
        else if (target is not null)
        {
            MoveRequested?.Invoke(dragId, BlackboardRows.IndexFromContainer(target));
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer == dragPointer)
        {
            dropTarget?.Classes.Remove("drop");
            dropTarget = null;
            dragPointer = null;
        }
    }
}
