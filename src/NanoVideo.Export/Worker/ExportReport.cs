using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

public sealed record ExportReport(int Width, int Height, long FrameCount, VideoTime DurationSeconds, bool HasAudio,
    string Codec, long? FrameIndex = null, Core.Projects.FrameRate? FrameRate = null,
    VideoContainer Container = VideoContainer.Mp4, bool Alpha = false)
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal JsonObject? Timings { get; init; }
}
