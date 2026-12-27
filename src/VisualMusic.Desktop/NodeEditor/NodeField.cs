using Avalonia;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed record NodeField(Rect Bounds, string Key, string Label, string Text, bool IsPort)
{
    public bool IsOperation => !IsPort && Key == "Operation";

    public string Display => string.IsNullOrEmpty(Text) ? Key is "pivotX" or "pivotY" ? "中心" : "默认" : Text;
}
