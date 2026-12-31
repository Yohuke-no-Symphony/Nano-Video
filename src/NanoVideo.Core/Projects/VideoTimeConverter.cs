using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

// The project, variant merger, data assets and worker use different serializer options.
internal sealed class VideoTimeConverter : JsonConverter<VideoTime>
{
    public override VideoTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out var seconds) || !double.IsFinite(seconds))
        {
            throw new JsonException(nameof(VideoTime));
        }
        return VideoTime.FromSeconds(seconds);
    }

    public override void Write(Utf8JsonWriter writer, VideoTime value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.TotalSeconds);
}
