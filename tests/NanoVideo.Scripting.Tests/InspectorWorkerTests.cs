using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class InspectorWorkerTests
{
    private const string EDITORS = """
        using NanoVideo.Core.Projects;
        using NanoVideo.Scripting;

        [CustomEditor(typeof(Curve))]
        public sealed class CurveEditor : IInspectorEditor
        {
            public void Build(InspectorContext ui)
            {
                ui.Field("gain", "Amplitude", "Motion");
                ui.Field("anchor", readOnly: true);
                if (ui.Button("nested", "Edit child"))
                {
                    ui.Set("anchor/x", .2);
                }
                if (ui.Button("weak", "Weak"))
                {
                    ui.Set("gain", .18);
                    ui.Set("visible", false);
                }
            }
        }

        [PropertyDrawer(typeof(Curve), nameof(Curve.Gain))]
        [PropertyDrawer(EffectRole.PositionMotion, "Frequency")]
        public sealed class AmplitudeDrawer : IInspectorEditor
        {
            public void Build(InspectorContext ui)
            {
                ui.Default("Slider");
                if (ui.Button("strong", "Strong"))
                {
                    ui.Set(ui.Property!, .82);
                }
                if (ui.Button("break", "Break"))
                {
                    ui.Set("visible", false);
                }
                if (ui.Button("outside", "Outside"))
                {
                    ui.Set(ui.Property!, 1.2);
                }
            }
        }

        [PropertyDrawer(typeof(double))]
        public sealed class ScalarDrawer : IInspectorEditor
        {
            public void Build(InspectorContext ui) => ui.Default("Scalar");
        }

        [PropertyDrawer(typeof(RangeAttribute))]
        public sealed class RangeDrawer : IInspectorEditor
        {
            public void Build(InspectorContext ui) => ui.Default("Range");
        }
        """;

    [Fact]
    public async Task EditorAndDrawerExecuteInTrustedWorkerAndValidateTheirScope()
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE);
        var editors = InspectorDeclarationTests.Asset(EDITORS) with { Path = "Assets/Bindings.cs" };
        var build = ProjectScripts.Compile([script, editors]);
        Assert.True(build.Success, build.Message);
        build = ProjectScripts.Compile([script, editors]);
        Assert.True(build.FromCache);
        var schema = build.Components[script.Id];
        var component = new ScriptComponent(Guid.NewGuid(), script.Id);
        var binding = InspectorBinding.ForScript(schema, component, Guid.NewGuid());
        var registration = build.Inspectors.Editor(schema.TypeName);
        Assert.Equal("CurveEditor", registration?.Editor);
        var nested = binding.Drawers(build.Inspectors).Single(request => request.Field == "anchor/x");
        Assert.Equal("RangeDrawer", nested.Registration!.Editor);
        Assert.Equal("anchor/x", Assert.Single(nested.Values).Key);
        Assert.Empty(nested.Inputs.Parameters);
        var gain = binding.Fields.Single(field => field.Id == "gain");
        var drawer = build.Inspectors.Drawer(schema.TypeName, gain);
        Assert.Equal("AmplitudeDrawer", drawer?.Editor);
        Assert.Equal("RangeDrawer", build.Inspectors.Drawer(schema.TypeName, gain with { Id = "other", Member = "Other" })?.Editor);
        Assert.Equal("ScalarDrawer", build.Inspectors.Drawer(schema.TypeName, gain with
        {
            Id = "other", Member = "Other", Minimum = null, Maximum = null
        })?.Editor);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var timeout = TimeSpan.FromSeconds(10);
        var layout = binding.Request(registration);
        var denied = await worker.InspectAsync(layout, timeout, false);
        Assert.Equal("VM2013", Assert.Single(denied.Diagnostics).Id);
        Assert.Null(denied.WorkerProcessId);
        var result = await worker.InspectAsync(layout, timeout, true);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(issue => issue.Message)));
        Assert.NotEqual(Environment.ProcessId, result.WorkerProcessId);
        Assert.Equal("Amplitude", result.Inspector!.Controls[0].Label);
        var forbidden = await worker.InspectAsync(binding.Request(registration, action: "nested"), timeout, true);
        Assert.Equal("VM2034", Assert.Single(forbidden.Diagnostics).Id);
        var edit = binding.Request(registration, action: "weak");
        var weak = await worker.InspectAsync(edit, timeout, true);
        var next = binding.Apply(component, edit, weak.Inspector!);
        Assert.Equal(.18, next.Parameters["gain"].Scalar);
        Assert.Equal("false", next.Fields!.Values["visible"].Value);
        var clear = InspectorBinding.ForScript(schema, next, binding.Inputs.ObjectId);
        var command = clear.Request(null, action: "Reset", buttonSource: script.Id);
        var button = await worker.InspectAsync(command, timeout, true);
        Assert.True(button.Success, string.Join("; ", button.Diagnostics.Select(issue => issue.Message)));
        Assert.Equal(.36, clear.Apply(next, command, button.Inspector!).Parameters["gain"].Scalar);
        var change = binding.Request(drawer, "gain", "strong");
        var strong = await worker.InspectAsync(change, timeout, true);
        Assert.Equal(.82, binding.Apply(component, change, strong.Inspector!).Parameters["gain"].Scalar);
        var bad = await worker.InspectAsync(binding.Request(drawer, "gain", "break"), timeout, true);
        Assert.False(bad.Success);
        var outside = binding.Request(drawer, "gain", "outside");
        var proposed = await worker.InspectAsync(outside, timeout, true);
        Assert.Throws<InvalidDataException>(() => binding.Apply(component, outside, proposed.Inspector!));
        Assert.Throws<InvalidDataException>(() => binding.Apply(component, change,
            new([], new() { ["visible"] = new(Literal: new("Boolean", "false")) })));
        var builtin = InspectorBinding.ForBuiltin(InspectorCatalog.Target(EffectRole.PositionMotion), Guid.NewGuid(),
            Guid.NewGuid(), ComponentCatalog.Get(EffectRole.PositionMotion).Parameters, new Dictionary<string, PropertyValue>(), name => name);
        Assert.Equal("AmplitudeDrawer", build.Inspectors.Drawer(builtin.Target,
            builtin.Fields.Single(p => p.Id == "Frequency"))?.Editor);
        worker.SetProject(ProjectScripts.Compile([script]));
        Assert.False((await worker.InspectAsync(change, timeout, true)).Success);
    }

    [Fact]
    public void ConflictsAreLocatedWithoutRunningProjectCode()
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE);
        var editors = InspectorDeclarationTests.Asset(EDITORS.Replace("typeof(RangeAttribute)", "typeof(double)"))
            with { Path = "Assets/Registrations.cs" };
        var version = ProjectScripts.Compile([script, editors]);
        Assert.Contains(version.Diagnostics, issue => issue.IsError && issue.Id == "VM2033" && issue.ScriptId == editors.Id);
    }

    [Theory]
    [InlineData("[PropertyDrawer(typeof(Curve), \"gain\")]")]
    [InlineData("[PropertyDrawer(typeof(Curve), \"absent\")]")]
    [InlineData("[PropertyDrawer(EffectRole.PositionMotion, \"Stagger\")]")]
    public void DuplicateAliasesAndUnresolvableFieldsAreRejectedAtRegistration(string declaration)
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE);
        var editors = InspectorDeclarationTests.Asset(EDITORS.Replace("[PropertyDrawer(typeof(double))]", declaration))
            with { Path = "Assets/Registrations.cs" };
        var version = ProjectScripts.Compile([script, editors]);
        Assert.Contains(version.Diagnostics, issue => issue.IsError && issue.Id == "VM2033" &&
            issue.ScriptId == editors.Id && issue.FilePath == editors.Path && issue.Line > 0);
    }

    [Fact]
    public async Task LegacyMarkerCannotExecuteItsConstructor()
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE + """

            [CustomEditor(typeof(Curve))]
            public sealed class Legacy
            {
                public Legacy() => throw new InvalidOperationException("do not run");
            }
            """);
        var version = ProjectScripts.Compile([script]);
        Assert.True(version.Success, version.Message);
        var schema = version.Components[script.Id];
        Assert.Equal("Legacy", schema.CustomEditorType);
        var marker = version.Inspectors.Editor(schema.TypeName)!;
        Assert.False(marker.Executable);
        var binding = InspectorBinding.ForScript(schema, new(Guid.NewGuid(), script.Id), Guid.NewGuid());
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(version);
        var result = await worker.InspectAsync(binding.Request(marker), TimeSpan.FromSeconds(3), true);
        Assert.Equal("VM2034", Assert.Single(result.Diagnostics).Id);
        Assert.Null(result.WorkerProcessId);
    }

    [Fact]
    public async Task TimeoutDoesNotPreventTheNextFormAndMissingPermissionsNeverRunCode()
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE);
        var editors = InspectorDeclarationTests.Asset(EDITORS.Replace("ui.Set(\"gain\", .18);",
            "System.Threading.Thread.Sleep(2000); ui.Set(\"gain\", .18);")) with { Path = "Assets/Slow.cs" };
        var version = ProjectScripts.Compile([script, editors]);
        Assert.True(version.Success, version.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(version);
        var schema = version.Components[script.Id];
        var binding = InspectorBinding.ForScript(schema, new(Guid.NewGuid(), script.Id), Guid.NewGuid());
        var layout = binding.Request(version.Inspectors.Editor(schema.TypeName));
        var action = layout with { Action = "weak" };
        var first = await worker.InspectAsync(layout, TimeSpan.FromSeconds(10), true);
        Assert.True(first.Success);
        await Assert.ThrowsAsync<TimeoutException>(() => worker.InspectAsync(action, TimeSpan.FromMilliseconds(100), true));
        Assert.False((await worker.InspectAsync(layout, TimeSpan.FromSeconds(3), false)).Success);
        var second = await worker.InspectAsync(layout, TimeSpan.FromSeconds(10), true);
        Assert.True(second.Success);
        Assert.NotEqual(first.WorkerProcessId, second.WorkerProcessId);
    }
}
