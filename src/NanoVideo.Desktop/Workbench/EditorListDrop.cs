using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Workbench;

internal static class EditorListDrop
{
    internal static void Attach(ListBox list, Func<AssetTreeRow, int, bool> accepts, Action<AssetTreeRow, int> dropped)
    {
        Control? highlighted = null;
        DragDrop.SetAllowDrop(list, true);
        list.AddHandler(DragDrop.DragOverEvent, Inspect);
        list.AddHandler(DragDrop.DropEvent, Inspect);
        list.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Highlight(null));
        list.DetachedFromVisualTree += (_, _) => Highlight(null);

        void Highlight(Control? control)
        {
            if (control != highlighted)
            {
                highlighted?.Classes.Remove("referenceDrop");
                highlighted = control;
                highlighted?.Classes.Add("referenceDrop");
            }
        }

        void Inspect(object? sender, DragEventArgs e)
        {
            if (e.DataTransfer.TryGetValue(AssetTreeView.RowFormat) is not { } asset)
            {
                Highlight(null);
                return;
            }
            var point = e.GetPosition(list);
            var container = list.GetRealizedContainers().FirstOrDefault(c =>
                c.TranslatePoint(default, list) is { } origin && new Rect(origin, c.Bounds.Size).Contains(point));
            var index = container is null ? -1 : list.IndexFromContainer(container);
            var allowed = list.IsEffectivelyEnabled && !asset.Missing && !asset.IsFolder && asset.Id != Guid.Empty &&
                new Rect(list.Bounds.Size).Contains(point) && accepts(asset, index);
            var drop = e.RoutedEvent == DragDrop.DropEvent;
            Highlight(allowed && !drop ? container ?? list : null);
            e.DragEffects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (allowed && drop)
            {
                dropped(asset, index);
            }
        }
    }
}
