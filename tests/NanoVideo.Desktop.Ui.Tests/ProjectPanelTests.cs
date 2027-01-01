using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectPanelTests
{
    [AvaloniaFact]
    public async Task UndoAndRedoMoveRealIncludesAndMetadataAndRestoreOriginalShaderSource()
    {
        var root = Directory.CreateTempSubdirectory("nv-asset-undo-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { OpenScriptsExternally = false, AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        var project = AssetFolders.Create(ProjectDocument.CreateDefault("Lighting"), AssetFolders.Root, "Shared");
        var include = Guid.NewGuid();
        const string original = "#include \"./Common.hlsli\"\n";
        var file = ProjectCreationService.Create(root.FullName, project with
        {
            Scripts = [new(Guid.NewGuid(), "Shader", "Light", original + HlslTemplates.FILTER, [])],
            Resources = [new(include, "Assets/Common.hlsli", "static const float factor = 2;")]
        });
        try
        {
            studio.Attach(file);
            window.Show();
            var tree = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Assets).Body.Content);
            var shader = Path.Combine(file.DirectoryPath, file.Document.Scripts.Single().Path!);
            var old = Path.Combine(file.DirectoryPath, "Assets", "Common.hlsli");
            var moved = Path.Combine(file.DirectoryPath, "Assets", "Shared", "Common.hlsli");
            var metadata = File.ReadAllBytes(old + ".meta");
            tree.Model.Move(tree.Model.Find(include)!, project.Folders.Single().Id);
            Verify(moved, old, "#include \"Shared/Common.hlsli\"\n");
            File.WriteAllText(old, "external");
            var denied = Command("Undo");
            Assert.Single(window.OwnedWindows).Close(1);
            await denied;
            Assert.Equal("external", File.ReadAllText(old));
            File.Delete(old);
            Verify(moved, old, "#include \"Shared/Common.hlsli\"\n");
            await Command("Undo");
            Verify(old, moved, original);
            await Command("Redo");
            Verify(moved, old, "#include \"Shared/Common.hlsli\"\n");
            tree.Model.Rename(tree.Model.Find(project.Folders.Single().Id)!, "Common");
            await Command("Undo");
            Verify(moved, old, "#include \"Shared/Common.hlsli\"\n");
            tree.Model.CreateFolder(AssetFolders.Root, "Generated");
            var folder = Path.Combine(file.DirectoryPath, "Assets", "Generated");
            await Command("Undo");
            Assert.False(Directory.Exists(folder));
            Assert.False(File.Exists(folder + ".meta"));
            await Command("Redo");
            Assert.True(Directory.Exists(folder));
            Assert.True(File.Exists(folder + ".meta"));

            Task Command(string id) => Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(item => item.Id == id).Command)
                .ExecuteAsync(null);

            void Verify(string existing, string absent, string prefix)
            {
                Assert.Equal(existing, tree.Model.Find(include)!.FilePath);
                Assert.Equal(metadata, File.ReadAllBytes(existing + ".meta"));
                Assert.False(File.Exists(absent));
                Assert.False(File.Exists(absent + ".meta"));
                Assert.Equal(prefix + HlslTemplates.FILTER, File.ReadAllText(shader));
                Assert.Equal(File.ReadAllText(shader), studio.Document.Scripts.Single().Source);
            }
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
    [AvaloniaFact]
    public void NestedMixedFolderSupportsSearchAndContextCommandsByType()
    {
        var view = new AssetTreeView();
        var document = AssetFolders.Create(ProjectDocument.CreateDefault("Events"), AssetFolders.Root, "Scenes");
        var shader = Guid.NewGuid();
        var material = Guid.NewGuid();
        var style = Guid.NewGuid();
        var folder = document.Folders.Single().Id;
        document = ScriptAssets.Add(document, new(shader, "Shader", "Glow", HlslTemplates.FILTER, [])
        {
            Path = "Assets/Scenes/Glow.hlsl"
        }, folder);
        document = document with
        {
            Resources =
            [
                new(material, "Assets/Scenes/Glow.nvmat", JsonSerializer.Serialize(new MaterialAsset(material, shader))),
                new(style, "Assets/Scenes/Title.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(style, new())))
            ]
        };
        var model = view.Model;
        model.SetContext(document, null);
        var window = new Window { Width = 340, Height = 480, Content = view };
        try
        {
            window.Show();
            model.TwoColumns = true;
            model.Activate(model.Find(folder)!);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Assets / Scenes", model.Breadcrumb);
            Assert.Equal(3, model.Visible.Length);
            model.Search = "glow t:Material";
            Assert.Equal(material, Assert.Single(model.Visible).Id);
            view.SelectResource(shader);
            Assert.Null(model.Search);
            Assert.Equal(shader, model.Selected!.Id);
            Assert.Equal(material, Assert.Single(model.Selected.ReferencedBy).Id);
            var menu = view.CreateContextMenu();
            Assert.Contains(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("ProjectCreateMaterial")));
            Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("ProjectLinkStyle")));
            var external = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectOpenWith")))
                .Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLanguage.Get("ProjectExternal")));
            (string Command, Guid? Id) dispatched = default;
            view.ResourceCommandRequested += (command, id) => dispatched = (command, id);
            external.Command!.Execute(null);
            Assert.Equal(("External", (Guid?)shader), dispatched);
            view.Tree.SelectedItems!.Add(model.Find(style));
            var batch = view.CreateContextMenu().Items.OfType<MenuItem>().ToArray();
            Assert.Contains(batch, item => Equals(item.Header, UiLanguage.Get("ProjectDuplicate")));
            Assert.DoesNotContain(batch, item => Equals(item.Header, UiLanguage.Get("Rename")));
            model.Selected = null;
            Assert.Contains(view.CreateContextMenu().Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("ProjectCreate")));
            Assert.Equal(folder, model.CurrentFolder);
            Assert.Throws<InvalidDataException>(() => model.RemoveSelection([model.Find(shader)!]));
            Assert.Empty(model.RemoveSelection([model.Find(folder)!]).Resources);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RelocatingIncludesAndShadersPreservesNestedReferencesOnDisk()
    {
        var root = Directory.CreateTempSubdirectory("nv-project-include-");
        try
        {
            var project = AssetFolders.Create(ProjectDocument.CreateDefault("Lighting"), AssetFolders.Root, "Shared");
            var shader = Guid.NewGuid();
            var include = Guid.NewGuid();
            var baseId = Guid.NewGuid();
            project = project with
            {
                Scripts = [new(shader, "Shader", "Light", "#include \"Common.hlsli\"\n" + HlslTemplates.FILTER, [])],
                Resources =
                [
                    new(include, "Assets/Common.hlsli", "#include \"Base.hlsli\""),
                    new(baseId, "Assets/Base.hlsli", "static const float factor = 2;")
                ]
            };
            var file = ProjectCreationService.Create(root.FullName, project);
            var model = new AssetTreeViewModel();
            model.SetContext(file.Document, file);
            model.EditRequested += next =>
            {
                file = file with { Document = AssetOperations.Apply(file, next) };
                model.SetContext(file.Document, file);
            };
            var destination = file.Document.Folders.Single().Id;
            Assert.Throws<InvalidDataException>(() => model.RemoveSelection([model.Find(include)!]));
            model.Move(model.Find(include)!, destination);
            Verify("Shared/Common.hlsli", "../Base.hlsli");
            model.Rename(model.Find(include)!, "Core");
            Verify("Shared/Core.hlsli", "../Base.hlsli");
            model.Move(model.Find(shader)!, destination);
            Verify("Core.hlsli", "../Base.hlsli");
            model.Rename(model.Find(destination)!, "Lighting");
            Verify("Core.hlsli", "../Base.hlsli");
            var reopened = ProjectStore.Open(ProjectStore.Persist(file).Path);
            Assert.Equal("Assets/Lighting/Core.hlsli", reopened.Document.Resources.Single(item => item.Id == include).Path);
            Assert.Equal("Assets/Lighting/Light.hlsl", reopened.Document.Scripts.Single().Path);

            void Verify(string shaderPath, string basePath)
            {
                var item = file.Document.Scripts.Single();
                var helper = file.Document.Resources.Single(resource => resource.Id == include);
                Assert.Equal(item.Source, File.ReadAllText(Path.Combine(file.DirectoryPath, item.Path!)));
                Assert.Equal(helper.Source, File.ReadAllText(Path.Combine(file.DirectoryPath, helper.Path)));
                Assert.Contains($"#include \"{shaderPath}\"", item.Source);
                Assert.Contains($"#include \"{basePath}\"", helper.Source);
                Assert.Contains("factor = 2", ShaderIncludes.Expand(file.Document.Resources, item.Path!, item.Source));
                Assert.True(File.Exists(Path.Combine(file.DirectoryPath, item.Path + ".meta")));
                Assert.True(File.Exists(Path.Combine(file.DirectoryPath, helper.Path + ".meta")));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void CopyingMixedFolderRemapsInternalMaterialAndStyleReferencesAndLeavesOriginalsUnchanged()
    {
        var root = Directory.CreateTempSubdirectory("nv-project-copy-");
        try
        {
            var project = AssetFolders.Create(ProjectDocument.CreateDefault("Lighting"), AssetFolders.Root, "Looks");
            var shader = Guid.NewGuid();
            var material = Guid.NewGuid();
            var style = Guid.NewGuid();
            var folder = project.Folders.Single().Id;
            project = ScriptAssets.Add(project, new(shader, "Shader", "Glow", HlslTemplates.FILTER, []), folder);
            project = project with
            {
                Resources =
                [
                    new(material, "Assets/Looks/Glow.nvmat", JsonSerializer.Serialize(new MaterialAsset(material, shader))),
                    new(style, "Assets/Looks/Heading.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(style, new())))
                ]
            };
            var file = ProjectCreationService.Create(root.FullName, project);
            var model = new AssetTreeViewModel();
            model.SetContext(file.Document, file);
            using var transfer = new AssetTransfer(file);
            var next = transfer.Copy([model.Find(folder)!], AssetFolders.Root, TestContext.Current.CancellationToken);
            transfer.Accept();
            var copiedShader = next.Scripts.Single(item => item.Id != shader);
            var copy = next.Resources.Single(item => item.Extension == ".nvmat" && item.Id != material);
            var appearance = JsonSerializer.Deserialize<MaterialAsset>(copy.Source)!;
            Assert.Equal(copiedShader.Id, appearance.ShaderId);
            Assert.Equal(copy.Id, appearance.Id);
            var heading = next.Resources.Single(item => item.Extension == ".nvstyle" && item.Id != style);
            Assert.Equal(heading.Id, JsonSerializer.Deserialize<TextStyleAsset>(heading.Source)!.Id);
            Assert.Equal(AssetFolders.FolderOf(next, copiedShader), AssetFolders.FolderOf(next, copy));
            Assert.NotEqual(folder, AssetFolders.FolderOf(next, copy));
            Assert.Equal(shader, JsonSerializer.Deserialize<MaterialAsset>(next.Resources.Single(r => r.Id == material).Source)!.ShaderId);
            Assert.True(File.Exists(Path.Combine(file.DirectoryPath, copy.Path + ".meta")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void CreatingAFolderHonorsExistingUnscannedFilesAndOrphanMetadata()
    {
        var root = Directory.CreateTempSubdirectory("nv-project-occupied-");
        try
        {
            var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Occupied"));
            var occupied = Path.Combine(file.DirectoryPath, "Assets", "Occupied");
            var next = AssetFolders.Create(file.Document, AssetFolders.Root, "Occupied");
            Directory.CreateDirectory(occupied);
            Assert.Throws<IOException>(() => AssetOperations.Apply(file, next));
            Directory.Delete(occupied);
            File.WriteAllText(occupied + ".meta", "existing");
            Assert.Throws<IOException>(() => AssetOperations.Apply(file, next));
            Assert.False(Directory.Exists(occupied));
            Assert.Equal("existing", File.ReadAllText(occupied + ".meta"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void AConflictingDestinationDoesNotPartiallyMoveFilesOrSidecars()
    {
        var root = Directory.CreateTempSubdirectory("nv-project-conflict-");
        try
        {
            var project = AssetFolders.Create(ProjectDocument.CreateDefault("Looks"), AssetFolders.Root, "Elsewhere");
            var file = ProjectCreationService.Create(root.FullName, project with
            {
                Resources = [new(Guid.NewGuid(), "Assets/One.hlsli"), new(Guid.NewGuid(), "Assets/Two.hlsli")]
            });
            var model = new AssetTreeViewModel();
            model.SetContext(file.Document, file);
            model.EditRequested += next => AssetOperations.Apply(file, next);
            var conflict = Path.Combine(file.DirectoryPath, "Assets/Elsewhere/Two.hlsli");
            File.WriteAllText(conflict, "external");
            var rows = file.Document.Resources.Select(resource => model.Find(resource.Id)!).ToArray();
            Assert.Throws<IOException>(() => model.Move(rows, project.Folders.Single().Id));
            Assert.Equal("external", File.ReadAllText(conflict));
            Assert.All(rows, row =>
            {
                Assert.True(File.Exists(row.FilePath));
                Assert.True(File.Exists(row.FilePath + ".meta"));
            });
        }
        finally
        {
            root.Delete(true);
        }
    }
}
