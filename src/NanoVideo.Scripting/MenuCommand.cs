using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>A snapshot and reviewed edit builder for a menu invocation. Validation never commits changes.</summary>
public sealed class MenuCommand
{
    private readonly ScriptBuild build;

    internal MenuCommand(ScriptBuild build, EditorSnapshot snapshot, EditorSelection selection, Guid? context)
    {
        this.build = build;
        Snapshot = snapshot;
        Selection = selection;
        Context = context;
        Changes = snapshot.CreateChangeSet();
    }

    public EditorSnapshot Snapshot { get; }
    public EditorSelection Selection { get; }
    public Guid? Context { get; }
    public EditorChangeSetBuilder Changes { get; }
    public AssetReader AssetDatabase => Snapshot.AssetDatabase;
    public EditorCommands Editor => Snapshot.Editor;

    public Guid CreateAsset(string path, DataAsset asset, string? icon = null) =>
        Changes.Assets.CreateAsset(path, JsonSerializer.Serialize(build.Document(asset, icon)));

    public void SaveAsset(Guid id, DataAsset asset, string? icon = null)
    {
        var document = build.Document(asset, icon);
        var previous = AssetDatabase.LoadAsset<DataAssetDocument>(id);
        if (previous?.TypeId != document.TypeId)
        {
            throw new InvalidDataException(document.TypeId);
        }
        Changes.Assets.SaveText(id, JsonSerializer.Serialize(document with { Icon = icon ?? previous.Icon }));
    }
}
