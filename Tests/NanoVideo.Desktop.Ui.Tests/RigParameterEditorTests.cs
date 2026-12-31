using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigParameterEditorTests
{
    [AvaloniaFact]
    public async Task SwitchingAnInstanceBindingAndResettingItNeverEditsTheSharedController()
    {
        var root = Directory.CreateTempSubdirectory("nv-rig-input-");
        try
        {
            var file = RigEditorFixture.Create(root.FullName);
            var model = file.Document.Resources.Single(r => r.Extension == ".nvrig");
            var motion = new RigAnimation(Guid.NewGuid(), model.Id, 2, []);
            var state = new RigState(Guid.NewGuid(), "Base", motion.Id);
            var parameter = new RigParameter(Guid.NewGuid(), "Strength", RigParameterKind.Float, .4);
            var controller = new RigAnimator(Guid.NewGuid(), model.Id, 2, [new(Guid.NewGuid(), "Body", state.Id, [state], [])])
            {
                Parameters = [parameter]
            };
            var variable = new TimelineVariable(Guid.NewGuid(), "Power", BlackboardKind.Number, new() { Value = .5 });
            var document = file.Document with
            {
                Resources = [.. file.Document.Resources, new(motion.Id, "Assets/Bow.nvanim", RigResources.Write(motion)),
                    new(controller.Id, "Assets/Play.nvcontroller", RigResources.Write(controller))],
                Sequence = file.Document.Sequence with { Blackboard = new() { Variables = [variable] } }
            };
            await using var app = new McpStudioFixture(existing: ProjectStore.Persist(file with { Document = document }));
            var studio = app.Studio;
            await studio.ResourceCommandAsync("InsertRig", model.Id);
            await studio.ResourceCommandAsync("Apply", controller.Id);
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            RigParameterBinding[] Bindings() => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips)
                .Single(c => c.Kind == ClipKind.Rig).Rig!.Parameters;
            RigParameterEditor View()
            {
                Dispatcher.UIThread.RunJobs();
                studio.Window.UpdateLayout();
                return Assert.Single(studio.Window.GetVisualDescendants().OfType<RigParameterEditor>());
            }
            void Select(RigParameterSource source) =>
                View().FindControl<ComboBox>("RigParameterMode")!.SelectedIndex = (int)source + 1;
            Assert.Empty(Bindings());
            Select(RigParameterSource.Constant);
            Assert.Equal(.4, Assert.Single(Bindings()).Value);
            View().FindControl<ScalarEditor>("RigInputValue")!.Value = .75;
            Assert.Equal(.75, Assert.Single(Bindings()).Value);
            Select(RigParameterSource.Curve);
            var actions = Assert.Single(View().GetVisualDescendants().OfType<ListActions>());
            actions.AddCommand!.Execute(null);
            Assert.Equal(.75, Assert.Single(Assert.Single(Bindings()).Keys).Value);
            Select(RigParameterSource.Blackboard);
            Assert.Equal(variable.Id, Assert.Single(Bindings()).SourceId);
            View().FindControl<Button>("RigParameterReset")!.Command!.Execute(null);
            Assert.Empty(Bindings());
            Assert.Equal(.4, RigResources.Get<RigAnimator>(studio.Document, controller.Id).Parameters.Single().DefaultValue);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void MissingSourcesCanBeRepairedAndDiscreteCurveKeysRejectInvalidValues()
    {
        var component = Guid.NewGuid();
        var key = new RigParameter(Guid.NewGuid(), "Hit", RigParameterKind.Trigger);
        RigParameterBinding? binding = new(key.Id, RigParameterSource.Component)
        {
            SourceId = Guid.NewGuid(), Output = "old"
        };
        var now = .75;
        var model = new RigParameterEditorViewModel(key, binding, [],
            [new("Source · Word", 1, ControllerId: component, Output: "word")], () => now, value => binding = value);
        Assert.True(model.HasDiagnostic);
        model.TargetIndex = 0;
        Assert.False(model.HasDiagnostic);
        Assert.Equal(component, binding!.SourceId);
        Assert.Equal("word", binding.Output);
        model.ModeIndex = (int)RigParameterSource.Blackboard + 1;
        Assert.True(model.HasDiagnostic);
        Assert.Equal(RigParameterSource.Component, binding.Source);
        model.ModeIndex = (int)RigParameterSource.Curve + 1;
        model.InsertKey.Execute(null);
        model.KeyValue = 1;
        model.KeyValue = .2;
        Assert.Equal(1, model.KeyValue);
        Assert.False(model.CanAdd);
        Assert.False(model.Interpolated);
        now = .25;
        model.InsertKey.Execute(null);
        Assert.Equal([.25, .75], binding!.Keys.Select(k => k.Time));
        model.KeyTime = .75;
        Assert.Equal(.25, model.KeyTime);
        model.DeleteKey.Execute(null);
        Assert.Equal(.75, Assert.Single(binding!.Keys).Time.TotalSeconds);
        model.Reset.Execute(null);
        Assert.Null(binding);
    }
}
