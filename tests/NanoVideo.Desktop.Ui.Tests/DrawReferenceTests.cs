using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DrawReferenceTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawDependenciesProtectOnlyTheirInputsAndLeadBackToTheOwningScripts(bool prepared)
    {
        var texture = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/surface.png");
        var other = texture with { Id = Guid.NewGuid(), Path = "Assets/other.png" };
        var grade = new ProjectResource(Guid.NewGuid(), "Assets/Grade.nvmat", "{}");
        var style = new ProjectResource(Guid.NewGuid(), "Assets/Caption.nvstyle", "{}");
        var first = new ScriptAsset(Guid.NewGuid(), "Draw", "Surface", $$"""
            // frame.Materials.CreateInstance(Guid.Parse("{{other.Id}}"));
            _ = "// @resource {{other.Id}}";
            var surface = frame.Materials.CreateInstance(Guid.Parse("{{grade.Id}}"));
            surface.SetTexture("source", new Guid("{{texture.Id}}"));
            return new DrawCommand(0, 0, 64, 64, 1) { Material = surface };
            """, []);
        var second = new ScriptAsset(Guid.NewGuid(), "Draw", "Label", $$"""
            // @resource {{style.Id}}
            // @resource not-a-guid
            return new DrawCommand(0, 0, 64, 64, 1);
            """, []);
        var graph = new GraphAsset(Guid.NewGuid(), "FX", new([first.AsNode(), second.AsNode()], []));
        var project = ProjectDocument.CreateDefault("Draw") with
        {
            Graphs = [graph], Assets = [texture, other], Scripts = [first, second], Resources = [grade, style]
        };
        var panel = new AssetTreeViewModel();
        if (prepared)
        {
            project = ScriptAssets.Normalize(project);
            panel.OpeningIndex = AssetTreeIndex.Create(project, (_, _, _) => { });
        }
        panel.SetContext(project, null);
        panel.SelectResource(texture.Id);
        Assert.True(panel.CanBrowseReferences);
        Assert.False(panel.CanRemove);
        var surface = Assert.Single(panel.Selected!.ReferencedBy);
        Assert.Equal(first.Id, surface.Id);
        Assert.Equal(2, surface.Dependencies.Count);
        Assert.Contains(panel.Find(grade.Id)!, surface.Dependencies);
        Assert.Contains(panel.Find(texture.Id)!, surface.Dependencies);
        Assert.Equal(second.Id, Assert.Single(panel.Find(style.Id)!.ReferencedBy).Id);
        Assert.Throws<InvalidDataException>(() => panel.RemoveSelection([panel.Find(texture.Id)!]));
        Assert.Throws<InvalidDataException>(() => panel.RemoveSelection([panel.Find(grade.Id)!]));
        panel.SelectResource(surface.Id);
        Assert.Equal(first.Id, panel.Selected!.Id);
        Assert.Equal(graph.Id, Assert.Single(panel.Selected.ReferencedBy).Id);
        panel.SelectResource(other.Id);
        Assert.True(panel.CanRemove);
        Assert.DoesNotContain(panel.RemoveSelection([panel.Find(other.Id)!]).Assets, a => a.Id == other.Id);
        Assert.Null(AssetTreeViewModel.RemovalBlock([panel.Find(graph.Id)!, surface, panel.Find(texture.Id)!]));
        panel.RemoveSelection([panel.Find(graph.Id)!, surface, panel.Find(texture.Id)!]);
    }

    [AvaloniaFact]
    public async Task DependencyWindowLocatesTheDrawScriptAndReturnsToItsDeclaredAsset()
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Backdrop.png");
        var script = new ScriptAsset(Guid.NewGuid(), "Draw", "Title",
            $"// @resource {image.Id}\nreturn new DrawCommand(0, 0, 10, 10, 1);", []);
        var project = ProjectDocument.CreateDefault("Poster") with { Scripts = [script], Assets = [image] };
        await using var app = new McpStudioFixture(project);
        var window = app.Studio.Window;
        window.ShowPanel(WorkbenchPanel.Assets);
        var view = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
        view.Filter.Text = "Backdrop";
        view.Model.Selected = Assert.Single(view.Model.Visible, row => row.Id == image.Id);
        Dispatcher.UIThread.RunJobs();
        var remove = Assert.Single(view.CreateContextMenu().Items.OfType<MenuItem>(),
            item => Equals(item.Header, UiLanguage.Get("ProjectDelete")));
        Assert.False(remove.IsEnabled);
        Follow("ProjectReferences", script.Id);
        var editor = Assert.Single(window.Workbench.Editors).Value;
        Follow("ProjectDependencies", image.Id);
        Assert.Same(editor, Assert.Single(window.Workbench.Editors).Value);
        Assert.False(app.Studio.Modified);

        void Follow(string key, Guid id)
        {
            var command = Assert.Single(view.CreateContextMenu().Items.OfType<MenuItem>(),
                item => Equals(item.Header, UiLanguage.Format(key, 1)));
            Assert.Empty(command.Items);
            command.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var content = Assert.IsType<AssetDependencyWindow>(Assert.Single(window.Workbench.Editors).Value.Body.Content);
            var list = content.RelatedAssets;
            Assert.Equal(id, Assert.IsType<AssetDependencyItem>(Assert.Single(list.Items)).Asset.Id);
            var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            if (key == "ProjectReferences")
            {
                var point = item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            else
            {
                list.SelectedIndex = 0;
                Assert.True(item.Focus());
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.Null(view.Model.Search);
            Assert.Equal(id, view.Model.Selected?.Id);
            Assert.True(view.Tree.IsKeyboardFocusWithin);
        }
    }

    [AvaloniaFact]
    public void ATemporarySyntaxErrorKeepsDeclaredDependenciesAndNeverBlocksUnrelatedAssets()
    {
        var missing = Guid.NewGuid();
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/unused.png");
        var broken = new ScriptAsset(Guid.NewGuid(), "Draw", "WIP",
            $"// @resource invalid\n// @resource {missing}\nreturn new DrawCommand(", []);
        var document = ProjectDocument.CreateDefault("Editing") with { Scripts = [broken], Assets = [image] };
        var model = new AssetTreeViewModel();
        model.SetContext(document, null);
        Assert.True(model.Find(broken.Id)!.MissingReference);
        model.SelectResource(image.Id);
        Assert.True(model.CanRemove);
        model.SetContext(document with { Scripts = [broken with { Source = $"// @resource {image.Id}\nreturn (" }] }, null);
        Assert.Equal(UiLanguage.Get("AssetInUse"), AssetTreeViewModel.RemovalBlock([model.Find(image.Id)!]));
    }
}
