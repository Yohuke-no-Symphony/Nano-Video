using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record TimelineSample(VideoTime Seconds, TrackSample[] Tracks, ChapterSample? Chapter)
{
    public PropertyFrame? Properties { get; init; }

    public Clip Layer(Clip source, VideoTime localSeconds)
    {
        var properties = Properties;
        var clip = LayerChannels.At(source, localSeconds);
        if (properties is null || clip.Drivers.Count == 0 && clip.Bakes.Count == 0)
        {
            return clip;
        }
        var names = clip.Bakes.Count == 0 ? clip.Drivers.Keys : clip.Drivers.Keys.Union(clip.Bakes.Keys);
        foreach (var property in names)
        {
            if (property == nameof(Clip.Focus))
            {
                clip = clip with { Focus = properties.Read(clip.Id, property).Vector };
            }
            else if (LayerChannels.Supports(property))
            {
                var vector = LayerChannels.IsVector(property);
                PropertyValue? fallback = property == LayerChannels.LAYOUT_SIZE && clip.Box is null ? null :
                    vector ? new PropertyValue(LayerChannels.VectorValue(clip, property)) : new PropertyValue(LayerChannels.Value(clip, property));
                var value = properties.Read(clip.Id, property, fallback);
                clip = vector ? LayerChannels.With(clip, property, value.Vector)
                    : LayerChannels.With(clip, property, value.Scalar);
            }
        }
        return clip;
    }
}
