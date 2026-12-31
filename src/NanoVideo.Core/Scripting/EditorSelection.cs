using NanoVideo.Core.Projects;
using System.Collections.Immutable;

namespace NanoVideo.Core.Scripting;

public sealed record EditorSelection(Guid? TrackId = null, ImmutableArray<Guid> ClipIds = default, VideoTime Time = default)
{
    public ImmutableArray<Guid> ClipIds { get; init; } = ClipIds.IsDefault ? [] : ClipIds;

    public ImmutableArray<Guid> AssetIds { get; init; } = [];
    public Guid? ActiveAssetId { get; init; }
    public Guid? ActiveFolderId { get; init; }

    public bool IsValidFor(EditorSnapshot snapshot)
    {
        if (!double.IsFinite(Time) || Time < 0 || ClipIds.IsDefault || AssetIds.IsDefault ||
            ActiveAssetId == Guid.Empty || ActiveFolderId == Guid.Empty || AssetIds.Contains(Guid.Empty) ||
            AssetIds.Distinct().Count() != AssetIds.Length ||
            snapshot.Width <= 0 || snapshot.Height <= 0 || snapshot.FrameRate is null ||
            snapshot.Tracks.IsDefault || snapshot.Clips.IsDefault || snapshot.Markers.IsDefault ||
            snapshot.Assets.IsDefault || snapshot.Controllers.IsDefault || snapshot.Variables.IsDefault ||
            snapshot.VariableBindings.IsDefault || snapshot.Variables.Any(v => v is null) ||
            snapshot.VariableBindings.Any(b => b?.Address is null) ||
            snapshot.Tracks.Any(track => track is null || track.Id == Guid.Empty || !Enum.IsDefined(track.Kind)) ||
            snapshot.Clips.Any(clip => clip is null || clip.Id == Guid.Empty || !Enum.IsDefined(clip.Kind) ||
                clip.Inputs.IsDefault || clip.BlackboardInputs is null ||
                !double.IsFinite(clip.Start) || !double.IsFinite(clip.Duration) || clip.Start < 0 || clip.Duration <= 0) ||
            snapshot.Markers.Any(marker => marker is null || !Enum.IsDefined(marker.Kind) ||
                !double.IsFinite(marker.Start) || !double.IsFinite(marker.Duration) || marker.Start < 0 || marker.Duration < 0) ||
            snapshot.Assets.Any(asset => asset is null || !Enum.IsDefined(asset.Kind)) ||
            snapshot.Controllers.Any(controller => controller is null) ||
            TrackId.HasValue && !snapshot.Tracks.Any(track => track.Id == TrackId.Value))
        {
            return false;
        }
        var remaining = snapshot.Clips.Select(clip => clip.Id).ToHashSet();
        return ClipIds.All(remaining.Remove);
    }
}
