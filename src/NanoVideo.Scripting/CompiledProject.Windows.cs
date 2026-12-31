using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed partial class CompiledProject
{
    private EditorWindow? window;
    private Guid instanceId;
    private long? projectRevision;
    private EditorSelection? selection;

    private ScriptResult DrawWindow(Guid id, EditorWindowRequest request, EditorSnapshot snapshot, EditorSelection selected)
    {
        var schema = Build.Windows.Single(entry => entry.ScriptId == id && entry.Id == request.Id);
        if (window is null)
        {
            var assembly = AssemblyFor(id);
            var type = assembly.GetType(schema.TypeName, throwOnError: true)!;
            window = (EditorWindow)Activator.CreateInstance(type)!;
            instanceId = request.InstanceId;
            if (request.LocalState is { } local)
            {
                window.RestoreLocalState(local);
            }
            if (request.State is { } state)
            {
                window.RestoreState(state);
            }
        }
        if (instanceId != request.InstanceId || window.GetType().FullName != schema.TypeName)
        {
            throw new InvalidOperationException(nameof(EditorWindowRequest));
        }
        var ui = new EditorWindowContext(request, snapshot, selected);
        if (projectRevision != snapshot.Revision)
        {
            window.OnProjectChange(ui);
        }
        if (selection is null || selection.TrackId != selected.TrackId || selection.ActiveAssetId != selected.ActiveAssetId ||
            selection.ActiveFolderId != selected.ActiveFolderId || !selection.AssetIds.SequenceEqual(selected.AssetIds) ||
            !selection.ClipIds.SequenceEqual(selected.ClipIds))
        {
            window.OnSelectionChange(ui);
        }
        window.CreateGUI(ui);
        projectRevision = snapshot.Revision;
        selection = selected;
        return new(null, [], []) { Window = ui.Result(window.SaveState(), window.SaveLocalState()), Changes = ui.Changes };
    }
}
