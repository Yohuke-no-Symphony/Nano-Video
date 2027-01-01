using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorApiTests
{
    private const string SOURCE = """
        using System;
        using System.Collections.Generic;
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [Serializable]
        public sealed class Entry
        {
            [Input("value", "Value", 1)]
            public double Value { get; set; }
            [Input("tag", "Tag", "Item")]
            public string Tag { get; set; } = "";
        }
        public enum Ease { Slow, Fast }

        [ComponentMenu("Test/Inspector")]
        public sealed class Pulse
        {
            [Input("gain", "Gain", .36), Preset("Weak", .18)]
            public double Gain { get; set; }
            [Input("visible", "Visible", true)]
            public bool Visible { get; set; }
            [Input("mode", "Mode", Ease.Fast), ShowIf(nameof(Visible))]
            public Ease Mode { get; set; }
            [Input("items", "Items")]
            public List<Entry> Items { get; set; } = [];
            [Output("value", "Result")]
            public double Result { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs input) => Result = Gain;
            [Button("Toggle")]
            public void Toggle()
            {
                Visible = !Visible;
                Gain = .67;
            }
        }

        [CustomEditor(typeof(Pulse))]
        public sealed class PulseEditor : IInspectorEditor
        {
            public void Build(InspectorContext editor)
            {
                editor.Field("gain", "Pulse gain", "Animation");
                if (editor.Button("scale", "Scale"))
                {
                    editor.Set("gain", .75);
                }
            }
        }

        [PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity))]
        public sealed class FadeEditor : IInspectorEditor
        {
            public void Build(InspectorContext editor)
            {
                editor.Default("Layer opacity");
                if (editor.Button("fade", "Fade"))
                {
                    editor.Set(editor.Property!, .25);
                }
            }
        }

        [PropertyDrawer(typeof(Entry), "tag")]
        public sealed class TagEditor : IInspectorEditor
        {
            public void Build(InspectorContext editor)
            {
                editor.Default("Item tag");
                if (editor.Button("rename", "Rename"))
                {
                    editor.Set(editor.Property!, "Edited");
                }
            }
        }
        """;

    private static ProjectDocument Example(string source = SOURCE)
    {
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse", source, []) { Path = "Assets/Pulse.cs" };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 1)
        {
            Shape = new(), Components = [new(Guid.NewGuid(), code.Id)
            {
                Parameters = new() { ["gain"] = .38 },
                Curves = [new("gain", [new(0, .75)])]
            }]
        };
        return new("Forms", 160, 90, new(30))
        {
            Scripts = [code], Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] }
        };
    }

    [AvaloniaFact]
    public async Task AuthorizedEditorButtonsAndBuiltinDrawerUseOneCommitPerClick()
    {
        await using var app = new McpStudioFixture(Example(), trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        var track = studio.Document.Sequence.Tracks.Single();
        Clip Layer() => studio.Document.Sequence.Tracks[0].Clips[0];
        ScriptComponent Component() => Layer().Components.Single();
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        editor.Select(new(track.Id, Layer().Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        Control? Find(string key) => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
            control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == key);
        async Task WaitFor(Func<bool> predicate)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            while (!predicate())
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Task.Delay(25, deadline.Token);
            }
        }
        async Task Click(string command)
        {
            await WaitFor(() => Find(command) != null);
            Assert.IsType<Button>(Find(command)).Command!.Execute(null);
        }
        await Click("InspectorAction-fade");
        await WaitFor(() => Layer().Transform.Opacity == .25);
        await Click("InspectorAction-scale");
        await WaitFor(() => Component().Parameters["gain"].Scalar == .75);
        await Click("InspectorAction-Toggle");
        await WaitFor(() => Component().Parameters["gain"].Scalar == .67);
        Assert.Equal("false", Component().Fields!.Values["visible"].Value);
        var expectedEditId = studio.HistoryCheckpoint(studio.Document.TimelineId, true)!.Id;
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(.75, Component().Parameters["gain"].Scalar);
        Assert.Null(Component().Fields);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(.67, Component().Parameters["gain"].Scalar);
        Assert.Equal("false", Component().Fields!.Values["visible"].Value);
        await WaitFor(() => Find("ComponentInput-visible") is not null);
        Assert.Null(Find("ComponentInput-mode"));
        await Click("InspectorReset-gain");
        await WaitFor(() => !Component().Parameters.ContainsKey("gain"));
        Assert.Equal(.75, Assert.Single(Component().Curves).Evaluate(0));
        await Click("InspectorAdd-items");
        await WaitFor(() => Component().Fields!.Lists.ContainsKey("items"));
        var row = Assert.Single(Component().Fields!.Lists["items"]);
        await WaitFor(() => Find($"ComponentInput-items/{row:N}/tag") is not null);
        await Click("InspectorAction-rename");
        await WaitFor(() => Component().Fields!.Values.GetValueOrDefault($"items/{row:N}/tag")?.Value == "Edited");
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidEditorOrReadOnlyMutationLeavesAUsableStandardForm(bool readOnly)
    {
        var source = readOnly ? SOURCE.Replace("\"Animation\");", "\"Animation\", readOnly: true);") :
            SOURCE.Replace("editor.Field(\"gain\", \"Pulse gain\", \"Animation\");",
                "throw new InvalidOperationException(\"presentation failed\");");
        await using var app = new McpStudioFixture(Example(source), trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        var track = studio.Document.Sequence.Tracks.Single();
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        editor.Select(new(track.Id, track.Clips.Single().Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        Control? Find(string key) => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
            control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == key);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        async Task WaitFor(Func<bool> predicate)
        {
            while (!predicate())
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Task.Delay(20, deadline.Token);
            }
        }
        if (readOnly)
        {
            // Grouped field templates may enter the visual tree after their parent action buttons.
            await WaitFor(() => Find("InspectorAction-scale") is Button && Find("ComponentInput-gain") is not null);
            Assert.False(Find("ComponentInput-gain")!.IsEffectivelyEnabled);
            Assert.IsType<Button>(Find("InspectorAction-scale")).Command!.Execute(null);
        }
        await WaitFor(() => Find("ComponentInput-gain")?.IsEffectivelyEnabled == true &&
            Find("InspectorPreset-gain-Weak") is Button);
        Assert.Null(Find("InspectorAction-scale"));
        Assert.Null(Find("InspectorAction-Toggle"));
        Assert.Null(studio.HistoryCheckpoint(studio.Document.TimelineId, true));
        Assert.Empty(window.OwnedWindows);
        Assert.IsType<Button>(Find("InspectorPreset-gain-Weak")).Command!.Execute(null);
        await WaitFor(() => studio.Document.Sequence.Tracks[0].Clips[0].Components[0].Parameters["gain"].Scalar == .18);
    }

    [AvaloniaFact]
    public async Task FormMenuFollowsTheCardAcrossFoldingAndSwitchesWithoutEditingTheComponent()
    {
        await using var app = new McpStudioFixture(Example(), trustFixture: true);
        var studio = app.Studio;
        var track = studio.Document.Sequence.Tracks.Single();
        var clip = track.Clips.Single();
        var window = studio.Window;
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, clip.Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var original = studio.Document;
        InspectorCard Card() => window.GetVisualDescendants().OfType<InspectorCard>()
            .Single(card => card.Id == clip.Components.Single().Id && card.Slot == "Script");
        MenuItem[] Commands()
        {
            var trigger = Card().GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorCardMenu");
            return Assert.IsType<MenuFlyout>(trigger.Flyout).Items.OfType<MenuItem>()
                .Where(item => item.Name == "InspectorRestore").ToArray();
        }
        async Task WaitForEditor()
        {
            while (!Card().GetVisualDescendants().OfType<Button>().Any(button =>
                AutomationProperties.GetAutomationId(button) == "InspectorAction-scale"))
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Task.Delay(20, timeout.Token);
            }
        }
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        await WaitForEditor();
        var toggle = Assert.Single(Commands());
        Assert.Equal(UiLanguage.Get("InspectorStandard"), toggle.Header);
        Assert.DoesNotContain(Card().GetVisualDescendants().OfType<Button>(), button => button.Name == "InspectorRestore");
        toggle.Command!.Execute(null);
        Assert.Equal(UiLanguage.Get("InspectorCustom"), toggle.Header);
        Card().IsExpanded = false;
        Assert.Empty(Commands());
        Assert.Null(toggle.Command);
        Card().IsExpanded = true;
        var restore = Assert.Single(Commands());
        Assert.Equal(UiLanguage.Get("InspectorCustom"), restore.Header);
        restore.Command!.Execute(null);
        await WaitForEditor();
        Assert.Equal(UiLanguage.Get("InspectorStandard"), Assert.Single(Commands()).Header);
        Assert.Same(original, studio.Document);
    }

    [AvaloniaFact]
    public async Task ChangingProjectDiscardsPendingButtonsAndUnloadsRegistrationsInSafeMode()
    {
        var source = SOURCE.Replace("editor.Set(\"gain\", .75);",
            "System.Threading.Thread.Sleep(300); editor.Set(\"gain\", .75);");
        var document = Example(source);
        await using var app = new McpStudioFixture(document, trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        var track = studio.Document.Sequence.Tracks.Single();
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        void Select()
        {
            editor.Select(new(track.Id, track.Clips.Single().Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            window.UpdateLayout();
        }
        Control? Find(string key) => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
            control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == key);
        Select();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        while (Find("InspectorAction-scale") is null)
        {
            window.UpdateLayout();
            await Task.Delay(20, deadline.Token);
        }
        var copy = ProjectCreationService.Create(app.Root, document with { Name = "Untrusted" });
        var beforeClick = studio.InspectorRequests;
        Assert.IsType<Button>(Find("InspectorAction-scale")).Command!.Execute(null);
        Assert.True(studio.InspectorRequests > beforeClick);
        studio.Attach(copy);
        var arrived = studio.InspectorRequests;
        Select();
        await Task.Delay(375, deadline.Token);
        Assert.False(studio.OutputTrusted);
        Assert.Equal(arrived, studio.InspectorRequests);
        Assert.Null(Find("InspectorAction-fade"));
        Assert.Null(Find("InspectorAction-scale"));
        Assert.NotNull(Find("ComponentInput-gain"));
        Assert.Equal(.38, studio.Document.Sequence.Tracks[0].Clips[0].Components[0].Parameters["gain"].Scalar);
        Assert.Null(studio.HistoryCheckpoint(studio.Document.TimelineId, true));
    }

    [AvaloniaFact]
    public async Task SafeModeBindsTypedComponentFieldsByStableInputPathWithoutExecutingTheScript()
    {
        await using var app = new McpStudioFixture(Example());
        var timelineId = app.Studio.Document.TimelineId;
        var objectId = app.Studio.Document.Sequence.Tracks[0].Clips[0].Components[0].Id;
        var item = Guid.NewGuid();
        var path = $"items/{item:N}/tag";
        await app.ApplyAsync([
            new { op = "property_set", objectId, field = "items", value = new { action = "insert", id = item } },
            new { op = "variable_add", objectId, field = "visible", name = "Enabled", value = false },
            new { op = "variable_add", objectId, field = "mode", name = "Ease", value = "Slow" },
            new { op = "variable_add", objectId, field = path, name = "Tag", text = "Variable" }
        ]);
        var read = await app.InvokeAsync("get_properties", new { timelineId, objectId });
        var fields = read.GetProperty("properties").EnumerateArray().ToDictionary(row => row.GetProperty("field").GetString()!);
        Assert.False(fields["visible"].GetProperty("manual").GetBoolean());
        Assert.Equal("Slow", fields["mode"].GetProperty("manual").GetString());
        Assert.Equal("Variable", fields[path].GetProperty("manual").GetString());
        Assert.False(fields[path].GetProperty("writable").GetBoolean());
        var failure = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "property_set", objectId, field = path, text = "Direct" }
        ]));
        Assert.Equal("read_only", failure.Code);
        Assert.False(app.Studio.OutputTrusted);
    }

    [AvaloniaFact]
    public async Task SafeModeEditsListAndTypedFieldsViaMcpAndPreservesStableAddresses()
    {
        await using var app = new McpStudioFixture(Example());
        var studio = app.Studio;
        ScriptComponent Current() => studio.Document.Sequence.Tracks.Single().Clips.Single().Components.Single();
        var objectId = Current().Id;
        var timelineId = studio.Document.TimelineId;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var field = $"items/{second:N}/value";
        object[] edits =
        [
            new { op = "property_set", objectId, field = "visible", value = false },
            new { op = "property_set", objectId, field = "mode", value = "Slow" },
            new { op = "property_set", objectId, field = "items", value = new { action = "insert", id = first } },
            new { op = "property_set", objectId, field = "items", value = new { action = "insert", id = second } },
            new { op = "property_set", objectId, field = $"items/{second:N}/tag", text = "  Item 2  " },
            new { op = "property_set", objectId, field, value = 4 },
            new { op = "key_set", objectId, field, value = 7, time = new { frame = 8 } },
            new { op = "property_set", objectId, field = "items", value = new { action = "move", id = second, index = 0 } }
        ];
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits,
            new { op = "property_set", objectId, field = "mode", value = "Unknown" }]));
        Assert.Null(Current().Fields);
        var reply = await app.ApplyAsync(edits);
        Assert.Equal([second, first], Current().Fields!.Lists["items"]);
        Assert.Equal("  Item 2  ", Current().Fields!.Values[$"items/{second:N}/tag"].Value);
        Assert.Equal(7, Current().Curves.Single(c => c.Property == field).Evaluate(8d / 30));
        var properties = await app.InvokeAsync("get_properties", new { timelineId, objectId });
        var fields = properties.GetProperty("properties").EnumerateArray().ToDictionary(row => row.GetProperty("field").GetString()!);
        Assert.False(fields["visible"].GetProperty("manual").GetBoolean());
        Assert.Equal("Slow", fields["mode"].GetProperty("manual").GetString());
        Assert.Equal(4, fields[field].GetProperty("manual").GetDouble());
        var expectedEditId = reply.GetProperty("editId").GetGuid();
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.Null(Current().Fields);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        await studio.SaveProjectAsync();
        var saved = ProjectStore.Open(studio.File!.Path).Document.Sequence.Tracks[0].Clips[0].Components[0];
        Assert.Equal([second, first], saved.Fields!.Lists["items"]);
        Assert.Equal(4, saved.Parameters[field].Scalar);
        Assert.False(studio.OutputTrusted);
    }
}
