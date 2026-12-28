using Avalonia;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed record NodeField(Rect Bounds, string Key, string Label, string Text, bool IsPort, string? Placeholder = null)
{
    public bool IsOperation => !IsPort && Key == "Operation";

    public string Display => string.IsNullOrEmpty(Text) ? Placeholder ?? (Key is "pivotX" or "pivotY" ? "中心" : "默认") : Text;
}
