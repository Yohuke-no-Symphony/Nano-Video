using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigParameterEditorTests
{
    [AvaloniaFact]
    public void AmbiguousSourcesKeepTheOriginalBindingUntilACompatibleTargetIsChosen()
    {
        var parameter = new RigParameter(Guid.NewGuid(), "Gate", RigParameterKind.Bool);
        var original = new RigParameterBinding(parameter.Id, RigParameterSource.Constant, 1);
        DriverSource[] board =
        [
            new("Weight", 1, ControllerId: Guid.NewGuid()) { ScalarDefault = .5 },
            new("Flag", 1, ControllerId: Guid.NewGuid()) { ScalarDefault = 0 }
        ];
        DriverSource[] outputs =
        [
            new("A", 1, ControllerId: Guid.NewGuid(), Output: "a"),
            new("B", 1, ControllerId: Guid.NewGuid(), Output: "b")
        ];
        List<RigParameterBinding?> changes = [];
        var model = new RigParameterEditorViewModel(parameter, original, () => board, () => outputs, () => 0, changes.Add);
        var editor = new RigParameterEditor { DataContext = model };
        var window = new Window { Content = editor, Width = 400, Height = 360 };
        try
        {
            window.Show();
            ComboBox Field(string name)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return Assert.Single(editor.GetVisualDescendants().OfType<ComboBox>(),
                    field => field.Name == name && field.IsEffectivelyVisible);
            }
            Field("RigParameterMode").SelectedIndex = (int)RigParameterSource.Blackboard + 1;
            Assert.Equal(-1, Field("RigParameterSource").SelectedIndex);
            Assert.True(model.Expanded);
            Assert.Equal(UiLanguage.Get("RigInput.SelectSource"), model.Diagnostic);
            Field("RigParameterSource").SelectedIndex = 0;
            Assert.Contains(UiLanguage.Get("Animator.Parameter.Bool"), model.Diagnostic);
            Assert.Same(original, model.Binding);
            model.Reset.Execute(null);
            Assert.Equal((int)RigParameterSource.Constant + 1, Field("RigParameterMode").SelectedIndex);
            Assert.Empty(changes);
            Field("RigParameterMode").SelectedIndex = (int)RigParameterSource.Blackboard + 1;
            Field("RigParameterSource").SelectedIndex = 1;
            Assert.Equal(board[1].ControllerId, Assert.Single(changes)!.SourceId);
            Assert.Equal(RigParameterSource.Blackboard, model.Binding!.Source);
            Assert.False(model.HasDiagnostic);
            Field("RigParameterMode").SelectedIndex = (int)RigParameterSource.Component + 1;
            Assert.Equal(-1, Field("RigParameterSource").SelectedIndex);
            Assert.Single(changes);
            Field("RigParameterMode").SelectedIndex = (int)RigParameterSource.Blackboard + 1;
            Assert.Equal(1, Field("RigParameterSource").SelectedIndex);
            Assert.Single(changes);
            Field("RigParameterMode").SelectedIndex = (int)RigParameterSource.Component + 1;
            Field("RigParameterSource").SelectedIndex = 1;
            Assert.Equal(2, changes.Count);
            Assert.Equal(RigParameterSource.Component, model.Binding!.Source);
            Assert.Equal(outputs[1].ControllerId, model.Binding.SourceId);
            Assert.Equal("b", model.Binding.Output);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InvalidBlackboardDefaultNeitherCreatesANewBindingNorDropsAnExistingOne()
    {
        var parameter = new RigParameter(Guid.NewGuid(), "Index", RigParameterKind.Int);
        var id = Guid.NewGuid();
        DriverSource[] board = [new("Mix", 1, ControllerId: id) { ScalarDefault = 1.5 }];
        var model = new RigParameterEditorViewModel(parameter, null, () => board, () => [], () => 0, _ => Assert.Fail());
        model.ModeIndex = (int)RigParameterSource.Blackboard + 1;
        Assert.True(model.HasDiagnostic);
        Assert.Null(model.Binding);
        var input = new RigParameterBinding(parameter.Id, RigParameterSource.Blackboard) { SourceId = id };
        var existing = new RigParameterEditorViewModel(parameter, input, () => board, () => [], () => 0, _ => Assert.Fail());
        Assert.Contains(UiLanguage.Get("Animator.Parameter.Int"), existing.Diagnostic);
        Assert.Same(input, existing.Binding);
        board[0] = board[0] with { ScalarDefault = 1 };
        Assert.False(existing.HasDiagnostic);
    }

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
            T Field<T>(string name) where T : Control => Assert.Single(View().GetVisualDescendants()
                .OfType<T>(), field => field.Name == name && field.IsEffectivelyVisible);
            void Select(RigParameterSource source) =>
                Field<ComboBox>("RigParameterMode").SelectedIndex = (int)source + 1;
            Assert.Empty(Bindings());
            var scalar = Field<ScalarEditor>("RigInputValue");
            Assert.True(scalar.IsEffectivelyEnabled);
            Assert.Empty(View().GetVisualDescendants().OfType<InspectorSection>());
            var drag = scalar.Drag;
            drag.Started!();
            drag.Preview!(.6);
            drag.Canceled!();
            Assert.Empty(Bindings());
            Assert.Equal(0, Field<ComboBox>("RigParameterMode").SelectedIndex);
            Field<ScalarEditor>("RigInputValue").SetCurrentValue(ScalarEditor.ValueProperty, .85);
            Assert.Equal(RigParameterSource.Constant, Assert.Single(Bindings()).Source);
            Assert.Equal(.85, Assert.Single(Bindings()).Value);
            View().FindControl<Button>("RigParameterReset")!.Command!.Execute(null);
            Assert.Empty(Bindings());
            Select(RigParameterSource.Constant);
            Assert.Equal(.4, Assert.Single(Bindings()).Value);
            Field<ScalarEditor>("RigInputValue").SetCurrentValue(ScalarEditor.ValueProperty, .75);
            Assert.Equal(.75, Assert.Single(Bindings()).Value);
            Select(RigParameterSource.Curve);
            var section = Field<InspectorSection>("RigParameterSection");
            Assert.False(section.IsExpanded);
            Assert.Contains(UiLanguage.Get("RigInput.Curve"), section.Summary);
            Assert.Empty(View().GetVisualDescendants().OfType<ListActions>());
            section.IsExpanded = true;
            var actions = Assert.Single(View().GetVisualDescendants().OfType<ListActions>());
            actions.AddCommand!.Execute(null);
            Assert.Equal(.75, Assert.Single(Assert.Single(Bindings()).Keys).Value);
            Assert.True(Field<InspectorSection>("RigParameterSection").IsExpanded);
            Assert.Equal(studio.Document.FrameRate, Field<TimeEditor>("RigInputTime").FrameRate);
            drag = Field<ScalarEditor>("RigInputKey").Drag;
            drag.Started!();
            drag.Preview!(.5);
            drag.Preview!(.25);
            Assert.Equal(.75, Assert.Single(Assert.Single(Bindings()).Keys).Value);
            drag.Completed!(.25);
            Assert.Equal(.25, Assert.Single(Assert.Single(Bindings()).Keys).Value);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Equal(.75, Assert.Single(Assert.Single(Bindings()).Keys).Value);
            Select(RigParameterSource.Blackboard);
            Assert.Equal(variable.Id, Assert.Single(Bindings()).SourceId);
            section = Field<InspectorSection>("RigParameterSection");
            Assert.Contains(variable.Name, section.Summary);
            Assert.True(section.IsExpanded);
            var group = Assert.Single(studio.Window.GetVisualDescendants().OfType<InspectorSection>(),
                item => item.Name == "RigParameters");
            group.IsExpanded = false;
            Assert.Empty(group.GetVisualDescendants().OfType<RigParameterEditor>());
            group.IsExpanded = true;
            Assert.True(Field<InspectorSection>("RigParameterSection").IsExpanded);
            Assert.Equal(0, Field<ComboBox>("RigParameterSource").SelectedIndex);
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
    public void CollapsedInputsDescribeTheSourceAndKeepDiagnosticsWithoutCreatingDetails()
    {
        var component = Guid.NewGuid();
        var path = "Track / An unusually long layer name · Controller / Intensity";
        var parameter = new RigParameter(Guid.NewGuid(), "Strength", RigParameterKind.Float);
        var missing = new RigParameter(Guid.NewGuid(), "Other", RigParameterKind.Float);
        var source = new RigParameterBinding(parameter.Id, RigParameterSource.Component)
        {
            SourceId = component, Output = "amount"
        };
        DriverSource[] Outputs() => [new(path, 1, ControllerId: component, Output: "amount")];
        var model = new RigParameterEditorViewModel(parameter, source, () => [], Outputs, () => 0, _ => Assert.Fail());
        var invalid = new RigParameterEditorViewModel(missing, source with { ParameterId = missing.Id, Output = "old" },
            () => [], Outputs, () => 0, _ => Assert.Fail());
        var editor = new RigParameterEditor { DataContext = model };
        var broken = new RigParameterEditor { DataContext = invalid };
        var window = new Window { Width = 240, Height = 480, Content = new StackPanel { Children = { editor, broken } } };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var section = Assert.Single(editor.GetVisualDescendants().OfType<InspectorSection>());
            var other = Assert.Single(broken.GetVisualDescendants().OfType<InspectorSection>());
            Assert.Contains(path, section.Summary);
            Assert.Contains(UiLanguage.Get("RigInput.Component"), section.Summary);
            Assert.Contains(path, Assert.IsType<string>(ToolTip.GetTip(section)));
            Assert.Empty(window.GetVisualDescendants().OfType<ComboBox>());
            Assert.Empty(window.GetVisualDescendants().OfType<ScalarEditor>());
            var warning = broken.FindControl<TextBlock>("RigParameterDiagnostic")!;
            Assert.True(warning.IsEffectivelyVisible);
            Assert.Contains("old", warning.Text);
            section.IsExpanded = true;
            window.UpdateLayout();
            var selector = Assert.Single(editor.GetVisualDescendants().OfType<ComboBox>(),
                box => box.Name == "RigParameterSource");
            Assert.Equal(path, ToolTip.GetTip(selector));
            Assert.Empty(editor.GetVisualDescendants().OfType<TimeEditor>());
            model.Refresh(.8);
            invalid.Refresh(.2);
            Assert.True(section.IsExpanded);
            Assert.False(other.IsExpanded);
            Assert.True(warning.IsEffectivelyVisible);
            Assert.Empty(broken.GetVisualDescendants().OfType<ComboBox>());
        }
        finally
        {
            window.Close();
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
        var model = new RigParameterEditorViewModel(key, binding, () => [],
            () => [new("Source · Word", 1, ControllerId: component, Output: "word")], () => now, value => binding = value);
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
