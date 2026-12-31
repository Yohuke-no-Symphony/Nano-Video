using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigEditorWindow : UserControl
{
    private RigEditorViewModel? model;
    private bool selecting;

    public RigEditorWindow()
    {
        InitializeComponent();
        FitCanvas.Click += (_, _) => RigCanvas.ResetView();
        RigMode.SelectionChanged += (_, _) => Details.ScrollToHome();
        RigEditorLayout.Connect(Split, Tree, Preview, Details, TreeDivider, DetailDivider);
        RigEditorLayout.FitRows(BonePort, RigBones);
        RigEditorLayout.FitRows(LayerPort, RigLayers);
        DataContextChanged += (_, _) =>
        {
            if (model is not null)
            {
                model.Redraw -= SyncSelection;
            }
            model = DataContext as RigEditorViewModel;
            if (model is not null)
            {
                model.Redraw += SyncSelection;
                SlotSection.IsExpanded = !model.HasSlot;
                SyncSelection();
            }
        };
        RigBones.Reordered += (from, to) => model?.ReorderNodes(false, from, to);
        RigLayers.Reordered += (from, to) => model?.ReorderNodes(true, from, to);
        RigEditorLayout.ConnectGestures(Details, () => model?.StartDrag(), commit => model?.EndDrag(!commit));
    }

    internal void ConnectImageField(Func<ComboBox, AssetReferencePicker> reference)
    {
        var picker = SlotImage;
        ImageField.Child = null;
        ImageField.Child = reference(picker);
    }

    private void SyncSelection()
    {
        if (model is null || selecting)
        {
            return;
        }
        selecting = true;
        try
        {
            UpdateList(RigBones, model.SelectedBones);
            UpdateList(RigLayers, model.SelectedLayers);
        }
        finally
        {
            selecting = false;
        }
    }

    private static void UpdateList(ListBox list, IReadOnlySet<Guid> ids)
    {
        if (list.SelectedItems is not { } items ||
            items.Count == ids.Count && items.OfType<RigEditorNode>().All(node => ids.Contains(node.Id)))
        {
            return;
        }
        items.Clear();
        foreach (var item in list.Items.OfType<RigEditorNode>().Where(item => ids.Contains(item.Id)))
        {
            items.Add(item);
            if (items.Count == 1)
            {
                list.ScrollIntoView(item);
            }
        }
    }

    private void SelectNode(object? sender, SelectionChangedEventArgs args)
    {
        if (selecting || model is not { RefreshingTree: false } vm || sender is not ListBox { SelectedItems: { } items } list)
        {
            return;
        }
        selecting = true;
        try
        {
            vm.SelectNodes(list == RigLayers, items.OfType<RigEditorNode>().Select(n => n.Id).ToArray());
        }
        finally
        {
            selecting = false;
        }
    }

    private void ToggleNode(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: RigEditorNode node, Tag: string action })
        {
            model?.ToggleNode(node, action);
            args.Handled = true;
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
