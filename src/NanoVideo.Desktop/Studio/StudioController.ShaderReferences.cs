using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    // Match ShaderProperty.IsTextureSlot. The material builds lookup tables for gradients and curves.
    private static bool IsShaderTextureSlot(VisualNode node) => node.Ports is [{ Type: "Texture2D" }] &&
        node.Settings.GetValueOrDefault("Widget") is not ("gradient" or "curve");

    private static VisualNode? ShaderTextureSource(GraphAsset graph, VisualNode sample)
    {
        if (graph.Kind != GraphKind.Shader || graph.Graph.Connections.FirstOrDefault(edge =>
                edge.To == sample.Id && edge.Input == "texture") is not { } wire)
        {
            return null;
        }
        var source = graph.Graph.Nodes.FirstOrDefault(item => item.Id == wire.From);
        var id = source?.BlackboardInputId ?? wire.From;
        return GraphBlackboard.Inputs(graph.Graph).FirstOrDefault(input => input.Id == id && IsShaderTextureSlot(input));
    }

    private void ShaderSampler(VisualNode node, Action<VisualNode> save)
    {
        var current = node.Settings.GetValueOrDefault("Sampler", "");
        var input = new TextBox { Name = "ShaderFieldSampler", Text = current, PlaceholderText = "linearSampler" };
        void Set(string value) => save(ShaderNodeEdits.Setting(node, "Sampler", value));
        var row = SequenceText(UiLanguage.Resource("ShaderFieldSampler"), current, Set, input: input);
        var menu = new MenuFlyout();
        string[] modes = ["linearSampler", "linearRepeatSampler", "linearMirrorSampler",
            "pointSampler", "pointRepeatSampler", "pointMirrorSampler"];
        foreach (var mode in modes)
        {
            menu.Items.Add(WorkbenchMenu.Item("Check", RuntimeEffectPass.SamplerMode(mode),
                () => Set(mode == "linearSampler" ? "" : mode)));
        }
        var button = WorkbenchIcon.Button("More", "ShaderFieldSampler", () => { });
        button.Flyout = menu;
        Grid.SetColumn(button, 2);
        row.Children.Add(button);
    }

    private void ShaderTexturePicker(GraphAsset graph, VisualNode node, Action<VisualNode> save)
    {
        var target = NodeReference(Document, graph, node, nameof(VisualNode.AssetId)).Field;
        var textures = Document.Assets.Where(asset => target.AcceptedTypes.Contains(asset.Kind.ToString()));
        var picker = ReferencePicker(target, [(null, UiLanguage.Get("SequenceUnbound")),
                .. textures.Select(asset => ((Guid?)asset.Id, asset.Name))],
            node.AssetId, "ShaderInputTexture", id => SetShaderReference(graph, target, id, save));
        ShaderReferenceMenu(picker, node.AssetId);
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("ShaderPortTexture"), picker));
    }

    private void ShaderChildPicker(GraphAsset graph, VisualNode node, Action<VisualNode> save)
    {
        var target = NodeReference(Document, graph, node, nameof(VisualNode.GraphId)).Field;
        var children = editor.Canvas.Graphs;
        var picker = ReferencePicker(target, children.Select(child => ((Guid?)child.Id, child.Name)).ToArray(),
            node.GraphId, "InspectorSubgraph", id => SetShaderReference(graph, target, id, save));
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphSubgraphFile"), picker));
    }

    private void SetShaderReference(GraphAsset graph, AssetReferenceField field, Guid? value, Action<VisualNode> save)
    {
        var document = SetReference(Document, field.ObjectId, field.Field, value, graphId: graph.Id);
        save(document.Graphs.Single(g => g.Id == graph.Id).Graph.Nodes.Single(n => n.Id == field.ObjectId));
    }

    private void ShaderReferenceMenu(AssetReferencePicker picker, Guid? current)
    {
        if (current is not { } id)
        {
            return;
        }
        picker.ContextMenu ??= new();
        if (assets.Model.Find(id) is { Missing: false } row)
        {
            picker.ContextMenu.Items.Add(WorkbenchMenu.Item("Open", UiLanguage.Get("ProjectOpen"), () =>
            {
                if (assets.Model.Find(id) == row)
                {
                    assets.Model.Activate(row);
                }
            }));
        }
        picker.ContextMenu.Items.Add(WorkbenchMenu.Item("Close", UiLanguage.Get("Clear"),
            () => picker.Picker.SelectedIndex = 0));
    }

    private void ShaderFunctionFields(VisualNode node, Action<VisualNode> save)
    {
        var functions = Document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing).ToArray();
        var ids = functions.Select(s => (Guid?)s.Id).Prepend(null).ToArray();
        var choice = new ComboBox
        {
            Name = "ShaderFunctionSource", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = functions.Select(s => s.Path ?? s.Label).Prepend(UiLanguage.Get("ShaderInlineSource")).ToArray(),
            SelectedIndex = Array.IndexOf(ids, node.ScriptId), PlaceholderText = UiLanguage.Get("Missing")
        };
        var entry = new TextBox { Name = "ShaderFieldFunction", Text = node.Settings.GetValueOrDefault("Function", "") };
        var inline = new TextBox
        {
            Name = "ShaderFieldSource", Text = node.Source, AcceptsReturn = true, MinHeight = 80, MaxHeight = 280
        };
        var sourceRow = new InspectorRow(UiLanguage.Resource("ShaderFieldSource"), inline)
        {
            IsVisible = choice.SelectedIndex == 0
        };
        var field = new AssetReferenceField(node.Id, nameof(VisualNode.ScriptId), ["Shader"], node.ScriptId, true);
        var picker = ReferencePicker(field, choice, ids, id =>
        {
            if (id is null && string.IsNullOrWhiteSpace(inline.Text) &&
                functions.FirstOrDefault(script => script.Id == node.ScriptId) is { } original)
            {
                inline.Text = Expand(original);
            }
            sourceRow.IsVisible = id is null;
        }, draft: true);
        ShaderReferenceMenu(picker, node.ScriptId);
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectShader"), picker));
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("ShaderFieldFunction"), entry));
        properties.Children.Add(sourceRow);
        // Commit file, function name and signature together. Reject changes that break existing connections.
        var apply = Button(UiLanguage.Resource("Apply"), Submit);
        apply.Name = "ShaderFunctionApply";
        properties.Children.Add(apply);
        entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Submit();
                e.Handled = true;
            }
        };

        string Expand(ScriptAsset script) => ShaderIncludes.Expand(Document.Resources, script.Path ?? "", script.Source);
        void Submit() => _ = RunAsync(() =>
        {
            if (choice.SelectedIndex < 0)
            {
                throw ReferenceChanged();
            }
            var scriptId = ids[choice.SelectedIndex];
            var source = inline.Text ?? "";
            if (scriptId is { } id)
            {
                if (assets.Model.Find(id) is not { } row || CheckCandidate(field, row, true) is not null)
                {
                    throw ReferenceChanged();
                }
                source = Expand(functions[choice.SelectedIndex - 1]);
            }
            save(ShaderGraphs.Function(node with { ScriptId = scriptId }, source, entry.Text?.Trim() ?? ""));
            return Task.CompletedTask;
        });
    }
}
