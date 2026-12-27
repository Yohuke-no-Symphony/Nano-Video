namespace VisualMusic.Rendering.Effects;

public static class InstrumentGroups
{
    public static IReadOnlyList<string> MarchNames { get; } =
        Array.AsReadOnly<string>(["小号", "圆号", "长号", "大号", "打击组", "长笛"]);

    public static IReadOnlyList<string> SuiteNames { get; } =
        Array.AsReadOnly<string>(["打击乐", "木管", "弦乐", "手风琴", "竖琴与钢片琴", "铜管"]);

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

    private static bool Contains(string track, params ReadOnlySpan<string> names)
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

    private static bool IsPercussion(string name) => Contains(name,
        "drum", "snare", "percussion", "timpani", "cymbal", "bells", "xylophone", "gong", "鼓", "镲", "钹", "打击", "木琴", "管钟", "锣");

    internal static bool IsSnare(string name) => Contains(name, "snare", "军鼓", "小鼓");

    internal static bool IsBassDrum(string name) => Contains(name, "bass drum", "kick", "大鼓", "低音鼓");

    private static bool IsWoodwind(string name) => Contains(name,
        "flute", "piccolo", "oboe", "clarinet", "bassoon", "english horn", "sax", "木管", "笛", "簧管", "巴松", "英国管", "萨克斯");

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
        if (Contains(name, "horn", "圆号", "法国号"))
        {
            return 1;
        }
        if (Contains(name, "trombone", "长号"))
        {
            return 2;
        }
        return Contains(name, "tuba", "大号", "低音号") ? 3 : 0;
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
        if (Contains(name, "accordion", "bayan", "手风琴", "巴扬"))
        {
            return 3;
        }
        if (Contains(name, "harp", "celesta", "竖琴", "钢片琴"))
        {
            return 4;
        }
        return Contains(name, "horn", "trumpet", "trombone", "tuba", "brass", "铜管", "号") ? 5 : 2;
    }
}
