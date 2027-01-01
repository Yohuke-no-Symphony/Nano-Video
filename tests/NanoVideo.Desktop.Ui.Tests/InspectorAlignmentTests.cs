using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorAlignmentTests
{
    [AvaloniaFact]
    public void ComponentCardAndDescriptionsFollowTheWindowsThemeAfterAttachment()
    {
        var label = InspectorRow.Description("Selected asset");
        var card = new InspectorCard(Guid.NewGuid(), "Content", "Layers", "Content", "", true,
            body => body.Children.Add(label));
        var window = new Window { Width = 310, Height = 150, Content = card };
        try
        {
            window.Show();
            var surface = card.FindControl<Border>("Frame")!;
            var heading = card.FindControl<TextBlock>("Caption")!;
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light, ThemeVariant.Dark })
            {
                window.RequestedThemeVariant = theme;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var palette = new WorkbenchPalette(card);
                Assert.Equal(palette.Surface.ToString(), surface.Background?.ToString());
                Assert.Equal(palette.Text.ToString(), label.Foreground?.ToString());
                Assert.Equal(palette.Text.ToString(), heading.Foreground?.ToString());
                Assert.NotEqual(palette.Text.ToString(), palette.Surface.ToString());
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void GroupedActionsReflowWithoutChangingTheColumnsInsideADirectVectorEditor()
    {
        var vector = new VectorEditor(new() { Text = "12" }, new() { Text = "9" });
        var row = new InspectorRow("Offset", vector);
        var actions = new Grid { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 4 };
        var first = new Button { Width = 24 };
        var second = new Button { Width = 24 };
        Grid.SetColumn(second, 1);
        actions.Children.Add(first);
        actions.Children.Add(second);
        row.AddAction(actions);
        var window = new Window { Width = 130, Height = 120, Content = row };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal(1, Grid.GetRow(vector));
            Assert.True(vector.Bounds.Top >= actions.Bounds.Bottom);
            Assert.Equal(4, vector.ColumnDefinitions.Count);
            Assert.Equal(3, Grid.GetColumn(vector.YLabel.Input));
            window.Width = 332;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(0, Grid.GetRow(vector));
            Assert.True(vector.Bounds.Right <= actions.Bounds.Left);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DefaultScriptFieldsShareColumnsAndVectorAxesAdaptToAvailableSpace()
    {
        var id = Guid.NewGuid();
        var source = ScriptLanguage.CreateClass("Component", "Meter", id)
            .Replace("public double Energy { get; set; }",
                "public double Energy { get; set; }\n[Input(\"axis\", \"Axis\", 1, 2, 3)] public Vector3 Axis { get; set; }");
        var script = new ScriptAsset(id, "Code", "Meter", source, []) { Path = "Assets/Meter.cs" };
        var clock = new MusicController(Guid.NewGuid(), "Clock") { Beats = BeatMap.Manual(120, 0, 5) };
        var component = new ScriptComponent(Guid.NewGuid(), id)
        {
            Parameters = new() { ["gain"] = .25, ["axis"] = new(2, 3, 4) },
            Music = new()
            {
                ["energy"] = new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = clock.Id, Output = "Pulse" }
            }
        };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 5) { Shape = new(), Components = [component] };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(new ProjectDocument("Alignment", 320, 180, new(30))
        {
            Scripts = [script], Sequence = new() { Tracks = [track], Controllers = [clock] }
        });
        var window = app.Studio.Window;
        var panels = window.Workbench.Tools.ToDictionary(item => item.Panel, item => item.Body.Content);
        var timeline = Assert.IsType<TimelinePanel>(panels[WorkbenchPanel.Timeline]);
        var inspector = Assert.IsType<ScrollViewer>(panels[WorkbenchPanel.Properties]);
        window.ShowPanel(WorkbenchPanel.Properties);
        Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, clip.Id));
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var card = inspector.GetVisualDescendants().OfType<InspectorCard>().Single(item => item.Id == component.Id);
        T Find<T>(string name) where T : Control => card.GetVisualDescendants().OfType<T>()
            .Single(control => AutomationProperties.GetAutomationId(control) == name);
        var picker = card.GetVisualDescendants().OfType<AssetReferencePicker>().Single(field => field.Tag is not PropertyDriver);
        var scalar = Find<Grid>("ComponentInput-gain");
        var bound = Find<AssetReferencePicker>("ComponentInput-energy");
        var vector = Find<Grid>("ComponentInput-axis");
        var axes = vector.Children.OfType<VectorEditor>().Single();
        var number = scalar.Children.OfType<TextBox>().Single();
        static Button Key(Grid grid) => grid.Children.OfType<Button>()
            .Single(button => button.Content is WorkbenchIcon { Kind: "Keyframe" });
        double Left(Control control) => control.TranslatePoint(default, card)!.Value.X;
        void Resize(double width)
        {
            card.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            foreach (var label in axes.Labels)
            {
                Assert.True(label.Bounds.Width > 0 && label.Bounds.Right <= label.Input.Bounds.Left);
                Assert.True(label.Input.Bounds.Width >= label.Input.MinWidth);
                Assert.True(label.Input.Bounds.Right <= axes.Bounds.Width + 1);
            }
        }
        void CheckColumns()
        {
            var left = Left(picker);
            Assert.True(left > 0);
            Control[] fields = [number, axes.XLabel, bound, Find<TextBlock>("ComponentOutput-scale")];
            Assert.All(fields, value => Assert.InRange(Left(value), left - 1, left + 1));
            Assert.Equal(0, Grid.GetRow(vector));
            Assert.All(axes.Labels, label => Assert.Equal(0, Grid.GetRow(label.Input)));
            Assert.InRange(Left(Key(vector)), Left(Key(scalar)) - 1, Left(Key(scalar)) + 1);
            Assert.InRange(Left(bound) + bound.Bounds.Width, left + picker.Bounds.Width - 1, left + picker.Bounds.Width + 1);
            Assert.True(Left(number) + number.Bounds.Width <= Left(Find<Button>("InspectorReset-gain")) + 1);
        }

        // The 332 px inspector leaves 308 px for the card after the surrounding panel padding.
        Resize(308);
        CheckColumns();
        Resize(148);
        Assert.Equal(1, Grid.GetRow(axes));
        Assert.Equal([0, 1, 2], axes.Labels.Select(label => Grid.GetRow(label.Input)));
        Assert.True(Left(Key(vector)) + Key(vector).Bounds.Width <= card.Bounds.Width);
        Resize(420);
        CheckColumns();
    }
}
