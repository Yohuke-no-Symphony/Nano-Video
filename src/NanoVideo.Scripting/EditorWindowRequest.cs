namespace NanoVideo.Scripting;

public sealed record EditorWindowRequest(string Id, Guid InstanceId, EditorWindowEvent Event, Guid? AssetId = null,
    string? State = null, string? LocalState = null);
