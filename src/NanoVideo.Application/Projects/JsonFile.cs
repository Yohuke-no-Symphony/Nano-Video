using System.Text.Json;
using System.Text.Json.Serialization;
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
        element.Deserialize<T>(options) ?? throw new InvalidDataException(LanguageCatalog.Get("ProjectEmptyFile"));

    public static T Read<T>(string path)
    {
        using var file = File.OpenRead(path);
        return Read<T>(file);
    }

    internal static T Read<T>(Stream file)
    {
        return JsonSerializer.Deserialize<T>(file, options)
            ?? throw new InvalidDataException(LanguageCatalog.Get("ProjectEmptyFile"));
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
