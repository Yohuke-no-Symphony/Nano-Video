using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record TimelineSample(double Seconds, TrackSample[] Tracks, ChapterSample? Chapter)
{
    public PropertyFrame? Properties { get; init; }

    public Clip Layer(Clip source, double localSeconds)
    {
        var clip = LayerChannels.At(source, localSeconds);
        if (Properties is null || clip.Drivers.Count == 0 && clip.Bakes.Count == 0)
        {
            return clip;
        }
        var names = clip.Bakes.Count == 0 ? clip.Drivers.Keys : clip.Drivers.Keys.Union(clip.Bakes.Keys);
        foreach (var property in names)
        {
            if (property == nameof(Clip.Focus))
            {
                clip = clip with { Focus = Properties.Read(clip.Id, property).Vector };
            }
            else if (LayerChannels.Supports(property))
            {
                var vector = property is "ShadowOffset" or "MaskOffset";
                PropertyValue fallback = vector ? new(LayerChannels.VectorValue(clip, property)) :
                    new(LayerChannels.Value(clip, property));
                var value = Properties.Read(clip.Id, property, fallback);
                clip = vector ? LayerChannels.With(clip, property, value.Vector)
                    : LayerChannels.With(clip, property, value.Scalar);
            }
        }
        return clip;
    }
}
