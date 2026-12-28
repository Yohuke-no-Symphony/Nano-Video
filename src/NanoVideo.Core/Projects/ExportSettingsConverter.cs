using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

internal sealed class ExportSettingsConverter : JsonConverter<ExportSettings>
{
    public override ExportSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var json = document.RootElement;
        if (json.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException(LanguageCatalog.Get("ExportInvalidSettings"));
        }
        var fallback = json.TryGetProperty("PreferHardware", out var legacy) && legacy.ValueKind == JsonValueKind.False
            ? HardwareMode.Cpu : HardwareMode.Auto;
        return new(json.TryGetProperty(nameof(ExportSettings.Hevc), out var codec) && codec.GetBoolean(),
            ReadMode(nameof(ExportSettings.EncodeMode), fallback),
            !json.TryGetProperty(nameof(ExportSettings.CopyCompatibleAudio), out var copy) || copy.GetBoolean(),
            ReadMode(nameof(ExportSettings.DecodeMode), HardwareMode.Auto));

        HardwareMode ReadMode(string name, HardwareMode defaultMode)
        {
            if (!json.TryGetProperty(name, out var mode))
            {
                return defaultMode;
            }
            var result = mode.Deserialize<HardwareMode>(options);
            return Enum.IsDefined(result) ? result
                : throw new JsonException(LanguageCatalog.Format("ExportInvalidHardwareMode", mode));
        }
    }

    public override void Write(Utf8JsonWriter writer, ExportSettings value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteBoolean(nameof(value.Hevc), value.Hevc);
        writer.WritePropertyName(nameof(value.EncodeMode));
        JsonSerializer.Serialize(writer, value.EncodeMode, options);
        writer.WritePropertyName(nameof(value.DecodeMode));
        JsonSerializer.Serialize(writer, value.DecodeMode, options);
        writer.WriteBoolean(nameof(value.CopyCompatibleAudio), value.CopyCompatibleAudio);
        writer.WriteEndObject();
    }
}
