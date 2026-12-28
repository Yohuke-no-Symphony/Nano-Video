using VisualMusic.Core.Frames;

namespace VisualMusic.Scripting.Tests;

public sealed class ScriptLanguageTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);
    private static readonly FrameContext frame = new(30, new(60));
    private const string SOURCE = """
        [Input("amp", "强度", 0.5)]
        [Range(0, 1)]
        public double Amp { get; set; }

        [Output("power", "能量")]
        public double Power { get; set; }

        [Output("ink", "着色")]
        public DrawCommand[] Ink { get; set; } = [];

        public void Evaluate(FrameContext frame)
        {
            Power = frame.TimeSeconds * Amp;
            Ink = [new DrawCommand(1, 2, (float)Power, 4, 0xFFFFFFFF)];
        }
        """;

    [Fact]
    public async Task RunsExplicitPortsByStableIdAndEnforcesInputRange()
    {
        var analysis = ScriptLanguage.Analyze(SOURCE);
        Assert.True(analysis.Success, string.Join("; ", analysis.Diagnostics.Select(item => item.Message)));
        Assert.Equal(["amp", "power", "ink"], analysis.Ports.Select(port => port.Id));
        Assert.Equal("Layer", analysis.Ports[2].ToNodePort().Type);
        await using var worker = new ScriptWorkerClient();
        var initial = await worker.ExecuteAsync(SOURCE, frame, timeout);
        Assert.True(initial.Success, string.Join("; ", initial.Diagnostics.Select(item => item.Message)));
        Assert.Equal(0.25, initial.Outputs["power"]);
        var inputs = new Dictionary<string, double> { ["amp"] = 0.75 };
        var mapped = await worker.ExecuteAsync(SOURCE, frame, inputs, timeout);
        Assert.Equal(0.375f, Assert.Single(mapped.Layers["ink"]).Width);
        inputs["amp"] = 2;
        Assert.False((await worker.ExecuteAsync(SOURCE, frame, inputs, timeout)).Success);
    }

    [Fact]
    public void StaticAnalysisDoesNotRunInitializersAndDiagnosesChangedCode()
    {
        var analysis = ScriptLanguage.Analyze(SOURCE + "\npublic double Test => throw new Exception();");
        Assert.True(analysis.Success);
        var duplicate = ScriptLanguage.Analyze(SOURCE.Replace("\"power\"", "\"amp\""));
        Assert.Contains(duplicate.Diagnostics, item => item.IsError && item.Id == "VM2001" && item.Line == 6);
        Assert.False(ScriptLanguage.Analyze(SOURCE.Replace("0.5", "5")).Success);
        var invalid = ScriptLanguage.Analyze(SOURCE.Replace("frame.TimeSeconds", "frame.Unknown"));
        Assert.Contains(invalid.Diagnostics, item => item.Id == "CS1061" && item.Line == 13 && item.Column == 19);
    }

    [Fact]
    public void CompletesUsingsTypesAndKeywordsBeforeTheFileIsFinished()
    {
        static ScriptCompletion[] Suggestions(string source) => ScriptLanguage.Complete(source, source.Length);

        Assert.Contains(Suggestions("us"), item => item.Name == "using");
        Assert.Contains(Suggestions("public sealed cl"), item => item.Name == "class");
        Assert.Contains(Suggestions("using Sys"), item => item.Name == "System");
        Assert.Contains(Suggestions("using System."), item => item.Name == "Collections");
        Assert.Contains(Suggestions("using System.Collections.Ge"), item => item.Name == "Generic");
        Assert.Contains(Suggestions("using static System.Ma"), item => item.Name == "Math");
        Assert.Contains(Suggestions("using System.Text;\nclass Probe { StringBu"), item => item.Name == "StringBuilder");
        Assert.Empty(Suggestions("// using Sys"));
        Assert.Empty(Suggestions("return \"class Sys"));
    }

    [Fact]
    public void OffersTypedMembersAndPreservesIdentityWhenEditingTheDeclaration()
    {
        const string TEXT = "return frame.Tim";
        Assert.Contains(ScriptLanguage.Complete(TEXT, TEXT.Length), item => item.Name == "TimeSeconds");
        var caret = SOURCE.IndexOf("frame.TimeSeconds", StringComparison.Ordinal) + "frame.".Length;
        Assert.Contains(ScriptLanguage.Complete(SOURCE, caret), item => item.Name == "SampleIndex");
        Assert.DoesNotContain(ScriptLanguage.Complete(SOURCE, caret), item => item.Name == "Power");
        var input = ScriptLanguage.Analyze(SOURCE).Ports[0];
        var updated = input with { Name = "重命名", DefaultValue = 0.2, Minimum = null, Maximum = null };
        var changed = ScriptLanguage.ChangePort(SOURCE, updated);
        Assert.Equal(updated, ScriptLanguage.Analyze(changed).Ports[0]);
        var grouped = SOURCE.Replace(")]\n[Range", "), Range");
        Assert.Equal(updated, ScriptLanguage.Analyze(ScriptLanguage.ChangePort(grouped, updated)).Ports[0]);
        var restored = ScriptLanguage.ChangePort(changed, input);
        Assert.Equal(input, ScriptLanguage.Analyze(restored).Ports[0]);
        var extra = ScriptLanguage.AddPort(restored, false);
        var added = ScriptLanguage.Analyze(extra);
        Assert.Equal(4, added.Ports.Length);
        Assert.Equal(3, ScriptLanguage.Analyze(ScriptLanguage.ChangePort(extra, added.Ports[0], remove: true)).Ports.Length);
    }

    [Theory]
    [InlineData("Draw", "return new DrawCommand(2, 4, 6, 8, 0xff00ff00);")]
    [InlineData("Code", "return energy * frame.TimeSeconds;")]
    public async Task ImportsLegacyBodiesAndRunsDefaults(string kind, string source)
    {
        var expanded = ScriptLanguage.ExpandMethodBody(source, kind);
        Assert.Contains(source, expanded);
        await using var worker = new ScriptWorkerClient();
        var first = await worker.ExecuteAsync(source, frame, 0.375, timeout);
        var second = await worker.ExecuteAsync(expanded, frame, 0.375, timeout);
        Assert.True(first.Success && second.Success);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(first.Commands, second.Commands);
        var result = await worker.ExecuteAsync(ScriptLanguage.DefaultSource(kind), frame, timeout);
        Assert.True(result.Success);
        Assert.Equal(1, result.Layers.Count + result.Outputs.Count);
    }
}
