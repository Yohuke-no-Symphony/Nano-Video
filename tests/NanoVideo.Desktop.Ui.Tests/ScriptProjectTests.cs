using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Compiler;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScriptProjectTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("vm-script-");

    [Fact]
    public void ShaderCompilationPreservesPortLabelsByIdentity()
    {
        var shader = Script("Shader");
        var custom = shader with { Ports = shader.Ports.Select(port => port with { Name = port.Id }).Reverse().ToArray() };
        var version = ScriptVersion.Compile([custom], TestContext.Current.CancellationToken);
        Assert.True(version.Success);
        Assert.Equal(shader.Ports.Select(port => port.Id), Assert.Single(version.Scripts).Ports.Select(port => port.Name));
    }

    [Fact]
    public async Task BuildsStandaloneSdkProjectWithMixedScriptsAndIdeNames()
    {
        var scripts = new[] { Script("Code"), Script("Draw"), Script("Code", true), Script("Draw", true), Script("Shader") };
        var file = Project("工程 甲", scripts);
        var doc = AssetFolders.Create(file.Document, AssetFolders.Root, "振幅");
        doc = AssetFolders.Create(doc, doc.Folders[0].Id, "混合");
        doc = AssetFolders.MoveScript(doc, scripts[3].Id, doc.Folders[1].Id);
        file = file with { Document = doc };
        var path = ScriptWorkspace.Export(file);
        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Equal(ScriptWorkspace.ProjectPath(file), path);
        var root = Path.GetDirectoryName(path)!;
        var project = XDocument.Load(path);
        var links = project.Descendants("Compile").Select(item => (string)item.Attribute("Link")!).ToArray();
        Assert.Equal(4, links.Length);
        Assert.Equal(4, links.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("振幅/混合/C# 绘制.cs", links);
        Assert.EndsWith(".hlsl", (string)Assert.Single(project.Descendants("None")).Attribute("Include")!);
        Assert.True(File.Exists(Path.Combine(root, "Caches", "IDE", "Lib", "nv-core.dll")));
        Assert.True(File.Exists(Path.Combine(root, "Caches", "IDE", "Lib", "nv-builtins.dll")));
        Assert.Contains(project.Descendants("Reference"), item => (string?)item.Attribute("Include") == "nv-builtins");
        Assert.True(File.Exists(Path.Combine(root, "Caches", "IDE", "Lib", "nv-scripting.dll")));
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        File.WriteAllText(Path.Combine(root, "other.cs"), "this file is deliberately not in the project");
        await BuildAsync(path);
        Assert.True(File.Exists(Path.Combine(root, "Caches", "IDE", "Bin", "Release", "net10.0", "NanoVideo.Project.dll")));
    }

    [Fact]
    public async Task DirectProjectBuildsSharedHelpersAndTracksRenamesBySource()
    {
        var id = Guid.NewGuid();
        var script = new ScriptAsset(id, "Code", "计算", ScriptLanguage.CreateClass("Code", "计算", id)
            .Replace("Energy * Energy", "Energy * Common.Formula.Factor"), NodeCatalog.Create("Code", 0, 0).Ports);
        var file = ProjectCreationService.Create(folder.FullName,
            ProjectDocument.CreateDefault("脚本工程") with { Scripts = [script] });
        var directory = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Scripts", "共享"));
        var helper = Path.Combine(directory.FullName, "Formula.cs");
        File.WriteAllText(helper, """
            using NanoVideo.Core.Projects;
            namespace Common;
            public static class Formula
            {
                public static double Factor => ComponentCatalog.All.Count;
            }
            """);
        file = ScriptFiles.Refresh(file);
        var build = ProjectScripts.Compile(file.Document.Scripts, TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        Assert.Equal(id, Assert.Single(build.Scripts, s => s.IsNode).Id);
        var shared = Assert.Single(build.Scripts, s => !s.IsNode);
        var project = ScriptWorkspace.Export(file);
        Assert.Equal(Path.ChangeExtension(file.Path, ".csproj"), project);
        Assert.Contains("Assets/Scripts/共享/Formula.cs",
            XDocument.Load(project).Descendants("Compile").Select(item => (string?)item.Attribute("Include")));
        await BuildAsync(project);
        var moved = Path.Combine(directory.FullName, "Constants.cs");
        File.Move(helper, moved);
        file = ScriptFiles.Refresh(file);
        Assert.Equal(moved, ScriptWorkspace.SourceFile(file, shared.Id));
        File.Delete(moved);
        file = ScriptFiles.Refresh(file);
        Assert.True(Assert.Single(file.Document.Scripts, s => s.Id == shared.Id).Missing);
        Assert.False(ProjectScripts.Compile(file.Document.Scripts, TestContext.Current.CancellationToken).Success);
        _ = ProjectStore.Persist(file);
        Assert.False(File.Exists(moved));
    }

    [Fact]
    public async Task ScriptProjectCommandBuildsScriptsUsingDefaultComponents()
    {
        var id = Guid.NewGuid();
        var source = ScriptLanguage.CreateClass("Code", "DefaultComponents", id)
            .Replace("Energy * Energy", "ComponentCatalog.All.Count");
        Assert.Contains("ComponentCatalog.All", source);
        var script = new ScriptAsset(id, "Code", "DefaultComponents", source, NodeCatalog.Create("Code", 0, 0).Ports);
        var file = ProjectCreationService.Create(folder.FullName,
            ProjectDocument.CreateDefault("Command Line") with { Scripts = [script] });
        Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "caches", "audio"));
        await RunDotnetAsync(file.DirectoryPath, typeof(ScriptWorkspace).Assembly.Location, "--script-project", file.Path);

        var project = ScriptWorkspace.ProjectPath(file);
        Assert.Contains("Caches", Directory.GetDirectories(file.DirectoryPath).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(file.DirectoryPath, "Caches", "IDE", "Lib", "nv-builtins.dll")));
        await BuildAsync(project);
    }

    [Fact]
    public void ClearingIdeCacheRebuildsReferencesAndSyncStateWithoutLosingManualEdits()
    {
        var file = Project("Managed");
        var path = ScriptWorkspace.UpdateProject(file);
        var cache = Path.Combine(folder.FullName, "Caches");
        var manifest = Path.Combine(cache, "IDE", "Managed.csproj.sync.json");
        var reference = Path.Combine(cache, "IDE", "Lib", "nv-core.dll");
        Assert.True(File.Exists(manifest));
        Assert.True(File.Exists(reference));
        Directory.Delete(cache, true);

        file = file with { Document = file.Document with { ScriptNamespace = "Changed" } };
        ScriptWorkspace.UpdateProject(file);
        Assert.Equal("Changed", XDocument.Load(path).Descendants("RootNamespace").Single().Value);
        Assert.True(File.Exists(manifest));
        Assert.True(File.Exists(reference));
        File.WriteAllBytes(reference, [0]);
        File.WriteAllText(manifest, "{");
        ScriptWorkspace.UpdateProject(file);
        Assert.Equal(File.ReadAllBytes(typeof(ProjectDocument).Assembly.Location), File.ReadAllBytes(reference));
        Assert.NotEmpty(JsonSerializer.Deserialize<Dictionary<string, ScriptBaseline>>(File.ReadAllBytes(manifest))!);

        Directory.Delete(cache, true);
        File.AppendAllText(path, "<!-- custom -->");
        Assert.Throws<IOException>(() => ScriptWorkspace.UpdateProject(file));
        Assert.EndsWith("<!-- custom -->", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MigratesOnlyVerifiedLegacyWorkspaceFiles(bool shared)
    {
        var file = Project("Migration");
        var project = ScriptWorkspace.ProjectPath(file);
        File.WriteAllText(project, "<Project />");
        var lib = Directory.CreateDirectory(Path.Combine(folder.FullName, "lib")).FullName;
        var previous = Path.Combine(folder.FullName, ".Migration.csproj.sync.json");
        var baseline = new Dictionary<string, ScriptBaseline>
        {
            ["Migration.csproj"] = new(WorkspaceFile.Hash(File.ReadAllBytes(project)), null)
        };
        foreach (var assembly in ScriptLanguage.ReferenceAssemblies)
        {
            var name = assembly.GetName().Name + ".dll";
            var bytes = File.ReadAllBytes(assembly.Location);
            baseline["lib/" + name] = new(WorkspaceFile.Hash(bytes), null);
            File.WriteAllBytes(Path.Combine(lib, name), bytes);
        }
        File.WriteAllBytes(previous, JsonSerializer.SerializeToUtf8Bytes(baseline));
        var changed = Path.Combine(lib, "nv-scripting.dll");
        File.WriteAllText(changed, "custom build");
        File.WriteAllText(Path.Combine(lib, "Other.dll"), "user");
        if (shared)
        {
            File.WriteAllText(Path.Combine(folder.FullName, "Other.csproj"), "<Project />");
        }
        File.WriteAllText(project, "<Project /><!-- custom -->");
        Assert.Throws<IOException>(() => ScriptWorkspace.UpdateProject(file));
        Assert.True(File.Exists(previous));
        Assert.EndsWith("<!-- custom -->", File.ReadAllText(project));
        Assert.True(File.Exists(Path.Combine(lib, "nv-core.dll")));
        File.WriteAllText(project, "<Project />");

        ScriptWorkspace.UpdateProject(file);
        Assert.False(File.Exists(previous));
        Assert.Equal(shared, File.Exists(Path.Combine(lib, "nv-core.dll")));
        Assert.Equal("user", File.ReadAllText(Path.Combine(lib, "Other.dll")));
        Assert.Equal("custom build", File.ReadAllText(changed));
        Assert.Contains("Caches/IDE/Lib/nv-core.dll", File.ReadAllText(project));
        Assert.True(File.Exists(Path.Combine(folder.FullName, "Caches", "IDE", "Migration.csproj.sync.json")));
        ScriptWorkspace.UpdateProject(file);
    }

    [Fact]
    public async Task EmptyProjectAndIncludeHaveAStableBuildableSolutionAndRespectManualChanges()
    {
        var file = Project("中文 空工程");
        var solution = ScriptWorkspace.SolutionPath(file);
        var project = ScriptWorkspace.Export(file);
        var generated = File.ReadAllText(solution);
        Assert.Contains(Path.GetFileName(project), generated);
        await BuildAsync(solution);
        var time = File.GetLastWriteTimeUtc(solution);
        var header = new ProjectResource(Guid.NewGuid(), "Assets/任意 目录/Common.hlsli");
        file = file with { Document = file.Document with { Resources = [header] } };
        ScriptWorkspace.UpdateProject(file);
        Assert.Equal(header.Path, (string?)XDocument.Load(project).Descendants("None").Single().Attribute("Include"));
        Assert.Equal(time, File.GetLastWriteTimeUtc(solution));
        File.AppendAllText(solution, "\n# user edit");
        Assert.Throws<IOException>(() => ScriptWorkspace.UpdateProject(file));
        Assert.EndsWith("# user edit", File.ReadAllText(solution));
        ScriptWorkspace.Regenerate(file);
        Assert.Equal(generated, File.ReadAllText(solution));
        Assert.EndsWith("# user edit", File.ReadAllText(Directory.GetFiles(folder.FullName, "*.sln.*.bak").Single()));
    }

    [Fact]
    public async Task ProjectAvaloniaGroupIncludesOnlyItsOwnControlsAndBindsAgainstDesktop()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Panel", """
            using Avalonia.Controls;
            namespace Tools;
            public sealed partial class Panel : UserControl
            {
                public Panel() => InitializeComponent();
            }
            """, []) { Path = "Assets/Editor/Panel.axaml.cs" };
        var view = new ProjectResource(Guid.NewGuid(), "Assets/Editor/Panel.axaml", """
            <UserControl xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         x:Class="Tools.Panel"><Button x:Name="Action"/></UserControl>
            """);
        var project = Project("Tools", script);
        project = project with { Document = project.Document with { Resources = [view] } };
        Directory.CreateDirectory(Path.Combine(folder.FullName, "Assets", "Editor"));
        File.WriteAllText(Path.Combine(folder.FullName, script.Path!), script.Source);
        File.WriteAllText(Path.Combine(folder.FullName, view.Path), view.Source);
        var path = ScriptWorkspace.UpdateProject(project);
        var ordinary = XDocument.Load(path);
        Assert.Empty(ordinary.Descendants("AvaloniaXaml"));
        var desktop = XDocument.Load(Assert.Single(Directory.GetFiles(folder.FullName, "*.csproj"), file => file != path));
        Assert.Equal(view.Path, (string?)Assert.Single(desktop.Descendants("AvaloniaXaml")).Attribute("Include"));
        Assert.Contains(desktop.Descendants("Reference"), item => (string?)item.Attribute("Include") == "Avalonia.Controls");
        Assert.Contains(desktop.Descendants("Reference"), item => (string?)item.Attribute("Include") == "nano-video");
        await BuildAsync(ScriptWorkspace.SolutionPath(project));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AxamlHasDesignTimeReferencesOnlyInItsOwningProject(bool withAssembly)
    {
        var view = new ProjectResource(Guid.NewGuid(), "Assets/Editor/Tool.axaml", """
            <StackPanel xmlns="https://github.com/avaloniaui" xmlns:nv="using:NanoVideo"
                        Background="{DynamicResource WorkbenchSurface}">
              <nv:PropertyField Key="gain"/>
              <Button Icon="Save" Command="{Binding apply}"/>
            </StackPanel>
            """);
        var definition = new ProjectResource(Guid.NewGuid(), "Assets/Editor/Tools.asmdef", """{"name":"Tools"}""");
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Tool", "public class Tool {}", []) { Path = "Assets/Editor/Tool.cs" };
        var file = Project("Views", script);
        file = file with { Document = file.Document with { Resources = withAssembly ? [view, definition] : [view] } };
        Directory.CreateDirectory(Path.Combine(folder.FullName, "Assets", "Editor"));
        File.WriteAllText(Path.Combine(folder.FullName, script.Path), script.Source);
        File.WriteAllText(Path.Combine(folder.FullName, view.Path), view.Source);
        var path = ScriptWorkspace.UpdateProject(file);
        var project = XDocument.Load(path);
        Assert.Contains(project.Descendants("None"), item => (string?)item.Attribute("Include") == view.Path);
        Assert.Empty(project.Descendants("AvaloniaResource"));
        Assert.Empty(project.Descendants("AvaloniaXaml"));
        var references = project.Descendants("Reference").Where(item =>
            (string?)item.Attribute("Condition") == "'$(DesignTimeBuild)' == 'true'").ToArray();
        var names = references.Select(item => (string?)item.Attribute("Include")).ToArray();
        Assert.Contains("Avalonia.Base", names);
        Assert.Contains("Avalonia.Markup", names);
        Assert.Contains("Avalonia.Markup.Xaml", names);
        Assert.Contains("nv-editor-markup", names);
        var libraries = references.Select(item => Path.Combine(folder.FullName, (string)item.Attribute("HintPath")!)).ToArray();
        var design = new ManagedCompiler(libraries).Create("DesignTime", []);
        Assert.Null(design.GetTypeByMetadataName("Avalonia.Controls.Button"));
        var button = design.GetTypeByMetadataName("NanoVideo.EditorMarkup.Button");
        Assert.NotNull(button);
        Assert.Contains(button.ContainingAssembly.GetAttributes(), attribute =>
            attribute.AttributeClass?.Name == "XmlnsDefinitionAttribute" &&
            attribute.ConstructorArguments is [{ Value: "https://github.com/avaloniaui" }, { Value: "NanoVideo.EditorMarkup" }]);
        Assert.Single(button.GetMembers("Icon"));
        Assert.Single(button.GetMembers("Command"));
        Assert.Single(design.GetTypeByMetadataName("NanoVideo.PropertyField")!.GetMembers("Key"));
        Assert.Single(design.GetTypeByMetadataName("NanoVideo.EditorMarkup.StackPanel")!.BaseType!.GetMembers("BackgroundProperty"));
        Assert.NotNull(design.GetTypeByMetadataName("Avalonia.Markup.Xaml.Styling.StyleInclude"));
        Assert.NotNull(design.GetTypeByMetadataName("Avalonia.Styling.Styles"));
        Assert.NotNull(design.GetTypeByMetadataName("Avalonia.Data.Binding"));
        if (withAssembly)
        {
            var tools = XDocument.Load(Path.Combine(folder.FullName, "Views.Tools.csproj"));
            Assert.DoesNotContain(tools.Descendants("Reference"), item => names.Contains((string?)item.Attribute("Include")));
        }
        await BuildAsync(ScriptWorkspace.SolutionPath(file));
        var output = Path.Combine(folder.FullName, "Caches", "IDE", "Bin", "Release", "net10.0");
        Assert.True(File.Exists(Path.Combine(output, "NanoVideo.Project.dll")));
        Assert.Equal(withAssembly, File.Exists(Path.Combine(output, "Tools.dll")));
        Assert.Empty(Directory.GetFiles(output, "Avalonia*.dll"));
        Assert.False(File.Exists(Path.Combine(output, "nv-editor-markup.dll")));

        file = file with { Document = file.Document with { Resources = [view with { Missing = true }] } };
        ScriptWorkspace.UpdateProject(file);
        Assert.DoesNotContain(XDocument.Load(path).Descendants("Reference"),
            item => names.Contains((string?)item.Attribute("Include")));
    }

    [Fact]
    public void HlslErrorKeepsReferencedHeaderLocationAndOnlyBlocksItsTimeline()
    {
        var header = new ProjectResource(Guid.NewGuid(), "Assets/Common.hlsli");
        var shader = Script("Shader") with { Path = "Assets/Sample.hlsl" };
        var error = ShaderDiagnostic.Parse("Assets/Common.hlsli:2:38: error: unknown symbol", shader, [header]);
        Assert.Equal((header.Id, 2, 38), (error.ScriptId, error.Line, error.Column));
        var build = ScriptVersion.Compile([shader], TestContext.Current.CancellationToken);
        var failed = build with { Errors = [error] };
        var timeline = ProjectDocument.CreateDefault("A") with
        {
            Scripts = [shader with { Source = "#include \"Common.hlsli\"" }], Resources = [header]
        };
        Assert.False(failed.Blocks(timeline));
        var graphId = Guid.NewGuid();
        timeline = timeline with
        {
            Graphs = [new(graphId, "Used", new([shader.AsNode()], []))],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Group", TrackKind.Group) { Effects = [new(Guid.NewGuid(), graphId)] }] }
        };
        Assert.True(failed.Blocks(timeline));
    }

    [Fact]
    public void BrokenRelativeIncludeTargetsOnlyTheEnabledMaterialVariantAndClearsOnRepair()
    {
        var header = new ProjectResource(Guid.NewGuid(), "Assets/Shared/Tone.hlsli", """
            float4 Tone() {
                return MissingColor;
            }
            """);
        var shader = Script("Shader") with
        {
            Path = "Assets/Passes/Layer.hlsl",
            Source = """
                #ifdef TINT
                #include "../Shared/Tone.hlsli"
                float4 Paint() : SV_Target { return Tone(); }
                #endif
                float4 PSMain() : SV_Target { return float4(1, 0, 0, 1); }
                """
        };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Passes = [new(Guid.Empty), new(Guid.Empty) { EnabledBy = "TINT", PixelEntry = "Paint" }]
        };
        var enabled = material with { Id = Guid.NewGuid(), Keywords = ["TINT"] };
        ProjectResource AsResource(MaterialAsset asset) => new(asset.Id, $"Assets/{asset.Id}.nvmat",
            System.Text.Json.JsonSerializer.Serialize(asset));
        var resources = new[] { AsResource(material), AsResource(enabled), header };
        var token = TestContext.Current.CancellationToken;
        var failed = ScriptVersion.Compile([shader], token, resources);
        Assert.False(failed.Success);
        Assert.All(failed.Errors.Where(issue => issue.IsError), issue =>
        {
            Assert.Equal(header.Id, issue.ScriptId);
            Assert.Equal(header.Path, issue.FilePath);
            Assert.Equal(2, issue.Line);
            Assert.Contains("MissingColor", issue.Message);
        });
        ProjectDocument Using(Guid id) => ProjectDocument.CreateDefault("A") with
        {
            Scripts = [shader], Resources = resources,
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Group", TrackKind.Group)
                {
                    Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(id) }]
                }]
            }
        };
        Assert.False(failed.Blocks(Using(material.Id)));
        Assert.True(failed.Blocks(Using(enabled.Id)));
        var repaired = header with { Source = header.Source.Replace("MissingColor", "float4(1, 0, 0, 1)") };
        ProjectResource[] fixedResources = [resources[0], resources[1], repaired];
        Assert.False(failed.Matches([shader], fixedResources));
        var good = ScriptVersion.Compile([shader], token, fixedResources);
        Assert.True(good.Success);
    }

    [Fact]
    public void DisabledShaderDependenciesRemainReferencedButDoNotBlockPlayback()
    {
        var shader = Script("Shader") with { Source = "broken" };
        var failed = ScriptVersion.Compile([shader], TestContext.Current.CancellationToken);
        Assert.False(failed.Success);
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        ProjectDocument Using(MaterialAsset asset, bool enabled = true) => ProjectDocument.CreateDefault("A") with
        {
            Scripts = [shader],
            Resources = [new(asset.Id, "Assets/Test.nvmat", System.Text.Json.JsonSerializer.Serialize(asset))],
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Group", TrackKind.Group) { Effects = [effect with { Enabled = enabled }] }]
            }
        };
        Assert.True(failed.Blocks(Using(material)));
        Assert.False(failed.Blocks(Using(material, false)));
        var conditional = material with { Passes = [new(shader.Id) { EnabledBy = "TINT" }] };
        Assert.True(ResourceReferences.IsReferenced(Using(conditional), shader.Id));
        Assert.False(failed.Blocks(Using(conditional)));
        Assert.True(failed.Blocks(Using(conditional with { Keywords = ["TINT"] })));
    }

    [Theory]
    [InlineData(".nvmat", "{\"Passes\":null}")]
    [InlineData(".nvmat", "{\"Textures\":null}")]
    [InlineData(".nvmat", "{\"Passes\":[null]}")]
    [InlineData(".nvstyle", "{\"Style\":{\"Family\":null}}")]
    public void MalformedResourceDoesNotBreakProjectIndex(string extension, string source)
    {
        var resource = new ProjectResource(Guid.NewGuid(), "Assets/Bad" + extension, source);
        var document = ProjectDocument.CreateDefault("A") with { Resources = [resource] };
        Assert.Empty(ResourceReferences.Dependencies(document, resource.Id));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize(source, extension == ".nvmat" ? typeof(MaterialAsset) : typeof(TextStyleAsset)));
    }

    [Fact]
    public void ShaderDiagnosticsUseTheConfiguredEntryAndKeywordsForEachMaterial()
    {
        var shader = Script("Shader") with { Source = """
            #ifdef COLOR
            float4 Tint() : SV_Target { return float4(1, 0, 0, 1); }
            #endif
            """ };
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Keywords = ["COLOR"], Passes = [new(Guid.Empty) { PixelEntry = "Tint" }]
        };
        ProjectResource Resource(MaterialAsset m) => new(m.Id, "Assets/" + m.Id + ".nvmat", System.Text.Json.JsonSerializer.Serialize(m));
        var good = ScriptVersion.Compile([shader], TestContext.Current.CancellationToken, [Resource(material)]);
        Assert.True(good.Success);
        Assert.True(good.Matches([shader], [Resource(material with { Opacity = .6 })]));
        var invalid = material with { Id = Guid.NewGuid(), Keywords = [] };
        Assert.False(good.Matches([shader], [Resource(invalid)]));
        var mixed = ScriptVersion.Compile([shader], TestContext.Current.CancellationToken, [Resource(material), Resource(invalid)]);
        Assert.False(mixed.Success);
        ProjectDocument Using(Guid id) => ProjectDocument.CreateDefault("A") with
        {
            Scripts = [shader], Resources = [Resource(material), Resource(invalid)],
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "Group", TrackKind.Group)
                {
                    Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(id) }]
                }]
            }
        };
        Assert.False(mixed.Blocks(Using(material.Id)));
        Assert.True(mixed.Blocks(Using(invalid.Id)));
    }

    [Fact]
    public void ReloadsTheLastGoodProjectVersionWithoutOverwritingTheDraft()
    {
        var item = Script("Code");
        var good = ScriptVersion.Compile([item], TestContext.Current.CancellationToken);
        Assert.True(good.Success);
        var project = new ProjectFile(Path.Combine(folder.FullName, "A.nvproj"),
            ProjectDocument.CreateDefault("A") with { Scripts = [item with { Source = "bad" }] });
        LastScriptBuild.Save(folder.FullName, project, good);
        var restored = LastScriptBuild.Load(folder.FullName, project);
        Assert.Equal(item.Source, Assert.Single(restored!.Scripts).Source);
        Assert.Equal("bad", project.Document.Scripts.Single().Source);
        Assert.Null(LastScriptBuild.Load(folder.FullName, project with { Path = Path.Combine(folder.FullName, "B.nvproj") }));
        Assert.Null(LastScriptBuild.Load(folder.FullName, project with { Document = project.Document with { Scripts = [] } }));
    }

    private static async Task BuildAsync(string path)
    {
        var root = Path.GetDirectoryName(path)!;
        await RunDotnetAsync(root, "build", path, "-c", "Release", "--disable-build-servers", "--nologo", "-p:NuGetAudit=false");
        Assert.True(Directory.Exists(Path.Combine(root, "Caches", "IDE", "Obj")));
        Assert.False(Directory.Exists(Path.Combine(root, "obj")));
        Assert.False(Directory.Exists(Path.Combine(root, "bin")));
        Assert.False(Directory.Exists(Path.Combine(root, "lib")));
        Assert.Empty(Directory.GetFiles(root, "*.sync.json"));
    }

    private static async Task RunDotnetAsync(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            Assert.True(process.ExitCode == 0, await output + await errors);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }

    [Fact]
    public void ReimportReadsOnlyChangedFilesAndRebuildsPortsWithoutExecutingCode()
    {
        var numeric = Script("Code");
        var draw = Script("Draw", true);
        var shader = Script("Shader");
        var file = Project("原作", numeric, draw, shader);
        ScriptWorkspace.Export(file);
        var path = ScriptWorkspace.SourceFile(file, numeric.Id);
        var modified = File.ReadAllText(path).Replace("Energy * Energy", "Energy * 3")
            .Replace("\"energy\", \"Energy\"", "\"amp\", \"振幅\"");
        File.WriteAllText(path, modified);
        var changed = Assert.Single(ScriptWorkspace.ReadChanges(file));
        Assert.Equal(numeric.Id, changed.Id);
        Assert.Equal("amp", changed.Ports[0].Id);
        Assert.Equal("振幅", changed.Ports[0].Name);
        Assert.DoesNotContain("namespace", changed.Source);
        Assert.Contains("Energy * 3", changed.Source);
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Equal(modified, File.ReadAllText(path));
        file = file with { Document = ScriptAssets.Update(file.Document, changed) };
        ScriptWorkspace.Export(file);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        var drawPath = ScriptWorkspace.SourceFile(file, draw.Id);
        File.WriteAllText(drawPath, File.ReadAllText(drawPath).Replace(".75 * energy", ".50 * energy"));
        var layer = Assert.Single(ScriptWorkspace.ReadChanges(file));
        Assert.Equal(draw.Source.Replace(".75 * energy", ".50 * energy"), layer.Source);
        Assert.Equal(draw.Ports, layer.Ports);
        var shaderPath = ScriptWorkspace.SourceFile(file, shader.Id);
        File.WriteAllText(shaderPath, "float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return (float4)1; }");
        Assert.Equal(2, ScriptWorkspace.ReadChanges(file).Length);
        File.WriteAllText(shaderPath, "invalid shader");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file));
        File.WriteAllText(shaderPath, shader.Source);
        File.WriteAllText(path, modified.Replace("Energy * 3", "Missing"));
        Assert.Contains("CS0103", Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file)).Message);
    }

    [AvaloniaFact]
    public void DetectsBothSidedConflictsAndPreservesUserProjectEditsBeforeWritingAnySource()
    {
        var a = Script("Code", true);
        var b = Script("Shader");
        var file = Project("冲突", a, b);
        var csproj = ScriptWorkspace.Export(file);
        var path = ScriptWorkspace.SourceFile(file, a.Id);
        var shader = ScriptWorkspace.SourceFile(file, b.Id);
        var original = File.ReadAllText(path);
        var local = Project("冲突", a with { Source = "return 7;" }, b with { Source = b.Source + "\n// 本地" });
        File.AppendAllText(shader, "\n// 外部");
        var originalLanguage = UiLanguage.Current;
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var conflict = Assert.Throws<IOException>(() => ScriptWorkspace.ReadChanges(local));
                Assert.Equal(string.Format(pack.Strings["ScriptSyncConflict"], b.Label, shader), conflict.Message);
            }
        }
        finally
        {
            UiLanguage.Use(originalLanguage);
        }
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.EndsWith("外部", File.ReadAllText(shader));
        File.WriteAllText(shader, b.Source);
        File.AppendAllText(csproj, "\n<!-- 手动引用 -->");
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.EndsWith("手动引用 -->", File.ReadAllText(csproj));
        Assert.Equal(original, File.ReadAllText(path));
        File.Delete(shader);
        Assert.Throws<FileNotFoundException>(() => ScriptWorkspace.ReadChanges(local));
    }

    [Fact]
    public void SameFolderProjectsAreIndependentAndEditedScriptsKeepTheirPathsAcrossRenames()
    {
        var a = Script("Code", true);
        var b = Script("Draw");
        var file = Project("甲", a, b);
        var second = Project("乙", a);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        var csproj = ScriptWorkspace.Export(file);
        Assert.NotEqual(csproj, ScriptWorkspace.Export(second));
        var original = ScriptWorkspace.SourceFile(file, a.Id);
        var retained = ScriptWorkspace.SourceFile(file, b.Id);
        var root = Path.GetDirectoryName(csproj)!;
        var settings = Directory.CreateDirectory(Path.Combine(root, ".idea")).FullName;
        var userFile = Path.Combine(settings, "user.xml");
        File.WriteAllText(userFile, "untouched");
        var label = "../坏/$([abc])&#;@(x)%(m)";
        file = Project("甲", a with { Label = label, Source = "return 5;" });
        ScriptWorkspace.Export(file);
        Assert.Equal(original, ScriptWorkspace.SourceFile(file, a.Id));
        Assert.Contains("return 5;", File.ReadAllText(original));
        Assert.Equal("untouched", File.ReadAllText(userFile));
        Assert.True(File.Exists(retained));
        var compile = Assert.Single(XDocument.Load(csproj).Descendants("Compile"));
        Assert.DoesNotMatch("[/@$%();&]", (string)compile.Attribute("Link")!);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        Assert.DoesNotContain("return 5;", File.ReadAllText(ScriptWorkspace.SourceFile(second, a.Id)));
    }

    [Theory]
    [InlineData("Code", false)]
    [InlineData("Code", true)]
    [InlineData("Draw", false)]
    [InlineData("Draw", true)]
    [InlineData("Shader", false)]
    public void PortableScriptRoundTripsWithoutOverwritingAnExistingFile(string kind, bool legacy)
    {
        var script = Script(kind, legacy);
        var path = Path.Combine(folder.FullName, kind == "Shader" ? "独立.hlsl" : "独立.cs");
        Assert.Equal(path, ScriptWorkspace.ExportScript(script, path));
        var copy = ScriptWorkspace.ImportScript(path);
        Assert.NotEqual(script.Id, copy.Id);
        Assert.Equal(script.Source, copy.Source);
        Assert.Equal(script.Kind, copy.Kind);
        Assert.Equal(script.Ports, copy.Ports);
        Assert.Equal("独立", copy.Label);
        File.WriteAllText(path, "outside");
        Assert.Throws<IOException>(() => ScriptWorkspace.ExportScript(script, path));
        Assert.Equal("outside", File.ReadAllText(path));
        ScriptWorkspace.ExportScript(script, path, overwrite: true);
        Assert.Equal(script.Source, ScriptWorkspace.ImportScript(path).Source);
    }

    [Fact]
    public void AcceptsStandaloneMembersAndOlderBodiesWithExplicitKind()
    {
        var path = Path.Combine(folder.FullName, "绘图.cs");
        var draw = Script("Draw");
        File.WriteAllText(path, draw.Source);
        Assert.Equal(draw.Kind, ScriptWorkspace.ImportScript(path).Kind);
        File.WriteAllText(path, Script("Draw", true).Source);
        Assert.Equal(draw.Kind, ScriptWorkspace.ImportScript(path, "Draw").Kind);
        File.WriteAllText(path, "public sealed class MyNode\n{\n" + draw.Source + "\n}");
        Assert.Equal(draw.Source, ScriptWorkspace.ImportScript(path).Source);
    }

    [Fact]
    public void SnippetWorkspaceRetainsLocalEditsWhenRuntimeAssembliesAreRenamed()
    {
        var script = Script("Code");
        var file = Project("Upgrade", script);
        var project = ScriptWorkspace.Export(file);
        var manifest = Path.Combine(Path.GetDirectoryName(project)!, "Caches", "IDE", "NanoVideo.Scripts.csproj.sync.json");
        var previous = File.ReadAllText(manifest)
            .Replace("lib/nv-core.dll", "lib/NanoVideo.Core.dll")
            .Replace("lib/nv-scripting.dll", "lib/NanoVideo.Scripting.dll");
        File.WriteAllText(manifest, previous);
        var source = ScriptWorkspace.SourceFile(file, script.Id);
        File.WriteAllText(source, File.ReadAllText(source).Replace("Energy * Energy", "Energy * 3"));

        var change = Assert.Single(ScriptWorkspace.ReadChanges(file));
        Assert.Contains("Energy * 3", change.Source);
        ScriptWorkspace.Export(file with { Document = ScriptAssets.Update(file.Document, change) });
        Assert.Contains("lib/nv-core.dll", File.ReadAllText(manifest));
        Assert.Contains("lib/nv-scripting.dll", File.ReadAllText(manifest));
    }

    [Fact]
    public void DamagedSyncStateAndUntrackedFilesDoNotBecomeManaged()
    {
        var script = Script("Code");
        var file = Project("记录", script);
        var path = ScriptWorkspace.SourceFile(file, script.Id);
        var root = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(root);
        File.WriteAllText(path, "外部文件");
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Equal("外部文件", File.ReadAllText(path));
        File.Delete(path);
        ScriptWorkspace.Export(file);
        var state = Path.Combine(root, "Caches", "IDE", "NanoVideo.Scripts.csproj.sync.json");
        File.WriteAllText(state, "{}");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.Export(file));
        Assert.Equal("{}", File.ReadAllText(state));
        File.WriteAllText(state, "invalid");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file));
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.Export(file));
    }

    [Fact]
    public void RefusesLinkedWorkspaceAndReferenceDirectoriesAndLinkedTargets()
    {
        var script = Script("Code");
        var file = Project("链接", script);
        var path = ScriptWorkspace.SourceFile(file, script.Id);
        var root = Path.GetDirectoryName(path)!;
        var other = Directory.CreateDirectory(Path.Combine(folder.FullName, "外部")).FullName;
        try
        {
            Directory.CreateSymbolicLink(root, other);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("此 Windows 用户没有创建符号链接的权限。");
        }
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(other));
        Directory.Delete(root);
        Directory.CreateDirectory(root);
        var lib = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Caches", "IDE")).FullName, "Lib");
        Directory.CreateSymbolicLink(lib, other);
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.Export(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(other));
        Directory.Delete(lib);
        ScriptWorkspace.Export(file);
        var target = Path.Combine(other, "original.cs");
        File.Move(path, target);
        File.CreateSymbolicLink(path, target);
        var original = File.ReadAllText(target);
        var local = Project("链接", script with { Source = "return 8;" });
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.Throws<IOException>(() => ScriptWorkspace.ExportScript(script, path, overwrite: true));
        Assert.Throws<IOException>(() => ScriptWorkspace.ReadChanges(file));
        Assert.Equal(original, File.ReadAllText(target));
        File.Delete(target);
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.False(File.Exists(target));
    }

    private ProjectFile Project(string name, params ScriptAsset[] scripts)
    {
        var doc = ProjectDocument.CreateDefault(name) with { Scripts = scripts };
        return new(Path.Combine(folder.FullName, name + ".nvproj"), doc);
    }

    private static ScriptAsset Script(string kind, bool legacy = false)
    {
        var node = NodeCatalog.Create(kind, 0, 0);
        var text = legacy || kind == "Shader" ? node.Source : ScriptLanguage.DefaultSource(kind);
        return new(node.Id, node.Kind, node.Label, text, node.Ports);
    }

    public void Dispose() => folder.Delete(true);
}
