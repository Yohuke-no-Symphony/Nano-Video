using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TransitionLocalizationTests
{
    [AvaloniaFact]
    public void OnlyBuiltInTransitionLabelsFollowLanguageChanges()
    {
        var language = UiLanguage.Current;
        var preset = TransitionPresets.All[0];
        var copy = preset with { Id = Guid.NewGuid() };
        var project = ProjectDocument.CreateDefault("转场") with { Graphs = [copy] };
        var tree = new AssetTreeViewModel();
        var editor = new PlaybackViewModel().Editor;
        editor.Show(project);
        var port = Assert.Single(TimelineEditorViewModel.Parameters(preset));
        var effect = editor.EffectLabel(new(Guid.NewGuid(), preset.Id));
        var parameter = TimelineEditorViewModel.ParameterLabel(preset, port);
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                tree.SetContext(project, null);
                var row = Assert.Single(tree.Visible, item => item.PresetId == preset.Id);
                Assert.Equal(pack.Strings["TransitionDissolve"], row.Name);
                Assert.Equal(pack.Strings["TransitionBasic"], row.Details);
                Assert.Equal(row.Name, effect.ToString());
                Assert.Equal(pack.Strings["SequenceEasing"], parameter.ToString());
                var localized = TransitionPresets.Localize(preset);
                var shader = Assert.Single(localized.Graph.Nodes, node => node.Kind == "Shader");
                Assert.Equal(row.Name, shader.Label);
                Assert.Equal(pack.Strings["PortMotion"], Assert.Single(shader.Ports, p => p.Id == "motion").Name);
                Assert.Equal(port.Id, Assert.Single(TimelineEditorViewModel.Parameters(localized)).Id);
                Assert.Equal("交叉溶解", Assert.Single(tree.Visible, item => item.Id == copy.Id).Name);
                Assert.Equal("交叉溶解", editor.EffectTitle(new(Guid.NewGuid(), copy.Id)));
                Assert.Equal("缓动指数", TimelineEditorViewModel.ParameterLabel(copy, port).ToString());
            }
        }
        finally
        {
            UiLanguage.Use(language);
        }
    }
}
