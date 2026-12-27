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
using VisualMusic.Desktop.Playback;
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
                Assert.Same(before, studio.Document);
                Assert.Throws<IOException>(() => ProjectStore.Persist(studio.File!));
                Assert.Equal(external, File.ReadAllText(path));
                Assert.Contains("工程内修改", Assert.Single(studio.Document.Scripts).Source);
                return;
            }
            await studio.SynchronizeScriptsAsync(true);
            Assert.Contains("编译失败", studio.CompilationStatus);
            var diagnostics = ProjectScripts.Compile(studio.Document.Scripts, TestContext.Current.CancellationToken);
            Assert.Contains("CS0103", diagnostics.Message);
            await SaveAsync(studio);
            var saved = ProjectStore.Open(studio.File!.Path).Document;
            Assert.Equal(external, File.ReadAllText(path));
            var expected = Assert.Single(before.Scripts);
            Assert.Equal(external, Assert.Single(saved.Scripts).Source);
            Assert.All(saved.Graph!.Nodes, node =>
            {
                Assert.Equal(external, node.Source);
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
            Assert.Contains("未保存", error.Message);
            Assert.Equal("尚未应用的修改", editor.Text);
            Assert.Same(before, studio.Document);
            Assert.Equal(external, File.ReadAllText(path));
        });
    }

    [AvaloniaFact]
    public async Task MovingScriptUpdatesIdeProjectAndPreservesFileContents()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var project = ScriptWorkspace.ProjectPath(studio.File!);
            var original = File.ReadAllBytes(path);
            var folder = Assert.Single(studio.Document.Folders);
            Assert.Equal("Assets/Scripts/振幅.cs", Link());
            studio.Edit(AssetOperations.Apply(studio.File!, AssetFolders.MoveScript(studio.Document, script.Id, folder.Id)));
            await SaveAsync(studio);
            Assert.Equal("Assets/Scripts/控制/振幅.cs", Link());
            Assert.False(File.Exists(path));
            Assert.Equal(original, File.ReadAllBytes(ScriptWorkspace.SourceFile(studio.File!, script.Id)));
            Assert.Equal(folder.Id, ProjectStore.Open(studio.File!.Path).Document.ScriptFolderIds[script.Id]);

            string? Link() => (string?)Assert.Single(XDocument.Load(project).Descendants("Compile")).Attribute("Include");
        });
    }

    [AvaloniaFact]
    public async Task UndoAndRedoRestoreRealFilesAndProtectConcurrentExternalEdits()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var editor = OpenEditor(studio, script.Id);
            var newer = script.Source.Replace("Energy * Energy", "Energy + 7");
            editor.Text = newer;
            await studio.FlushScriptAsync();
            Assert.Equal(newer, File.ReadAllText(path));
            await CommandAsync(studio, "撤销");
            Assert.Equal(script.Source, editor.Text);
            Assert.Equal(script.Source, File.ReadAllText(path));
            await CommandAsync(studio, "重做");
            Assert.Equal(newer, editor.Text);
            Assert.Equal(newer, File.ReadAllText(path));
            var external = newer.Replace("Energy + 7", "Energy - 6");
            File.WriteAllText(path, external);
            var rejected = CommandAsync(studio, "撤销");
            Assert.Single(studio.Window.OwnedWindows).Close(1);
            await rejected;
            Assert.Equal(newer, editor.Text);
            Assert.Equal(external, File.ReadAllText(path));
            File.WriteAllText(path, newer);
            await CommandAsync(studio, "撤销");
            Assert.Equal(script.Source, File.ReadAllText(path));
        });
    }

    [AvaloniaFact]
    public async Task TrustedEditorSavesBrokenDraftButKeepsPlayingLastSuccessfulBuild()
    {
        await WithWorkspace(async (studio, script, path) =>
        {
            var request = studio.RequestProjectTrustAsync();
            Assert.Single(studio.Window.OwnedWindows).Close(2);
            await request;
            var editor = OpenEditor(studio, script.Id);
            var invalid = script.Source.Replace("Energy * Energy", "MissingValue");
            editor.Text = invalid;
            await studio.FlushScriptAsync();
            Assert.Equal(invalid, File.ReadAllText(path));
            Assert.True(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var playback, out var status));
            Assert.Contains("上次成功版本", status);
            Assert.Equal(script.Source, Assert.Single(playback.Document.Scripts).Source);
            Assert.Equal(invalid, Assert.Single(studio.Document.Scripts).Source);
            var renderer = Assert.Single(editor.TextArea.TextView.BackgroundRenderers.OfType<CodeErrorRenderer>());
            var diagnostic = Assert.Single(renderer.Diagnostics, item => item.Id == "CS0103");
            Assert.Equal("MissingValue".Length, diagnostic.Length);
            editor.ScrollTo(diagnostic.Line, diagnostic.Column);
            studio.Window.UpdateLayout();
            using var frame = studio.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var corrected = script.Source.Replace("Energy * Energy", "Energy + 3");
            editor.Text = corrected;
            await studio.FlushScriptAsync();
            Assert.Equal(corrected, File.ReadAllText(path));
            Assert.Null(studio.CompilationStatus);
            Assert.DoesNotContain(renderer.Diagnostics, item => item.IsError);
            Assert.True(studio.TryPlaybackFile(studio.File!, out playback, out _));
            Assert.Equal(corrected, Assert.Single(playback.Document.Scripts).Source);
        });
    }

    [Fact]
    public void TrustRequiresOptInAndCanBeRevokedForAnIndividualProject()
    {
        var folder = Directory.CreateTempSubdirectory("vm-trust-");
        try
        {
            var project = Path.Combine(folder.FullName, "Project.vmusic");
            var trust = new ScriptTrust();
            trust.Open(folder.FullName, project);
            Assert.False(trust.IsTrusted);
            trust.Grant(false);
            Assert.True(trust.IsTrusted);
            trust.Open(folder.FullName, project);
            Assert.False(trust.IsTrusted);
            trust.Grant(true);
            trust.Open(folder.FullName, Path.Combine(folder.FullName, "Other.vmusic"));
            Assert.False(trust.IsTrusted);
            var reopened = new ScriptTrust();
            reopened.Open(folder.FullName, project);
            Assert.True(reopened.IsTrusted);
            reopened.Revoke();
            trust.Open(folder.FullName, project);
            Assert.False(trust.IsTrusted);
        }
        finally
        {
            folder.Delete(true);
        }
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

    private static Task SaveAsync(StudioController studio) => CommandAsync(studio, "保存");

    private static async Task CommandAsync(StudioController studio, string title)
    {
        var save = studio.Window.MenuBar.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>())
            .Single(item => Equals(item.Header, title));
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
            await check(studio, Assert.Single(studio.Document.Scripts), ScriptWorkspace.SourceFile(studio.File!, script.Id));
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
