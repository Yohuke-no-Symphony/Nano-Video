using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Frames;

namespace NanoVideo.Scripting;

// Script worker responses only. Omit repeated property names, empty styles and empty strings from large particle batches.
internal sealed class DrawCommandConverter : JsonConverter<DrawCommand>
{
    public override void Write(Utf8JsonWriter writer, DrawCommand value, JsonSerializerOptions options)
    {
        if (value.Content != "" || value.Material is not null || value.TextStyleId is not null || value.Gradient is not null)
        {
            JsonSerializer.Serialize(writer, value);
            return;
        }
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Width);
        writer.WriteNumberValue(value.Height);
        writer.WriteNumberValue(value.Color);
        writer.WriteNumberValue((int)value.Shape);
        writer.WriteNumberValue(value.StrokeWidth);
        writer.WriteNumberValue(value.Rotation);
        writer.WriteNumberValue(value.Radius);
        writer.WriteBooleanValue(value.Additive);
        writer.WriteEndArray();
    }

    public override DrawCommand Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return JsonSerializer.Deserialize<DrawCommand>(ref reader) ?? throw new JsonException();
        }
        var x = Number(ref reader);
        var y = Number(ref reader);
        var width = Number(ref reader);
        var height = Number(ref reader);
        var color = reader.Read() ? reader.GetUInt32() : throw new JsonException();
        var shape = reader.Read() ? (ShapeKind)reader.GetInt32() : throw new JsonException();
        var command = new DrawCommand(x, y, width, height, color)
        {
            Shape = shape,
            StrokeWidth = Number(ref reader),
            Rotation = Number(ref reader),
            Radius = Number(ref reader),
            Additive = reader.Read() ? reader.GetBoolean() : throw new JsonException()
        };
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException();
        }
        return command;
    }

    private static float Number(ref Utf8JsonReader reader) => reader.Read() ? reader.GetSingle() : throw new JsonException();
}
