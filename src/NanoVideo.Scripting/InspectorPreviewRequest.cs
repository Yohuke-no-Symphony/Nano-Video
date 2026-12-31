using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>An input or playback update for one read-only asset preview. Time is in seconds.</summary>
public sealed record InspectorPreviewRequest(Guid InstanceId, Guid AssetId, double Height, double Position,
    bool IsPlaying, EditorWindowEvent Event)
{
    public double Width { get; init; } = 1000;
    public double Zoom { get; init; } = 1;
    public FrameRate FrameRate { get; init; } = new(60);

    internal bool Valid => InstanceId != Guid.Empty && AssetId != Guid.Empty &&
        double.IsFinite(Width) && Width > 0 && double.IsFinite(Zoom) && Zoom > 0 && FrameRate is not null &&
        double.IsFinite(Height) && Height > 0 && double.IsFinite(Position) && Position >= 0 &&
        Event is not null && double.IsFinite(Event.X) && double.IsFinite(Event.Y) &&
        double.IsFinite(Event.Delta) && double.IsFinite(Event.Number);
}
