using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class CompositionFieldTests
{
    [AvaloniaFact]
    public async Task TrackAndGroupPublishTheirOwnPropertiesAndCanRemoveUnresolvedDeclarations()
    {
        var root = Directory.CreateTempSubdirectory("nv-track-publish-");
        var track = new Track(Guid.NewGuid(), "Voice", TrackKind.Standard);
        var group = new Track(Guid.NewGuid(), "Lower third", TrackKind.Group);
        var missing = new CompositionParameter(Guid.NewGuid(), "Lost layer", new(new(Guid.NewGuid(), "Opacity")));
        var stale = new CompositionParameter(Guid.NewGuid(), "Old shader", new(new(Guid.NewGuid(), "Glow")));
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Publish", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track, group], Parameters = [missing, stale] }
        });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            Window Open(Track selected)
            {
                editor.Select(new(selected.Id));
                Render(window);
                OpenPublishMenu(primary);
                Render(window);
                var dialog = window.OwnedWindows.Single(w => w.Title == UiLanguage.Get("CompositionExpose"));
                Assert.Equal(selected.Name, Find<ComboBox>(dialog, "CompositionOwner").SelectedItem);
                return dialog;
            }
            foreach (var (selected, key) in new[] { (track, "Volume"), (group, "Rotation") })
            {
                var dialog = Open(selected);
                var picker = Find<ComboBox>(dialog, "CompositionProperty");
                picker.SelectedItem = UiLanguage.Get("Channel" + key);
                Assert.True(picker.SelectedIndex >= 0);
                Find<TextBox>(dialog, "CompositionFieldName").Text = selected.Name;
                dialog.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault).Command!.Execute(null);
                Render(window);
                Assert.Contains(studio.Document.Sequence.Parameters, p => p.Address == new CompositionAddress(new(selected.Id, key)));
            }

            var manage = Open(track);
            var lost = Find<ComboBox>(manage, "CompositionMissingParameters");
            Assert.Equal(["Lost layer", "Old shader"], lost.Items.Cast<string>());
            lost.SelectedIndex = 1;
            Click(manage, "CompositionUnpublishMissing");
            Render(window);
            Assert.Contains(missing, studio.Document.Sequence.Parameters);
            Assert.DoesNotContain(stale, studio.Document.Sequence.Parameters);
            Assert.Equal(3, studio.Document.Sequence.Parameters.Length);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Contains(stale, studio.Document.Sequence.Parameters);
            Assert.Equal(4, studio.Document.Sequence.Parameters.Length);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaTheory]
    [InlineData(".otf")]
    [InlineData(".otc")]
    public async Task InstanceInspectorResetsOrphanedLegacyFieldsAndPicksProjectFontsAndMovieTextures(string extension)
    {
        var root = Directory.CreateTempSubdirectory("nv-instance-options-");
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Heading" + extension);
        var art = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/cover.png");
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(root.FullName, "motion.mkv"));
        await InspectorFixtures.MakeVideo(video.Path, false);
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("One"), Effects = [effect] };
        var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [title] }] };
        sequence = CompositionProperties.Expose(sequence, new(new(title.Id, "FontAssetId")), "Font");
        sequence = CompositionProperties.Expose(sequence, new(new(effect.Id, "backdrop")), "Backdrop");
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument("Card", 320, 180, new(30))
        {
            Sequence = sequence, Assets = [art, video, new(Guid.NewGuid(), AssetKind.Audio, "Assets/sound.wav")],
            Scripts = [new(material.ShaderId, "Shader", "Grade", """
                Texture2D<float4> backdrop;
                SamplerState blade;
                float strength;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    return backdrop.Sample(blade, pos.xy) * strength;
                }
                """, []) { Path = "Assets/Grade.hlsl" }],
            Resources = [new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material))]
        });
        var fontPath = Path.Combine(file.DirectoryPath, font.Path);
        File.WriteAllText(fontPath, "not a font");
        var instance = new Clip(Guid.NewGuid(), "Program", ClipKind.Composition, 0, 2)
        {
            CompositionId = file.Document.TimelineId, TextOverrides = new() { [Guid.NewGuid()] = "Old" },
            ImageOverrides = new() { [Guid.NewGuid()] = art.Id }
        };
        var track = new Track(Guid.NewGuid(), "Program", TrackKind.Standard) { Clips = [instance] };
        var parent = TimelineFiles.Create(file.Document, "Show") with
        {
            Sequence = new() { Tracks = [track] }, Resources = [.. file.Document.Resources, font]
        };
        var project = ProjectStore.Persist(file with { Document = parent });
        var trust = new ScriptTrust();
        trust.Open(root.FullName, project.Path);
        trust.Grant(true);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.Select(new(track.Id, instance.Id));
            Render(window);
            Clip Current() => studio.Document.Sequence.Tracks[0].Clips[0];
            Clip Layer() => CompositionGraph.Resolve(studio.Document, Current()).Sequence.Tracks[0].Clips[0];
            for (var remaining = 2; remaining > 0; remaining--)
            {
                var buttons = primary.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.Name == "CompositionRemoveOverride" && b.IsVisible).ToArray();
                Assert.Equal(remaining, buttons.Length);
                Assert.Equal(UiLanguage.Get("CompositionRemoveOverride"), AutomationProperties.GetName(buttons[0]));
                buttons[0].Command!.Execute(null);
                Render(window);
                Assert.Equal(remaining - 1, Current().TextOverrides.Count + Current().ImageOverrides.Count);
            }
            var fonts = Find<ComboBox>(primary, "CompositionProjectFont");
            Assert.Equal(UiLanguage.Get("StyleInheritFont"), fonts.Items[0]);
            Assert.Contains(font.Name, fonts.Items.Cast<string>());
            Assert.Equal("NotoSansSC.ttf", fonts.SelectedItem);
            var original = studio.Document;
            fonts.SelectedItem = font.Name;
            Render(window);
            Assert.Equal("NotoSansSC.ttf", fonts.SelectedItem);
            Assert.Same(original, studio.Document);
            InspectorFixtures.WriteFont(fontPath);
            fonts.SelectedItem = font.Name;
            Render(window);
            Assert.Equal(font.Id, Layer().Text!.FontAssetId);
            Find<ComboBox>(primary, "CompositionProjectFont").SelectedIndex = 0;
            Render(window);
            Assert.Empty(Current().PropertyOverrides);
            Assert.Equal("NotoSansSC.ttf", Find<ComboBox>(primary, "CompositionProjectFont").SelectedItem);
            Find<ComboBox>(primary, "CompositionProjectFont").SelectedItem = "NotoSerifSC.ttf";
            Render(window);
            Assert.Equal(DefaultFonts.SerifId, Layer().Text!.FontAssetId);
            Click(primary, "CompositionResetValue");
            Render(window);
            Assert.Empty(Current().PropertyOverrides);
            var textures = Find<ComboBox>(primary, "CompositionAsset");
            Assert.Equal([art.Name, video.Name], textures.Items.Cast<string>());
            textures.SelectedItem = video.Name;
            Render(window);
            Assert.Equal(video.Id, Layer().Effects[0].Material!.Textures["backdrop"]);
            var content = primary.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Slot == "Content");
            content.IsExpanded = false;
            Menu(primary, "CompositionFields").Command!.Execute(null);
            Render(window);
            Assert.True(primary.GetVisualDescendants().OfType<InspectorCard>().Single(card => card.Slot == "Content").IsExpanded);
            var properties = Find<ComboBox>(primary, "CompositionProperty");
            Assert.Contains("backdrop", properties.Items.Cast<string>());
            Assert.Contains("strength", properties.Items.Cast<string>());
            Assert.DoesNotContain("blade", properties.Items.Cast<string>());
            Menu(primary, "CompositionParameters").Command!.Execute(null);
            Render(window);
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<ComboBox>(), box => box.Name == "CompositionProperty");
            Menu(primary, "CompositionReset").Command!.Execute(null);
            Render(window);
            Assert.Empty(Current().PropertyOverrides);
            Assert.DoesNotContain(Assert.IsType<MenuFlyout>(Find<Button>(primary, "InspectorMenu").Flyout).Items.OfType<MenuItem>(),
                item => item.Name == "CompositionReset");
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task InstanceMusicStackUsesTheRenderedFrameAndNeverReportsAMissingSignalBeforeItArrives()
    {
        var root = Directory.CreateTempSubdirectory("nv-instance-music-");
        var clock = new MusicController(Guid.NewGuid(), "Pulse") { Beats = BeatMap.Manual(120, 0, 2), PulseSeconds = .2 };
        var layer = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Transform = new() { Opacity = .25 }
        };
        var address = new CompositionAddress(new(layer.Id, "Opacity"));
        var sequence = new TimelineSequence
        {
            Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [layer] }], Controllers = [clock]
        };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Card", 160, 90, new(30))
        {
            Sequence = CompositionProperties.Expose(sequence, address, "Strength")
        });
        var instance = new Clip(Guid.NewGuid(), "One", ClipKind.Composition, 0, 2)
        {
            CompositionId = file.Document.TimelineId,
            PropertyOverrides = [new(address)
            {
                LocalDrivers = [new(Guid.NewGuid(), DriverOperation.Replace)
                {
                    ControllerId = clock.Id, Output = nameof(MusicOutput.Pulse)
                }]
            }]
        };
        var row = new Track(Guid.NewGuid(), "Show", TrackKind.Standard) { Clips = [instance] };
        var parent = TimelineFiles.Create(file.Document, "Show") with { Sequence = new() { Tracks = [row] } };
        var project = ProjectStore.Persist(file with { Document = parent });
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var player = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            player.Editor.Select(new(row.Id, instance.Id));
            Render(window);
            Click(primary, "CompositionShowAnimation");
            Render(window);
            DriverStackViewModel Stack() => Assert.IsType<DriverStackViewModel>(
                Assert.Single(primary.GetVisualDescendants().OfType<DriverStackView>()).DataContext);
            Assert.Null(Stack().Error);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            await Expect(1);
            player.Seek(.1);
            await Expect(.5);
            player.Seek(.25);
            await Expect(0);
            player.Seek(0);
            await Expect(1);

            async Task Expect(double value)
            {
                var expected = new PropertyValue(value).ToString();
                for (var i = 0; i < 150 && Stack().Result != expected; i++)
                {
                    Assert.Null(Stack().Error);
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                }
                Assert.Null(Stack().Error);
                Assert.Equal(expected, Stack().Result);
                Assert.Equal(new PropertyValue(.25).ToString(), Stack().Manual);
            }
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void PinnedInstanceKeepsItsOwnValueOffsetsKeysAndDriversWhileAnotherClipIsSelected()
    {
        var root = Directory.CreateTempSubdirectory("nv-instance-ui-");
        var layer = new Clip(Guid.NewGuid(), "Square", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Transform = new() { Opacity = .4 },
            Drivers = new()
            {
                ["Opacity"] =
                [
                    new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 },
                    new(Guid.NewGuid(), DriverOperation.Add) { Value = .1 }
                ]
            }
        };
        var address = new CompositionAddress(new(layer.Id, "Opacity"));
        var sequence = new TimelineSequence { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [layer] }] };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("Card", 320, 180, new(30))
        {
            Sequence = CompositionProperties.Expose(sequence, address, "Strength")
        });
        var first = new Clip(Guid.NewGuid(), "One", ClipKind.Composition, 0, 2) { CompositionId = file.Document.TimelineId };
        var second = first with { Id = Guid.NewGuid(), Name = "Two", Start = 2 };
        var track = new Track(Guid.NewGuid(), "Programme", TrackKind.Standard) { Clips = [first, second] };
        var parent = TimelineFiles.Create(file.Document, "Show") with { Sequence = new() { Tracks = [track] } };
        var project = ProjectStore.Persist(file with { Document = parent });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.Select(new(track.Id, second.Id));
            Render(window);
            Assert.Contains(primary.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Strength");
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<ComboBox>(), box => box.Name == "CompositionProperty");
            Number(primary, "CompositionValue", .6);
            Render(window);
            Clip Current() => studio.Document.Sequence.Tracks[0].Clips[1];
            CompositionOverride Local() => Assert.Single(Current().PropertyOverrides);
            Assert.Equal(.6, Local().Value!.Value.Scalar);
            Assert.Equal(second.Id, editor.Selection.ClipId);
            Assert.Single(editor.SelectedClips);
            Click(primary, "InspectorPin");
            var pin = Assert.Single(window.Workbench.Inspectors);
            editor.Select(new(track.Id, first.Id));
            Render(window);
            var detail = Find<Button>(pin.Body, "CompositionShowAnimation");
            Assert.Equal(UiLanguage.Get("CompositionShowAnimation"), AutomationProperties.GetName(detail));
            detail.Command!.Execute(null);
            Render(window);
            var field = Find<ComboBox>(pin.Body, "CompositionProperty");
            Assert.Equal(UiLanguage.Get("ChannelOpacity"), field.SelectedItem);
            Number(pin.Body, "CompositionOffset", .05);
            Render(window);
            Assert.Equal(.05, Local().Offset!.Value.Scalar);
            Click(pin.Body, "CompositionAddKey");
            Render(window);
            Assert.Equal(.6, Assert.Single(Local().Keys!).Value);
            var view = Assert.Single(pin.Body.GetVisualDescendants().OfType<DriverStackView>());
            var stack = Assert.IsType<DriverStackViewModel>(view.DataContext);
            Assert.Equal(new PropertyValue(.45).ToString(), stack.Result);
            stack.Steps[0].Toggle.Execute(null);
            Render(window);
            Assert.False(Assert.Single(Local().EditedDrivers).Enabled);
            Assert.Null(Local().Drivers);
            Click(pin.Body, "CompositionResetValue");
            Render(window);
            Assert.Null(Local().Value);
            Assert.NotNull(Local().Keys);
            Assert.NotNull(Local().Offset);
            Assert.True(Local().HasDrivers);
            Click(pin.Body, "CompositionResetOffset");
            Render(window);
            Click(pin.Body, "CompositionResetCurve");
            Render(window);
            Click(pin.Body, "CompositionResetDrivers");
            Render(window);
            Assert.Empty(Current().PropertyOverrides);
            Assert.Empty(studio.Document.Sequence.Tracks[0].Clips[0].PropertyOverrides);
            Assert.Equal(first.Id, editor.Selection.ClipId);
            Assert.Equal(.4, CompositionGraph.Resolve(studio.Document, Current()).Sequence.Tracks[0].Clips[0].Transform.Opacity);
            window.Workbench.CloseInspector(pin);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SourceInspectorPublishesAndRenamesStablePropertyWithoutEditingTheValue()
    {
        var root = Directory.CreateTempSubdirectory("nv-public-ui-");
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Expose"));
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            var id = editor.Selection.ClipId!.Value;
            void Publish(string name)
            {
                Render(window);
                OpenPublishMenu(primary);
                Render(window);
                var dialog = window.OwnedWindows.Single(w => w.Title == UiLanguage.Get("CompositionExpose"));
                var picker = Find<ComboBox>(dialog, "CompositionProperty");
                picker.SelectedItem = UiLanguage.Get("ChannelRotation");
                Find<TextBox>(dialog, "CompositionFieldName").Text = name;
                var apply = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
                apply.Command!.Execute(null);
                Render(window);
            }
            Publish("Angle");
            var parameter = Assert.Single(studio.Document.Sequence.Parameters);
            Assert.Equal(new CompositionAddress(new(id, "Rotation")), parameter.Address);
            Publish("Turn");
            var renamed = Assert.Single(studio.Document.Sequence.Parameters);
            Assert.Equal("Turn", renamed.Name);
            Assert.Equal(parameter.Id, renamed.Id);
            Assert.Equal(0, studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Transform.Rotation);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    private static T Find<T>(Control host, string name) where T : Control =>
        host.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control host, string name) => Find<Button>(host, name).Command!.Execute(null);

    private static MenuItem Menu(Control host, string key) =>
        Assert.IsType<MenuFlyout>(Find<Button>(host, "InspectorMenu").Flyout).Items.OfType<MenuItem>()
            .Single(item => item.Name == key && item.IsEnabled);

    private static void OpenPublishMenu(Control host)
    {
        var field = host.GetVisualDescendants().OfType<InspectorRow>().First(row => row.ContextMenu is not null);
        var expose = field.ContextMenu!.Items.OfType<MenuItem>().Single(item => item.Name == "CompositionExpose");
        Assert.True(expose.IsEnabled);
        expose.Command!.Execute(null);
    }

    private static void Number(Control host, string name, double value)
    {
        var grid = host.GetVisualDescendants().OfType<Grid>().Single(g => AutomationProperties.GetAutomationId(g) == name);
        var input = grid.GetVisualDescendants().OfType<TextBox>().Single();
        input.Text = value.ToString("R");
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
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
