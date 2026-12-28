using System.Globalization;
using System.Text.Json;

namespace NanoVideo.Localization;

public static class LanguageCatalog
{
    public static IReadOnlyList<LanguagePack> Packs { get; } = Array.AsReadOnly(
        new[] { "zh-CN", "en-US", "ja-JP" }.Select(Read).ToArray());

    private static volatile LanguagePack current = Packs[0];

    public static string Current => current.LanguageID;

    public static void Use(string languageId)
    {
        current = Packs.FirstOrDefault(pack => pack.LanguageID == languageId) ?? Packs[1];
    }

    public static string Get(string id) => current.Strings.GetValueOrDefault(id)
        ?? Packs[1].Strings.GetValueOrDefault(id) ?? id;

    public static string Format(string id, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(id), arguments);

    // Keep serialized built-in defaults compatible with existing projects across UI languages.
    public static string DefaultText(string id) => Packs[0].Strings[id];

    private static LanguagePack Read(string id)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "i18n", id + ".json");
        using var stream = File.OpenRead(path);
        var pack = JsonSerializer.Deserialize<LanguagePack>(stream);
        return pack is { Strings: not null } && pack.LanguageID == id ? pack :
            throw new InvalidDataException($"Invalid language pack {path}");
    }
}
