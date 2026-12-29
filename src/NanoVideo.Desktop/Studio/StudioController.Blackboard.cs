using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private static readonly string[] effectInputTypes = Subgraphs.Types.Where(type => type is not ("Series" or "Material")).ToArray();

    private void InitializeBlackboard()
    {
        editor.Blackboard.DragStarted += BeginNumberDrag;
        editor.Blackboard.DragCanceled += () => FinishNumberDrag(null);
        editor.Blackboard.LiteralChanged += (id, axis, value, preview) =>
        {
            var input = GraphBlackboard.Inputs(GraphData).Single(n => n.Id == id);
            var port = input.Ports[0];
            var changed = axis < 0 ? port with { DefaultValue = value } : port with
            {
                VectorDefaultValue = (port.VectorDefaultValue ?? default).WithComponent(axis, value)
            };
            var updated = input with { Ports = [changed] };
            if (preview)
            {
                PreviewGraph(WithNode(updated));
            }
            else if (dragDocument is not null)
            {
                FinishNumberDrag(() => ReplaceNode(updated));
            }
            else
            {
                ReplaceNode(updated);
            }
        };
        editor.Blackboard.EditRequested += (id, label, type, value) => _ = RunAsync(() =>
        {
            var input = GraphBlackboard.Inputs(GraphData).Single(node => node.Id == id);
            var port = type == "Vector2"
                ? Subgraphs.Port(true, label, type, input.X, input.Y, input.Ports[0].VectorDefaultValue ?? default)
                : Subgraphs.Port(true, label, type, input.X, input.Y, value ?? 0);
            ReplaceNode(input with { Label = label, Ports = port.Ports });
            return Task.CompletedTask;
        });
        editor.CanRemoveInput = input =>
        {
            if (!InputUsedExternally(input.Id))
            {
                return true;
            }
            _ = RunAsync(() => Task.FromException(InputInUse(input)));
            return false;
        };
    }

    private bool InputUsedExternally(Guid id)
    {
        var key = id.ToString("N");
        var (x, y) = VectorPorts.Components("Subgraph", key);
        bool References(string port) => port == key || port == x || port == y;
        foreach (var parent in Document.Graphs)
        {
            foreach (var instance in parent.Graph.Nodes.Where(node => node.Kind == "Subgraph" && node.GraphId == currentGraphId))
            {
                if (instance.Settings.Keys.Any(References) ||
                    parent.Graph.Connections.Any(edge => edge.To == instance.Id && References(edge.Input)))
                {
                    return true;
                }
            }
        }
        return ProjectReferences.Sequences(Document).SelectMany(ProjectReferences.Effects)
            .Any(effect => effect.GraphId == currentGraphId &&
                (effect.Parameters.ContainsKey(key) || effect.VectorParameters.ContainsKey(key) || effect.Bindings.ContainsKey(key) ||
                 effect.Curves.Any(curve => curve.Property == key)));
    }

    private static InvalidOperationException InputInUse(VisualNode input) =>
        new(UiLanguage.Format("BlackboardInUse", input.Label));

    private void ValidateInputChange(NodeGraph graph, VisualNode updated)
    {
        var input = graph.Nodes.Single(node => node.Id == updated.Id);
        if (input.Label != updated.Label &&
            GraphBlackboard.Inputs(graph).Any(node => node.Id != updated.Id && node.Label == updated.Label))
        {
            throw new InvalidDataException(UiLanguage.Format("BlackboardDuplicateName", updated.Label));
        }
        if (input.Ports[0].Type == updated.Ports[0].Type)
        {
            return;
        }

        var sources = graph.Nodes.Where(node => node.Id == input.Id || node.BlackboardInputId == input.Id)
            .Select(node => node.Id).ToHashSet();
        if (graph.Connections.Any(edge => sources.Contains(edge.From)) || InputUsedExternally(input.Id))
        {
            throw InputInUse(input);
        }
    }
}
