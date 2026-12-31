using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public static class RigResources
{
    private static readonly JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter() } };

    public static bool Recognizes(string extension) => extension is ".nvrig" or ".nvpose" or ".nvanim";

    public static T Read<T>(ProjectResource resource) where T : class
    {
        try
        {
            if (!resource.Missing && !string.IsNullOrWhiteSpace(resource.Source))
            {
                var content = JsonSerializer.Deserialize<T>(resource.Source, options);
                if (content switch
                {
                    RigAsset rig => resource.Extension == ".nvrig" && rig.Id == resource.Id &&
                        rig is { Bones: { Length: > 0 }, Slots: not null, Constraints: not null } &&
                        rig.Bones.All(b => b is not null) && rig.Constraints.All(c => c is not null) &&
                        rig.Slots.All(s => s is { Alternatives: not null, Mesh: { Vertices: not null, Indices: not null } } &&
                            s.Mesh.Vertices.All(v => v is { Weights: not null })),
                    RigAnimation animation => resource.Extension == ".nvanim" && animation.Id == resource.Id &&
                        animation.RigId != Guid.Empty && ValidAnimation(animation),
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
        _ => []
    };
}
