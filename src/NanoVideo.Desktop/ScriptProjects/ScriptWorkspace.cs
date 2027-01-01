using System.Text;
using System.Xml.Linq;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

/// <summary>Creates a standalone script workspace and reads edits without executing user code.</summary>
public static partial class ScriptWorkspace
{
    // Export in-memory snippets independently. Saved projects reference source files directly under Assets.
    private static bool Legacy(ProjectFile file) => file.Document.Scripts.All(s => s.Path is null) &&
        file.Document.Scripts.Any(s => s.Kind != "Shader" && !ScriptAsset.IsFullSource(s.Source));

    public static string ProjectPath(ProjectFile file)
    {
        var path = Path.GetFullPath(file.Path);
        if (!Legacy(file))
        {
            return Path.ChangeExtension(path, ".csproj");
        }
        var suffix = WorkspaceFile.Hash(Path.GetFileName(path))[..16];
        return Path.Combine(Path.GetDirectoryName(path)!, $"Scripts-{suffix}", "NanoVideo.Scripts.csproj");
    }

    public static string SolutionPath(ProjectFile file) => Path.ChangeExtension(ProjectPath(file), ".sln");

    public static string SourceFile(ProjectFile file, Guid id)
    {
        if (file.Document.Resources.FirstOrDefault(r => r.Id == id && r.Origin is null && !PluginLibraries.IsPlugin(r)) is { } include)
        {
            return AssetDisk.Resolve(file.DirectoryPath, include.Path);
        }
        var script = file.Document.Scripts.Single(item => item.Id == id);
        if (script.Path is not null)
        {
            return ScriptFiles.Resolve(file, script.Path);
        }
        if (!Legacy(file))
        {
            var directory = AssetFolders.RelativePath(file.Document, AssetFolders.FolderOf(file.Document, script));
            return ScriptFiles.Resolve(file, $"{directory}/{script.Label}{ScriptSource.Extension(script.Kind)}");
        }
        return Path.Combine(Path.GetDirectoryName(ProjectPath(file))!, Name(script));
    }

    /// <summary>Keep an explicit export entry point for command-line use and existing snippets.</summary>
    public static string Export(ProjectFile file)
    {
        return Legacy(file) ? WriteProject(file, false) : UpdateProject(ScriptFiles.Save(file));
    }

    internal static string UpdateProject(ProjectFile file, ExternalToolsSettings? tools = null) => WriteProject(file, true, tools: tools);

    internal static void Regenerate(ProjectFile file, ExternalToolsSettings? tools = null)
    {
        foreach (var path in new[] { ProjectPath(file), SolutionPath(file) })
        {
            WorkspaceFile.RejectLink(path);
            if (File.Exists(path))
            {
                File.Copy(path, path + $".{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak");
            }
        }
        WriteProject(file, true, true, tools);
    }

    private static string WriteProject(ProjectFile file, bool direct, bool regenerate = false, ExternalToolsSettings? tools = null)
    {
        tools ??= new();
        if (!ScriptLanguage.IsValidNamespace(file.Document.ScriptNamespace))
        {
            throw new InvalidDataException(UiLanguage.Get("ScriptInvalidNamespace"));
        }
        var project = ProjectPath(file);
        var sync = new WorkspaceSync(project, direct, regenerate);
        foreach (var assembly in ScriptLanguage.ReferenceAssemblies)
        {
            sync.AddReference(assembly);
        }
        if (direct && (file.Document.Resources.Any(ScriptAssemblyPlan.IsInput) ||
            file.Document.Scripts.Any(AvaloniaScript.IsTool)))
        {
            return WriteAssemblies(file, project, sync, tools);
        }
        var links = direct ? null : new ScriptLinks(file.Document);
        var items = new XElement("ItemGroup");
        foreach (var script in file.Document.Scripts.OrderBy(item => item.Id))
        {
            var tag = script.Kind == "Shader" ? "None" : "Compile";
            if (links is null)
            {
                if (script.Missing || script.Path is null || script.Kind == "Shader" && !tools.IncludeShaders)
                {
                    continue;
                }
                _ = ScriptFiles.Resolve(file, script.Path);
                items.Add(new XElement(tag, new XAttribute("Include", EscapePath(script.Path))));
                continue;
            }
            var name = Name(script);
            items.Add(new XElement(tag, new XAttribute("Include", name), new XAttribute("Link", links.PathFor(script))));
            sync.AddSource(name, script);
        }
        foreach (var fileItem in file.Document.Resources.Where(r => !r.Missing && r.Origin is null && tools.Include(r)).OrderBy(r => r.Id))
        {
            items.Add(new XElement("None", new XAttribute("Include", EscapePath(fileItem.Path))));
        }
        sync.AddProject(Path.GetFileName(project), ProjectXml(file.Document, ScriptAssemblyPlan.DEFAULT_NAME, items, sync));
        var solutionName = Path.GetFileNameWithoutExtension(project);
        var projectId = new Guid(Convert.FromHexString(WorkspaceFile.Hash(solutionName)[..32])).ToString("B").ToUpperInvariant();
        sync.AddSolution($$"""
            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 17
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "{{solutionName}}", "{{Path.GetFileName(project)}}", "{{projectId}}"
            EndProject
            Global
                GlobalSection(SolutionConfigurationPlatforms) = preSolution
                    Debug|Any CPU = Debug|Any CPU
                    Release|Any CPU = Release|Any CPU
                EndGlobalSection
                GlobalSection(ProjectConfigurationPlatforms) = postSolution
                    {{projectId}}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
                    {{projectId}}.Debug|Any CPU.Build.0 = Debug|Any CPU
                    {{projectId}}.Release|Any CPU.ActiveCfg = Release|Any CPU
                    {{projectId}}.Release|Any CPU.Build.0 = Release|Any CPU
                EndGlobalSection
            EndGlobal
            """);
        sync.Commit();
        return project;
    }

    // EditorTemplate interprets the markup. Only IDEs need CLR types for its tags and properties.
    private static IEnumerable<XElement> MarkupReferences(ProjectDocument document, WorkspaceSync sync)
    {
        if (!document.Resources.Any(resource => !resource.Missing && resource.Extension == ".axaml"))
        {
            yield break;
        }
        static XElement Reference(string name) => new("Reference", new XAttribute("Include", name),
            new XAttribute("HintPath", WorkspaceSync.ReferencePath(name)), new XAttribute("Private", "false"),
            new XAttribute("Condition", "'$(DesignTimeBuild)' == 'true'"));

        const string MARKUP = "nv-editor-markup";
        using var resource = typeof(ScriptWorkspace).Assembly.GetManifestResourceStream(MARKUP + ".dll")
            ?? throw new FileNotFoundException(MARKUP + ".dll");
        using var image = new MemoryStream();
        resource.CopyTo(image);
        sync.AddReference(MARKUP, image.ToArray());
        yield return Reference(MARKUP);
        foreach (var assembly in new[]
        {
            typeof(Avalonia.AvaloniaObject).Assembly,
            typeof(Avalonia.Data.Binding).Assembly, typeof(Avalonia.Markup.Xaml.Styling.StyleInclude).Assembly
        })
        {
            sync.AddReference(assembly);
            yield return Reference(assembly.GetName().Name!);
        }
    }

    /// <summary>Read external changes only. The caller applies the result and then exports to establish the next sync baseline.</summary>
    public static ScriptAsset[] ReadChanges(ProjectFile file)
    {
        if (!Legacy(file))
        {
            var next = ScriptFiles.Refresh(file);
            var result = ScriptVersion.Compile(next.Document.Scripts, resources: next.Document.Resources, graphs: next.Document.Graphs, projectDirectory: next.DirectoryPath);
            if (!result.Success)
            {
                throw new InvalidDataException(string.Join(Environment.NewLine, result.Errors
                    .Where(error => error.IsError)
                    .Select(error => $"{error.FilePath}({error.Line},{error.Column}): {error.Id} {error.Message}")));
            }
            return result.Scripts.Where(item => !file.Document.Scripts.Any(s => s.Id == item.Id &&
                s.Path == item.Path && s.Source == item.Source && s.Missing == item.Missing)).ToArray();
        }
        var sync = new WorkspaceSync(ProjectPath(file));
        var changes = new List<ScriptAsset>();
        foreach (var script in file.Document.Scripts)
        {
            if (sync.ReadChange(Name(script), script) is { } change)
            {
                changes.Add(change);
            }
        }
        return changes.ToArray();
    }

    public static string ExportScript(ScriptAsset script, string path, bool overwrite = false)
    {
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ScriptSource.Extension(script.Kind), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(UiLanguage.Format("ScriptChooseExtension", ScriptSource.Extension(script.Kind)), nameof(path));
        }
        var previous = WorkspaceFile.Read(full);
        if (previous is not null && !overwrite)
        {
            throw new IOException(UiLanguage.Format("ScriptFileExists", full));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var data = Encoding.UTF8.GetBytes(ScriptSource.Encode(script));
        new WorkspaceFile(full, data, previous is null ? null : WorkspaceFile.Hash(previous)).Commit();
        return full;
    }

    public static ScriptAsset ImportScript(string path, string? kind = null)
    {
        var full = Path.GetFullPath(path);
        var data = WorkspaceFile.Read(full) ?? throw new FileNotFoundException(UiLanguage.Get("MissingSource"), full);
        return ScriptSource.Decode(full, WorkspaceFile.Decode(data), kind);
    }

    private static string Name(ScriptAsset script) => $"{script.Kind}_{script.Id:N}{ScriptSource.Extension(script.Kind)}";
}
