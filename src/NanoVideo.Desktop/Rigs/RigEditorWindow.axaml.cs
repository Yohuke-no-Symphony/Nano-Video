using Avalonia.Controls;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorWindow : UserControl
{
    public RigEditorWindow()
    {
        InitializeComponent();
    }

    // Replacing the choices raises transient selection events. Keep the model authoritative during a refresh.
    private void SelectBone(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ListBox { DataContext: RigEditorViewModel vm, SelectedItem: RigChoice item })
        {
            vm.SelectedBone = item;
        }
    }

    private void SelectSlot(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ListBox { DataContext: RigEditorViewModel vm, SelectedItem: RigChoice item })
        {
            vm.SelectedSlot = item;
        }
    }

    private void SelectParent(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { DataContext: RigEditorViewModel vm, SelectedItem: RigChoice item } control)
        {
            vm.SelectedParent = item;
            control.SelectedItem = vm.SelectedParent;
        }
    }
}
