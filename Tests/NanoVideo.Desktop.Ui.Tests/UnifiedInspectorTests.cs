using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class UnifiedInspectorTests
{
    [AvaloniaFact]
    public async Task PinnedTextInspectorsEditOnlyTheirOwnObjectsAndRecoverAfterUndo()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspectors-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Inspect"));
        try
        {
            studio.Attach(project);
            window.Show();
            var workbench = window.Workbench;
            var tools = workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            Assert.False(workbench.IsVisible(WorkbenchPanel.Styles));
            Assert.False(workbench.IsVisible(WorkbenchPanel.Effects));
            editor.InsertLayer(ClipKind.Text);
            var first = editor.Selection;
            editor.ChangeText(first.ClipId!.Value, "Alpha");
            Render(window);
            Assert.Equal("Alpha", Content(primary).Text);
            Click(primary, "InspectorPin");
            var a = Assert.Single(workbench.Inspectors);
            editor.InsertLayer(ClipKind.Text);
            var second = editor.Selection;
            editor.ChangeText(second.ClipId!.Value, "Beta");
            Render(window);
            Assert.Equal("Beta", Content(primary).Text);
            Click(primary, "InspectorPin");
            Assert.Equal(2, workbench.Inspectors.Count);
            var b = workbench.Inspectors.Last();
            Render(window);
            Assert.Equal("Alpha", Content(a.Body).Text);
            Assert.Equal("Beta", Content(b.Body).Text);
            Assert.True(workbench.Capture().IsValid());
            var alpha = Content(a.Body);
            var channels = a.Body.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "PropertyDrivers").ToArray();
            Assert.Equal(8, channels.Length);
            Assert.All(channels, b => Assert.True(b.IsVisible));
            Assert.True(alpha.Focus());
            alpha.SelectionStart = 1;
            alpha.SelectionEnd = 3;
            Assert.All(channels, b => Assert.False(b.IsVisible));
            alpha.SelectionStart = 3;
            Assert.All(channels, b => Assert.True(b.IsVisible));
            alpha.SelectionStart = 1;
            Click(a.Body, "StyleBold");
            Render(window);
            TextLayer Read(Guid id) => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Text!;
            var run = Assert.Single(Read(first.ClipId.Value).Runs);
            Assert.Equal((1, 3), (run.Start, run.End));
            Assert.True(run.Style.Bold);
            Assert.Empty(Read(second.ClipId.Value).Runs);
            Assert.Equal(second.ClipId, editor.Selection.ClipId);
            editor.Select(first);
            Click(b.Body, "StyleItalic");
            Assert.True(Read(second.ClipId.Value).Italic);
            Assert.False(Read(first.ClipId.Value).Italic);
            editor.Delete();
            Render(window);
            Assert.DoesNotContain(a.Body.GetVisualDescendants().OfType<TextBox>(), field => field.Name == "StyleContent");
            Assert.Contains(a.Body.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == UiLanguage.Get("InspectorUnavailable"));
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command).ExecuteAsync(null);
            Render(window);
            Assert.Equal("Alpha", Content(a.Body).Text);
            Assert.Equal("Beta", Content(b.Body).Text);
            Click(a.Body, "InspectorUnpin");
            Assert.Same(b, Assert.Single(workbench.Inspectors));
            workbench.CloseInspector(b);
            Assert.Empty(workbench.Inspectors);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task SharedInspectorAndInstanceEditIndependentLiveTargets()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-shared-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Inspect"));
        try
        {
            studio.Attach(project);
            window.Show();
            var workbench = window.Workbench;
            var tools = workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            editor.InsertLayer(ClipKind.Text);
            var text = editor.Selection;
            editor.ChangeText(text.ClipId!.Value, "Independent");
            await studio.ResourceCommandAsync("NewStyle", null);
            var shared = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle");
            Render(window);
            Assert.Contains(primary.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == UiLanguage.Get("InspectorShared"));
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<Button>(), b => b.Name == "PropertyDrivers");
            Click(primary, "InspectorPin");
            var pin = Assert.Single(workbench.Inspectors);
            editor.Select(default);
            editor.Select(text);
            Render(window);
            Assert.Equal("Independent", Content(primary).Text);
            Click(pin.Body, "StyleItalic");
            Render(window);
            TextStyle Style() => JsonSerializer.Deserialize<TextStyleAsset>(studio.Document.Resources.Single(r => r.Id == shared.Id).Source)!.Style;
            TextLayer Layer() => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == text.ClipId).Text!;
            Assert.True(Style().Italic);
            Assert.False(Layer().Italic);
            Click(primary, "StyleBold");
            Assert.True(Layer().Bold);
            Assert.False(Style().Bold);
            Render(window);
            Click(pin.Body, "InspectorLocate");
            Assert.Equal(shared.Id, Assert.IsType<AssetTreeRow>(assets.Tree.SelectedItem).Id);
            workbench.CloseInspector(pin);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task LayoutAndTimelineChangesKeepThePinOnItsOriginalSource()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-layout-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Inspect"));
        var first = file.Document.TimelineId;
        var second = TimelineFiles.Create(file.Document, "Other");
        var project = ProjectStore.Persist(file with { Document = TimelineFiles.Select(second, first) });
        try
        {
            studio.Attach(project);
            window.Show();
            var workbench = window.Workbench;
            var tools = workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var styles = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Styles]);
            editor.InsertLayer(ClipKind.Text);
            var clip = editor.Selection.ClipId!.Value;
            editor.ChangeText(clip, "Original");
            Render(window);
            Click(primary, "InspectorPin");
            var pin = Assert.Single(workbench.Inspectors);
            workbench.Apply(new(LayoutNode.Split(1, false,
                LayoutNode.Group(.6, WorkbenchPanel.Timeline, WorkbenchPanel.Preview),
                LayoutNode.Group(.4, WorkbenchPanel.Properties, WorkbenchPanel.Styles, WorkbenchPanel.Effects)), []));
            window.ShowPanel(WorkbenchPanel.Styles);
            Render(window);
            Assert.Equal("Original", Content(styles).Text);
            Assert.True(workbench.IsVisible(WorkbenchPanel.Effects));
            Assert.Same(pin, Assert.Single(workbench.Inspectors));
            Assert.Equal("Original", Content(pin.Body).Text);
            workbench.Apply(WorkbenchLayout.Studio);
            Render(window);
            Assert.Equal("Original", Content(primary).Text);
            Click(primary, "InspectorDetached");
            Render(window);
            Assert.True(workbench.IsFloating(WorkbenchPanel.Styles));
            Assert.Equal("Original", Content(styles).Text);
            workbench.Hide(WorkbenchPanel.Styles);
            Render(window);
            Assert.Equal("Original", Content(primary).Text);
            await studio.SwitchTimelineAsync(second.TimelineId);
            editor.InsertLayer(ClipKind.Text);
            Render(window);
            Assert.DoesNotContain(pin.Body.GetVisualDescendants().OfType<TextBox>(), field => field.Name == "StyleContent");
            Assert.Contains(pin.Body.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == UiLanguage.Get("InspectorOtherTimeline"));
            Click(pin.Body, "InspectorLocate");
            Render(window);
            Assert.Equal(first, studio.Document.TimelineId);
            Assert.Equal(clip, editor.Selection.ClipId);
            Assert.Equal("Original", Content(pin.Body).Text);
            Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(pin.Body)).Close();
            Render(window);
            Assert.Empty(workbench.Inspectors);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    private static TextBox Content(Control owner) => owner.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StyleContent");

    private static void Click(Control owner, string name)
    {
        var button = owner.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
        Assert.True(button.IsEffectivelyEnabled);
        button.Command!.Execute(null);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var host in window.OwnedWindows.Prepend(window))
        {
            host.UpdateLayout();
            using var frame = host.CaptureRenderedFrame();
        }
    }
}
