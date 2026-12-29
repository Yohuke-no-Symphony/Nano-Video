using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal sealed record AssetMetadata(Guid Id, string Kind)
{
    internal static AssetMetadata? Read(string directory, string path)
    {
        var sidecar = path + ".meta";
        AssetDisk.CheckPath(directory, sidecar);
        if (!Path.Exists(sidecar))
        {
            return null;
        }
        var value = JsonFile.Read<AssetMetadata>(sidecar);
        if (value.Id == Guid.Empty || value.Id == AssetFolders.Root || string.IsNullOrWhiteSpace(value.Kind))
        {
            throw Invalid(sidecar);
        }
        return value;
    }

    internal static void Check(string directory, string path, Guid id, string kind)
    {
        if (Read(directory, path) is { } current && (current.Id != id || current.Kind != kind))
        {
            throw Invalid(path);
        }
    }

    internal static void Ensure(string directory, string path, Guid id, string kind)
    {
        if (!Path.Exists(path))
        {
            return;
        }
        Check(directory, path, id, kind);
        if (!File.Exists(path + ".meta"))
        {
            JsonFile.Write(path + ".meta", new AssetMetadata(id, kind), overwrite: false);
        }
    }

    internal static InvalidDataException Invalid(string path) =>
        new($"{LanguageCatalog.Get("ProjectInvalidAssetIndex")} {Path.GetFileName(path)}");
}
