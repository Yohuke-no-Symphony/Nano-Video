using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ImportMetadataTests
{
    [Fact]
    public void CancellingIndexPreparationLeavesNoMetadataAndSavedParametersSurviveAnExternalMove()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new("Input", 64, 64, new(24)));
            var path = Path.Combine(file.DirectoryPath, "Assets", "Texture.png");
            File.WriteAllBytes(path, [1]);
            using var cancellation = new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(() =>
            {
                using var pending = ProjectWritePlan.PrepareRefresh(file, true, cancellation.Token,
                    (_, _, _) => cancellation.Cancel());
                pending.Commit();
            });
            Assert.False(File.Exists(path + ".meta"));
            using var refresh = ProjectWritePlan.PrepareRefresh(file, true);
            file = refresh.Commit();
            var settings = new MediaImportSettings { MaxImageSize = 321, BleedTransparentEdges = true };
            var asset = Assert.Single(file.Document.Assets) with
            {
                ImportSettings = settings, ImportProfile = new("image", """{"mode":2}""")
            };
            var draft = file with { Document = file.Document with { Assets = [asset] } };
            var prior = File.ReadAllText(path + ".meta");
            using var index = ProjectWritePlan.PrepareRefresh(draft, reloadDocuments: false);
            draft = index.Commit();
            Assert.Equal(settings, Assert.Single(draft.Document.Assets).ImportSettings);
            Assert.Equal(prior, File.ReadAllText(path + ".meta"));
            file = ProjectStore.Persist(draft);
            Assert.Contains("MaxImageSize", File.ReadAllText(path + ".meta"));
            var moved = Path.Combine(Path.GetDirectoryName(path)!, "New.png");
            File.Move(path, moved);
            File.Move(path + ".meta", moved + ".meta");
            var source = Assert.Single(AssetDatabase.Refresh(file).Document.Assets);
            Assert.Equal(asset.Id, source.Id);
            Assert.Equal(settings, source.ImportSettings);
            Assert.Equal(asset.ImportProfile, source.ImportProfile);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
