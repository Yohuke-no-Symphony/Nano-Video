using System.Text.RegularExpressions;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ShaderIncludes
{
    private const string TEXT_TIMING = "NanoVideo/TextTiming.hlsli";
    private static readonly Lazy<string> textTiming = new(() =>
    {
        using var stream = typeof(ShaderIncludes).Assembly.GetManifestResourceStream(TEXT_TIMING)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private static bool BuiltIn(Match match) =>
        match.Groups[1].Value == TEXT_TIMING && match.Value.Contains('<');
    private static readonly Regex include = new("""(?m)^[ \t]*#[ \t]*include[ \t]+["<]([^">\r\n]+)[">][ \t]*""");

    private static string Resolve(string path, string relative)
    {
        var names = path.Replace('\\', '/').Split('/').SkipLast(1).ToList();
        foreach (var part in relative.Replace('\\', '/').Split('/'))
        {
            if (part == ".." && names.Count > 1)
            {
                names.RemoveAt(names.Count - 1);
            }
            else if (part != ".")
            {
                names.Add(part);
            }
        }
        return string.Join('/', names);
    }

    public static IEnumerable<string> Paths(string path, string source) =>
        include.Matches(source).Where(m => !BuiltIn(m)).Select(m => Resolve(path, m.Groups[1].Value));

    public static ProjectDocument Relocate(ProjectDocument previous, ProjectDocument current,
        IReadOnlyDictionary<Guid, Guid>? copies = null)
    {
        current = EditorViews.Relocate(previous, current, copies);
        var owners = copies?.ToDictionary(pair => pair.Value, pair => pair.Key);
        var paths = current.Resources.Where(item => item.Extension == ".hlsli").ToDictionary(item => item.Id, item => item.Path);
        var includes = previous.Resources.Where(item => item.Extension == ".hlsli")
            .ToDictionary(item => item.Path, item => copies?.GetValueOrDefault(item.Id, item.Id) ?? item.Id);
        if (includes.Count == 0)
        {
            return current;
        }

        string Rewrite(string source, string? oldPath, string? newPath)
        {
            if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath))
            {
                return source;
            }
            return include.Replace(source, match =>
            {
                var group = match.Groups[1];
                if (BuiltIn(match) || !includes.TryGetValue(Resolve(oldPath, group.Value), out var id) ||
                    !paths.TryGetValue(id, out var target) || Resolve(newPath, group.Value) == target)
                {
                    return match.Value;
                }
                var relative = Path.GetRelativePath(Path.GetDirectoryName(newPath)!, target).Replace('\\', '/');
                var start = group.Index - match.Index;
                return match.Value[..start] + relative + match.Value[(start + group.Length)..];
            });
        }

        var resources = current.Resources.Select(item =>
        {
            if (item.Extension != ".hlsli" || item.Missing)
            {
                return item;
            }
            var sourceId = owners?.GetValueOrDefault(item.Id) ?? item.Id;
            var old = previous.Resources.FirstOrDefault(value => value.Id == sourceId);
            var source = Rewrite(item.Source, old?.Path, item.Path);
            return source == item.Source ? item : item with { Source = source };
        }).ToArray();
        var scripts = current.Scripts.Select(item =>
        {
            if (item.Kind != "Shader" || item.Missing)
            {
                return item;
            }
            var sourceId = owners?.GetValueOrDefault(item.Id) ?? item.Id;
            var old = previous.Scripts.FirstOrDefault(value => value.Id == sourceId);
            var source = Rewrite(item.Source, old?.Path, item.Path);
            return source == item.Source ? item : item with { Source = source };
        }).ToArray();
        return ScriptAssets.Normalize(current with { Resources = resources, Scripts = scripts });
    }

    public static string Expand(ProjectResource[] resources, string path, string source)
    {
        HashSet<string> stack = [];
        string Visit(string file, string text)
        {
            if (!stack.Add(file))
            {
                throw new InvalidDataException($"#include cycle: {file}");
            }
            var result = include.Replace(text, match =>
            {
                var line = text.AsSpan(0, match.Index).Count('\n') + 2;
                if (BuiltIn(match))
                {
                    return $"#line 1 \"{TEXT_TIMING}\"\n{textTiming.Value}\n#line {line} \"{file}\"";
                }
                var name = Resolve(file, match.Groups[1].Value);
                var item = resources.FirstOrDefault(r => !r.Missing && r.Extension == ".hlsli" && r.Path == name)
                    ?? throw new InvalidDataException($"#include: {name}");
                return $"#line 1 \"{name}\"\n{Visit(name, item.Source)}\n#line {line} \"{file}\"";
            });
            stack.Remove(file);
            return result;
        }
        return Visit(path, source);
    }
}
