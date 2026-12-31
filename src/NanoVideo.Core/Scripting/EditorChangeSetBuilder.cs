namespace NanoVideo.Core.Scripting;

public sealed class EditorChangeSetBuilder(EditorSnapshot snapshot)
{
    public EditorAssetEdits Assets { get; } = new();

    public EditorBlackboardEdits Blackboard { get; } = new();

    public EditorChangeSet Build() => EditorChangeSet.Empty(snapshot) with
    {
        AssetEdits = Assets.Snapshot(), BlackboardEdits = Blackboard.Snapshot()
    };
}
