using System.Runtime.CompilerServices;

namespace NanoVideo.Core.Projects;

public static partial class RigResources
{
    // Rebuilding a picker must not deserialize every motion again. Resource snapshots are immutable.
    private static readonly ConditionalWeakTable<ProjectResource, StrongBox<bool>> poses = new();

    public static bool IsPose(ProjectResource resource)
    {
        if (resource.Missing || resource.Id == Guid.Empty || resource.Extension is not (".nvpose" or ".nvanim"))
        {
            return false;
        }
        return poses.GetValue(resource, static item =>
        {
            try
            {
                return new(Read<RigAnimation>(item).Duration == 0);
            }
            catch (InvalidDataException)
            {
                return new(false);
            }
        }).Value;
    }

    private static bool ValidPose(RigPose pose) =>
        pose.Id != Guid.Empty && pose.RigId != Guid.Empty && pose.Values is not null &&
        pose.Values.All(pair => RigChannels.IsChannel(pair.Key) && pair.Value.IsValid &&
            pair.Value.Count == (RigChannels.IsVector(pair.Key) ? 2 : 1));

    public static RigAnimation AsAnimation(RigPose pose)
    {
        if (!ValidPose(pose) || pose.ExtensionData?.ContainsKey(nameof(RigAnimation.Duration)) == true ||
            pose.ExtensionData?.ContainsKey(nameof(RigAnimation.Curves)) == true)
        {
            throw RigBinding.Invalid(pose.Id);
        }
        var curves = pose.Values.Select(pair =>
            new AnimationCurve(pair.Key, [Keyframe.FromValue(VideoTime.Zero, pair.Value)])).ToArray();
        return new(pose.Id, pose.RigId, VideoTime.Zero, curves) { ExtensionData = pose.ExtensionData };
    }

    public static ProjectDocument UpgradePoses(ProjectDocument document, Func<string, bool>? occupied = null)
    {
        ProjectResource[]? resources = null;
        HashSet<string>? paths = null;
        for (var i = 0; i < document.Resources.Length; i++)
        {
            if (document.Resources[i] is not { Extension: ".nvpose", Missing: false, Origin: null } item)
            {
                continue;
            }
            resources ??= document.Resources.ToArray();
            paths ??= document.Resources.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var stem = item.Path[..^item.Extension.Length];
            var target = stem + ".nvanim";
            for (var n = 2; paths.Contains(target.Normalize()) || occupied?.Invoke(target) == true; n++)
            {
                target = $"{stem} {n}.nvanim";
            }
            paths.Add(target.Normalize());
            resources[i] = item with { Path = target, Source = Write(Read<RigAnimation>(item)), Revision = null };
        }
        return resources is null ? document : document with { Resources = resources };
    }
}
