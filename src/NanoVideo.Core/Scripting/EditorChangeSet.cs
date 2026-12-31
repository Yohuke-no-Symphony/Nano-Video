using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>Review timeline and project resource operations separately. A proposal can affect only one history scope.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorChangeSet(long Revision, Guid TimelineId)
{
    public static EditorChangeSet Empty(EditorSnapshot snapshot) => new(snapshot.Revision, snapshot.TimelineId);

    public EditorAssetEdit[] AssetEdits { get; init; } = [];
    public EditorBlackboardEdit[] BlackboardEdits { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => AssetEdits.Length == 0 && !HasTimelineChanges;

    [JsonIgnore]
    public bool HasTimelineChanges => AddTracks.Length + AddClips.Length + TextChanges.Length + TimingChanges.Length + Bindings.Length + BlackboardEdits.Length != 0;

    public EditorTrackAddition[] AddTracks { get; init; } = [];
    public EditorClipAddition[] AddClips { get; init; } = [];
    public EditorTextChange[] TextChanges { get; init; } = [];
    public EditorTimingChange[] TimingChanges { get; init; } = [];
    public EditorBinding[] Bindings { get; init; } = [];

    /// <summary>Validates the edit allowlist and data structure. The host must also check live dependencies, locks, conflicts and project constraints before applying edits.</summary>
    public bool IsValidFor(EditorSnapshot snapshot)
    {
        if (Revision != snapshot.Revision || TimelineId != snapshot.TimelineId ||
            AddTracks is null || AddClips is null || TextChanges is null || TimingChanges is null || Bindings is null || AssetEdits is null ||
            BlackboardEdits is null || BlackboardEdits.Any(edit => edit is null || !edit.Allowed()) ||
            AssetEdits.Length > 0 && (HasTimelineChanges || AssetEdits.Any(edit =>
                edit is null || !Enum.IsDefined(edit.Operation) || edit.Id == Guid.Empty)))
        {
            return false;
        }
        var ids = snapshot.Tracks.Select(track => track.Id).ToHashSet();
        ids.UnionWith(snapshot.Clips.Select(clip => clip.Id));
        ids.UnionWith(snapshot.Markers.Select(marker => marker.Id));
        ids.UnionWith(snapshot.Assets.Select(asset => asset.Id));
        ids.UnionWith(snapshot.Controllers.Select(controller => controller.Id));
        ids.UnionWith(snapshot.Variables.Select(variable => variable.Id));
        ids.Add(Guid.Empty);
        var changedText = new HashSet<Guid>();
        var changedTiming = new HashSet<Guid>();
        return BlackboardEdits.Where(edit => edit.Operation == EditorBlackboardOperation.Add).All(edit => ids.Add(edit.VariableId)) &&
            AddTracks.All(track => track is not null && ids.Add(track.Id) && !string.IsNullOrWhiteSpace(track.Name) &&
                Enum.IsDefined(track.Kind) && track.ParentId != Guid.Empty && track.ParentId != track.Id) &&
            AddClips.All(add => add?.Clip is { } clip && ids.Add(clip.Id) && add.Allowed()) &&
            TextChanges.All(change => change is { Text: not null } && change.ClipId != Guid.Empty && changedText.Add(change.ClipId)) &&
            TimingChanges.All(change => change is { Timing: not null } && change.ClipId != Guid.Empty &&
                changedTiming.Add(change.ClipId) && change.Timing.All(cue => cue is not null)) &&
            Bindings.All(binding => binding?.Driver is { } driver && ids.Add(driver.Id) && Address(binding.Target) && Allowed(driver));
    }

    private static bool Address(PropertyReference address) =>
        address.ObjectId != Guid.Empty && !string.IsNullOrWhiteSpace(address.Property);

    private static bool Allowed(PropertyDriver driver)
    {
        if (!Enum.IsDefined(driver.Operation) || !driver.Value.IsValid || !driver.Minimum.IsValid || !driver.Maximum.IsValid ||
            !double.IsFinite(driver.Weight) || driver.Channel is < 0 or >= 4 ||
            driver.Source is { } source && (!Address(source) || driver.ControllerId.HasValue) ||
            driver.ControllerId is { } id && (id == Guid.Empty || string.IsNullOrWhiteSpace(driver.Output)) ||
            driver.Bypass is not [])
        {
            return false;
        }
        return driver.Mapping is not { } mapping || mapping.Curve is not null &&
            mapping.Curve.All(key => key is { IsValid: true, IsVector: false }) &&
            double.IsFinite(mapping.InputMin) && double.IsFinite(mapping.InputMax) && mapping.InputMin != mapping.InputMax &&
            mapping.OutputMin.IsValid && mapping.OutputMax.IsValid && double.IsFinite(mapping.Attack) &&
            double.IsFinite(mapping.Release) && mapping.Attack >= 0 && mapping.Release >= 0;
    }
}
