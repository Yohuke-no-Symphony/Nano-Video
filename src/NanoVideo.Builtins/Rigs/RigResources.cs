using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Projects;

public static partial class RigResources
{
    private static readonly JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter() } };

    public static bool Recognizes(string extension) => extension is ".nvrig" or ".nvpose" or ".nvanim" or ".nvcontroller";
    public static bool Recognizes(ProjectResource resource) => Recognizes(resource.Extension) || IsMask(resource);
    public static bool IsAnimation(ProjectResource resource) => resource.Extension == ".nvanim";
    public static bool IsAnimator(ProjectResource resource) => resource.Extension == ".nvcontroller";
    public static bool IsMotion(ProjectResource resource) => IsAnimation(resource) || IsAnimator(resource);

    public static bool IsMask(ProjectResource resource) => resource.Extension == ".nvasset" &&
        DataAssetDocument.Parse(resource.Source)?.TypeId == RigMask.TYPE_ID;

    public static string Write(RigMask mask, string? original = null) =>
        WriteAsset(mask, RigMask.TYPE_ID, original);

    public static string Write(RigAnimation animation, string? original = null) =>
        WriteAsset(animation, RigAnimation.TYPE_ID, original);

    public static string Write(RigAnimator animator, string? original = null) =>
        WriteAsset(animator, RigAnimator.TYPE_ID, original);

    private static string WriteAsset<T>(T data, string type, string? original) where T : class
    {
        if (DataAssetDocument.Parse(original) is not { } previous)
        {
            return JsonSerializer.Serialize(DataAssetDocument.From(data, type));
        }
        if (previous.TypeId != type)
        {
            throw RigBinding.Invalid(previous.TypeId);
        }
        // Preserve envelope extensions and icon metadata without interpreting future fields as asset references.
        var document = JsonNode.Parse(original!)!.AsObject();
        document[nameof(DataAssetDocument.Data)] = JsonObject.Create(DataAssetJson.Serialize(data));
        return document.ToJsonString();
    }

    public static T Read<T>(ProjectResource resource) where T : class
    {
        try
        {
            if (!resource.Missing && !string.IsNullOrWhiteSpace(resource.Source))
            {
                if (typeof(T) == typeof(RigAnimation) && resource.Extension == ".nvpose")
                {
                    return (T)(object)AsAnimation(Read<RigPose>(resource));
                }
                if (typeof(T) == typeof(RigPose) && IsAnimation(resource))
                {
                    var motion = Read<RigAnimation>(resource);
                    if (motion.Duration != 0)
                    {
                        throw RigBinding.Invalid(resource.Path);
                    }
                    var values = motion.Curves.ToDictionary(c => c.Property, c => c.Keys[0].NumericValue);
                    return (T)(object)new RigPose(motion.Id, motion.RigId, values) { ExtensionData = motion.ExtensionData };
                }
                var content = IsMask(resource) ? DataAssetDocument.Parse(resource.Source)!.Read<T>() : IsMotion(resource)
                    ? RigMotionData.Read(resource.Source, IsAnimator(resource) ? RigAnimator.TYPE_ID : RigAnimation.TYPE_ID).Read<T>()
                    : JsonSerializer.Deserialize<T>(resource.Source, options);
                if (content switch
                {
                    RigMask mask => IsMask(resource) && mask.Id == resource.Id && RigValidation.Mask(mask),
                    RigAsset rig => resource.Extension == ".nvrig" && rig.Id == resource.Id &&
                        rig is { Bones: { Length: > 0 }, Slots: not null, Constraints: not null } &&
                        rig.Bones.All(b => b is not null) && rig.Constraints.All(c => c is not null) &&
                        rig.Slots.All(s => s is { Alternatives: not null, Mesh: { Vertices: not null, Indices: not null } } &&
                            s.Mesh.Vertices.All(v => v is { Weights: not null })),
                    RigAnimation animation => resource.Extension == ".nvanim" && animation.Id == resource.Id &&
                        animation.RigId != Guid.Empty && ValidAnimation(animation),
                    RigAnimator animator => IsAnimator(resource) && animator.Id == resource.Id && RigValidation.Controller(animator),
                    RigPose pose => resource.Extension == ".nvpose" && pose.Id == resource.Id && ValidPose(pose),
                    _ => false
                })
                {
                    return content!;
                }
            }
            throw RigBinding.Invalid(resource.Path);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{resource.Path} · {exception.Message}", exception);
        }
    }

    // Asset previews scrub the source without constructing a timeline playback.
    internal static bool ValidAnimation(RigAnimation animation)
    {
        if (!double.IsFinite(animation.Duration) || animation.Duration < 0 || animation.Curves is null)
        {
            return false;
        }
        HashSet<string> keys = [];
        foreach (var curve in animation.Curves)
        {
            if (curve?.Keys is not { Length: > 0 } || !RigChannels.IsChannel(curve.Property) || !keys.Add(curve.Property))
            {
                return false;
            }
            var previous = double.NegativeInfinity;
            var channels = RigChannels.IsVector(curve.Property) ? 2 : 1;
            foreach (var key in curve.Keys)
            {
                if (key is null || !key.IsValid || key.Time <= previous || key.Channels != channels ||
                    animation.Duration == 0 && key.Time != 0)
                {
                    return false;
                }
                previous = key.Time;
            }
        }
        return true;
    }

    public static T Get<T>(ProjectDocument project, Guid id) where T : class =>
        Read<T>(project.Resources.FirstOrDefault(item => item.Id == id) ?? throw RigBinding.Invalid(id));

    public static IEnumerable<Guid> Dependencies(ProjectResource resource)
    {
        var ids = ReferencedAssets(resource);
        return (IsMotion(resource) || IsMask(resource)) &&
            Guid.TryParse(DataAssetDocument.Parse(resource.Source)?.Icon, out var icon) && icon != Guid.Empty
            ? ids.Append(icon).Distinct() : ids;
    }

    private static IEnumerable<Guid> ReferencedAssets(ProjectResource resource) => resource.Extension switch
    {
        ".nvasset" when IsMask(resource) => [Read<RigMask>(resource).RigId],
        ".nvrig" => Read<RigAsset>(resource).Images(),
        ".nvpose" => [Read<RigPose>(resource).RigId],
        ".nvanim" => [Read<RigAnimation>(resource).RigId],
        ".nvcontroller" => AnimatorDependencies(Read<RigAnimator>(resource)),
        _ => []
    };

    private static IEnumerable<Guid> AnimatorDependencies(RigAnimator animator) => Motions(animator)
        .Concat(animator.Layers.Select(l => l.MaskId).OfType<Guid>()).Prepend(animator.RigId).Distinct();

    public static IEnumerable<Guid> Motions(RigAnimator animator) => animator.Layers
        .SelectMany(layer => layer.States.SelectMany(Motions)).Distinct();

    public static IEnumerable<string> MaskChannels(RigMask mask) => mask.Bones.Keys.Select(RigChannels.Rotation)
        .Concat(mask.Bones.Keys.Select(RigChannels.Position)).Concat(mask.Slots.Keys.Select(RigChannels.Opacity))
        .Concat(mask.Slots.Keys.Select(RigChannels.Image)).Concat(mask.Constraints.Keys.Select(RigChannels.Weight))
        .Concat(mask.Constraints.Keys.Select(RigChannels.Target))
        .Concat(mask.Channels.Keys).Distinct();

    public static IEnumerable<RigState> States(IEnumerable<RigState> states)
    {
        foreach (var state in states)
        {
            yield return state;
            if (state.SubMachine is { } machine)
            {
                foreach (var inner in States(machine.States))
                {
                    yield return inner;
                }
            }
        }
    }

    public static IEnumerable<Guid> Motions(RigState state) => state.BlendTree is { } tree
        ? Motions(tree) : state.SubMachine is { } sub ? sub.States.SelectMany(Motions) : [state.AnimationId];

    public static IEnumerable<Guid> Motions(RigBlendTree tree) => tree.Children.SelectMany(child =>
        child.BlendTree is { } nested ? Motions(nested) : [child.AnimationId]);
}
