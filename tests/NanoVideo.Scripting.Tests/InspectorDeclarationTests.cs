using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class InspectorDeclarationTests
{
    internal const string SOURCE = """
        using System;
        using System.Collections.Generic;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        public enum CurveMode { Soft, Sharp }

        [Serializable]
        public sealed class Point
        {
            [Input("x", "X", .5), Range(0, 1)]
            public double Position { get; set; }

            [Input("label", "Label", "Point")]
            public string Name { get; set; } = "";
        }

        [AddComponentMenu("Motion/Curve")]
        public sealed class Curve
        {
            [Input("visible", "Visible", true)]
            public bool Show { get; set; }

            [Input("mode", "Mode", CurveMode.Sharp)]
            public CurveMode Mode { get; set; }

            [Input("anchor", "Anchor"), ShowIf(nameof(Show))]
            public Point Anchor { get; set; } = new();

            [Input("points", "Points"), EnableIf(nameof(Mode), CurveMode.Sharp)]
            public List<Point> Points { get; set; } = [];

            [Input("axis", "Axis", 1, 2, 3), HorizontalGroup("Axis"), Range(0, 10)]
            public Vector3 Axis { get; set; }

            [Input("gain", "Gain", .36), Preset("Soft", .18), Preset("Strong", .82), Range(0, 1)]
            public double Gain { get; set; }

            [Output("result", "Result")]
            public Vector3 Output { get; private set; }

            [Button("Reset")]
            public void Reset()
            {
                Gain = .36;
                Show = false;
            }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Output = new(Show ? Axis.Z : 0, Mode == CurveMode.Sharp ? Anchor.Position : 0,
                    Points.Count > 0 ? Points[0].Name.Length + Points[0].Position : Gain);
            }
        }
        """;

    internal static ScriptAsset Asset(string source) => new(Guid.NewGuid(), "Code", "Curve", source, [])
    {
        Path = "Assets/Curve.cs"
    };

    [Fact]
    public void InputDeclarationsAreStaticAndSurviveTheBuildCache()
    {
        var asset = Asset(SOURCE);
        var project = ProjectScripts.Compile([asset]);
        Assert.True(project.Success, project.Message);
        var cached = ProjectScripts.Compile([asset]);
        Assert.True(cached.FromCache);
        foreach (var version in new[] { project, cached })
        {
            var fields = version.Components[asset.Id].InspectorInputs.ToDictionary(port => port.Id);
            Assert.Equal("Vector3", fields["axis"].Type);
            Assert.Equal(new PropertyValue(1, 2, 3), fields["axis"].ComponentDefault);
            Assert.Equal("Boolean", fields["visible"].Type);
            Assert.Equal("String", fields["anchor"].Children!.Single(port => port.Id == "label").Type);
            Assert.Equal("List", fields["points"].Type);
            Assert.Equal("visible", fields["anchor"].ShowIf!.Key);
            Assert.Equal("mode", fields["points"].EnableIf!.Key);
            Assert.Equal("Axis", fields["axis"].HorizontalGroup);
            Assert.Equal(2, fields["gain"].Presets!.Length);
            Assert.Single(version.Components[asset.Id].Buttons);
        }
    }

    [Theory]
    [InlineData("nameof(Show)", "\"missing\"")]
    [InlineData("nameof(Show)", "nameof(Gain)")]
    [InlineData("nameof(Mode), CurveMode.Sharp", "nameof(Mode), false")]
    [InlineData("Preset(\"Soft\", .18)", "Preset(\"Soft\", 2)")]
    [InlineData("public bool Show", "[EnableIf(nameof(Show))] public bool Show")]
    [InlineData("public void Reset()", "public void Reset(int value)")]
    [InlineData("public Point Anchor", "public Curve Anchor")]
    [InlineData("Input(\"gain\"", "Input(\"anchor/x\"")]
    [InlineData("Input(\"gain\", \"Gain\", .36)", "Input(\"gain\", \"Gain\", .36, Thumbnail = true)")]
    public void InvalidInspectorDeclarationsAreLocated(string before, string after)
    {
        var asset = Asset(SOURCE.Replace(before, after));
        var build = ProjectScripts.Compile([asset]);
        Assert.False(build.Success);
        Assert.Contains(build.Diagnostics, error => error.IsError && error.ScriptId == asset.Id &&
            error.FilePath == asset.Path && error.Line > 0);
    }

    [Fact]
    public void DeclarationChangesPreserveAndFlagIncompatibleValuesAtTheSameKey()
    {
        var script = Asset(SOURCE);
        var schema = ProjectScripts.Compile([script]).Components[script.Id];
        var component = new ScriptComponent(Guid.NewGuid(), script.Id)
        {
            Parameters = new() { ["anchor/x"] = .6 },
            Fields = new() { Values = new() { ["mode"] = new("Enum", "Sharp") } }
        };
        var binding = InspectorBinding.ForScript(schema, component, Guid.NewGuid());
        Assert.False(binding.HasIncompatibleInputs(component));
        Assert.True(binding.HasIncompatibleInputs(component with { Series = new() { ["mode"] = [.2f] } }));
        Assert.True(binding.HasIncompatibleInputs(component with { Objects = new() { ["gain"] = Guid.NewGuid() } }));
        Assert.True(binding.HasIncompatibleInputs(component with { Curves = [new("axis", [new(0, .25)])] }));
        var updated = script with { Source = SOURCE.Replace("Sharp", "Fast") };
        var revised = InspectorBinding.ForScript(ProjectScripts.Compile([updated]).Components[script.Id],
            component, binding.Inputs.ObjectId);
        Assert.True(revised.HasIncompatibleInputs(component));
        Assert.Equal("Fast", revised.Request(null).Values["mode"].Literal?.Value);
        Assert.Equal("Sharp", component.Fields.Values["mode"].Value);
        Assert.Equal(.6, revised.Request(null).Values["anchor/x"].Number?.Scalar);
    }

    [Fact]
    public async Task StableKeysSurviveReorderCopyJsonAndWorkerEvaluation()
    {
        var asset = Asset(SOURCE);
        var project = ProjectScripts.Compile([asset]);
        Assert.True(project.Success, project.Message);
        var schema = project.Components[asset.Id];
        var list = schema.Inputs.Single(port => port.Id == "points");
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var instance = ComponentValues.Insert(new(Guid.NewGuid(), asset.Id), list, first);
        instance = ComponentValues.Insert(instance, list, second);
        var path = $"points/{second:N}/x";
        var label = schema.ExpandInputs(instance).Single(port => port.Id == $"points/{second:N}/label");
        instance = ComponentValues.Set(instance, label, new("String", "XYZ"));
        instance = instance with
        {
            Parameters = new() { ["anchor/x"] = .125, [path] = .25 },
            Curves = [new(path, [new(0, .5)])]
        };
        var reordered = ComponentValues.Move(instance, list, second, 0);
        var copied = reordered.Copy(id => id == reordered.Id ? Guid.NewGuid() : id);
        var json = System.Text.Json.JsonSerializer.Serialize(copied);
        var saved = System.Text.Json.JsonSerializer.Deserialize<ScriptComponent>(json)!;
        Assert.NotEqual(instance.Id, saved.Id);
        Assert.Equal(path, Assert.Single(saved.Curves).Property);
        Assert.Equal([second, first], saved.Fields!.Lists["points"]);
        Assert.Equal([first, second], instance.Fields!.Lists["points"]);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var inputs = new ComponentInputs(saved.Id, Guid.NewGuid()) { Parameters = saved.Parameters, Fields = saved.Fields };
        var result = await worker.ExecuteComponentAsync(asset.Id, new FrameContext(0, new(60)), inputs,
            TimeSpan.FromSeconds(10), true);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(item => item.Message)));
        Assert.Equal(new PropertyValue(3, .125, 3.25), result.ComponentOutputs["result"]);
        var reset = ComponentValues.Reset(saved, schema.ExpandInputs(saved).Single(port => port.Id == path));
        Assert.False(reset.Parameters.ContainsKey(path));
        Assert.Equal(saved.Curves, reset.Curves);
        var defaults = ComponentValues.Reset(saved, list);
        Assert.False(defaults.Parameters.ContainsKey(path));
        Assert.Equal(saved.Curves, defaults.Curves);
        Assert.Equal([second, first], defaults.Fields!.Lists["points"]);
        Assert.Empty(ComponentValues.Remove(saved, list, second).Curves);
    }
}
