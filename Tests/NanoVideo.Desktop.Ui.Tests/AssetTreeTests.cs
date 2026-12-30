using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTreeTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalLibraryDropsRespectFolderAndLinkPolicyWithoutAddingPlaybackSources(bool linkAudio)
    {
        var directory = Directory.CreateTempSubdirectory("vm-library-drop-");
        var host = new StudioHost(directory.FullName);
        Assert.False(host.Settings.LinkAudio);
        if (linkAudio)
        {
            host.Configure(host.Settings with { LinkAudio = true });
        }
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var document = AssetFolders.Create(ProjectDocument.CreateDefault("混合拖入"), AssetFolders.Root, "配器");
        var file = ProjectCreationService.Create(directory.FullName, document with { Range = new(2, 9, false) });
        studio.Attach(file);
        try
        {
            window.Show();
            var paths = new[] { "混音.wav", "封面.png", "谱面.mid", "星空.mov", "事件.json" }
                .Select(name => Path.Combine(directory.FullName, name)).ToArray();
            foreach (var path in paths)
            {
                File.WriteAllText(path, Path.GetExtension(path) == ".json"
                    ? """{"duration":1,"bpm":100,"beatsPerBar":4,"bars":1,"tracks":[]}"""
                    : Path.GetFileName(path));
            }
            var folder = document.Folders.Single().Id;
            var imported = await studio.ImportMediaAsync(paths, true, folder);
            Assert.Equal(paths.Length, imported.Length);
            Assert.Equal([linkAudio, false, false, false, false], imported.Select(a => a.Linked));
            Assert.Equal([folder, folder, folder, folder, folder],
                imported.Select(a => AssetFolders.FolderOf(studio.Document, a)));
            Assert.Null(studio.Document.MasterId);
            Assert.Equal(file.Document.Range, studio.Document.Range);
            Assert.Empty(studio.Document.Sequence.Tracks);
            var existing = AssetCatalog.Resolve(studio.File!, imported[0]);
            Assert.Equal(imported[0].Id, Assert.Single(await studio.ImportMediaAsync([existing], false)).Id);
            Assert.Equal(paths.Length, studio.Document.Assets.Length);
            var extra = Path.Combine(directory.FullName, "额外.png");
            File.WriteAllText(extra, "extra");
            await Assert.ThrowsAsync<NotSupportedException>(() => studio.ImportMediaAsync([extra, "bad.unrecognized"], true));
            Assert.True(File.Exists(extra));
            Assert.Empty(Directory.GetFiles(file.DirectoryPath, "额外.png", SearchOption.AllDirectories));
            Assert.Equal(paths.Length, studio.Document.Assets.Length);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void PresetsOpenWithoutBecomingEditableProjectGraphs()
    {
        var model = new AssetTreeViewModel();
        var graph = new GraphAsset(Guid.NewGuid(), "反色", new([], [])) { Kind = GraphKind.Filter };
        model.SetContext(ProjectDocument.CreateDefault("独立图") with { Graphs = [graph] }, null);
        var folders = model.Visible.Where(r => r.IsFixed).ToArray();
        Assert.Equal("Assets", Assert.Single(folders).Name);
        Assert.Equal(AssetFolders.Root, model.Visible.Single(r => r.Id == graph.Id).ParentId);
        var presets = model.Visible.Where(r => r.PresetId.HasValue).ToArray();
        Assert.Equal(30, presets.Count(row => row.Kind == GraphKind.Transition));
        Assert.Equal(3, presets.Count(row => row.Kind == GraphKind.Vfx));
        Assert.Equal(4, presets.DistinctBy(p => p.ParentId).Count());
        Guid? opened = null;
        model.GraphRequested += id => opened = id;
        model.Activate(presets[0]);
        Assert.Equal(presets[0].Id, opened);
        Assert.False(model.CanRemove);
        Assert.False(model.CanRename);
        Assert.False(model.CanMoveSelection);
        Assert.False(model.CanCreateFolder);
        Assert.False(model.CanMove(presets[0], AssetFolders.Root));
    }

    [AvaloniaFact]
    public void ContextMenusOpenTheSelectedTimelineAndSubgraph()
    {
        var view = new AssetTreeView();
        var graph = Subgraphs.Create("背景");
        var document = ProjectDocument.CreateDefault("素材") with { Graphs = [graph] };
        var file = TimelineFiles.Prepare(new(Path.GetFullPath("素材.nvproj"), document));
        var model = view.Model;
        model.SetContext(file.Document, null);
        Guid? timelineId = null;
        Guid? graphId = null;
        model.TimelineRequested += id => timelineId = id;
        model.GraphRequested += id => graphId = id;

        Open(file.Document.TimelineId, "OpenTimeline");
        Assert.Equal(file.Document.TimelineId, timelineId);
        Assert.Null(graphId);
        Open(graph.Id, "OpenGraph");
        Assert.Equal(graph.Id, graphId);

        void Open(Guid id, string labelId)
        {
            model.Selected = model.Visible.Single(row => row.Id == id);
            var menu = view.CreateContextMenu();
            var open = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get(labelId)));
            Assert.Equal("Open", Assert.IsType<WorkbenchIcon>(open.Icon).Kind);
            open.Command!.Execute(null);
        }
    }

    [AvaloniaFact]
    public void EveryFolderOffersAllAssetTypesOnTheNarrowToolbar()
    {
        var view = new AssetTreeView();
        view.Model.SetContext(ProjectDocument.CreateDefault("空工程"), null);
        view.Model.Selected = view.Model.Visible.Single(row => row.Id == AssetFolders.Root);
        var window = new Window { Width = 245, Height = 440, Content = view };
        try
        {
            window.Show();
            Render(window);
            var action = Assert.Single(view.Tools.Children.OfType<Button>(),
                button => AutomationProperties.GetName(button) == "创建");
            Assert.True(action.IsEffectivelyVisible);
            Assert.True(action.IsEnabled);
            Assert.True(view.Tools.Bounds.Height <= 32);
            Assert.True(Assert.Single(action.GetVisualDescendants().OfType<TextBlock>(),
                label => label.Text == "创建").IsEffectivelyVisible);
            var center = action.TranslatePoint(new Rect(action.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Render(window);
            var menu = Assert.IsType<MenuFlyout>(action.Flyout);
            Assert.True(menu.IsOpen);
            Assert.Equal(["文件夹…", "时间轴", "节点图", "材质", "文字样式", "HLSL 着色器", "C# 脚本"],
                menu.Items.OfType<MenuItem>().Select(item => item.Header));
            menu.Hide();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ScriptCreationInEmptyAndPopulatedGraphsSavesAndUndoesTheFolderAsOneEdit()
    {
        var directory = Directory.CreateTempSubdirectory("vm-scripts-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, InternalEditor(directory.FullName));
        var blank = ProjectDocument.CreateDefault("空工程") with { Graphs = [new(Guid.NewGuid(), "空白", new([], []))] };
        var full = ProjectDocument.CreateDefault("已有图") with { Graphs = [new(Guid.NewGuid(), "测试", NodeCatalog.Default())], ScriptNamespace = "Show.Nodes" };
        full = AssetFolders.Create(full, AssetFolders.Root, "表达式");
        full = AssetFolders.Create(full, full.Folders[0].Id, "图层");
        var first = ProjectCreationService.Create(directory.FullName, blank);
        var second = ProjectCreationService.Create(directory.FullName, full);
        try
        {
            window.Show();
            Render(window);
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var code = Assert.IsType<CodeEditorView>(panels[WorkbenchPanel.Code]);
            foreach (var file in new[] { first, second })
            {
                studio.Attach(file);
                studio.OpenGraphFile(file.Document.Graphs.Single().Id);
                var folder = file == first ? AssetFolders.Root : full.Folders[1].Id;
                tree.Model.Activate(tree.Model.Visible.Single(row => row.Id == folder));
                var menu = tree.CreateContextMenu();
                var create = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "创建"));
                var options = file == first ? Assert.IsType<MenuFlyout>(tree.CreateButton.Flyout).Items : create.Items;
                foreach (var kind in new[] { "Code", "Draw", "Shader" })
                {
                    var original = studio.Document;
                    var group = UiLanguage.Get(kind == "Shader" ? "ProjectShader" : "ProjectScript");
                    var label = UiLanguage.Get(kind == "Shader" ? "ProjectShaderFilter" : kind + "Item");
                    var option = options.OfType<MenuItem>().Single(item => Equals(item.Header, group)).Items
                        .OfType<MenuItem>().Single(item => Equals(item.Header, label));
                    option.Command!.Execute(null);
                    Render(window);
                    var graph = studio.Document.Graphs.Single().Graph;
                    Assert.Equal(original.Graphs.Single().Graph.Nodes, graph.Nodes);
                    Assert.Equal(original.Graphs.Single().Graph.Connections, graph.Connections);
                    Assert.Equal(original.Scripts.Length + 1, studio.Document.Scripts.Length);
                    var added = studio.Document.Scripts[^1];
                    Assert.Equal(kind, added.Kind);
                    Assert.Equal(kind == "Shader" ? HlslTemplates.FILTER :
                        ScriptLanguage.CreateClass(kind, added.Label, added.Id, original.ScriptNamespace),
                        added.Source);
                    Assert.Equal(added.Source, File.ReadAllText(Path.Combine(file.DirectoryPath, added.Path!)));
                    Assert.Equal(added.Id, tree.Model.Selected?.Id);
                    Assert.Equal(folder, tree.Model.Selected?.ParentId);
                    Assert.Equal(added.Source, Assert.Single(code.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>()).Text);
                    Assert.True(code.IsEffectivelyVisible);
                    await InvokeMenu("撤销");
                    Assert.Equal(original, studio.Document);
                    Assert.False(File.Exists(Path.Combine(file.DirectoryPath, added.Path!)));
                    Assert.False(File.Exists(Path.Combine(file.DirectoryPath, added.Path! + ".meta")));
                    Assert.False(studio.Document.ScriptFolderIds.ContainsKey(added.Id));
                    Assert.DoesNotContain(tree.Model.Visible, row => row.Id == added.Id);
                    await InvokeMenu("重做");
                    Assert.Equal(added, studio.Document.Scripts[^1]);
                    Assert.Equal(added.Source, File.ReadAllText(Path.Combine(file.DirectoryPath, added.Path!)));
                    Assert.True(File.Exists(Path.Combine(file.DirectoryPath, added.Path! + ".meta")));
                    tree.Model.Selected = tree.Model.Visible.Single(row => row.Id == added.Id);
                    Assert.Equal(folder, tree.Model.Selected.ParentId);
                }
                await InvokeMenu("保存");
                var saved = studio.Document;
                studio.Attach(ProjectStore.Open(file.Path));
                studio.OpenGraphFile(file.Document.Graphs.Single().Id);
                Assert.Equal(saved.Graphs.Single().Graph.Nodes.Select(node => node.Id), studio.Document.Graphs.Single().Graph.Nodes.Select(node => node.Id));
                foreach (var script in saved.Scripts[^3..])
                {
                    var reopened = tree.Model.Visible.Single(row => row.Id == script.Id);
                    Assert.Equal(folder, reopened.ParentId);
                    var restored = studio.Document.Scripts.Single(item => item.Id == script.Id);
                    Assert.Equal(script.Source, restored.Source);
                    Assert.Equal(script.Ports, restored.Ports);
                }
                var graphEditor = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
                graphEditor.AddNode("Code");
                Assert.Equal(["ComputeNode", "ComputeNode2"], studio.Document.Scripts
                    .Where(script => script.Kind == "Code").Select(script => script.Label));
                var instance = studio.Document.Graphs.Single().Graph.Nodes[^1];
                Assert.Equal("ComputeNode2", instance.Label);
                Assert.Equal($"{file.Document.ScriptNamespace}.ComputeNode2",
                    studio.Document.Scripts.Single(script => script.Id == instance.ScriptId).TypeName);
            }

            async Task InvokeMenu(string title)
            {
                var item = window.MenuBar.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                    .Single(action => action.Header is string label && (label == title ||
                        label.StartsWith(title + " · ", StringComparison.Ordinal)));
                await Assert.IsAssignableFrom<IAsyncRelayCommand>(item.Command).ExecuteAsync(null);
                Render(window);
            }
        }
        finally
        {
            studio.Attach(first);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ScriptInstancesShareSourceAndPortsButDeletingAllKeepsTheFile()
    {
        var directory = Directory.CreateTempSubdirectory("vm-script-instances-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, InternalEditor(directory.FullName));
        var project = ProjectDocument.CreateDefault("共用脚本") with { Graphs = [new(Guid.NewGuid(), "共享", new([], []))] };
        project = AssetFolders.Create(project, AssetFolders.Root, "公式");
        var file = ProjectCreationService.Create(directory.FullName, project);
        studio.Attach(file);
        studio.OpenGraphFile(file.Document.Graphs.Single().Id);
        try
        {
            window.Show();
            Render(window);
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var graph = Assert.IsType<GraphEditorView>(panels[WorkbenchPanel.Graph]);
            var code = Assert.IsType<CodeEditorView>(panels[WorkbenchPanel.Code]);
            var folder = project.Folders[0].Id;
            tree.Model.Selected = tree.Model.Visible.Single(row => row.Id == folder);
            var create = Assert.IsType<MenuFlyout>(tree.CreateButton.Flyout);
            create.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "C# 脚本")).Items
                .OfType<MenuItem>().Single(item => Equals(item.Header, "C# 计算")).Command!.Execute(null);
            Render(window);
            var script = Assert.Single(studio.Document.Scripts);
            var source = Assert.Single(code.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>());
            var initial = script.Source + "\n// 独立脚本";
            source.Text = initial;
            Assert.True(await code.ApplyAsync());
            Render(window);
            Assert.Equal(initial, Assert.Single(studio.Document.Scripts).Source);
            Assert.Empty(studio.Document.Graphs.Single().Graph.Nodes);
            var first = Insert();
            var second = Insert();
            Assert.NotEqual(first, second);
            Assert.All(studio.Document.Graphs.Single().Graph.Nodes, node => Assert.Equal(initial, node.Source));
            tree.Model.Activate(tree.Model.Visible.Single(row => row.Id == script.Id));
            Render(window);
            const string EDITED = """
                using NanoVideo.Core.Frames;
                using NanoVideo.Scripting;
                [NodeMenu("公式/偏移")]
                public class OffsetNode
                {
                [Input("bias", "偏移", 0)]
                public double Bias { get; set; }
                [Output("value", "结果")]
                public double Value { get; set; }
                public void Evaluate(FrameContext frame) { Value = Bias + frame.TimeSeconds; }
                }
                """;
            source.Text = EDITED;
            Assert.True(await code.ApplyAsync());
            Render(window);
            CheckInstances();
            await SaveAndReopen();
            CheckInstances();
            window.ShowPanel(WorkbenchPanel.Graph);
            Render(window);
            foreach (var id in new[] { first, second })
            {
                graph.SelectNode(id);
                graph.Canvas.Focus();
                window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                window.KeyRelease(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                Render(window);
                Assert.DoesNotContain(studio.Document.Graphs.Single().Graph.Nodes, node => node.Id == id);
                Assert.Equal(script.Id, Assert.Single(studio.Document.Scripts).Id);
                CheckReferences(id == first ? 1 : 0);
            }
            await SaveAndReopen();
            Assert.Empty(studio.Document.Graphs.Single().Graph.Nodes);
            Assert.Equal(folder, tree.Model.Visible.Single(row => row.Id == script.Id).ParentId);
            Assert.Equal(EDITED, Assert.Single(studio.Document.Scripts).Source);
            Insert(toolbar: true);
            Assert.Equal(EDITED, Assert.Single(studio.Document.Graphs.Single().Graph.Nodes).Source);

            Guid Insert(bool toolbar = false)
            {
                var count = studio.Document.Graphs.Single().Graph.Nodes.Length;
                CheckReferences(count);
                if (toolbar)
                {
                    window.ShowPanel(WorkbenchPanel.Assets);
                    Render(window);
                    var button = tree.Tools.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "添加到节点图");
                    Assert.True(button.IsEffectivelyVisible);
                    var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                    window.MouseDown(center, MouseButton.Left);
                    window.MouseUp(center, MouseButton.Left);
                }
                else
                {
                    var add = tree.CreateContextMenu().Items.OfType<MenuItem>().Single(item => Equals(item.Header, "添加到节点图"));
                    add.Command!.Execute(null);
                }
                Render(window);
                Assert.Single(studio.Document.Scripts);
                Assert.Equal(count + 1, studio.Document.Graphs.Single().Graph.Nodes.Length);
                var instance = studio.Document.Graphs.Single().Graph.Nodes[^1];
                Assert.Equal(script.Id, instance.ScriptId);
                Assert.NotEqual(script.Id, instance.Id);
                Assert.Equal(instance.Id, Assert.Single(graph.SelectedIds));
                var card = graph.Canvas.Scene.Cards.Single(item => item.Ids.Contains(instance.Id));
                Assert.DoesNotContain(graph.Canvas.Scene.Cards, other => other != card && card.Bounds.Intersects(other.Bounds));
                return instance.Id;
            }

            void CheckReferences(int count)
            {
                tree.Model.Selected = tree.Model.Visible.Single(row => row.Id == script.Id);
                Assert.Equal(count, tree.Model.Selected.References);
                Assert.Equal(count == 0, tree.Model.CanRemove);
            }

            void CheckInstances()
            {
                var saved = Assert.Single(studio.Document.Scripts);
                Assert.Equal(EDITED, saved.Source);
                Assert.Equal(["bias", "value"], saved.Ports.Select(port => port.Id));
                CheckReferences(2);
                Assert.Equal([first, second], studio.Document.Graphs.Single().Graph.Nodes.Select(node => node.Id));
                Assert.All(studio.Document.Graphs.Single().Graph.Nodes, node =>
                {
                    Assert.Equal(script.Id, node.ScriptId);
                    Assert.Equal(EDITED, node.Source);
                    Assert.Equal(saved.Ports, node.Ports);
                });
            }

            async Task SaveAndReopen()
            {
                var save = window.MenuBar.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                    .Single(action => Equals(action.Header, "保存"));
                await Assert.IsAssignableFrom<IAsyncRelayCommand>(save.Command).ExecuteAsync(null);
                studio.Attach(ProjectStore.Open(file.Path));
                studio.OpenGraphFile(file.Document.Graphs.Single().Id);
                Render(window);
            }
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task InvalidDraftIsSavedWithoutChangingPortsOrCreatingANode()
    {
        var directory = Directory.CreateTempSubdirectory("vm-draft-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, InternalEditor(directory.FullName));
        var file = ProjectCreationService.Create(directory.FullName,
            ProjectDocument.CreateDefault("脚本草稿") with { Graphs = [new(Guid.NewGuid(), "默认", NodeCatalog.Default())] });
        studio.Attach(file);
        studio.OpenGraphFile(file.Document.Graphs.Single().Id);
        var before = studio.Document;
        try
        {
            window.Show();
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var code = Assert.IsType<CodeEditorView>(panels[WorkbenchPanel.Code]);
            tree.Model.Activate(tree.Model.Visible.Single(row => row.Script));
            Render(window);
            var source = Assert.Single(code.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>());
            source.Text = "draft";
            Assert.True(code.HasUnappliedChanges);
            await studio.FlushScriptAsync();
            Assert.False(code.HasUnappliedChanges);
            var saved = Assert.Single(studio.Document.Scripts);
            Assert.Equal("draft", saved.Source);
            Assert.Equal("draft", File.ReadAllText(Path.Combine(file.DirectoryPath, saved.Path!)));
            Assert.Equal(before.Scripts[0].Ports, saved.Ports);
            await studio.RefreshDiagnosticsAsync();
            Assert.Contains(studio.ConsoleModel.Rows, issue => issue.Error && issue.AssetId == saved.Id);
            Assert.Null(studio.CompilationStatus);
            Assert.False(studio.KeepRunningVersion);
            var option = Assert.IsType<MenuFlyout>(tree.CreateButton.Flyout).Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "C# 脚本")).Items.OfType<MenuItem>().First();
            option.Command!.Execute(null);
            Render(window);
            Assert.Empty(window.OwnedWindows);
            Assert.False(code.HasUnappliedChanges);
            Assert.Contains("[NodeMenu(", source.Text);
            Assert.Equal(before.Graphs.Single().Graph.Nodes.Select(n => n.Id), studio.Document.Graphs.Single().Graph.Nodes.Select(n => n.Id));
            Assert.Equal(before.Scripts.Length + 1, studio.Document.Scripts.Length);
            Assert.Equal(studio.Document.Scripts[^1].Id, tree.Model.Selected?.Id);
        }
        finally
        {
            studio.Attach(file);
            window.Close();
            directory.Delete(true);
        }
    }

    [Fact]
    public void NestedFoldersPromoteTheirContentsAndKeepScriptReferencesStable()
    {
        var document = Sample();
        var original = document;
        var script = document.Graph!.Nodes[0];
        var model = new AssetTreeViewModel();
        model.EditRequested += updated => model.SetContext(document = updated, null);
        model.SetContext(document, null);
        Assert.Equal(["Assets"], model.Visible.Where(row => row.IsRoot).Select(row => row.Name));
        Assert.Equal(3, model.Visible.Count(row => row.Script));
        Assert.All(model.Visible.Where(row => row.Script), row => Assert.Equal(AssetFolders.Root, row.ParentId));
        Assert.Equal(AssetFolders.Root, model.Visible.Single(row => row.Asset?.Kind == AssetKind.Midi).ParentId);
        model.CreateFolder(AssetFolders.Root, "脚本组");
        var folder = model.Selected!.Id;
        model.CreateFolder(folder, "预处理");
        var child = model.Selected!.Id;
        Assert.False(model.CanMove(Row(folder), child));
        Assert.False(model.CanMove(Row(script.Id), AssetFolders.Root));
        model.Move(Row(script.Id), child);
        model.Rename(Row(script.Id), "归一化");
        Assert.Equal("归一化", document.Graph!.Nodes[0].Label);
        Assert.Equal(script.Source, document.Graph.Nodes[0].Source);
        Assert.Equal(child, Row(script.Id).ParentId);
        model.Rename(Row(child), "分频");
        model.Activate(Row(folder));
        Assert.DoesNotContain(model.Visible, row => row.Id == script.Id);
        model.Search = "归一";
        Assert.Equal(["Assets", "脚本组", "分频", "归一化"], model.Visible.Select(row => row.Name));
        model.Search = null;
        Assert.False(Row(folder).Expanded);
        model.Remove(Row(folder));
        Assert.Equal(AssetFolders.Root, Row(child).ParentId);
        model.Remove(Row(child));
        Assert.Equal(AssetFolders.Root, Row(script.Id).ParentId);
        Assert.Empty(document.ScriptFolderIds);
        Assert.Equal(original.Assets, document.Assets);
        Assert.Equal(script, original.Graph!.Nodes[0]);

        AssetTreeRow Row(Guid id) => model.Visible.Single(row => row.Id == id);
    }

    [AvaloniaFact]
    public void NarrowToolbarAndTreeSupportDragDropSearchAndMasterSelection()
    {
        var document = AssetFolders.Create(Sample(), AssetFolders.Root, "配器");
        var folder = document.Folders[0].Id;
        var view = new AssetTreeView();
        var model = view.Model;
        model.EditRequested += updated => model.SetContext(document = updated, null);
        model.SetContext(document, null);
        var window = new Window { Width = 245, Height = 440, Content = view };
        try
        {
            window.Show();
            Render(window);
            CheckTools("创建", "导入文件…", UiLanguage.Get("Refresh"), "切换单栏 / 双栏");
            model.Selected = model.Visible.First(row => row.Script);
            Render(window);
            CheckTools("创建", "导入文件…", UiLanguage.Get("Refresh"), "切换单栏 / 双栏", "添加到节点图");
            model.Selected = null;
            Render(window);

            void CheckTools(params string[] expected)
            {
                var visible = view.Tools.Children.Where(button => button.IsEffectivelyVisible).ToArray();
                Assert.Equal(expected, visible.Select(button => AutomationProperties.GetName(button)));
                Assert.True(view.Tools.Bounds.Height <= 32);
                Assert.All(visible, button =>
                {
                    Assert.True(button.Bounds.Width >= 22);
                    Assert.True(button.Bounds.Right <= view.Tools.Bounds.Width);
                });
            }
            var midi = model.Visible.Single(row => row.Asset?.Kind == AssetKind.Midi);
            var target = model.Visible.Single(row => row.Id == folder);
            var container = Assert.IsType<ListBoxItem>(view.Tree.ContainerFromItem(target));
            var point = container.TranslatePoint(new Rect(container.Bounds.Size).Center, view.Tree)!.Value;
            using DataTransfer transfer = new();
            transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat, midi));
            DragEventArgs drop = new(DragDrop.DropEvent, transfer, view.Tree, point, KeyModifiers.None);
            view.Tree.RaiseEvent(drop);
            Render(window);
            Assert.Equal(DragDropEffects.Move, drop.DragEffects);
            Assert.Equal(folder, document.AssetFolderIds[midi.Id]);
            var audio = model.Visible.Single(row => row.Asset?.Kind == AssetKind.Audio);
            model.Selected = audio;
            Assert.True(model.CanSetMaster);
            model.SetMaster();
            Assert.Equal(audio.Id, document.MasterId);
            Assert.True(model.Selected!.Master);
            Assert.True(model.CanRelink);
            model.Rename(model.Selected!, "混音");
            Assert.Equal("混音", model.Selected!.Name);
            Assert.Equal(audio.Asset!.Path, model.Selected.Asset!.Path);
            Assert.True(model.Visible.Single(row => row.Asset?.Kind == AssetKind.Image).Missing);
            Render(window);
            if (Environment.GetEnvironmentVariable("NANOVIDEO_ASSET_CAPTURE") is { } path)
            {
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(path, PngBitmapEncoderOptions.Default);
            }
            view.Filter.Text = "配器";
            Render(window);
            Assert.Equal(["Assets", "配器", "配器.mid"], model.Visible.Select(row => row.Name));
            model.Remove(model.Visible[^1]);
            Assert.Empty(document.AssetFolderIds);
            Assert.True(File.Exists(audio.Asset.Path));
            view.Filter.Text = null;
            Render(window);
            model.Remove(model.Visible.Single(row => row.Master));
            Assert.Null(document.MasterId);
            Assert.True(File.Exists(audio.Asset.Path));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DoubleClickOnScriptOpensExistingCodePanel()
    {
        var directory = Directory.CreateTempSubdirectory("vm-assets-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, InternalEditor(directory.FullName));
        var graph = new GraphAsset(Guid.NewGuid(), "材质", new([NodeCatalog.Create("Shader", 0, 0)], []));
        var file = ProjectCreationService.Create(directory.FullName,
            ProjectDocument.CreateDefault("脚本") with { Graphs = [graph] });
        studio.Attach(file);
        try
        {
            window.Show();
            window.ShowPanel(WorkbenchPanel.Assets);
            Render(window);
            var panels = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var view = Assert.IsType<AssetTreeView>(panels[WorkbenchPanel.Assets]);
            var shader = Assert.Single(view.Model.Visible, row => row.Script);
            Assert.Equal("Shader", shader.ScriptKind);
            view.Tree.ScrollIntoView(shader);
            Render(window);
            var item = Assert.IsType<ListBoxItem>(view.Tree.ContainerFromItem(shader));
            var center = item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Render(window);
            var editor = Assert.IsType<CodeEditorView>(panels[WorkbenchPanel.Code]);
            Assert.Same(window, TopLevel.GetTopLevel(editor));
            var source = Assert.Single(editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>());
            Assert.Equal(NodeCatalog.Create("Shader", 0, 0).Source, source.Text);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }

    private static StudioHost InternalEditor(string directory)
    {
        var host = new StudioHost(directory);
        host.Configure(host.Settings with { OpenScriptsExternally = false });
        return host;
    }

    private static ProjectDocument Sample()
    {
        var available = typeof(AssetTreeTests).Assembly.Location;
        return ProjectDocument.CreateDefault("素材") with
        {
            Graph = new([NodeCatalog.Create("Code", 0, 0), NodeCatalog.Create("Draw", 0, 0),
                NodeCatalog.Create("Shader", 0, 0)], []),
            Assets = [
                new(Guid.NewGuid(), AssetKind.Audio, available, true) { Alias = "乐团.wav" },
                new(Guid.NewGuid(), AssetKind.Midi, available, true) { Alias = "配器.mid" },
                new(Guid.NewGuid(), AssetKind.Image, "不存在的长文件名_全景插画_第一乐章_夜晚.png", true)
            ]
        };
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var capture = window.CaptureRenderedFrame();
        Assert.NotNull(capture);
    }
}
