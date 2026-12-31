using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Graph;
using NanoVideo.Graph;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class NodeInspectorDraft : ObservableObject
{
    private readonly string? originalType;
    private string? selectedType;

    internal NodeInspectorDraft(VisualNode node, IReadOnlyList<string> types)
    {
        Types = types;
        originalType = selectedType = node.Ports.FirstOrDefault()?.Type;
        CanChangeType = !node.Settings.ContainsKey("Role") || node.Kind is "SetVariable" or "GetVariable";
        var pair = node.Ports.FirstOrDefault()?.VectorDefaultValue ?? default;
        DefaultX = pair.X.ToString("R", CultureInfo.InvariantCulture);
        DefaultY = pair.Y.ToString("R", CultureInfo.InvariantCulture);
        DefaultValue = (node.Ports.FirstOrDefault()?.DefaultValue ?? 0).ToString("R", CultureInfo.InvariantCulture);
        Gain = node.Gain.ToString(CultureInfo.CurrentCulture);
        Color = $"#{node.Color:X8}";
        Secondary = node.Settings.GetValueOrDefault("SecondaryColor", "#A88CFF");
        AnchorX = node.Settings.GetValueOrDefault("AnchorX", "0.5");
        AnchorY = node.Settings.GetValueOrDefault("AnchorY", "0.5");
        Speed = node.Settings.GetValueOrDefault("Speed", "300");
        SwitchTime = node.Settings.GetValueOrDefault("SwitchTime", "0");
        Style = node.Settings.GetValueOrDefault("NoteStyle", "");
        Name = new(node.Label, NodeLabels.TitleId(node));
        Variable = new(NodeInputs.Name(node), NodeLabels.VariableId(node));
    }

    public string ApplyLabel => UiLanguage.Get("Properties");
    public ICommand? Apply { get; set; }
    public NodeLabelDraft Name { get; }
    public NodeLabelDraft Variable { get; }
    public IReadOnlyList<string> Types { get; }
    public bool CanChangeType { get; }
    public bool OriginalType => SelectedType == originalType;
    public bool Number => SelectedType == "Number";
    public bool Vector => SelectedType == "Vector2";

    public string? SelectedType
    {
        get => selectedType;
        set
        {
            if (value is not null && SetProperty(ref selectedType, value))
            {
                OnPropertyChanged(nameof(Number));
                OnPropertyChanged(nameof(Vector));
                OnPropertyChanged(nameof(OriginalType));
            }
        }
    }

    public string DefaultValue { get; set; }
    public string DefaultX { get; set; }
    public string DefaultY { get; set; }
    public string Gain { get; set; }
    public string Color { get; set; }
    public string Secondary { get; set; }
    public string Style { get; set; }
    public string AnchorX { get; set; }
    public string AnchorY { get; set; }
    public string Speed { get; set; }
    public string SwitchTime { get; set; }

    internal void RefreshNames()
    {
        OnPropertyChanged(nameof(ApplyLabel));
        Name.Refresh();
        Variable.Refresh();
    }
}
