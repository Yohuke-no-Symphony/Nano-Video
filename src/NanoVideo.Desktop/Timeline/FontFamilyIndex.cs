using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace NanoVideo.Desktop.Timeline;

internal sealed class FontFamilyIndex
{
    private const uint NAME_TAG = 0x6E616D65;
    private readonly Task<Dictionary<string, string[]>> aliases;
    internal string[] Names { get; }

    public FontFamilyIndex()
    {
        Names = SKFontManager.Default.FontFamilies.Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        aliases = Task.Run(ReadAliases);
    }

    internal bool Matches(string? query, string? family)
    {
        if (string.IsNullOrEmpty(query))
        {
            return true;
        }
        if (family is null)
        {
            return false;
        }
        return family.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            aliases.IsCompletedSuccessfully && aliases.Result.TryGetValue(family, out var names) &&
            names.Any(name => name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
    }

    private Dictionary<string, string[]> ReadAliases()
    {
        Dictionary<string, string[]> result = [];
        foreach (var family in Names)
        {
            using var face = SKFontManager.Default.MatchFamily(family);
            if (face is not null && face.TryGetTableData(NAME_TAG, out var data))
            {
                result[family] = Decode(data);
            }
        }
        return result;
    }

    internal static string[] Decode(byte[] table)
    {
        int Read(int i) => BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(i));
        if (table.Length < 6 || Read(0) > 1)
        {
            return [];
        }
        var end = 6 + 12 * Read(2);
        var strings = Read(4);
        if (strings < end || strings > table.Length)
        {
            return [];
        }
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        for (var i = 6; i < end; i += 12)
        {
            var platform = Read(i);
            if (Read(i + 6) is not (1 or 16 or 21) ||
                !(platform == 0 || platform == 3 && Read(i + 2) is 0 or 1 or 10))
            {
                continue;
            }
            var length = Read(i + 8);
            var start = strings + Read(i + 10);
            if (length > 0 && length % 2 == 0 && start + length <= table.Length)
            {
                names.Add(Encoding.BigEndianUnicode.GetString(table, start, length).Trim());
            }
        }
        return [.. names];
    }
}
