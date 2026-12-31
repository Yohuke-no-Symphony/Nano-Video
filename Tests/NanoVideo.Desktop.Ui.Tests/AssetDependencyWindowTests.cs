using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetDependencyWindowTests
{
    [AvaloniaFact]
    public async Task BuiltInWindowFollowsSelectionAndRestoresOnlyForItsOwnProject()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        var workbench = studio.Window.Workbench;
        var original = studio.File!;
        var shader = Assert.Single(studio.Document.Scripts);
        var material = Assert.Single(studio.Document.Resources, item => item.Extension == ".nvmat");
        Assert.False(studio.OutputTrusted);
        var panel = studio.Window.FindControl<MenuItem>("PanelMenu")!;
        var menu = Assert.Single(panel.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("EditorWindowTools")));
        var command = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("AssetDependencies.Title")));
        command.Command!.Execute(null);
        var editor = Assert.Single(workbench.Editors);
        var browser = Assert.IsType<AssetDependencyWindow>(editor.Value.Body.Content);
        var model = Assert.IsType<AssetDependencyViewModel>(browser.DataContext);
        Assert.False(model.HasTarget);
        Assert.True(studio.SelectAssets([material.Id]));
        Assert.Equal(shader.Id, Assert.Single(model.Rows).Asset.Id);
        Assert.True(studio.SelectAssets([material.Id, shader.Id]));
        Assert.False(model.HasTarget);
        Assert.Empty(model.Rows);
        Assert.True(studio.SelectAssets([shader.Id]));
        Assert.Equal(material.Id, Assert.Single(model.Rows).Asset.Id);
        workbench.FloatEditor(editor.Key);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, browser.Direction.SelectedIndex);
        browser.Direction.SelectedIndex = 0;
        Assert.True(model.Empty);
        Assert.False(studio.Modified);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var second = ProjectCreationService.Create(app.Root, ProjectDocument.CreateDefault("Other"));
        studio.Attach(second);
        Assert.Empty(workbench.Editors);
        studio.Attach(original);
        Dispatcher.UIThread.RunJobs();
        var restored = Assert.Single(workbench.Editors);
        Assert.Equal(editor.Key, restored.Key);
        Assert.Contains(workbench.Capture().Floating, window => window.Content.EditorIds.Contains(editor.Key));
        var reopened = Assert.IsType<AssetDependencyWindow>(restored.Value.Body.Content);
        var restoredModel = Assert.IsType<AssetDependencyViewModel>(reopened.DataContext);
        Assert.Equal(shader.Id, restoredModel.Target?.Asset.Id);
        Assert.Equal(0, reopened.Direction.SelectedIndex);
        Assert.True(restoredModel.Empty);
        workbench.DockEditor(editor.Key);
        Assert.True(workbench.CloseEditor(editor.Key));
        studio.Attach(original);
        Assert.Empty(workbench.Editors);
    }

    [AvaloniaFact]
    public async Task PinnedInspectorUsesItsOwnTargetUntilSelectionChanges()
    {
        await using var app = new McpStudioFixture(Project());
        var studio = app.Studio;
        var workbench = studio.Window.Workbench;
        var shader = Assert.Single(studio.Document.Scripts);
        var material = Assert.Single(studio.Document.Resources, item => item.Extension == ".nvmat");
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        Assert.True(studio.SelectAssets([material.Id]));
        Dispatcher.UIThread.RunJobs();
        var main = workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);
        main.Body.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "InspectorPin").Command!.Execute(null);
        var pinned = Assert.Single(workbench.Inspectors);
        Assert.True(studio.SelectAssets([shader.Id]));
        Dispatcher.UIThread.RunJobs();
        var trigger = pinned.Body.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "InspectorMenu");
        var menu = Assert.IsType<MenuFlyout>(trigger.Flyout);
        var action = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "ProjectDependencies");
        Assert.Empty(action.Items);
        action.Command!.Execute(null);
        var browser = Assert.IsType<AssetDependencyWindow>(Assert.Single(workbench.Editors).Value.Body.Content);
        var model = Assert.IsType<AssetDependencyViewModel>(browser.DataContext);
        Assert.Equal(shader.Id, studio.ActiveAssetId);
        Assert.Equal(material.Id, model.Target?.Asset.Id);
        Assert.Equal(shader.Id, Assert.Single(model.Rows).Asset.Id);
        var assets = Assert.IsType<AssetTreeView>(workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Assets).Body.Content);
        assets.Model.SetContext(studio.Document, studio.File);
        Assert.Same(assets.Model.Find(material.Id), model.Target?.Asset);
        Assert.Same(assets.Model.Find(shader.Id), Assert.Single(model.Rows).Asset);
        Assert.True(studio.SelectAssets([studio.Document.TimelineId]));
        Assert.Equal(studio.Document.TimelineId, model.Target?.Asset.Id);
    }

    private static ProjectDocument Project()
    {
        var shader = Guid.NewGuid();
        var material = Guid.NewGuid();
        return ProjectDocument.CreateDefault("Assets") with
        {
            Scripts = [new(shader, "Shader", "Glow", HlslTemplates.FILTER, []) { Path = "Assets/Glow.hlsl" }],
            Resources = [new(material, "Assets/Glow.nvmat", JsonSerializer.Serialize(new MaterialAsset(material, shader)))]
        };
    }
}
