using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class ScriptAssemblyTests
{
    private const string NODE = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Scripting;
        [NodeMenu("Tests/Sample")]
        public sealed class Sample
        {
            [Output("value", "Value")]
            public double Value { get; set; }
            public void Evaluate(FrameContext frame) => Value = Helper.Value;
        }
        """;

    private static ScriptAsset Source(string path, string source) =>
        new(Guid.NewGuid(), "Code", Path.GetFileNameWithoutExtension(path), source, []) { Path = "Assets/" + path };

    [Fact]
    public void DuplicateTypeErrorsFollowInputOrderAcrossWorkerProcesses()
    {
        var first = Source("First.cs", "public class Duplicate {}");
        var second = Source("Second.cs", "public class Duplicate {}");
        foreach (var order in new[] { new[] { first, second }, new[] { second, first } })
        {
            var project = ProjectScripts.Compile(order);
            var error = Assert.Single(project.Diagnostics, diagnostic => diagnostic.Id == "CS0101");
            Assert.Equal(order[1].Id, error.ScriptId);
            Assert.Equal(order[1].Path, error.FilePath);
        }
    }

    [Fact]
    public async Task IncrementalAssemblyBuildReusesIndependentDllAndExecutesCompiledDependency()
    {
        var definition = new ProjectResource(Guid.NewGuid(), "Assets/Base/Base.asmdef", """{"name":"Shared","autoReferenced":false}""");
        ProjectResource[] resources =
        [
            definition,
            new(Guid.NewGuid(), "Assets/Other/Base.asmref", $$"""{"reference":"GUID:{{definition.Id:N}}"}"""),
            new(Guid.NewGuid(), "Assets/Effect/Effect.asmdef", """{"name":"Effect","references":["Shared"]}"""),
            new(Guid.NewGuid(), "Assets/Independent/Other.asmdef", """{"name":"Other","autoReferenced":false}"""),
            new(Guid.NewGuid(), "Assets/Tools/Tools.asmdef", """{"name":"Tools","includePlatforms":["Editor"]}""")
        ];
        var helper = Source("Other/Helper.cs", "public static class Helper { public static double Value => 17; }");
        var node = Source("Effect/Sample.cs", NODE);
        var other = Source("Independent/Unused.cs", "public class Other {}");
        var editor = Source("Tools/Tool.cs", "this editor source contains a compile error");
        ProjectScripts Build(ScriptAsset value) => ProjectScripts.CompileProject([value, node, other, editor],
            resources, null, true, CancellationToken.None);
        var first = Build(helper);
        Assert.True(first.Success, first.Message);
        Assert.Equal(3, first.AssemblyKeys.Count);
        Assert.DoesNotContain("Tools", first.AssemblyKeys.Keys);
        Assert.True(File.Exists(first.DebugSymbolsFor(node.Id)));
        Assert.NotEqual(first.DebugSymbolsFor(helper.Id), first.DebugSymbolsFor(node.Id));
        Assert.Null(first.DebugSymbolsFor(editor.Id));
        Assert.True(Build(helper).FromCache);
        Assert.Contains(first.GetEditorModel(node.Id, NODE).Highlight(), item => item.Length > 0);
        var second = Build(helper with { Source = helper.Source.Replace("17", "29") });
        Assert.True(second.Success, second.Message);
        Assert.Equal(["Shared", "Effect"], second.RebuiltAssemblies);
        Assert.Equal(first.AssemblyKeys["Other"], second.AssemblyKeys["Other"]);
        Assert.NotEqual(first.CacheKey, second.CacheKey);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(first);
        var frame = new FrameContext(0, new(30));
        var initial = await worker.ExecuteAsync("", frame, TimeSpan.FromSeconds(15), scriptId: node.Id);
        Assert.Equal(17, initial.Value);
        worker.SetProject(second);
        var changed = await worker.ExecuteAsync("", frame, TimeSpan.FromSeconds(15), scriptId: node.Id);
        Assert.Equal(29, changed.Value);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "Effect");
    }

    [Fact]
    public void DetectsInvalidReferencesCyclesAndEditorDependenciesWithoutCompilation()
    {
        ScriptAsset[] scripts = [Source("A/a.cs", "public class A {}"), Source("B/b.cs", "public class B {}")];
        var a = new ProjectResource(Guid.NewGuid(), "Assets/A/a.asmdef", """{"name":"A","references":["B"]}""");
        var b = new ProjectResource(Guid.NewGuid(), "Assets/B/b.asmdef", """{"name":"B","references":["A"]}""");
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create(scripts, [a, b]));
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create(scripts, [a]));
        Assert.Throws<InvalidDataException>(() => ScriptAssemblyPlan.Create(scripts,
            [a, b with { Source = """{"name":"B","includePlatforms":["Editor"]}""" }]));
        var failed = ProjectScripts.CompileProject(scripts, [a, b], null, false);
        Assert.False(failed.Success);
        Assert.Empty(failed.RebuiltAssemblies);
        Assert.Contains("A", failed.Message);
    }

    [Fact]
    public async Task ManagedReferencesAreReadFromSnapshotsAndValidatedBeforeLoading()
    {
        var dependency = Source("Library/Helper.cs", "public static class Helper { public static double Value => 41; }");
        var built = ProjectScripts.CompileProject([dependency],
            [new(Guid.NewGuid(), "Assets/Library/Library.asmdef", """{"name":"TestLibrary"}""")], null, true);
        Assert.True(built.Success, built.Message);
        var bytes = File.ReadAllBytes(Path.ChangeExtension(built.DebugSymbolsPath!, ".dll"));
        var node = Source("Sample.cs", NODE);
        ProjectResource[] inputs =
        [
            new(Guid.NewGuid(), "Assets/TestLibrary.dll"),
            new(Guid.NewGuid(), "Assets/Use.asmdef", """{"name":"Use","precompiledReferences":["TestLibrary.dll"]}""")
        ];
        var compiled = ProjectScripts.CompileProject([node], inputs, _ => bytes, true);
        Assert.True(compiled.Success, compiled.Message);
        var damaged = ProjectScripts.CompileProject([node], inputs, _ => [1, 2, 3], true);
        Assert.False(damaged.Success);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var result = await worker.ExecuteAsync("", new(0, new(30)), TimeSpan.FromSeconds(15), scriptId: node.Id);
        Assert.Equal(41, result.Value);
    }
}
