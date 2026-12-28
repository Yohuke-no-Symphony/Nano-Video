using NanoVideo.Localization;

namespace NanoVideo.Rendering.Effects;

public static class InstrumentGroups
{
    private static readonly string[] marchIds =
    [
        "InstrumentTrumpet", "InstrumentHorn", "InstrumentTrombone", "InstrumentTuba", "InstrumentDrumSection", "InstrumentFlute"
    ];
    private static readonly string[] suiteIds =
    [
        "InstrumentPercussion", "InstrumentWoodwinds", "InstrumentStrings", "InstrumentAccordion",
        "InstrumentHarpCelesta", "InstrumentBrass"
    ];
    private static readonly string[] percussion = Aliases("InstrumentPercussionAliases");
    private static readonly string[] snare = Aliases("InstrumentSnareAliases");
    private static readonly string[] bassDrum = Aliases("InstrumentBassDrumAliases");
    private static readonly string[] woodwinds = Aliases("InstrumentWoodwindAliases");
    private static readonly string[] horn = Aliases("InstrumentHornAliases");
    private static readonly string[] trombone = Aliases("InstrumentTrombone");
    private static readonly string[] tuba = Aliases("InstrumentTubaAliases");
    private static readonly string[] accordion = Aliases("InstrumentAccordionAliases");
    private static readonly string[] harp = Aliases("InstrumentHarpAliases");
    private static readonly string[] brass = Aliases("InstrumentBrassAliases");

    public static IReadOnlyList<string> MarchNames => Array.AsReadOnly(Array.ConvertAll(marchIds, LanguageCatalog.Get));
    public static IReadOnlyList<string> SuiteNames => Array.AsReadOnly(Array.ConvertAll(suiteIds, LanguageCatalog.Get));

    // Rendered captions and input recognition must not change with the editor language.
    internal static string MarchCaption(int group) => LanguageCatalog.DefaultText(marchIds[group]);

    private static string[] Aliases(string id) => LanguageCatalog.Packs
        .Where(pack => pack.LanguageID is "zh-CN" or "en-US")
        .SelectMany(pack => pack.Strings[id].Split('|', StringSplitOptions.RemoveEmptyEntries)).ToArray();

    public static int[] March(string[] tracks, int[]? groups = null) => Map(tracks, groups, MarchGroup);

    public static int[] Suite(string[] tracks, int[]? groups = null) => Map(tracks, groups, SuiteGroup);

    private static int[] Map(string[] tracks, int[]? groups, Func<string, int> classify)
    {
        var result = new int[tracks.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = groups != null && i < groups.Length && groups[i] is >= 0 and < 6
                ? groups[i]
                : classify(tracks[i]);
        }
        return result;
    }

    private static bool Contains(string track, ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (track.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsPercussion(string name) => Contains(name, percussion);

    internal static bool IsSnare(string name) => Contains(name, snare);

    internal static bool IsBassDrum(string name) => Contains(name, bassDrum);

    private static bool IsWoodwind(string name) => Contains(name, woodwinds);

    private static int MarchGroup(string name)
    {
        if (IsPercussion(name))
        {
            return 4;
        }
        if (IsWoodwind(name))
        {
            return 5;
        }
        if (Contains(name, horn))
        {
            return 1;
        }
        if (Contains(name, trombone))
        {
            return 2;
        }
        return Contains(name, tuba) ? 3 : 0;
    }

    private static int SuiteGroup(string name)
    {
        if (IsPercussion(name))
        {
            return 0;
        }
        if (IsWoodwind(name))
        {
            return 1;
        }
        if (Contains(name, accordion))
        {
            return 3;
        }
        if (Contains(name, harp))
        {
            return 4;
        }
        return Contains(name, brass) ? 5 : 2;
    }
}
