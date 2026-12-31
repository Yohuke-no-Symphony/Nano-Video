using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

internal sealed partial class EditorListRowView : UserControl
{
    public EditorListRowView()
    {
        InitializeComponent();
    }

    internal event Action<EditorListRow, EditorWindowEvent>? Input;

    private void Toggle(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EditorListRow { Checked: { } previous } row)
        {
            var requested = RowCheck.IsChecked == true;
            // The worker owns the value and can decline the edit.
            RowCheck.SetCurrentValue(CheckBox.IsCheckedProperty, previous);
            Input?.Invoke(row, new("rowToggle", Number: requested ? 1 : 0));
        }
    }

    private void Invoke(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EditorListRow row && !string.IsNullOrEmpty(row.Action))
        {
            Input?.Invoke(row, new("rowAction"));
        }
    }
}
