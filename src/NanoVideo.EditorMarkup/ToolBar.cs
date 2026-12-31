namespace NanoVideo;

public sealed class ToolBar : EditorMarkup.Primitives.Panel
{
    public Avalonia.Layout.Orientation Orientation { get; set; }
    public double Spacing { get; set; }
    public double ItemSpacing { get; set; }
    public double LineSpacing { get; set; }
}
