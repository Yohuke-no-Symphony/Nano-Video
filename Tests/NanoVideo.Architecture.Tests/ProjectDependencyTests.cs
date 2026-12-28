using System.Xml.Linq;

namespace NanoVideo.Architecture.Tests;

public sealed class ProjectDependencyTests
{
    private static readonly string[] modules =
    [
        "Localization", "Core", "Timeline", "Application", "Media", "Graph", "Scripting", "Rendering", "Export", "Desktop",
        "Pipeline", "Media.Interop", "Export.Worker"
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
            // .sln 第三个引号字段是项目的相对路径。
            if (line.TrimStart().StartsWith("Project(", StringComparison.Ordinal) &&
                line.Split('"') is [_, _, _, _, _, var path, ..] &&
                path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                projects.Add(ResolvePath(root, path));
            }
        }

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
                "Localization" => [],
                "Core" or "Media.Interop" => ["Localization"],
                "Media" or "Export" => ["Core", "Media.Interop"],
                "Pipeline" => ["Core", "Application", "Timeline", "Media", "Rendering", "Graph", "Scripting"],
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
    [InlineData("Core")]
    [InlineData("Timeline")]
    public void DomainHasNoExplicitExternalDependencies(string module)
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), module));
        Assert.DoesNotContain(project.Descendants(), item => item.Attribute("Include") is not null &&
            item.Name.LocalName is "PackageReference" or "FrameworkReference" or "Reference" or "COMReference" or "NativeReference");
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
    public void MediaInfrastructureHasNoUiDependency(string module)
    {
        var project = XDocument.Load(ProjectPath(FindRoot(), module));
        Assert.DoesNotContain(Includes(project, "PackageReference"),
            package => package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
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
