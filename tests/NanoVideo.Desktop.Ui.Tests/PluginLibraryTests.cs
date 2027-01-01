using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PluginLibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-plugins-");

    [AvaloniaFact]
    public void InspectorAppliesConstraintsAndBrowsesPluginTypesWithoutLoadingTheAssembly()
    {
        var source = new ScriptAsset(Guid.NewGuid(), "Code", "Settings", """
            using NanoVideo.Scripting;
            namespace StudioDemo;

            [ProjectSettings("Demo/Options")]
            public sealed class Options { }
            public sealed class Library { }
            internal sealed class Hidden { }
            """, []) { Path = "Assets/Settings.cs" };
        var build = ProjectScripts.CompileProject([source],
            [new(Guid.NewGuid(), "Assets/Library.asmdef", """{"name":"SamplePlugin"}""")], null, false,
            projectDirectory: root.FullName);
        Assert.True(build.Success, build.Message);
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Inspector"));
        var path = Path.Combine(file.DirectoryPath, "Assets", "SamplePlugin.dll");
        File.WriteAllBytes(path, Assert.Single(build.AssemblyImages).Image.ToArray());
        file = AssetDatabase.Refresh(file);
        var tree = new AssetTreeViewModel();
        tree.SetContext(file.Document, file);
        var resource = Assert.Single(file.Document.Resources, item => item.Name == "SamplePlugin.dll");
        var binary = Assert.IsType<AssetTreeRow>(tree.Find(resource.Id));
        var settings = Assert.Single(binary.Children);
        Assert.True(settings.ReadOnly);
        Assert.Equal("Options", settings.Name);
        Assert.Equal(binary.Id, settings.ParentAssetId);
        string? opened = null;
        tree.PluginTypeRequested += item => opened = item.PluginType?.FullName;
        tree.Activate(settings);
        Assert.Equal("StudioDemo.Options", opened);
        tree.Selected = binary;
        PluginImportSettings? saved = null;
        var model = new PluginInspectorViewModel(resource, false, show => tree.ShowPluginTypes(binary.Id, show), result => saved = result);
        var view = new PluginInspectorView { DataContext = model };
        var window = new Window { Content = view, Width = 345, Height = 720 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var showAll = view.FindControl<CheckBox>("PluginShowTypes")!;
            Assert.False(model.Apply.CanExecute(null));
            showAll.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.False(model.Apply.CanExecute(null));
            Assert.Equal(["Library", "Options"], binary.Children.Select(child => child.Name));
            Assert.Equal(settings.Id, binary.Children.Single(child => child.Name == "Options").Id);
            Assert.Single(binary.DescendantsAndSelf());
            showAll.IsChecked = false;
            Assert.Single(binary.Children);
            var cpu = view.FindControl<ComboBox>("PluginCpu")!;
            var os = view.FindControl<ComboBox>("PluginSystem")!;
            cpu.SelectedIndex = 1;
            os.SelectedIndex = 1;
            Assert.True(model.Apply.CanExecute(null));
            Assert.Null(saved);
            view.FindControl<Button>("PluginRevert")!.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, cpu.SelectedIndex);
            Assert.Equal(0, os.SelectedIndex);
            Assert.False(model.Apply.CanExecute(null));
            cpu.SelectedIndex = 2;
            os.SelectedIndex = 2;
            view.FindControl<CheckBox>("PluginAutoReference")!.IsChecked = false;
            view.FindControl<Button>("PluginApply")!.Command!.Execute(null);
            Assert.Equal("Windows", saved!.OperatingSystem);
            Assert.Equal("X64", saved.Cpu);
            Assert.False(saved.AutoReference);
            Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "SamplePlugin");
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void IdeUsesPlatformAndOverrideReferencesFromTheCompilationPlan()
    {
        var active = new ProjectResource(Guid.NewGuid(), "Assets/Here/Codec.dll") { Plugin = new() { Cpu = PluginLibraries.HostCpu } };
        var excluded = new ProjectResource(Guid.NewGuid(), "Assets/Away/Codec.dll")
        {
            Plugin = new() { Cpu = PluginLibraries.HostCpu == "X64" ? "Arm64" : "X64" }
        };
        var document = ProjectDocument.CreateDefault("Tools") with
        {
            Resources =
            [
                active, excluded, new(Guid.NewGuid(), "Assets/Project.asmdef", """{"name":"Project"}"""),
                new(Guid.NewGuid(), "Assets/Empty/Ignore.asmdef", """{"name":"Ignore","overrideReferences":true}""")
            ],
            Scripts =
            [
                new(Guid.NewGuid(), "Code", "Sample", "public class Sample {}", []) { Path = "Assets/Sample.cs" },
                new(Guid.NewGuid(), "Code", "Ignored", "public class Ignored {}", []) { Path = "Assets/Empty/Ignored.cs" }
            ]
        };
        var file = new ProjectFile(Path.Combine(root.FullName, "Tools.nvproj"), document);
        ScriptWorkspace.UpdateProject(file);
        string[] Libraries(string group) => XDocument.Load(Path.Combine(root.FullName, $"Tools.{group}.csproj"))
            .Descendants("Reference").Attributes("HintPath").Select(element => element.Value)
            .Where(value => value.EndsWith("Codec.dll", StringComparison.Ordinal)).ToArray();
        Assert.Equal(active.Path, Assert.Single(Libraries("Project")));
        Assert.Empty(Libraries("Ignore"));
    }

    public void Dispose() => root.Delete(true);
}
