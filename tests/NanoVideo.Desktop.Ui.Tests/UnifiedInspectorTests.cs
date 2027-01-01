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
    public void RenderOrderFollowsSourceEvenWhenNumbersMatchAndResetsInOneRow()
    {
        var root = Directory.CreateTempSubdirectory("nv-inspector-queue-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var item = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid()) { RenderQueue = 100 };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(item.Id) };
        var clip = new Clip(Guid.NewGuid(), "Plate", ClipKind.Shape, 0, 3)
        {
            Effects = [effect], Shape = new(), QueueSourceId = item.Id
        };
        var track = new Track(Guid.NewGuid(), "Screen", TrackKind.Standard) { Clips = [clip] };
        var document = ProjectDocument.CreateDefault("Queue") with
        {
            Sequence = new() { Tracks = [track] },
            Resources = [new(item.Id, "Assets/Plate.nvmat", JsonSerializer.Serialize(item))]
        };
        var project = ProjectCreationService.Create(root.FullName, document);
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var main = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            InspectorSection Queue() => main.GetVisualDescendants().OfType<InspectorSection>().Single(s => s.Name == "InspectorQueue");
            string? Source() => Queue().GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "InspectorSectionSummary").Text;
            Assert.Equal(UiLanguage.Get("ProjectMaterial") + " · 100", Source());
            Assert.False(Queue().IsExpanded);
            var toggle = Queue().GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorSectionToggle");
            toggle.Focus();
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.True(Queue().IsExpanded);
            Render(window);
            var reset = Queue().GetVisualDescendants().OfType<Button>().Single(b => b.Name == "QueueReset");
            Assert.True(reset.IsEffectivelyVisible);
            Assert.Contains(reset.GetVisualParent()!.GetVisualDescendants(), c => c is TextBox);
            Click(main, "QueueReset");
            Render(window);
            Assert.Equal(UiLanguage.Get("MaterialAutomatic") + " · 100", Source());
            Assert.Null(studio.Document.Sequence.Tracks.Single().Clips.Single().QueueSourceId);
            editor.SelectMany([new(track.Id, clip.Id, Property: "Opacity", KeyTime: 0),
                new(track.Id, clip.Id, Property: "Opacity", KeyTime: 1)], keys: true, extend: false);
            Render(window);
            Assert.DoesNotContain(main.GetVisualDescendants(), c => c is TextBox);
            Assert.Contains(main.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == UiLanguage.Format("InspectorSelectedKeys", 2));
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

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
            var typography = a.Body.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Name == "InspectorTypography");
            var channels = typography.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "PropertyDrivers").ToArray();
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
    public async Task LegacyTextAndSharedStyleCanBindTheBundledSansFontExplicitly()
    {
        var root = Directory.CreateTempSubdirectory("nv-legacy-font-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var style = new TextStyleAsset(Guid.NewGuid(), new() { Family = "Old typeface", FaceIndex = 3 });
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = TextStyles.Apply(new("Caption"), style.Style)
        };
        var track = new Track(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [clip] };
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Legacy", 320, 180, new(30))
        {
            Resources = [new(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style))],
            Sequence = new() { Tracks = [track] }
        });
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var sans = DefaultFonts.Resources.Single(item => item.Id == DefaultFonts.SansId);
            void Bind()
            {
                Render(window);
                var picker = primary.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "StyleProjectFont");
                Assert.Equal(0, picker.SelectedIndex);
                Assert.StartsWith(UiLanguage.Get("StyleDefaultFont"), Assert.IsType<string>(picker.SelectedItem));
                picker.SelectedItem = sans.Name;
                Render(window);
            }
            void Verify(TextStyle changed)
            {
                Assert.Equal(DefaultFonts.SansId, changed.FontAssetId);
                Assert.Equal(0, changed.FaceIndex);
                Assert.Empty(changed.Family);
            }
            editor.Select(new(track.Id, clip.Id));
            Bind();
            Verify(studio.Document.Sequence.Tracks.Single().Clips.Single().Text!);
            assets.SelectResource(style.Id);
            Bind();
            var resource = studio.Document.Resources.Single(item => item.Id == style.Id);
            Verify(JsonSerializer.Deserialize<TextStyleAsset>(resource.Source)!.Style);
            Assert.Single(studio.Document.Resources, item => item.Id == sans.Id);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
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
            var inspector = workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);
            var preview = Assert.IsType<InspectorSection>(inspector.Preview.Content);
            Assert.Single(preview.GetVisualDescendants().OfType<TextBox>(), box => box.Name == "InspectorStyleSample");
            preview.IsExpanded = false;
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == UiLanguage.Get("InspectorShared"));
            Assert.Single(primary.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == shared.Name);
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == shared.Path);
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<Button>(), b => b.Name == "PropertyDrivers");
            Click(primary, "InspectorPin");
            var pin = Assert.Single(workbench.Inspectors);
            editor.Select(default);
            editor.Select(text);
            Render(window);
            Assert.Equal("Independent", Content(primary).Text);
            Assert.Null(inspector.Preview.Content);
            Assert.True(Assert.IsType<InspectorSection>(pin.Preview.Content).IsExpanded);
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
            Render(window);
            Assert.False(Assert.IsType<InspectorSection>(inspector.Preview.Content).IsExpanded);
            Assert.Single(primary.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == shared.Name);
            assets.SelectResource(studio.Document.TimelineId);
            Render(window);
            Assert.Single(primary.GetVisualDescendants().OfType<InspectorHeader>());
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<Button>(), b => b.Name == "StyleBold");
            Assert.Contains(pin.Body.GetVisualDescendants().OfType<Button>(), b => b.Name == "StyleBold");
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
            Assert.False(workbench.IsVisible(WorkbenchPanel.Effects));
            Assert.DoesNotContain(workbench.Tools, tool => tool.Panel == WorkbenchPanel.Effects);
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
