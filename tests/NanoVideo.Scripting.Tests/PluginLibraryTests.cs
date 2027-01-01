using System.Diagnostics;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class PluginLibraryTests
{
    private static ScriptAsset Source(string path, string text) =>
        new(Guid.NewGuid(), "Code", Path.GetFileNameWithoutExtension(path), text, []) { Path = "Assets/" + path };

    [Fact]
    public void SelectionPrecedesCollisionDetectionAndSupportsBothNewAndLegacyAsmdefs()
    {
        var source = Source("Sample.cs", "public class Sample {}");
        var active = new ProjectResource(Guid.NewGuid(), "Assets/Here/Codec.dll")
        {
            Plugin = new() { Cpu = PluginLibraries.HostCpu, AssemblyName = "Codec" }
        };
        var away = active with
        {
            Id = Guid.NewGuid(), Path = "Assets/Away/Codec.dll",
            Plugin = active.Plugin with { Cpu = PluginLibraries.HostCpu == "X64" ? "Arm64" : "X64" }
        };
        var collision = away with { Plugin = active.Plugin };
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create([source], [active, collision]));
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create([source],
            [active, collision with { Path = "Assets/Away/Renamed.dll" }]));
        var group = Assert.Single(ScriptAssemblyPlan.Create([source], [away, active]));
        Assert.Equal(active, Assert.Single(group.Libraries));
        var disabled = active with { Plugin = active.Plugin with { AutoReference = false } };
        Assert.Empty(Assert.Single(ScriptAssemblyPlan.Create([source], [away, disabled])).Libraries);
        var definition = new ProjectResource(Guid.NewGuid(), "Assets/Code.asmdef",
            """{"name":"Code","precompiledReferences":["Codec.dll"]}""");
        Assert.Equal(disabled, Assert.Single(Assert.Single(ScriptAssemblyPlan.Create([source],
            [definition, away, disabled])).Libraries));
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create([source], [definition, away]));
        var empty = definition with { Source = """{"name":"Code","overrideReferences":true}""" };
        Assert.Empty(Assert.Single(ScriptAssemblyPlan.Create([source], [empty, active])).Libraries);
        var automatic = definition with
        {
            Source = """{"name":"Code","overrideReferences":false,"precompiledReferences":["Missing.dll"]}"""
        };
        Assert.Equal(active, Assert.Single(Assert.Single(ScriptAssemblyPlan.Create([source], [automatic, active])).Libraries));
    }

    [Fact]
    public void DesktopMarkupFollowsAssemblyReferenceAndIsNeverCompiledInWorkers()
    {
        var main = Source("Project.cs", "public class Project {}");
        var tools = Source("Tools/Panel.cs", "using Avalonia.Controls;");
        var toolbar = Source("Editor/Toolbar.axaml.cs", "using Avalonia.Controls;");
        var editor = Source("Editor/Options.cs", "public class Options {}");
        var window = new ProjectResource(Guid.NewGuid(), "Assets/Views/Panel.axaml", "<Panel/>");
        var bar = new ProjectResource(Guid.NewGuid(), "Assets/Editor/Toolbar.axaml", "<Toolbar/>");
        ProjectResource[] resources =
        [
            new(Guid.NewGuid(), "Assets/Tools/Tools.asmdef", """{"name":"Tools","enableAvalonia":true}"""),
            new(Guid.NewGuid(), "Assets/Views/Tools.asmref", """{"reference":"Tools"}"""), window, bar
        ];
        var groups = ScriptAssemblyPlan.Create([main, tools, toolbar, editor], resources);
        Assert.Equal(window, Assert.Single(groups.Single(group => group.Name == "Tools").AvaloniaResources));
        Assert.Contains(resources[1].Id, groups.Single(group => group.Name == "Tools").DefinitionIds);
        Assert.Equal(bar, Assert.Single(groups.Single(group => group.Scripts.Contains(toolbar)).AvaloniaResources));
        Assert.Contains(groups.Single(group => group.Scripts.Contains(editor)).Name,
            groups.Single(group => group.Scripts.Contains(toolbar)).References);
        Assert.All(groups.Where(group => group.EnableAvalonia), group => Assert.True(group.EditorOnly));
        Assert.Equal(main, Assert.Single(Assert.Single(ScriptAssemblyPlan.Create([main, tools, toolbar], resources, true)).Scripts));
    }

    [Fact]
    public async Task NativeCallUsesWorkerSnapshotAndSwitchesRevisionsWithoutRecompilingSource()
    {
        // Exercise both Darwin and ELF hosts when the native toolchain is available.
        if ((!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) || !File.Exists("/usr/bin/cc"))
        {
            return;
        }
        var root = Directory.CreateTempSubdirectory("nv-native-");
        try
        {
            var name = OperatingSystem.IsMacOS() ? "libnvtest.dylib" : "libnvtest.so";
            var file = new ProjectResource(Guid.NewGuid(), "Assets/Native/" + name);
            var editor = file with { Id = Guid.NewGuid(), Path = "Assets/Editor/" + name };
            Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.NativeLibraries([file, editor], false));
            Assert.Equal(file, Assert.Single(ScriptAssemblyPlan.NativeLibraries([file, editor], true)));
            var node = Source("CallNative.cs", """
                using NanoVideo.Core.Frames;
                using NanoVideo.Scripting;
                using System.Runtime.InteropServices;

                [NodeMenu("Tests/CallNative")]
                public sealed class CallNative
                {
                    [DllImport("nvtest")]
                    private static extern int ReadValue();

                    [Output("value", "Value")]
                    public double Value { get; set; }

                    public void Evaluate(FrameContext frame) => Value = ReadValue();
                }
                """);
            await using var worker = new ScriptWorkerClient();
            ProjectScripts? before = null;
            foreach (var expected in new[] { 45, 67 })
            {
                var source = Path.Combine(root.FullName, "lib.c");
                var output = Path.Combine(root.FullName, name);
                File.WriteAllText(source, $"int ReadValue(void) {{ return {expected}; }}");
                var start = new ProcessStartInfo("/usr/bin/cc") { UseShellExecute = false };
                start.ArgumentList.Add(OperatingSystem.IsMacOS() ? "-dynamiclib" : "-shared");
                start.ArgumentList.Add("-fPIC");
                start.ArgumentList.Add(source);
                start.ArgumentList.Add("-o");
                start.ArgumentList.Add(output);
                using var compiler = Process.Start(start)!;
                await compiler.WaitForExitAsync();
                Assert.Equal(0, compiler.ExitCode);
                var project = ProjectScripts.CompileProject([node], [file], _ => File.ReadAllBytes(output), true,
                    projectDirectory: root.FullName);
                Assert.True(project.Success, project.Message);
                File.Delete(output);
                if (before is not null)
                {
                    Assert.NotEqual(before.CacheKey, project.CacheKey);
                    Assert.Empty(project.RebuiltAssemblies);
                }
                worker.SetProject(project);
                var result = await worker.ExecuteAsync("", new(0, new(30)), TimeSpan.FromSeconds(15), scriptId: node.Id);
                Assert.Equal(expected, result.Value);
                before = project;
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
