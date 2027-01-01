using static NanoVideo.Desktop.Ui.Tests.InspectorFixtures;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class SourceMonitorTests
{
    [AvaloniaFact]
    public Task MissingSourceLogsTheAssetWithoutCoveringTheMonitor() =>
        WithStudio(1590, async (studio, _, _, audio) =>
        {
            var path = AssetCatalog.Resolve(studio.File!, audio);
            File.Move(path, path + ".missing");
            await studio.OpenSourceAsync(audio);
            File.Move(path + ".missing", path);
            Render(studio.Window);
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            var console = studio.ConsoleModel;
            console.ShowHistory = true;
            var entry = Assert.Single(console.Rows, row => row.AssetId == audio.Id);
            Assert.True(entry.Error);
            Assert.Equal(audio.Path, entry.Path);
            Assert.Equal(1, entry.Count);
            Assert.Contains(audio.Name, entry.Message);
            Assert.True(view.Model.Empty);
            Assert.False(view.Resume.IsEffectivelyVisible);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsEffectivelyVisible && block.Text == entry.Message);
        });

    [AvaloniaFact]
    public Task ReferenceClickPingsAndDoubleClickOpensTheSourceOnce() =>
        WithStudio(1590, async (studio, program, image, _) =>
        {
            var window = studio.Window;
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            var inspector = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
            var document = studio.Document;
            var track = document.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            program.Editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            var field = inspector.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(picker => picker.Picker.Name == "InspectorClipSource");
            field.BringIntoView();
            Render(window);
            var thumbnail = Assert.Single(field.GetVisualDescendants().OfType<AssetThumbnail>());
            var point = thumbnail.TranslatePoint(new Rect(thumbnail.Bounds.Size).Center, window)!.Value;
            var requests = new List<Guid>();
            tree.PreviewRequested += (asset, _) => requests.Add(asset.Id);
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.True(tree.Model.Find(image.Id)!.IsPinged);
            Assert.Empty(requests);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Source));
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(image.Id, Assert.Single(requests));
            for (var i = 0; i < 100 && studio.SourceMonitor.Loading; i++)
            {
                await Task.Delay(15, TestContext.Current.CancellationToken);
            }
            Render(window);
            Assert.True(window.Workbench.IsVisible(WorkbenchPanel.Source));
            Assert.Equal(image.Id, studio.SourceMonitor.Player?.Asset.Id);
            Assert.Equal(clip.Id, program.Editor.Selection.ClipId);
            Assert.Same(document, studio.Document);
        });

    [AvaloniaTheory]
    [InlineData(1700, true)]
    [InlineData(960, false)]
    public Task DoubleClickOpensASilentSourceAndItsOwnKeysWithoutMovingTheProgram(int width, bool split) =>
        WithStudio(width, async (studio, program, image, _) =>
        {
            var window = studio.Window;
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            var model = view.Model;
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Source));
            var row = tree.Model.Find(image.Id)!;
            tree.Tree.ScrollIntoView(row);
            Render(window);
            var item = Assert.IsType<ListBoxItem>(tree.Tree.ContainerFromItem(row));
            var center = item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.False(window.Workbench.IsVisible(WorkbenchPanel.Source));
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            for (var i = 0; i < 100 && model.Player is null && model.Error == ""; i++)
            {
                await Task.Delay(15, TestContext.Current.CancellationToken);
            }
            Render(window);
            Assert.Equal("", model.Error);
            Assert.Equal(image.Id, model.Asset?.Id);
            Assert.True(view.IsEffectivelyVisible);
            Assert.Same(window, TopLevel.GetTopLevel(view));
            var preview = Tool<PreviewPanel>(studio, WorkbenchPanel.Preview);
            Assert.Equal(split, preview.IsEffectivelyVisible && TopLevel.GetTopLevel(preview) == window);
            Assert.True(window.Workbench.Capture().IsValid());
            Assert.False(model.Playing);
            Assert.NotNull(view.Picture.Source);
            Assert.True(view.IsKeyboardFocusWithin, $"Focus {window.FocusManager.GetFocusedElement()} / {view.Bounds} / focusable {view.Focusable}");
            var old = program.Position;
            model.Seek(1.25);
            KeyTap(window, Key.I);
            model.Seek(3.25);
            KeyTap(window, Key.O);
            Assert.Equal(new SourceSelection(image.Id, 1.25, 3.25), model.Selection);
            KeyTap(window, Key.Space);
            Assert.True(model.Playing);
            Assert.False(program.Playing);
            KeyTap(window, Key.Space);
            Assert.False(model.Playing);
            Assert.Equal(old, program.Position);
            window.Workbench.Hide(WorkbenchPanel.Source);
            Render(window);
            window.ShowPanel(WorkbenchPanel.Source);
            Render(window);
            Assert.Equal(1.25, model.Selection!.In.TotalSeconds);
            Assert.True(view.IsEffectivelyVisible);
        });

    [AvaloniaFact]
    public Task MiddleDragScrollsTheZoomedPictureWithoutChangingSourceMarks() =>
        WithStudio(1590, async (studio, _, image, _) =>
        {
            await studio.OpenSourceAsync(image);
            var window = studio.Window;
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            var selection = view.Model.Selection;
            view.Model.Scale = 8;
            Render(window);
            var scroll = view.PictureScroll;
            var start = scroll.TranslatePoint(new Rect(scroll.Bounds.Size).Center, window)!.Value;
            var delta = new Vector(32, 24);
            window.MouseDown(start, MouseButton.Middle);
            window.MouseMove(start - delta / 2);
            window.MouseMove(start - delta);
            window.MouseUp(start - delta, MouseButton.Middle);
            Assert.Equal(delta, scroll.Offset);
            Assert.Equal(selection, view.Model.Selection);
            Assert.Equal(8, view.Model.Scale);
        });

    [AvaloniaFact]
    public Task NamedSelectionPlacesWithHandlesAndHasIndependentUndoAndLocalState() =>
        WithStudio(1650, async (studio, program, image, _) =>
        {
            await studio.OpenSourceAsync(image);
            var model = studio.SourceMonitor;
            model.MarkIn(1.5);
            model.MarkOut(3.25);
            var saved = studio.SaveSubclip("桥下");
            var assetCount = studio.Document.Assets.Length;
            model.ClearMarks();
            Assert.Equal(5, model.Selection!.Duration);
            Assert.Equal(saved, Assert.Single(studio.Document.Subclips));
            model.Select(saved);
            var track = studio.Document.Sequence.Tracks[0];
            program.Editor.Select(new(track.Id, track.Clips[0].Id));
            program.Seek(1);
            Assert.Equal(1, program.Position);
            await studio.PlaceSourceAsync(SourcePlacement.Insert);
            var clips = studio.Document.Sequence.Tracks.Single().Clips.OrderBy(c => c.Start).ToArray();
            Assert.Equal(3, clips.Length);
            Assert.Equal(image.Id, clips[1].AssetId);
            Assert.Equal(1.5, clips[1].SourceIn.TotalSeconds);
            Assert.Equal(1.75, clips[1].Duration.TotalSeconds);
            Assert.Equal(1, clips[1].Start);
            Assert.Equal(2.75, clips[2].Start.TotalSeconds);
            Assert.Equal(clips[1].Id, program.Editor.Selection.ClipId);
            model.ClearMarks();
            Assert.Equal(1.75, clips[1].Duration.TotalSeconds);
            Assert.Equal(assetCount, studio.Document.Assets.Length);
            await Execute(studio, "Undo");
            Assert.Single(studio.Document.Sequence.Tracks.Single().Clips);
            await Execute(studio, "UndoProject");
            Assert.Empty(studio.Document.Subclips);
            await Execute(studio, "RedoProject");
            await Execute(studio, "Save");
            model.MarkIn(.125);
            model.MarkOut(4);
            model.Seek(2);
            model.Scale = 2;
            studio.Attach(ProjectStore.Open(studio.File!.Path));
            await studio.OpenSourceAsync(studio.Document.Assets.Single(item => item.Id == image.Id));
            Assert.Equal(saved, Assert.Single(model.Subclips));
            Assert.Equal(2, model.Position);
            Assert.Equal(2, model.Scale);
            Assert.Equal(new SourceSelection(image.Id, .125, 4), model.Selection);
            model.Select(saved);
            Assert.Equal(saved.Selection, model.Selection);
        });

    [AvaloniaFact]
    public Task InvalidNamedSelectionDoesNotUseThePreviousRangeOrDestroyTemporaryMarks() =>
        WithStudio(1590, async (studio, _, image, _) =>
        {
            await studio.OpenSourceAsync(image);
            var model = studio.SourceMonitor;
            model.MarkIn(1);
            model.MarkOut(3);
            var a = studio.SaveSubclip("A");
            var b = new NamedSubclip(Guid.NewGuid(), "B", new(image.Id, 6, 12));
            studio.Edit(ProjectSubclips.Add(studio.Document, b));
            var before = studio.Document;
            model.Select(b);
            Assert.Null(model.Active);
            Assert.Null(model.Selection);
            Assert.Contains("B", model.Error);
            var panel = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Render(studio.Window);
            Assert.False(panel.NewLayer.IsEffectivelyEnabled);
            Assert.False(panel.SaveRange.IsEffectivelyEnabled);
            Assert.False(panel.DragRange.IsEffectivelyEnabled);
            Assert.True(panel.Resume.IsEffectivelyVisible);
            await studio.PlaceSourceAsync(SourcePlacement.Place);
            Assert.Equal(before, studio.Document);
            Assert.Throws<InvalidOperationException>(() => studio.SaveSubclip("stale"));
            model.Select(a);
            Assert.Equal(a, model.Active);
            Assert.Equal(a.Selection, model.Selection);
            model.MarkIn(.75);
            model.MarkOut(4);
            var temporary = model.Selection;
            model.Select(b);
            panel.Resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(model.Active);
            Assert.Equal(temporary, model.Selection);
            model.Select(b);
            await studio.OpenSourceAsync(image);
            Assert.Equal(temporary, model.Selection);
        });

    [AvaloniaFact]
    public Task RangePickerSupportsVirtualizedSearchAndKeyboardPreviewAcrossDuplicateNames() =>
        WithStudio(1590, async (studio, _, image, _) =>
        {
            await studio.OpenSourceAsync(image);
            var items = Enumerable.Range(0, 2000).Select(i => new NamedSubclip(Guid.NewGuid(),
                i >= 1998 ? "Winter" : $"Scene {i}", new(image.Id, i / 1000d, 4))).ToArray();
            studio.Edit(studio.Document with { Subclips = items });
            var panel = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Render(studio.Window);
            panel.Names.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            var browser = Assert.IsType<SubclipBrowser>(studio.SubclipFlyout!.Content);
            Assert.Equal(items.Length, browser.Model.Entries.Length);
            browser.UpdateLayout();
            Assert.True(browser.Ranges.Bounds.Height > 0, $"{browser.Bounds} / {browser.Ranges.Bounds}");
            Assert.InRange(browser.Ranges.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 20);
            Assert.True(browser.Filter.IsKeyboardFocusWithin);
            browser.Filter.Text = "No result";
            Assert.False(browser.Model.HasItems);
            Assert.False(browser.Preview.IsEffectivelyEnabled);
            Assert.False(browser.Remove.IsEffectivelyEnabled);
            browser.Filter.Text = "winter";
            Assert.Equal(2, browser.Model.Entries.Length);
            Assert.Equal(items[^2], browser.Model.Selected?.Item);
            browser.Filter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Assert.Equal(items[^1], browser.Model.Selected?.Item);
            browser.Filter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Render(studio.Window);
            Assert.Equal(items[^1], panel.Model.Active);
            Assert.Equal(items[^1].Selection, panel.Model.Selection);
            Assert.True(panel.IsKeyboardFocusWithin);
        });

    [AvaloniaFact]
    public Task MissingMediaRangesCanBeManagedWithoutTouchingOtherMarksMediaOrPlacedClips() =>
        WithStudio(1590, async (studio, _, image, _) =>
        {
            var path = Path.Combine(Path.GetDirectoryName(studio.File!.DirectoryPath)!, "subclips.wav");
            SourceTestAudio.Write(path, AudioMix.SAMPLE_RATE * 2, _ => (0, 0));
            var audio = Assert.Single(await studio.ImportMediaAsync([path], true));
            var a = new NamedSubclip(Guid.NewGuid(), "Same", new(audio.Id, 0, .5));
            var b = new NamedSubclip(Guid.NewGuid(), "Same", new(audio.Id, .75, 1.5));
            studio.Edit(studio.Document with { Subclips = [a, b] });
            await studio.OpenSourceAsync(image);
            var source = studio.SourceMonitor;
            source.MarkIn(.75);
            source.MarkOut(1.25);
            var temporary = source.Selection;
            path = AssetCatalog.Resolve(studio.File!, audio);
            var moved = Path.Combine(Path.GetDirectoryName(studio.File!.DirectoryPath)!, "moved.wav");
            File.Move(path, moved);
            await studio.RefreshAssetsAsync();
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            tree.SelectResource(audio.Id);
            Render(studio.Window);
            Assert.True(tree.Model.Find(audio.Id)!.Missing);
            var sequence = studio.Document.Sequence;
            var menu = Assert.Single(tree.CreateContextMenu().Items.OfType<MenuItem>(),
                item => Equals(item.Header, UiLanguage.Get("SourceSubclips")));
            menu.Command!.Execute(null);
            Render(studio.Window);
            var browser = Assert.IsType<SubclipBrowser>(studio.SubclipFlyout!.Content);
            Assert.True(browser.Model.Missing);
            browser.Ranges.SelectedIndex = 1;
            Assert.Equal(b, browser.Model.Selected?.Item);
            Assert.False(browser.Preview.IsEffectivelyEnabled);
            Assert.False(browser.Original.IsEffectivelyEnabled);
            Assert.True(browser.Rename.IsEffectivelyEnabled);
            Assert.True(browser.Duplicate.IsEffectivelyEnabled);
            Assert.True(browser.Remove.IsEffectivelyEnabled);
            browser.Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(a, Assert.Single(studio.Document.Subclips));
            Assert.Equal(sequence, studio.Document.Sequence);
            Assert.Equal(temporary, source.Selection);
            Assert.Contains(audio, studio.Document.Assets);
            Assert.True(File.Exists(moved));
            await Execute(studio, "UndoProject");
            Assert.Equal([a, b], studio.Document.Subclips);
            await Execute(studio, "RedoProject");
            Assert.Equal(a, Assert.Single(studio.Document.Subclips));
            Assert.Equal(temporary, source.Selection);
            Assert.True(File.Exists(moved));
        });

    [AvaloniaFact]
    public Task AssetRefreshRevalidatesACachedPlayerWhenTheSameFileIsReplacedAndRemoved() =>
        WithStudio(1590, async (studio, _, _, audio) =>
        {
            var path = AssetCatalog.Resolve(studio.File!, audio);
            await studio.OpenSourceAsync(audio);
            var model = studio.SourceMonitor;
            model.MarkIn(1.5);
            var late = studio.SaveSubclip("Late");
            var shorter = path + ".partial.wav";
            SourceTestAudio.Write(shorter, AudioMix.SAMPLE_RATE, _ => (0, 0));
            File.Move(shorter, path, true);
            await studio.RefreshAssetsAsync();
            for (var i = 0; model.Loading && i < 300; i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.Equal(1, model.Duration);
            Assert.Equal(late, model.Unavailable);
            Assert.Null(model.Selection);
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Render(studio.Window);
            Assert.True(view.Resume.IsEffectivelyVisible);
            Assert.True(view.Resume.IsEffectivelyEnabled);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsEffectivelyVisible && block.Text == model.Error);
            model.Select(late);
            studio.ConsoleModel.ShowHistory = true;
            var warning = Assert.Single(studio.ConsoleModel.Rows,
                row => row.AssetId == audio.Id && row.Message == model.Error);
            Assert.True(warning.Warning);
            Assert.Equal(1, warning.Count);
            view.Resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            Assert.False(view.Resume.IsEffectivelyVisible);
            Assert.True(view.NewLayer.IsEffectivelyEnabled);
            Assert.Equal(new SourceSelection(audio.Id, 0, 1), model.Selection);
            var moved = Path.Combine(Path.GetDirectoryName(studio.File!.DirectoryPath)!, "away.wav");
            File.Move(path, moved);
            await studio.RefreshAssetsAsync();
            Assert.Null(model.Selection);
            Assert.Null(model.Player);
            Assert.Equal(late, Assert.Single(studio.Document.Subclips));
            Assert.True(File.Exists(moved));
        });

    [AvaloniaFact]
    public Task RelinkingAShorterSilentFileBlocksOutOfRangeAndAudioOnlySelectionsUntilUndo() =>
        WithStudio(1590, async (studio, _, _, _) =>
        {
            var root = Path.GetDirectoryName(studio.File!.DirectoryPath)!;
            var original = Path.Combine(root, "original.mkv");
            var shorter = Path.Combine(root, "shorter.mkv");
            await MakeVideo(original, true);
            await MakeVideo(shorter, false);
            var video = Assert.Single(await studio.ImportMediaAsync([original], true));
            await studio.OpenSourceAsync(video);
            var source = studio.SourceMonitor;
            source.Streams(SourceStreams.AudioOnly);
            source.MarkOut(.75);
            var audioOnly = studio.SaveSubclip("声道");
            source.Streams(SourceStreams.VideoOnly);
            source.MarkIn(1.5);
            var longRange = studio.SaveSubclip("后半段");
            await studio.RelinkMediaAsync(studio.File!, video, shorter);
            await WaitForSource();
            Assert.False(source.HasAudio);
            Assert.Equal(longRange, source.Unavailable);
            Assert.Null(source.Selection);
            Assert.Contains(UiLanguage.Get("SourceRangeInvalid"), source.Error);
            var view = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Render(studio.Window);
            view.Names.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(studio.Window);
            var browser = Assert.IsType<SubclipBrowser>(studio.SubclipFlyout!.Content);
            Assert.Equal(["SourceNoAudio", "SourceRangeInvalid"], browser.Model.Entries.Select(item => item.Issue));
            Assert.Equal(longRange, browser.Model.Selected?.Item);
            Assert.False(browser.Preview.IsEffectivelyEnabled);
            studio.SubclipFlyout.Hide();
            source.Select(audioOnly);
            Assert.Equal(audioOnly, source.Unavailable);
            Assert.Null(source.Selection);
            Assert.Contains(UiLanguage.Get("SourceNoAudio"), source.Error);
            await Execute(studio, "UndoProject");
            await WaitForSource();
            Assert.True(source.HasAudio);
            Assert.Equal(audioOnly, source.Active);
            Assert.Equal(audioOnly.Selection, source.Selection);
            Assert.True(File.Exists(original));
            Assert.True(File.Exists(shorter));

            async Task WaitForSource()
            {
                for (var i = 0; source.Loading && i < 300; i++)
                {
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                }
                Assert.True(source.HasSource, source.Error);
            }
        });

    [AvaloniaFact]
    public Task RapidSwitchDoesNotPublishAStaleFrameAndAudioStepsStayOnSampleBoundaries() =>
        WithStudio(1550, async (studio, _, image, audio) =>
        {
            var first = studio.OpenSourceAsync(image);
            await studio.OpenSourceAsync(audio);
            await first;
            var model = studio.SourceMonitor;
            Assert.Equal(audio.Id, model.Asset?.Id);
            Assert.Null(Tool<SourcePreviewView>(studio, WorkbenchPanel.Source).Picture.Source);
            model.Seek(100.3 / AudioMix.SAMPLE_RATE);
            model.MarkIn();
            await model.StepAsync(1);
            model.MarkOut();
            Assert.Equal(1d / AudioMix.SAMPLE_RATE, model.Selection!.Duration, 10);
            model.SetView(0, 0.001);
            model.Spectrum = true;
            await studio.OpenSourceAsync(image);
            Assert.Equal(0, model.Selection.In);
            await studio.OpenSourceAsync(audio);
            Assert.Equal(.001, model.VisibleEnd, 10);
            Assert.True(model.Spectrum);
            Assert.Equal(101d / AudioMix.SAMPLE_RATE, model.Position, 10);
        });

    [AvaloniaFact]
    public Task NarrowSourceKeepsSoundAndPlacementReachableWhenSwitchingMediaAndResizing() =>
        WithStudio(1500, async (studio, _, image, audio) =>
        {
            var directory = Path.GetDirectoryName(studio.File!.DirectoryPath)!;
            var path = Path.Combine(directory, "Source.mkv");
            await MakeVideo(path, true);
            var video = Assert.Single(await studio.ImportMediaAsync([path], true));
            var previous = UiLanguage.Current;
            using var view = new SourcePreviewView(new(directory));
            var window = new Window { Width = 240, Height = 360, Content = view };
            var model = view.Model;
            try
            {
                window.Show();
                await model.OpenAsync(studio.File!, audio, HardwareMode.Auto);
                model.MarkIn(.5);
                model.MarkOut(1.5);
                var marks = model.Selection;
                Render(window);
                Assert.True(view.Sound.IsEffectivelyVisible);
                Assert.Equal(UiLanguage.Get("SourceMute"), AutomationProperties.GetName(view.Sound));
                model.Seek(1.111111);
                Render(window);
                var rail = view.Scrubber.Bounds;
                model.Seek(.888888);
                Render(window);
                Assert.Equal(rail, view.Scrubber.Bounds);
                ClickSound();
                Assert.True(model.Muted);
                Assert.True(view.Sound.IsChecked);
                window.Width = 480;
                Render(window);
                Assert.True(model.Muted);
                window.Width = 240;
                Render(window);
                ClickSound();
                Assert.False(model.Muted);
                Assert.False(view.Sound.IsChecked);
                Assert.True(view.Sound.Focus());
                KeyTap(window, Key.Enter);
                Assert.True(model.Muted);
                KeyTap(window, Key.Enter);
                Assert.False(model.Muted);
                Assert.Equal(marks, model.Selection);
                CheckLayout(240, 333);
                await model.OpenAsync(studio.File!, image, HardwareMode.Auto);
                Render(window);
                Assert.False(view.Sound.IsEffectivelyVisible);
                await model.OpenAsync(studio.File!, video, HardwareMode.Auto);
                Assert.True(model.MultipleStreams);
                model.Active = new(Guid.NewGuid(), "A long named selection", model.Selection!);
                model.CanInsert = true;
                CheckLayout(240, 280, 320, 332, 333, 412);
            }
            finally
            {
                window.Close();
                UiLanguage.Use(previous, initialize: true);
            }

            void CheckLayout(params int[] widths)
            {
                foreach (var language in new[] { "en-US", "ja-JP", "zh-CN" })
                {
                    UiLanguage.Use(language, initialize: true);
                    foreach (var width in widths)
                    {
                        window.Width = width;
                        Render(window);
                        Assert.Equal(width, view.Bounds.Width);
                        Button[] required = [view.Toggle, view.Sound, view.InPoint, view.OutPoint, view.DragRange,
                            view.NewLayer, view.InsertButton, view.OverwriteButton, view.Names, view.SaveRange];
                        Assert.Equal(model.MultipleStreams, view.UseVideo.IsEffectivelyVisible);
                        Assert.Equal(model.MultipleStreams, view.UseAudio.IsEffectivelyVisible);
                        Assert.Equal(model.HasNamed, view.Manage.IsEffectivelyVisible);
                        Assert.Equal(UiLanguage.Get("SourceLayer"), AutomationProperties.GetName(view.NewLayer));
                        Assert.All(required, control => Assert.True(control.IsEffectivelyVisible, control.Name));
                        var controls = view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);
                        var time = new Rect(view.Timecode.TranslatePoint(default, view)!.Value, view.Timecode.Bounds.Size);
                        var strip = new Rect(view.Scrubber.TranslatePoint(default, view)!.Value, view.Scrubber.Bounds.Size);
                        Assert.False(time.Intersects(strip));
                        Assert.True(time.Width > 40 && time.X >= 0 && time.Right <= width);
                        var rects = new List<Rect> { time, strip };
                        foreach (var button in controls)
                        {
                            var rect = new Rect(button.TranslatePoint(default, view)!.Value, button.Bounds.Size);
                            var label = $"{language} / {width} · {button.Name ?? ToolTip.GetTip(button)} · {rect}";
                            Assert.True(rect.Width > 16 && rect.Height > 16 && rect.X >= 0 && rect.Right <= width &&
                                rect.Top >= 0 && rect.Bottom <= view.Bounds.Height, label);
                            Assert.False(rects.Any(other => other.Intersects(rect)), label);
                            rects.Add(rect);
                        }
                        Assert.True(view.Scrubber.Bounds.Width > 100);
                    }
                }
            }

            void ClickSound()
            {
                var center = view.Sound.TranslatePoint(new Rect(view.Sound.Bounds.Size).Center, window)!.Value;
                window.MouseMove(center);
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                Render(window);
            }
        });

    [AvaloniaFact]
    public Task VideoOriginalAndAudioOnlyEditsUseOneSourceAndExclusivePlayback() =>
        WithStudio(1640, async (studio, program, _, _) =>
        {
            var path = Path.Combine(Path.GetDirectoryName(studio.File!.DirectoryPath)!, "水面.mkv");
            await MakeVideo(path, true);
            var video = Assert.Single(await studio.ImportMediaAsync([path], true));
            await studio.OpenSourceAsync(video);
            var source = studio.SourceMonitor;
            Assert.True(source.MultipleStreams);
            var panel = Tool<SourcePreviewView>(studio, WorkbenchPanel.Source);
            Assert.NotNull(panel.Picture.Source);
            source.Seek(.2);
            await source.StepAsync(1);
            Assert.Equal(.3, source.Position, 8);
            source.MarkIn();
            source.MarkOut(1.3);
            source.Muted = true;
            await source.PlayAsync(true);
            Assert.True(source.Playing);
            await Execute(studio, "Play");
            Assert.False(source.Playing);
            Assert.True(program.Playing);
            await source.PlayAsync(true);
            Assert.False(program.Playing);
            Assert.True(source.Playing);
            source.Pause();
            program.Seek(.5);
            source.Streams(SourceStreams.AudioOnly);
            await studio.PlaceSourceAsync(SourcePlacement.Place);
            var placed = Assert.Single(studio.Document.Sequence.Tracks[0].Clips);
            Assert.Equal(ClipKind.Audio, placed.Kind);
            Assert.Equal(video.Id, placed.AssetId);
            Assert.Equal(.3, placed.SourceIn, 8);
            Assert.Equal(1, placed.Duration, 8);
            Assert.Equal(3, placed.SourceDuration);
            await studio.PlaceAsync(null, 0, new([video], null, []));
            var original = Assert.Single(studio.Document.Sequence.Tracks[0].Clips);
            Assert.Equal(ClipKind.Video, original.Kind);
            Assert.True(original.IncludeAudio);
            Assert.Equal(0, original.SourceIn);
            Assert.Equal(3, original.Duration, 8);
        });

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(tool => tool.Panel == panel).Body.Content);

    private static Task Execute(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(command => command.Id == id).Command)
            .ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private static void KeyTap(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static async Task WithStudio(int width, Func<StudioController, PlaybackViewModel, ProjectAsset, ProjectAsset, Task> test)
    {
        var root = Directory.CreateTempSubdirectory("nv-source-view-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        window.Width = width;
        window.Height = 860;
        var studio = new StudioController(window, host);
        var initial = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Source"));
        var path = Path.Combine(root.FullName, "街口.png");
        using (var bitmap = new RenderTargetBitmap(new(240, 135)))
        {
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
        }
        var sound = Path.Combine(root.FullName, "空镜.wav");
        SourceTestAudio.Write(sound, AudioMix.SAMPLE_RATE * 3, _ => (0, 0));
        var file = AssetCatalog.Import(AssetCatalog.Import(initial, path), sound);
        var image = file.Document.Assets.Single(a => a.Kind == AssetKind.Image);
        var audio = file.Document.Assets.Single(a => a.Kind == AssetKind.Audio);
        var clip = new Clip(Guid.NewGuid(), image.Name, ClipKind.Image, 0, 5) { AssetId = image.Id };
        var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
        ProjectStore.Save(file with { Document = file.Document with { Sequence = new() { Tracks = [track] } } });
        var saved = ProjectStore.Open(file.Path);
        try
        {
            studio.Attach(saved);
            window.Show();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            Render(window);
            var program = Assert.IsType<PlaybackViewModel>(Tool<PreviewPanel>(studio, WorkbenchPanel.Preview).DataContext);
            await test(studio, program, image, audio);
        }
        finally
        {
            studio.Attach(saved);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
}
