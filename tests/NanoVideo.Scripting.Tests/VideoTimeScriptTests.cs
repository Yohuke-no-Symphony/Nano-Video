using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class VideoTimeScriptTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task ScriptNodePreservesTheNumericPortAndRehydratesTime()
    {
        const string SOURCE = """
            [Input("offset", "Offset", .25)]
            public VideoTime Offset { get; set; }
            [Output("value", "Time")]
            public VideoTime Value { get; set; }
            public void Evaluate(FrameContext frame) => Value = frame.TimeSeconds + Offset;
            """;
        var analysis = ScriptLanguage.Analyze(SOURCE);
        Assert.True(analysis.Success, string.Join(", ", analysis.Diagnostics.Select(d => d.Message)));
        Assert.Equal("Number", analysis.Ports[0].Type);
        Assert.Equal("time", analysis.Ports[0].ToNodePort().Widget);
        await using var worker = new ScriptWorkerClient();
        var frame = new FrameContext(30, new(30));
        var result = await worker.ExecuteAsync(SOURCE, frame, timeout);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(1.25, result.Outputs["value"]);
        var legacy = await worker.ExecuteAsync("return frame.TimeSeconds;", frame, timeout);
        Assert.True(legacy.Success, string.Join(", ", legacy.Diagnostics.Select(d => d.Message)));
        Assert.Equal(1, legacy.Outputs["value"]);
        var expanded = ScriptLanguage.ExpandMethodBody("return frame.TimeSeconds;", "Code");
        var upgraded = await worker.ExecuteAsync(expanded, frame, timeout);
        Assert.True(upgraded.Success, string.Join(", ", upgraded.Diagnostics.Select(d => d.Message)));
        Assert.Equal(1, upgraded.Outputs["value"]);
    }

    [Fact]
    public async Task TypedDrawerNestedListsAndButtonChangesRoundTripThroughWorker()
    {
        var asset = InspectorDeclarationTests.Asset("""
            using System;
            using System.Collections.Generic;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [Serializable]
            public sealed class Cue
            {
                [Input("at", "At", .125)] public VideoTime At { get; set; }
            }

            [AddComponentMenu("Motion/Clock")]
            public sealed class Clock
            {
                [Input("offset", "Offset", .25), Preset("Half", .5), Range(-1, 1)]
                public VideoTime Offset { get; set; }
                [Input("cue", "Cue")] public Cue Cue { get; set; } = new();
                [Input("list", "Times")] public List<VideoTime> Times { get; set; } = [];
                [Output("result", "Time")] public VideoTime Result { get; private set; }

                [Button("Shift")]
                public void Shift()
                {
                    Offset = -Offset;
                    Cue.At += VideoTime.FromMilliseconds(250);
                    Times[0] += VideoTime.FromSeconds(1);
                }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    Result = frame.ClipSeconds + Offset + Cue.At + Times[0];
                }
            }

            [PropertyDrawer(typeof(VideoTime))]
            public sealed class ClockDrawer : IInspectorEditor
            {
                public void Build(InspectorContext ui) => ui.Default("Clock");
            }
            """);
        var build = ProjectScripts.Compile([asset]);
        Assert.True(build.Success, build.Message);
        var schema = build.Components[asset.Id];
        var key = Guid.NewGuid();
        var list = schema.Inputs.Single(port => port.Id == "list");
        var instance = ComponentValues.Insert(new(Guid.NewGuid(), asset.Id), list, key);
        var path = $"list/{key:N}";
        instance.Parameters.Add(path, .5);
        var binding = InspectorBinding.ForScript(schema, instance, Guid.NewGuid());
        var requests = binding.Drawers(build.Inspectors).ToArray();
        Assert.Equal(3, requests.Length);
        Assert.All(requests, request => Assert.Equal("ClockDrawer", request.Registration!.Editor));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var result = await worker.InspectAsync(requests[0], timeout, true);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal("Clock", Assert.Single(result.Inspector!.Controls).Label);
        var click = binding.Request(null, action: "Shift", buttonSource: asset.Id);
        var changes = await worker.InspectAsync(click, timeout, true);
        Assert.True(changes.Success, string.Join(", ", changes.Diagnostics.Select(d => d.Message)));
        var next = binding.Apply(instance, click, changes.Inspector!);
        Assert.Equal(-.25, next.Parameters["offset"].Scalar);
        Assert.Equal(.375, next.Parameters["cue/at"].Scalar);
        Assert.Equal(1.5, next.Parameters[path].Scalar);
        var inputs = new ComponentInputs(next.Id, binding.Inputs.ObjectId)
        {
            Parameters = next.Parameters, Fields = next.Fields
        };
        var frame = new FrameContext(0, new(30)) { ClipSeconds = .5 };
        var output = await worker.ExecuteComponentAsync(asset.Id, frame, inputs, timeout, true);
        Assert.True(output.Success, string.Join(", ", output.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2.125, output.ComponentOutputs["result"].Scalar);
    }

    [Fact]
    public void DataAssetStoresNumericSecondsAndRejectsTimelineOnlyFields()
    {
        var asset = InspectorDeclarationTests.Asset("""
            using System;
            using NanoVideo.Core.Assets;
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;

            [CreateAssetMenu("Examples/Timings", Id = "sample.timings")]
            public sealed class Timings : DataAsset
            {
                [Input("start", "Start", .25)] public VideoTime Start { get; set; }
                [Input("times", "Times")] public VideoTime[] Times { get; set; } = [];
            }
            """);
        var build = ProjectScripts.Compile([asset]);
        Assert.True(build.Success, build.Message);
        var schema = Assert.Single(build.DataAssets).Value;
        Assert.Equal(.25, DataAssetFields.Defaults(schema.Fields).GetProperty("start").GetDouble());
        var before = JsonSerializer.SerializeToElement(new { start = -.5, times = new[] { 350.74133333333333 } });
        var fields = new DataAssetFields(Guid.NewGuid(), schema, before);
        Assert.True(JsonElement.DeepEquals(before, fields.Write(fields.Component)));
        var invalid = asset with
        {
            Source = asset.Source.Replace("[Input(\"times\", \"Times\")] public VideoTime[] Times { get; set; } = [];",
                "[Input(\"ref\", \"Track\", ObjectKind = ComponentObjectKind.Track)] public Guid Track { get; set; }")
        };
        Assert.False(ProjectScripts.Compile([invalid]).Success);
    }
}
