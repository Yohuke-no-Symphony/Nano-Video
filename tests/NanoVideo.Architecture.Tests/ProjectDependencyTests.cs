using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NanoVideo.Architecture.Tests;

public sealed class ProjectDependencyTests
{
    private static readonly string[] modules =
    [
        "Localization", "Core", "Timeline", "Application", "Media", "Graph", "Scripting", "Rendering", "Export", "Desktop",
        "Pipeline", "Media.Interop", "Export.Worker", "Mcp.Protocol", "Mcp", "Compiler", "Builtins", "Effects", "Templates",
        "EditorMarkup"
    ];

    private static readonly StringComparer pathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    [Fact]
    public void SolutionContainsAllSourceProjects()
    {
        var root = FindRoot();
        var projects = new HashSet<string>(pathComparer);
        foreach (var line in File.ReadLines(Path.Combine(root, "NanoVideo.sln")))
        {
            // The third quoted field in a solution project entry holds its relative path.
            if (line.TrimStart().StartsWith("Project(", StringComparison.Ordinal) &&
                line.Split('"') is [_, _, _, _, _, var path, ..] &&
                path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                projects.Add(ResolvePath(root, path));
            }
        }

        var sources = Directory.EnumerateDirectories(Path.Combine(root, "src"))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.csproj")).ToHashSet(pathComparer);
        Assert.True(sources.SetEquals(modules.Select(name => ProjectPath(root, name))));
        foreach (var module in modules)
        {
            var path = ProjectPath(root, module);
            Assert.True(File.Exists(path), $"Missing project file: {path}");
            Assert.Contains(path, projects);
        }
    }

    [Fact]
    public void SourceProjectsReferenceOnlyAllowedModules()
    {
        var root = FindRoot();
        foreach (var module in modules)
        {
            var path = ProjectPath(root, module);
            var project = XDocument.Load(path);
            string[] allowed = module switch
            {
                "Localization" or "Mcp.Protocol" or "Compiler" or "EditorMarkup" => [],
                "Graph" or "Timeline" or "Application" => ["Core", "Builtins"],
                "Scripting" => ["Core", "Builtins", "Compiler"],
                "Effects" => ["Builtins", "Media", "Rendering"],
                "Templates" => ["Application"],
                "Mcp" => ["Mcp.Protocol"],
                "Core" or "Media.Interop" => ["Localization"],
                "Media" or "Export" => ["Core", "Media.Interop"],
                "Pipeline" => ["Core", "Application", "Timeline", "Media", "Rendering", "Graph", "Scripting", "Effects"],
                "Export.Worker" => ["Core", "Application", "Media", "Pipeline", "Export", "Rendering"],
                "Desktop" => modules.Where(name => name != "Desktop").ToArray(),
                _ => ["Core"]
            };

            var targets = allowed.Select(name => ProjectPath(root, name)).ToHashSet(pathComparer);
            foreach (var reference in Includes(project, "ProjectReference"))
            {
                Assert.Contains(ResolvePath(Path.GetDirectoryName(path)!, reference), targets);
            }
        }
    }

    [Theory]
    [InlineData("Localization")]
    [InlineData("Mcp.Protocol")]
    [InlineData("Core")]
    [InlineData("Timeline")]
    public void DomainHasNoExplicitExternalDependencies(string module)
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), module));
        Assert.DoesNotContain(project.Descendants(), item => item.Attribute("Include") is not null &&
            item.Name.LocalName is "PackageReference" or "FrameworkReference" or "Reference" or "COMReference" or "NativeReference");
    }

    [Theory]
    [InlineData("Core")]
    [InlineData("Compiler")]
    [InlineData("Rendering")]
    public void EngineInfrastructureDoesNotShipProductAssets(string module)
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), module));
        var includes = project.Descendants().Attributes("Include").Select(a => a.Value.Replace('\\', '/'));
        Assert.DoesNotContain(includes, include => include.Split('/').Any(segment =>
            segment is "presets" or "templates" or "node-groups"));
    }

    [Fact]
    public void GraphIsIndependentOfCompilersRenderingAndUi()
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), "Graph"));
        string[] forbidden = ["Microsoft.CodeAnalysis", "Microsoft.Net.Compilers", "Roslyn", "SkiaSharp", "Avalonia"];
        Assert.DoesNotContain(Includes(project, "PackageReference"), package =>
            forbidden.Any(name => package.Contains(name, StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("Pipeline")]
    [InlineData("Export.Worker")]
    [InlineData("Media.Interop")]
    [InlineData("Mcp")]
    public void MediaInfrastructureHasNoUiDependency(string module)
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), module));
        Assert.DoesNotContain(Includes(project, "PackageReference"),
            package => package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProductSourcesDoNotDependOnPrivateResourcesOrLegacyScoreTypes()
    {
        var root = FindRoot();
        var legacy = new Regex(
            @"\b(?:March(?:Bars|Score|Effects|Rows|Groups|Group|Names|Caption|InvalidTiming|IncompleteNote|InvalidNote)|" +
            @"Suite(?:Stage|Effects|Groups|Group|Names|Layout)|InstrumentGroups|Group(?:March|Suite)(?:Title)?|" +
            @"NodeKindMarchBars|NANOVIDEO_(?:MARCH|SUITE)_\w+)\b",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        var privatePath = new Regex(@"(?:/(?:Users|Volumes|home)/|[A-Z]:/+Users/+)[^/\r\n""']+/",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        foreach (var folder in new[] { "src", "native", "templates/Builtin", "node-groups/Builtin", "presets/Transitions" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/") ||
                    Path.GetExtension(file) is not (".cs" or ".axaml" or ".csproj" or ".h" or ".cpp" or ".json" or
                        ".hlsl" or ".hlsli" or ".nvproj" or ".nvgraph"))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                // Include only repository-relative filenames in failures, never the private data we detected.
                Assert.False(privatePath.IsMatch(text.Replace('\\', '/')), $"Private path in {relative}");
                if (relative == "src/NanoVideo.Application/Projects/NoteMigration.cs")
                {
                    foreach (var id in new[] { "MarchBars", "NodeKindMarchBars", "MarchGroups", "SuiteGroups" })
                    {
                        text = text.Replace($"\"{id}\"", "");
                    }
                }
                Assert.False(legacy.IsMatch(text), $"Legacy score dependency in {relative}");
            }
        }
    }

    private static IEnumerable<string> Includes(XDocument project, string itemName) =>
        project.Descendants().Where(item => item.Name.LocalName == itemName).Attributes("Include")
            .SelectMany(attribute => attribute.Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    private static string ResolvePath(string directory, string path) =>
        Path.GetFullPath(path.Replace('\\', '/'), directory);

    private static string ProjectPath(string root, string module) =>
        Path.Combine(root, "src", $"NanoVideo.{module}", $"NanoVideo.{module}.csproj");

    private static string FindRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NanoVideo.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"NanoVideo.sln not found above {AppContext.BaseDirectory}.");
    }
}
