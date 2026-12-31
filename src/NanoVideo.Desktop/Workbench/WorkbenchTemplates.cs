using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using NanoVideo.Desktop.NodeEditor;

namespace NanoVideo.Desktop.Workbench;

internal static class WorkbenchTemplates
{
    internal static ScrollViewer InspectorPage() => Create<ScrollViewer>("Workbench.InspectorPage");

    internal static ScrollViewer EditorFallback() => Create<ScrollViewer>("Workbench.EditorFallback");

    internal static Grid WindowLayout() => Create<Grid>("Workbench.WindowLayout");

    internal static StackPanel FormRow() => Create<StackPanel>("Workbench.FormRow");

    internal static StackPanel FormColumn() => Create<StackPanel>("Workbench.FormColumn");

    internal static VideoTimeDrawer Time(InspectorValue value) => Create<VideoTimeDrawer>("Workbench.Time", value);

    internal static Button KeyButton() => Create<Button>("Workbench.AddKey");

    internal static CheckBox Toggle(InspectorToggle value) => Create<CheckBox>("Workbench.Toggle", value);

    internal static CheckBox MarkerAlignment(InspectorToggle value) => Create<CheckBox>("Workbench.MarkerAlignment", value);

    internal static InspectorRow ClipSpeed(InspectorValue value) => Create<InspectorRow>("Workbench.ClipSpeed", value);

    internal static InspectorRow RigSource(InspectorValue value) => Create<InspectorRow>("Workbench.RigSource", value);

    internal static StackPanel TrackInspector(TrackInspectorFields fields) =>
        Create<StackPanel>("Workbench.TrackInspector", fields);

    internal static StackPanel ClipInspector(ClipInspectorFields fields) =>
        Create<StackPanel>("Workbench.ClipInspector", fields);

    internal static StackPanel SoundInspector(SoundInspectorFields fields) =>
        Create<StackPanel>("Workbench.SoundInspector", fields);

    internal static TextBox NodeLabel(NodeLabelDraft label) => Create<TextBox>("Workbench.NodeLabel", label);

    internal static InspectorRow NodeField(NodeInspectorDraft draft, string field) =>
        Create<InspectorRow>("Workbench.Node" + field, draft);

    internal static InspectorRow NodeOperation() => Create<InspectorRow>("Workbench.NodeOperation");

    internal static InspectorSection NodeStyle(NodeInspectorDraft draft) =>
        Create<InspectorSection>("Workbench.NodeStyle", draft);

    internal static Button ApplyNode(NodeInspectorDraft draft) => Create<Button>("Workbench.ApplyNode", draft);

    internal static InspectorRow TextContent() => Create<InspectorRow>("Workbench.TextContent");

    internal static Button ColorSwatch() => Create<Button>("Workbench.ColorSwatch");

    internal static StackPanel FieldGroup(bool compact = false) =>
        Create<StackPanel>(compact ? "Workbench.CompactFieldGroup" : "Workbench.FieldGroup");

    internal static StackPanel ConnectionList() => Create<StackPanel>("Workbench.ConnectionList");

    internal static Grid HorizontalGroup() => Create<Grid>("Workbench.HorizontalGroup");

    internal static WrapPanel Presets() => Create<WrapPanel>("Workbench.Presets");

    internal static Grid Field(Control editor, Control? action = null) =>
        Compose(action is null ? "Workbench.Field" : "Workbench.FieldWithAction", editor, action);

    internal static Grid AnimatedField(Control editor, Button apply, Action? addKey)
    {
        var grid = Compose("Workbench.AnimatedField", editor, apply);
        if (addKey is not null)
        {
            var add = WorkbenchIcon.Button("Keyframe", "SequenceAddKey", addKey);
            Grid.SetColumn(add, 2);
            grid.Children.Add(add);
        }
        return grid;
    }

    internal static Grid DrivenField(Control editor) => Compose("Workbench.DrivenField", editor, null);

    private static Grid Compose(string key, Control editor, Control? action)
    {
        var grid = Create<Grid>(key);
        grid.Children.Add(editor);
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
        }
        return grid;
    }

    private static T Create<T>(string key, object context) where T : Control
    {
        var result = Create<T>(key);
        result.DataContext = context;
        return result;
    }

    private static T Create<T>(string key) where T : Control =>
        Avalonia.Application.Current!.TryGetResource(key, null, out var resource) && resource is IDataTemplate template
            ? (T)template.Build(null)!
            : throw new InvalidOperationException(key);
}
