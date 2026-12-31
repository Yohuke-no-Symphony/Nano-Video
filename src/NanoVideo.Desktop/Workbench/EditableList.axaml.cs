using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class EditableList : UserControl
{
    public EditableList()
    {
        InitializeComponent();
        Rows.SelectionChanged += (_, _) =>
        {
            if (Rows.SelectedIndex >= 0 && SelectedIndex != Rows.SelectedIndex)
            {
                SetCurrentValue(SelectedIndexProperty, Rows.SelectedIndex);
            }
        };
        Rows.Reordered += (from, to) => Reordered?.Invoke(from, to);
    }

    public event Action<int, int>? Reordered;

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<EditableList, IEnumerable?>(nameof(ItemsSource));

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<EditableList, IDataTemplate?>(nameof(ItemTemplate));

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<EditableList, int>(nameof(SelectedIndex), -1, defaultBindingMode: BindingMode.TwoWay);

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public static readonly StyledProperty<ICommand?> AddCommandProperty =
        AvaloniaProperty.Register<EditableList, ICommand?>(nameof(AddCommand));

    public ICommand? AddCommand
    {
        get => GetValue(AddCommandProperty);
        set => SetValue(AddCommandProperty, value);
    }

    public static readonly StyledProperty<ICommand?> RemoveCommandProperty =
        AvaloniaProperty.Register<EditableList, ICommand?>(nameof(RemoveCommand));

    public ICommand? RemoveCommand
    {
        get => GetValue(RemoveCommandProperty);
        set => SetValue(RemoveCommandProperty, value);
    }

    public static readonly StyledProperty<bool> CanAddProperty =
        AvaloniaProperty.Register<EditableList, bool>(nameof(CanAdd), true);

    public bool CanAdd
    {
        get => GetValue(CanAddProperty);
        set => SetValue(CanAddProperty, value);
    }

    public static readonly StyledProperty<bool> CanRemoveProperty =
        AvaloniaProperty.Register<EditableList, bool>(nameof(CanRemove), true);

    public bool CanRemove
    {
        get => GetValue(CanRemoveProperty);
        set => SetValue(CanRemoveProperty, value);
    }
}
