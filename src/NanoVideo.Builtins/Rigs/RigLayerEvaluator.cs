namespace NanoVideo.Core.Projects;

internal sealed record RigLayerEvaluator(RigLayerMixer Mixer, RigCheckpoint State)
{
    public RigLayerStatus[] Apply(RigInstance instance, VideoTime sourceTime, Dictionary<string, PropertyValue> values,
        Dictionary<string, PropertyValue> defaults) => Mixer.Apply(instance, sourceTime, State, values, defaults);
}
