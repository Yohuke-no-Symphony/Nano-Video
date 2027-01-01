using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialRecoveryTests
{
    [Fact]
    public void TextureSamplerAndTablesAreDistinctEvenWhenANameIsReused()
    {
        var texture = Guid.NewGuid();
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["mask"] = texture },
            Samplers = new() { ["filter"] = "Linear Mirror" },
            Curves = new() { ["mask"] = [new(0, .2), new(1, .7)] },
            Gradients = new() { ["palette"] = [0xFF00FF00, 0xFFFF0000] }
        };
        var entries = MaterialSetting.Saved(shared, null);
        var slot = Assert.Single(entries, s => s.Kind == MaterialSettingKind.Texture);
        var curve = new ShaderProperty("mask", "Texture2D", "", "", "curve", [], null, null);
        Assert.False(slot.Matches(curve));
        Assert.True(slot.Matches(curve with { Widget = "texture" }));
        var changed = slot.Change(shared, "grain");
        Assert.Equal(texture, changed.Textures["grain"]);
        Assert.DoesNotContain("mask", changed.Textures.Keys);
        Assert.Same(shared.Curves, changed.Curves);
        Assert.Equal(texture, shared.Textures["mask"]);
        var sampler = Assert.Single(entries, s => s.Kind == MaterialSettingKind.Sampler);
        var gradient = Assert.Single(entries, s => s.Kind == MaterialSettingKind.Gradient);
        Assert.False(gradient.Matches(curve));
        Assert.Equal("Linear Mirror", sampler.Change(changed, "smooth").Samplers["smooth"]);
        Assert.Empty(gradient.Change(changed, null).Gradients);
        Assert.Single(shared.Gradients);
        var instance = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(shared.Id) { Textures = new(shared.Textures) }
        };
        Assert.Equal(texture, slot.Change(instance, "newSlot").Material!.Textures["newSlot"]);
        Assert.Empty(slot.Change(instance, null).Material!.Textures);
        Assert.Equal(texture, instance.Material.Textures["mask"]);
    }

    [Fact]
    public void RebindingMovesAnimationBakeAndDriversTogetherAndProtectsExternalReaders()
    {
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(shared.Id) { Values = new() { ["old"] = [.1f] } },
            Parameters = new() { ["old"] = .3 },
            Curves = [new("old", [new(0, .25), new(1, .55)])],
            Drivers = new() { ["old"] = [new(Guid.NewGuid(), DriverOperation.Add) { Value = .1 }] },
            Bakes = new() { ["old"] = [new(new(0, 1), [new("old", [new(0, .5), new(1, .8)])])] }
        };
        var entry = Assert.Single(MaterialSetting.Saved(shared, effect));
        var changed = entry.Change(effect, "gain");
        Assert.Equal(.3, changed.Parameters["gain"]);
        Assert.Equal([.1f], changed.Material!.Values["gain"]);
        Assert.Equal("gain", Assert.Single(changed.Curves).Property);
        Assert.Equal("gain", Assert.Single(Assert.Single(changed.Bakes["gain"]).Channels).Property);
        Assert.Same(effect.Drivers["old"], changed.Drivers["gain"]);
        Assert.Single(effect.Bakes["old"]);
        Assert.Empty(MaterialSetting.Saved(shared, entry.Change(effect, null)));
        var track = new Track(Guid.NewGuid(), "Owner", TrackKind.Standard) { Effects = [effect] };
        var document = new ProjectDocument("Scene", 64, 64, new(30)) { Sequence = new() { Tracks = [track] } };
        Assert.False(entry.Referenced(document, effect.Id));
        var source = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace) { Source = new(effect.Id, "old") };
        track = track with { Drivers = new() { ["Opacity"] = [source] } };
        Assert.True(entry.Referenced(document with { Sequence = new() { Tracks = [track] } }, effect.Id));
    }

    [AvaloniaFact]
    public async Task SharedAndInstanceRecoveryUseTheReflectedShapeKeepOtherValuesAndSupportUndo()
    {
        var root = Directory.CreateTempSubdirectory("nv-material-recover-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        var studio = new StudioController(window, host);
        var asset = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Values = new() { ["gain"] = [.7f], ["taken"] = [.9f] },
            Textures = new() { ["oldMask"] = Guid.NewGuid() },
            RenderQueue = 750
        };
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Recovery", 64, 64, new(30))
        {
            Scripts = [new(asset.ShaderId, "Shader", "Grade", """
                // @vector "Gain" default=(0.25,0.5)
                float2 gain;
                float amount;
                float taken;
                float4 PSMain() : SV_Target { return float4(gain, amount, taken); }
                """, []) { Path = "Assets/Grade.hlsl" }],
            Resources = [new(asset.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(asset))]
        });
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            var shared = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            await studio.ResourceCommandAsync("Apply", asset.Id);
            var effectId = editor.Selection.EffectId!.Value;
            editor.Commit(sequence => TimelineProperties.ChangeEffect(sequence, effectId, effect => effect with
            {
                Parameters = new() { ["gain"] = .35, ["taken"] = .45 },
                Curves = [new("gain", [new(0, .2), new(1, .4)])]
            }));
            EffectInstance Instance() => ProjectReferences.Effects(studio.Document.Sequence).Single(e => e.Id == effectId);
            MaterialAsset Shared() => JsonSerializer.Deserialize<MaterialAsset>(studio.Document.Resources.Single().Source)!;
            T Find<T>(Control owner, string name, string key) where T : Control
            {
                using var frame = window.CaptureRenderedFrame();
                return Assert.Single(owner.GetVisualDescendants().OfType<T>(), c => c.Name == name && Equals(c.Tag, key));
            }
            Task Command(string command) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
                window.Commands.Single(item => item.Id == command).Command).ExecuteAsync(null);

            window.ShowPanel(WorkbenchPanel.Properties);
            var options = Find<ComboBox>(effects, "MaterialRebindTarget", "gain");
            Assert.Equal("amount", Assert.Single(options.Items));
            var old = Find<Button>(effects, "MaterialReset", "gain").GetVisualAncestors().OfType<MaterialParameterRow>().Single();
            Assert.False(old.IsEnabled);
            Assert.Single(old.GetVisualDescendants().OfType<VectorEditor>());
            Find<Button>(effects, "MaterialRebind", "gain").Command!.Execute(null);
            Assert.Equal(.35, Instance().Parameters["amount"]);
            Assert.Equal(.45, Instance().Parameters["taken"]);
            Assert.Equal("amount", Assert.Single(Instance().Curves).Property);
            Assert.Equal([.7f], Shared().Values["gain"]);
            await Command("Undo");
            Assert.Equal("gain", Assert.Single(Instance().Curves).Property);
            await Command("Redo");
            Assert.Equal("amount", Assert.Single(Instance().Curves).Property);

            await studio.ResourceCommandAsync("Open", asset.Id);
            Assert.Equal("amount", Assert.Single(Find<ComboBox>(shared, "MaterialRebindTarget", "gain").Items));
            Find<Button>(shared, "MaterialRebind", "gain").Command!.Execute(null);
            Assert.Equal([.7f], Shared().Values["amount"]);
            Assert.Equal([.9f], Shared().Values["taken"]);
            Assert.DoesNotContain("gain", Shared().Values.Keys);
            Assert.Equal(750, Shared().RenderQueue);
            Find<Button>(shared, "MaterialRemoveSaved", "oldMask").Command!.Execute(null);
            Assert.Empty(Shared().Textures);
            await Command("Undo");
            Assert.Equal(asset.Textures["oldMask"], Shared().Textures["oldMask"]);
            Assert.Equal(.35, Instance().Parameters["amount"]);
        }
        finally
        {
            studio.Attach(project);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
}
