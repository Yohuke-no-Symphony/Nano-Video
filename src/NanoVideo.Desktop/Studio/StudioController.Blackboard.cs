using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InitializeBlackboard()
    {
        editor.Blackboard.DragStarted += BeginNumberDrag;
        editor.Blackboard.DragCanceled += () => FinishNumberDrag(null);
        editor.Blackboard.LiteralChanged += (id, axis, value, preview) =>
        {
            var input = GraphBlackboard.Inputs(GraphData).Single(n => n.Id == id);
            var port = input.Ports[0];
            VisualNode updated;
            if (port.Type == "Vector3" && GraphInputDefaults.TryGet(input, out var triple))
            {
                updated = input with
                {
                    Settings = new(input.Settings) { ["Default"] = GraphInputDefaults.Format(triple.WithComponent(axis, value)) }
                };
            }
            else
            {
                var changed = axis < 0 ? port with { DefaultValue = value } : port with
                {
                    VectorDefaultValue = (port.VectorDefaultValue ?? default).WithComponent(axis, value)
                };
                updated = input with { Ports = [changed] };
            }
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
            if (input.Ports[0].Type != type && InputUsedExternally(id))
            {
                return OfferRebindingAsync(input);
            }
            var port = type == "Vector2"
                ? Subgraphs.Port(true, label, type, input.X, input.Y, input.Ports[0].VectorDefaultValue ?? default)
                : GraphModes.Input(label, type, input.X, input.Y, value ?? 0);
            var settings = new Dictionary<string, string>(input.Settings);
            if (input.Ports[0].Type != type)
            {
                settings.Remove("Default");
            }
            ReplaceNode(input with { Label = label, Ports = port.Ports, Settings = settings });
            return Task.CompletedTask;
        });
        editor.CanRemoveInput = input =>
        {
            if (!InputUsedExternally(input.Id))
            {
                return true;
            }
            _ = RunAsync(() => OfferRebindingAsync(input));
            return false;
        };
    }

    private bool InputUsedExternally(Guid id) => currentGraphId is { } graph &&
        GraphInputReferences.Inspect(Document, graph, id).Length > 0;

    private async Task OfferRebindingAsync(VisualNode input)
    {
        if (currentGraphId is not { } graph)
        {
            return;
        }
        var project = ProjectId;
        var revision = Revision;
        var snapshot = Document;
        var paths = GraphInputReferences.Inspect(snapshot, graph, input.Id);
        var available = GraphBlackboard.Inputs(GraphData)
            .Where(item => item.Id != input.Id && item.Ports[0].Type == input.Ports[0].Type).ToArray();
        var target = new ComboBox
        {
            ItemsSource = available.Select(item => item.Label).ToArray(), SelectedIndex = 0,
            IsVisible = available.Length > 0, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var actions = Row();
        var instruction = UiLanguage.Resource(available.Length > 0 ? "EffectRebindHelp" : "EffectRebindNoTarget");
        var window = Dialog(UiLanguage.Get("EffectRebind"),
            Column(Label(UiLanguage.Format("BlackboardInUse", input.Label)),
                new ScrollViewer { MaxHeight = 200, Content = Label(string.Join(Environment.NewLine, paths)) },
                Label(instruction), target, actions));
        if (available.Length > 0)
        {
            actions.Children.Add(Button(UiLanguage.Resource("EffectRebind"), () => window.Close(true), true));
        }
        actions.Children.Add(Button(UiLanguage.Resource("Cancel"), () => window.Close(false)));
        if (await window.ShowDialog<bool>(Window) && target.SelectedIndex >= 0)
        {
            if (project != ProjectId || revision != Revision || closing)
            {
                throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
            }
            var next = GraphInputReferences.Rebind(snapshot, graph, input.Id, available[target.SelectedIndex].Id);
            await CommitEffectStructureAsync(snapshot, next, "EffectRebind");
        }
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
