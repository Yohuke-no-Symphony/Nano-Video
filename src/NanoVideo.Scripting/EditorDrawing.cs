namespace NanoVideo.Scripting;

public sealed record EditorDrawing(string Kind, double X, double Y, double A, double B, uint Color,
    double Size = 1, string? Text = null, Guid? AssetId = null)
{
    public string? ColorResource { get; init; }
}
