using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class LayerEffectExample
{
    internal static LayerEffectEditorViewModel Create(ProjectFile file, bool extract)
    {
        var document = file.Document;
        var stars = document.Sequence.Tracks.SelectMany(track => track.Clips).Single(clip => clip.Components.Length > 0);
        var compiled = ProjectScripts.Compile(document.Scripts);
        Assert.True(compiled.Success, compiled.Message);
        var schema = Assert.Single(compiled.Components.Values);
        var controller = Assert.Single(document.Sequence.Controllers);
        var music = new DriverSource($"{controller.Name} · {UiLanguage.Get("MusicRms")}", 1, null,
            controller.Id, nameof(MusicOutput.Rms), true);
        var model = new LayerEffectEditorViewModel(file, "星光呼吸", [schema], [music], extract ? stars : null, 3, true);
        if (!extract)
        {
            Assert.True(model.CanSave, model.Status);
            Assert.Null(model.Plan!.Asset.Definition);
            model.ImageIndex = Array.FindIndex(document.Assets.Where(item => item.Kind == AssetKind.Image).ToArray(),
                item => item.Id == stars.AssetId) + 1;
            model.AddConnection();
            var connection = Assert.Single(model.Connections);
            connection.MusicIndex = 1;
            connection.InputIndex = Array.FindIndex(schema.InspectorInputs.Where(input => input.IsNumericInput).ToArray(),
                port => port.Id == "energy");
            connection.InputMax = .029m;
            connection.Attack = 24;
            connection.Release = 350;
            foreach (var step in model.Steps)
            {
                step.Included = true;
            }
            var gain = model.Plan!.Asset.Definition!.Ports.Single(port => port.Target.Property == "gain");
            model.Values.Single(field => field.Id == gain.Id).X = .38m;
        }
        Assert.True(model.CanSave, model.Status);
        return model;
    }
}
