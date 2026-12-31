using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class AssemblyOption(string label, string value, bool selected) : ObservableObject
{
    public string Label { get; } = label;
    public string Value { get; } = value;
    public bool Selected
    {
        get;
        set => SetProperty(ref field, value);
    } = selected;
}
