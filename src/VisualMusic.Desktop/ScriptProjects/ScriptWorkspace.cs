using System.Text;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.ScriptProjects;

/// <summary>为工程创建可独立构建的脚本工作区，读取修改时不执行用户代码。</summary>
public static class ScriptWorkspace
{
    public static string ProjectPath(ProjectFile file)
    {
        var path = Path.GetFullPath(file.Path);
        var suffix = WorkspaceFile.Hash(Path.GetFileName(path))[..16];
        return Path.Combine(Path.GetDirectoryName(path)!, $"Scripts-{suffix}", "VisualMusic.Scripts.csproj");
    }

    public static string SourceFile(ProjectFile file, Guid id)
    {
        var script = file.Document.Scripts.Single(item => item.Id == id);
        return Path.Combine(Path.GetDirectoryName(ProjectPath(file))!, Name(script));
    }

    public static string Export(ProjectFile file)
    {
        var project = ProjectPath(file);
        var sync = new WorkspaceSync(project);
        var links = new ScriptLinks(file.Document);
        var entries = new StringBuilder();
        foreach (var script in file.Document.Scripts.OrderBy(item => item.Id))
        {
            var name = Name(script);
            var tag = script.Kind == "Shader" ? "None" : "Compile";
            entries.AppendLine($"    <{tag} Include=\"{name}\" Link=\"{links.PathFor(script)}\" />");
            sync.AddSource(name, script);
        }
        sync.AddReference(typeof(FrameContext).Assembly);
        sync.AddReference(typeof(ScriptLanguage).Assembly);
        sync.AddProject($$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <LangVersion>14.0</LangVersion>
                <EnableDefaultItems>false</EnableDefaultItems>
                <ImplicitUsings>disable</ImplicitUsings>
                <Nullable>disable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="VisualMusic.Core" HintPath="lib/VisualMusic.Core.dll" />
                <Reference Include="VisualMusic.Scripting" HintPath="lib/VisualMusic.Scripting.dll" />
            {{entries}}  </ItemGroup>
            </Project>
            """);
        sync.Commit();
        return project;
    }

    /// <summary>仅读取外部改动。调用方将返回值应用到工程后再 Export，确认新的同步基线。</summary>
    public static ScriptAsset[] ReadChanges(ProjectFile file)
    {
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
            throw new ArgumentException($"请选择 {ScriptSource.Extension(script.Kind)} 文件。", nameof(path));
        }
        var previous = WorkspaceFile.Read(full);
        if (previous is not null && !overwrite)
        {
            throw new IOException($"文件已经存在。{full}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var data = Encoding.UTF8.GetBytes(ScriptSource.Encode(script));
        new WorkspaceFile(full, data, previous is null ? null : WorkspaceFile.Hash(previous)).Commit();
        return full;
    }

    public static ScriptAsset ImportScript(string path, string? kind = null)
    {
        var full = Path.GetFullPath(path);
        var data = WorkspaceFile.Read(full) ?? throw new FileNotFoundException("找不到脚本文件。", full);
        return ScriptSource.Decode(full, WorkspaceFile.Decode(data), kind);
    }

    private static string Name(ScriptAsset script) => $"{script.Kind}_{script.Id:N}{ScriptSource.Extension(script.Kind)}";
}
