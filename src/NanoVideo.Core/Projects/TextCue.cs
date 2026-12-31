using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A UTF-16 range with independent start and end times on the untrimmed text source.</summary>
public sealed record TextCue(int Start, int Length, VideoTime StartSeconds, VideoTime EndSeconds)
{
    public int Motion { get; init; }

    [JsonIgnore]
    public int End => Start + Length;
}
