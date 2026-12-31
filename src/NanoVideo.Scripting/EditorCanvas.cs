namespace NanoVideo.Scripting;

/// <summary>X coordinates use a 1000-unit viewport. Y coordinates, font sizes and line weights use logical pixels. Colors use ARGB.</summary>
public sealed class EditorCanvas
{
    private readonly List<EditorDrawing> drawing;
    internal EditorCanvas(List<EditorDrawing> drawing, EditorWindowEvent input, double height)
    {
        this.drawing = drawing;
        Event = input;
        Height = height;
    }

    public EditorWindowEvent Event { get; }
    public double Width => 1000;
    public double Height { get; }

    public void Line(double x1, double y1, double x2, double y2, uint color, double width = 1) =>
        drawing.Add(new("line", x1, y1, x2, y2, color, width));
    public void Rect(double x, double y, double width, double height, uint color) =>
        drawing.Add(new("rect", x, y, width, height, color));
    public void Ellipse(double x, double y, double width, double height, uint color) =>
        drawing.Add(new("ellipse", x, y, width, height, color));
    public void Outline(double x, double y, double width, double height, uint color, double stroke = 1) =>
        drawing.Add(new("outline", x, y, width, height, color, stroke));
    public void Text(string text, double x, double y, double size, uint color) =>
        drawing.Add(new("text", x, y, 0, 0, color, size, text));
    public void Image(Guid assetId, double x, double y, double width, double height) =>
        drawing.Add(new("image", x, y, width, height, 0, AssetId: assetId));
}
