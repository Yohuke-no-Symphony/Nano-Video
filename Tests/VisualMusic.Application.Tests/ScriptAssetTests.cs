using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Tests;

public sealed class ScriptAssetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("vm-scripts-");

    [Theory]
    [InlineData("Code")]
    [InlineData("Draw")]
    [InlineData("Shader")]
    public void LegacyScriptMigratesOnceAndKeepsItsFolderAndRunnableSnapshot(string kind)
    {
        var id = Guid.NewGuid();
        var folder = Guid.NewGuid();
        var path = Path.Combine(root.FullName, "旧工程.vmusic");
        var json = $$"""
            {
              "Name":"旧工程","Width":320,"Height":180,"FrameRate":{"Numerator":24},
              "Folders":[{"Id":"{{folder}}","ParentId":"{{AssetFolders.ScriptRoot}}","Name":"光影"}],
              "ScriptFolderIds":{"{{id}}":"{{folder}}"},
              "Graph":{"Nodes":[
                {"Id":"{{id}}","Kind":"{{kind}}","Label":"光柱","X":42,"Y":84,"Source":"legacy",
                 "Ports":[{"Id":"in","Name":"输入","Type":"Number","IsOutput":false}]}
              ],"Connections":[]}
            }
            """;
        File.WriteAllText(path, json);
        var file = ProjectStore.Open(path);
        Assert.Equal(json, File.ReadAllText(path));
        var document = file.Document;
        Assert.Same(document, ScriptAssets.Normalize(document));
        var asset = Assert.Single(document.Scripts);
        var node = Assert.Single(document.Graph!.Nodes);
        Assert.Equal(id, asset.Id);
        Assert.Equal(id, node.ScriptId);
        Assert.Equal(id, asset.AsNode().Id);
        Assert.Equal(folder, AssetFolders.FolderOf(document, asset));
        Assert.Equal(kind, asset.Kind);
        Assert.Equal("legacy", asset.Source);
        Assert.Equal("输入", Assert.Single(asset.Ports).Name);
        Assert.NotSame(asset.Ports, node.Ports);
        Assert.Equal(42, node.X);
        ProjectStore.Save(file);
        var reopened = ProjectStore.Open(path).Document;
        Assert.Equal(id, Assert.Single(reopened.Scripts).Id);
        var migrated = Assert.Single(reopened.Scripts);
        Assert.Equal(kind == "Shader" ? "Assets/Scripts/光影/光柱.sksl" : "Assets/Scripts/光影/光柱.cs", migrated.Path);
        Assert.Equal(migrated.Source, Assert.Single(reopened.Graph!.Nodes).Source);
        Assert.Equal(migrated.Source, File.ReadAllText(Path.Combine(root.FullName, migrated.Path!)));
        Assert.Contains("legacy", migrated.Source);
        if (kind != "Shader")
        {
            Assert.Contains("NodeMenu(", migrated.Source);
            Assert.Contains("public sealed class", migrated.Source);
        }
        Assert.Equal(folder, reopened.ScriptFolderIds[id]);
    }

    [Fact]
    public void UnusedScriptSurvivesCreationSaveBackupRestoreSaveAsAndTemplateReuse()
    {
        var doc = AssetFolders.Create(ProjectDocument.CreateDefault("独立资产"), AssetFolders.ScriptRoot, "自定义");
        var folder = Assert.Single(doc.Folders).Id;
        var script = Script();
        doc = ScriptAssets.Add(doc, script, AssetFolders.ScriptRoot);
        doc = AssetFolders.MoveScript(doc, script.Id, folder);
        doc = AssetFolders.RenameScript(doc, script.Id, "辉光");
        var file = ProjectCreationService.Create(root.FullName, doc);
        Check(file);
        ProjectStore.Save(file);
        Check(ProjectStore.Open(file.Path));
        var snapshot = ProjectStore.Backup(file, 1);
        var emptied = file with { Document = ScriptAssets.Delete(doc, script.Id) };
        Check(ProjectStore.Restore(emptied, snapshot));
        var copy = ProjectCreationService.Create(root.FullName, doc with { Name = "另存" }, file);
        var catalog = new LibraryCatalog(root.FullName);
        var entry = catalog.SaveTemplate("新模板", file);
        Directory.Delete(file.DirectoryPath, true);
        var created = catalog.CreateProject(entry, root.FullName, "模板实例");
        catalog.Delete(entry);
        Check(ProjectStore.Open(copy.Path));
        Check(ProjectStore.Open(created.Path));

        void Check(ProjectFile project)
        {
            Assert.Null(project.Document.Graph);
            var item = Assert.Single(AssetFolders.Scripts(project.Document));
            Assert.Equal(script.Id, item.Id);
            Assert.Contains(script.Source, item.Source);
            Assert.Contains("NodeMenu(", item.Source);
            Assert.Equal("辉光", item.Label);
            Assert.Equal(folder, AssetFolders.FolderOf(project.Document, item));
        }
    }

    [Fact]
    public void UpdatingOneScriptRefreshesEachInstanceWithoutOverwritingLocalLabelsOrSettings()
    {
        var script = Script();
        var first = Instance(script) with { Source = "stale", Ports = [] };
        var second = Instance(script) with { Label = "末尾", Settings = new() { ["Speed"] = "50" } };
        var link = new Connection(first.Id, "out", second.Id, "in");
        var doc = ScriptAssets.Normalize(ProjectDocument.CreateDefault("复用") with
        {
            Graph = new([first, second], [link]),
            Scripts = [script]
        });
        Assert.Equal(script.Source, doc.Graph!.Nodes[0].Source);
        Assert.Equal(script.Ports, doc.Graph.Nodes[0].Ports);
        Assert.Same(second, doc.Graph.Nodes[1]);
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Delete(doc, script.Id));
        var renamed = AssetFolders.RenameScript(doc, script.Id, "开场");
        var updated = ScriptAssets.Update(renamed, renamed.Scripts[0] with
        {
            Source = "new", Ports = [new("out", "输出", "Number", true)]
        });
        Assert.Equal(["开场", "末尾"], updated.Graph!.Nodes.Select(node => node.Label));
        Assert.All(updated.Graph.Nodes, node =>
        {
            Assert.Equal("new", node.Source);
            Assert.Equal("输出", Assert.Single(node.Ports).Name);
            Assert.NotSame(updated.Scripts[0].Ports, node.Ports);
        });
        Assert.Equal("50", updated.Graph.Nodes[1].Settings["Speed"]);
        Assert.Equal(link, Assert.Single(updated.Graph.Connections));
        Assert.Equal(script.Source, doc.Graph.Nodes[0].Source);
        Assert.Equal(script.Label, doc.Graph.Nodes[0].Label);
        var removed = AssetFolders.Prune(updated with { Graph = new([], []) });
        Assert.Single(removed.Scripts);
        var deleted = ScriptAssets.Delete(removed, script.Id);
        var pasted = updated.Graph.Nodes.Select(node => node with { Id = Guid.NewGuid() }).ToArray();
        var restored = ScriptAssets.Normalize(deleted with { Graph = new(pasted, []) });
        var recovered = Assert.Single(restored.Scripts);
        Assert.Equal(script.Id, recovered.Id);
        Assert.Equal("new", recovered.Source);
        Assert.Equal("输出", Assert.Single(recovered.Ports).Name);
        Assert.All(restored.Graph!.Nodes, node => Assert.Equal(recovered.Id, node.ScriptId));
    }

    [Fact]
    public void GroupKeepsReferencedScriptsOncePerInsertionAndPreservesUnsavedTarget()
    {
        var catalog = new LibraryCatalog(root.FullName);
        var doc = AssetFolders.Create(ProjectDocument.CreateDefault("临时"), AssetFolders.ScriptRoot, "自定义");
        var shared = Script();
        var other = Script() with { Label = "不用" };
        doc = ScriptAssets.Add(doc, shared, doc.Folders[0].Id);
        doc = ScriptAssets.Add(doc, other, AssetFolders.ScriptRoot);
        var first = Instance(shared) with { Label = "实例甲" };
        var second = Instance(shared) with { Label = "实例乙" };
        var graph = new NodeGraph([first, second, Instance(other)], [new(first.Id, "out", second.Id, "in")]);
        var entry = catalog.SaveGroup("光效", null, graph, new HashSet<Guid> { first.Id, second.Id }, doc);
        var package = ProjectStore.Open(entry.Path).Document;
        Assert.Equal(shared.Id, Assert.Single(package.Scripts).Id);
        Assert.Equal(shared.Id, Assert.Single(package.ScriptFolderIds).Key);
        Assert.All(package.Graph!.Nodes, node => Assert.Equal(package.Scripts[0].Source, node.Source));
        Assert.Contains(shared.Source, package.Scripts[0].Source);

        var target = AssetFolders.Create(ProjectDocument.CreateDefault("未保存"), AssetFolders.ScriptRoot, "已有目录");
        target = ScriptAssets.Add(target, shared, target.Folders[0].Id);
        var once = catalog.InsertGroup(entry, null, new([], []), unsaved: target);
        var twice = catalog.InsertGroup(entry, null, once.Graph!, unsaved: once);
        Assert.Equal(target.Name, twice.Name);
        Assert.Equal(2, twice.Folders.Length);
        Assert.Equal(3, twice.Scripts.Length);
        Assert.Equal(3, twice.ScriptFolderIds.Count);
        Assert.Equal(4, twice.Graph!.Nodes.Select(node => node.Id).Distinct().Count());
        Assert.Equal(2, twice.Graph.Connections.Length);
        Assert.Equal(target.Folders[0].Id, twice.ScriptFolderIds[shared.Id]);
        Assert.Equal(shared, twice.Scripts[0]);
        Assert.NotEqual(twice.Scripts[1].Id, twice.Scripts[2].Id);
        foreach (var asset in twice.Scripts.Skip(1))
        {
            Assert.NotEqual(shared.Id, asset.Id);
            Assert.Equal(shared.Label, asset.Label);
            Assert.Equal(twice.Folders[1].Id, twice.ScriptFolderIds[asset.Id]);
            var instances = twice.Graph.Nodes.Where(node => node.ScriptId == asset.Id).ToArray();
            Assert.Equal(["实例甲", "实例乙"], instances.Select(node => node.Label));
            Assert.Contains(new Connection(instances[0].Id, "out", instances[1].Id, "in"), twice.Graph.Connections);
        }
        var changed = ScriptAssets.Update(twice, twice.Scripts[1] with { Source = "custom" });
        Assert.Equal(["custom", "custom", package.Scripts[0].Source, package.Scripts[0].Source], changed.Graph!.Nodes.Select(node => node.Source));
        Assert.Equal(shared.Source, changed.Scripts[0].Source);
        Assert.Equal(package.Scripts[0].Source, ProjectStore.Open(entry.Path).Document.Scripts[0].Source);
    }

    [Fact]
    public void StaleActiveTimelineCannotResurrectDeletedScriptAndOtherTimelinesStillProtectReferences()
    {
        var script = Script();
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("时间轴") with
        {
            Scripts = [script],
            Graph = new([Instance(script)], [])
        });
        var active = project.Document;
        var next = TimelineFiles.Create(active, "副本", active.TimelineId) with { Graph = new([], []) };
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Delete(next, script.Id));

        var removed = ScriptAssets.Delete(active with { Graph = new([], []) }, script.Id);
        Assert.Empty(ScriptAssets.Normalize(removed).Scripts);
        Assert.Empty(Assert.Single(removed.Timelines).Graph!.Nodes);
        var saved = ProjectStore.Persist(project with { Document = removed });
        Assert.Empty(ProjectStore.Open(saved.Path).Document.Scripts);
    }

    [Fact]
    public void BuiltInGraphWithEmbeddedSourcesCanBeImportedWithoutAProject()
    {
        var raw = Script().AsNode() with { ScriptId = null };
        JsonFile.Write(Path.Combine(root.FullName, "NodeGroups", "Builtin", "旧版.json"), new NodeGraph([raw], []));
        var catalog = new LibraryCatalog(root.FullName, root.FullName);
        var doc = catalog.InsertGroup(Assert.Single(catalog.ListGroups()), null, new([], []));
        var copy = Assert.Single(doc.Scripts);
        Assert.NotEqual(raw.Id, copy.Id);
        Assert.Equal(copy.Id, Assert.Single(doc.Graph!.Nodes).ScriptId);
        Assert.Equal(raw.Source, copy.Source);
    }

    [Fact]
    public void InvalidReferencesAndDuplicateIdentifiersFailBeforeMutation()
    {
        var script = Script();
        var doc = ScriptAssets.Add(ProjectDocument.CreateDefault("校验"), script, AssetFolders.ScriptRoot);
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Add(doc, script, AssetFolders.ScriptRoot));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Add(doc, Script(), AssetFolders.AudioRoot));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Update(doc, script with { Kind = "Shader" }));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Normalize(doc with { Scripts = [script, script] }));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Normalize(doc with
        {
            Graph = new([Instance(script) with { Kind = "Draw" }], [])
        }));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Normalize(doc with
        {
            Graph = new([Instance(Script()) with { Source = "" }], [])
        }));
        Assert.Equal(script, Assert.Single(doc.Scripts));
        Assert.Null(doc.Graph);
    }

    private static ScriptAsset Script() => new(Guid.NewGuid(), "Code", "发光", "source",
        [new("in", "输入", "Number", false), new("out", "输出", "Number", true)]);

    private static VisualNode Instance(ScriptAsset script) => script.AsNode() with { Id = Guid.NewGuid() };

    public void Dispose() => root.Delete(true);
}
