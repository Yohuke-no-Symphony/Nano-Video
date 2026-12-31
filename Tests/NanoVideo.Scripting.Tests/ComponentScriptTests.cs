using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class ComponentScriptTests
{
    private const string PULSE = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        namespace Demo;

        [ComponentMenu(" Music / Pulse ")]
        public sealed class Pulse
        {
            private int calls;

            [Input("gain", "Gain", 1, Group = "Response"), Range(0, 10)]
            public double Gain { get; set; }

            [Input("energy", "Energy", Group = "Response")]
            public double Energy { get; set; }

            [Input("offset", "Offset", 3, 5)]
            public Vector2 Offset { get; set; }

            [Input("tint", "Tint", 0x80FF3300u, Group = "Style")]
            public uint Tint { get; set; }

            [Input("owner", "Owner", Group = "Binding")]
            public System.Guid Owner { get; set; }

            [Input("bins", "Spectrum", Group = "Binding")]
            public float[] Bins { get; set; } = [];

            [Output("amount", "Amount", Group = "Motion")]
            public double Amount { get; private set; }

            [Output("point", "Point", Group = "Motion")]
            public Vector2 Point { get; private set; }

            [Output("color", "Color")]
            public uint Color { get; private set; }

            [Output("pid", "Worker")]
            public double Worker { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Debug.Log(inputs.InstanceId);
                Worker = System.Environment.ProcessId;
                var level = Gain * Energy + inputs.Music["beat"] + Bins[0];
                Bins[0] = 100;
                Amount = Helper.Measure(level, frame.FrameIndex) + ++calls;
                Point = new(Offset.X + frame.ClipSourceSeconds, Offset.Y + frame.CanvasWidth);
                Color = Owner == inputs.ObjectId && inputs.Parameters["gain"].Scalar == Gain ? Tint : 0;
            }
        }
        """;

    private const string HELPER = """
        public static class Helper
        {
            public static double Measure(double value, long frame)
            {
                if (frame == 42)
                {
                    throw new System.InvalidOperationException("pulse failed");
                }
                return value;
            }
        }
        """;

    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
    private static readonly FrameContext frame = new(10, new(60)) { ClipSourceSeconds = 1.5, CanvasWidth = 640 };

    [Theory]
    [InlineData("RigAnimation.md")]
    [InlineData("RigAnimation.zh-CN.md")]
    public async Task PublishedAnimatorExampleWritesTypedCommands(string resource)
    {
        using var reader = new StreamReader(typeof(ComponentScriptTests).Assembly.GetManifestResourceStream(resource)!);
        var document = await reader.ReadToEndAsync();
        var body = Assert.Single(document.Split("```csharp").Skip(1), part => part.Contains("inputs.Animator.SetFloat"))
            .Split("```")[0];
        var script = Asset("Motion", $$"""
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Motion/Accent")]
            public sealed class Motion
            {
                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    {{body}}
                }
            }
            """);
        var build = ProjectScripts.Compile([script]);
        Assert.True(build.Success, build.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var inputs = new ComponentInputs(Guid.NewGuid(), Guid.NewGuid());
        var chorus = Guid.NewGuid();
        foreach (var (tick, high) in new[] { (1, true), (2, false) })
        {
            var context = new FrameContext(tick, new(10))
            {
                SourceProgress = .75,
                Chapter = new(3, "Verse", 0, 1),
                ClipSeconds = VideoTime.FromFrames(tick, new(10)),
                Blackboard = new([new(chorus, "Chorus", BlackboardKind.Boolean, new() { Value = high ? 1 : 0 })])
            };
            var result = await worker.ExecuteComponentAsync(script.Id, context, inputs, timeout, true);
            Assert.True(result.Success, Message(result));
            RigParameterWrite[] expected =
            [
                new(inputs.ObjectId, default, "Energy", RigParameterKind.Float, .75),
                new(inputs.ObjectId, default, "Section", RigParameterKind.Int, 3),
                new(inputs.ObjectId, default, "InChorus", RigParameterKind.Bool, high ? 1 : 0),
                new(inputs.ObjectId, default, "Accent", RigParameterKind.Trigger, high ? 1 : 0)
            ];
            Assert.Equal(expected, result.AnimatorWrites);
        }
    }

    [Fact]
    public void ComponentSchemaSurvivesCachingAndNeverRegistersAsANodeOrLoadsUserCode()
    {
        var pulse = Asset("Pulse", PULSE);
        var helper = Asset("Helper", HELPER);
        var project = ProjectScripts.Compile([pulse, helper]);
        Assert.True(project.Success, project.Message);
        Assert.False(project.FromCache);
        var cached = ProjectScripts.Compile([pulse, helper]);
        Assert.True(cached.FromCache);
        Assert.Equal(project.Components[pulse.Id].Ports, cached.Components[pulse.Id].Ports);
        foreach (var build in new[] { project, cached })
        {
            var schema = Assert.Single(build.Components).Value;
            Assert.Equal(pulse.Id, schema.ScriptId);
            Assert.Equal("Demo.Pulse", schema.TypeName);
            Assert.Equal(pulse.Path, schema.Path);
            Assert.Equal("Music/Pulse", schema.MenuPath);
            Assert.True(build.Analysis(pulse.Id).IsComponent);
            Assert.All(build.Scripts, script =>
            {
                Assert.False(script.IsNode);
                Assert.Empty(script.Ports);
                Assert.Null(script.MenuPath);
            });
            Assert.Equal(["Number", "Number", "Vector2", "Color", "Object", "Series"], schema.Inputs.Select(port => port.Type));
            Assert.Equal(["Number", "Vector2", "Color", "Number"], schema.Outputs.Select(port => port.Type));
            var gain = schema.Inputs.First();
            Assert.Equal(1d, gain.ComponentDefault?.Scalar);
            Assert.Equal("Response", gain.Group);
            Assert.Equal(0, gain.Minimum);
            Assert.Equal(10, gain.Maximum);
            Assert.Equal("Motion", schema.Outputs.First().Group);
            Assert.Equal(new PropertyValue(3, 5), schema.Inputs.Single(port => port.Id == "offset").ComponentDefault);
            Assert.Equal(new PropertyValue(1, .2, 0, 128d / 255), schema.Inputs.Single(port => port.Id == "tint").ComponentDefault);
            Assert.All(schema.Outputs, port => Assert.Null(port.ComponentDefault));
        }
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "NanoVideo.Project");
    }

    [Fact]
    public async Task TwoInstancesAndReplayedFramesResolveIndependentParametersSignalsColorsAndObjects()
    {
        var pulse = Asset("Pulse", PULSE);
        var legacy = new ScriptAsset(Guid.NewGuid(), "Code", "Square", "return energy * energy;", []);
        var compiled = ProjectScripts.Compile([pulse, Asset("Helper", HELPER), legacy]);
        Assert.True(compiled.Success, compiled.Message);
        Assert.True(compiled.Scripts[2].IsNode);
        var a = Inputs();
        var b = Inputs() with
        {
            Parameters = new Dictionary<string, PropertyValue>
            {
                ["gain"] = 3, ["energy"] = 4, ["offset"] = new(20, 30), ["tint"] = new(0, 1, .2, .4)
            }
        };
        var logs = new List<ScriptLog>();
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var first = await worker.ExecuteComponentAsync(pulse.Id, frame, a, timeout, true, onLog: logs.Add);
        var second = await worker.ExecuteComponentAsync(pulse.Id, frame, b, timeout, true, onLog: logs.Add);
        var legacyResult = await worker.ExecuteAsync("", frame, 3, timeout, scriptId: legacy.Id);
        var replay = await worker.ExecuteComponentAsync(pulse.Id, frame, a, timeout, true, onLog: logs.Add);
        Assert.True(first.Success, Message(first));
        Assert.True(second.Success, Message(second));
        Assert.True(replay.Success, Message(replay));
        Assert.Equal(9d, legacyResult.Value);
        Assert.Equal(first.ComponentOutputs, replay.ComponentOutputs);
        Assert.Equal(1 + 2 + .5 + .25, first.ComponentOutputs["amount"].Scalar);
        Assert.Equal(1 + 12 + .5 + .25, second.ComponentOutputs["amount"].Scalar);
        Assert.Equal(new PropertyValue(4.5, 645), first.ComponentOutputs["point"]);
        Assert.Equal(new PropertyValue(21.5, 670), second.ComponentOutputs["point"]);
        Assert.Equal(new PropertyValue(1, .2, 0, 128d / 255), first.ComponentOutputs["color"]);
        Assert.Equal(new PropertyValue(0, 1, .2, .4), second.ComponentOutputs["color"]);
        Assert.NotEqual(Environment.ProcessId, first.ComponentOutputs["pid"].Scalar);
        Assert.Equal(.25f, a.Series["bins"][0]);
        Assert.Equal([a.InstanceId, b.InstanceId, a.InstanceId], logs.Select(log => log.ComponentId));
        Assert.Equal([a.ObjectId, b.ObjectId, a.ObjectId], logs.Select(log => log.ObjectId));
        Assert.All(logs, log => Assert.Equal(log.ComponentId.ToString(), log.Message));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "NanoVideo.Project");
    }

    [Fact]
    public async Task QueuedEvaluationKeepsItsOwnInputsAndCompilationWhenTheHostRebuilds()
    {
        var pulse = Asset("Pulse", PULSE);
        var helper = Asset("Helper", HELPER);
        var next = ProjectScripts.Compile([pulse with { Source = PULSE.Replace("++calls", "++calls + 100") }, helper]);
        Assert.True(next.Success, next.Message);
        var gain = new Dictionary<string, PropertyValue> { ["gain"] = 2 };
        var signals = new Dictionary<string, double> { ["energy"] = 3, ["beat"] = 4 };
        var inputs = Inputs() with { Parameters = gain, Music = signals };
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([pulse, helper]);
        Task<ScriptResult>? queued = null;
        var first = await worker.ExecuteComponentAsync(pulse.Id, frame, Inputs(), timeout, true, onLog: _ =>
        {
            // When the log arrives the worker is processing frame one. Frame two is queued and has yet to be serialized.
            queued = worker.ExecuteComponentAsync(pulse.Id, frame, inputs, timeout, true);
            gain["gain"] = 6;
            signals["energy"] = 10;
            inputs.Series["bins"][0] = 8;
            worker.SetProject(next);
        });
        Assert.True(first.Success, Message(first));
        Assert.NotNull(queued);
        var previous = await queued;
        var current = await worker.ExecuteComponentAsync(pulse.Id, frame, inputs, timeout, true);
        Assert.True(previous.Success, Message(previous));
        Assert.True(current.Success, Message(current));
        Assert.Equal(2 * 3 + 4 + .25 + 1, previous.ComponentOutputs["amount"].Scalar);
        Assert.Equal(6 * 10 + 4 + 8 + 1 + 100, current.ComponentOutputs["amount"].Scalar);
    }

    [Fact]
    public async Task TrustedInvocationIsRequiredAndOnlyRegisteredComponentsCanExecute()
    {
        var pulse = Asset("Pulse", PULSE);
        var helper = Asset("Helper", HELPER);
        var project = ProjectScripts.Compile([pulse, helper]);
        await using var worker = new ScriptWorkerClient();
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        var missing = await worker.ExecuteComponentAsync(pulse.Id, frame, Inputs(), timeout, true);
        Assert.Equal("VM2011", Assert.Single(missing.Diagnostics).Id);
        worker.SetProject(project);
        var untrusted = await worker.ExecuteComponentAsync(pulse.Id, frame, Inputs(), timeout, false);
        Assert.Equal("VM2013", Assert.Single(untrusted.Diagnostics).Id);
        var wrong = await worker.ExecuteComponentAsync(helper.Id, frame, Inputs(), timeout, true);
        Assert.Equal("VM2011", Assert.Single(wrong.Diagnostics).Id);
        var ordinary = await worker.ExecuteAsync("", frame, timeout, scriptId: pulse.Id);
        Assert.Equal("VM2011", Assert.Single(ordinary.Diagnostics).Id);
        var raw = await worker.ExecuteAsync(ScriptLanguage.DefaultSource("Component"), frame, timeout);
        Assert.Contains(raw.Diagnostics, diagnostic => diagnostic.Id == "VM2011");
        Assert.Empty(logs);
    }

    [Fact]
    public async Task CachedSymbolsLocateComponentAndExceptionInSharedHelperWithInstanceIds()
    {
        var pulse = Asset("Pulse", PULSE);
        var helper = Asset("Helper", HELPER);
        var inputs = Inputs();
        var project = ProjectScripts.Compile([pulse, helper]);
        Assert.True(project.Success, project.Message);
        var cached = ProjectScripts.Compile([pulse, helper]);
        Assert.True(cached.FromCache);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(cached);
        var logs = new List<ScriptLog>();
        var result = await worker.ExecuteComponentAsync(pulse.Id, frame with { FrameIndex = 42 },
            inputs, timeout, true, onLog: logs.Add);
        Assert.False(result.Success);
        Assert.Equal(["Log", "Error"], logs.Select(log => log.Level));
        Assert.Equal(pulse.Id, logs[0].ScriptId);
        Assert.Equal(pulse.Path, logs[0].Path);
        Assert.Equal(helper.Id, logs[1].ScriptId);
        Assert.Equal(helper.Path, logs[1].Path);
        Assert.Equal(7, logs[1].Line);
        Assert.Contains("Demo.Pulse.Evaluate", logs[1].StackTrace);
        Assert.All(logs, log =>
        {
            Assert.Equal(inputs.InstanceId, log.ComponentId);
            Assert.Equal(inputs.ObjectId, log.ObjectId);
            Assert.Equal(42, log.FrameIndex);
        });
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("VM1000", diagnostic.Id);
        Assert.Equal("pulse failed", diagnostic.Message);
        Assert.Equal(helper.Id, diagnostic.ScriptId);
        Assert.Equal(helper.Path, diagnostic.FilePath);
        Assert.Equal(7, diagnostic.Line);
        Assert.True(diagnostic.Column > 0);
        Assert.Equal(inputs.InstanceId, diagnostic.ComponentId);
        Assert.Equal(inputs.ObjectId, diagnostic.ObjectId);
    }

    [Theory]
    [InlineData("private int calls;", "private static int calls;", "VM2012")]
    [InlineData("private int calls;", "private static int calls { get; set; }", "VM2012")]
    [InlineData("private int calls;", "private int calls; private static readonly int[] shared = [];", "VM2012")]
    [InlineData("ComponentInputs inputs)", "ComponentInputs inputs, int x)", "VM2002")]
    [InlineData("[ComponentMenu", "[NodeMenu(\"Test\")][ComponentMenu", "VM2010")]
    [InlineData("Music / Pulse", "Music // Pulse", "VM2010")]
    [InlineData("0x80FF3300u", "-1", "VM2001")]
    [InlineData("0x80FF3300u", "1.5", "VM2001")]
    [InlineData("\"amount\",", "\"gain\",", "VM2001")]
    [InlineData("public double Worker", "public float Worker", "VM2001")]
    public void InvalidDeclarationsAndMutableStaticStateProduceLocatedCompilerErrors(string from, string to, string expected)
    {
        var pulse = Asset("Pulse", PULSE.Replace(from, to));
        var project = ProjectScripts.Compile([pulse, Asset("Helper", HELPER)]);
        Assert.False(project.Success);
        Assert.Contains(project.Diagnostics, item => item.Id == expected && item.IsError &&
            item.ScriptId == pulse.Id && item.FilePath == pulse.Path && item.Line > 1 && item.Column > 0);
    }

    [Fact]
    public async Task ValidatesRangesChannelsAndFiniteResultsAndRecoversOnTheNextFrame()
    {
        var pulse = Asset("Pulse", PULSE.Replace("++calls", "(frame.FrameIndex == 0 ? double.NaN : ++calls)"));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject([pulse, Asset("Helper", HELPER)]);
        foreach (var (key, value) in new (string, PropertyValue)[] { ("gain", 11), ("offset", 1), ("tint", new(0, -1, 0, 1)) })
        {
            var invalid = Inputs() with { Parameters = new Dictionary<string, PropertyValue> { [key] = value } };
            var result = await worker.ExecuteComponentAsync(pulse.Id, frame, invalid, timeout, true);
            var issue = Assert.Single(result.Diagnostics);
            Assert.Equal("VM1004", issue.Id);
            Assert.Equal(pulse.Id, issue.ScriptId);
            Assert.Equal(pulse.Path, issue.FilePath);
            Assert.Equal(invalid.InstanceId, issue.ComponentId);
            Assert.Equal(invalid.ObjectId, issue.ObjectId);
        }
        var nan = await worker.ExecuteComponentAsync(pulse.Id, frame with { FrameIndex = 0 }, Inputs(), timeout, true);
        Assert.Equal("VM1001", Assert.Single(nan.Diagnostics).Id);
        Assert.Empty(nan.ComponentOutputs);
        var recovered = await worker.ExecuteComponentAsync(pulse.Id, frame, Inputs(), timeout, true);
        Assert.True(recovered.Success, Message(recovered));
    }

    [Fact]
    public async Task GeneratedTemplateUsesProjectNamespaceAndKeepsColorAndGroupWhenEditingAPort()
    {
        var name = ScriptLanguage.NextClassName("Component", []);
        var script = Asset(name, ScriptLanguage.CreateClass("Component", name, Guid.NewGuid(), "Show.Dynamics"));
        Assert.Equal("FrameComponent2", ScriptLanguage.NextClassName("Component", [script]));
        var project = ProjectScripts.Compile([script]);
        Assert.True(project.Success, project.Message);
        var component = Assert.Single(project.Components).Value;
        Assert.Equal("Show.Dynamics.FrameComponent", component.TypeName);
        Assert.Equal("Project Scripts/FrameComponent", component.MenuPath);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var result = await worker.ExecuteComponentAsync(script.Id, frame, Inputs(), timeout, true);
        Assert.True(result.Success, Message(result));
        Assert.Equal(new PropertyValue(3, 3), result.ComponentOutputs["scale"]);

        var port = ScriptLanguage.Analyze(PULSE).Ports.Single(item => item.Id == "tint");
        var updated = ScriptLanguage.ChangePort(PULSE, port with { Name = "Changed" });
        Assert.Equal(port with { Name = "Changed" }, ScriptLanguage.Analyze(updated).Ports.Single(item => item.Id == "tint"));
    }

    private static ScriptAsset Asset(string name, string source) =>
        new(Guid.NewGuid(), "Code", name, source, []) { Path = $"Assets/Misc/Scene/{name}.cs" };

    private static ComponentInputs Inputs()
    {
        var owner = Guid.NewGuid();
        return new(Guid.NewGuid(), owner)
        {
            Music = new Dictionary<string, double> { ["energy"] = 2, ["beat"] = .5 },
            Objects = new Dictionary<string, Guid> { ["owner"] = owner },
            Series = new Dictionary<string, float[]> { ["bins"] = [.25f] }
        };
    }

    private static string Message(ScriptResult result) => string.Join(", ", result.Diagnostics.Select(item => item.Message));
}
