using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class MaterialMenuTests
{
    [AvaloniaFact]
    public async Task PinKeepsItsGraphActionWhileTheMainMenuAddsAnUndoableShaderPass()
    {
        var graph = ShaderGraphs.Create("Surface");
        var surface = new MaterialAsset(Guid.NewGuid(), graph.Id);
        var grade = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        await using var app = new McpStudioFixture(new ProjectDocument("Materials", 160, 90, new(30))
        {
            Graphs = [graph],
            Scripts = [new(grade.ShaderId, "Shader", "Tint", "float4 PSMain() : SV_Target { return float4(1,0,0,1); }", [])
            {
                Path = "Assets/Tint.hlsl"
            }],
            Resources = [Resource(surface, "Surface"), Resource(grade, "Grade")]
        });
        var studio = app.Studio;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        tree.SelectResource(surface.Id);
        Render(studio);
        Assert.DoesNotContain(Menu(main), entry => entry.Name is "ProjectShader" or "MaterialAddPass");
        var open = Assert.Single(Menu(main), entry => entry.Name == "OpenGraph");
        var pin = Pin(studio, main);
        tree.SelectResource(grade.Id);
        Render(studio);
        open.Command!.Execute(null);
        Render(studio);
        Assert.DoesNotContain(Menu(main), entry => entry.Name is "ProjectShader" or "OpenGraph");
        var append = Assert.Single(Menu(main), entry => entry.Name == "MaterialAddPass");
        Assert.DoesNotContain(Menu(pin), entry => entry.Name == "MaterialAddPass");
        append.Command!.Execute(null);
        Render(studio);
        MaterialAsset Read(Guid id) => JsonSerializer.Deserialize<MaterialAsset>(
            studio.Document.Resources.Single(item => item.Id == id).Source)!;
        Assert.Equal(Guid.Empty, Assert.Single(Read(grade.Id).Passes).ShaderId);
        Assert.Empty(Read(surface.Id).Passes);
        var undo = studio.Window.Commands.Single(command => command.Id == "UndoProject");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(undo.Command).ExecuteAsync(null);
        Render(studio);
        Assert.Empty(Read(grade.Id).Passes);
        Assert.Single(Menu(pin), entry => entry.Name == "OpenGraph").Command!.Execute(null);
        Render(studio);
        Assert.Equal(graph.Graph.Nodes.Select(node => node.Id), studio.CurrentGraph.Nodes.Select(node => node.Id));
        Assert.Single(Menu(pin), entry => entry.Name == "OpenGraph");
    }

    [AvaloniaFact]
    public async Task CreateShaderFromPinUsesTheMaterialsFolderAndIgnoresDetachedActions()
    {
        var first = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var second = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        await using var app = new McpStudioFixture(new ProjectDocument("Missing", 160, 90, new(30))
        {
            Resources = [Resource(first, "Lighting/First"), Resource(second, "Second")]
        });
        var studio = app.Studio;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var main = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        tree.SelectResource(first.Id);
        Render(studio);
        var folder = tree.Model.Find(first.Id)!.ParentId;
        var stale = Assert.Single(Menu(main), entry => entry.Name == "ProjectShader");
        var pin = Pin(studio, main);
        tree.SelectResource(second.Id);
        Render(studio);
        Assert.NotEqual(tree.Model.CurrentFolder, folder);
        stale.Command!.Execute(null);
        Render(studio);
        Assert.Empty(studio.Document.Scripts);
        Assert.Single(Menu(pin), entry => entry.Name == "ProjectShader").Command!.Execute(null);
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        Render(studio);
        var shader = Assert.Single(studio.Document.Scripts);
        Assert.Equal("Shader", shader.Kind);
        Assert.Equal(folder, tree.Model.Find(shader.Id)!.ParentId);
        Assert.DoesNotContain(Menu(pin), entry => entry.Name == "ProjectShader");
    }

    private static ProjectResource Resource(MaterialAsset material, string name) =>
        new(material.Id, $"Assets/{name}.nvmat", JsonSerializer.Serialize(material));

    private static Control Pin(StudioController studio, Control main)
    {
        main.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorPin").Command!.Execute(null);
        Render(studio);
        return Assert.Single(studio.Window.Workbench.Inspectors).Body;
    }

    private static MenuItem[] Menu(Control panel)
    {
        var buttons = panel.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.DoesNotContain(buttons, item => Equals(item.Content, UiLanguage.Get("OpenGraph")) ||
            Equals(item.Content, UiLanguage.Get("MaterialAddPass")) || Equals(item.Content, UiLanguage.Get("ProjectShader")));
        var menu = Assert.Single(buttons, button => button.Name == "InspectorMenu");
        return Assert.IsType<MenuFlyout>(menu.Flyout).Items.OfType<MenuItem>().ToArray();
    }

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) where T : Control =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(tool => tool.Panel == panel).Body.Content);

    private static void Render(StudioController studio)
    {
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
    }
}
