using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

/// <summary>Builds trusted UI assemblies from the captured sources, using only tools shipped with the editor.</summary>
internal static class ProjectEditorCompiler
{
    internal static readonly Assembly[] References =
    [
        typeof(IDesktopExtension).Assembly, typeof(Avalonia.AvaloniaObject).Assembly, typeof(Control).Assembly,
        typeof(Avalonia.Markup.Xaml.AvaloniaXamlLoader).Assembly, typeof(Avalonia.Markup.Xaml.Styling.StyleInclude).Assembly,
        typeof(Avalonia.Data.Binding).Assembly, typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject).Assembly
    ];

    internal static readonly IReadOnlyDictionary<string, string> GeneratorOptions = new Dictionary<string, string>
    {
        ["AvaloniaNameGeneratorIsEnabled"] = "true",
        ["AvaloniaNameGeneratorBehavior"] = "InitializeComponent",
        ["AvaloniaNameGeneratorDefaultFieldModifier"] = "internal",
        ["AvaloniaNameGeneratorFilterByPath"] = "*",
        ["AvaloniaNameGeneratorFilterByNamespace"] = "*",
        ["AvaloniaNameGeneratorViewFileNamingStrategy"] = "NamespaceAndClassName",
        ["AvaloniaNameGeneratorAttachDevTools"] = "false"
    };

    internal static string Tool(string file) => Path.Combine(AppContext.BaseDirectory, "EditorSdk", file);

    // A worker view has no code-behind. Leave its restricted markup to EditorTemplate.
    internal static bool IsView(ProjectResource resource) => resource.Source.Contains("x:Class=", StringComparison.Ordinal) ||
        resource.Source.Contains("https://github.com/avaloniaui", StringComparison.Ordinal);

    internal static byte[] Compile(ScriptAssemblyGroup group, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> assemblies,
        IEnumerable<string> dependencies, ProjectResource[] views, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("nv-avalonia-");
        try
        {
            var work = directory.FullName;
            var items = new XElement("ItemGroup");
            void Include(string kind, string file)
            {
                items.Add(new XElement(kind, new XAttribute("Include", Escape(file))));
            }
            foreach (var script in group.Scripts)
            {
                token.ThrowIfCancellationRequested();
                if (script.Missing)
                {
                    throw new FileNotFoundException(script.Path);
                }
                var file = $"{script.Id:N}.cs";
                var path = (script.Path ?? script.Label).Replace('"', '_').Replace('\r', '_').Replace('\n', '_');
                File.WriteAllText(Path.Combine(work, file), $"#line 1 \"{path}\"\n{script.Source}", Encoding.UTF8);
                Include("Source", file);
            }
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
            foreach (var path in platform.Where(path => Path.GetFileName(path) is "mscorlib.dll" or "netstandard.dll" or
                "Microsoft.CSharp.dll" or "System.Private.CoreLib.dll" ||
                Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)).Concat(
                    ScriptLanguage.ReferenceAssemblies.Concat(References).Select(a => a.Location)).Distinct())
            {
                Include("Library", path);
            }
            var index = 0;
            foreach (var id in dependencies.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var name = $"library{index++}.dll";
                File.WriteAllBytes(Path.Combine(work, name), assemblies[id].Span);
                Include("Library", name);
            }
            foreach (var resource in views)
            {
                token.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(resource.Path, work);
                if (!path.StartsWith(work + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(resource.Path);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, resource.Source, Encoding.UTF8);
                Include("Xaml", resource.Path);
            }
            var project = XElement.Parse("""
                <Project>
                  <UsingTask TaskName="Microsoft.CodeAnalysis.BuildTasks.Csc"
                             AssemblyFile="$(MSBuildToolsPath)/Roslyn/Microsoft.Build.Tasks.CodeAnalysis.dll" />
                  <UsingTask TaskName="GenerateAvaloniaResourcesTask" AssemblyFile="$(Tasks)" />
                  <UsingTask TaskName="CompileAvaloniaXamlTask" AssemblyFile="$(Tasks)" />
                  <Target Name="Build">
                    <GenerateAvaloniaResourcesTask Condition="'@(Xaml)' != ''" Output="obj/views.bin" Root="$(MSBuildProjectDirectory)"
                                                   Resources="@(Xaml)" ReportImportance="Low" />
                    <Csc Sources="@(Source)" References="@(Library)" OutputAssembly="$(ToolAssembly)" TargetType="Library"
                         LangVersion="14.0" NoConfig="true" NoStandardLib="true" Deterministic="true" UseSharedCompilation="false"
                         EmitDebugInformation="true" DebugType="portable" Resources="@(Resource)" AdditionalFiles="@(Xaml)"
                         AnalyzerConfigFiles="config.globalconfig;.editorconfig" Analyzers="@(Generator)" />
                    <CompileAvaloniaXamlTask Condition="'@(Xaml)' != ''" AssemblyFile="@(ToolImage)" References="@(Library)"
                                             ProjectDirectory="$(MSBuildProjectDirectory)" VerifyIl="false" ReportImportance="Low"
                                             SkipXamlCompilation="false" DefaultCompileBindings="false" />
                  </Target>
                </Project>
                """);
            Directory.CreateDirectory(Path.Combine(work, "obj"));
            var output = group.Name + ".dll";
            project.AddFirst(new XElement("PropertyGroup", new XElement("Tasks", Escape(Tool("Avalonia.Build.Tasks.dll"))),
                new XElement("ToolAssembly", Escape(output))), items);
            if (views.Length > 0)
            {
                items = project.Element("ItemGroup")!;
                items.Add(new XElement("ToolImage", new XAttribute("Include", "$(ToolAssembly)"),
                    new XElement("AvaloniaCompileOutput", "$(MSBuildProjectDirectory)/$(ToolAssembly)")));
                Include("Generator", Tool("Avalonia.Generators.dll"));
                items.Add(new XElement("Resource", new XAttribute("Include", "obj/views.bin"), new XElement("LogicalName", "!AvaloniaResources")));
            }
            var config = new StringBuilder("is_global = true");
            foreach (var (name, value) in GeneratorOptions)
            {
                config.AppendLine().Append($"build_property.{name} = {value}");
            }
            File.WriteAllText(Path.Combine(work, ".editorconfig"), """
                root = true

                [*.axaml]
                build_metadata.AdditionalFiles.SourceItemGroup = AvaloniaXaml
                """);
            File.WriteAllText(Path.Combine(work, "config.globalconfig"), config.ToString());
            try
            {
                ScriptSdk.Build(work, project, token);
            }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"{group.Name} · {string.Join(", ", views.Select(item => item.Path))}\n{error.Message}", error);
            }
            return File.ReadAllBytes(Path.Combine(work, output));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string Escape(string path)
    {
        foreach (var character in "%$@();'*?")
        {
            path = path.Replace(character.ToString(), $"%{(int)character:X2}");
        }
        return path;
    }
}
