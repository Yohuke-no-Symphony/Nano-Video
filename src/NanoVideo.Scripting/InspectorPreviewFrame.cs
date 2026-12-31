using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

/// <summary>Commands for the preview canvas and its local playback controls only.</summary>
public sealed record InspectorPreviewFrame(Guid InstanceId, Guid AssetId, double Duration,
    List<EditorDrawing> Drawing, double? Seek, bool? Playing)
{
    internal bool ValidFor(InspectorPreviewRequest request, AssetReader assets) =>
        request.InstanceId == InstanceId && request.AssetId == AssetId &&
        double.IsFinite(Duration) && Duration >= 0 &&
        (Seek is not { } seek || double.IsFinite(seek) && seek >= 0 && seek <= Duration) &&
        (Playing != true || Duration > 0) && Drawing is not null && Drawing.All(item =>
            item is not null && double.IsFinite(item.X) && double.IsFinite(item.Y) &&
            double.IsFinite(item.A) && double.IsFinite(item.B) && double.IsFinite(item.Size) && item.Size > 0 &&
            (item.Kind == "line" || item.A >= 0 && item.B >= 0) &&
            (item.Kind == "image" ? item.AssetId is { } id && assets.GetAssetInfo(id) is { Type: AssetType.Image, Missing: false }
                : item.AssetId is null && (item.Kind is "line" or "rect" or "ellipse" or "outline" ||
                    item.Kind == "text" && item.Text is not null)));
}
