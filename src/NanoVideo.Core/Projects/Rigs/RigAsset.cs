namespace NanoVideo.Core.Projects;

public sealed record RigAsset(Guid Id, int Width, int Height)
{
    public RigBone[] Bones { get; init; } = [];
    public RigSlot[] Slots { get; init; } = [];
    public RigIk[] Constraints { get; init; } = [];

    public IEnumerable<Guid> Images() => Slots.SelectMany(slot => slot.Alternatives.Prepend(slot.ImageId)).Distinct();
}
