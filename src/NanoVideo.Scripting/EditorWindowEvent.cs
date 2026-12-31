namespace NanoVideo.Scripting;

public sealed record EditorWindowEvent(string Kind = "", string Target = "", string Text = "", double Number = 0,
    double X = 0, double Y = 0, double Delta = 0, string Key = "", string Modifiers = "", Guid? AssetId = null)
{
    public int FromIndex { get; init; } = -1;
    public int ToIndex { get; init; } = -1;
    public string? RowKey { get; init; }
    public int RowIndex { get; init; } = -1;
}
