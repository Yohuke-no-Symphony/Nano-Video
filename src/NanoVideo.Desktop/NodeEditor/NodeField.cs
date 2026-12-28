using Avalonia;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodeField(Rect Bounds, string Key, string Label, string Text, bool IsPort, string? Placeholder = null)
{
    public bool IsOperation => !IsPort && Key == "Operation";

    public string Display => string.IsNullOrEmpty(Text)
        ? Placeholder ?? UiLanguage.Get(Key is "pivotX" or "pivotY" ? "NodeCenter" : "NodeDefault")
        : Text;
}
