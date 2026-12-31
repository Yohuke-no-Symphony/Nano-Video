using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Projects;

public static class RigResources
{
    private static readonly JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter() } };

    public static bool Recognizes(string extension) => extension is ".nvrig" or ".nvpose" or ".nvanim" or ".nvcontroller";
    public static bool Recognizes(ProjectResource resource) => Recognizes(resource.Extension);
    public static bool IsAnimation(ProjectResource resource) => resource.Extension == ".nvanim";
    public static bool IsAnimator(ProjectResource resource) => resource.Extension == ".nvcontroller";
    public static bool IsMotion(ProjectResource resource) => IsAnimation(resource) || IsAnimator(resource);

    public static string Write(RigAnimation animation, string? original = null) =>
        JsonSerializer.Serialize(DataAssetDocument.From(animation, RigAnimation.TYPE_ID, DataAssetDocument.Parse(original)?.Icon));

    public static string Write(RigAnimator animator, string? original = null) =>
        JsonSerializer.Serialize(DataAssetDocument.From(animator, RigAnimator.TYPE_ID, DataAssetDocument.Parse(original)?.Icon));

    public static T Read<T>(ProjectResource resource) where T : class
    {
        try
        {
            if (!resource.Missing && !string.IsNullOrWhiteSpace(resource.Source))
            {
                var content = IsMotion(resource)
                    ? RigMotionData.Read(resource.Source, IsAnimator(resource) ? RigAnimator.TYPE_ID : RigAnimation.TYPE_ID).Read<T>()
                    : JsonSerializer.Deserialize<T>(resource.Source, options);
                if (content switch
                {
                    RigAsset rig => resource.Extension == ".nvrig" && rig.Id == resource.Id &&
                        rig is { Bones: { Length: > 0 }, Slots: not null, Constraints: not null } &&
                        rig.Bones.All(b => b is not null) && rig.Constraints.All(c => c is not null) &&
                        rig.Slots.All(s => s is { Alternatives: not null, Mesh: { Vertices: not null, Indices: not null } } &&
                            s.Mesh.Vertices.All(v => v is { Weights: not null })),
                    RigAnimation animation => resource.Extension == ".nvanim" && animation.Id == resource.Id &&
                        animation.RigId != Guid.Empty && ValidAnimation(animation),
                    RigAnimator animator => IsAnimator(resource) && animator.Id == resource.Id && ValidAnimator(animator),
                    RigPose pose => resource.Extension == ".nvpose" && pose.Id == resource.Id && pose.RigId != Guid.Empty && pose.Values is not null,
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

    private static bool ValidAnimator(RigAnimator animator)
    {
        if (animator.Id == Guid.Empty || animator.RigId == Guid.Empty || !double.IsFinite(animator.Duration) ||
            animator.Duration <= 0 || animator.Layers is not { Length: > 0 })
        {
            return false;
        }
        HashSet<Guid> layers = [Guid.Empty];
        foreach (var layer in animator.Layers)
        {
            if (layer is null || !layers.Add(layer.Id) || string.IsNullOrWhiteSpace(layer.Name) ||
                layer.Weight is not (>= 0 and <= 1) || layer.States is not { Length: > 0 } || layer.Transitions is null)
            {
                return false;
            }
            HashSet<Guid> states = [];
            foreach (var state in layer.States)
            {
                if (state is null || state.Id == Guid.Empty || !states.Add(state.Id) || string.IsNullOrWhiteSpace(state.Name) ||
                    state.AnimationId == Guid.Empty || !double.IsFinite(state.Speed) || state.Speed <= 0 ||
                    !double.IsFinite(state.Offset) || state.Offset < 0 ||
                    !double.IsFinite(state.Offset + state.Speed * animator.Duration))
                {
                    return false;
                }
            }
            if (!states.Contains(layer.InitialState))
            {
                return false;
            }
            var end = 0d;
            var previous = -1d;
            foreach (var transition in layer.Transitions)
            {
                if (transition is null || !states.Contains(transition.To) ||
                    transition.From != Guid.Empty && !states.Contains(transition.From) ||
                    !double.IsFinite(transition.At) || !double.IsFinite(transition.Fade) ||
                    transition.At <= previous || transition.At < end || transition.Fade < 0 ||
                    transition.At + transition.Fade > animator.Duration)
                {
                    return false;
                }
                previous = transition.At;
                end = transition.At + transition.Fade;
            }
        }
        return true;
    }

    // Asset previews scrub the source without constructing a timeline playback.
    private static bool ValidAnimation(RigAnimation animation)
    {
        if (!double.IsFinite(animation.Duration) || animation.Duration <= 0 || animation.Curves is null)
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
                if (key is null || !key.IsValid || key.Time <= previous || key.Channels != channels)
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

    public static IEnumerable<Guid> Dependencies(ProjectResource resource) => resource.Extension switch
    {
        ".nvrig" => Read<RigAsset>(resource).Images(),
        ".nvpose" => [Read<RigPose>(resource).RigId],
        ".nvanim" => [Read<RigAnimation>(resource).RigId],
        ".nvcontroller" => AnimatorDependencies(Read<RigAnimator>(resource)),
        _ => []
    };

    private static IEnumerable<Guid> AnimatorDependencies(RigAnimator animator) => animator.Layers
        .SelectMany(layer => layer.States).Select(state => state.AnimationId).Prepend(animator.RigId).Distinct();
}
