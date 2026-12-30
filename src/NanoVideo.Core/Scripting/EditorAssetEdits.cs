namespace NanoVideo.Core.Scripting;

/// <summary>Proposes file changes relative to Assets. The host validates and reviews the whole batch.</summary>
public sealed class EditorAssetEdits
{
    private readonly List<EditorAssetEdit> edits = [];

    internal EditorAssetEdits()
    {
    }

    public Guid CreateFolder(string parent, string name) => Add(EditorAssetOperation.CreateFolder, $"{parent}/{name}");

    public Guid CreateAsset(string path, string text) => Add(EditorAssetOperation.CreateText, path, text);

    public void SaveText(Guid id, string text) => edits.Add(new(EditorAssetOperation.SaveText, id, Text: text));

    public void Move(Guid id, string path) => edits.Add(new(EditorAssetOperation.Move, id, path));

    public void Copy(Guid id, string path) => edits.Add(new(EditorAssetOperation.Copy, id, path));

    public void Delete(Guid id) => edits.Add(new(EditorAssetOperation.Delete, id));

    internal EditorAssetEdit[] Snapshot() => [.. edits];

    private Guid Add(EditorAssetOperation operation, string path, string? text = null)
    {
        var id = Guid.NewGuid();
        edits.Add(new(operation, id, path, text));
        return id;
    }
}
