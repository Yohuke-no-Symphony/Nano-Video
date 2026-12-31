using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace NanoVideo.Core.Assets;

/// <summary>Shares stable field keys between asset documents, importer settings and script worker instances.</summary>
public static class DataAssetJson
{
    public static JsonElement Serialize<T>(T data) where T : notnull =>
        JsonSerializer.SerializeToElement(data, data.GetType(), Options());

    public static T Deserialize<T>(JsonElement data) => (T)Deserialize(data, typeof(T));

    public static object Deserialize(JsonElement data, Type type) =>
        data.Deserialize(type, Options()) ?? throw new JsonException(type.FullName);

    // Never keep a static contract table containing types from a collectible project assembly.
    private static JsonSerializerOptions Options()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(UseStableKeys);
        return new()
        {
            TypeInfoResolver = resolver,
            Converters = { new JsonStringEnumConverter() }
        };
    }

    private static void UseStableKeys(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }
        var fields = type.Properties.Select(property => (Property: property, Key:
            (property.AttributeProvider as PropertyInfo)?.GetCustomAttributes(typeof(IDataAssetField), true)
                .OfType<IDataAssetField>().SingleOrDefault()?.Id))
            .Where(pair => pair.Key is not null).ToArray();
        if (fields.Length == 0)
        {
            return;
        }
        type.Properties.Clear();
        foreach (var (property, key) in fields)
        {
            property.Name = key!;
            type.Properties.Add(property);
        }
    }
}
