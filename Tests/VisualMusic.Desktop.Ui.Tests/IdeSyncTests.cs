using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Assets;
using VisualMusic.Desktop.CodeEditing;
using VisualMusic.Desktop.ScriptProjects;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class IdeSyncTests
{
    [AvaloniaFact]
    public async Task ExternalSourceAndPortsRefreshEditorAndBothInstancesAcrossSaveAndReopen()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var editor = OpenEditor(studio, script.Id);
            var ids = studio.Document.Graph!.Nodes.Select(node => node.Id).ToArray();
            var external = Modify(File.ReadAllText(path));
            File.WriteAllText(path, external);
            await studio.SynchronizeScriptsAsync(true);
            var expected = Modify(script.Source);
            Assert.Equal(expected, editor.Text);
            CheckInstances();
            Assert.Equal(external, File.ReadAllText(path));
            Assert.Empty(ScriptWorkspace.ReadChanges(studio.File!));
            var synchronized = studio.Document;
            await studio.SynchronizeScriptsAsync(true);
            Assert.Same(synchronized, studio.Document);
            await SaveAsync(studio);
            studio.Attach(ProjectStore.Open(studio.File!.Path));
            CheckInstances();

            static string Modify(string source) => source.Replace("Energy * Energy", "Energy * 3", StringComparison.Ordinal)
                .Replace("\"energy\", \"能量\"", "\"level\", \"强度\"", StringComparison.Ordinal);

            void CheckInstances()
            {
                var asset = Assert.Single(studio.Document.Scripts);
                Assert.Equal(script.Id, asset.Id);
                Assert.Equal(expected, asset.Source);
                Assert.Contains("Energy * 3", asset.Source);
                Assert.Equal(["level", "value"], asset.Ports.Select(port => port.Id));
                Assert.Equal("强度", asset.Ports[0].Name);
                Assert.Equal(ids, studio.Document.Graph!.Nodes.Select(node => node.Id));
                Assert.All(studio.Document.Graph.Nodes, node =>
                {
                    Assert.Equal(asset.Id, node.ScriptId);
                    Assert.Equal(asset.Source, node.Source);
                    Assert.Equal(asset.Ports, node.Ports);
                });
            }
        });
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidExternalCodeOrConcurrentEditsKeepBothCopies(bool conflict)
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            if (conflict)
            {
                var local = script with { Source = script.Source + "\n// 工程内修改" };
                studio.Edit(ScriptAssets.Update(studio.Document, local));
            }
            var before = studio.Document;
            var external = File.ReadAllText(path).Replace("Energy * Energy", conflict ? "Energy + 1" : "MissingValue",
                StringComparison.Ordinal);
            File.WriteAllText(path, external);
            if (conflict)
            {
                var error = await Assert.ThrowsAsync<IOException>(() => studio.SynchronizeScriptsAsync(true));
                Assert.Contains("冲突", error.Message);
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidDataException>(() => studio.SynchronizeScriptsAsync(true));
                Assert.Contains("CS0103", error.Message);
            }
            Assert.Same(before, studio.Document);
            await SaveAsync(studio);
            var saved = ProjectStore.Open(studio.File!.Path).Document;
            Assert.Equal(external, File.ReadAllText(path));
            var expected = Assert.Single(before.Scripts);
            Assert.Equal(expected.Source, Assert.Single(saved.Scripts).Source);
            Assert.All(saved.Graph!.Nodes, node =>
            {
                Assert.Equal(expected.Source, node.Source);
                Assert.Equal(expected.Ports, node.Ports);
            });
        });
    }

    [AvaloniaFact]
    public async Task UnappliedDraftPreventsAutomaticReplacement()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var editor = OpenEditor(studio, script.Id);
            editor.Text = "尚未应用的修改";
            var before = studio.Document;
            var external = File.ReadAllText(path).Replace("Energy * Energy", "Energy + 1", StringComparison.Ordinal);
            File.WriteAllText(path, external);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => studio.SynchronizeScriptsAsync(true));
            Assert.Contains("未应用", error.Message);
            Assert.Equal("尚未应用的修改", editor.Text);
            Assert.Same(before, studio.Document);
            Assert.Equal(external, File.ReadAllText(path));
        });
    }

    [AvaloniaFact]
    public async Task SavingFolderAssignmentAloneUpdatesIdeLinkAndKeepsSourceLocation()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var project = ScriptWorkspace.ProjectPath(studio.File!);
            var original = File.ReadAllBytes(path);
            var folder = Assert.Single(studio.Document.Folders);
            Assert.Equal("振幅.cs", Link());
            studio.Edit(AssetFolders.MoveScript(studio.Document, script.Id, folder.Id));
            await SaveAsync(studio);
            Assert.Equal("控制/振幅.cs", Link());
            Assert.Equal(path, ScriptWorkspace.SourceFile(studio.File!, script.Id));
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(folder.Id, ProjectStore.Open(studio.File!.Path).Document.ScriptFolderIds[script.Id]);

            string? Link() => (string?)Assert.Single(XDocument.Load(project).Descendants("Compile")).Attribute("Link");
        });
    }

    private static AvaloniaEdit.TextEditor OpenEditor(StudioController studio, Guid id)
    {
        var panels = studio.Window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
        var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
        tree.Model.Activate(tree.Model.Visible.Single(row => row.Id == id));
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        using var frame = studio.Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var editor = Assert.IsType<CodeEditorView>(panels[WorkbenchPanel.Code]);
        return Assert.Single(editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>());
    }

    private static async Task SaveAsync(StudioController studio)
    {
        var save = studio.Window.MenuBar.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>())
            .Single(item => Equals(item.Header, "保存"));
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(save.Command);
        await command.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    private static async Task WithWorkspace(Func<StudioController, ScriptAsset, string, Task> check)
    {
        var folder = Directory.CreateTempSubdirectory("vm-ide-sync-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(folder.FullName));
        ScriptAsset script = new(Guid.NewGuid(), "Code", "振幅", ScriptLanguage.DefaultSource("Code"),
            NodeCatalog.Create("Code", 0, 0).Ports);
        var first = script.AsNode() with { Id = Guid.NewGuid() };
        var second = script.AsNode() with { Id = Guid.NewGuid(), X = 420 };
        var document = ProjectDocument.CreateDefault("脚本联动") with { Graph = new([first, second], []), Scripts = [script] };
        var project = ProjectCreationService.Create(folder.FullName, AssetFolders.Create(document, AssetFolders.ScriptRoot, "控制"));
        try
        {
            studio.Attach(project);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var path = await studio.PublishScriptsAsync(studio.File!);
            Assert.Equal(ScriptWorkspace.ProjectPath(studio.File!), path);
            await check(studio, script, ScriptWorkspace.SourceFile(studio.File!, script.Id));
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
            {
                dialog.Close(1);
            }
            studio.Attach(project);
            window.Close();
            folder.Delete(true);
        }
    }
}
