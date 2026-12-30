using System.Text;
using System.Security;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

/// <summary>为工程创建可独立构建的脚本工作区，读取修改时不执行用户代码。</summary>
public static class ScriptWorkspace
{
    // 无文件的代码片段可以独立导出，已保存工程直接引用 Assets 内的源文件。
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
        if (file.Document.Resources.FirstOrDefault(r => r.Id == id && r.Extension == ".hlsli") is { } include)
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

    /// <summary>为命令行和旧式片段保留显式导出入口。</summary>
    public static string Export(ProjectFile file)
    {
        return Legacy(file) ? WriteProject(file, false) : UpdateProject(ScriptFiles.Save(file));
    }

    internal static string UpdateProject(ProjectFile file) => WriteProject(file, true);

    internal static void Regenerate(ProjectFile file)
    {
        foreach (var path in new[] { ProjectPath(file), SolutionPath(file) })
        {
            WorkspaceFile.RejectLink(path);
            if (File.Exists(path))
            {
                File.Copy(path, path + $".{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak");
            }
        }
        WriteProject(file, true, true);
    }

    private static string WriteProject(ProjectFile file, bool direct, bool regenerate = false)
    {
        if (!ScriptLanguage.IsValidNamespace(file.Document.ScriptNamespace))
        {
            throw new InvalidDataException(UiLanguage.Get("ScriptInvalidNamespace"));
        }
        var project = ProjectPath(file);
        var sync = new WorkspaceSync(project, direct, regenerate);
        var links = direct ? null : new ScriptLinks(file.Document);
        var entries = new StringBuilder();
        foreach (var script in file.Document.Scripts.OrderBy(item => item.Id))
        {
            var tag = script.Kind == "Shader" ? "None" : "Compile";
            if (links is null)
            {
                if (script.Missing || script.Path is null)
                {
                    continue;
                }
                _ = ScriptFiles.Resolve(file, script.Path);
                var include = SecurityElement.Escape(script.Path.Replace("%", "%25").Replace("$", "%24")
                    .Replace("@", "%40").Replace(";", "%3B").Replace("*", "%2A").Replace("?", "%3F"));
                entries.AppendLine($"    <{tag} Include=\"{include}\" />");
                continue;
            }
            var name = Name(script);
            entries.AppendLine($"    <{tag} Include=\"{name}\" Link=\"{links.PathFor(script)}\" />");
            sync.AddSource(name, script);
        }
        foreach (var fileItem in file.Document.Resources.Where(r => !r.Missing && r.Extension == ".hlsli").OrderBy(r => r.Id))
        {
            var path = SecurityElement.Escape(fileItem.Path.Replace("%", "%25").Replace("$", "%24")
                .Replace("@", "%40").Replace(";", "%3B").Replace("*", "%2A").Replace("?", "%3F"));
            entries.AppendLine($"    <None Include=\"{path}\" />");
        }
        sync.AddReference(typeof(FrameContext).Assembly);
        sync.AddReference(typeof(ScriptLanguage).Assembly);
        sync.AddProject($$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <AssemblyName>NanoVideo.Project</AssemblyName>
                <LangVersion>14.0</LangVersion>
                <RootNamespace>{{SecurityElement.Escape(file.Document.ScriptNamespace)}}</RootNamespace>
                <EnableDefaultItems>false</EnableDefaultItems>
                <ImplicitUsings>disable</ImplicitUsings>
                <Nullable>disable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="NanoVideo.Core" HintPath="lib/NanoVideo.Core.dll" />
                <Reference Include="NanoVideo.Scripting" HintPath="lib/NanoVideo.Scripting.dll" />
            {{entries}}  </ItemGroup>
            </Project>
            """);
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

    /// <summary>仅读取外部改动。调用方将返回值应用到工程后再 Export，确认新的同步基线。</summary>
    public static ScriptAsset[] ReadChanges(ProjectFile file)
    {
        if (!Legacy(file))
        {
            var next = ScriptFiles.Refresh(file);
            var result = ScriptVersion.Compile(next.Document.Scripts, resources: next.Document.Resources, graphs: next.Document.Graphs);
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
