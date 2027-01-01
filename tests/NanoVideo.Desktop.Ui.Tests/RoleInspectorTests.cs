using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RoleInspectorTests
{
    [AvaloniaFact]
    public async Task AParameterlessGraphRoleCanExposeAnActionWithoutInventingWritableFields()
    {
        var role = ComponentCatalog.Get(EffectRole.Graph);
        Assert.Empty(role.Parameters);
        var effect = role.Create(Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Logo", ClipKind.Shape, 0, 1) { Shape = new(), Effects = [effect] };
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] };
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "GraphEditor", """
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;

            [CustomEditor(EffectRole.Graph)]
            public sealed class GraphEditor : IInspectorEditor
            {
                public void Build(InspectorContext editor)
                {
                    foreach (var key in editor.Keys)
                    {
                        throw new System.InvalidOperationException(key);
                    }
                    editor.Button("identify", $"{editor.OwnerId:N}/{editor.InstanceId:N}");
                }
            }
            """, []) { Path = "Assets/GraphEditor.cs" };
        await using var app = new McpStudioFixture(new ProjectDocument("Editors", 160, 90, new(30))
        {
            Sequence = new() { Tracks = [track] }, Scripts = [code]
        }, trustFixture: true);
        var studio = app.Studio;
        var document = studio.Document;
        var window = studio.Window;
        var timeline = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, clip.Id, effect.Id));
        window.ShowPanel(WorkbenchPanel.Properties);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        Button? Find() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            AutomationProperties.GetAutomationId(button) == "InspectorAction-identify");
        while (Find() is null)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Task.Delay(20, deadline.Token);
        }
        var action = Find()!;
        Assert.Equal($"{clip.Id:N}/{effect.Id:N}", action.Content);
        var requests = studio.InspectorRequests;
        action.Command!.Execute(null);
        Assert.True(studio.InspectorRequests > requests);
        Assert.Same(document, studio.Document);
        Assert.Null(studio.HistoryCheckpoint(studio.Document.TimelineId, true));
    }
}
