using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Assets;

/// <summary>Preserves field data and presentation even when its declaring assembly is unavailable.</summary>
public sealed record DataAssetDocument(string TypeId, JsonElement Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null)
{
    public static DataAssetDocument From<T>(T data, string typeId, string? icon = null) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        return new(typeId, DataAssetJson.Serialize(data), icon);
    }

    public T Read<T>() where T : class => DataAssetJson.Deserialize<T>(Data);

    public static DataAssetDocument? Parse(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }
        try
        {
            var result = JsonSerializer.Deserialize<DataAssetDocument>(source);
            return result is { Data.ValueKind: JsonValueKind.Object } && !string.IsNullOrWhiteSpace(result.TypeId)
                ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
