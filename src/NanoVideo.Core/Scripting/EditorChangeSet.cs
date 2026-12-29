using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>工具仅能提议创建轨道、添加片段、替换文字和追加绑定。删除或整体替换工程没有对应的操作。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorChangeSet(long Revision, Guid TimelineId)
{
    public EditorTrackAddition[] AddTracks { get; init; } = [];
    public EditorClipAddition[] AddClips { get; init; } = [];
    public EditorTextChange[] TextChanges { get; init; } = [];
    public EditorBinding[] Bindings { get; init; } = [];

    /// <summary>验证修改白名单和数据结构。宿主应用时还需核对实时依赖、锁定、冲突和项目约束。</summary>
    public bool IsValidFor(EditorSnapshot snapshot)
    {
        if (Revision != snapshot.Revision || TimelineId != snapshot.TimelineId ||
            AddTracks is null || AddClips is null || TextChanges is null || Bindings is null)
        {
            return false;
        }
        var ids = snapshot.Tracks.Select(track => track.Id).ToHashSet();
        ids.UnionWith(snapshot.Clips.Select(clip => clip.Id));
        ids.UnionWith(snapshot.Markers.Select(marker => marker.Id));
        ids.UnionWith(snapshot.Assets.Select(asset => asset.Id));
        ids.UnionWith(snapshot.Controllers.Select(controller => controller.Id));
        ids.Add(Guid.Empty);
        var changedText = new HashSet<Guid>();
        return AddTracks.All(track => track is not null && ids.Add(track.Id) && !string.IsNullOrWhiteSpace(track.Name) &&
                Enum.IsDefined(track.Kind) && track.ParentId != Guid.Empty && track.ParentId != track.Id) &&
            AddClips.All(add => add?.Clip is { } clip && ids.Add(clip.Id) && add.Allowed()) &&
            TextChanges.All(change => change is { Text: not null } && change.ClipId != Guid.Empty && changedText.Add(change.ClipId)) &&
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
