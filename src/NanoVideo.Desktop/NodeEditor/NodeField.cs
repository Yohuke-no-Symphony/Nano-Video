using Avalonia;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodeField(Rect Bounds, string Key, string Label, string Text, bool IsPort, string? Placeholder = null)
{
    public Rect LabelBounds { get; init; }
    public bool IsTime { get; init; }
    public string? CompactPort { get; init; }
    public bool IsOperation => !IsPort && Key == "Operation";

    public string Display => string.IsNullOrEmpty(Text)
        ? Placeholder ?? UiLanguage.Get(Key is "pivotX" or "pivotY" ? "NodeCenter" : "NodeDefault")
        : Format(Text);

    public string Format(string value) => IsTime && VideoTime.TryParse(value, out var time) ? time.Format() : value;
}
