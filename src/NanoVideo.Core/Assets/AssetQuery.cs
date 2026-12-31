using System.Text;

namespace NanoVideo.Core.Assets;

/// <summary>Query syntax shared by project lists and scripts. Positive type filters form a union and all other conditions must match.</summary>
public sealed class AssetQuery
{
    private readonly List<string> names = [];
    private readonly List<string> types = [];
    private readonly List<(string Key, string Value, bool Exclude)> modifiers = [];

    public AssetQuery(string filter)
    {
        foreach (var token in Tokens(filter))
        {
            var exclude = token.StartsWith('-') && token.Length > 1;
            var value = exclude ? token[1..] : token;
            var colon = value.IndexOf(':');
            var key = colon > 0 ? value[..colon].ToLowerInvariant() : "";
            if (key is "t" or "ext" or "path" or "guid" or "ref")
            {
                value = value[(colon + 1)..];
            }
            else
            {
                key = "";
            }
            if (!exclude && key == "t")
            {
                types.Add(value);
            }
            else if (!exclude && key.Length == 0)
            {
                names.Add(value);
            }
            else
            {
                modifiers.Add((key, value, exclude));
            }
        }
    }

    public bool Matches(AssetInfo item, bool ancestorMatches = false, Func<Guid, bool>? references = null)
    {
        if ((!ancestorMatches && !MatchesName(item)) || types.Count > 0 && !types.Any(type => Is(item, type)))
        {
            return false;
        }
        foreach (var (key, value, exclude) in modifiers)
        {
            var match = key switch
            {
                "t" => Is(item, value),
                "ext" => Equal(item.Extension.TrimStart('.'), value.TrimStart('.')),
                "path" => (item.Path ?? item.Folder).Contains(value, StringComparison.OrdinalIgnoreCase),
                "guid" => Guid.TryParse(value, out var id) && id == item.Id,
                "ref" => Guid.TryParse(value, out var id) && references?.Invoke(id) == true,
                _ => Name(item, value)
            };
            if (match == exclude)
            {
                return false;
            }
        }
        return true;
    }

    public bool MatchesName(AssetInfo item) => names.All(term => Name(item, term));

    private static bool Equal(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static bool Is(AssetInfo item, string type) => type.Length > 0 &&
        (Equal(item.Type.ToString(), type) || Equal(item.Extension.TrimStart('.'), type) ||
         Equal(item.GraphKind?.ToString(), type) || Equal(item.DataType, type) ||
         item.DataType is { } dataType && Equal(dataType[(dataType.LastIndexOf('.') + 1)..], type) ||
         type.ToLowerInvariant() switch
         {
             "media" => item.Type is AssetType.Audio or AssetType.Video or AssetType.Image or AssetType.Midi,
             "missing" => item.Missing || item.MissingReference,
             "include" => item.Type == AssetType.ShaderInclude,
             "file" or "resource" => item.Type is AssetType.Resource or AssetType.TextAsset or AssetType.DataAsset,
             "dataasset" => item.DataType is not null,
             "subasset" => item.ParentAssetId is not null,
             "object" => true,
             _ => Equal(item.DataType, type)
         });

    private static bool Name(AssetInfo item, string term)
    {
        if (item.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (item.Type == AssetType.Folder)
        {
            return false;
        }
        // A new timeline or graph has a file type before Save assigns its first path.
        var file = item.Path is { Length: > 0 } path ? Path.GetFileName(path) :
            item.Name.EndsWith(item.Extension, StringComparison.OrdinalIgnoreCase) ? item.Name : item.Name + item.Extension;
        return file.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Tokens(string filter)
    {
        var token = new StringBuilder();
        var quoted = false;
        foreach (var ch in filter)
        {
            if (ch == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && char.IsWhiteSpace(ch))
            {
                if (token.Length != 0)
                {
                    yield return token.ToString();
                    token.Clear();
                }
            }
            else
            {
                token.Append(ch);
            }
        }
        if (token.Length != 0)
        {
            yield return token.ToString();
        }
    }
}
