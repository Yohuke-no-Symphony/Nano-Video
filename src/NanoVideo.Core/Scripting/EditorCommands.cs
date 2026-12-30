namespace NanoVideo.Core.Scripting;

/// <summary>Records a navigation request from the current tool or inspector action. The host acts after checking the project revision.</summary>
public sealed class EditorCommands
{
    private readonly Action<EditorAction> enqueue;

    internal EditorCommands(Action<EditorAction> enqueue)
    {
        this.enqueue = enqueue;
    }

    internal static EditorCommands Unavailable { get; } = new(_ => throw new InvalidOperationException(nameof(EditorCommands)));

    public void PingObject(Guid id) => enqueue(new(EditorActionKind.Ping, id));
    public void SelectObject(Guid id) => enqueue(new(EditorActionKind.Select, id));

    public void SelectObjects(IEnumerable<Guid> ids)
    {
        var selected = ids.Distinct().ToArray();
        if (selected.Length == 0)
        {
            throw new ArgumentException(nameof(ids));
        }
        enqueue(new(EditorActionKind.Select, selected[0], AssetIds: selected));
    }

    public void OpenAsset(Guid id, int? line = null)
    {
        if (line is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(line));
        }
        enqueue(new(EditorActionKind.Open, id, line));
    }

    public void RevealInFinder(Guid id) => enqueue(new(EditorActionKind.RevealInFinder, id));
}
