using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo;

internal static class FixtureMedia
{
    // Generated media starts in the test's temporary directory. Import it before the project is read or saved.
    public static ProjectFile Create(string directory, ProjectDocument document)
    {
        var path = ProjectCreationService.Target(directory, document.Name);
        return ProjectStore.Persist(TimelineFiles.Prepare(Stage(new(path, document))));
    }

    public static ProjectFile Stage(ProjectFile file)
    {
        var document = file.Document;
        var copies = document.Assets.Select(asset =>
        {
            if (!Path.IsPathFullyQualified(asset.Path))
            {
                return asset;
            }
            var folder = AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, asset));
            return AssetCatalog.Bind(file.DirectoryPath, asset, asset.Path, folder);
        }).ToArray();
        return file with { Document = document with { Assets = copies } };
    }

    public static ProjectAsset Import(string directory, string path)
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetCatalog.Classify(path), Path.GetFileName(path));
        return AssetCatalog.Bind(directory, asset, path);
    }

    public static string Resolve(ProjectFile file, ProjectAsset asset) =>
        AssetCatalog.Resolve(file, file.Document.Assets.Single(item => item.Id == asset.Id));
}
