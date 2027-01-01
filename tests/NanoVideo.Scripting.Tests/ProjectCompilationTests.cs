using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class ProjectCompilationTests
{
    private const string COMMON = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Scripting;
        namespace Common;
        public enum Mode { Pulse, Flat }
        public interface ISource<T> { T Read(); }
        public readonly record struct Signal(double Value) : ISource<double>
        {
            public double Read() => Value;
        }
        public abstract class Motion<T> where T : ISource<double>
        {
            [Input("amp", "强度", 3)]
            public double Amp { get; set; }

            [Output("value", "数值")]
            public double Value { get; set; }

            public abstract void Evaluate(FrameContext frame);
        }
        public static class MathTools
        {
            public static double Pulse<T>(T input, Mode mode) where T : ISource<double> => input.Read() * 2;
        }
        """;
    private const string EFFECT = """
        using NanoVideo.Scripting;
        using NanoVideo.Core.Frames;
        using Common;
        namespace Show;

        [NodeMenu("舞台/章节/色彩")]
        public sealed class Star : Motion<Signal>
        {
            public override void Evaluate(FrameContext frame)
            {
                Value = MathTools.Pulse(new Signal(Amp), Mode.Pulse) + frame.TimeSeconds;
            }
        }
        """;

    [Fact]
    public async Task BuiltInComponentsAreAvailableToCompletionCompilationAndWorkerExecution()
    {
        const string DRAFT = "using NanoVideo.Core.Projects; class Test { int Run() => ComponentCatalog.Al";
        var completions = ScriptEditorModel.Create(DRAFT).Complete(DRAFT.Length);
        Assert.Contains(completions, item => item.Name == nameof(ComponentCatalog.All));

        const string SOURCE = "return ComponentCatalog.All.Count;";
        var node = Asset("Catalog", SOURCE) with { Path = null };
        var project = ProjectScripts.Compile([node]);
        Assert.True(project.Success, project.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project.Scripts);
        var result = await worker.ExecuteAsync(SOURCE, new FrameContext(0, new(60)),
            TimeSpan.FromSeconds(20), scriptId: node.Id);
        Assert.True(result.Success, string.Join(" ", result.Diagnostics.Select(item => item.Message)));
        Assert.Equal(ComponentCatalog.All.Count, result.Value);
    }

    [Fact]
    public async Task CompilesAcrossFilesWithInheritanceAndSwapsHelperVersion()
    {
        var node = Asset("效果", EFFECT);
        var helper = Asset("公共", COMMON);
        var compiled = ProjectScripts.Compile([node, helper], default);
        Assert.True(compiled.Success, compiled.Message);
        var definition = Assert.Single(compiled.Scripts, script => script.IsNode);
        Assert.Equal("舞台/章节/色彩", definition.MenuPath);
        Assert.Equal("Show.Star", definition.TypeName);
        Assert.Equal(["amp", "value"], definition.Ports.Select(item => item.Id));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled.Scripts);
        var frame = new FrameContext(30, new(60));
        var first = await worker.ExecuteAsync(EFFECT, frame, TimeSpan.FromSeconds(20), scriptId: node.Id);
        Assert.True(first.Success, string.Join(" ", first.Diagnostics.Select(item => item.Message)));
        Assert.Equal(6.5, first.Value);
        worker.SetProject([node, helper with { Source = COMMON.Replace("* 2", "* 4") }]);
        var second = await worker.ExecuteAsync(EFFECT, frame, TimeSpan.FromSeconds(20), scriptId: node.Id);
        Assert.Equal(12.5, second.Value);
    }

    [Fact]
    public async Task DifferentNodesRunInTheSameProjectAssembly()
    {
        var source = EFFECT.Replace("MathTools.Pulse(new Signal(Amp), Mode.Pulse) + frame.TimeSeconds",
            "GetType().Assembly.ManifestModule.ModuleVersionId.GetHashCode()");
        var first = Asset("效果", source);
        var second = Asset("衬底", source.Replace("class Star", "class Layer"));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([Asset("公共", COMMON), first, second]);
        var frame = new FrameContext(30, new(60));
        var a = await worker.ExecuteAsync("", frame, TimeSpan.FromSeconds(20), scriptId: first.Id);
        var b = await worker.ExecuteAsync("", frame, TimeSpan.FromSeconds(20), scriptId: second.Id);
        Assert.True(a.Success);
        Assert.True(b.Success);
        Assert.Equal(a.Value, b.Value);
    }

    [Fact]
    public void ReportsRealFilenameAndSpanForInvalidHelper()
    {
        var bad = Asset("共享", COMMON.Replace("* 2", "* MissingHelper"));
        var compiled = ProjectScripts.Compile([bad, Asset("节点", EFFECT)], default);
        Assert.False(compiled.Success);
        var error = Assert.Single(compiled.Diagnostics, d => d.Id == "CS0103");
        Assert.Equal(bad.Path, error.FilePath);
        Assert.Equal("MissingHelper".Length, error.Length);
        Assert.Equal("MissingHelper", bad.Source.Split('\n')[error.Line - 1].Substring(error.Column - 1, error.Length));
    }

    [Fact]
    public void CompletesDraftsAgainstOtherFilesWithoutChangingTheSavedCompilation()
    {
        var file = Asset("节点", EFFECT);
        var project = ProjectScripts.Compile([file, Asset("公共", COMMON)]);

        ScriptCompletion[] Complete(string draft) => project.GetEditorModel(file.Id, draft).Complete(draft.Length);

        Assert.Contains(Complete("using Com"), item => item.Name == "Common");
        Assert.Contains(Complete("using Alias = Common.Ma"), item => item.Name == "MathTools");
        Assert.Contains(Complete("using Common;\nclass Test : Mot"), item => item.Name == "Motion");
        Assert.Contains(Complete("class Test { Common.Sig"), item => item.Name == "Signal");
        Assert.Contains(Complete("using Common;\nclass Test { double Run() => MathTools.Pu"), item => item.Name == "Pulse");
        Assert.Contains(Complete("using Common;\ncl"), item => item.Name == "class");
        Assert.DoesNotContain(Complete("using Show;\nclass Test { Sta"), item => item.Name == "Star");
        Assert.DoesNotContain(Complete("using Common."), item => item.Name == "MathTools");
        Assert.Equal(EFFECT, project.Scripts[0].Source);
        Assert.True(project.Success, project.Message);
    }

    [Fact]
    public void HighlightsOnlyRealTokensAndFadesOnlyUnusedImportsInTheCurrentFile()
    {
        const string SOURCE = """
            using Common;
            using System.Text;
            namespace Show;
            /* using Fake;
               class Wrong */
            public sealed class @Glow
            {
                public Signal Read() => new Signal(1);
                public string Name => "class Glow";
            }
            """;
        var file = Asset("脚本", SOURCE);
        var project = ProjectScripts.Compile([file, Asset("公共", COMMON)]);
        var spans = project.GetEditorModel(file.Id, SOURCE).Highlight();
        string[] Tokens(ScriptHighlightKind kind) => spans.Where(span => span.Kind == kind)
            .Select(span => SOURCE.Substring(span.Start, span.Length)).ToArray();

        Assert.True(project.Success, project.Message);
        Assert.DoesNotContain(project.Diagnostics, item => item.Id == "CS8019");
        Assert.Contains("using", Tokens(ScriptHighlightKind.Keyword));
        Assert.Single(Tokens(ScriptHighlightKind.Keyword), text => text == "class");
        Assert.Contains("Common", Tokens(ScriptHighlightKind.Namespace));
        Assert.Contains("@Glow", Tokens(ScriptHighlightKind.Type));
        Assert.Contains("1", Tokens(ScriptHighlightKind.Number));
        Assert.Contains("Read", Tokens(ScriptHighlightKind.Method));
        Assert.Equal(2, Tokens(ScriptHighlightKind.Type).Count(text => text == "Signal"));
        Assert.Equal(["using System.Text;"], Tokens(ScriptHighlightKind.UnusedImport));
        Assert.Contains("\"class Glow\"", Tokens(ScriptHighlightKind.Literal));
        Assert.Contains("class Wrong", Assert.Single(Tokens(ScriptHighlightKind.Comment)));
    }

    [Fact]
    public void NodeContractErrorsPointToTheClassInsteadOfItsFirstImport()
    {
        var file = Asset("节点", "using NanoVideo.Scripting;\n[NodeMenu(\"Show/Star\")]\npublic class Star {}");
        var project = ProjectScripts.Compile([file]);
        Assert.Equal(["VM2002", "VM2003"], project.Diagnostics.Select(issue => issue.Id));
        Assert.All(project.Diagnostics, issue =>
            Assert.Equal((file.Path, 3, 14, 4), (issue.FilePath, issue.Line, issue.Column, issue.Length)));
    }

    [Fact]
    public void ReportsUnresolvedImportsAndDuplicateClassesOnTheirOwnIdentifiers()
    {
        var file = Asset("脚本", "using MissingLibrary;\nnamespace Show;\npublic class Star {}");
        var project = ProjectScripts.Compile([Asset("原始", "namespace Show; public class Star {}"), file]);
        var missing = Assert.Single(project.Diagnostics, item => item.Id == "CS0246");
        var duplicate = Assert.Single(project.Diagnostics, item => item.Id == "CS0101");
        Assert.Equal((file.Path, 1, 7, "MissingLibrary".Length), (missing.FilePath, missing.Line, missing.Column, missing.Length));
        Assert.Equal((file.Path, 3, 14, 4), (duplicate.FilePath, duplicate.Line, duplicate.Column, duplicate.Length));
    }

    [Fact]
    public void GeneratedAndLegacyScriptsCompileTogetherAndMenuIsMandatory()
    {
        var id = Guid.NewGuid();
        var blank = Asset("空白", ScriptLanguage.CreateClass("Code", "速度", id));
        var legacy = Asset("旧版本", "return energy + 1;") with { Path = null };
        var helper = Asset("没有标签", "public sealed class Helper { public int Value => 2; }");
        var compiled = ProjectScripts.Compile([blank, legacy, helper], default);
        Assert.True(compiled.Success, compiled.Message);
        Assert.Equal(2, compiled.Scripts.Count(s => s.IsNode));
        Assert.False(compiled.Scripts[^1].IsNode);
        Assert.Contains("Project Scripts/速度", compiled.Scripts[0].MenuPath);
        Assert.Contains("public sealed class", blank.Source);
        var updated = ScriptLanguage.AddPort(blank.Source, false, series: true);
        Assert.True(ScriptLanguage.Analyze(updated, default).Success);
        var invalid = ProjectScripts.Compile([blank with { Source = blank.Source.Replace("Project Scripts/速度", "a//b") }],
            default);
        Assert.False(invalid.Success);
        Assert.Contains(invalid.Diagnostics, item => item.Id == "VM2005");
    }

    private static ScriptAsset Asset(string name, string source) =>
        new(Guid.NewGuid(), "Code", name, source, []) { Path = $"Assets/Scripts/{name}.cs" };
}
