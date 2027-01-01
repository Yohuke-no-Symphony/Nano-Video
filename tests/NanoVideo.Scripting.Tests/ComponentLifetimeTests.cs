using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class ComponentLifetimeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-script-lifetime-");
    private readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ResourceLifetimeFollowsRevisionInstanceAndCompositionPathWithoutCarryingFrameFields()
    {
        var script = CreateScript();
        var initial = ProjectScripts.Compile([script]);
        var revision = ProjectScripts.Compile([script with { Source = script.Source.Replace("+ 10", "+ 20") }]);
        Assert.True(initial.Success, initial.Message);
        Assert.True(revision.Success, revision.Message);
        var first = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid()) { InstancePath = "a" };
        var second = new ComponentInputs(Guid.NewGuid(), first.ObjectId) { InstancePath = "a" };
        var nested = first with { InstancePath = "b" };
        await using (var worker = new ScriptWorkerClient())
        {
            worker.SetProject(initial);
            var logs = new List<ScriptLog>();
            worker.ScriptLogged += logs.Add;
            var denied = await worker.ExecuteComponentAsync(script.Id, new(9, new(30)), first, timeout, false);
            Assert.False(denied.Success);
            Assert.False(File.Exists(Trace));
            foreach (var input in new[] { first, second, nested, first })
            {
                foreach (var number in new[] { 9, 2, 9 })
                {
                    var result = await worker.ExecuteComponentAsync(script.Id, new(number, new(30)), input, timeout, true);
                    Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(issue => issue.Message)));
                    Assert.Equal(11 + number, result.ComponentOutputs["value"].Scalar);
                    Assert.Equal(initial.CacheKey, result.Compilation);
                    Assert.NotEqual(Environment.ProcessId, result.WorkerProcessId);
                    Assert.Equal(result.WorkerProcessId, logs.Last().WorkerProcessId);
                    Assert.Equal(result.Compilation, logs.Last().Compilation);
                    Assert.Equal(input.InstanceId, logs.Last().ComponentId);
                    Assert.Equal(number, logs.Last().FrameIndex);
                }
            }
            Assert.Equal(3, File.ReadAllLines(Trace).Length);
            worker.SetProject(revision);
            var changed = await worker.ExecuteComponentAsync(script.Id, new(9, new(30)), first, timeout, true);
            Assert.Equal(30, changed.ComponentOutputs["value"].Scalar);
            Assert.Equal(revision.CacheKey, changed.Compilation);
            var lines = File.ReadAllLines(Trace);
            Assert.Equal(7, lines.Length);
            Assert.All(lines.Take(3), line => Assert.StartsWith("+ " + initial.CacheKey, line));
            Assert.All(lines.Skip(3).Take(3), line => Assert.StartsWith("- " + initial.CacheKey, line));
            Assert.StartsWith("+ " + revision.CacheKey, lines.Last());
        }
        var events = File.ReadAllLines(Trace);
        Assert.Equal(8, events.Length);
        Assert.Equal(events.Where(line => line[0] == '+').Select(line => line[1..]).Order(),
            events.Where(line => line[0] == '-').Select(line => line[1..]).Order());
    }

    [Fact]
    public async Task ADeadWorkerCannotSupplyTheNextFrameOrItsPreparedResources()
    {
        var script = CreateScript();
        var input = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid());
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([script]);
        Task<ScriptResult> At(int frame) => worker.ExecuteComponentAsync(script.Id, new(frame, new(30)), input, timeout, true);
        var first = await At(0);
        Assert.True(first.Success);
        var failed = await At(137);
        Assert.Equal("VM1002", Assert.Single(failed.Diagnostics).Id);
        Assert.Empty(failed.ComponentOutputs);
        var restarted = await At(0);
        Assert.Equal(first.ComponentOutputs["value"], restarted.ComponentOutputs["value"]);
        Assert.NotEqual(first.WorkerProcessId, restarted.WorkerProcessId);
        Assert.Equal(2, File.ReadAllLines(Trace).Length);
    }

    private string Trace => Path.Combine(root.FullName, "resource.txt");

    private ScriptAsset CreateScript() => new(Guid.NewGuid(), "Code", "Prepared", $$"""
        using System;
        using System.IO;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [ComponentMenu("Motion/Prepared")]
        public sealed class Prepared : IComponentPreparation
        {
            private int calls;

            public IDisposable Prepare(ComponentPreparationContext context)
            {
                calls++;
                return new Table(context);
            }

            [Output("value", "Value")]
            public double Value { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                if (frame.FrameIndex == 137)
                {
                    Environment.Exit(7);
                }
                var table = (Table)inputs.Resources;
                if (table.Instance != inputs.InstanceId || table.Path != inputs.InstancePath)
                {
                    throw new InvalidOperationException("wrong instance");
                }
                Debug.Log(table.Instance);
                Value = frame.FrameIndex + 10 + ++calls;
            }
        }

        public sealed class Table : IDisposable
        {
            private const string FILE = {{JsonSerializer.Serialize(Trace)}};
            private readonly string description;
            public Guid Instance { get; }
            public string Path { get; }

            public Table(ComponentPreparationContext context)
            {
                Instance = context.InstanceId;
                Path = context.InstancePath;
                description = context.Version + " " + Instance + " " + Path + Environment.NewLine;
                File.AppendAllText(FILE, "+ " + description);
            }

            public void Dispose()
            {
                File.AppendAllText(FILE, "- " + description);
            }
        }
        """, []) { Path = "Assets/Prepared.cs" };

    public void Dispose() => root.Delete(true);
}
