using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal static class RigEditorLayout
{
    public static void ConnectGestures(Control root, Action start, Action<bool> finish)
    {
        foreach (var control in root.GetLogicalDescendants())
        {
            if (control is ScalarEditor editor)
            {
                editor.DragStarted += start;
                editor.DragFinished += finish;
            }
            else if (control is DeferredPanel panel)
            {
                panel.Created += child => ConnectGestures(child, start, finish);
            }
        }
    }

    public static void FitRows(Grid viewport, ListBox list)
    {
        // Keep automatic scroll-to-selection from revealing half of the preceding row.
        list.VerticalAlignment = VerticalAlignment.Top;
        ScrollViewer.SetVerticalSnapPointsType(list, SnapPointsType.Mandatory);
        viewport.SizeChanged += (_, e) =>
        {
            if (list.TryFindResource("EditorRowHeight", list.ActualThemeVariant, out var resource) && resource is double row)
            {
                var height = e.NewSize.Height;
                list.MaxHeight = height < row ? height : Math.Floor(height / row) * row;
            }
        };
        list.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height < e.PreviousSize.Height && list.SelectedIndex >= 0)
            {
                list.ScrollIntoView(list.SelectedIndex);
            }
        };
    }

    public static void Connect(Grid split, Control tree, Control preview, Control details, GridSplitter treeDivider, GridSplitter detailDivider)
    {
        void RestoreWidths()
        {
            if (split.ColumnDefinitions.Count == 5 && split.DataContext is RigEditorViewModel vm)
            {
                split.ColumnDefinitions[0].Width = vm.TreeWidth;
                split.ColumnDefinitions[4].Width = vm.InspectorWidth;
            }
        }

        void SaveWidths()
        {
            if (split.ColumnDefinitions.Count == 5 && split.DataContext is RigEditorViewModel vm &&
                split.ColumnDefinitions[2].ActualWidth is > 0)
            {
                var factor = 3 / split.ColumnDefinitions[2].ActualWidth;
                vm.TreeWidth = new(factor * split.ColumnDefinitions[0].ActualWidth, GridUnitType.Star);
                vm.InspectorWidth = new(factor * split.ColumnDefinitions[4].ActualWidth, GridUnitType.Star);
            }
        }

        treeDivider.DragCompleted += (_, _) => SaveWidths();
        detailDivider.DragCompleted += (_, _) => SaveWidths();
        split.DataContextChanged += (_, _) => RestoreWidths();
        split.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 725;
            if (narrow == (split.ColumnDefinitions.Count == 3))
            {
                return;
            }
            split.ColumnDefinitions = ColumnDefinitions.Parse(narrow ? "*,Auto,1.25*" : "1.2*,Auto,3*,Auto,1.5*");
            split.RowDefinitions = RowDefinitions.Parse(narrow ? "1.3*,Auto,*" : "*");
            RestoreWidths();
            Grid.SetColumn(preview, narrow ? 0 : 2);
            Grid.SetColumnSpan(preview, narrow ? 3 : 1);
            Grid.SetColumn(detailDivider, narrow ? 0 : 3);
            Grid.SetColumnSpan(detailDivider, narrow ? 3 : 1);
            Grid.SetRow(detailDivider, narrow ? 1 : 0);
            detailDivider.ResizeDirection = narrow ? GridResizeDirection.Rows : GridResizeDirection.Columns;
            Grid.SetColumn(details, narrow ? 2 : 4);
            Grid.SetRow(tree, narrow ? 2 : 0);
            Grid.SetRow(treeDivider, narrow ? 2 : 0);
            Grid.SetRow(details, narrow ? 2 : 0);
        };
    }
}
