using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed record AssetImportRecord(AssetInfo Asset, string ReferenceKey, Guid[] References, string? SourceHash,
    string? MetadataHash, string? ImporterKey, Dictionary<Guid, Guid> Dependencies, Dictionary<string, string> Artifacts)
{
    private const int VERSION = 1;
    public int Format { get; init; } = VERSION;
    public Guid Generation { get; init; } = Guid.NewGuid();
    public string Checksum { get; init; } = "";

    internal static string Digest<T>(T value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static string Location(string directory, Guid id) =>
        ProjectCache.Resolve(directory, ProjectCache.ASSET_DATABASE, $"{id:N}.json");

    internal static AssetImportRecord? Read(string directory, Guid id)
    {
        try
        {
            var path = Location(directory, id);
            if (File.Exists(path))
            {
                var record = JsonSerializer.Deserialize<AssetImportRecord>(File.ReadAllBytes(path));
                if (record is { Format: VERSION, Asset: not null, References: not null, Dependencies: not null, Artifacts: not null }
                    && record.Asset.Id == id && record.Generation != Guid.Empty &&
                    record.Checksum == Digest(record with { Checksum = "" }))
                {
                    return record;
                }
            }
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            // A cache read must never prevent opening the authored project.
        }
        return null;
    }

    internal Task SaveAsync(string directory, CancellationToken token) =>
        ProjectImports.WriteAtomicAsync(Location(directory, Asset.Id),
            JsonSerializer.SerializeToUtf8Bytes(this with { Checksum = Digest(this) }), token);
}
