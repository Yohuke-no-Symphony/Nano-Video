using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PrimaryContentInspectorTests
{
    [AvaloniaFact]
    public async Task EmptyProjectCanChooseBuiltinContentAndClearItInTheSourceWindow()
    {
        var root = Directory.CreateTempSubdirectory("nv-builtin-content-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var clip = new Clip(Guid.NewGuid(), "Empty", ClipKind.Empty, 1, 2);
        var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
        try
        {
            studio.Attach(ProjectCreationService.Create(root.FullName, new("Empty", 320, 180, new(30))
            {
                Sequence = new() { Tracks = [track] }
            }));
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var inspector = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
            AssetSelectionWindow Open()
            {
                Render();
                var source = inspector.GetVisualDescendants().OfType<AssetReferencePicker>()
                    .Single(item => item.Picker.Name == "ContentSource");
                source.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BrowseAsset")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render();
                return Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
            }
            async Task Confirm(AssetSelectionWindow dialog, ClipKind kind)
            {
                var options = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
                options.Selected = Assert.Single(options.Matches, item => kind == ClipKind.Empty
                    ? item.Kind == AssetChoiceKind.Clear : item.BuiltinId == kind.ToString());
                dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await studio.Operations.DrainAsync();
                Render();
                Assert.Equal(kind, Current().Kind);
                Assert.Equal((clip.Start, clip.Duration), (Current().Start, Current().Duration));
            }

            var before = studio.Document;
            var dialog = Open();
            var model = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext);
            Assert.Equal(["Text", "Shape", "Adjustment", null], model.Matches.Select(item => item.BuiltinId));
            Assert.Equal(AssetChoiceKind.Clear, model.Selected?.Kind);
            Assert.Equal(UiLanguage.Get("LibraryBuiltIn"), model.Matches[0].GroupTitle);
            Assert.True(dialog.TypeFilter.IsVisible);
            dialog.TypeFilter.SelectedItem = model.Filters.Single(filter => filter.Type == "Shape");
            Render();
            Assert.Equal("Shape", Assert.Single(model.Matches).BuiltinId);
            dialog.TypeFilter.SelectedIndex = 0;
            dialog.Search.Text = "t:Font";
            Render();
            Assert.Empty(model.Matches);
            Assert.False(model.CanChoose);
            dialog.Search.Text = UiLanguage.Get("LayerText");
            Render();
            Assert.Equal("Text", Assert.Single(model.Matches).BuiltinId);
            Assert.Same(before, studio.Document);
            await Confirm(dialog, ClipKind.Text);
            Assert.Equal(DefaultFonts.SansId, Current().Text?.FontAssetId);
            var font = Assert.Single(studio.Document.Resources, item => item.Id == DefaultFonts.SansId);
            var path = AssetDisk.Resolve(studio.File!.DirectoryPath, font.Path);
            Assert.True(File.Exists(path));
            Assert.True(File.Exists(path + ".meta"));
            editor.ChangeText(clip.Id, "Title");
            Render();
            Assert.Contains(inspector.GetVisualDescendants().OfType<TextBox>(), item =>
                item.Name == "StyleContent" && item.Text == "Title");
            before = studio.Document;
            await Confirm(Open(), ClipKind.Text);
            Assert.Same(before, studio.Document);
            await Confirm(Open(), ClipKind.Empty);
            var undo = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command);
            await undo.ExecuteAsync(null);
            Assert.Equal("Title", Current().Text?.Content);
            await Confirm(Open(), ClipKind.Shape);
            Assert.NotNull(Current().Shape);
            await Confirm(Open(), ClipKind.Adjustment);
            Assert.Empty(studio.Document.Assets);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task SavedCompositionEditsRequireAnExplicitRestoreOrAManuallyChosenTarget()
    {
        var root = Directory.CreateTempSubdirectory("nv-restore-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        try
        {
            static Clip Title(double start) => new(Guid.NewGuid(), "Title", ClipKind.Text, start, 1)
            {
                Text = new("Default"), FieldName = "Title"
            };
            static TimelineDocument Timeline(string name, params Clip[] clips) =>
                new(Guid.NewGuid(), name, $"Assets/{name}.nvtimeline", 128, 72, new(30))
                {
                    Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = clips }] }
                };
            var original = Title(0);
            var destination = Title(1);
            var first = Timeline("First", original);
            var second = Timeline("Second", Title(0), destination);
            var instance = new Clip(Guid.NewGuid(), "Host", ClipKind.Composition, 0, 2)
            {
                CompositionId = first.Id, TextOverrides = new() { [original.Id] = "Saved title" }
            };
            var main = Timeline("Main", instance);
            var file = ProjectCreationService.Create(root.FullName, new("Rebind", 128, 72, new(30))
            {
                TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, first, second], Sequence = main.Sequence
            });
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var primary = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.Select(new(main.Sequence.Tracks[0].Id, instance.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            T ControlNamed<T>(string name) where T : Control
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return primary.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
            }
            void Switch(Guid id) => studio.Edit(studio.SetReference(studio.Document, instance.Id, nameof(Clip.CompositionId), id));
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, instance.Id);
            Switch(second.Id);
            Assert.Empty(Current().TextOverrides);
            Assert.Single(Current().SuspendedOverrides!);
            Assert.False(ControlNamed<Button>("RestoreCompositionOverride").IsEnabled);
            Assert.False(ControlNamed<Button>("RebindCompositionOverride").IsEnabled);
            var chooser = ControlNamed<ComboBox>("CompositionOverrideTarget");
            Assert.Equal(2, chooser.ItemCount);
            Assert.Equal(-1, chooser.SelectedIndex);
            chooser.SelectedIndex = 1;
            var rebind = ControlNamed<Button>("RebindCompositionOverride");
            Assert.True(rebind.IsEnabled);
            rebind.Command!.Execute(null);
            Assert.Equal("Saved title", Current().TextOverrides[destination.Id]);
            Assert.Null(Current().SuspendedOverrides);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Single(Current().SuspendedOverrides!);
            Switch(first.Id);
            Assert.Empty(Current().TextOverrides);
            Assert.True(Current().ExtendSource);
            var restore = ControlNamed<Button>("RestoreCompositionOverride");
            Assert.True(restore.IsEnabled);
            restore.Command!.Execute(null);
            Assert.Equal("Saved title", Current().TextOverrides[original.Id]);
            Assert.Null(Current().SuspendedOverrides);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ReplacingTheSourceKeepsTheHostAndDetachesOriginalAudioInOneUndoStep()
    {
        var root = Directory.CreateTempSubdirectory("nv-content-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var token = TestContext.Current.CancellationToken;
        try
        {
            ProjectAsset Asset(AssetKind kind, string name) => new(Guid.NewGuid(), kind, Path.Combine(root.FullName, name));
            var image = Asset(AssetKind.Image, "still.png");
            var mute = Asset(AssetKind.Video, "no-audio.mkv");
            var sound = Asset(AssetKind.Video, "stereo.mkv");
            var audioSource = Asset(AssetKind.Audio, "stereo.wav");
            var notes = Asset(AssetKind.Midi, "events.json");
            using (var bitmap = new SKBitmap(4, 4))
            {
                bitmap.Erase(SKColors.Salmon);
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(image.Path, data.ToArray());
            }
            await InspectorFixtures.MakeVideo(mute.Path, false);
            await InspectorFixtures.MakeVideo(sound.Path, true);
            using (var extract = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
            {
                UseShellExecute = false,
                ArgumentList = { "-nostdin", "-loglevel", "error", "-i", sound.Path, "-vn", "-c:a", "copy", audioSource.Path }
            })!)
            {
                await extract.WaitForExitAsync(token);
                Assert.Equal(0, extract.ExitCode);
            }
            await File.WriteAllTextAsync(notes.Path, """
                {"duration":2,"bpm":120,"beatsPerBar":4,"bars":1,"tracks":[{"name":"Events","notes":[]}]}
                """, token);
            var effect = ComponentCatalog.Get(EffectRole.PositionMotion).Create(Guid.NewGuid());
            var clip = new Clip(Guid.NewGuid(), "Host", ClipKind.Empty, 0, 2)
            {
                Effects = [effect],
                Curves = [new("Position", [new(0, new Vector2(3, 5)), new(1, new Vector2(12, 1))])]
            };
            var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [clip] };
            var generator = EffectGraphs.Create(GraphKind.Generator, "Drawing");
            var gain = Subgraphs.Port(true, "Gain", "Number", 10, 250);
            generator = generator with { Graph = generator.Graph with { Nodes = [.. generator.Graph.Nodes, gain] } };
            var alternate = EffectGraphs.Copy(generator, "Second drawing");
            var incompatible = EffectGraphs.Create(GraphKind.Generator, "Different inputs");
            var filter = EffectGraphs.Create(GraphKind.Filter, "Filter");
            var project = new ProjectDocument("Source", 128, 72, new(30))
            {
                Assets = [image, mute, sound, notes, audioSource], Graphs = [generator, alternate, incompatible, filter],
                Sequence = new() { Tracks = [track] }
            };
            var file = FixtureMedia.Create(root.FullName, project);
            var child = new TimelineDocument(Guid.NewGuid(), "Nested", "Assets/Nested.nvtimeline", 128, 72, new(30))
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Child", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 3) { Shape = new() }]
                }] }
            };
            studio.Attach(ProjectStore.Persist(file with
            {
                Document = file.Document with { Timelines = [.. file.Document.Timelines, child] }
            }));
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var primary = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Clip Current() => ClipComponents.GetClip(studio.Document.Sequence, clip.Id);
            AssetReferencePicker Source()
            {
                Render();
                return Assert.Single(primary.GetVisualDescendants().OfType<AssetReferencePicker>(), item =>
                    item.Picker.Name is "InspectorClipSource" or "ContentSource" or "InspectorCompositionSource");
            }
            CheckBox Preserve()
            {
                Render();
                return primary.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Name == "PreserveOriginalAudio");
            }
            void Replace(ClipKind kind)
            {
                Render();
                var card = primary.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Slot == "Content");
                var button = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorCardMenu");
                var items = Assert.IsType<MenuFlyout>(button.Flyout).Items.OfType<MenuItem>();
                var action = kind == ClipKind.Empty ? items.Single(item => item.Name == "ComponentRemoveContent")
                    : items.Single(item => item.Name == "ComponentReplace").Items.OfType<MenuItem>()
                        .Single(item => item.Name == "Content" + kind);
                action.Command!.Execute(null);
                Assert.Equal(kind, Current().Kind);
            }
            bool CanExtract()
            {
                var buttons = primary.GetVisualDescendants().OfType<Button>().ToArray();
                Assert.DoesNotContain(buttons, button => Equals(button.Content, UiLanguage.Get("SequenceExtract")));
                var menu = Assert.IsType<MenuFlyout>(buttons.Single(button => button.Name == "InspectorMenu").Flyout);
                return menu.Items.OfType<MenuItem>().Any(item => item.Name == "SequenceExtract" && item.IsEnabled);
            }
            async Task Assign(Guid id, ClipKind kind)
            {
                var picker = Source();
                using var data = new DataTransfer();
                data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, assets.Model.Find(id)!));
                var args = new DragEventArgs(DragDrop.DropEvent, data, picker, default, KeyModifiers.None);
                picker.RaiseEvent(args);
                Assert.Equal(DragDropEffects.Copy, args.DragEffects);
                await studio.Operations.DrainAsync();
                Render();
                Assert.Equal(kind, Current().Kind);
                Assert.Equal(effect.Id, Assert.Single(Current().Effects).Id);
                Assert.Equal(clip.Curves[0].Keys, Current().Curves[0].Keys);
                Assert.Equal(clip.Duration, Current().Duration);
            }

            Assert.Equal(UiLanguage.Get("ComponentAssetEmpty"), Source().Picker.SelectedItem);
            Assert.DoesNotContain(filter.Name, Source().Picker.Items.OfType<string>());
            Assert.DoesNotContain(file.Document.TimelineName, Source().Picker.Items.OfType<string>());
            await Assign(image.Id, ClipKind.Image);
            Assert.Equal("InspectorClipSource", Source().Picker.Name);
            Assert.Equal(image.Name, Source().Picker.SelectedItem);
            Assert.Contains(primary.GetVisualDescendants().OfType<AssetReferencePicker>(), p => p.Picker.Name == "ContentMaterial");
            Replace(ClipKind.Text);
            Assert.NotNull(Current().Text);
            Replace(ClipKind.Shape);
            Assert.NotNull(Current().Shape);
            Replace(ClipKind.Adjustment);
            await Assign(audioSource.Id, ClipKind.Audio);
            Assert.True(Current().HasSound);
            await Assign(notes.Id, ClipKind.Midi);
            await Assign(generator.Id, ClipKind.Effect);
            Assert.Equal(generator.Id, Current().Generator?.GraphId);
            var instanceId = Current().Generator!.Id;
            var key = gain.Id.ToString("N");
            editor.Commit(sequence => TimelineProperties.ChangeEffect(sequence, instanceId, item =>
                item with { Parameters = new() { [key] = 2.5 } }));
            await Assign(alternate.Id, ClipKind.Effect);
            Assert.Equal(alternate.Id, Current().Generator?.GraphId);
            Assert.Equal(instanceId, Current().Generator!.Id);
            Assert.Equal(2.5, Current().Generator!.Parameters[key]);
            await Assign(incompatible.Id, ClipKind.Effect);
            Assert.Equal(incompatible.Id, Current().Generator?.GraphId);
            Assert.Empty(Current().Generator!.Parameters);
            Assert.Equal(instanceId, Assert.Single(Current().SuspendedGenerators!).Id);
            var restore = primary.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "RestoreGenerator");
            restore.Command!.Execute(null);
            Assert.Equal(instanceId, Current().Generator!.Id);
            Assert.Equal(2.5, Current().Generator!.Parameters[key]);
            Assert.Null(Current().SuspendedGenerators);
            await Assign(child.Id, ClipKind.Composition);
            Assert.Equal("InspectorCompositionSource", Source().Picker.Name);
            Assert.Equal(child.Id, Current().CompositionId);
            await Assign(mute.Id, ClipKind.Video);
            Assert.Equal(1, Current().SourceDuration);
            Assert.True(Current().ExtendSource);
            Assert.Contains(primary.GetVisualDescendants().OfType<TextBlock>(), text =>
                text.Text == UiLanguage.Get("ComponentShortSource"));
            Assert.False(Current().IncludeAudio);
            Assert.False(Preserve().IsVisible);
            Assert.False(CanExtract());
            await Assign(sound.Id, ClipKind.Video);
            Assert.Equal(3, Current().SourceDuration);
            Assert.False(Current().ExtendSource);
            Assert.True(Current().HasSound);
            Assert.True(Preserve().IsVisible);
            Assert.True(CanExtract());
            Preserve().IsChecked = true;
            Replace(ClipKind.Empty);
            var audio = Assert.Single(studio.Document.Sequence.Tracks.SelectMany(t => t.Clips), c => c.Kind == ClipKind.Audio);
            Assert.Equal(sound.Id, audio.AssetId);
            Assert.Equal(clip.Duration, audio.Duration);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Equal(ClipKind.Video, Current().Kind);
            Assert.Equal(sound.Id, Current().AssetId);
            Assert.True(Current().HasSound);
            Assert.Single(studio.Document.Sequence.Tracks);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }
}
