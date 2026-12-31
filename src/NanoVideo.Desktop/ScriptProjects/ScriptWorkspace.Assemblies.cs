using System.Text;
using System.Xml.Linq;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

public static partial class ScriptWorkspace
{
    private static string WriteAssemblies(ProjectFile file, string project, WorkspaceSync sync)
    {
        var document = file.Document;
        ScriptAssemblyGroup[] groups;
        try
        {
            groups = ScriptAssemblyPlan.Create(document.Scripts, document.Resources);
        }
        catch (System.Text.Json.JsonException error)
        {
            throw new InvalidDataException(error.Message, error);
        }
        if (groups.All(g => g.Name != ScriptAssemblyPlan.DEFAULT_NAME))
        {
            groups = [.. groups, new(ScriptAssemblyPlan.DEFAULT_NAME, false, [], [], [])];
        }
        var entries = new StringBuilder();
        var configurations = new StringBuilder();
        var root = Path.GetFileNameWithoutExtension(project);
        string ProjectName(string name) => name == ScriptAssemblyPlan.DEFAULT_NAME
            ? Path.GetFileName(project) : $"{root}.{name}.csproj";
        foreach (var group in groups)
        {
            var name = ProjectName(group.Name);
            var items = new XElement("ItemGroup");
            foreach (var script in group.Scripts.Where(s => !s.Missing && s.Path is not null).OrderBy(s => s.Id))
            {
                _ = ScriptFiles.Resolve(file, script.Path!);
                items.Add(new XElement("Compile", new XAttribute("Include", EscapePath(script.Path!))));
            }
            if (group.Name == ScriptAssemblyPlan.DEFAULT_NAME)
            {
                foreach (var path in document.Resources.Where(r => !r.Missing && r.Extension is ".asmdef" or ".asmref" or ".axaml" or ".hlsli")
                    .Select(r => r.Path).Concat(document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing).Select(s => s.Path).OfType<string>()))
                {
                    _ = AssetDisk.Resolve(file.DirectoryPath, path);
                    items.Add(new XElement("None", new XAttribute("Include", EscapePath(path))));
                }
            }
            foreach (var reference in group.References)
            {
                items.Add(new XElement("ProjectReference", new XAttribute("Include", EscapePath(ProjectName(reference))),
                    new XAttribute("Private", "false")));
            }
            foreach (var library in group.Libraries)
            {
                _ = AssetDisk.Resolve(file.DirectoryPath, library.Path);
                items.Add(new XElement("Reference", new XAttribute("Include", EscapePath(Path.GetFileNameWithoutExtension(library.Name))),
                    new XAttribute("HintPath", EscapePath(library.Path))));
            }
            sync.AddProject(name, ProjectXml(document, group.Name, items, sync));
            var guid = new Guid(Convert.FromHexString(WorkspaceFile.Hash(name)[..32])).ToString("B").ToUpperInvariant();
            entries.AppendLine($"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{group.Name}\", \"{name}\", \"{guid}\"")
                .AppendLine("EndProject");
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                configurations.AppendLine($"        {guid}.{configuration}|Any CPU.ActiveCfg = {configuration}|Any CPU")
                    .AppendLine($"        {guid}.{configuration}|Any CPU.Build.0 = {configuration}|Any CPU");
            }
        }
        sync.AddSolution($$"""
            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 17
            {{entries}}Global
                GlobalSection(SolutionConfigurationPlatforms) = preSolution
                    Debug|Any CPU = Debug|Any CPU
                    Release|Any CPU = Release|Any CPU
                EndGlobalSection
                GlobalSection(ProjectConfigurationPlatforms) = postSolution
            {{configurations}}    EndGlobalSection
            EndGlobal
            """);
        sync.Commit();
        return project;
    }

    private static string ProjectXml(ProjectDocument document, string assembly, XElement items, WorkspaceSync sync)
    {
        if (assembly == ScriptAssemblyPlan.DEFAULT_NAME)
        {
            items.Add(MarkupReferences(document, sync));
        }
        foreach (var reference in ScriptLanguage.ReferenceAssemblies)
        {
            var id = reference.GetName().Name!;
            items.Add(new XElement("Reference", new XAttribute("Include", id),
                new XAttribute("HintPath", WorkspaceSync.ReferencePath(id))));
        }

        // Set both paths before SDK props choose the NuGet extensions directory.
        return new XElement("Project",
            new XElement("PropertyGroup",
                new XElement("BaseIntermediateOutputPath", $"{WorkspaceSync.CACHE_PATH}/{ProjectCache.OBJ}/{assembly}/"),
                new XElement("BaseOutputPath", $"{WorkspaceSync.CACHE_PATH}/{ProjectCache.BIN}/")),
            new XElement("Import", new XAttribute("Project", "Sdk.props"), new XAttribute("Sdk", "Microsoft.NET.Sdk")),
            new XElement("PropertyGroup",
                new XElement("AssemblyName", assembly), new XElement("TargetFramework", "net10.0"),
                new XElement("LangVersion", "14.0"), new XElement("RootNamespace", document.ScriptNamespace),
                new XElement("EnableDefaultItems", false), new XElement("ImplicitUsings", "disable"),
                new XElement("DisableTransitiveProjectReferences", true), new XElement("Nullable", "disable")),
            items, new XElement("Import", new XAttribute("Project", "Sdk.targets"), new XAttribute("Sdk", "Microsoft.NET.Sdk"))).ToString();
    }

    private static string EscapePath(string path)
    {
        foreach (var character in "%$@;*?")
        {
            path = path.Replace(character.ToString(), $"%{(int)character:X2}");
        }
        return path;
    }
}
