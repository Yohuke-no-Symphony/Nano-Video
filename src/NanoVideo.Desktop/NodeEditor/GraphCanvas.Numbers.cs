using System.Globalization;
using Avalonia.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphCanvas
{
    private readonly HashSet<(Guid Node, string Port, bool Output)> expandedPorts = [];
    private readonly Cursor numberCursor = new(StandardCursorType.SizeWestEast);
    private NodeField? numberField;
    private VisualNode? numberNode;
    private string? numberText;
    private double numberStart;

    internal event Action? NumberDragStarted;
    internal event Action<NodeGraph?>? PreviewRequested;
    internal Func<VisualNode, string, double?>? NumberFallback { get; set; }

    private void StartAdjusting(VisualNode node, NodeField field, IPointer pointer)
    {
        if (string.IsNullOrWhiteSpace(field.Text))
        {
            var initial = NumberFallback?.Invoke(node, field.Key)
                ?? NodeInputs.Endpoints(node).First(p => !p.IsOutput && p.Id == field.Key).DefaultValue;
            if (initial is not { } value || !double.IsFinite(value))
            {
                return;
            }
            numberStart = value;
        }
        else if (!double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out numberStart) ||
            !double.IsFinite(numberStart))
        {
            return;
        }

        numberNode = node;
        numberField = field;
        gesture = GraphGesture.AdjustNumber;
        activePointer = pointer;
        pointer.Capture(this);
        NumberDragStarted?.Invoke();
    }

    private void AdjustNumber()
    {
        if (numberNode is not { } node || numberField is not { } field)
        {
            return;
        }

        // Measure screen displacement so canvas zoom cannot change the drag sensitivity.
        var delta = cursor.X - anchor.X;
        var value = delta == 0 ? numberStart : NodeInputs.ClampDrag(node, field.Key,
            numberStart + delta * NodeInputs.DragStep(node, field.Key));
        var next = value == numberStart ? null : value.ToString("R", CultureInfo.InvariantCulture);
        if (next == numberText || !double.IsFinite(value))
        {
            return;
        }
        numberText = next;
        if (next is null)
        {
            PreviewRequested?.Invoke(editor.Graph);
        }
        else if (PreviewRequested is { } preview)
        {
            var edited = NodeInputs.WithValue(node, field.Key, next);
            var current = editor.Graph;
            preview(current with { Nodes = current.Nodes.Select(n => n.Id == node.Id ? edited : n).ToArray() });
        }
        InvalidateVisual();
    }

    private void FinishAdjusting(bool commit)
    {
        var node = numberNode;
        var field = numberField;
        var next = numberText;
        numberNode = null;
        numberField = null;
        numberText = null;
        if (node is null || field is null)
        {
            return;
        }
        if (commit && next is not null)
        {
            editor.SetField(node.Id, field, next);
        }
        else
        {
            PreviewRequested?.Invoke(null);
        }
    }
}
