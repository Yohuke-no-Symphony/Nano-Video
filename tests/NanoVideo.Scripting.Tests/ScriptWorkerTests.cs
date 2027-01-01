using NanoVideo.Core.Frames;

namespace NanoVideo.Scripting.Tests;

public sealed class ScriptWorkerTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(20);
    private static readonly FrameContext frame = new(30, new(60));

    [Fact]
    public async Task RunsInSeparateProcessAndEvaluatesFramesWithTheProjectClock()
    {
        await using var worker = new ScriptWorkerClient();
        var process = await worker.ExecuteAsync("return Environment.ProcessId;", frame, timeout);
        Assert.True(process.Success);
        Assert.NotEqual((double)Environment.ProcessId, process.Value);

        const string SOURCE = "Console.WriteLine(\"sample\"); return frame.TimeSeconds + energy;";
        var first = await worker.ExecuteAsync(SOURCE, frame, timeout);
        var second = await worker.ExecuteAsync(SOURCE, new(30, new(30000, 1001)), 2, timeout);
        Assert.Equal(0.5, first.Value);
        Assert.Equal(3.001, second.Value);
    }

    [Fact]
    public async Task ReturnsDrawingInCanvasCoordinates()
    {
        await using var worker = new ScriptWorkerClient();
        var result = await worker.ExecuteAsync("return new DrawCommand(frame.FrameIndex, 2, 3, 4, 0xFF336699);", frame, timeout);
        Assert.True(result.Success);
        Assert.Null(result.Value);
        Assert.Equal(new DrawCommand(30, 2, 3, 4, 0xFF336699), Assert.Single(result.Commands));
    }

    [Fact]
    public async Task WorkerPreservesSimpleAndStyledCommandsInTheSameLayer()
    {
        await using var worker = new ScriptWorkerClient();
        var result = await worker.ExecuteAsync("""
            return new DrawCommand[] {
                new(-1.25f, 0.01f, 12, 4, 0xF0123456) {
                    Shape = ShapeKind.Line, StrokeWidth = 0.125f, Rotation = 37.1f, Radius = 2, Additive = true },
                new(5, 6, 7, 8, 0xFF327654) { Shape = ShapeKind.Text, Content = "星云" }
            };
            """, frame, timeout);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(new DrawCommand(-1.25f, .01f, 12, 4, 0xF0123456)
        {
            Shape = ShapeKind.Line, StrokeWidth = .125f, Rotation = 37.1f, Radius = 2, Additive = true
        }, result.Commands[0]);
        Assert.Equal(new DrawCommand(5, 6, 7, 8, 0xFF327654)
        {
            Shape = ShapeKind.Text, Content = "星云"
        }, result.Commands[1]);
        Assert.Same(result.Commands, result.Layers["layer"]);
    }

    [Fact]
    public async Task DiagnosticsUseOneBasedPositionsInOriginalSource()
    {
        await using var worker = new ScriptWorkerClient();
        var result = await worker.ExecuteAsync("// 音符\r\nreturn missing;", frame, timeout);
        Assert.False(result.Success);
        var error = Assert.Single(result.Diagnostics, item => item.IsError);
        Assert.Equal("CS0103", error.Id);
        Assert.Equal(2, error.Line);
        Assert.Equal(8, error.Column);
        Assert.Equal(2, (await worker.ExecuteAsync("return 2;", frame, timeout)).Value);
    }

    [Fact]
    public async Task RecoversFromRuntimeErrorsAndUnexpectedWorkerExit()
    {
        await using var worker = new ScriptWorkerClient();
        var failed = await worker.ExecuteAsync("throw new InvalidOperationException(\"异常\");", frame, timeout);
        Assert.False(failed.Success);
        Assert.Equal("异常", Assert.Single(failed.Diagnostics).Message);
        Assert.False((await worker.ExecuteAsync("return double.NaN;", frame, timeout)).Success);
        var crashed = await worker.ExecuteAsync("Environment.Exit(23); return 0;", frame, timeout);
        Assert.Equal("VM1002", Assert.Single(crashed.Diagnostics).Id);
        Assert.Equal(7, (await worker.ExecuteAsync("return 7;", frame, timeout)).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptsBusyWorkerAndRestartsOnNextFrame(bool cancel)
    {
        await using var worker = new ScriptWorkerClient();
        const string SOURCE = "while (frame.FrameIndex == 0) { } return Environment.ProcessId;";
        var initial = await worker.ExecuteAsync(SOURCE, frame, timeout);
        Assert.True(initial.Success);
        using var cancellation = new CancellationTokenSource();
        var budget = TimeSpan.FromMilliseconds(150);
        var busy = worker.ExecuteAsync(SOURCE, new(0, frame.FrameRate), cancel ? timeout : budget, cancellation.Token);
        if (cancel)
        {
            cancellation.CancelAfter(budget);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => busy);
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => busy);
        }

        var next = await worker.ExecuteAsync(SOURCE, frame, timeout);
        Assert.True(next.Success);
        Assert.NotEqual(initial.Value, next.Value);
    }
}
