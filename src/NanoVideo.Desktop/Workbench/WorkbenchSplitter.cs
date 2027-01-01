using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

/// <summary>Resizes the two panes on either side of a dedicated Auto column or row.</summary>
public sealed class WorkbenchSplitter : GridSplitter
{
    static WorkbenchSplitter()
    {
        ResizeDirectionProperty.OverrideDefaultValue<WorkbenchSplitter>(GridResizeDirection.Columns);
        ResizeBehaviorProperty.OverrideDefaultValue<WorkbenchSplitter>(GridResizeBehavior.PreviousAndNext);
    }

    internal void RememberWidth(Grid grid, double initial, double minimum, double reserve, WorkbenchStateStore? state,
        Func<WorkbenchStateStore, double?> read, Action<WorkbenchStateStore, double> save)
    {
        var column = grid.ColumnDefinitions[Grid.GetColumn(this) - 1];
        var preferred = initial;
        var updating = false;

        void ArrangeColumn()
        {
            // A temporarily narrower dock must not replace the user's preferred width.
            updating = true;
            column.MinWidth = IsVisible ? minimum : 0;
            column.MaxWidth = Math.Max(minimum, grid.Bounds.Width - reserve - MinWidth);
            column.Width = new(IsVisible ? Math.Clamp(preferred, minimum, column.MaxWidth) : 0);
            updating = false;
        }

        void Restore()
        {
            preferred = state is null ? initial : read(state) ?? initial;
            ArrangeColumn();
        }

        column.PropertyChanged += (_, e) =>
        {
            if (e.Property == ColumnDefinition.WidthProperty && !updating && IsVisible && column.Width.IsAbsolute)
            {
                preferred = column.Width.Value;
                if (state is not null)
                {
                    save(state, preferred);
                }
            }
        };
        grid.SizeChanged += (_, _) => ArrangeColumn();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                ArrangeColumn();
            }
        };
        if (state is not null)
        {
            AttachedToVisualTree += (_, _) =>
            {
                state.WidthsChanged += Restore;
                Restore();
            };
            DetachedFromVisualTree += (_, _) => state.WidthsChanged -= Restore;
        }
        Restore();
    }
}
