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
    public void ForcedImportsRecompileOwnersAndTransitiveConsumersOnly()
    {
        var root = Directory.CreateTempSubdirectory("NanoVideo-Force-");
        try
        {
            var shared = new ProjectResource(Guid.NewGuid(), "Assets/Base/Shared.asmdef", """{"name":"Shared"}""");
            var alias = new ProjectResource(Guid.NewGuid(), "Assets/Other/Base.asmref", $$"""{"reference":"GUID:{{shared.Id:N}}"}""");
            var effect = new ProjectResource(Guid.NewGuid(), "Assets/Effect/Effect.asmdef", """{"name":"Effect","references":["Shared"]}""");
            var consumer = new ProjectResource(Guid.NewGuid(), "Assets/Consumer/Consumer.asmdef", """{"name":"Consumer","references":["Effect"]}""");
            var other = new ProjectResource(Guid.NewGuid(), "Assets/Independent/Other.asmdef", """{"name":"Other"}""");
            var helper = Source("Other/Helper.cs", "public static class Helper { public static double Value => 17; }");
            var node = Source("Effect/Sample.cs", NODE);
            var view = Source("Consumer/View.cs", "public class View {}");
            var independent = Source("Independent/Unused.cs", "public class Unused {}");
            ProjectScripts Build(params Guid[] ids) => ProjectScripts.CompileProject([helper, node, view, independent],
                [shared, alias, effect, consumer, other], null, true, projectDirectory: root.FullName, force: ids.ToHashSet());
            var initial = Build();
            Assert.True(initial.Success, initial.Message);
            Assert.True(Build().FromCache);
            Assert.True(Build(Guid.NewGuid()).FromCache);
            foreach (var id in new[] { helper.Id, shared.Id, alias.Id })
            {
                var rebuilt = Build(id);
                Assert.Equal(initial.CacheKey, rebuilt.CacheKey);
                Assert.Equal(["Shared", "Effect", "Consumer"], rebuilt.RebuiltAssemblies);
            }
            Assert.Equal(["Effect", "Consumer"], Build(node.Id).RebuiltAssemblies);
            Assert.True(Build().FromCache);
        }
        finally
        {
            root.Delete(true);
        }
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
        var automatic = ProjectScripts.CompileProject([node], [inputs[0]], _ => bytes, true);
        Assert.True(automatic.Success, automatic.Message);
        var missing = ProjectScripts.CompileProject([node], [inputs[0] with { Plugin = new() { AutoReference = false } }],
            _ => throw new InvalidOperationException("An excluded library was read"), true);
        Assert.False(missing.Success);
        var reimport = ProjectScripts.CompileProject([node], inputs, _ => bytes, true, force: new HashSet<Guid> { inputs[0].Id });
        Assert.Equal(["Use"], reimport.RebuiltAssemblies);
        Assert.Equal(compiled.CacheKey, reimport.CacheKey);
        var damaged = ProjectScripts.CompileProject([node], inputs, _ => [1, 2, 3], true);
        Assert.False(damaged.Success);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var result = await worker.ExecuteAsync("", new(0, new(30)), TimeSpan.FromSeconds(15), scriptId: node.Id);
        Assert.Equal(41, result.Value);
        worker.SetProject(automatic);
        var second = await worker.ExecuteAsync("", new(0, new(30)), TimeSpan.FromSeconds(15), scriptId: node.Id);
        Assert.Equal(41, second.Value);
    }
}
