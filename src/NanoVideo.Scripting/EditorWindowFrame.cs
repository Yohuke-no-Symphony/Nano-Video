namespace NanoVideo.Scripting;

public sealed record EditorWindowFrame(Guid InstanceId, EditorWidget[] Widgets, string? State, bool Repaint, bool Close,
    string? Open, bool Create, Guid? AssetId, bool Preview, string? LocalState = null);
