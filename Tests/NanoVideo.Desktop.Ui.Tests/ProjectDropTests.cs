using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectDropTests
{
    [AvaloniaFact]
    public async Task ComponentGroupFiltersObjectDropsAndReadsOneFrameWithoutInvokingScripts()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-groups-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var file = ComponentProbeProject.Create(root.FullName);
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var track = studio.Document.Sequence.Tracks.Single();
            var layer = track.Clips.Single();
            var component = layer.Components.Single();
            var style = file.Document.Resources.Single().Id;
            editor.Select(new(track.Id, layer.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            InspectorSection Group() => effects.GetVisualDescendants().OfType<InspectorSection>()
                .Single(section => section.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Layout"));
            AssetReferencePicker Object() => Group().GetVisualDescendants().OfType<AssetReferencePicker>().Single();
            Render();
            var group = Group();
            var picker = Object();
            var text = group.GetVisualDescendants().OfType<TextBlock>().Single(label => label.Text == "Offset (px)");
            Assert.True(text.TranslatePoint(default, group)!.Value.Y < picker.TranslatePoint(default, group)!.Value.Y);
            Assert.Equal([UiLanguage.Get("ComponentObjectNone"), "Heading.nvstyle"], picker.Picker.Items.Cast<string>());
            var original = studio.Document;
            Assert.Equal(DragDropEffects.None, Drop(picker, assets.Model.Find(file.Document.Scripts[0].Id)!, default));
            Assert.Same(original, studio.Document);
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(original, component.Id, "Objects.style", layer.Id));
            Assert.Equal(DragDropEffects.Copy, Drop(picker, assets.Model.Find(style)!, default));
            Render();
            Assert.Equal(style, studio.DescribeReference(studio.Document, component.Id, "Objects.style").AssetId);
            var assigned = Object();
            Assert.Equal(1, assigned.Picker.SelectedIndex);
            assigned.BringIntoView();
            Render();
            void Click(string name)
            {
                var button = assigned.GetVisualDescendants().OfType<Button>().Single(item => item.Name == name);
                var position = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                window.MouseMove(position);
                window.MouseDown(position, MouseButton.Left);
                window.MouseUp(position, MouseButton.Left);
                Render();
            }
            Click("AssetPreviewField");
            Assert.False(assigned.Picker.IsDropDownOpen);
            Assert.Same(assigned, Object());
            Assert.True(assets.Model.Find(style)!.IsPinged);
            Click("BrowseAsset");
            Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>()).Close();
            Render();
            Group().IsExpanded = false;
            editor.Select(new(track.Id));
            editor.Select(new(track.Id, layer.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Render();
            Assert.False(Group().IsExpanded);
            var debug = effects.GetVisualDescendants().OfType<InspectorSection>().Single(section => section.Name == "ComponentDebug");
            Assert.False(debug.IsExpanded);
            debug.IsExpanded = true;
            Render();
            var view = debug.GetVisualDescendants().OfType<ComponentTraceView>().Single();
            var model = Assert.IsType<ComponentTraceViewModel>(view.DataContext);
            Assert.Equal(UiLanguage.Get("ComponentNoFrame"), model.Values);
            Assert.Null(editor.ComponentValue(component.Id, "value"));
            var trust = new ScriptTrust();
            trust.Open(root.FullName, file.Path);
            Assert.False(trust.IsTrusted);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ReplacingAComponentPreservesItsIdentityAndNeverGrantsScriptTrust()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        static ScriptAsset Script(string name, string kind = "Component")
        {
            var id = Guid.NewGuid();
            return new(id, "Code", name, ScriptLanguage.CreateClass(kind, name, id), []) { Path = $"Assets/{name}.cs" };
        }
        var first = Script("First");
        var next = Script("Next");
        var node = Script("Node", "Code");
        var wrong = Script("Different");
        wrong = wrong with { Source = wrong.Source.Replace("\"scale\"", "\"zoom\"", StringComparison.Ordinal) };
        var component = new ScriptComponent(Guid.NewGuid(), first.Id)
        {
            Parameters = new() { ["gain"] = 2.5 },
            Curves = [new("gain", [new(0, 1), new(.5, 2)])]
        };
        var layer = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 2) { Shape = new(), Components = [component] };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [layer] };
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Scripts", 64, 64, new(30))
            {
                Scripts = [first, next, wrong, node], Sequence = new() { Tracks = [track] }
            });
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            editor.Select(new(track.Id, layer.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            using var frame = window.CaptureRenderedFrame();
            var picker = panel.GetVisualDescendants().OfType<AssetReferencePicker>().Single(item => item.Picker.Name == "ComponentScript");
            var original = studio.Document;
            Assert.Equal(DragDropEffects.None, Drop(picker, assets.Model.Find(node.Id)!, default));
            Assert.Equal(DragDropEffects.None, Drop(picker, assets.Model.Find(wrong.Id)!, default));
            Assert.Same(original, studio.Document);
            var expected = studio.SetReference(original, component.Id, "ScriptId", next.Id);
            Assert.Equal(DragDropEffects.Copy, Drop(picker, assets.Model.Find(next.Id)!, default));
            var actual = Assert.Single(studio.Document.Sequence.Tracks.Single().Clips.Single().Components);
            Assert.Equal(component.Id, actual.Id);
            Assert.Equal(next.Id, actual.ScriptId);
            Assert.Equal(expected.Sequence.Tracks[0].Clips[0].Components[0], actual);
            Assert.Equal(2.5, actual.Parameters["gain"].Scalar);
            Assert.Equal(2, actual.Curves.Single().Evaluate(.5));
            Assert.Null(editor.ComponentValue(component.Id, "scale"));
            var trust = new ScriptTrust();
            trust.Open(root.FullName, file.Path);
            Assert.False(trust.IsTrusted);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task TextureDropValidatesTheSlotWritesOneScopeAndRestoresInheritance()
    {
        var root = Directory.CreateTempSubdirectory("nv-texture-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(root.FullName, "still.png"));
        using (var bitmap = new SKBitmap(8, 8))
        {
            bitmap.Erase(SKColors.Green);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(image.Path, data.ToArray());
        }
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(root.FullName, "movie.mkv"));
        await InspectorFixtures.MakeVideo(video.Path, false);
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Effects = [effect], Shape = new() };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        var music = new MusicController(Guid.NewGuid(), "Tempo") { Beats = BeatMap.Manual(120, 0, 1) };
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument("Texture", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [track], Controllers = [music] }, Assets = [image, video],
            Scripts = [new(material.ShaderId, "Shader", "Pattern", """
                Texture2D<float4> pattern;
                // @gradient "Palette"
                Texture2D<float4> palette;
                // @curve "Curve"
                Texture2D<float4> curve;
                // @hide
                Texture2D<float4> hidden;
                float4 PSMain() : SV_Target { return pattern.Load(int3(0, 0, 0)); }
                """, []) { Path = "Assets/Pattern.hlsl" }],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        });
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var primary = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            AssetTreeRow Row(Guid id) => assets.Model.Find(id)!;
            AssetReferencePicker Texture(Control panel)
            {
                using var frame = window.CaptureRenderedFrame();
                return Assert.Single(panel.GetVisualDescendants().OfType<AssetReferencePicker>(),
                    field => field.Picker.Name == "InspectorTexture");
            }
            async Task History(string name) => await Assert.IsAssignableFrom<IAsyncRelayCommand>(
                window.Commands.Single(command => command.Id == name).Command).ExecuteAsync(null);
            const string FIELD = "Textures.pattern";
            AssetReferenceField Describe() => studio.DescribeReference(studio.Document, effect.Id, FIELD);
            var original = studio.Document;
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(original, music.Id, "AssetId", video.Id));
            foreach (var slot in new[] { "palette", "curve", "hidden", "retired" })
            {
                Assert.Throws<InvalidOperationException>(() => studio.SetReference(original, effect.Id, $"Textures.{slot}", image.Id));
            }
            var locked = original with { Sequence = original.Sequence with { Tracks = [track with { Locked = true }] } };
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(locked, effect.Id, FIELD, video.Id));
            Assert.Same(original, studio.Document);
            assets.SelectResource(material.Id);
            window.ShowPanel(WorkbenchPanel.Properties);
            var initial = Texture(primary);
            Assert.Equal(DragDropEffects.None, Drop(initial, Row(material.Id), default));
            Assert.Equal(DragDropEffects.Copy, Drop(initial, Row(image.Id), default, true));
            Assert.Same(original, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop(initial, Row(image.Id), default));
            Assert.Equal(image.Id, Describe().AssetId);
            Assert.True(Describe().IsInherited);
            var sharedSource = studio.Document.Resources.Single(r => r.Id == material.Id).Source;
            editor.Select(new(track.Id, clip.Id, effect.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            var inherited = Texture(effects);
            Assert.Equal(0, inherited.Picker.SelectedIndex);
            inherited.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "AssetPreviewField")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(Row(image.Id).IsPinged);
            Assert.True(Describe().IsInherited);
            Assert.Equal(DragDropEffects.Copy, Drop(inherited, Row(image.Id), default));
            Assert.True(Describe().IsOverride);
            Assert.Equal(image.Id, Describe().AssetId);
            var overridden = studio.Document;
            Assert.Equal(DragDropEffects.Copy, Drop(Texture(effects), Row(image.Id), default));
            Assert.Same(overridden, studio.Document);
            await History("Undo");
            Assert.True(Describe().IsInherited);
            var stale = Row(video.Id);
            Assert.Equal(DragDropEffects.Copy, Drop(Texture(effects), stale, default));
            Assert.True(Describe().IsOverride);
            Assert.Equal(video.Id, Describe().AssetId);
            Assert.Equal(sharedSource, studio.Document.Resources.Single(r => r.Id == material.Id).Source);
            Assert.Equal(DragDropEffects.None, Drop(Texture(effects), stale, default));
            await History("Undo");
            Assert.True(Describe().IsInherited);
            Assert.Equal(image.Id, Describe().AssetId);
            await History("Redo");
            Assert.Equal(video.Id, Describe().AssetId);
            Assert.True(Describe().IsOverride);
            Texture(effects).Picker.SelectedIndex = 0;
            Assert.True(Describe().IsInherited);
            Assert.Equal(image.Id, Describe().AssetId);
            Assert.Equal(DragDropEffects.Copy, Drop(Texture(effects), Row(video.Id), default));
            var menu = Texture(effects).ContextMenu!;
            Assert.IsType<MenuItem>(menu.Items.Single()).Command!.Execute(null);
            Assert.Equal(video.Id, assets.Model.Selected?.Id);
            assets.Model.CreateFolder(Row(video.Id).ParentId!.Value, "Animated");
            var destination = assets.Model.Selected!.Id;
            assets.Model.Move(Row(video.Id), destination);
            assets.Model.Rename(Row(video.Id), "Backdrop.mkv");
            Assert.Equal(destination, Row(video.Id).ParentId);
            Assert.Equal("Backdrop.mkv", Row(video.Id).Name);
            await History("Save");
            studio.Attach(ProjectStore.Open(file.Path));
            Assert.True(Describe().IsOverride);
            Assert.Equal(video.Id, Describe().AssetId);
            Assert.Equal("Backdrop.mkv", Row(video.Id).Name);
            Assert.Equal(image.Id, studio.DescribeReference(studio.Document, material.Id, FIELD).AssetId);
            Assert.True(File.Exists(Row(video.Id).FilePath));
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task DroppingTheSameFontPreservesTheChosenFaceAndDoesNotEditHistory()
    {
        var root = Directory.CreateTempSubdirectory("nv-font-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var resource = new ProjectResource(Guid.NewGuid(), "Assets/Title.otc");
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1)
        {
            Text = new("Title") { FontAssetId = resource.Id, FaceIndex = 3 }
        };
        var track = new Track(Guid.NewGuid(), "Layout", TrackKind.Standard) { Clips = [title] };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Fonts", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        try
        {
            InspectorFixtures.WriteFont(Path.Combine(file.DirectoryPath, resource.Path));
            studio.Attach(ProjectStore.Persist(file with { Document = file.Document with { Resources = [resource] } }));
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            editor.Select(new(track.Id, title.Id));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var before = studio.Document;
            var picker = primary.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(field => field.Picker.Name == "StyleProjectFont");
            Assert.Equal(resource.Name, picker.Picker.SelectedItem);
            var foreign = new AssetTreeRow(resource.Id, resource.Name, null) { Resource = resource };
            Assert.Equal(DragDropEffects.None, Drop(picker, foreign, default));
            Assert.Same(before, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop(picker, assets.Model.Find(resource.Id)!, default));
            Assert.Equal(3, studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.FaceIndex);
            Assert.Same(before, studio.Document);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task TextStyleDropLinksTheInspectorTargetAndTimelineTargetIndependently()
    {
        var root = Directory.CreateTempSubdirectory("nv-style-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 44, Family = "Original" });
        var item = new ProjectResource(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style));
        var a = new Clip(Guid.NewGuid(), "A", ClipKind.Text, 0, 12) { Text = new("Alpha") };
        var b = new Clip(Guid.NewGuid(), "B", ClipKind.Text, 0, 12) { Text = new("Beta") };
        var first = new Track(Guid.NewGuid(), "First", TrackKind.Standard) { Clips = [a] };
        var second = new Track(Guid.NewGuid(), "Second", TrackKind.Standard) { Clips = [b] };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Title", 320, 180, new(30))
        {
            Resources = [item], Sequence = new() { Tracks = [first, second] }
        });
        try
        {
            studio.Attach(file);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                foreach (var dialog in window.OwnedWindows)
                {
                    dialog.UpdateLayout();
                }
            }
            AssetReferencePicker Picker(Control panel) => panel.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(field => field.Picker.Name == "InspectorTextStyle");
            AssetTreeRow Style() => assets.Model.Find(style.Id)!;
            TextLayer Text(int index) => studio.Document.Sequence.Tracks[index].Clips[0].Text!;
            editor.Select(new(first.Id, a.Id));
            Render();
            var stale = Style();
            Assert.Equal(0, Picker(primary).Picker.SelectedIndex);
            var original = studio.Document;
            var foreign = new AssetTreeRow(item.Id, item.Name, null) { Resource = item };
            Assert.Equal(DragDropEffects.None, Drop(Picker(primary), foreign, default));
            Assert.Equal(DragDropEffects.Copy, Drop(Picker(primary), stale, default, true));
            Assert.Same(original, studio.Document);
            Assert.Equal(DragDropEffects.None, Drop(Picker(primary), assets.Model.Find(original.TimelineId)!, default));
            Assert.Same(original, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop(Picker(primary), stale, default));
            Assert.Equal(style.Id, Text(0).StyleId);
            Assert.Equal("Alpha", Text(0).Content);
            Render();
            Assert.Equal(1, Picker(primary).Picker.SelectedIndex);
            Assert.Equal(DragDropEffects.None, Drop(Picker(primary), stale, default));
            primary.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorPin").Command!.Execute(null);
            var pin = Assert.Single(window.Workbench.Inspectors);
            var text = new TextSelectionModel(editor);
            text.Change(text.Current() with { FontSize = 96 }, nameof(TextStyle.FontSize));
            editor.Select(new(second.Id, b.Id));
            Render();
            var same = studio.Document;
            Assert.Equal(DragDropEffects.Copy, Drop(Picker(pin.Body), Style(), default));
            Assert.Same(same, studio.Document);
            Assert.Contains(nameof(TextStyle.FontSize), Text(0).Overrides);
            var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
            var row = editor.Rows.Single(r => r.IsTrack && r.Track.Id == second.Id);
            var point = new Point(TimelineBoard.HEADER + 3, row.Top + 7 - board.Offset);
            Assert.Equal(DragDropEffects.None, Drop(board, foreign, point));
            Assert.Equal(DragDropEffects.Copy, Drop(board, Style(), point, true));
            Assert.Same(same, studio.Document);
            Assert.Equal(DragDropEffects.Copy, Drop(board, Style(), point));
            Assert.Equal(style.Id, Text(1).StyleId);
            Assert.Equal("Beta", Text(1).Content);
            var next = item with
            {
                Source = JsonSerializer.Serialize(style with { Style = style.Style with { Family = "Updated", FontSize = 60 } })
            };
            var linked = TextStyles.Resolve(Text(0), [next]);
            var timelineText = TextStyles.Resolve(Text(1), [next]);
            Assert.Equal(("Updated", 96d), (linked.Family, linked.FontSize));
            Assert.Equal(("Updated", 60d), (timelineText.Family, timelineText.FontSize));
            Render();
            var menu = pin.Body.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
            Assert.IsType<MenuFlyout>(menu.Flyout).Items.OfType<MenuItem>().Single(entry => entry.Name == "SaveAs")
                .Command!.Execute(null);
            Render();
            var copy = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle" && r.Id != style.Id);
            var saved = JsonSerializer.Deserialize<TextStyleAsset>(copy.Source)!;
            Assert.Equal(copy.Id, saved.Id);
            Assert.Equal(96, saved.Style.FontSize);
            Assert.Equal(style.Id, Text(0).StyleId);
            Assert.Equal(style.Id, Text(1).StyleId);
            pin.Body.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "StyleRestoreFontSize")
                .Command!.Execute(null);
            Render();
            Assert.Equal(44, Text(0).FontSize);
            Assert.Empty(Text(0).Overrides);
            Picker(pin.Body).Picker.SelectedIndex = 0;
            Assert.Null(Text(0).StyleId);
            Assert.Equal(44, Text(0).FontSize);
            Assert.Equal(b.Id, editor.Selection.ClipId);
            Assert.Equal(style.Id, Text(1).StyleId);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task MaterialAndNodeScriptsUseTheTransformedGraphPositionAndRespectReadOnlyGraphs()
    {
        var root = Directory.CreateTempSubdirectory("nv-graph-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        try
        {
            var graph = new GraphAsset(Guid.NewGuid(), "Gradient", new([], [])) { Kind = GraphKind.Generator };
            var code = NodeCatalog.Create("Code", 0, 0);
            var shader = NodeCatalog.Create("Shader", 0, 0);
            var material = new MaterialAsset(Guid.NewGuid(), shader.Id);
            var component = Component();
            var project = new ProjectDocument("Drop", 320, 180, new(60))
            {
                Graphs = [graph],
                Scripts =
                [
                    new(code.Id, "Code", "Curve", ScriptLanguage.CreateClass("Code", "Curve", code.Id), code.Ports)
                    {
                        Path = "Assets/Effects/Curve.cs"
                    },
                    new(shader.Id, "Shader", "Tint", shader.Source, shader.Ports) { Path = "Assets/Effects/Tint.hlsl" },
                    component
                ],
                Resources = [new(material.Id, "Assets/Looks/Tint.nvmat", JsonSerializer.Serialize(material))]
            };
            var file = ProjectCreationService.Create(root.FullName, project);
            studio.Attach(ProjectStore.Open(file.Path));
            window.Show();
            studio.OpenGraphFile(graph.Id);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var canvas = Assert.IsType<GraphEditorView>(tools[WorkbenchPanel.Graph]).Canvas;
            canvas.ZoomAt(new(125, 75), .75);
            NodeGraph Graph() => studio.Document.Graphs.Single(item => item.Id == graph.Id).Graph;
            AssetTreeRow Row(Guid id) => Assert.IsType<AssetTreeRow>(assets.Model.Find(id));
            var stale = Row(code.Id);
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(component.Id), new(20, 30)));
            Assert.Empty(Graph().Nodes);
            var target = new Point(70, 45);
            var location = canvas.ToScreen(target);
            Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(material.Id), location, preview: true));
            Assert.Empty(Graph().Nodes);
            Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(material.Id), location));
            var load = Assert.Single(Graph().Nodes, item => item.Kind == "LoadMaterial");
            var apply = Assert.Single(Graph().Nodes, item => item.Kind == "ApplyMaterial");
            Assert.Equal(material.Id, load.MaterialId);
            Assert.Equal(target.X, load.X, 5);
            Assert.Equal(target.Y, load.Y, 5);
            Assert.Equal(new Connection(load.Id, "material", apply.Id, "material"), Assert.Single(Graph().Connections));
            Assert.Equal(DragDropEffects.None, Drop(canvas, stale, location));
            foreach (var node in new[] { shader, code })
            {
                var point = new Point(node == code ? 110 : 35, 165);
                Assert.Equal(DragDropEffects.Copy, Drop(canvas, Row(node.Id), canvas.ToScreen(point)));
                var placed = Assert.Single(Graph().Nodes, item => item.ScriptId == node.Id);
                Assert.Equal(point.X, placed.X, 5);
                Assert.Equal(point.Y, placed.Y, 5);
                Assert.NotEqual(placed.Id, node.Id);
            }
            var original = Graph();
            studio.OpenGraphFile(TransitionPresets.All.First().Id);
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(material.Id), location));
            Assert.Equal(DragDropEffects.None, Drop(canvas, Row(code.Id), location));
            Assert.Equal(original, Graph());
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ComponentTargetsTheExactClipTrackOrGroupAndRejectsLockedOwners()
    {
        var root = Directory.CreateTempSubdirectory("nv-component-drop-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        try
        {
            var component = Component();
            var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 2) { Shape = new() };
            var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
            var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { ParentId = group.Id, Clips = [clip] };
            var locked = new Track(Guid.NewGuid(), "Locked", TrackKind.Standard) { Locked = true };
            var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Components", 320, 180, new(60))
            {
                Scripts = [component], Sequence = new() { Tracks = [group, track, locked] }
            });
            studio.Attach(file);
            window.Show();
            window.ShowPanel(WorkbenchPanel.Timeline);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var assets = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var board = timeline.GetVisualDescendants().OfType<TimelineBoard>().Single();
            Track Read(Track owner) => studio.Document.Sequence.Tracks.Single(item => item.Id == owner.Id);
            DragDropEffects Attach(Track owner, bool onClip = false, bool preview = false)
            {
                var row = editor.Rows.Single(r => r.IsTrack && r.Track.Id == owner.Id);
                var point = new Point(onClip ? TimelineBoard.HEADER + 3 : 32, row.Top + 7 - board.Offset);
                return Drop(board, Assert.IsType<AssetTreeRow>(assets.Model.Find(component.Id)), point, preview);
            }
            Assert.Equal(DragDropEffects.None, Attach(locked));
            Assert.Empty(Read(locked).Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track, true, true));
            Assert.Empty(Read(track).Clips.Single().Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track, true));
            Assert.Equal(clip.Id, editor.Selection.ClipId);
            Assert.Equal(component.Id, Assert.Single(Read(track).Clips.Single().Components).ScriptId);
            Assert.Empty(Read(track).Components);
            Assert.Equal(DragDropEffects.Copy, Attach(track));
            Assert.Null(editor.Selection.ClipId);
            Assert.Equal(component.Id, Assert.Single(Read(track).Components).ScriptId);
            Assert.Equal(DragDropEffects.Copy, Attach(group));
            Assert.Equal(group.Id, editor.Selection.TrackId);
            Assert.Equal(component.Id, Assert.Single(Read(group).Components).ScriptId);
            Assert.Single(Read(track).Clips.Single().Components);
            Assert.Equal(0, editor.Now);
            studio.Attach(file);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            root.Delete(true);
        }
    }

    private static ScriptAsset Component()
    {
        var id = Guid.NewGuid();
        return new(id, "Code", "Pulse", ScriptLanguage.CreateClass("Component", "Pulse", id), [])
        {
            Path = "Assets/Tools/Pulse.cs"
        };
    }

    private static DragDropEffects Drop(Control target, AssetTreeRow row, Point point, bool preview = false)
    {
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
        DragEventArgs args = new(preview ? DragDrop.DragOverEvent : DragDrop.DropEvent,
            data, target, point, KeyModifiers.None);
        target.RaiseEvent(args);
        Assert.True(args.Handled);
        return args.DragEffects;
    }
}
