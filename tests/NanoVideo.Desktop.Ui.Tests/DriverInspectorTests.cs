using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DriverInspectorTests
{
    [AvaloniaFact]
    public async Task InspectorShowsEveryStepAndPreservesManualValueThroughReorderMuteAndUndo()
    {
        var root = Directory.CreateTempSubdirectory("nv-drivers-ui-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Drivers"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var primary = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            editor.InsertLayer(ClipKind.Shape);
            var id = editor.Selection.ClipId!.Value;
            editor.Commit(s => NanoVideo.Timeline.TimelineProperties.ChangeClip(s, id, clip => clip with
            {
                Transform = clip.Transform with { Scale = new(.8, .8) },
                Drivers = new()
                {
                    ["Scale"] =
                    [
                        new(Guid.NewGuid(), DriverOperation.Multiply) { Value = 1.2 },
                        new(Guid.NewGuid(), DriverOperation.Add) { Value = .1 }
                    ]
                }
            }));
            window.ShowPanel(WorkbenchPanel.Properties);
            DriverStackViewModel Stack()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return Assert.IsType<DriverStackViewModel>(Assert.Single(primary.GetVisualDescendants()
                    .OfType<DriverStackView>()).DataContext);
            }
            var stack = Stack();
            Assert.Equal(new PropertyValue(.8, .8).ToString(), stack.Manual);
            Assert.Equal(new PropertyValue(1.06, 1.06).ToString(), stack.Result);
            stack.Expand.Execute(null);
            Assert.True(Stack().Expanded);
            Assert.Equal(2, stack.Steps.Length);
            Assert.False(stack.Steps[0].Earlier.CanExecute(null));
            stack.Steps[1].Earlier.Execute(null);
            Assert.True(Stack().Expanded);
            Assert.Equal(new PropertyValue(1.08, 1.08).ToString(), Stack().Result);
            Stack().Steps[0].Toggle.Execute(null);
            Stack().Steps[1].Toggle.Execute(null);
            Assert.Equal(Stack().Manual, Stack().Result);
            Stack().Steps[0].Remove.Execute(null);
            Assert.Single(Stack().Steps);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.Equal(2, Stack().Steps.Length);
            Assert.All(Stack().Steps, step => Assert.False(step.Enabled));
            var edited = studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id);
            Assert.Equal(.8, edited.Transform.Scale.X);
            Assert.Empty(edited.Curves);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void DialogConnectsSpecificVectorComponentAndValidatesRangeBeforeSaving()
    {
        var source = new PropertyReference(Guid.NewGuid(), "Scale");
        PropertyDriver? result = null;
        var dialog = StudioController.DriverDialog("Radius", null, [new("Scale", 2, source)], 1, value => result = value);
        try
        {
            dialog.Show();
            T Get<T>(string key) where T : Control
            {
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                return dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == key);
            }
            Get<ComboBox>("DriverOperation").SelectedIndex = (int)DriverOperation.Blend;
            Get<ComboBox>("DriverSource").SelectedIndex = 1;
            Get<ComboBox>("DriverChannel").SelectedIndex = 1;
            var weight = Get<DriverValueEditor>("DriverWeight").GetVisualDescendants().OfType<TextBox>().Single();
            weight.Text = "3";
            Get<Button>("DriverApply").Command!.Execute(null);
            Assert.Null(result);
            weight.Text = "0.3";
            dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Get<ComboBox>("DriverResponse").SelectedIndex = 1;
            Get<Button>("DriverApply").Command!.Execute(null);
            Assert.NotNull(result);
            Assert.Equal(source, result.Source);
            Assert.Equal(1, result.Channel);
            Assert.Equal(.3, result.Weight);
            Assert.Equal(DriverOperation.Blend, result.Operation);
            Assert.Equal(InterpolationKind.Smooth, result.Mapping!.Curve[0].Interpolation);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        }
    }
}
