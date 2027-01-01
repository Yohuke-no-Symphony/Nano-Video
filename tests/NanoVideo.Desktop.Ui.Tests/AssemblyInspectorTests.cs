using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssemblyInspectorTests
{
    [AvaloniaFact]
    public void DraftCanRevertOrCommitGuidReferencesWithoutLosingCustomFields()
    {
        var dependency = new ProjectResource(Guid.NewGuid(), "Assets/Common/Common.asmdef", """{"name":"Shared"}""");
        var owner = new ProjectResource(Guid.NewGuid(), "Assets/Effects/Effect.asmdef", """{"name":"Effect","custom":7}""");
        var document = ProjectDocument.CreateDefault("Modules") with
        {
            Scripts =
            [
                new(Guid.NewGuid(), "Code", "Test", "class Test {}", []) { Path = "Assets/Common/Test.cs" },
                new(Guid.NewGuid(), "Code", "Effect", "class Effect {}", []) { Path = "Assets/Effects/Effect.cs" }
            ],
            Resources = [owner, dependency]
        };
        string? saved = null;
        var model = new AssemblyInspectorViewModel(document, owner, text => saved = text);
        var view = new AssemblyInspectorView { DataContext = model };
        var window = new Window { Content = view, Width = 290, Height = 470 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var name = view.FindControl<TextBox>("AssemblyName")!;
            Assert.Equal("Effect", name.Text);
            name.Text = "Changed";
            Assert.Equal("Changed", model.Name);
            Assert.Null(saved);
            view.FindControl<Button>("AssemblyRevert")!.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Effect", name.Text);
            Assert.Single(model.References).Selected = true;
            model.Editor = true;
            view.FindControl<Button>("AssemblyApply")!.Command!.Execute(null);
            using var json = JsonDocument.Parse(Assert.IsType<string>(saved));
            Assert.Equal(7, json.RootElement.GetProperty("custom").GetInt32());
            Assert.Equal("Editor", json.RootElement.GetProperty("includePlatforms")[0].GetString());
            Assert.Equal($"GUID:{dependency.Id:N}", json.RootElement.GetProperty("references")[0].GetString());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EditorOnlyAssemblyProvidesToolsToTheWorkbench()
    {
        var source = """
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;
            [EditorTool("Tools/Locate")]
            public sealed class Locate
            {
                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    return EditorChangeSet.Empty(snapshot);
                }
            }
            """;
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Locate", source, []) { Path = "Assets/Tools/Locate.cs" };
        var project = ProjectDocument.CreateDefault("Tools") with
        {
            Resources = [new(Guid.NewGuid(), "Assets/Tools/Tools.asmdef", """{"name":"Tools","includePlatforms":["Editor"]}""")],
            Scripts = [helper]
        };
        await using var app = new McpStudioFixture(project, trustFixture: true);
        await app.Studio.RunEditorToolAsync(helper.Id).WaitAsync(TimeSpan.FromSeconds(25), TestContext.Current.CancellationToken);
        Assert.False(app.Studio.Modified);
    }

    [Fact]
    public void LastSuccessfulVersionUsesVerifiedLibraryBytesAcrossRestarts()
    {
        var folder = Directory.CreateTempSubdirectory("NanoVideo-Build-");
        try
        {
            var library = new ProjectResource(Guid.NewGuid(), "Assets/Tools.dll");
            var document = ProjectDocument.CreateDefault("Modules") with
            {
                Resources = [library, new(Guid.NewGuid(), "Assets/Common.asmdef",
                    """{"name":"Common","precompiledReferences":["Tools.dll"]}""")],
                Scripts = [new(Guid.NewGuid(), "Code", "Effect", "class Effect {}", []) { Path = "Assets/Effect.cs" }]
            };
            var file = new ProjectFile(Path.Combine(folder.FullName, "Modules.nvproj"), document);
            var bytes = File.ReadAllBytes(typeof(AssemblyInspectorTests).Assembly.Location);
            var version = ScriptVersion.Compile(document.Scripts, TestContext.Current.CancellationToken,
                resources: document.Resources, projectDirectory: file.DirectoryPath, libraryReader: _ => bytes);
            Assert.True(version.Success, version.Build.Message);
            LastScriptBuild.Save(folder.FullName, file, version);
            var restored = Assert.IsType<ScriptVersion>(LastScriptBuild.Load(folder.FullName, file));
            Assert.Equal(version.Build.CacheKey, restored.Build.CacheKey);
            Assert.True(restored.Build.FromCache);
            var cached = Assert.Single(Directory.EnumerateFiles(Path.Combine(folder.FullName, "script-versions", "libraries"), "*.dll"));
            File.WriteAllBytes(cached, [0]);
            Assert.Null(LastScriptBuild.Load(folder.FullName, file));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void IdeSolutionUsesTheRuntimeAssemblyOwnersAndPreservesModifiedProjects()
    {
        var folder = Directory.CreateTempSubdirectory("NanoVideo-Ide-");
        try
        {
            var shared = new ProjectResource(Guid.NewGuid(), "Assets/Common/Common.asmdef", """{"name":"Shared"}""");
            var document = ProjectDocument.CreateDefault("Modules") with
            {
                Resources = [shared, new(Guid.NewGuid(), "Assets/Extra/More.asmref", """{"reference":"Shared"}""")],
                Scripts =
                [
                    new(Guid.NewGuid(), "Code", "Test", "public class Test {}", []) { Path = "Assets/Extra/Test.cs" },
                    new(Guid.NewGuid(), "Code", "Effect", "class Effect : Test {}", []) { Path = "Assets/Effect.cs" }
                ]
            };
            var file = new ProjectFile(Path.Combine(folder.FullName, "Modules.nvproj"), document);
            var main = ScriptWorkspace.UpdateProject(file);
            var module = Path.Combine(folder.FullName, "Modules.Shared.csproj");
            Assert.Equal("Modules.Shared.csproj", (string?)XDocument.Load(main).Descendants("ProjectReference").Single().Attribute("Include"));
            Assert.Equal("Assets/Extra/Test.cs", (string?)XDocument.Load(module).Descendants("Compile").Single().Attribute("Include"));
            Assert.Contains("Modules.Shared.csproj", File.ReadAllText(ScriptWorkspace.SolutionPath(file)));
            File.AppendAllText(module, "<!-- custom -->");
            Assert.Throws<IOException>(() => ScriptWorkspace.UpdateProject(file));
            Assert.EndsWith("<!-- custom -->", File.ReadAllText(module));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
