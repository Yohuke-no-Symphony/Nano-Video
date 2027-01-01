using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class ComponentBatchWorkerTests : IDisposable
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-batch-worker-");
    private string Trace => Path.Combine(directory.FullName, "executed.txt");

    private ScriptAsset Source(string name, int factor = 1) => new(Guid.NewGuid(), "Code", name, $$"""
        using System;
        using System.IO;
        using System.Text;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [AddComponentMenu("Motion/{{name}}")]
        public sealed class {{name}} : IComponentPreparation
        {
            private int calls;
            [Input("gain", "Gain"), Range(0, 100)]
            public double Gain { get; set; }
            [Output("value", "Value")]
            public double Value { get; private set; }
            [Output("times", "Times")]
            public Vector3 Times { get; private set; }

            public IDisposable Prepare(ComponentPreparationContext context)
            {
                return new MemoryStream(Encoding.UTF8.GetBytes(context.InstanceId + "/" +
                    context.ObjectId + "/" + context.InstancePath));
            }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                if (inputs.Resources is not MemoryStream resource || Encoding.UTF8.GetString(resource.ToArray()) !=
                    inputs.InstanceId + "/" + inputs.ObjectId + "/" + inputs.InstancePath)
                {
                    throw new InvalidOperationException("wrong preparation scope");
                }
                File.AppendAllText({{JsonSerializer.Serialize(Trace)}}, inputs.InstanceId.ToString("N") + Environment.NewLine);
                if (Gain == 90)
                {
                    Debug.Log("barrier");
                }
                if (Gain == 91)
                {
                    throw new InvalidOperationException("evaluation failed");
                }
                if (Gain == 92)
                {
                    Environment.Exit(7);
                }
                if (Gain == 93)
                {
                    System.Threading.Thread.Sleep(5000);
                }
                if (Gain == 94)
                {
                    System.Threading.Thread.Sleep(425);
                }
                Value = Gain * {{factor}} + ++calls;
                Times = new(frame.SourceSeconds, frame.ClipSeconds, frame.ClipSourceSeconds);
            }
        }
        """, []) { Path = $"Assets/{name}.cs" };

    private static ComponentCall Call(ScriptAsset script, int gain) =>
        new(script.Id, new FrameContext(30, new(60))
        {
            MediaSeconds = 1.5, ClipSeconds = gain + .25, ClipSourceSeconds = gain + .75
        }, new ComponentInputs(Guid.NewGuid(), Guid.NewGuid())
        {
            InstancePath = "parent/a", Parameters = new Dictionary<string, PropertyValue> { ["gain"] = gain }
        });

    private static ProjectScripts Build(params ScriptAsset[] assets)
    {
        var build = ProjectScripts.Compile(assets);
        Assert.True(build.Success, build.Message);
        return build;
    }

    private void Executed(params ComponentCall[] calls) =>
        Assert.Equal(calls.Select(call => call.Inputs.InstanceId.ToString("N")), File.ReadAllLines(Trace));

    [Fact]
    public async Task OneWritePreservesEveryComponentClockAndFreezesInputsBeforeQueueing()
    {
        var first = Source("Amplitude", 2);
        var second = Source("Speed", 3);
        var project = Build(first, second);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var calls = Enumerable.Range(0, 9).Select(i => Call(i < 6 ? first : second, i)).ToArray();
        var denied = Assert.Single(await worker.ExecuteComponentsAsync(calls, timeout, false));
        Assert.Equal("VM2013", Assert.Single(denied.Diagnostics).Id);
        Assert.Null(denied.WorkerProcessId);
        Assert.Equal(0, worker.ComponentRequestCount);
        Assert.False(File.Exists(Trace));

        var task = worker.ExecuteComponentsAsync(calls, timeout, true);
        var mutable = Assert.IsType<Dictionary<string, PropertyValue>>(calls[7].Inputs.Parameters);
        mutable["gain"] = 91;
        var results = await task;
        mutable["gain"] = 7;
        Assert.Equal(1, worker.ComponentRequestCount);
        Assert.Equal(calls.Length, results.Count);
        for (var i = 0; i < results.Count; i++)
        {
            var result = results[i];
            Assert.True(result.Success);
            Assert.Equal(project.CacheKey, result.Compilation);
            Assert.Equal(results[0].WorkerProcessId, result.WorkerProcessId);
            Assert.NotEqual(Environment.ProcessId, result.WorkerProcessId);
            Assert.Equal((i < 6 ? 2 : 3) * i + 1, result.ComponentOutputs["value"].Scalar);
            Assert.Equal(new PropertyValue(1.5, i + .25, i + .75), result.ComponentOutputs["times"]);
        }
        Executed(calls);
        var other = calls.Select(item => item with { Inputs = item.Inputs with { InstancePath = "parent/b" } }).ToArray();
        var again = await worker.ExecuteComponentsAsync(other, timeout, true);
        Assert.Equal(2, worker.ComponentRequestCount);
        Assert.Equal(results.Select(r => r.ComponentOutputs["value"]), again.Select(r => r.ComponentOutputs["value"]));
        Executed([.. calls, .. other]);
    }

    [Theory]
    [InlineData(91, "VM1000")]
    [InlineData(92, "VM1002")]
    [InlineData(101, "VM1004")]
    public async Task FirstFailureStopsAtItsActualScriptAndLeavesTheChannelReusable(int gain, string code)
    {
        var first = Source("First");
        var second = Source("Second");
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(first, second));
        var prefix = Call(first, 2);
        var failed = Call(second, gain);
        var last = Call(first, 5);
        var logs = new List<ScriptLog>();
        var results = await worker.ExecuteComponentsAsync([prefix, failed, last], timeout, true, onLog: logs.Add);
        Assert.Equal(1, worker.ComponentRequestCount);
        Assert.Collection(results, result => Assert.Equal(3, result.ComponentOutputs["value"].Scalar), result =>
        {
            var error = Assert.Single(result.Diagnostics, item => item.IsError);
            Assert.Equal(code, error.Id);
            Assert.Equal(second.Id, error.ScriptId);
            Assert.Equal(second.Path, error.FilePath);
            Assert.Equal(failed.Inputs.InstanceId, error.ComponentId);
            Assert.Equal(failed.Inputs.ObjectId, error.ObjectId);
            if (code == "VM1000")
            {
                var log = Assert.Single(logs);
                Assert.Equal("Error", log.Level);
                Assert.Equal(error.ComponentId, log.ComponentId);
                Assert.Equal(error.ObjectId, log.ObjectId);
                Assert.Equal(error.ScriptId, log.ScriptId);
                Assert.Equal(error.Line, log.Line);
                Assert.True(log.Line > 0);
            }
        });
        if (code == "VM1004")
        {
            Executed(prefix);
        }
        else
        {
            Executed(prefix, failed);
        }
        var next = await worker.ExecuteComponentAsync(last.ScriptId, last.Frame, last.Inputs, timeout, true);
        Assert.Equal(6, next.ComponentOutputs["value"].Scalar);
        Assert.Equal(2, worker.ComponentRequestCount);
    }

    [Fact]
    public async Task LogsAndCancellationAreBarriersAndDoNotRepeatTheCompletedPrefix()
    {
        var script = Source("Message");
        var first = Call(script, 1);
        var middle = Call(script, 90);
        var last = Call(script, 2);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(script));
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        var results = await worker.ExecuteComponentsAsync([first, middle, last], timeout, true);
        Assert.Equal([2d, 91d, 3d], results.Select(result => result.ComponentOutputs["value"].Scalar));
        Assert.Equal(2, worker.ComponentRequestCount);
        Assert.Equal(middle.Inputs.InstanceId, Assert.Single(logs).ComponentId);
        Executed(first, middle, last);

        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            worker.ExecuteComponentsAsync([first, middle, last], timeout, true, stop.Token, _ => stop.Cancel()));
        Executed(first, middle, last, first, middle);
        var recovered = await worker.ExecuteComponentsAsync([last, first], timeout, true);
        Assert.All(recovered, result => Assert.True(result.Success));
        Executed(first, middle, last, first, middle, last, first);
    }

    [Fact]
    public async Task DifferentSourcesAndInstancePathsStaySeparateAndAReplacementUsesNewCode()
    {
        var script = Source("Clock");
        var first = Call(script, 1);
        var second = Call(script, 2);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(script));
        var frames = await worker.ExecuteComponentsAsync([first, second with
        {
            Frame = second.Frame with { MediaSeconds = 3.25 }
        }], timeout, true);
        Assert.Equal(2, worker.ComponentRequestCount);
        Assert.Equal(3.25, frames[1].ComponentOutputs["times"].X);
        var paths = await worker.ExecuteComponentsAsync([first, second with
        {
            Inputs = second.Inputs with { InstancePath = "other" }
        }], timeout, true);
        Assert.All(paths, result => Assert.True(result.Success));
        Assert.Equal(4, worker.ComponentRequestCount);
        var updated = Build(Source("Clock", 3) with { Id = script.Id });
        worker.SetProject(updated);
        var replacement = await worker.ExecuteComponentsAsync([first, second], timeout, true);
        Assert.Equal(5, worker.ComponentRequestCount);
        Assert.Equal([4d, 7d], replacement.Select(result => result.ComponentOutputs["value"].Scalar));
        Assert.All(replacement, result => Assert.Equal(updated.CacheKey, result.Compilation));
        Executed(first, second, first, second, first, second);
    }

    [Fact]
    public async Task AbortedLogObserverCannotLeaveItsReplyForTheNextFrame()
    {
        var script = Source("Notify");
        var prefix = Call(script, 2);
        var logged = Call(script, 90);
        var tail = Call(script, 6);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(script));
        await Assert.ThrowsAsync<InvalidOperationException>(() => worker.ExecuteComponentsAsync(
            [prefix, logged, tail], timeout, true, onLog: _ => throw new InvalidOperationException("closed")));
        Executed(prefix, logged);
        var next = await worker.ExecuteComponentAsync(tail.ScriptId, tail.Frame, tail.Inputs, timeout, true);
        Assert.Equal(7, next.ComponentOutputs["value"].Scalar);
        Executed(prefix, logged, tail);
    }

    [Fact]
    public async Task SuccessfulComponentsEachReceiveAFreshDeadline()
    {
        var script = Source("Budget");
        var ready = Call(script, 1);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(script));
        await worker.ExecuteComponentAsync(ready.ScriptId, ready.Frame, ready.Inputs, timeout, true);
        var calls = Enumerable.Range(0, 4).Select(_ => Call(script, 94)).ToArray();
        var results = await worker.ExecuteComponentsAsync(calls, TimeSpan.FromMilliseconds(1250), true);
        Assert.Equal(2, worker.ComponentRequestCount);
        Assert.Equal(calls.Length, results.Count);
        Assert.All(results, result => Assert.True(result.Success));
        Executed([ready, .. calls]);
    }

    [Fact]
    public async Task TimeoutInALaterComponentRestartsTheWorker()
    {
        var script = Source("Slow");
        var ready = Call(script, 1);
        var slow = Call(script, 93);
        var final = Call(script, 2);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(Build(script));
        var warm = await worker.ExecuteComponentsAsync([ready, final], timeout, true);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            worker.ExecuteComponentsAsync([ready, slow, final], TimeSpan.FromSeconds(1), true));
        Executed(ready, final, ready, slow);
        var next = await worker.ExecuteComponentsAsync([ready, final], timeout, true);
        Assert.NotEqual(warm[0].WorkerProcessId, next[0].WorkerProcessId);
        Assert.All(next, result => Assert.True(result.Success));
    }

    public void Dispose() => directory.Delete(true);
}
