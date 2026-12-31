using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal abstract class RigMotionCanvas : Control
{
    protected RigAnimatorViewModel? Model { get; private set; }
    protected WorkbenchPalette Palette => new(this);

    protected RigMotionCanvas()
    {
        ClipToBounds = Focusable = true;
        DataContextChanged += (_, _) =>
        {
            if (Model is not null)
            {
                Model.Redraw -= InvalidateVisual;
            }
            Model = DataContext as RigAnimatorViewModel;
            if (Model is not null)
            {
                Model.Redraw += InvalidateVisual;
            }
            InvalidateVisual();
        };
        ResourcesChanged += (_, _) => InvalidateVisual();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetValue(AssetTreeView.RowFormat) is { } row && CanDropAction(row.Id, e.GetPosition(this))
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(AssetTreeView.RowFormat) is { } row)
            {
                DropAction(row.Id, e.GetPosition(this));
                e.Handled = true;
            }
        });
    }

    protected virtual bool CanDropAction(Guid id, Point point) => Model?.AcceptsAction(id) == true;

    protected abstract void DropAction(Guid id, Point point);

    protected static void Label(DrawingContext context, Point center, string text, IBrush brush, double width = 146, int size = 12)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            Typeface.Default, size, brush) { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        context.DrawText(formatted, center - new Point(formatted.Width / 2, formatted.Height / 2));
    }
}
