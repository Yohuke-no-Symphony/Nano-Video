using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialInstanceCardTests
{
    [AvaloniaFact]
    public async Task LargeTrackBuildsFieldsOnDemandAndKeepsTheSelectedHost()
    {
        var asset = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var track = new Track(Guid.NewGuid(), "Group", TrackKind.Group)
        {
            Effects = Enumerable.Range(0, 32).Select(_ => Bound(EffectRole.MaterialEffect, asset)).ToArray()
        };
        await using var app = new McpStudioFixture(Project(asset, "gain", track));
        var studio = app.Studio;
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var original = studio.Document;
        var (editor, inspector) = Inspect(studio, new(track.Id));
        var effects = inspector.GetVisualDescendants().OfType<InspectorCard>().Where(c => c.Slot == "Effect").ToArray();
        var instances = Cards(inspector);
        Assert.Equal(track.Effects.Length, effects.Length);
        Assert.Equal(effects.Select(c => c.Id), instances.Select(c => c.EffectId));
        Assert.Empty(effects.Last().GetVisualDescendants().OfType<AssetReferencePicker>());
        Assert.Empty(instances.Last().GetVisualDescendants().OfType<MaterialParameterRow>());

        var middle = effects[effects.Length / 2];
        middle.BringIntoView();
        Render(studio);
        Assert.NotEmpty(middle.GetVisualDescendants().OfType<AssetReferencePicker>());
        Assert.Empty(effects.Last().GetVisualDescendants().OfType<AssetReferencePicker>());

        var target = effects.Last();
        editor.Select(new(track.Id, EffectId: target.Id));
        Render(studio);
        Assert.Same(target, inspector.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Id == target.Id));
        Button(target, "MaterialShowInstance").Command!.Execute(null);
        Render(studio);
        var field = Field(instances.Last());
        inspector.ScrollToHome();
        Render(studio);
        editor.Select(new(track.Id));
        Render(studio);
        Assert.Same(field, Field(Cards(inspector).Last()));
        Assert.Same(original, studio.Document);
    }

    [AvaloniaFact]
    public async Task MaterialCardsFollowComponentsAndParticleParametersStayIndependent()
    {
        const string MATERIAL_FIELD = "abcdef0123456789abcdef0123456789";
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var graph = VfxPresets.All.First();
        var input = TimelineEditorViewModel.Parameters(graph).First(p => p.Type == "Number").Id;
        var content = Bound(EffectRole.ContentMaterial, shared);
        var filter = Bound(EffectRole.MaterialEffect, shared) with { Parameters = new() { [MATERIAL_FIELD] = .75 } };
        var particles = Bound(EffectRole.VisualEffect, shared) with
        {
            GraphId = graph.Id, Parameters = new() { [input] = 17 },
            Curves = [new(input, [new(0, 17), new(1, 21)])]
        };
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Effects = [content, filter, particles]
        };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(Project(shared, MATERIAL_FIELD, track));
        var studio = app.Studio;
        var (editor, inspector) = Inspect(studio, new(track.Id, clip.Id));
        var source = studio.Document.Resources.Single().Source;
        EffectInstance Current(Guid id) => ProjectReferences.Effects(studio.Document.Sequence).Single(e => e.Id == id);
        MaterialInstanceCard Material(Guid id) => Cards(inspector).Single(card => card.EffectId == id);
        InspectorCard Component(Guid id) => inspector.GetVisualDescendants().OfType<InspectorCard>().Single(c => c.Id == id);
        AssetReferencePicker MaterialSlot(Guid id) => Component(id).GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(p => p.Picker.Name == "InspectorMaterial");
        var stack = Assert.IsType<StackPanel>(inspector.Content).Children;
        var owners = stack.OfType<InspectorCard>().Where(c => c.Slot == "Effect").ToArray();
        Assert.Equal(3, owners.Length);
        Assert.Equal(owners.Select(c => c.Id), Cards(inspector).Select(c => c.EffectId));
        Assert.True(stack.IndexOf(owners.Last()) < stack.IndexOf(Cards(inspector).First()));
        Assert.All(owners, c => Assert.Empty(c.GetVisualDescendants().OfType<MaterialParameterRow>()));
        Assert.Contains(Component(particles.Id).GetVisualDescendants().OfType<Button>(), b => b.Name == "BlackboardReset");
        Assert.DoesNotContain(Menu(Material(content.Id)), item => item.Name == "MaterialDuplicate");
        Assert.Contains(Menu(Material(filter.Id)), item => item.Name == "MaterialDuplicate");
        var materialField = Button(MaterialSlot(filter.Id), "AssetPreviewField");
        var shaderField = Button(Material(filter.Id), "AssetPreviewField");
        var gain = Field(Material(filter.Id));
        foreach (var width in new[] { 308d, 250d, 340d })
        {
            Component(filter.Id).Width = width;
            Material(filter.Id).Width = width;
            Render(studio);
            var start = gain.TranslatePoint(default, Material(filter.Id))!.Value.X;
            Assert.InRange(shaderField.TranslatePoint(default, Material(filter.Id))!.Value.X, start - 1, start + 1);
            Assert.InRange(materialField.TranslatePoint(default, Component(filter.Id))!.Value.X, start - 1, start + 1);
            var browse = Button(Material(filter.Id), "BrowseAsset");
            var key = Material(filter.Id).GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content is WorkbenchIcon { Kind: "Keyframe" });
            Assert.InRange(key.TranslatePoint(default, browse)!.Value.X, -1, 1);
        }
        Component(filter.Id).Width = Material(filter.Id).Width = double.NaN;
        var card = Material(particles.Id);
        Assert.Empty(card.GetVisualDescendants().OfType<MaterialRecoveryRow>());
        Assert.False(ActionItem(card, "MaterialFollowAll").IsEnabled);
        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Tint.hlsl");
        card.IsExpanded = false;
        Assert.Empty(card.GetVisualDescendants().OfType<MaterialCompositionView>());
        Assert.Empty(card.GetVisualDescendants().OfType<MaterialParameterRow>());
        Assert.True(Material(filter.Id).IsExpanded);
        Button(Component(particles.Id), "MaterialShowInstance").Command!.Execute(null);
        Render(studio);
        Assert.True(card.IsExpanded);
        var tool = studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Properties);
        Assert.Empty(inspector.GetVisualDescendants().OfType<MaterialCompositionView>());
        var composition = Assert.Single(tool.DockHost.GetVisualDescendants().OfType<MaterialCompositionView>());
        var previewTop = composition.TranslatePoint(default, tool.DockHost)!.Value.Y;
        inspector.ScrollToEnd();
        Render(studio);
        Assert.True(inspector.Offset.Y > 0);
        Assert.Equal(previewTop, composition.TranslatePoint(default, tool.DockHost)!.Value.Y);
        Submit(card, .5);
        Render(studio);
        Assert.Equal(.5, Current(particles.Id).Parameters[MATERIAL_FIELD]);
        Assert.Equal(.75, Current(filter.Id).Parameters[MATERIAL_FIELD]);
        Assert.Empty(Current(content.Id).Parameters);
        editor.RevealChannel(new(track, 0, 0, false, clip, particles, MATERIAL_FIELD));
        Assert.Single(editor.Rows, row => row.Effect?.Id == particles.Id && row.Property == MATERIAL_FIELD);
        Assert.Single(editor.Rows, row => row.Effect?.Id == particles.Id && row.Property == input);
        var follow = ActionItem(Material(particles.Id), "MaterialFollowAll");
        Assert.True(follow.IsEnabled);
        follow.Command!.Execute(null);
        Render(studio);
        var result = Current(particles.Id);
        Assert.Equal(17, Assert.Single(result.Parameters).Value);
        Assert.Equal(input, Assert.Single(result.Curves).Property);
        Assert.Equal(source, studio.Document.Resources.Single().Source);
        await History(studio, "Undo");
        Assert.Equal(.5, Current(particles.Id).Parameters[MATERIAL_FIELD]);
        await History(studio, "Redo");
        Assert.False(Current(particles.Id).Parameters.ContainsKey(MATERIAL_FIELD));
        await History(studio, "Undo");
        await History(studio, "Undo");
        Assert.False(Current(particles.Id).Parameters.ContainsKey(MATERIAL_FIELD));
        await History(studio, "Redo");
        Assert.Equal(.5, Current(particles.Id).Parameters[MATERIAL_FIELD]);
        Assert.Equal(source, studio.Document.Resources.Single().Source);
        var slot = MaterialSlot(content.Id);
        slot.Picker.SelectedIndex = 0;
        Render(studio);
        Assert.Null(Current(content.Id).Material);
        Assert.DoesNotContain(Cards(inspector), c => c.EffectId == content.Id);
        await History(studio, "Undo");
        Assert.Equal(shared.Id, Current(content.Id).Material!.MaterialId);
        Assert.Equal(3, Cards(inspector).Length);
        await History(studio, "Redo");
        Assert.Null(Current(content.Id).Material);
        Assert.Equal(2, Cards(inspector).Length);
        Assert.Equal(source, studio.Document.Resources.Single().Source);
    }

    [AvaloniaFact]
    public async Task ShaderPickerPreservesSharedSettingsAndAnimationAndReplaysTheFileAndInspector()
    {
        var asset = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Values = new() { ["gain"] = [.45f] }, RenderQueue = 660
        };
        var filter = Bound(EffectRole.MaterialEffect, asset) with
        {
            Parameters = new() { ["gain"] = .75 },
            Curves = [new("gain", [new(0, .5), new(1, .75)])]
        };
        var track = new Track(Guid.NewGuid(), "Group", TrackKind.Group)
        {
            Effects = [filter, Bound(EffectRole.MaterialEffect, asset)]
        };
        var project = Project(asset, "gain", track);
        var compatible = Guid.NewGuid();
        var changed = Guid.NewGuid();
        var graph = ShaderGraphs.Create("Surface");
        project = project with
        {
            Graphs = [graph],
            Scripts = [.. project.Scripts,
                new(compatible, "Shader", "Green", """
                    float gain;
                    float4 PSMain() : SV_Target { return float4(0, gain, 0, 1); }
                    """, []) { Path = "Assets/Green.hlsl" },
                new(changed, "Shader", "Offset", """
                    float2 gain;
                    float4 PSMain() : SV_Target { return float4(gain, 0, 1); }
                    """, []) { Path = "Assets/Offset.hlsl" }]
        };
        await using var app = new McpStudioFixture(project, trustFixture: true);
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var studio = app.Studio;
        var (_, inspector) = Inspect(studio, new(track.Id));
        var path = Path.Combine(studio.File!.DirectoryPath, project.Resources.Single().Path);
        MaterialInstanceCard Current() => Cards(inspector).Single(c => c.EffectId == filter.Id);
        AssetReferencePicker Picker(Control root) => root.GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(p => p.Picker.Name == "MaterialShader");
        void Check(Guid id)
        {
            Render(studio);
            var source = studio.Document.Resources.Single().Source;
            Assert.Equal(source, File.ReadAllText(path));
            var shared = JsonSerializer.Deserialize<MaterialAsset>(source)!;
            Assert.Equal(asset.Id, shared.Id);
            Assert.Equal(id, shared.ShaderId);
            Assert.Equal(.45f, Assert.Single(shared.Values["gain"]));
            Assert.Equal(660, shared.RenderQueue);
            Assert.Equal(2, Cards(inspector).Length);
            Assert.All(Cards(inspector), card =>
                Assert.Equal(id, Assert.IsType<AssetReferenceField>(Picker(card).Tag).AssetId));
            var effects = studio.Document.Sequence.Tracks.Single().Effects;
            Assert.All(effects, e => Assert.Equal(asset.Id, e.Material!.MaterialId));
            Assert.Equal(.75, effects[0].Parameters["gain"]);
            Assert.Equal("gain", Assert.Single(effects[0].Curves).Property);
            Assert.Empty(effects[1].Parameters);
            Assert.Equal(id != compatible && id != asset.ShaderId,
                Current().GetVisualDescendants().OfType<MaterialRecoveryRow>().Any());
        }

        ShaderSelectionWindow Open()
        {
            Button(Picker(Current()), "BrowseAsset").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Render(studio);
            return Assert.Single(studio.Window.OwnedWindows.OfType<ShaderSelectionWindow>());
        }
        Check(asset.ShaderId);
        var original = studio.Document;
        var cancel = Open();
        Assert.IsType<ShaderSelectionViewModel>(cancel.DataContext).Query = "offset";
        cancel.Close();
        Check(asset.ShaderId);
        Assert.Same(original, studio.Document);
        var dialog = Open();
        var options = Assert.IsType<ShaderSelectionViewModel>(dialog.DataContext);
        Assert.Contains(options.Matches, item => item.Id == graph.Id);
        Assert.False(options.CanChoose);
        options.Category = 2;
        Assert.Equal(graph.Id, Assert.Single(options.Matches).Id);
        Assert.Equal("ShaderGraph", options.Matches[0].Icon);
        options.Category = 1;
        Assert.DoesNotContain(options.Matches, item => item.Id == graph.Id);
        options.Query = "green";
        Assert.Equal(compatible, Assert.Single(options.Matches).Id);
        while (options.Busy)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(options.Compare);
        Assert.True(options.CanChoose, options.Error);
        Assert.True(Assert.Single(options.Parameters).Inherited);
        Button(dialog, "Confirm").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(compatible);
        await History(studio, "Undo");
        Check(asset.ShaderId);
        await History(studio, "Redo");
        Check(compatible);
        Picker(Current()).Picker.SelectedIndex = 2;
        Check(changed);
        await History(studio, "UndoProject");
        Check(compatible);
        await History(studio, "RedoProject");
        Check(changed);
        Picker(Current()).Picker.SelectedIndex = 0;
        Check(asset.ShaderId);
        ActionItem(Current(), "MaterialEditShared").Command!.Execute(null);
        Render(studio);
        Picker(inspector).Picker.SelectedIndex = 3;
        Render(studio);
        Assert.Equal(graph.Id, JsonSerializer.Deserialize<MaterialAsset>(File.ReadAllText(path))!.ShaderId);
        await History(studio, "Undo");
        Assert.Equal(asset.ShaderId, JsonSerializer.Deserialize<MaterialAsset>(File.ReadAllText(path))!.ShaderId);
        await History(studio, "Redo");
        Assert.Equal(graph.Id, JsonSerializer.Deserialize<MaterialAsset>(File.ReadAllText(path))!.ShaderId);
    }

    [AvaloniaFact]
    public async Task PinnedGroupMaterialTargetsItsOwnInstanceAndRetiredOrLockedMenusCannotMutateIt()
    {
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var first = Bound(EffectRole.MaterialEffect, shared);
        var second = Bound(EffectRole.MaterialEffect, shared);
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Effects = [first] };
        var other = new Track(Guid.NewGuid(), "Locked", TrackKind.Group) { Effects = [second], Locked = true };
        await using var app = new McpStudioFixture(Project(shared, "gain", group, other));
        var studio = app.Studio;
        var (editor, inspector) = Inspect(studio, new(group.Id));
        var stale = ActionItem(Assert.Single(Cards(inspector)), "MaterialDuplicate");
        Button(inspector, "InspectorPin").Command!.Execute(null);
        var pin = Assert.Single(studio.Window.Workbench.Inspectors);
        editor.Select(new(other.Id));
        Render(studio);
        var locked = Assert.Single(Cards(inspector));
        Assert.Equal(second.Id, locked.EffectId);
        locked.IsExpanded = false;
        locked.IsExpanded = true;
        Render(studio);
        Assert.False(Field(locked).IsEffectivelyEnabled);
        Assert.False(locked.GetVisualDescendants().OfType<AssetReferencePicker>()
            .Single(p => p.Picker.Name == "MaterialShader").IsEffectivelyEnabled);
        var duplicate = ActionItem(locked, "MaterialDuplicate");
        Assert.False(duplicate.IsEnabled);
        var before = studio.Document;
        duplicate.Command!.Execute(null);
        stale.Command!.Execute(null);
        Assert.Same(before, studio.Document);
        var pinned = Assert.Single(Cards(pin.Body));
        Assert.Equal(first.Id, pinned.EffectId);
        Submit(pinned, .25);
        Render(studio);
        Assert.Equal(.25, studio.Document.Sequence.Tracks.Single(t => t.Id == group.Id).Effects.Single().Parameters["gain"]);
        Assert.Empty(studio.Document.Sequence.Tracks.Single(t => t.Id == other.Id).Effects.Single().Parameters);
        Assert.Equal(other.Id, editor.Selection.TrackId);
        var updated = Assert.Single(Cards(pin.Body));
        Assert.Contains(Menu(updated), item => item.Name == "MaterialLocateAsset");
        ActionItem(updated, "MaterialEditShared").Command!.Execute(null);
        Render(studio);
        Assert.Empty(Cards(inspector));
        Assert.Contains(inspector.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "MaterialQueue");
        Assert.Equal(first.Id, Assert.Single(Cards(pin.Body)).EffectId);
    }

    private static EffectInstance Bound(EffectRole role, MaterialAsset asset) =>
        ComponentCatalog.Get(role).Create(Guid.NewGuid()) with { Material = new(asset.Id) };

    private static ProjectDocument Project(MaterialAsset asset, string field, params Track[] tracks) =>
        new("Materials", 320, 180, new(30))
        {
            Sequence = new() { Tracks = tracks },
            Scripts = [new(asset.ShaderId, "Shader", "Tint", $$"""
                float {{field}};
                float4 PSMain() : SV_Target { return float4({{field}}, 0, 0, 1); }
                """, []) { Path = "Assets/Tint.hlsl" }],
            Resources = [new(asset.Id, "Assets/Tint.nvmat", JsonSerializer.Serialize(asset))]
        };

    private static (TimelineEditorViewModel Editor, ScrollViewer Inspector) Inspect(StudioController studio,
        TimelineSelection selection)
    {
        var tools = studio.Window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
        var editor = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]).DataContext).Editor;
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        editor.Select(selection);
        Render(studio);
        return (editor, Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]));
    }

    private static void Render(StudioController studio)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var host in studio.Window.OwnedWindows.Prepend(studio.Window))
        {
            host.UpdateLayout();
        }
    }

    private static async Task History(StudioController studio, string name)
    {
        var command = studio.Window.Commands.Single(c => c.Id == name);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(command.Command).ExecuteAsync(null);
        Render(studio);
    }

    private static MaterialInstanceCard[] Cards(Control host) =>
        host.GetVisualDescendants().OfType<MaterialInstanceCard>().ToArray();

    private static Button Button(Control host, string name) =>
        host.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

    private static IEnumerable<MenuItem> Menu(MaterialInstanceCard card) =>
        Assert.IsType<MenuFlyout>(Button(card, "MaterialInstanceMenu").Flyout).Items.OfType<MenuItem>();

    private static MenuItem ActionItem(MaterialInstanceCard card, string name) => Menu(card).Single(item => item.Name == name);

    private static TextBox Field(MaterialInstanceCard card)
    {
        var row = Assert.Single(card.GetVisualDescendants().OfType<MaterialParameterRow>());
        return Assert.Single(row.Editor.GetVisualDescendants().OfType<TextBox>());
    }

    private static void Submit(MaterialInstanceCard card, double value)
    {
        var input = Field(card);
        Assert.True(input.IsEffectivelyEnabled);
        input.Text = value.ToString("R", CultureInfo.CurrentCulture);
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }
}
