using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class ScriptVectorTests
{
    private static readonly FrameContext frame = new(1, new(60));
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(20);
    private const string SOURCE = """
        [Input("position", "位置", 3, -1)]
        [Range(-4, 4)]
        public Vector2 Position { get; set; }
        [Input("offset", "偏移")]
        public Vector2 Offset { get; set; }
        [Output("result", "结果")]
        public Vector2 Result { get; set; }
        public void Evaluate(FrameContext frame)
        {
            Result = Position + Offset;
        }
        """;

    [Fact]
    public void ScriptPortsPreserveVectorDefaultsAndIdentityWhenEditing()
    {
        var analysis = ScriptLanguage.Analyze(SOURCE);
        Assert.True(analysis.Success, string.Join(", ", analysis.Diagnostics.Select(d => d.Message)));
        var input = analysis.Ports[0];
        Assert.Equal(new Vector2(3, -1), input.ToNodePort().VectorDefaultValue);
        Assert.Equal(-4, input.ToNodePort().Minimum);
        Assert.Equal(4, input.ToNodePort().Maximum);
        Assert.Equal(new Vector2(), analysis.Ports[1].ToNodePort().VectorDefaultValue);
        Assert.Null(analysis.Ports[2].ToNodePort().VectorDefaultValue);
        var changed = input with { Name = "原点", VectorDefaultValue = new(1.5, 2.5) };
        var source = ScriptLanguage.ChangePort(SOURCE, changed);
        Assert.Equal(changed, ScriptLanguage.Analyze(source).Ports[0]);
        var fullClass = ScriptLanguage.CreateClass("Code", "Offset", Guid.NewGuid())
            .Replace("using NanoVideo.Core.Projects;", "");
        var withInput = ScriptLanguage.AddPort(fullClass, false, vector: true);
        var withOutput = ScriptLanguage.AddPort(withInput, true, vector: true);
        var updated = ScriptLanguage.Analyze(withOutput);
        Assert.True(updated.Success, string.Join(", ", updated.Diagnostics.Select(d => d.Message)));
        Assert.Equal("Vector2", updated.Ports[0].Type);
        Assert.True(updated.Ports[0].IsOutput);
        Assert.True(updated.Ports[1].IsVectorInput);
        Assert.DoesNotContain(ScriptLanguage.Analyze(ScriptLanguage.ChangePort(withOutput, updated.Ports[0], true)).Ports,
            p => p.Id == updated.Ports[0].Id);
    }

    [Theory]
    [InlineData("3, -1", "3, 7")]
    [InlineData("3, -1", "3, double.NaN")]
    [InlineData("3, -1", "3")]
    [InlineData("Vector2 Position", "double Position")]
    [InlineData("\"offset\"", "\"position.X\"")]
    public void RejectsInvalidVectorDefault(string old, string replacement)
    {
        Assert.Contains(ScriptLanguage.Analyze(SOURCE.Replace(old, replacement)).Diagnostics, d => d.Id == "VM2001");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkerReadsVectorsByIdAndRestoresUnconnectedDefaults(bool project)
    {
        await using var worker = new ScriptWorkerClient();
        Guid? scriptId = null;
        if (project)
        {
            scriptId = Guid.NewGuid();
            worker.SetProject([new(scriptId.Value, "Code", "Move", SOURCE, [])]);
        }
        var inputs = new Dictionary<string, Vector2> { ["offset"] = new(0.25, 8.5) };
        var pending = worker.ExecuteAsync(SOURCE, frame, timeout, scriptId: scriptId, vectors: inputs);
        inputs.Clear();
        var result = await pending;
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(new Vector2(3.25, 7.5), result.Vectors["result"]);
        var defaults = await worker.ExecuteAsync(SOURCE, frame, timeout, scriptId: scriptId);
        Assert.Equal(new Vector2(3, -1), defaults.Vectors["result"]);
        inputs["position"] = new(2, -5);
        var invalid = await worker.ExecuteAsync(SOURCE, frame, timeout, scriptId: scriptId, vectors: inputs);
        Assert.Contains(invalid.Diagnostics, d => d.Id == "VM1004");
        inputs["position"] = new(double.PositiveInfinity, 1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            worker.ExecuteAsync(SOURCE, frame, timeout, scriptId: scriptId, vectors: inputs));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreeAxisPortsKeepDefaultsLimitsIdentityAndSnapshotAllChannels(bool project)
    {
        var source = SOURCE.Replace("Vector2", "Vector3").Replace("3, -1", "3, -1, 2");
        var analysis = ScriptLanguage.Analyze(source);
        Assert.True(analysis.Success, string.Join(", ", analysis.Diagnostics.Select(d => d.Message)));
        var input = analysis.Ports[0];
        Assert.True(input.IsVectorInput);
        Assert.Equal(new PropertyValue(3, -1, 2), input.ToNodePort().ExtendedDefaultValue);
        var changed = input with { Name = "原点", ExtendedDefaultValue = new(1, 2, -3) };
        source = ScriptLanguage.ChangePort(source, changed);
        Assert.Equal(changed, ScriptLanguage.Analyze(source).Ports[0]);
        Assert.False(ScriptLanguage.Analyze(source.Replace("1, 2, -3", "1, 2, 9")).Success);
        var extra = ScriptLanguage.AddPort(source, true, vector: true, vectorDimensions: 3);
        Assert.Contains(ScriptLanguage.Analyze(extra).Ports, p => p.IsOutput && p.Type == "Vector3" && p.Id != "result");

        await using var worker = new ScriptWorkerClient();
        Guid? scriptId = null;
        if (project)
        {
            scriptId = Guid.NewGuid();
            worker.SetProject([new(scriptId.Value, "Code", "Move", source, [])]);
        }
        var inputs = new Dictionary<string, Vector3> { ["offset"] = new(.5, -4, 10) };
        var pending = worker.ExecuteAsync(source, frame, timeout, scriptId: scriptId, vectors3: inputs);
        inputs.Clear();
        var result = await pending;
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(new Vector3(1.5, -2, 7), result.Vectors3["result"]);
        var defaults = await worker.ExecuteAsync(source, frame, timeout, scriptId: scriptId);
        Assert.Equal(new Vector3(1, 2, -3), defaults.Vectors3["result"]);
        inputs["position"] = new(0, 0, 5);
        var invalid = await worker.ExecuteAsync(source, frame, timeout, scriptId: scriptId, vectors3: inputs);
        Assert.Contains(invalid.Diagnostics, d => d.Id == "VM1004");
        inputs["position"] = new(0, 0, double.NaN);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            worker.ExecuteAsync(source, frame, timeout, scriptId: scriptId, vectors3: inputs));
    }

    [Fact]
    public async Task ScriptCanUseFrameAnchorAsAVectorWithoutCastingLegacyFloatCoordinates()
    {
        await using var worker = new ScriptWorkerClient();
        var source = SOURCE.Replace("Position + Offset", "frame.Anchor + Position");
        var result = await worker.ExecuteAsync(source, frame with { Anchor = new(.25f, .75f) }, timeout);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(new Vector2(3.25, -.25), result.Vectors["result"]);
    }

    [Fact]
    public async Task NonFiniteVectorOutputIsDiagnosedInsideWorker()
    {
        await using var worker = new ScriptWorkerClient();
        var failure = await worker.ExecuteAsync(SOURCE.Replace("Position + Offset", "new Vector2(0, double.NaN)"), frame, timeout);
        Assert.Contains(failure.Diagnostics, d => d.Id == "VM1001");
        Assert.True((await worker.ExecuteAsync(SOURCE, frame, timeout)).Success);
    }
}
