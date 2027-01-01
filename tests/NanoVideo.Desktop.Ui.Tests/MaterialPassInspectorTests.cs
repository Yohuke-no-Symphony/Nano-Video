using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialPassInspectorTests
{
    [AvaloniaFact]
    public async Task PassShowsOnlyItsOwnInputsAndDisconnectingRestoresTheSavedTexture()
    {
        var root = Directory.CreateTempSubdirectory("nv-pass-inspector-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var shader = Guid.NewGuid();
        var next = Guid.NewGuid();
        var retired = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), shader)
        {
            Passes = [new(shader), new(next) { Inputs = new() { ["detail"] = 0, ["retired"] = 0 } }],
            Textures = new() { ["detail"] = retired }
        };
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Stages", 64, 64, new(30))
        {
            Scripts =
            [
                new(shader, "Shader", "Solid", "float4 PSMain() : SV_Target { return float4(1,0,0,1); }", [])
                {
                    Path = "Assets/Solid.hlsl"
                },
                new(next, "Shader", "Final", """
                    Texture2D<float4> detail;
                    float4 PSMain(float4 pos : SV_Position) : SV_Target
                    {
                        return detail.Load(int3(pos.xy, 0));
                    }
                    """, []) { Path = "Assets/Final.hlsl" }
            ],
            Resources = [new(asset.Id, "Assets/Tint.nvmat", JsonSerializer.Serialize(asset))]
        });
        try
        {
            studio.Attach(project);
            window.Show();
            await studio.ResourceCommandAsync("Open", asset.Id);
            var panel = Assert.IsAssignableFrom<Control>(window.Workbench.Tools
                .Single(t => t.Panel == WorkbenchPanel.Properties).Body.Content);
            T[] Find<T>() where T : Control
            {
                using var render = window.CaptureRenderedFrame();
                return panel.GetVisualDescendants().OfType<T>().ToArray();
            }
            MaterialAsset Current() => JsonSerializer.Deserialize<MaterialAsset>(studio.Document.Resources.Single().Source)!;
            ComboBox Input() => Assert.Single(Find<ComboBox>(), box => box.Items.Contains(UiLanguage.Get("MaterialOriginal")));
            Assert.Equal(2, Input().SelectedIndex);
            Assert.DoesNotContain(Find<Button>(), b => b.Name == "MaterialReset" && Equals(b.Tag, "detail"));
            var clear = Assert.Single(Find<Button>(), b => b.Name == "MaterialPassRemoveInput");
            Assert.Equal("retired", clear.Tag);
            clear.Command!.Execute(null);
            Assert.Equal("detail", Assert.Single(Current().Passes[1].Inputs).Key);
            Input().SelectedIndex = 0;
            Assert.Empty(Current().Passes[1].Inputs);
            Assert.Equal(retired, Current().Textures["detail"]);
            Assert.Contains(Find<Button>(), b => b.Name == "MaterialReset" && Equals(b.Tag, "detail"));
            Assert.Equal(0, Input().SelectedIndex);
            Task History(string name) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
                window.Commands.Single(c => c.Id == name).Command).ExecuteAsync(null);
            AssetReferencePicker Stage(int index) => Find<AssetReferencePicker>()
                .Where(p => p.Picker.Name == "MaterialPassShader").ElementAt(index);
            Stage(0).Picker.SelectedIndex = 0;
            Assert.Equal(Guid.Empty, Current().Passes[0].ShaderId);
            Assert.True(Assert.IsType<AssetReferenceField>(Stage(0).Tag).IsInherited);
            await History("Undo");
            Assert.Equal(shader, Current().Passes[0].ShaderId);
            await History("Redo");
            Assert.Equal(Guid.Empty, Current().Passes[0].ShaderId);
            Assert.Equal(next, Current().Passes[1].ShaderId);
            Assert.Equal(retired, Current().Textures["detail"]);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
