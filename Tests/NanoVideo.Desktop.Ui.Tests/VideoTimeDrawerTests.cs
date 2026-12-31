using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VideoTimeDrawerTests
{
    private const double PRECISE = 350.74133333333333;

    [AvaloniaFact]
    public void ChangingFormatAndUnchangedEnterPreserveTheExactValue()
    {
        var saved = new List<double>();
        var model = new InspectorValue(PRECISE.ToString("R"), s => saved.Add(double.Parse(s)), () => false)
        {
            TimeRate = "30000/1001"
        };
        var entry = new InspectorEntry(model);
        entry.ShowTime(model);
        var time = Assert.IsType<VideoTimeDrawer>(entry.Input);
        var other = new Button();
        var window = new Window { Content = new StackPanel { Children = { entry, other } }, Width = 300, Height = 140 };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal("00:05:50.741", time.Text);
            Assert.True(time.Focus());
            Press(window, Key.Enter, PhysicalKey.Enter);
            var value = VideoTime.FromSeconds(PRECISE);
            foreach (var format in Enum.GetValues<VideoTimeFormat>())
            {
                time.SelectFormat(format);
                Assert.Equal(value.Format(format, new(30000, 1001), AudioMix.SAMPLE_RATE), time.Text);
                Assert.False(model.Changed);
            }
            time.SelectFormat(VideoTimeFormat.Clock);
            other.Focus();
            Assert.Empty(saved);
            Assert.Equal(PRECISE, double.Parse(model.Text));
            time.Focus();
            time.SelectionStart = 6;
            time.SelectionEnd = 8;
            Press(window, Key.Left, PhysicalKey.ArrowLeft);
            Assert.Equal("05", time.SelectedText);
            Press(window, Key.Right, PhysicalKey.ArrowRight);
            Assert.Equal("50", time.SelectedText);
            Press(window, Key.Up, PhysicalKey.ArrowUp);
            Assert.Equal("00:05:51.741", time.Text);
            Assert.Equal(PRECISE + 1, double.Parse(model.Text));
            Press(window, Key.Escape, PhysicalKey.Escape);
            Assert.Equal("00:05:50.741", time.Text);
            Assert.False(model.Changed);
            time.Text = "90f";
            Press(window, Key.Enter, PhysicalKey.Enter);
            Assert.Equal(3.003, Assert.Single(saved), 12);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ClickingAndDraggingTheSecondsPartPreviewsCancelsAndCommitsOnce()
    {
        var drawer = new VideoTimeDrawer { Draft = PRECISE.ToString("R"), Rate = "24", Width = 220 };
        var commits = new List<double>();
        var previews = new List<double>();
        var canceled = 0;
        drawer.Drag = new NumericDragLabel(drawer)
        {
            Preview = previews.Add, Completed = commits.Add, Canceled = () => canceled++
        };
        var window = new Window { Content = new StackPanel { Children = { drawer } }, Width = 240, Height = 90 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var text = Assert.Single(drawer.GetVisualDescendants().OfType<TextPresenter>());
            var rect = text.TextLayout.HitTestTextPosition(6);
            var origin = text.TranslatePoint(rect.Center, window)!.Value;
            window.MouseDown(origin, MouseButton.Left);
            window.MouseUp(origin, MouseButton.Left);
            Assert.Equal("50", drawer.SelectedText);
            var otherDigit = text.TranslatePoint(text.TextLayout.HitTestTextPosition(7).Center, window)!.Value;
            window.MouseDown(otherDigit, MouseButton.Left);
            window.MouseMove(otherDigit.WithX(otherDigit.X + 8));
            Assert.Equal(PRECISE + 2, previews.Last());
            Press(window, Key.Escape, PhysicalKey.Escape);
            window.MouseUp(otherDigit.WithX(otherDigit.X + 8), MouseButton.Left);
            Assert.Equal(1, canceled);
            Assert.Empty(commits);
            Assert.Equal(PRECISE.ToString("R"), drawer.Draft);
            window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(origin.WithX(origin.X + 4));
            window.MouseMove(origin.WithX(origin.X + 12));
            window.MouseUp(origin.WithX(origin.X + 12), MouseButton.Left);
            Assert.Equal(PRECISE + 3, Assert.Single(commits));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClipSegmentDragCancelsOrCreatesOneUndoableTimelineEditAtFullPrecision()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, PRECISE) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Clip timing", 160, 90, new(24))
        {
            Sequence = new() { Tracks = [track] }
        });
        var window = app.Studio.Window;
        var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var panel = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
        var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(new(track.Id, clip.Id));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var inspector = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
        var row = inspector.GetVisualDescendants().OfType<InspectorRow>()
            .First(r => r.Title == UiLanguage.Get("SequenceDuration"));
        var drawer = Assert.IsType<VideoTimeDrawer>(Assert.IsType<InspectorEntry>(row.Editor).Input);
        var text = Assert.Single(drawer.GetVisualDescendants().OfType<TextPresenter>());
        Point At(int digit) => text.TranslatePoint(text.TextLayout.HitTestTextPosition(digit).Center, window)!.Value;
        double Duration(ProjectDocument document) => document.Sequence.Tracks.Single().Clips.Single().Duration.TotalSeconds;
        var previews = new List<double>();
        var edits = new List<double>();
        editor.PreviewRequested += draft => previews.Add(Duration(draft));
        editor.Edited += draft => edits.Add(Duration(draft));
        var first = At(6);
        window.MouseDown(first, MouseButton.Left);
        window.MouseMove(first.WithX(first.X + 8));
        Assert.Equal(PRECISE + 2, previews.Last());
        Press(window, Key.Escape, PhysicalKey.Escape);
        window.MouseUp(first.WithX(first.X + 8), MouseButton.Left);
        Assert.Empty(edits);
        Assert.Equal(PRECISE, Duration(app.Studio.Document));
        Assert.Equal(PRECISE.ToString("R"), drawer.Draft);
        var second = At(7);
        window.MouseDown(second, MouseButton.Left);
        window.MouseMove(second.WithX(second.X + 4));
        window.MouseMove(second.WithX(second.X + 12));
        Assert.Equal(PRECISE + 3, previews.Last());
        Assert.Empty(edits);
        window.MouseUp(second.WithX(second.X + 12), MouseButton.Left);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PRECISE + 3, Assert.Single(edits));
        Assert.Equal(PRECISE + 3, Duration(app.Studio.Document));
        var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(Key.Z, modifier, PhysicalKey.Z, null);
        window.KeyRelease(Key.Z, modifier, PhysicalKey.Z, null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(PRECISE, Duration(app.Studio.Document));
    }

    [AvaloniaFact]
    public void TimelineAndExportUseTheEditedFrameRateAndKeepAnOpenEnd()
    {
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 400) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var source = ProjectDocument.CreateDefault("Ranges") with
        {
            Sequence = new() { Tracks = [track] }, FrameRate = new(24), Range = new(PRECISE)
        };
        ProjectDocument? saved = null;
        var timeline = new TimelineSettingsViewModel(source, next => saved = next);
        var panel = new TimelineSettingsView { DataContext = timeline };
        var export = new ExportOptionsViewModel(source, ".") { RangeMode = 2 };
        var options = new ExportOptionsView { DataContext = export };
        var window = new Window { Content = new StackPanel { Children = { panel, options } }, Width = 430, Height = 900 };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal("00:05:50.741", panel.StartField.Text);
            Assert.True(string.IsNullOrEmpty(panel.EndField.Text));
            timeline.ApplyCommand.Execute(null);
            Assert.Equal(source.Range, saved!.Range);
            timeline.Rate = "25";
            panel.StartField.Text = "50f";
            panel.EndField.Text = "00:00:04.500";
            timeline.ApplyCommand.Execute(null);
            Assert.Equal(new VideoRange(2, 4.5), saved!.Range);
            timeline.FullTrackCommand.Execute(null);
            Assert.True(string.IsNullOrEmpty(panel.EndField.Text));
            Assert.Equal("00:00:00.000", panel.StartField.Text);
            options.StartField.Text = "48f";
            options.EndField.Text = "00:00:03.250";
            Assert.Equal(new VideoRange(2, 3.25), export.Settings!.Range);
            options.EndField.Text = "00:99:05";
            Assert.False(export.CanExport);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BuiltInDurationsUseTimeFieldsAndKeepPhaseAndFrequencyNumeric()
    {
        var nodes = new[] { "Beat", "Oscillator", "Pulse", "VfxInitialize", "VfxTrail" }
            .Select((kind, index) => NodeCatalog.Create(kind, index * 300, 0)).ToArray();
        var editor = new GraphEditorView();
        editor.SetGraph(new(nodes, []));
        NodeField Field(string kind, string key) => editor.Canvas.Scene.Cards
            .Single(card => card.Members[0].Kind == kind).Fields.Single(field => field.Key == key);

        Assert.True(Field("Beat", "offset").IsTime);
        Assert.True(Field("Oscillator", "seconds").IsTime);
        Assert.False(Field("Oscillator", "frequency").IsTime);
        Assert.False(Field("Pulse", "phase").IsTime);
        Assert.Equal("00:00:03.000", Field("VfxInitialize", "life").Display);
        Assert.True(Field("VfxInitialize", "lifeSpread").IsTime);
        Assert.Equal("00:00:00.120", Field("VfxTrail", "duration").Display);
    }

    [AvaloniaFact]
    public void InlineTimePortUsesTheProjectRateAndCommitsSecondsToTheGraph()
    {
        var clock = new VisualNode(Guid.NewGuid(), "Code", "Clock", 0, 0)
        {
            Ports = [new("delay", "Delay", "Number", false) { Widget = "time", Minimum = 0, Maximum = 400 }],
            Settings = new() { ["delay"] = "350.74133333333333" }
        };
        var editor = new GraphEditorView();
        editor.SetGraph(new([clock], []));
        var window = new Window { Content = editor, Width = 700, Height = 360 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var canvas = editor.Canvas;
            canvas.TimeRate = new(25);
            var field = canvas.Scene.Cards.Single().Fields.Single(item => item.Key == "delay");
            Assert.Equal("00:05:50.741", field.Display);
            var point = canvas.TranslatePoint(canvas.ToScreen(field.Bounds.Center), window)!.Value;
            var edits = new List<NodeGraph>();
            editor.Edited += edits.Add;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var drawer = Assert.Single(canvas.GetVisualChildren().OfType<VideoTimeDrawer>());
            Assert.Equal(field.Display, drawer.Text);
            foreach (var invalid in new[] { "00:67:00.000", "-1f", "401s" })
            {
                drawer.Text = invalid;
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.Empty(edits);
                Assert.Same(drawer, Assert.Single(canvas.GetVisualChildren().OfType<VideoTimeDrawer>()));
            }
            drawer.Text = "30f";
            Press(window, Key.Enter, PhysicalKey.Enter);
            Assert.Equal("1.2", Assert.Single(edits).Nodes.Single().Settings["delay"]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ComponentAndDataAssetUseTheSameTypedDrawerWithoutChangingOrdinaryNumbers()
    {
        var component = new ScriptAsset(Guid.NewGuid(), "Code", "Clock", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [ComponentMenu("Timing/Clock")]
            public sealed class Clock
            {
                [Input("delay", "Delay", 350.74133333333333)]
                public VideoTime Delay { get; set; }
                [Input("speed", "Speed", 1)]
                public double Speed { get; set; }
                [Output("result", "Result")]
                public double Result { get; private set; }
                public void Evaluate(FrameContext frame, ComponentInputs input) => Result = Delay.TotalSeconds * Speed;
            }
            """, []) { Path = "Assets/Clock.cs" };
        var data = new ScriptAsset(Guid.NewGuid(), "Code", "ClockOptions", """
            using NanoVideo.Core.Assets;
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;

            [CreateAssetMenu("Timing/Options", Id = "test.clock")]
            public sealed class ClockOptions : DataAsset
            {
                [Input("offset", "Offset", -0.25)] public VideoTime Offset { get; set; }
            }
            """, []) { Path = "Assets/ClockOptions.cs" };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, PRECISE)
        {
            Shape = new(), Components = [new(Guid.NewGuid(), component.Id)]
        };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Clock", 160, 90, new(30))
        {
            Scripts = [component, data], Sequence = new() { Tracks = [track] }
        }, trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        window.ShowPanel(WorkbenchPanel.Properties);
        var panels = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
        var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
        var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
        editor.Select(new(track.Id, clip.Id));
        void Render()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        TextBox Input(string id)
        {
            Render();
            return inspector.GetVisualDescendants().OfType<Grid>().Single(grid =>
                AutomationProperties.GetAutomationId(grid) == "ComponentInput-" + id).Children.OfType<TextBox>().Single();
        }
        var delay = Assert.IsType<VideoTimeDrawer>(Input("delay"));
        Assert.Equal("00:05:50.741", delay.Text);
        Assert.IsType<TextBox>(Input("speed"));
        delay.Focus();
        delay.Text = "00:00:01:15";
        Press(window, Key.Enter, PhysicalKey.Enter);
        Render();
        Assert.Equal(1.5, studio.Document.Sequence.Tracks.Single().Clips.Single().Components.Single().Parameters["delay"].Scalar);
        var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
        var menu = tree.DataCreationItems!().Single(item => Equals(item.Header, "Timing"));
        Assert.Single(menu.Items.OfType<MenuItem>()).Command!.Execute(null);
        var offset = Assert.IsType<VideoTimeDrawer>(Input("offset"));
        Assert.Equal("-00:00:00.250", offset.Text);
        offset.Focus();
        offset.Text = "48000smp";
        Press(window, Key.Enter, PhysicalKey.Enter);
        Render();
        var resource = studio.Document.Resources.Single(item => item.Extension == ".nvasset");
        var document = DataAssetDocument.Parse(resource.Source)!;
        Assert.Equal(VideoTime.FromSamples(48000, AudioMix.SAMPLE_RATE).TotalSeconds, document.Data.GetProperty("offset").GetDouble());
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }
}
