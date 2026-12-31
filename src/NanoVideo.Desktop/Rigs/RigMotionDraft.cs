using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal sealed record RigMotionDraft(RigAnimation? Animation, RigAnimator? Controller)
{
    public Dictionary<Guid, RigMask> Masks { get; init; } = [];
    public Guid Id => Animation?.Id ?? Controller!.Id;
    public Guid RigId => Animation?.RigId ?? Controller!.RigId;
    public VideoTime Duration => Animation?.Duration ?? Controller!.Duration;

    public static RigMotionDraft Read(ProjectResource source) => RigResources.IsAnimator(source)
        ? new(null, RigResources.Read<RigAnimator>(source))
        : new(RigResources.Read<RigAnimation>(source), null);

    public string Write(string original) => Animation is { } animation
        ? RigResources.Write(animation, original)
        : RigResources.Write(Controller!, original);

    public IEnumerable<Guid> Actions() => Animation is not null ? [Id] :
        RigResources.Motions(Controller!).Distinct();

    public IEnumerable<string> Channels(ProjectDocument document) => Animation is { } animation
        ? animation.Curves.Select(c => c.Property)
        : Actions().SelectMany(id => RigResources.Get<RigAnimation>(document, id).Curves)
            .Select(c => c.Property).Concat(Controller!.Layers.Where(l => l.MaskId.HasValue)
                .SelectMany(l => RigResources.MaskChannels(RigResources.Get<RigMask>(document, l.MaskId!.Value))))
            .Distinct();

    public static IEnumerable<ProjectResource> Available(ProjectDocument document, Guid rig, RigAnimator? validated = null)
    {
        // Constructing the layer mixer already read and validated all of its referenced actions.
        var loaded = validated?.RigId == rig ? RigResources.Motions(validated).ToHashSet() : null;
        foreach (var resource in document.Resources.Where(r => !r.Missing && RigResources.IsAnimation(r)))
        {
            if (loaded?.Contains(resource.Id) == true)
            {
                yield return resource;
                continue;
            }
            RigAnimation animation;
            try
            {
                animation = RigResources.Read<RigAnimation>(resource);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (animation.RigId == rig)
            {
                yield return resource;
            }
        }
    }
}
