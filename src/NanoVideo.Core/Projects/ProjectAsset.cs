using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record ProjectAsset(Guid Id, AssetKind Kind, string Path, double OffsetSeconds = 0)
    : IJsonOnDeserialized, IJsonOnSerializing
{
    public string? Fingerprint { get; init; }
    public string? Alias { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }

    [JsonIgnore]
    public string Name => Alias ?? System.IO.Path.GetFileName(Path);

    void IJsonOnDeserialized.OnDeserialized() => CheckExtensionKeys();
    void IJsonOnSerializing.OnSerializing() => CheckExtensionKeys();

    private void CheckExtensionKeys()
    {
        // Retired storage flags must never travel through the extension bag, including in snapshots and packages.
        if (ExtensionData?.Keys.Any(key => key.Equals("Linked", StringComparison.OrdinalIgnoreCase)) == true)
        {
            throw new JsonException(LanguageCatalog.Format("AssetStorageInvalid", Path));
        }
    }
}
