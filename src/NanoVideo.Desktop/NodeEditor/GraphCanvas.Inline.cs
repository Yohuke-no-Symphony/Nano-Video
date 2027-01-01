using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphCanvas
{
    private TextBox? editing;
    private Rect editBounds;
    internal FrameRate? TimeRate { get; set; }

    private void EditField(NodeCard card, NodeField field)
    {
        var node = card.Members[0];
        if (field.IsOperation)
        {
            var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
            var current = NodeInputs.Operation(node);
            foreach (var key in NodeInputs.Operations(node.Kind).Keys)
            {
                var title = UiLanguage.Get(NodeLabels.OperationId(node.Kind, key));
                menu.Items.Add(WorkbenchMenu.Item(key == current ? "Check" : key, title,
                    () => editor.SetField(node.Id, field, key)));
            }
            menu.ShowAt(this, true);
            return;
        }

        editBounds = field.Bounds;
        var box = field.IsTime
            ? new VideoTimeDrawer { Draft = field.Text, Rate = TimeRate is null ? null : VideoFormats.FormatRate(TimeRate) }
            : new TextBox { Text = field.Text, MinWidth = 0, Padding = new(5, 3), FontSize = 13 };
        box.PlaceholderText = field.Display;
        UiLanguage.Bind(box, AutomationProperties.NameProperty, () =>
        {
            var label = field.IsPort
                ? NodeLabels.Port(node, NodeInputs.Endpoints(node).First(port => !port.IsOutput && port.Id == field.Key))
                : UiLanguage.Get("SequenceName");
            return $"{NodeLabels.Title(node)} · {label}";
        });
        editing = box;
        LogicalChildren.Add(box);
        VisualChildren.Add(box);
        InvalidateMeasure();
        box.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                e.Handled = true;
                if (e.Key == Key.Escape)
                {
                    CancelField();
                }
                else if (!Commit())
                {
                    return;
                }
                Focus();
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (box == editing && box is not VideoTimeDrawer { SelectingFormat: true } && !Commit())
            {
                CancelField();
            }
        };
        Dispatcher.UIThread.Post(() =>
        {
            if (box == editing)
            {
                box.Focus();
                box.SelectAll();
            }
        }, DispatcherPriority.Input);

        bool Commit()
        {
            if (box != editing)
            {
                return true;
            }
            try
            {
                var value = box is VideoTimeDrawer drawer ? drawer.Draft : box.Text;
                if (box is VideoTimeDrawer time && value != field.Text)
                {
                    var port = node.Ports.Single(p => !p.IsOutput && p.Id == field.Key);
                    value = time.InvariantSeconds(port.Minimum, port.Maximum);
                }
                editor.SetField(node.Id, field, value ?? "");
                CancelField();
                return true;
            }
            catch (InvalidDataException error)
            {
                box.BorderBrush = WorkbenchTheme.Brush("WorkbenchError");
                ToolTip.SetTip(box, error.Message);
                ToolTip.SetIsOpen(box, true);
                return false;
            }
        }
    }

    private void CancelField()
    {
        if (editing is { } box)
        {
            editing = null;
            ToolTip.SetIsOpen(box, false);
            VisualChildren.Remove(box);
            LogicalChildren.Remove(box);
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        editing?.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (editing is { } box)
        {
            var center = ToScreen(editBounds.Center);
            var width = Math.Min(finalSize.Width, Math.Max(box is VideoTimeDrawer ? 148 : 90, editBounds.Width * Zoom));
            var height = Math.Min(finalSize.Height, Math.Max(30, editBounds.Height * Zoom));
            box.Arrange(new Rect(Math.Clamp(center.X - width / 2, 0, finalSize.Width - width),
                Math.Clamp(center.Y - height / 2, 0, finalSize.Height - height), width, height));
        }
        return finalSize;
    }
}
