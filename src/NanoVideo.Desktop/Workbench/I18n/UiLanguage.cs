using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using NanoVideo.Localization;

namespace NanoVideo.Desktop.Workbench;

internal static class UiLanguage
{
    private static readonly CultureInfo system = CultureInfo.CurrentUICulture;

    public static event Action? Changed;
    public static IReadOnlyList<LanguagePack> Packs => LanguageCatalog.Packs;
    public static string Current => LanguageCatalog.Current;
    public static string Get(string key) => LanguageCatalog.Get(key);
    public static string Format(string key, params object[] values) => LanguageCatalog.Format(key, values);

    public static UiLabel Resource(string key, params object[] arguments) => new(key, arguments);

    public static void Bind(Control control, AvaloniaProperty property, string key, params object[] arguments)
    {
        if (arguments.Length > 0)
        {
            Bind(control, property, () => Format(key, arguments));
            return;
        }
        // Menus and docked panels can be constructed before they have a resource parent.
        control.Bind(property, control.GetResourceObservable("NV." + key, value => value as string ?? Get(key)));
    }

    public static void Bind(Control control, AvaloniaProperty property, Func<string> text)
    {
        // Nested labels can change even when the format string is identical in two languages.
        control.Bind(property, control.GetResourceObservable("NV.CurrentLanguage", _ => text()));
    }

    internal static string Resolve(string? id, CultureInfo culture)
    {
        if (id != "system")
        {
            return Packs.Any(pack => pack.LanguageID == id) ? id! : "en-US";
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
        LanguageCatalog.Use(next);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(next);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
        InstallResources();
        Changed?.Invoke();
    }

    public static void InstallResources()
    {
        if (Avalonia.Application.Current is { } app)
        {
            // A live dictionary invalidates every open view on each write. Publish the pack in one replacement.
            var strings = new ResourceDictionary { ["NV.CurrentLanguage"] = Current };
            foreach (var key in Packs[1].Strings.Keys)
            {
                strings["NV." + key] = Get(key);
                if (key.StartsWith("ToolChromeControl", StringComparison.Ordinal))
                {
                    strings[key] = Get(key);
                    strings[key.Replace("ToolChromeControl", "ToolTabStripItem")] = Get(key);
                    strings[key.Replace("ToolChromeControl", "ToolPinItemControl")] = Get(key);
                }
                else if (key.EndsWith("String", StringComparison.Ordinal) || key.StartsWith("StringText", StringComparison.Ordinal))
                {
                    strings[key] = Get(key);
                }
            }
            var merged = app.Resources.MergedDictionaries;
            var previous = merged.OfType<ResourceDictionary>().FirstOrDefault(item => item.ContainsKey("NV.CurrentLanguage"));
            if (previous is null)
            {
                merged.Add(strings);
            }
            else
            {
                merged[merged.IndexOf(previous)] = strings;
            }
        }
    }
}
