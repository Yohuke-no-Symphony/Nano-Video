using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record ProjectAsset(Guid Id, AssetKind Kind, string Path, VideoTime OffsetSeconds = default)
    : IJsonOnDeserialized, IJsonOnSerializing
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssetOrigin? Origin { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImportProfile? ImportProfile { get; init; }

    public string? Fingerprint { get; init; }
    public string? Alias { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MediaImportSettings? ImportSettings { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }

    [JsonIgnore]
    public string Name => Alias ?? Origin?.Name ?? System.IO.Path.GetFileName(Path);

    void IJsonOnDeserialized.OnDeserialized() => CheckExtensionKeys();
    void IJsonOnSerializing.OnSerializing() => CheckExtensionKeys();

    private void CheckExtensionKeys()
    {
        ImportSettings?.Validate();
        // Retired storage flags must never travel through the extension bag, including in snapshots and packages.
        if (ExtensionData?.Keys.Any(key => key.Equals("Linked", StringComparison.OrdinalIgnoreCase)) == true)
        {
            throw new JsonException(LanguageCatalog.Format("AssetStorageInvalid", Path));
        }
    }
}
