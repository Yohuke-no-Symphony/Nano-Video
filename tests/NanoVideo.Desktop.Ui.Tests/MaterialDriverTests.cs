using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialDriverTests
{
    [AvaloniaTheory]
    [InlineData("glow", 3)]
    [InlineData("light", 4)]
    [InlineData("art_ST", 4)]
    public async Task MaterialRowsEditAndPreviewAllDriverChannelsWithoutChangingTheSharedAsset(string key, int channels)
    {
        var root = Directory.CreateTempSubdirectory("nv-material-channels-");
        var shader = Guid.NewGuid();
        float[] original = [.. new[] { .25f, .5f, .125f, 1f }.Take(channels)];
        var shared = new MaterialAsset(Guid.NewGuid(), shader) { Values = new() { [key] = original } };
        var document = ProjectDocument.CreateDefault("Light") with
        {
            Scripts = [new(shader, "Shader", "Lamp", """
                float3 glow;
                // @color "Light"
                float4 light;
                float4 art_ST;
                float4 PSMain() : SV_Target
                {
                    return float4(glow, 0) + light + art_ST;
                }
                """, []) { Path = "Assets/Lamp.hlsl" }],
            Resources = [new(shared.Id, "Assets/Warm.nvmat", JsonSerializer.Serialize(shared))]
        };
        var project = ProjectCreationService.Create(root.FullName, document);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            await studio.ResourceCommandAsync("Apply", shared.Id);
            var id = editor.Selection.EffectId!.Value;
            window.ShowPanel(WorkbenchPanel.Properties);
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                foreach (var child in window.OwnedWindows)
                {
                    child.UpdateLayout();
                }
            }
            EffectInstance Current() => ProjectReferences.Effects(studio.Document.Sequence).Single(e => e.Id == id);
            DriverStackViewModel Result() => Assert.IsType<DriverStackViewModel>(
                Assert.Single(effects.GetVisualDescendants().OfType<DriverStackView>()).DataContext);
            Render();
            var add = Assert.Single(effects.GetVisualDescendants().OfType<Button>(),
                b => b.Name == "PropertyDrivers" && Equals(b.Tag, key));
            add.Command!.Execute(null);
            Render();
            var dialog = window.OwnedWindows.Single(w => w.GetVisualDescendants().Any(c => c.Name == "DriverApply"));
            var amount = dialog.GetVisualDescendants().OfType<DriverValueEditor>().Single(i => i.Name == "DriverAmount");
            var inputs = amount.GetVisualDescendants().OfType<TextBox>().ToArray();
            Assert.Equal(channels, inputs.Length);
            for (var i = 0; i < channels; i++)
            {
                inputs[i].Text = (.125 * (i + 1)).ToString("R");
            }
            dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DriverApply").Command!.Execute(null);
            Render();
            var driver = Assert.Single(Current().Drivers[key]);
            Assert.Equal(channels, driver.Value.Count);
            var expected = PropertyValue.From(original.Select((value, i) => value + (i + 1) * .125f).ToArray());
            Assert.Equal(PropertyValue.From(original).ToString(), Result().Manual);
            Assert.Equal(expected.ToString(), Result().Result);
            Assert.True(Result().CanBake);
            Assert.Empty(Current().Material!.Values);
            editor.Commit(s => TimelineProperties.ChangeEffect(s, id, e => e with
            {
                Material = e.Material! with { Values = new() { [key] = new float[channels] } }
            }));
            Render();
            Assert.Equal(driver.Value.ToString(), Result().Result);
            var reset = effects.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MaterialReset" && Equals(b.Tag, key));
            reset.Command!.Execute(null);
            Render();
            Assert.Equal(expected.ToString(), Result().Result);
            Result().Steps[0].Toggle.Execute(null);
            Render();
            Assert.Equal(PropertyValue.From(original).ToString(), Result().Result);
            Assert.Equal(original, JsonSerializer.Deserialize<MaterialAsset>(studio.Document.Resources.Single().Source)!.Values[key]);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
