using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

public sealed class MaterialTableTests
{
    private static MaterialAsset Shared() => new(Guid.NewGuid(), Guid.NewGuid())
    {
        Gradients = new() { ["palette"] = [0xFF00FF00, 0xFFFF0000] },
        Curves = new() { ["tone"] = [new(0, .25), new(1, .75)] },
        Samplers = new() { ["taps"] = "Point Repeat" }
    };

    [Fact]
    public void IndependentTableOverridesSurviveSharedChangesDuplicationAndSelectiveReset()
    {
        var shared = Shared();
        var changed = shared with
        {
            Gradients = new() { ["palette"] = [0xFF0000FF, 0xFFFFFFFF] },
            Curves = new() { ["tone"] = [new(0, 1), new(1, 0)] },
            Samplers = new() { ["taps"] = "Linear Mirror" }
        };
        var first = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(shared.Id), Curves = [new("gain", [new(0, .75)])],
            Drivers = new() { ["gain"] = [new(Guid.NewGuid(), DriverOperation.Add)] }
        };
        var second = MaterialEdits.Duplicate(first);
        ShaderProperty[] fields =
        [
            new("palette", "Texture2D", "Palette", "", "gradient", [], null, null),
            new("tone", "Texture2D", "Tone", "", "curve", [], null, null),
            new("taps", "SamplerState", "Taps", "", "", [], null, null)
        ];
        foreach (var field in fields)
        {
            first = MaterialEdits.Override(first, field, changed);
            Assert.True(MaterialEdits.HasOverride(first, field.Name));
        }
        Assert.True(MaterialEdits.HasOverride(first));
        var resolved = MaterialEdits.Resolve(shared, first);
        Assert.Equal(changed.Gradients["palette"], resolved.Gradients["palette"]);
        Assert.Equal(changed.Curves["tone"], resolved.Curves["tone"]);
        Assert.Equal("Linear Mirror", resolved.Samplers["taps"]);
        Assert.Equal(shared.Gradients["palette"], MaterialEdits.Resolve(shared, second).Gradients["palette"]);
        var copy = MaterialEdits.Duplicate(first);
        copy.Material!.Gradients!["palette"][0] = 0;
        copy.Material.Curves!["tone"][0] = new(0, .1);
        copy.Material.Samplers!["taps"] = "Point Clamp";
        Assert.Equal(0xFF0000FFu, first.Material!.Gradients!["palette"][0]);
        Assert.Equal(1, first.Material.Curves!["tone"][0].Value);
        Assert.Equal("Linear Mirror", first.Material.Samplers!["taps"]);
        var newer = shared with { Curves = new() { ["tone"] = [new(0, .4), new(1, .9)] } };
        var restored = MaterialEdits.FollowShared(first, "tone");
        Assert.Null(restored.Material!.Curves);
        Assert.Equal(.4, MaterialEdits.Resolve(newer, restored).Curves["tone"][0].Value);
        Assert.Equal(1, MaterialEdits.Resolve(newer, first).Curves["tone"][0].Value);
        Assert.True(MaterialEdits.HasOverride(restored, "palette"));
        Assert.True(MaterialEdits.HasOverride(restored, "taps"));
        var reset = MaterialEdits.FollowShared(restored);
        Assert.Null(reset.Material!.Gradients);
        Assert.Null(reset.Material.Curves);
        Assert.Null(reset.Material.Samplers);
        Assert.False(MaterialEdits.HasOverride(reset));
        Assert.Same(first.Curves, reset.Curves);
        Assert.Same(first.Drivers, reset.Drivers);
    }

    [Fact]
    public void RemovingOrRebindingAnObsoleteLookupLeavesItsNamesakeAnimationAlone()
    {
        var shared = Shared();
        var local = new MaterialInstance(shared.Id);
        local.SetCurve("old", new(0, .1), new(1, 1));
        local.SetGradient("old", 0xFF000000, 0xFFFFFFFF);
        local.SetSampler("old", "Linear Repeat");
        var initial = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = local, Curves = [new("old", [new(0, .25)])],
            Drivers = new() { ["old"] = [new(Guid.NewGuid(), DriverOperation.Add)] }
        };
        var saved = MaterialSetting.Saved(shared, initial).ToDictionary(entry => entry.Kind);
        Assert.Equal(4, saved.Count);
        var moved = saved[MaterialSettingKind.Curve].Change(initial, "tone");
        moved = saved[MaterialSettingKind.Gradient].Change(moved, "palette");
        moved = saved[MaterialSettingKind.Sampler].Change(moved, "taps");
        Assert.Equal(.1, moved.Material!.Curves!["tone"][0].Value);
        Assert.Equal(0xFF000000u, moved.Material.Gradients!["palette"][0]);
        Assert.Equal("Linear Repeat", moved.Material.Samplers!["taps"]);
        Assert.Same(initial.Curves, moved.Curves);
        Assert.Same(initial.Drivers, moved.Drivers);
        Assert.Contains("old", local.Curves!.Keys);
        var cleared = saved[MaterialSettingKind.Curve].Change(initial, null);
        cleared = saved[MaterialSettingKind.Gradient].Change(cleared, null);
        cleared = saved[MaterialSettingKind.Sampler].Change(cleared, null);
        Assert.Null(cleared.Material!.Curves);
        Assert.Null(cleared.Material.Gradients);
        Assert.Null(cleared.Material.Samplers);
        Assert.Equal(MaterialSettingKind.Value, Assert.Single(MaterialSetting.Saved(shared, cleared)).Kind);
    }

    [AvaloniaFact]
    public async Task InstanceEditorChangesOnlyItsOwnStopsKeysAndSamplerAndRestoresByFieldOrAsAGroup()
    {
        var root = Directory.CreateTempSubdirectory("nv-table-editor-");
        var shared = Shared();
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Tables", 96, 54, new(30))
        {
            Scripts = [new(shared.ShaderId, "Shader", "Table", """
                // @gradient "Palette"
                Texture2D<float4> palette;
                // @curve "Tone"
                Texture2D<float4> tone;
                SamplerState taps;
                float4 PSMain() : SV_Target
                {
                    float2 uv = float2(.5,.5);
                    return palette.Sample(taps, uv) * tone.Sample(taps, uv);
                }
                """, []) { Path = "Assets/Table.hlsl" }],
            Resources = [new(shared.Id, "Assets/Appearance.nvmat", JsonSerializer.Serialize(shared))]
        });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            await studio.ResourceCommandAsync("Apply", shared.Id);
            var id = editor.Selection.EffectId!.Value;
            window.ShowPanel(WorkbenchPanel.Properties);
            MaterialInstance Current() => ProjectReferences.Effects(studio.Document.Sequence).Single(e => e.Id == id).Material!;
            T Find<T>(string name, string? key = null) where T : Control
            {
                using var frame = window.CaptureRenderedFrame();
                return Assert.Single(effects.GetVisualDescendants().OfType<T>(), item => item.Name == name && Equals(item.Tag, key));
            }
            void Click(string name, string? key = null) => Find<Button>(name, key).Command!.Execute(null);
            MenuItem ActionItem(string name) => Assert.IsType<MenuFlyout>(Find<Button>("MaterialInstanceMenu").Flyout)
                .Items.OfType<MenuItem>().Single(item => item.Name == name);
            Task History(string name) => Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(item => item.Id == name).Command)
                .ExecuteAsync(null);
            ComboBox Sampler() => Find<Button>("MaterialReset", "taps").GetVisualAncestors().OfType<MaterialParameterRow>()
                .Single().GetVisualDescendants().OfType<ComboBox>().Single();
            static void Enter(TextBox input, string text)
            {
                input.Text = text;
                input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            }
            Assert.False(Find<InspectorSection>("MaterialTable", "palette").IsExpanded);
            Assert.False(Find<InspectorSection>("MaterialTable", "tone").IsExpanded);
            Assert.False(ActionItem("MaterialFollowAll").IsEnabled);
            Assert.Contains("Point Repeat", Assert.IsType<string>(Sampler().SelectedItem));
            Sampler().SelectedItem = "Linear Mirror";
            Assert.Equal("Linear Mirror", Current().Samplers!["taps"]);
            Click("MaterialTableAddPoint", "palette");
            Assert.Equal(3, Current().Gradients!["palette"].Length);
            var colors = Find<InspectorSection>("MaterialTable", "palette");
            Assert.True(colors.IsExpanded);
            var first = colors.GetVisualDescendants().OfType<TextBox>().First(item => item.Text == "#FF00FF00");
            Enter(first, "#FFFF00FF");
            Assert.Equal(0xFFFF00FFu, Current().Gradients!["palette"][0]);
            Click("MaterialTableAddPoint", "tone");
            Assert.Equal(.5, Current().Curves!["tone"][1].Time.TotalSeconds);
            var curve = Find<InspectorSection>("MaterialTable", "tone");
            Assert.True(curve.IsExpanded);
            var value = curve.GetVisualDescendants().OfType<VectorEditor>().ElementAt(1).Children.OfType<TextBox>().Last();
            Enter(value, .9.ToString("R"));
            Assert.Equal(.9, Current().Curves!["tone"][1].Value);
            ActionItem("MaterialDuplicate").Command!.Execute(null);
            var duplicate = Assert.Single(ProjectReferences.Effects(studio.Document.Sequence), e => e.Id != id).Material!;
            Assert.Equal(.9, duplicate.Curves!["tone"][1].Value);
            Assert.NotSame(duplicate.Curves["tone"], Current().Curves!["tone"]);
            Assert.NotSame(duplicate.Gradients!["palette"], Current().Gradients!["palette"]);
            Assert.NotSame(duplicate.Samplers, Current().Samplers);
            await History("Undo");
            Assert.Single(ProjectReferences.Effects(studio.Document.Sequence));
            await History("Redo");
            Assert.Equal(.9, Assert.Single(ProjectReferences.Effects(studio.Document.Sequence),
                e => e.Id != id).Material!.Curves!["tone"][1].Value);
            await History("Undo");
            Click("MaterialReset", "tone");
            Assert.Null(Current().Curves);
            Assert.NotNull(Current().Gradients);
            Assert.NotNull(Current().Samplers);
            await History("Undo");
            Assert.Equal(.9, Current().Curves!["tone"][1].Value);
            await History("Redo");
            Assert.Null(Current().Curves);
            await History("Undo");
            Assert.Equal(.9, Current().Curves!["tone"][1].Value);
            ActionItem("MaterialFollowAll").Command!.Execute(null);
            Assert.Null(Current().Curves);
            Assert.Null(Current().Gradients);
            Assert.Null(Current().Samplers);
            Assert.Equal(0, Sampler().SelectedIndex);
            Assert.False(ActionItem("MaterialFollowAll").IsEnabled);
            var old = new MaterialInstance(shared.Id);
            old.SetCurve("oldTone", new(0, .2), new(1, .8));
            old.SetGradient("oldPalette", 0xFF123456, 0xFF654321);
            old.SetSampler("oldTaps", "Point Clamp");
            editor.Commit(sequence => TimelineProperties.ChangeEffect(sequence, id, effect => effect with { Material = old }));
            Click("MaterialRebind", "oldTone");
            Click("MaterialRebind", "oldPalette");
            Click("MaterialRebind", "oldTaps");
            Assert.Equal(.2, Current().Curves!["tone"][0].Value);
            Assert.Equal(0xFF123456u, Current().Gradients!["palette"][0]);
            Assert.Equal("Point Clamp", Sampler().SelectedItem);
            Sampler().SelectedIndex = 0;
            Assert.Null(Current().Samplers);
            Assert.NotNull(Current().Gradients);
            Assert.NotNull(Current().Curves);
            ActionItem("MaterialFollowAll").Command!.Execute(null);
            Assert.Equal(project.Document.Resources.Single().Source, studio.Document.Resources.Single().Source);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
