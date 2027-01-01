using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class StatefulComponentTests
{
    private const string SOURCE = """
        using System;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [AddComponentMenu("Motion/Integrator")]
        [SimulationRate(4)]
        public sealed class Integrator : IStatefulComponent
        {
            [Input("speed", "Speed", 2), Range(-10, 10)]
            public double Speed { get; set; }

            [Output("position", "Position")]
            public double Position { get; private set; }

            private double distance;

            public void Initialize(FrameContext frame, ComponentInputs inputs)
            {
                Debug.Log("start");
                distance = frame.SourceSeconds;
            }

            public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
            {
                if (Speed == 9)
                {
                    throw new InvalidOperationException("bad step");
                }
                Debug.Log("advance");
                distance += Speed * deltaSeconds;
            }

            public byte[] CaptureState() => BitConverter.GetBytes(distance);

            public void RestoreState(ReadOnlySpan<byte> state)
            {
                Debug.Log("restore");
                distance = BitConverter.ToDouble(state);
            }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Position = distance;
                distance = -100;
            }
        }
        """;

    private static ScriptAsset Script(string source = SOURCE) =>
        new(Guid.NewGuid(), "Code", "Integrator", source, []) { Path = "Assets/Integrator.cs" };

    [Fact]
    public void AttributeContractsAreInheritedWithoutLoadingEditorsAndSurviveCompilationCache()
    {
        var item = Script(SOURCE.Replace(": IStatefulComponent", ": Motion, IStatefulComponent")
            .Replace("[SimulationRate(4)]", "[SimulationRate(24000, 1001), RequireComponent(typeof(Binding))]"));
        var helpers = new ScriptAsset(Guid.NewGuid(), "Code", "Bindings", """
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [DisallowMultipleComponent, RequireComponent("Transform")]
            public abstract class Motion { }
            public sealed class Binding { }

            [CustomEditor(typeof(Motion), true)]
            public sealed class MotionEditor
            {
                public MotionEditor() => throw new System.Exception("must not run");
            }
            """, []) { Path = "Assets/Bindings.cs" };
        var first = ProjectScripts.Compile([item, helpers]);
        Assert.True(first.Success, first.Message);
        var cached = ProjectScripts.Compile([item, helpers]);
        Assert.True(cached.FromCache);
        foreach (var version in new[] { first, cached })
        {
            var schema = version.Components[item.Id];
            Assert.Equal("Motion/Integrator", schema.MenuPath);
            Assert.Equal(["Motion"], schema.BaseTypes);
            Assert.True(schema.DisallowMultiple);
            Assert.Equal("Motion", schema.MultiplicityGroup);
            Assert.Equal(["Binding", "Transform"], schema.RequiredTypes);
            Assert.Equal("MotionEditor", schema.CustomEditorType);
            Assert.True(schema.IsStateful);
            Assert.Equal(new FrameRate(24000, 1001), schema.SimulationRate);
            Assert.True(version.Analysis(item.Id).IsStateful);
        }
        var template = ScriptLanguage.DefaultSource("Component");
        Assert.Contains("[AddComponentMenu(", template);
        Assert.True(ScriptLanguage.Analyze(template).IsComponent);
        var partial = template.Replace("[AddComponentMenu(", "[AddComp(");
        Assert.Contains(ScriptLanguage.Complete(partial, partial.IndexOf("AddComp", StringComparison.Ordinal) + 7),
            completion => completion.Name == "AddComponentMenu");
    }

    [Theory]
    [InlineData("[SimulationRate(0)]", "VM2014")]
    [InlineData("[SimulationRate(1, -1)]", "VM2014")]
    [InlineData("[RequireComponent(\" \")]", "VM2015")]
    [InlineData("[RequireComponent(typeof(Integrator))]", "VM2015")]
    [InlineData("[ComponentMenu(\"Duplicate\")]", "VM2010")]
    public void InvalidDeclarationsProduceLocatedErrors(string attribute, string id)
    {
        var item = Script(SOURCE.Replace("[SimulationRate(4)]", attribute));
        var project = ProjectScripts.Compile([item]);
        Assert.False(project.Success);
        Assert.Contains(project.Diagnostics, diagnostic => diagnostic.Id == id &&
            diagnostic.ScriptId == item.Id && diagnostic.Line > 0 && diagnostic.FilePath == item.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixedStepStateSurvivesSeekRepeatAndNestedInstancesWithoutCarryingPresentationFields(bool typed)
    {
        var item = typed ? Script(SOURCE.Replace("IStatefulComponent", "ITimedStatefulComponent")
            .Replace("double deltaSeconds", "NanoVideo.Core.Projects.VideoTime delta")
            .Replace("Speed * deltaSeconds", "Speed * delta.TotalSeconds")) : Script();
        var compiled = ProjectScripts.Compile([item]);
        Assert.True(compiled.Success, compiled.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var inputs = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid()) { InstancePath = "a" };
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        var timeout = TimeSpan.FromSeconds(10);
        var denied = await worker.ExecuteComponentAsync(item.Id, new(8, new(8)), inputs, timeout, false);
        Assert.False(denied.Success);
        Assert.Empty(logs);

        async Task<double> At(int frame, string path = "a")
        {
            logs.Clear();
            var result = await worker.ExecuteComponentAsync(item.Id, new(frame, new(8)),
                inputs with { InstancePath = path }, timeout, true);
            Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
            return result.ComponentOutputs["position"].Scalar;
        }

        Assert.Equal(2, await At(8));
        Assert.Equal(4, logs.Count(log => log.Message == "advance"));
        Assert.Equal(2, await At(9));
        Assert.DoesNotContain(logs, log => log.Message == "advance");
        Assert.Equal(3, await At(12));
        Assert.Equal(2, logs.Count(log => log.Message == "advance"));
        Assert.Equal(1, await At(4));
        Assert.Equal(2, await At(8));
        Assert.DoesNotContain(logs, log => log.Message == "advance");
        Assert.Equal(2, await At(8, "b"));
        Assert.Contains(logs, log => log.Message == "start");
        Assert.Equal(4, logs.Count(log => log.Message == "advance"));
    }

    [Fact]
    public async Task SimulationReplaysEachInputAtTheStepTimeAndIsolatesCancellationFailureAndRevision()
    {
        var script = Script();
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([script]);
        var timeout = TimeSpan.FromSeconds(10);
        var inputs = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid());
        var revision = Guid.NewGuid();
        var samples = new List<double>();
        var stepSpeed = 1d;
        var fail = false;
        var simulation = new ComponentSimulation(revision, 1.5, time =>
        {
            samples.Add(time);
            var rate = fail && time == 2.5 ? 9 : (time - 1.5) * stepSpeed;
            return (new(0, new(8)) { MediaSeconds = time },
                inputs with { Parameters = new Dictionary<string, PropertyValue> { ["speed"] = rate } });
        });
        Task<ScriptResult> At(int index, ComponentSimulation playback, CancellationToken token = default) =>
            worker.ExecuteComponentAsync(script.Id, new(index, new(8)), inputs, timeout, true, token, simulation: playback);
        var initial = await At(16, simulation);
        Assert.True(initial.Success);
        Assert.Equal([1.5, 1.75, 2], samples);
        Assert.Equal(1.5 + (.25 + .5) / 4, initial.ComponentOutputs["position"].Scalar);
        samples.Clear();
        fail = true;
        Assert.False((await At(20, simulation)).Success);
        fail = false;
        samples.Clear();
        var replay = await At(20, simulation);
        Assert.Equal([2.25, 2.5], samples);
        Assert.Equal(2.125, replay.ComponentOutputs["position"].Scalar);
        stepSpeed = 2;
        samples.Clear();
        var changed = simulation with { Revision = Guid.NewGuid() };
        Assert.Equal(2.75, (await At(20, changed)).ComponentOutputs["position"].Scalar);
        Assert.Equal(5, samples.Count);
        using var cancel = new CancellationTokenSource();
        var interrupted = changed with
        {
            SampleAt = time =>
            {
                cancel.Cancel();
                return simulation.SampleAt(time);
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => At(24, interrupted, cancel.Token));
        samples.Clear();
        Assert.Equal(4.125, (await At(24, changed)).ComponentOutputs["position"].Scalar);
        Assert.Equal([2.75, 3], samples);
        worker.SetProject([script with { Source = SOURCE.Replace("distance = frame.SourceSeconds;", "distance = 0;") }]);
        samples.Clear();
        Assert.Equal(2.625, (await At(24, changed)).ComponentOutputs["position"].Scalar);
        Assert.Equal(7, samples.Count);
    }

    [Fact]
    public async Task WorkerRestartRetainsOnlyCompletedBatchesAndCanRestoreTheirState()
    {
        var item = Script(SOURCE.Replace("Position = distance;", """
            if (frame.FrameIndex == 300)
            {
                Environment.Exit(1);
            }
            Position = distance;
            """));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([item]);
        var inputs = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid());
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        Task<ScriptResult> At(int index) =>
            worker.ExecuteComponentAsync(item.Id, new(index, new(8)), inputs, TimeSpan.FromSeconds(10), true);
        var initial = await At(2);
        Assert.True(initial.Success);
        var failed = await At(300);
        Assert.Equal("VM1002", Assert.Single(failed.Diagnostics).Id);
        logs.Clear();
        var next = await At(302);
        Assert.True(next.Success);
        Assert.NotEqual(initial.WorkerProcessId, next.WorkerProcessId);
        Assert.Equal(75.5, next.ComponentOutputs["position"].Scalar);
        Assert.DoesNotContain(logs, log => log.Message == "start");
        Assert.InRange(logs.Count(log => log.Message == "advance"), 1, 150);
    }
}
