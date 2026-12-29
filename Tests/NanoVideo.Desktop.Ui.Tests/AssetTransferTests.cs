using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AssetTransferTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-transfer-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryImportTracksOnlyOwnedFilesAndRollsBackWithoutDeletingOriginals(bool linkAudio)
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("混合导入"));
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        var local = Directory.CreateDirectory(Path.Combine(assets, "已在工程内")).FullName;
        var localMedia = Path.Combine(local, "节奏.wav");
        File.WriteAllText(localMedia, "original");
        var external = Directory.CreateDirectory(Path.Combine(root.FullName, "镜头")).FullName;
        var audio = Path.Combine(external, "音乐.wav");
        var note = Path.Combine(external, "说明.txt");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(note, "notes");
        var orphan = Path.Combine(assets, "镜头.meta");
        File.WriteAllText(orphan, "external");
        var before = Directory.GetFileSystemEntries(assets, "*", SearchOption.AllDirectories).Order().ToArray();
        using (var transfer = new AssetTransfer(file))
        {
            var project = transfer.Import([local, external], AssetFolders.Root, new() { LinkAudio = linkAudio },
                TestContext.Current.CancellationToken);
            var folder = Assert.Single(transfer.CreatedDirectories);
            Assert.Equal(Path.Combine(assets, "镜头 2"), folder);
            Assert.Equal(2, project.Assets.Length);
            var media = Assert.Single(project.Assets, item => item.Name == "音乐.wav");
            Assert.Equal(linkAudio, media.Linked);
            Assert.Equal(localMedia, AssetCatalog.Resolve(file, Assert.Single(project.Assets, item => item.Name == "节奏.wav")));
            Assert.Equal(linkAudio ? 1 : 2, transfer.CreatedPaths.Count);
            Assert.All(transfer.CreatedPaths, path => Assert.Equal(folder, Path.GetDirectoryName(path)));
            Assert.All(transfer.CreatedPaths, path => Assert.True(File.Exists(path + ".meta")));
        }
        Assert.Equal(before, Directory.GetFileSystemEntries(assets, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal("original", File.ReadAllText(localMedia));
        Assert.Equal("external", File.ReadAllText(orphan));
        Assert.Equal("audio", File.ReadAllText(audio));
        Assert.Equal("notes", File.ReadAllText(note));
    }

    public void Dispose() => root.Delete(true);
}
