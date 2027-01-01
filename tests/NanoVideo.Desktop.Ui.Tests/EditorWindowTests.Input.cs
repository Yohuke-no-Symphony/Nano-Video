using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class EditorWindowTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OlderWorkerFramesNeverReplaceANewerTextDraft(bool rebuildLayout)
    {
        var project = Project();
        var source = """
            using NanoVideo.Scripting;
            [EditorWindowMenu("Lab/Input")]
            public sealed class Input : EditorWindow
            {
                private string value = "";
                public override void CreateGUI(EditorWindowContext ui)
                {
                    value = ui.Text("draft", value);
                    ui.Label("heading", value);
                }
            }
            """;
        if (rebuildLayout)
        {
            source = source.Replace("ui.Label(\"heading\", value);", """
                if (value.Length == 1)
                {
                    ui.Label("hint", "Editing");
                }
                ui.Label("heading", value);
                """);
        }
        var build = ProjectScripts.Compile([project.Scripts.Single() with { Source = source }], TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        var update = new EditorWindowUpdate(build, [], EditorSnapshot.From(project, 0), new(), null, _ => { }, () => true);
        var seen = new List<string?>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Control? content = null;
        using var session = new EditorWindowSession("Input", Guid.NewGuid(), null, () => update, Respond);
        session.PropertyChanged += (_, _) => content = session.Content;
        TextBox Draft() => content!.GetLogicalDescendants().OfType<TextBox>().Single();
        Task Respond(EditorWindowUpdate current, EditorWindowEvent input, ScriptResult result)
        {
            if (input.Kind == "open")
            {
                ready.TrySetResult();
            }
            if (input.Kind == "change")
            {
                seen.Add(Draft().Text);
                if (input.Text == "A")
                {
                    // Continue typing exactly when the first response has been presented, before the second.
                    Draft().Text += "C";
                }
                if (input.Text.EndsWith('C'))
                {
                    finished.TrySetResult();
                }
            }
            return Task.CompletedTask;
        }
        session.Failed += () =>
        {
            if (!ready.TrySetException(new InvalidDataException(session.Error)))
            {
                finished.TrySetException(new InvalidDataException(session.Error));
            }
        };
        session.Refresh();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Draft().Text = "A";
        Draft().Text = "AB";
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["AB", "ABC", "ABC"], seen);
        Assert.Equal("ABC", Label(session));
    }

    private static ProjectDocument VectorProject()
    {
        var project = Project();
        var track = project.Sequence.Tracks.Single();
        var source = """
            using NanoVideo.Scripting;
            using NanoVideo.Core.Scripting;
            [EditorWindowMenu("Lab/Vector")]
            public sealed class VectorTool : EditorWindow
            {
                private string result = "ready";
                public override void CreateGUI(EditorWindowContext ui)
                {
                    ui.Vector("position", 1, 2);
                    if (ui.Event.Kind == "preview")
                    {
                        result = "preview";
                        ui.Preview(new EditorChangeSet(ui.Snapshot.Revision, ui.Snapshot.TimelineId)
                        {
                            TextChanges = [new(ui.Selection.ClipIds[0], "Temporary")]
                        });
                    }
                    if (ui.Event.Kind == "change")
                    {
                        result = "changed " + ui.Selection.ClipIds[0];
                    }
                    if (ui.Event.Kind == "cancel")
                    {
                        result = "cancel";
                    }
                    if (ui.Button("check", "Check"))
                    {
                        result += " done";
                    }
                    ui.Label("heading", result);
                }
            }
            """;
        return project with
        {
            Scripts = [project.Scripts.Single() with { Source = source }],
            Sequence = project.Sequence with
            {
                Tracks = [track with { Clips = [.. track.Clips, new(Guid.NewGuid(), "Other", ClipKind.Text, 2, 2) { Text = new("B") }] }]
            }
        };
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VectorDragCancelsOnSelectionChangeAndEndsANoopPreviewOnRelease(bool changeSelection)
    {
        await using var fixture = new McpStudioFixture(VectorProject(), trustFixture: true);
        await fixture.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var studio = fixture.Studio;
        var window = studio.Window;
        var track = studio.Document.Sequence.Tracks.Single();
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        var playback = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        Assert.True(playback.CanPlay, playback.Status);
        var editor = playback.Editor;
        editor.Select(new(track.Id, track.Clips[0].Id));
        await studio.OpenScriptWindowAsync("VectorTool");
        var session = Assert.Single(studio.ScriptWindows).Value;
        await Wait(window, () => session.Content?.GetVisualDescendants().OfType<VectorEditor>()
            .Any(vector => vector.Bounds.Width > 0) == true);
        var x = session.Content!.GetVisualDescendants().OfType<VectorEditor>().Single().XLabel;
        var start = x.TranslatePoint(new(x.Bounds.Width / 2, x.Bounds.Height / 2), window)!.Value;
        var end = start + new Vector(16, 0);
        var previews = 0;
        studio.PreviewRequested += _ => previews++;
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        Assert.NotEqual("1", x.Input.Text);
        await Wait(window, () => Label(session) == "preview" || session.HasError);
        Assert.Null(session.Error);
        Assert.True(previews > 0, playback.Status);
        var previous = previews;
        if (changeSelection)
        {
            editor.Select(new(track.Id, track.Clips[1].Id));
        }
        window.MouseUp(end, MouseButton.Left);
        session.Post(new("click", "check"));
        await Wait(window, () => Label(session)?.EndsWith(" done", StringComparison.Ordinal) == true || session.HasError);
        Assert.Null(session.Error);
        Assert.Equal(changeSelection ? "cancel done" : $"changed {track.Clips[0].Id} done", Label(session));
        Assert.True(previews > previous, "The committed preview was not restored after the gesture.");
        Assert.Equal(["A", "B"], studio.Document.Sequence.Tracks.Single().Clips.Select(clip => clip.Text!.Content));
    }
}
