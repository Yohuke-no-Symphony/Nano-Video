using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed class ScriptLinks(ProjectDocument document)
{
    private readonly Dictionary<Guid, AssetFolder> folders = document.Folders.ToDictionary(item => item.Id);
    private readonly HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);

    internal string PathFor(ScriptAsset script)
    {
        var names = new Stack<string>();
        var current = AssetFolders.FolderOf(document, script);
        while (current != AssetFolders.ScriptRoot)
        {
            if (names.Count >= folders.Count || !folders.TryGetValue(current, out var folder) ||
                folder.ParentId is not { } parent)
            {
                throw new InvalidDataException(UiLanguage.Format("ScriptInvalidFolder", script.Label));
            }
            names.Push(SafeName(folder.Name));
            current = parent;
        }
        var prefix = string.Join("/", names.Append(SafeName(script.Label)));
        var extension = ScriptSource.Extension(script.Kind);
        var link = prefix + extension;
        for (var index = 2; !used.Add(link); index++)
        {
            link = $"{prefix} ({index}){extension}";
        }
        return link;
    }

    private static string SafeName(string name)
    {
        // Link 是 MSBuild 表达式，不能只转义 XML。路径分隔符与属性、项、元数据展开符都不进入工程文件。
        var label = new string(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-' or '#' or '.'
            ? c : '_').ToArray()).Trim(' ', '.');
        return label.Length == 0 ? "Script" : label;
    }
}
