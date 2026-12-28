using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static class JsonFile
{
    private static readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static T Read<T>(JsonElement element) =>
        NoteMigration.Upgrade(VectorMigration.Upgrade(element.Deserialize<T>(options) ??
            throw new InvalidDataException(LanguageCatalog.Get("ProjectEmptyFile")), element));

    public static T Read<T>(string path)
    {
        using var file = File.OpenRead(path);
        if (typeof(T) == typeof(TimelineDocument) || typeof(T) == typeof(ProjectDocument))
        {
            using var json = JsonDocument.Parse(file);
            return Read<T>(json.RootElement);
        }
        return NoteMigration.Upgrade(VectorMigration.Upgrade(JsonSerializer.Deserialize<T>(file, options)
            ?? throw new InvalidDataException(LanguageCatalog.Get("ProjectEmptyFile")), default));
    }

    internal static void Write<T>(string path, T value, ProjectUpgrade? upgrade)
    {
        if (upgrade is null)
        {
            Write(path, value);
        }
        else
        {
            upgrade.Replace(path, () => Write(path, value));
        }
    }

    public static void Write<T>(string path, T value, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, value, options);
                file.Flush(true);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
