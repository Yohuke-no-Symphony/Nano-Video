namespace NanoVideo.Scripting;

/// <summary>X coordinates use a 1000-unit viewport. Y coordinates, font sizes and line weights use logical pixels. Colors use ARGB or a workbench resource name.</summary>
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
    public void Line(double x1, double y1, double x2, double y2, string color, double width = 1) =>
        Add(new("line", x1, y1, x2, y2, 0, width), color);

    public void Rect(double x, double y, double width, double height, string color) =>
        Add(new("rect", x, y, width, height, 0), color);

    public void Ellipse(double x, double y, double width, double height, string color) =>
        Add(new("ellipse", x, y, width, height, 0), color);

    public void Outline(double x, double y, double width, double height, string color, double stroke = 1) =>
        Add(new("outline", x, y, width, height, 0, stroke), color);

    public void Text(string text, double x, double y, double size, string color) =>
        Add(new("text", x, y, 0, 0, 0, size, text), color);

    private void Add(EditorDrawing command, string color)
    {
        if (color is not ("WorkbenchBackground" or "WorkbenchSurface" or "WorkbenchBorder" or "WorkbenchAccent" or
            "WorkbenchText" or "WorkbenchMuted" or "WorkbenchSelection" or "WorkbenchMenuPressed" or "WorkbenchOnAccent" or
            "WorkbenchButton" or "WorkbenchButtonBorder" or "WorkbenchTool" or "WorkbenchHover" or "WorkbenchField" or
            "WorkbenchFieldBorder"))
        {
            throw new ArgumentException(color, nameof(color));
        }
        drawing.Add(command with { ColorResource = color });
    }

    public void Image(Guid assetId, double x, double y, double width, double height) =>
        drawing.Add(new("image", x, y, width, height, 0, AssetId: assetId));
}
