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
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TimelineBlackboardTests
{
    [AvaloniaFact]
    public async Task VariableUsesRevealBoundParametersAndSuspendedRigsWithoutEditingThem()
    {
        var folder = Directory.CreateTempSubdirectory("nv-blackboard-rig-");
        try
        {
            var project = RigEditorFixture.Create(folder.FullName);
            var rigId = project.Document.Resources.Single(r => r.Extension == ".nvrig").Id;
            var motion = new RigAnimation(Guid.NewGuid(), rigId, 2, []);
            var state = new RigState(Guid.NewGuid(), "Base", motion.Id);
            var parameter = new RigParameter(Guid.NewGuid(), "Strength", RigParameterKind.Float);
            var controller = new RigAnimator(Guid.NewGuid(), rigId, 2, [new(Guid.NewGuid(), "Body", state.Id, [state], [])])
            {
                Parameters = [parameter]
            };
            var variable = new TimelineVariable(Guid.NewGuid(), "Power", BlackboardKind.Number, new() { Value = .5 });
            var rig = new RigInstance(rigId)
            {
                AnimationId = controller.Id,
                Parameters = [new(parameter.Id, RigParameterSource.Blackboard) { SourceId = variable.Id }]
            };
            var actor = new Clip(Guid.NewGuid(), "Actor", ClipKind.Rig, 0, 2) { Rig = rig };
            var saved = new Clip(Guid.NewGuid(), "Title", ClipKind.Shape, 2, 2)
            {
                Shape = new(), SuspendedRigs = [new(rig, 0, 1, [], [], [])]
            };
            var track = new Track(Guid.NewGuid(), "Main", TrackKind.Standard) { Clips = [actor, saved] };
            var document = project.Document with
            {
                Resources = [.. project.Document.Resources, new(motion.Id, "Assets/Bow.nvanim", RigResources.Write(motion)),
                    new(controller.Id, "Assets/Play.nvcontroller", RigResources.Write(controller))],
                Sequence = new() { Tracks = [track], Blackboard = new() { Variables = [variable] } }
            };
            await using var app = new McpStudioFixture(existing: ProjectStore.Persist(project with { Document = document }));
            var window = app.Studio.Window;
            window.ShowPanel(WorkbenchPanel.Properties);
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            var inspector = Inspector(window);
            var editor = Editor(window);
            var sequence = editor.Sequence;
            void Locate(Clip clip)
            {
                editor.ClearSelection();
                Render(window);
                var trigger = Find<Button>(inspector, "TimelineVariableMenu");
                var flyout = Assert.IsType<MenuFlyout>(trigger.Flyout);
                flyout.ShowAt(trigger);
                var uses = flyout.Items.OfType<MenuItem>().Single(item => item.Name == "BoardUses");
                var items = uses.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(2, items.Length);
                var item = items.Single(row => row.Header!.ToString()!.Contains(clip.Name, StringComparison.Ordinal));
                Assert.Contains(parameter.Name, Assert.IsType<string>(item.Header));
                flyout.Hide();
                item.Command!.Execute(null);
                Render(window);
                Assert.Equal(clip.Id, editor.Selection.ClipId);
                Assert.Same(sequence, editor.Sequence);
            }
            editor.Select(new(track.Id, actor.Id));
            Render(window);
            Find<InspectorSection>(inspector, "RigParameters").IsExpanded = false;
            Locate(actor);
            Assert.True(Find<InspectorSection>(inspector, "RigParameters").IsExpanded);
            Assert.True(Find<InspectorSection>(inspector, "RigParameterSection").IsExpanded);
            Assert.Equal(0, Find<ComboBox>(inspector, "RigParameterSource").SelectedIndex);
            Locate(saved);
            var recovery = Assert.Single(inspector.GetVisualDescendants().OfType<RigRecovery>());
            Assert.Same(editor.Sequence.Tracks[0].Clips[1].SuspendedRigs![0], recovery.Tag);
            Assert.True(Find<Button>(recovery, "RestoreRig").IsEffectivelyVisible);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public void CrossTimelinePasteKeepsTheSourceAndTheNewControlIndependent()
    {
        var editor = new PlaybackViewModel().Editor;
        var layer = new Clip(Guid.NewGuid(), "Ribbon", ClipKind.Shape, 0, 1) { Shape = new() };
        var row = new Track(Guid.NewGuid(), "Ribbon", TrackKind.Standard) { Clips = [layer] };
        var control = new TimelineVariable(Guid.NewGuid(), "Theme", BlackboardKind.Color, new() { Value = 0x80FFAACC });
        var file = TimelineFiles.Prepare(new("", ProjectDocument.CreateDefault("Transition"))).Document with
        {
            Sequence = new()
            {
                Tracks = [row],
                Blackboard = new() { Variables = [control], Bindings = [new(control.Id, new(new(layer.Id, "Fill")))] }
            }
        };
        editor.Show(file);
        editor.Edited += editor.Show;
        editor.Select(new(row.Id, layer.Id));
        editor.Copy();
        var destination = new Track(Guid.NewGuid(), "Upper", TrackKind.Standard);
        editor.Show(TimelineFiles.Create(file, "Parent") with { Sequence = new() { Tracks = [destination] } });
        editor.PasteAt(destination.Id, 0);
        var pasted = Assert.Single(editor.Sequence.Tracks[0].Clips);
        var copy = Assert.Single(editor.Sequence.Blackboard.Variables);
        Assert.NotEqual(control.Id, copy.Id);
        Assert.Equal(copy, editor.Sequence.Blackboard.Bound(new(pasted.Id, "Fill")));
        Assert.Equal(0x80FFAACC, BlackboardResolver.Apply(editor.Document).Sequence.Tracks[0].Clips[0].Shape!.Fill);
        var original = editor.Document.Timelines.Single(t => t.Id == file.TimelineId);
        Assert.Equal(control, Assert.Single(original.Sequence.Blackboard.Variables));
    }

    [AvaloniaFact]
    public async Task InspectorCreatesReordersAndBindsVariablesAcrossPinnedPanels()
    {
        var folder = Directory.CreateTempSubdirectory("nv-blackboard-");
        var clip = new Clip(Guid.NewGuid(), "Square", ClipKind.Shape, 0, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
        var source = ProjectCreationService.Create(folder.FullName, new ProjectDocument("Title", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] }
        });
        var window = App.CreateMainWindow();
        var host = new StudioHost(folder.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(source);
            window.Show();
            var primary = Inspector(window);
            var editor = Editor(window);
            editor.ClearSelection();
            Render(window);
            void Add(string type)
            {
                var flyout = Assert.IsType<MenuFlyout>(Find<Button>(primary, "AddTimelineVariable").Flyout);
                flyout.Items.OfType<MenuItem>().Single(m => m.Name == "BoardType" + type).Command!.Execute(null);
                Render(window);
            }
            Add("Number");
            var number = Assert.Single(editor.Sequence.Blackboard.Variables);
            Assert.True(number.IsPublic);
            Submit(Find<TextBox>(primary, "TimelineVariableName"), "Strength");
            Render(window);
            Assert.Equal("Strength", Assert.Single(editor.Sequence.Blackboard.Variables).Name);
            Submit(Field(primary, $"TimelineDefault-{number.Id:N}").GetVisualDescendants().OfType<TextBox>().Single(), "0.5");
            Render(window);
            Assert.Equal(.5, Assert.Single(editor.Sequence.Blackboard.Variables).DefaultValue.Value!.Value.X);
            Add("Color");
            var color = editor.Sequence.Blackboard.Variables.Last();
            var first = FindByTag<Button>(primary, "TimelineVariableHandle", number.Id);
            Assert.Equal(DragDropEffects.Move, Drop(first.FindAncestorOfType<StackPanel>()!, color));
            Render(window);
            Assert.Equal([color.Id, number.Id], editor.Sequence.Blackboard.Variables.Select(v => v.Id));
            Find<Button>(primary, "InspectorPin").Command!.Execute(null);
            Render(window);
            var pin = Assert.Single(window.Workbench.Inspectors);
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            InspectorRow Opacity() => Target(primary, clip.Id, "Opacity");
            Assert.Equal(DragDropEffects.None, Drop(Opacity(), color));
            Assert.Empty(editor.Sequence.Blackboard.Bindings);
            Assert.Equal(DragDropEffects.Copy, Drop(Opacity(), editor.Sequence.Blackboard.Variables[1]));
            Render(window);
            Assert.Equal(number.Id, Assert.Single(editor.Sequence.Blackboard.Bindings).VariableId);
            Assert.Equal(number.Id, Find<Button>(Opacity(), "BoundVariable").Tag);
            Assert.Empty(Opacity().GetVisualDescendants().OfType<TextBox>());
            Assert.DoesNotContain(Opacity().GetVisualDescendants().OfType<Button>(), b => b.Name == "PropertyDrivers");
            Submit(FindByTag<TextBox>(pin.Body, "TimelineVariableName", number.Id), "Fade");
            Render(window);
            Assert.Contains(Opacity().GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Fade") == true);
            Find<Button>(Opacity(), "UnbindTimelineVariable").Command!.Execute(null);
            Render(window);
            Assert.Empty(editor.Sequence.Blackboard.Bindings);
            Assert.Single(Opacity().GetVisualDescendants().OfType<TextBox>());
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Render(window);
            Assert.Equal(number.Id, Assert.Single(editor.Sequence.Blackboard.Bindings).VariableId);
            window.Workbench.CloseInspector(pin);
        }
        finally
        {
            studio.Attach(source);
            window.Close();
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task PublicInputsUseParentClipTimeAndAcceptParentVariableWithoutEditingTheChild()
    {
        var folder = Directory.CreateTempSubdirectory("nv-public-input-");
        var strength = new TimelineVariable(Guid.NewGuid(), "Strength", BlackboardKind.Number, new() { Value = .2 });
        var position = new TimelineVariable(Guid.NewGuid(), "Offset", BlackboardKind.Vector2, new() { Value = new(2, 3) });
        var hidden = new TimelineVariable(Guid.NewGuid(), "Private", BlackboardKind.String, new() { Text = "private" })
        {
            IsPublic = false
        };
        var child = ProjectCreationService.Create(folder.FullName, new ProjectDocument("Title", 320, 180, new(30))
        {
            Sequence = new()
            {
                Blackboard = new() { Variables = [strength, position, hidden] },
                Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Square", ClipKind.Shape, 0, 2) { Shape = new() }]
                }]
            }
        });
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Composition, 0, 2) { CompositionId = child.Document.TimelineId };
        var other = clip with { Id = Guid.NewGuid(), Start = 2 };
        var track = new Track(Guid.NewGuid(), "Programme", TrackKind.Standard) { Clips = [clip, other] };
        var sequence = new TimelineSequence { Tracks = [track] };
        var project = ProjectStore.Persist(child with
        {
            Document = TimelineFiles.Create(child.Document, "Scene") with { Sequence = sequence }
        });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(folder.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var primary = Inspector(window);
            var editor = Editor(window);
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            Grid Input(Control panel, Guid id) => Field(panel, $"TimelineInput-{id:N}");
            var key = TimelineBlackboard.Key(strength.Id);
            Assert.DoesNotContain(primary.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == hidden.Name);
            Assert.NotNull(Find<Button>(Input(primary, strength.Id), "PropertyDrivers"));
            Find<Button>(primary, "InspectorPin").Command!.Execute(null);
            editor.Select(new(track.Id, other.Id));
            Render(window);
            var pin = Assert.Single(window.Workbench.Inspectors);
            Submit(Input(pin.Body, strength.Id).GetVisualDescendants().OfType<TextBox>().Single(), "0.8");
            Render(window);
            Assert.Equal(.8, editor.Sequence.Tracks[0].Clips[0].BlackboardInputs[strength.Id].Value!.Value.X);
            Assert.Empty(editor.Sequence.Tracks[0].Clips[1].BlackboardInputs);
            Assert.Equal(other.Id, editor.Selection.ClipId);
            Find<Button>(Input(pin.Body, strength.Id), "CompositionResetValue").Command!.Execute(null);
            Render(window);
            Assert.Empty(editor.Sequence.Tracks[0].Clips[0].BlackboardInputs);
            window.Workbench.CloseInspector(pin);
            var input = Input(primary, strength.Id);
            Submit(input.GetVisualDescendants().OfType<TextBox>().Single(), "0.6");
            Render(window);
            Input(primary, strength.Id).Children.OfType<Button>().Single(b => b.Content is WorkbenchIcon { Kind: "Keyframe" })
                .Command!.Execute(null);
            Render(window);
            var curve = Assert.Single(editor.Sequence.Tracks[0].Clips[1].Curves);
            Assert.Equal(key, curve.Property);
            Assert.Equal(.6, Assert.Single(curve.Keys).Value);
            Assert.Equal(0, curve.Keys[0].Time);
            Assert.Contains(editor.Rows, row => row.InputGroup && row.Clip?.Id == other.Id);
            Assert.Contains(editor.Rows, row => row.Property == key && row.Label == strength.Name);
            Assert.Contains(editor.Rows, row => row.Input?.Variable?.Id == position.Id && row.DefaultVector == new PropertyValue(2, 3));
            editor.Select(new(track.Id, clip.Id));
            Render(window);
            var binding = Find<Button>(Target(primary, clip.Id, key), "VariableBinding");
            binding.IsVisible = true;
            var flyout = Assert.IsType<Flyout>(binding.Flyout);
            flyout.ShowAt(binding);
            Render(window);
            var create = Find<Button>(Assert.IsAssignableFrom<Control>(flyout.Content), "CreateTimelineVariable");
            create.Command!.Execute(null);
            Render(window);
            var dialog = Assert.Single(window.OwnedWindows);
            Find<TextBox>(dialog, "NewBoundVariableName").Text = "Parent";
            Find<Button>(dialog, "ConfirmVariableBinding").Command!.Execute(null);
            Render(window);
            var parent = Assert.Single(editor.Sequence.Blackboard.Variables);
            Assert.Equal("Parent", parent.Name);
            Assert.Equal(.2, parent.DefaultValue.Value!.Value.X);
            Assert.Equal(parent.Id, Assert.Single(editor.Sequence.Blackboard.Bindings).VariableId);
            Assert.Equal(strength, studio.Document.Timelines.Single(t => t.Id == clip.CompositionId).Sequence.Blackboard.Variables[0]);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Render(window);
            Assert.Empty(editor.Sequence.Blackboard.Variables);
            Assert.Empty(editor.Sequence.Blackboard.Bindings);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task TypedBindingsConvertAlphaAndRespectShaderWidgetsAndEnums()
    {
        var folder = Directory.CreateTempSubdirectory("nv-variable-widgets-");
        var tint = new TimelineVariable(Guid.NewGuid(), "Ink", BlackboardKind.Color, new() { Value = 0x80FF0020 });
        var coordinates = new TimelineVariable(Guid.NewGuid(), "Axes", BlackboardKind.Vector4, new() { Value = new(1, 2, 3, 4) });
        var mode = new TimelineVariable(Guid.NewGuid(), "Blend", BlackboardKind.Enum, new() { Value = (int)BlendMode.Screen })
        {
            Choices = Enum.GetNames<BlendMode>()
        };
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader) { Values = new() { ["light"] = [.25f, .5f, .125f, 1f] } };
        var original = ProjectDocument.CreateDefault("Widgets");
        var project = ProjectCreationService.Create(folder.FullName, original with
        {
            Scripts = [new(shader, "Shader", "Ink", """
                // @color "Tint"
                float4 light;
                float4 PSMain() : SV_Target { return light; }
                """, []) { Path = "Assets/Ink.hlsl" }],
            Resources = [new(material.Id, "Assets/Tint.nvmat", System.Text.Json.JsonSerializer.Serialize(material))],
            Sequence = original.Sequence with { Blackboard = new() { Variables = [tint, coordinates, mode] } }
        });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(folder.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var inspector = Inspector(window);
            var editor = Editor(window);
            editor.InsertLayer(ClipKind.Shape);
            var id = editor.Selection.ClipId!.Value;
            await studio.ResourceCommandAsync("Apply", material.Id);
            var effectId = editor.Selection.EffectId!.Value;
            window.ShowPanel(WorkbenchPanel.Properties);
            Render(window);
            TimelineVariable Variable(Guid key) => editor.Sequence.Blackboard.Variables.Single(v => v.Id == key);
            Assert.Equal(DragDropEffects.None, Drop(Target(inspector, effectId, "light"), Variable(coordinates.Id)));
            Assert.Equal(DragDropEffects.Copy, Drop(Target(inspector, effectId, "light"), Variable(tint.Id)));
            Render(window);
            Assert.True(Assert.Single(editor.Sequence.Blackboard.Bindings).Rgba);
            var bound = Target(inspector, effectId, "light");
            Assert.DoesNotContain(bound.GetVisualDescendants().OfType<Button>(), item => item.Name is "PropertyDrivers" or "MaterialReset");
            Assert.Empty(bound.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(DragDropEffects.Copy, Drop(Target(inspector, id, "Fill"), Variable(tint.Id)));
            Render(window);
            Assert.Equal(DragDropEffects.Copy, Drop(Target(inspector, id, "BlendMode"), Variable(mode.Id)));
            Render(window);
            Assert.Equal(3, editor.Sequence.Blackboard.Bindings.Length);
            var resolved = BlackboardResolver.Apply(studio.Document);
            var clip = resolved.Sequence.Tracks.SelectMany(track => track.Clips).Single(c => c.Id == id);
            Assert.Equal(BlendMode.Screen, clip.Transform.BlendMode);
            Assert.Equal(0x80FF0020u, clip.Shape!.Fill);
            var effect = ProjectReferences.Effects(resolved.Sequence).Single(item => item.Id == effectId);
            Assert.Equal(128f / 255, effect.Material!.Values["light"][3], 5);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            folder.Delete(true);
        }
    }

    private static DragDropEffects Drop(Control target, TimelineVariable variable)
    {
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(TimelineVariableDrag.Format, variable));
        var e = new DragEventArgs(DragDrop.DropEvent, data, target, default, KeyModifiers.None);
        target.RaiseEvent(e);
        return e.DragEffects;
    }

    private static void Submit(TextBox input, string value)
    {
        input.Text = value;
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    private static Grid Field(Control root, string id) =>
        root.GetVisualDescendants().OfType<Grid>().Single(g => AutomationProperties.GetAutomationId(g) == id);

    private static InspectorRow Target(Control root, Guid owner, string key) =>
        root.GetVisualDescendants().OfType<InspectorRow>().Single(row =>
            AutomationProperties.GetAutomationId(row) == $"Binding-{owner:N}-{key}");

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);

    private static T FindByTag<T>(Control root, string name, Guid id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(item => item.Name == name && Equals(item.Tag, id));

    private static ScrollViewer Inspector(MainWindow window) => Assert.IsType<ScrollViewer>(
        window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties).Body.Content);

    private static TimelineEditorViewModel Editor(MainWindow window) => Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(
        window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline).Body.Content).DataContext).Editor;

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
