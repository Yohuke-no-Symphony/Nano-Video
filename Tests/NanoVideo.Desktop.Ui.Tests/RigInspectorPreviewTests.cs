using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigInspectorPreviewTests
{
    private readonly Guid rig = Guid.NewGuid();
    private readonly Guid root = Guid.NewGuid();
    private readonly Guid alternate = Guid.NewGuid();
    private readonly Guid otherRoot = Guid.NewGuid();
    private readonly Guid extra = Guid.NewGuid();
    private readonly Guid incompatible = Guid.NewGuid();
    private readonly Guid action = Guid.NewGuid();
    private readonly Guid pose = Guid.NewGuid();
    private readonly Guid mask = Guid.NewGuid();
    private readonly Guid controller = Guid.NewGuid();

    private ProjectDocument Project()
    {
        var arm = Guid.NewGuid();
        var motion = new RigAnimation(action, rig, 1,
        [
            new(RigChannels.Rotation(root), [new(0, 0), new(1, 60)]),
            new(RigChannels.Rotation(arm), [new(0, 30)])
        ]);
        var rest = new RigAnimation(pose, rig, 0, [new(RigChannels.Rotation(root), [new(0, 20)])]);
        var state = new RigState(Guid.NewGuid(), "Idle", action);
        var animator = new RigAnimator(controller, rig, 1, [new(Guid.NewGuid(), "Body", state.Id, [state], [])]);
        var weights = new RigMask(mask, rig) { DefaultWeight = 0, Bones = new() { [root] = .8 } };
        return ProjectDocument.CreateDefault("Motion") with
        {
            Resources =
            [
                Actor(rig, "Source", new(root, "Root", new(50, 60), 100), new(arm, "Arm", new(80, 125), 50)),
                Actor(alternate, "Alternate", new(otherRoot, "Root", new(65, 84), 92), new(extra, "Extra", new(90, 140), 80)),
                Actor(incompatible, "Other", new RigBone(Guid.NewGuid(), "Leg", new(100, 85), 90)),
                new(action, "Assets/Test.nvanim", RigResources.Write(motion)),
                new(pose, "Assets/Rest.nvanim", RigResources.Write(rest)),
                new(mask, "Assets/Mask.nvasset", RigResources.Write(weights)),
                new(controller, "Assets/Body.nvcontroller", RigResources.Write(animator))
            ]
        };
    }

    private static ProjectResource Actor(Guid id, string name, params RigBone[] bones) =>
        new(id, $"Assets/{name}.nvrig", JsonSerializer.Serialize(new RigAsset(id, 320, 180) { Bones = bones }));

    private static AssetTreeView Tree(StudioController studio) => Assert.IsType<AssetTreeView>(
        studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);

    private static async Task<RigInspectorPreview> InspectAsync(StudioController studio, Guid id)
    {
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Tree(studio).SelectResource(id);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var tool = studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        var section = Assert.IsType<InspectorSection>(tool.Preview.Content);
        section.IsExpanded = true;
        var view = Assert.IsType<RigInspectorPreview>(section.Body);
        Assert.Equal(id, view.Tag);
        await view.Ready.WaitAsync(TestContext.Current.CancellationToken);
        Assert.IsType<RigInspectorPreviewModel>(view.DataContext);
        return view;
    }

    private static DragDropEffects Drop(Control area, AssetTreeRow row)
    {
        using var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat, row));
        var args = new DragEventArgs(DragDrop.DropEvent, transfer, area, default, KeyModifiers.None);
        area.RaiseEvent(args);
        return args.DragEffects;
    }

    [AvaloniaFact]
    public async Task InspectorScrubsMotionsAndReleasesSessionsOnCollapseSwitchAndUnpin()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        var bench = studio.Window.Workbench;
        var initial = studio.Document;
        var view = await InspectAsync(studio, action);
        var player = Assert.IsType<RigInspectorPreviewModel>(view.DataContext);
        Assert.True(view.RigPreviewTransport.IsVisible);
        view.RigPreviewTransport.Seek.Value = .5;
        Assert.Equal(30, player.Frame.Values[RigChannels.Rotation(root)].Scalar, 5);
        view.RigPreviewTransport.Play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(player.IsPlaying);
        var tool = bench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        var section = Assert.IsType<InspectorSection>(tool.Preview.Content);
        section.IsExpanded = false;
        Assert.True(player.IsDisposed);
        Assert.False(player.IsPlaying);
        section.IsExpanded = true;
        await view.Ready.WaitAsync(TestContext.Current.CancellationToken);
        var resumed = Assert.IsType<RigInspectorPreviewModel>(view.DataContext);
        Assert.False(resumed.IsPlaying);
        var rest = await InspectAsync(studio, pose);
        Assert.True(resumed.IsDisposed);
        Assert.False(rest.RigPreviewTransport.IsVisible);
        Assert.Equal(20, Assert.IsType<RigInspectorPreviewModel>(rest.DataContext).Frame.Values[RigChannels.Rotation(root)].Scalar);
        var actor = await InspectAsync(studio, rig);
        Assert.True(Assert.IsType<RigInspectorPreviewModel>(actor.DataContext).Skeleton);
        var weights = Assert.IsType<RigInspectorPreviewModel>((await InspectAsync(studio, mask)).DataContext);
        Assert.True(weights.HasMask);
        Assert.Equal(.8, weights.BoneWeight(root));
        var animator = Assert.IsType<RigInspectorPreviewModel>((await InspectAsync(studio, controller)).DataContext);
        Assert.True(animator.CanPlay);
        animator.Position = .5;
        Assert.Equal(30, animator.Frame.Values[RigChannels.Rotation(root)].Scalar, 5);
        tool.Body.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InspectorPin").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var pin = Assert.Single(bench.Inspectors);
        var pinned = Assert.IsType<RigInspectorPreview>(Assert.IsType<InspectorSection>(pin.Preview.Content).Body);
        await pinned.Ready.WaitAsync(TestContext.Current.CancellationToken);
        var pinnedPlayer = Assert.IsType<RigInspectorPreviewModel>(pinned.DataContext);
        bench.CloseInspector(pin);
        Assert.True(pinnedPlayer.IsDisposed);
        Assert.Same(initial, studio.Document);
        Assert.Empty(studio.MotionEditors);
        Assert.Empty(studio.RigEditors);
    }

    [AvaloniaFact]
    public async Task PreviewDropRemembersOnlyThisActionAndRoutesHandleKeysBackToTheSource()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        var initial = studio.Document;
        var view = await InspectAsync(studio, action);
        var tree = Tree(studio);
        Assert.Equal(DragDropEffects.None, Drop(view, tree.Model.Find(controller)!));
        Assert.Equal(DragDropEffects.None, Drop(view, new(alternate, "Foreign", null)));
        Assert.Equal(DragDropEffects.Copy, Drop(view.RigPreviewCanvas, tree.Model.Find(incompatible)!));
        await view.Ready.WaitAsync(TestContext.Current.CancellationToken);
        var unmatched = Assert.IsType<RigInspectorPreviewModel>(view.DataContext);
        Assert.False(unmatched.CanPlay);
        Assert.StartsWith(UiLanguage.Format("RigPreview.Matched", 0, 2), unmatched.Warning);
        Assert.Contains("Root", view.RigPreviewStatus.Text);
        Assert.Equal(DragDropEffects.Copy, Drop(view, tree.Model.Find(alternate)!));
        await view.Ready.WaitAsync(TestContext.Current.CancellationToken);
        var mapped = Assert.IsType<RigInspectorPreviewModel>(view.DataContext);
        Assert.True(unmatched.IsDisposed);
        Assert.True(mapped.CanPlay);
        Assert.StartsWith(UiLanguage.Format("RigPreview.Matched", 1, 2), mapped.Warning);
        Assert.Contains("Arm", view.RigPreviewStatus.Text);
        Assert.Contains(UiLanguage.Get("Rig.Rotation"), view.RigPreviewStatus.Text);
        mapped.Position = .5;
        Assert.Equal(30, mapped.Frame.Values[RigChannels.Rotation(otherRoot)].Scalar, 5);
        Assert.Equal(rig, Assert.IsType<RigInspectorPreviewModel>((await InspectAsync(studio, pose)).DataContext).Binding.Asset.Id);
        var restored = await InspectAsync(studio, action);
        Assert.Equal(alternate, Assert.IsType<RigInspectorPreviewModel>(restored.DataContext).Binding.Asset.Id);
        await studio.ResourceCommandAsync("Open", action);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var vm = studio.MotionEditors[action];
        Assert.Equal(RigChannels.Rotation(root), vm.Channel);
        Assert.Equal(alternate, ((IRigPreview)vm).Binding!.Asset.Id);
        Assert.Equal(rig, vm.Binding!.Asset.Id);
        Assert.False(vm.Dirty);
        Assert.Null(vm.SourceChannel(RigChannels.Rotation(extra)));
        Assert.Contains(UiLanguage.Get("RigPreview.NoHandle"), vm.PreviewWarning);
        Assert.Equal(vm.Channel, vm.SourceChannel(RigChannels.Rotation(otherRoot)));
        Assert.DoesNotContain(UiLanguage.Get("RigPreview.NoHandle"), vm.PreviewWarning);
        Assert.Same(initial, studio.Document);
        var tab = studio.Window.Workbench.Editors[$"motion:{action:N}"];
        var editor = Assert.IsType<RigActionView>(tab.Body.Content);
        vm.Recording = true;
        studio.Window.UpdateLayout();
        var handles = editor.FindControl<RigActionHandles>("MotionHandles")!;
        var matrix = vm.ActionHandles(handles.Bounds.Size)!.Matrix;
        Point At(double x, double y) => handles.TranslatePoint(matrix.Transform(new Point(x, y)), studio.Window)!.Value;
        studio.Window.MouseDown(At(157, 84), MouseButton.Left);
        studio.Window.MouseMove(At(120, 139), RawInputModifiers.LeftMouseButton);
        studio.Window.MouseUp(At(120, 139), MouseButton.Left);
        Assert.True(vm.Dirty);
        Assert.Equal(rig, vm.Draft.RigId);
        Assert.Equal(45, vm.Draft.Animation!.Curves.Single(c => c.Property == vm.Channel).Keys[0].Value, 0);
        Assert.DoesNotContain(vm.Draft.Animation.Curves, c => RigChannels.Id(c.Property) == otherRoot);
        vm.Undo();
        Assert.False(vm.Dirty);
        editor.FindControl<RigPreviewTarget>("ActionPreviewTarget")!.RigPreviewReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(rig, ((IRigPreview)vm).Binding!.Asset.Id);
        Assert.Same(initial, studio.Document);
    }

    [AvaloniaFact]
    public async Task LocalTargetSurvivesProjectReopenAndAmbiguousNamesNeverReceiveKeys()
    {
        var document = Project();
        var source = RigResources.Get<RigAsset>(document, rig);
        var duplicate = source with { Bones = source.Bones.Select(b => b with { Name = "Root" }).ToArray() };
        var mapping = new RigPreviewProjection(document, new RigBinding(duplicate), alternate,
            [RigChannels.Rotation(root)]);
        Assert.False(mapping.HasMatches);
        Assert.Contains(UiLanguage.Format("RigPreview.Ambiguous", ""), mapping.Warning);
        Assert.Null(mapping.Source(RigChannels.Rotation(otherRoot)));
        Assert.Null(mapping.Target(RigChannels.Rotation(root)));
        var complete = new RigPreviewProjection(document, new RigBinding(source), alternate,
            [RigChannels.Rotation(root), RigChannels.Position(root)]);
        Assert.Equal(UiLanguage.Format("RigPreview.Matched", 2, 2), complete.Warning);
        await using var app = new McpStudioFixture(document);
        var studio = app.Studio;
        var view = await InspectAsync(studio, action);
        var file = studio.File!;
        Assert.Equal(DragDropEffects.Copy, Drop(view, Tree(studio).Model.Find(alternate)!));
        await view.Ready.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Discard));
        var reopened = new StudioController(App.CreateMainWindow(), app.Host);
        reopened.Attach(file);
        reopened.Window.Show();
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var restored = await InspectAsync(reopened, action);
        Assert.Equal(alternate, Assert.IsType<RigInspectorPreviewModel>(restored.DataContext).Binding.Asset.Id);
        Assert.Equal(rig, RigResources.Get<RigAnimation>(reopened.Document, action).RigId);
        reopened.Edit(reopened.Document with { Resources = reopened.Document.Resources.Where(r => r.Id != alternate).ToArray() });
        var fallback = await InspectAsync(reopened, action);
        Assert.Equal(rig, Assert.IsType<RigInspectorPreviewModel>(fallback.DataContext).Binding.Asset.Id);
        Assert.True(fallback.Target.MissingTarget.IsVisible);
        fallback.Target.RigPreviewReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(fallback.Target.MissingTarget.IsVisible);
    }

    [AvaloniaFact]
    public void DenseDopesheetLeavesGapsWhileZoomSelectsAndEditsIndividualKeys()
    {
        var project = Project();
        var channel = RigChannels.Rotation(root);
        var keys = Enumerable.Range(0, 1001).Select(index => new Keyframe(index / 10d, 0)).ToArray();
        var motion = new RigAnimation(action, rig, 100, [new(channel, keys)]);
        var source = new ProjectResource(action, "Assets/Dense.nvanim", RigResources.Write(motion));
        using var vm = new RigAnimatorViewModel(source, () => project, _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), (_, _) => { });
        var sheet = new RigActionTimeline
        {
            DataContext = vm, RowHeight = 26, Foreground = Brushes.White, Background = Brushes.Black,
            BorderBrush = Brushes.Black, Accent = Brushes.Blue
        };
        var window = new Window { Width = 612, Height = 100, Content = sheet };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var stream = new MemoryStream();
            frame.Save(stream, PngBitmapEncoderOptions.Default);
            using var pixels = SKBitmap.Decode(stream.ToArray());
            Assert.InRange(Enumerable.Range(36, 540).Count(x => pixels.GetPixel(x, 37).Red > 20), 120, 420);
            void Click(double x)
            {
                window.MouseDown(new(x, 37), MouseButton.Left);
                window.MouseUp(new(x, 37), MouseButton.Left);
            }
            Click(306);
            Assert.Equal(50, Assert.Single(vm.SelectedKeys).Time);
            sheet.Zoom(40, 50);
            using var zoomed = window.CaptureRenderedFrame();
            Click(330);
            Assert.Equal(50.1, Assert.Single(vm.SelectedKeys).Time, 5);
            vm.KeyX = 35;
            vm.SetKey();
            var edited = Assert.Single(vm.Draft.Animation!.Curves).Keys;
            Assert.Equal(0, edited[500].Value);
            Assert.Equal(35, edited[501].Value);
            Assert.Equal(0, edited[502].Value);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SpaceControlsOnlyTheFocusedPreviewAndRecordOrEditingStopsPlayback()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        var window = studio.Window;
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
        var transport = Assert.IsType<PlaybackViewModel>(timeline.DataContext);
        var toggles = 0;
        transport.ToggleRequested += () => toggles++;
        void Space()
        {
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        }
        var inspector = await InspectAsync(studio, action);
        var local = Assert.IsType<RigInspectorPreviewModel>(inspector.DataContext);
        Assert.True(inspector.RigPreviewCanvas.Focus());
        Space();
        Assert.True(local.IsPlaying);
        Space();
        Assert.False(local.IsPlaying);
        await studio.ResourceCommandAsync("Open", action);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var editor = Assert.IsType<RigActionView>(window.Workbench.Editors[$"motion:{action:N}"].Body.Content);
        var vm = studio.MotionEditors[action];
        var icon = editor.FindControl<WorkbenchIcon>("PlayIcon")!;
        var search = editor.FindControl<TextBox>("ChannelSearch")!;
        Assert.True(editor.MotionPreview.Focus());
        vm.Recording = true;
        vm.PreviewTime = vm.Duration;
        Space();
        Assert.Equal("Pause", icon.Kind);
        Assert.False(vm.Recording);
        Assert.Equal(0, vm.PreviewTime);
        Space();
        Assert.Equal("Play", icon.Kind);
        Space();
        vm.Recording = true;
        Assert.Equal("Play", icon.Kind);
        Space();
        Assert.Equal("Pause", icon.Kind);
        var point = search.TranslatePoint(new Rect(search.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.Equal("Play", icon.Kind);
        Assert.True(search.IsFocused);
        Space();
        Assert.Equal("Play", icon.Kind);
        Assert.Equal(0, toggles);
        Assert.False(vm.Dirty);
    }

    [AvaloniaFact]
    public async Task ChannelSearchKeepsSourceIndicesAndRevealsKeysSelectedFromTheTimeline()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        await studio.ResourceCommandAsync("Open", action);
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var editor = Assert.IsType<RigActionView>(studio.Window.Workbench.Editors[$"motion:{action:N}"].Body.Content);
        var vm = studio.MotionEditors[action];
        var search = editor.FindControl<TextBox>("ChannelSearch")!;
        var list = editor.FindControl<ListBox>("MotionChannels")!;
        Assert.True(search.Focus());
        search.Text = "arm";
        Assert.Equal(2, list.ItemCount);
        Assert.Equal(2, vm.ChannelIndex);
        Assert.Equal(0, list.SelectedIndex);
        studio.Window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Assert.Equal(3, vm.ChannelIndex);
        Assert.Equal(1, list.SelectedIndex);
        Assert.Equal(vm.ActionRows.Last(), vm.Channel);
        studio.Window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
        Assert.Equal(2, vm.ChannelIndex);
        search.Text = "no-match";
        Assert.Empty(vm.VisibleChannels);
        Assert.Equal(2, vm.ChannelIndex);
        var rotation = RigChannels.Rotation(root);
        vm.SelectKeys([new(rotation, 1)]);
        Assert.Equal("", search.Text);
        Assert.Equal(4, list.ItemCount);
        Assert.Equal(rotation, vm.Channel);
        Assert.Equal(1, list.SelectedIndex);
        Assert.Equal(1, vm.PreviewTime);
        Assert.False(vm.Dirty);
    }

    [AvaloniaFact]
    public void DecodedImagesAreReusedAndMissingFilesLeaveTheSkeletonVisible()
    {
        var directory = Directory.CreateTempSubdirectory("nv-rig-preview-");
        try
        {
            var file = RigEditorFixture.Create(directory.FullName);
            var source = Assert.Single(file.Document.Resources);
            var token = TestContext.Current.CancellationToken;
            using var first = new RigInspectorPreviewModel(file, source, null, null, token);
            var texture = Assert.Single(first.Textures).Value;
            File.Delete(Path.Combine(directory.FullName, Assert.Single(file.Document.Assets).Path));
            Assert.Same(texture, Assert.Single(first.Textures).Value);
            using var missing = new RigInspectorPreviewModel(file, source, null, null, token);
            Assert.Empty(missing.Textures);
            Assert.True(missing.Skeleton);
            Assert.Contains(UiLanguage.Get("Missing"), missing.Warning);
            first.Dispose();
            Assert.Empty(first.Textures);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
