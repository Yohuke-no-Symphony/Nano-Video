using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigAnimatorTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-animator-");

    private McpStudioFixture Open() => new(existing: RigEditorFixture.Create(root.FullName));

    [AvaloniaFact]
    public async Task FileExtensionsApplyToExistingEditorsAndProjectRowsWithoutRenamingOrRebinding()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Id);
        var vm = Assert.Single(studio.MotionEditors).Value;
        var view = Show<RigAnimatorWindow>(studio, vm);
        vm.SelectNode(0);
        var field = Assert.IsType<AssetReferencePicker>(view.FindControl<InspectorRow>("MotionField")!.Editor);
        var label = field.FindControl<TextBlock>("Caption")!;
        var project = Assert.IsType<AssetTreeView>(studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        var motion = studio.Document.Resources.Single(RigResources.IsAnimation);
        var row = project.Model.Find(motion.Id)!;
        var tab = studio.Window.Workbench.Editors["motion:" + vm.Draft.Id.ToString("N")];
        var controller = studio.Document.Resources.Single(r => r.Id == vm.Draft.Id);
        var panel = view.GetVisualDescendants().OfType<RigMotionPanel>().Single();
        var fileName = panel.FindControl<TextBlock>("ControllerFileName")!;
        var rigName = panel.FindControl<TextBlock>("BoundRigName")!;
        var draft = vm.Draft;
        Assert.Equal(motion.Name, label.Text);
        Assert.Equal(UiLanguage.Get("RigAnimator.Title"), tab.Title);
        Assert.Equal(controller.Name, fileName.Text);
        Assert.Equal(controller.Name, ToolTip.GetTip(fileName));
        Assert.Equal(rig.Name, rigName.Text);
        var dialog = new PreferencesWindow(app.Host);
        try
        {
            dialog.Show();
            dialog.UpdateLayout();
            var checkbox = dialog.FindControl<CheckBox>("ShowFileExtensions")!;
            Assert.True(checkbox.IsChecked);
            checkbox.IsChecked = false;
            Assert.True(app.Host.Settings.ShowFileExtensions);
            dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            studio.Window.UpdateLayout();
            Assert.False(app.Host.Settings.ShowFileExtensions);
            Assert.False(new StudioHost(app.Host.DirectoryPath).Settings.ShowFileExtensions);
            Assert.Equal(Path.GetFileNameWithoutExtension(motion.Name), row.DisplayName);
            Assert.Equal(row.DisplayName, label.Text);
            Assert.Equal(Path.GetFileNameWithoutExtension(rig.Name), vm.RigName);
            Assert.Equal(UiLanguage.Get("RigAnimator.Title"), tab.Title);
            Assert.Equal(Path.GetFileNameWithoutExtension(controller.Name), fileName.Text);
            Assert.Equal(vm.RigName, rigName.Text);
            Assert.True(row.MatchesName(motion.Name));
            Assert.Equal(motion.Name, row.Name);
            Assert.Equal(motion.Id, vm.State!.AnimationId);
            Assert.Same(draft, vm.Draft);
            app.Host.Configure(app.Host.Settings with { ShowFileExtensions = true });
            Assert.Equal(motion.Name, label.Text);
            Assert.Equal(motion.Name, row.DisplayName);
            Assert.Equal(rig.Name, vm.RigName);
            Assert.Equal(controller.Name, fileName.Text);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task OpenRigUpdatesPreviewAndImageLabelsWithoutReloadingThePose()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Id);
        var motion = studio.Document.Resources.Single(RigResources.IsAnimation);
        studio.OpenRig(rig);
        var editor = studio.RigEditors[rig.Id];
        editor.PreviewResource(motion, null, RigResources.Read<RigAnimation>(motion));
        var frame = editor.Frame;
        Assert.NotNull(frame);
        Assert.Equal(rig.Name, editor.DraftName);
        Assert.Equal(motion.Name, editor.PreviewName);
        Assert.Equal("Ribbon.png", Assert.Single(editor.ImageNames));

        app.Host.Configure(app.Host.Settings with { ShowFileExtensions = false });
        Assert.Equal(Path.GetFileNameWithoutExtension(rig.Name), editor.DraftName);
        Assert.Equal(Path.GetFileNameWithoutExtension(motion.Name), editor.PreviewName);
        Assert.Equal("Ribbon", Assert.Single(editor.ImageNames));
        Assert.Equal(0, editor.ImageIndex);
        Assert.Same(frame, editor.Frame);
        Assert.False(editor.Dirty);

        app.Host.Configure(app.Host.Settings with { ShowFileExtensions = true });
        Assert.Equal(rig.Name, editor.DraftName);
        Assert.Equal(motion.Name, editor.PreviewName);
        Assert.Equal("Ribbon.png", Assert.Single(editor.ImageNames));
    }

    [Fact]
    public void FileLabelsKeepDotsAliasesFolderNamesAndHiddenFiles()
    {
        var graph = new AssetTreeRow(Guid.NewGuid(), "v1.1", null) { Graph = true };
        Assert.Equal("v1.1.nvgraph", graph.DisplayName);
        graph.ShowFileExtensions = false;
        Assert.Equal("v1.1", graph.DisplayName);
        Assert.Equal("hero.v2", AssetNames.Display("hero.v2.NVPOSE", ".nvpose", false));
        Assert.Equal(".hidden", AssetNames.Display(".hidden", ".hidden", false));
        var alias = new AssetTreeRow(Guid.NewGuid(), "art.png", null)
        {
            Asset = new(Guid.NewGuid(), AssetKind.Image, "Assets/a.png") { Alias = "art.png" },
            ShowFileExtensions = false
        };
        Assert.Equal("art.png", alias.DisplayName);
        var folder = new AssetTreeRow(Guid.NewGuid(), "Shots.mov", null)
        {
            Folder = new(Guid.NewGuid(), null, "Shots.mov"), ShowFileExtensions = false
        };
        Assert.Equal("Shots.mov", folder.DisplayName);
    }

    [Fact]
    public void MotionFilesHaveDistinctProjectTypesAndShareTheDataAssetFilter()
    {
        var action = new AssetTreeRow(Guid.NewGuid(), "Jump.nvanim", null);
        var machine = new AssetTreeRow(Guid.NewGuid(), "Player.nvcontroller", null);
        Assert.True(action.Matches("RigAnimation"));
        Assert.True(machine.Matches("RigAnimator"));
        Assert.False(machine.Matches("RigAnimation"));
        Assert.True(action.Matches("DataAsset"));
        Assert.True(machine.Matches("DataAsset"));
    }

    private static T Show<T>(StudioController studio, RigAnimatorViewModel model) where T : Control
    {
        var key = "motion:" + model.Draft.Id.ToString("N");
        var view = Assert.IsType<T>(studio.Window.Workbench.Editors[key].Body.Content);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        Assert.Same(model, view.DataContext);
        return view;
    }

    [AvaloniaFact]
    public async Task AnimationKeysAndControllerBlendUseTheStoredAssetsAndTheRealInspector()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = studio.Document.Resources.Single(r => r.Extension == ".nvrig");
        var ik = Assert.Single(RigResources.Read<RigAsset>(rig).Constraints);
        var channel = RigChannels.Target(ik.Id);
        await studio.ResourceCommandAsync("NewRigAnimator", rig.Id);
        var controller = Assert.Single(studio.MotionEditors).Value;
        var id = controller.Draft.Id;
        var motion = studio.Document.Resources.Single(RigResources.IsAnimation);
        Assert.Equal(RigAnimation.TYPE_ID, DataAssetDocument.Parse(motion.Source)?.TypeId);
        Assert.Equal(RigAnimator.TYPE_ID, DataAssetDocument.Parse(studio.Document.Resources.Single(RigResources.IsAnimator).Source)?.TypeId);
        Assert.Equal(motion.Id, controller.State!.AnimationId);
        Assert.Equal(ik.Target, controller.Frame!.Values[channel].Vector);
        await studio.ResourceCommandAsync("NewRigAnimation", rig.Id);
        var animation = studio.MotionEditors.Values.Single(vm => !vm.IsController);
        var actionView = Show<RigActionView>(studio, animation);
        Assert.Empty(actionView.GetLogicalDescendants().OfType<RigStateGraph>());
        animation.SelectChannel(channel);
        Assert.True(animation.IsVector);
        animation.KeyX = ik.Target.X - 40;
        animation.KeyY = ik.Target.Y;
        actionView.FindControl<Button>("MotionSetKey")!.Command!.Execute(null);
        Assert.Equal(ik.Target.X - 40, animation.Frame!.Values[channel].X, 6);
        animation.PreviewTime = 1;
        animation.KeyX = ik.Target.X;
        animation.SetKey();
        Assert.Equal(2, animation.KeyNames.Length);
        animation.DeleteKey();
        Assert.Single(animation.KeyNames);
        animation.Undo();
        Assert.Equal(2, animation.KeyNames.Length);
        animation.PreviewTime = .5;
        Assert.Equal(ik.Target.X - 20, animation.Frame!.Values[channel].X, 6);
        animation.Save();
        Assert.False(animation.Dirty, animation.Status);
        var changed = RigResources.Get<RigAnimation>(studio.Document, animation.Draft.Id);
        Assert.Equal(channel, Assert.Single(changed.Curves).Property);

        await studio.ResourceCommandAsync("Open", id);
        var window = Show<RigAnimatorWindow>(studio, controller);
        Assert.Empty(window.GetLogicalDescendants().OfType<RigActionView>());
        Assert.Empty(window.GetLogicalDescendants().OfType<RigBlendCanvas>());
        Assert.Equal(2, controller.MotionNames.Length);
        var add = window.FindControl<Button>("AddMotionState")!;
        var menu = Assert.IsType<MenuFlyout>(add.Flyout);
        menu.ShowAt(add);
        Assert.Single(menu.Items.OfType<MenuItem>(), i => i.Name == "RigAnimator.AddState").Command!.Execute(null);
        menu.Hide();
        Assert.Equal(1, controller.StateIndex);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, controller.StateIndex);
        Assert.Equal(2, window.FindControl<ListBox>("MotionStates")!.ItemCount);
        Assert.Equal(1, window.FindControl<ListBox>("MotionStates")!.SelectedIndex);
        Assert.Equal(animation.Draft.Id, controller.State!.AnimationId);
        Assert.Equal(controller.MotionIndex, window.FindControl<ComboBox>("MotionAsset")!.SelectedIndex);
        controller.StateName = "Reach";
        var entry = window.FindControl<ComboBox>("EntryState")!;
        Assert.Equal(0, entry.SelectedIndex);
        entry.SelectedIndex = 1;
        Assert.Equal(controller.State.Id, controller.Layer!.InitialState);
        controller.InitialStateIndex = 0;
        Assert.Equal(0, entry.SelectedIndex);
        controller.Loop = true;
        controller.PreviewTime = .25;
        window.FindControl<Button>("AddMotionTransition")!.Command!.Execute(null);
        Assert.True(controller.IsEdge);
        var transition = window.FindControl<DeferredPanel>("TransitionPanel")!;
        ComboBox Endpoint(string name) => Assert.Single(transition.GetLogicalDescendants().OfType<ComboBox>(), box => box.Name == name);
        Endpoint("MotionFrom").SelectedIndex = 1;
        Assert.Equal(1, controller.FromIndex);
        Assert.Equal(1, Endpoint("MotionTo").SelectedIndex);
        controller.Fade = .5;
        window.FindControl<ScalarEditor>("MotionTime")!.Value = .5;
        Assert.Equal(.5, controller.PreviewTime);
        Assert.Contains(controller.Layer!.States.Single(s => s.Name == "Reach").Id, controller.Live!.Path);
        Assert.Equal(ik.Target.X - 15, controller.Frame!.Values[channel].X, 6);
        controller.Weight = .5;
        Assert.Equal(ik.Target.X - 7.5, controller.Frame!.Values[channel].X, 6);
        controller.Muted = true;
        Assert.Equal(ik.Target, controller.Frame!.Values[channel].Vector);
        controller.Muted = false;
        window.FindControl<EditableList>("MotionLayers")!.AddCommand!.Execute(null);
        var upper = controller.Layer!.Id;
        controller.Additive = true;
        window.FindControl<ScalarEditor>("MotionWeight")!.Value = .25;
        Assert.Equal(.25, controller.Weight);
        Assert.Equal(ik.Target.X - 12.5, controller.Frame!.Values[channel].X, 6);
        controller.MoveUp();
        Assert.Equal(upper, controller.Draft.Controller!.Layers[0].Id);
        controller.MoveDown();
        controller.RemoveLayer();
        Assert.Single(controller.Draft.Controller.Layers);
        controller.Undo();
        Assert.Equal(2, controller.Draft.Controller.Layers.Length);
        controller.Redo();
        controller.Undo();
        var before = controller.Frame!.Values[channel];
        controller.Save();
        Assert.False(controller.Dirty, controller.Status);
        var key = "motion:" + id.ToString("N");
        Assert.True(studio.Window.Workbench.CloseEditor(key));
        await studio.ResourceCommandAsync("Open", id);
        controller = studio.MotionEditors[id];
        Assert.Equal(.5, controller.PreviewTime);
        Assert.Equal(before, controller.Frame!.Values[channel]);
        var stored = RigResources.Get<RigAnimator>(studio.Document, id);
        Assert.Equal(.5, Assert.Single(stored.Layers[0].Transitions).Fade);
        Assert.Equal("Reach", stored.Layers[0].States[1].Name);
        Assert.True(stored.Layers[1].Additive);
        await studio.ResourceCommandAsync("InsertRig", rig.Id);
        await studio.ResourceCommandAsync("Apply", id);
        var clip = studio.Document.Sequence.Tracks[0].Clips[0];
        Assert.Equal(id, clip.Rig!.AnimationId);
        var playback = new RigPlayback(studio.Document, clip.Rig);
        Assert.Equal(before, playback.Evaluate(clip.Rig, .5).Values[channel]);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var inspector = Assert.Single(studio.Window.GetVisualDescendants().OfType<RigInspector>());
        var motionField = inspector.GetVisualDescendants().OfType<AssetReferencePicker>().Single(r => r.Picker.Name == "RigMotion");
        Assert.EndsWith(".nvcontroller", motionField.Picker.SelectedItem!.ToString());
        var field = Assert.IsType<AssetReferenceField>(motionField.Tag);
        Assert.Equal(id, field.AssetId);
        Assert.Equal(["RigAnimation", "RigAnimator"], field.AcceptedTypes);
    }

    [AvaloniaFact]
    public async Task DraftSurvivesFloatAndRejectsOverlapsOrChangedSourcesWithoutLosingHistory()
    {
        await using var app = Open();
        var studio = app.Studio;
        await studio.ResourceCommandAsync("NewRigAnimator", null);
        var vm = Assert.Single(studio.MotionEditors).Value;
        var key = "motion:" + vm.Draft.Id.ToString("N");
        var bench = studio.Window.Workbench;
        var view = Show<RigAnimatorWindow>(studio, vm);
        var console = studio.ConsoleModel;
        console.ShowHistory = true;
        console.Collapse = false;
        int Reports(string message)
        {
            studio.FlushConsole();
            return console.Rows.Count(row => row.AssetId == vm.Draft.Id && row.Message.Contains(message, StringComparison.Ordinal));
        }

        vm.AddState();
        vm.PreviewTime = .2;
        vm.AddTransition();
        vm.Fade = .4;
        vm.PreviewTime = .3;
        vm.AddTransition();
        Assert.False(vm.CanSave);
        var overlap = UiLanguage.Get("RigAnimator.InvalidTime");
        Assert.Contains(overlap, vm.Status);
        Assert.Equal(1, Reports(overlap));
        studio.Window.UpdateLayout();
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(), text =>
            text.IsEffectivelyVisible && text.Text?.Contains(overlap, StringComparison.Ordinal) == true);
        vm.At = .35;
        Assert.Equal(1, Reports(overlap));
        vm.At = .8;
        Assert.True(vm.CanSave, vm.Status);
        vm.Undo();
        Assert.False(vm.CanSave);
        Assert.Equal(2, Reports(overlap));
        vm.Redo();
        Assert.True(vm.CanSave, vm.Status);
        vm.RemoveTransition();
        vm.InitialStateIndex = 1;
        vm.RemoveState();
        Assert.Empty(vm.Layer!.Transitions);
        Assert.Equal(vm.Layer.States[0].Id, vm.Layer.InitialState);
        vm.Undo();
        Assert.Single(vm.Layer.Transitions);
        Assert.True(studio.HasDraft);
        bench.FloatEditor(key);
        bench.DockEditor(key);
        await studio.ResourceCommandAsync("Open", vm.Draft.Id);
        Assert.Same(vm, Assert.Single(studio.MotionEditors).Value);
        Assert.False(bench.CloseEditor(key));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(studio.Window.OwnedWindows).Close(3);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.True(vm.Dirty);
        var draft = vm.Draft;
        var external = RigResources.Get<RigAnimator>(studio.Document, draft.Id) with { Duration = 4 };
        studio.Edit(studio.Document with
        {
            Resources = studio.Document.Resources.Select(r => r.Id == draft.Id
                ? r with { Source = RigResources.Write(external, r.Source) } : r).ToArray()
        });
        Assert.Same(draft, vm.Draft);
        Assert.False(vm.CanSave);
        Assert.Equal(1, Reports(UiLanguage.Get("RigAnimator.Conflict")));
        vm.Save();
        Assert.True(vm.Dirty);
        vm.Discard();
        Assert.Equal(4, vm.Duration);
        Assert.Empty(vm.Layer!.Transitions);
        Assert.False(vm.Dirty);
        Assert.True(bench.CloseEditor(key));
        Assert.True(vm.IsDisposed);
    }

    [AvaloniaFact]
    public async Task OpeningFloatingAndUndoingMutePreserveExactMotionNumbers()
    {
        var file = RigEditorFixture.Create(root.FullName);
        var rig = RigResources.Read<RigAsset>(file.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var duration = 1001d / 3;
        var target = RigChannels.Target(rig.Constraints[0].Id);
        var clip = new RigAnimation(Guid.NewGuid(), rig.Id, duration, [new(target, [new(0, new Vector2(200, 126))])]);
        var layer = RigAnimatorViewModel.CreateLayer(1, clip.Id);
        var first = layer.States[0] with { Offset = 1d / 3, Speed = 5d / 7 };
        var second = first with { Id = Guid.NewGuid(), Name = "Second" };
        layer = layer with
        {
            States = [first, second],
            Weight = .12345678901234567,
            Transitions = [new(first.Id, second.Id, 17d / 3, 4d / 3)]
        };
        var another = RigAnimatorViewModel.CreateLayer(2, clip.Id) with { Muted = true };
        var animator = new RigAnimator(Guid.NewGuid(), rig.Id, duration, [layer, another]);
        file = AssetDatabase.SaveResources(file with
        {
            Document = file.Document with
            {
                Resources = [.. file.Document.Resources,
                    new(clip.Id, "Assets/Move.nvanim", RigResources.Write(clip)),
                    new(animator.Id, "Assets/Layers.nvcontroller", RigResources.Write(animator))]
            }
        });
        await using var app = new McpStudioFixture(existing: file);
        var studio = app.Studio;
        await studio.ResourceCommandAsync("Open", animator.Id);
        var vm = studio.MotionEditors[animator.Id];
        var view = Show<RigAnimatorWindow>(studio, vm);
        Assert.Equal(duration, vm.Duration);
        Assert.Equal(layer.Weight, vm.Weight);
        Assert.Equal(first.Offset.TotalSeconds, vm.Offset);
        Assert.Equal(first.Speed, vm.Speed);
        Assert.Equal(layer.Transitions[0].At.TotalSeconds, vm.At);
        Assert.Equal(layer.Transitions[0].Fade, vm.Fade);
        Assert.False(vm.CanUndo);
        var key = "motion:" + animator.Id.ToString("N");
        studio.Window.Workbench.FloatEditor(key);
        Dispatcher.UIThread.RunJobs();
        vm.LayerIndex = 1;
        vm.LayerIndex = 0;
        vm.PreviewTime = 25d / 7;
        Assert.Equal(25d / 7, vm.PreviewTime);
        Assert.False(vm.Dirty);
        var joints = vm.Frame!.Joints;
        vm.Muted = true;
        Assert.True(vm.Dirty);
        Assert.NotEqual(joints, vm.Frame!.Joints);
        vm.Undo();
        Assert.Equal(joints, vm.Frame!.Joints);
        Assert.False(vm.Muted);
        Assert.False(vm.Dirty);
        Assert.False(vm.CanUndo);
        view.FindControl<ScalarEditor>("MotionWeight")!.Value = .7;
        Assert.Equal(.7, vm.Weight);
        vm.Undo();
        Assert.Equal(layer.Weight, vm.Weight);
        Assert.False(vm.Dirty);
        Assert.True(studio.Window.Workbench.CloseEditor(key));
        await studio.ResourceCommandAsync("EditMotion", clip.Id);
        var motion = studio.MotionEditors[clip.Id];
        Show<RigActionView>(studio, motion);
        Assert.Equal(duration, motion.Duration);
        Assert.False(motion.Dirty);
    }

    [AvaloniaFact]
    public async Task UpdatingOneActionRefreshesBothPreviewsWithoutReopeningTheController()
    {
        await using var app = Open();
        var studio = app.Studio;
        await studio.ResourceCommandAsync("NewRigAnimator", null);
        var controller = Assert.Single(studio.MotionEditors).Value;
        var animationId = controller.State!.AnimationId;
        await studio.ResourceCommandAsync("PreviewMotion", animationId);
        var rig = Assert.Single(studio.RigEditors).Value;
        var rigBinding = Assert.IsType<RigBinding>(rig.Binding);
        var controllerBinding = Assert.IsType<RigBinding>(controller.Binding);
        rig.PreviewTime = .5;
        controller.PreviewTime = .5;
        await studio.ResourceCommandAsync("EditMotion", animationId);
        var action = studio.MotionEditors[animationId];
        var actionBinding = Assert.IsType<RigBinding>(action.Binding);
        var property = RigChannels.Rotation(rig.Bone.Id);
        action.SelectChannel(property);
        action.KeyX = 45;
        action.SetKey();
        Assert.Equal(0, controller.Frame!.Values[property].Scalar);
        Assert.Equal(0, rig.Frame!.Values[property].Scalar);
        action.Save();
        Assert.Same(rigBinding, rig.Binding);
        Assert.Same(actionBinding, action.Binding);
        Assert.Same(controllerBinding, controller.Binding);
        Assert.Equal(45, controller.Frame!.Values[property].Scalar);
        Assert.Equal(45, rig.Frame!.Values[property].Scalar);
        Assert.Equal(.5, rig.PreviewTime);
        Assert.False(controller.Dirty);
        var cached = controller.Binding;
        for (var i = 0; i < 100; i++)
        {
            controller.PreviewTime = i / 100d;
        }
        Assert.Same(cached, controller.Binding);
        Assert.False(rig.Dirty);
        var replacement = rig.Draft with { Width = rig.Draft.Width + 1 };
        studio.Edit(studio.Document with
        {
            Resources = studio.Document.Resources.Select(r => r.Id == replacement.Id
                ? r with { Source = JsonSerializer.Serialize(replacement) } : r).ToArray()
        });
        foreach (var binding in new[] { rig.Binding, controller.Binding, action.Binding })
        {
            Assert.Equal(replacement.Width, Assert.IsType<RigBinding>(binding).Asset.Width);
        }
    }

    [AvaloniaFact]
    public async Task CancelingRoleSelectionCreatesNoAssets()
    {
        await using var app = Open();
        var studio = app.Studio;
        var rig = RigResources.Read<RigAsset>(studio.Document.Resources.Single(r => r.Extension == ".nvrig"));
        var other = rig with { Id = Guid.NewGuid() };
        studio.Edit(studio.Document with
        {
            Resources = [.. studio.Document.Resources, new(other.Id, "Assets/Other.nvrig", JsonSerializer.Serialize(other))]
        });
        var before = studio.Document;
        var pending = studio.ResourceCommandAsync("NewRigAnimator", null);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(studio.Window.OwnedWindows).Close(false);
        await pending;
        Assert.Same(before, studio.Document);
        Assert.Empty(studio.MotionEditors);
        Assert.DoesNotContain(studio.Document.Resources, RigResources.IsMotion);
    }

    [AvaloniaFact]
    public async Task MissingActionCanBeReplacedAndLegacyMotionMigratesOnSave()
    {
        await using var app = Open();
        var studio = app.Studio;
        await studio.ResourceCommandAsync("NewRigAnimator", null);
        var controller = Assert.Single(studio.MotionEditors).Value;
        var action = studio.Document.Resources.Single(RigResources.IsAnimation);
        var legacy = new RigAnimation(Guid.NewGuid(), controller.Draft.RigId, 2, []);
        var resource = new ProjectResource(legacy.Id, "Assets/Legacy.nvanim", JsonSerializer.Serialize(legacy));
        studio.Edit(studio.Document with
        {
            Resources = [.. studio.Document.Resources.Where(r => r.Id != action.Id), resource]
        });
        Assert.Null(controller.Frame);
        Assert.Contains(action.Id.ToString(), controller.MotionNames[controller.MotionIndex]);
        controller.MotionIndex = 0;
        Assert.Equal(legacy.Id, controller.State!.AnimationId);
        Assert.True(controller.CanSave, controller.Status);
        await studio.ResourceCommandAsync("EditMotion", legacy.Id);
        var animation = studio.MotionEditors[legacy.Id];
        animation.Duration = 3;
        animation.Save();
        Assert.False(animation.Dirty, animation.Status);
        var saved = studio.Document.Resources.Single(r => r.Id == legacy.Id);
        Assert.Equal(RigAnimation.TYPE_ID, DataAssetDocument.Parse(saved.Source)?.TypeId);
        Assert.Equal(3, RigResources.Read<RigAnimation>(saved).Duration);
    }

    public void Dispose() => root.Delete(true);
}
