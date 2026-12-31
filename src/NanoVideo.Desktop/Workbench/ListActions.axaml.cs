using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ListActions : UserControl
{
    public ListActions()
    {
        InitializeComponent();
    }

    public static readonly StyledProperty<ICommand?> AddCommandProperty =
        AvaloniaProperty.Register<ListActions, ICommand?>(nameof(AddCommand));

    public ICommand? AddCommand
    {
        get => GetValue(AddCommandProperty);
        set => SetValue(AddCommandProperty, value);
    }

    public static readonly StyledProperty<ICommand?> RemoveCommandProperty =
        AvaloniaProperty.Register<ListActions, ICommand?>(nameof(RemoveCommand));

    public ICommand? RemoveCommand
    {
        get => GetValue(RemoveCommandProperty);
        set => SetValue(RemoveCommandProperty, value);
    }

    public static readonly StyledProperty<bool> CanAddProperty =
        AvaloniaProperty.Register<ListActions, bool>(nameof(CanAdd), true);

    public bool CanAdd
    {
        get => GetValue(CanAddProperty);
        set => SetValue(CanAddProperty, value);
    }

    public static readonly StyledProperty<bool> CanRemoveProperty =
        AvaloniaProperty.Register<ListActions, bool>(nameof(CanRemove), true);

    public bool CanRemove
    {
        get => GetValue(CanRemoveProperty);
        set => SetValue(CanRemoveProperty, value);
    }
}
