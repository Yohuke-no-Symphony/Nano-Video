using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Application.Tests;

public sealed class ProjectDefaultsTests
{
    [Fact]
    public void ImportDefaultsAreAppliedOnceAndSettingsKeepStableAssetIds()
    {
        var root = Directory.CreateTempSubdirectory("nv-settings-");
        try
        {
            var file = ProjectStore.Persist(new(Path.Combine(root.FullName, "Sample.nvproj"), ProjectDocument.CreateDefault("Sample")));
            var original = ProjectStore.Open(file.Path);
            Assert.Equal(5, original.Document.Defaults.ImageSeconds);
            Assert.Equal(1, original.Document.Defaults.TransitionSeconds);
            var defaults = new ProjectDefaults { Image = new() { MaxImageSize = 800 } };
            var source = Path.Combine(root.FullName, "Assets", "First.png");
            File.WriteAllBytes(source, [1, 2, 3]);
            file = AssetDatabase.Refresh(original with { Document = original.Document with { Defaults = defaults } });
            var first = Assert.Single(file.Document.Assets);
            Assert.Equal(800, first.ImportSettings?.MaxImageSize);
            var page = JsonSerializer.SerializeToElement(new { image = new AssetRef<ProjectAsset>(first.Id), key = 16 });
            var values = new SettingsValues().Set("demo.layout", page);
            file = ProjectStore.Persist(file with
            {
                Document = file.Document with
                {
                    Defaults = defaults with { Image = new() { MaxImageSize = 512 } },
                    Settings = values
                }
            });
            File.WriteAllBytes(Path.Combine(root.FullName, "Assets", "Second.png"), [5, 6]);
            file = ProjectStore.Persist(AssetDatabase.Refresh(file));
            var reopened = ProjectStore.Open(file.Path);
            var project = reopened.Document;
            Assert.Equal(800, project.Assets.Single(asset => asset.Id == first.Id).ImportSettings?.MaxImageSize);
            Assert.Equal(512, project.Assets.Single(asset => asset.Id != first.Id).ImportSettings?.MaxImageSize);
            Assert.True(JsonElement.DeepEquals(page, EditorSnapshot.From(project, 0).Settings.Pages["demo.layout"]));
            Assert.True(JsonElement.DeepEquals(page, AssetDatabase.CreateDirectory(reopened).Settings.Pages["demo.layout"]));
            Assert.True(ResourceReferences.IsReferenced(project, first.Id));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
