using VisualMusic.Core.Frames;

namespace VisualMusic.Scripting.Tests;

public sealed class ScriptSeriesTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(20);
    private static readonly FrameContext frame = new(30, new(60));
    private const string SOURCE = """
        [Input("series", "频谱")]
        public float[] Spectrum { get; set; } = [];

        [Input("wave", "波形")]
        public float[] Waveform { get; set; } = [42];

        [Input("energy", "能量", 2)]
        public double Gain { get; set; }

        [Output("sum", "和值")]
        public double Sum { get; set; }

        [Output("layer", "图层")]
        public DrawCommand[] Layer { get; set; } = [];

        public void Evaluate(FrameContext frame)
        {
            Sum = Gain * Spectrum.Sum() + Waveform.Sum();
            Layer = [new DrawCommand(Spectrum.Length, Waveform.Length,
                Spectrum.FirstOrDefault(), (float)frame.TimeSeconds, 0xFFFFFFFF)];
        }
        """;

    [Fact]
    public async Task MultipleSeriesAndNumbersAreIsolatedByPortAndByFrame()
    {
        await using var worker = new ScriptWorkerClient();
        Dictionary<string, float[]> series = new() { ["wave"] = [-0.25f, 0.5f], ["series"] = [0.5f, 1.5f, 0.25f] };
        Dictionary<string, double> inputs = new() { ["energy"] = 4 };
        var pending = worker.ExecuteAsync(SOURCE, frame, inputs, timeout, series: series);
        series["series"][0] = 100;
        series.Clear();
        var result = await pending;
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(item => item.Message)));
        Assert.Equal(9.25, result.Outputs["sum"]);
        Assert.Equal(new DrawCommand(3, 2, 0.5f, 0.5f, 0xFFFFFFFF), Assert.Single(result.Layers["layer"]));
        var unconnected = await worker.ExecuteAsync(SOURCE, frame, timeout);
        Assert.True(unconnected.Success);
        Assert.Equal(0, unconnected.Outputs["sum"]);
        Assert.Equal(new DrawCommand(0, 0, 0, 0.5f, 0xFFFFFFFF), Assert.Single(unconnected.Layers["layer"]));
        series["series"] = [2];
        var gain = await worker.ExecuteAsync(SOURCE, frame, 1.5, timeout, series: series);
        Assert.Equal(3, gain.Outputs["sum"]);
        Assert.Equal(4, (await worker.ExecuteAsync(SOURCE, frame, timeout, series: series)).Outputs["sum"]);
    }

    [Fact]
    public async Task RejectsNonFiniteSeriesBeforeSendingToWorker()
    {
        await using var worker = new ScriptWorkerClient();
        Dictionary<string, float[]> series = new() { ["series"] = [float.NaN] };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => worker.ExecuteAsync(SOURCE, frame, timeout, series: series));
    }

    [Fact]
    public void AddRenameAndRemovePreserveSeriesAndOtherInputs()
    {
        var analysis = ScriptLanguage.Analyze(SOURCE);
        Assert.True(analysis.Success);
        var input = analysis.Ports[0];
        Assert.Equal("Series", input.ToNodePort().Type);
        Assert.False(input.IsNumericInput);
        Assert.False(input.IsOutput);
        Assert.True(analysis.Ports[2].IsNumericInput);
        var renamed = ScriptLanguage.ChangePort(SOURCE, input with { Name = "双窗频谱" });
        Assert.Contains("[Input(\"series\", \"双窗频谱\")]", renamed);
        Assert.True(ScriptLanguage.Analyze(renamed).Success);
        var extra = ScriptLanguage.AddPort(renamed, false, series: true);
        var added = ScriptLanguage.Analyze(extra);
        Assert.True(added.Success);
        Assert.Equal("Series", added.Ports[0].Type);
        Assert.Equal("series", added.Ports[1].Id);
        var removed = ScriptLanguage.ChangePort(extra, added.Ports[0], remove: true);
        Assert.Equal(ScriptLanguage.Analyze(renamed).Ports, ScriptLanguage.Analyze(removed).Ports);
        Assert.Throws<ArgumentException>(() => ScriptLanguage.AddPort(renamed, true, series: true));
    }

    [Theory]
    [InlineData("[Input(\"id\", \"输入\", 0)]", "float[]")]
    [InlineData("[Input(\"id\", \"输入\"), Range(0, 1)]", "float[]")]
    [InlineData("[Input(\"id\", \"输入\")]", "float[,]")]
    [InlineData("[Input(\"id\", \"输入\")]", "float[][]")]
    [InlineData("[Input(\"id\", \"输入\")]", "double[]")]
    [InlineData("[Output(\"id\", \"输出\")]", "float[]")]
    public void RejectsInvalidSeriesDeclaration(string attributes, string type)
    {
        var source = $"{attributes}\npublic {type} Invalid {{ get; set; }}\n" + SOURCE;
        var analysis = ScriptLanguage.Analyze(source);
        Assert.False(analysis.Success);
        Assert.Contains(analysis.Diagnostics, item => item.Id == "VM2001" && item.Line == 2 && item.IsError);
    }
}
