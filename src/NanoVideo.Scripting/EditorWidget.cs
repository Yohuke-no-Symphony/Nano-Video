namespace NanoVideo.Scripting;

public sealed record EditorWidget(string Kind, string Key, string? Text = null, double Number = 0,
    string[]? Items = null, List<EditorDrawing>? Drawing = null, List<EditorWidget>? Children = null, double Second = 0)
{
    public string[]? DropExtensions { get; init; }
    public EditorListRow[]? Rows { get; init; }
}
