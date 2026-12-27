using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;

namespace VisualMusic.Desktop.Workbench;

internal static class UiLanguage
{
    private static readonly CultureInfo system = CultureInfo.CurrentUICulture;
    private static readonly LanguagePack[] packs = new[] { "zh-CN", "en-US", "ja-JP" }.Select(Read).ToArray();
    private static readonly Dictionary<string, string> ids = packs[0].Strings
        .GroupBy(pair => pair.Value).ToDictionary(g => g.Key, g => g.First().Key);
    private static LanguagePack current = packs[0];

    public static event Action? Changed;
    public static IReadOnlyList<LanguagePack> Packs => packs;
    public static string Current => current.LanguageID;
    public static string Id(string text) => ids.GetValueOrDefault(text, text);
    public static string Get(string key) => current.Strings.GetValueOrDefault(key)
        ?? packs[1].Strings.GetValueOrDefault(key) ?? key;
    public static string Translate(string text) => ids.TryGetValue(text, out var key) ? Get(key) : text;
    public static bool HasLabel(string text) => ids.ContainsKey(text);
    public static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), values);

    internal static string Resolve(string? id, CultureInfo culture)
    {
        if (id != "system")
        {
            return packs.Any(pack => pack.LanguageID == id) ? id! : "en-US";
        }
        return culture.TwoLetterISOLanguageName switch
        {
            "ja" => "ja-JP",
            "zh" => "zh-CN",
            _ => "en-US"
        };
    }

    public static void Use(string? id, bool initialize = false)
    {
        var next = Resolve(id, system);
        if (!initialize && next == Current)
        {
            return;
        }
        current = packs.Single(pack => pack.LanguageID == next);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(next);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
        InstallResources();
        Changed?.Invoke();
    }

    public static void InstallResources()
    {
        if (Avalonia.Application.Current is { } app)
        {
            foreach (var key in packs[1].Strings.Keys)
            {
                app.Resources["VM." + key] = Get(key);
                if (key.StartsWith("ToolChromeControl", StringComparison.Ordinal))
                {
                    app.Resources[key] = Get(key);
                    app.Resources[key.Replace("ToolChromeControl", "ToolTabStripItem")] = Get(key);
                    app.Resources[key.Replace("ToolChromeControl", "ToolPinItemControl")] = Get(key);
                }
                else if (key.EndsWith("String", StringComparison.Ordinal) || key.StartsWith("StringText", StringComparison.Ordinal))
                {
                    app.Resources[key] = Get(key);
                }
            }
        }
    }

    private static LanguagePack Read(string id)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "i18n", id + ".json");
        using var stream = File.OpenRead(path);
        var pack = JsonSerializer.Deserialize<LanguagePack>(stream);
        return pack is { Strings: not null } && pack.LanguageID == id ? pack :
            throw new InvalidDataException($"Invalid language pack {path}");
    }
}
