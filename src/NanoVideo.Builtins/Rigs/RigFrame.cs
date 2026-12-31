namespace NanoVideo.Core.Projects;

public sealed record RigFrame(Dictionary<Guid, RigJoint> Joints, Dictionary<string, PropertyValue> Values, Guid[] Unreachable)
{
    public RigLayerStatus[] Layers { get; init; } = [];
    public IReadOnlyDictionary<Guid, double> Parameters { get; init; } = new Dictionary<Guid, double>();
    public Guid Image(RigSlot slot)
    {
        var choice = Math.Clamp(Math.Round(Values[RigChannels.Image(slot.Id)].Scalar), 0, slot.Alternatives.Length);
        return choice == 0 ? slot.ImageId : slot.Alternatives[(int)choice - 1];
    }

    public double Opacity(RigSlot slot) => Math.Clamp(Values[RigChannels.Opacity(slot.Id)].Scalar, 0, 1);
}
