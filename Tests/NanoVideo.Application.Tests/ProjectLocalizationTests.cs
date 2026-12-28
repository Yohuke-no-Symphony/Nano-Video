using NanoVideo.Application.Projects;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

[Collection(nameof(ProjectLocalizationCollection))]
public sealed class ProjectLocalizationTests : IDisposable
{
    private readonly string originalLanguage = LanguageCatalog.Current;

    [Fact]
    public void SwitchingLanguagesChangesRootLabelsAndErrorsButKeepsPathsAndUserNames()
    {
        var document = AssetFolders.Create(ProjectDocument.CreateDefault("保存"), AssetFolders.AudioRoot, "音频");
        var userFolder = Assert.Single(document.Folders);
        foreach (var pack in LanguageCatalog.Packs)
        {
            LanguageCatalog.Use(pack.LanguageID);
            var folders = AssetFolders.All(document);
            var audio = Assert.Single(folders, folder => folder.Id == AssetFolders.AudioRoot);
            Assert.Equal(pack.Strings["AssetAudio"], audio.Name);
            Assert.Same(userFolder, Assert.Single(folders, folder => folder.Id == userFolder.Id));
            Assert.Equal("Assets/Media/Audio/音频", AssetFolders.RelativePath(document, userFolder.Id));
            Assert.Equal("保存", document.Name);
            var error = Assert.Throws<InvalidDataException>(() => AssetFolders.Create(document, audio.Id, "音频"));
            Assert.Equal(pack.Strings["AssetFolderNameConflict"], error.Message);
            var unsupported = Assert.Throws<NotSupportedException>(() => AssetCatalog.Classify("保存.xyz"));
            Assert.Equal(LanguageCatalog.Format("AssetImportUnsupported", "保存.xyz"), unsupported.Message);
        }
    }

    [Fact]
    public void GeneratedScriptsRecognizeLegacyAndCurrentMenusRegardlessOfUiLanguage()
    {
        LanguageCatalog.Use("ja-JP");
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Gain", "return energy;", []);
        var source = ScriptClassSource.Upgrade(script);
        Assert.Contains("Project Scripts/Gain", source);
        var legacy = source.Replace("Project Scripts/Gain", "工程脚本/Gain");
        var custom = source.Replace("Project Scripts/Gain", "プロジェクトスクリプト/Gain");
        foreach (var pack in LanguageCatalog.Packs)
        {
            LanguageCatalog.Use(pack.LanguageID);
            Assert.True(ScriptClassSource.IsGenerated(source));
            Assert.True(ScriptClassSource.IsGenerated(legacy));
            Assert.False(ScriptClassSource.IsGenerated(custom));
            Assert.Equal(legacy, ScriptClassSource.Upgrade(script with { Source = legacy }));
        }
    }

    public void Dispose()
    {
        LanguageCatalog.Use(originalLanguage);
    }
}
