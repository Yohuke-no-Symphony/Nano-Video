using NanoVideo.Application.Projects;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;

namespace NanoVideo.Export.Tests;

[Collection(nameof(ExportLocalizationCollection))]
public sealed class WorkerLocalizationTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task WorkerReportsInvalidDimensionsInTheSelectedLanguage(string language)
    {
        var original = LanguageCatalog.Current;
        var root = Directory.CreateTempSubdirectory("nv-export-language-");
        try
        {
            LanguageCatalog.Use(language);
            var clip = new Clip(Guid.NewGuid(), "背景", ClipKind.Shape, 0, 1) { Shape = new() };
            var track = new Track(Guid.NewGuid(), "图层", TrackKind.Standard) { Clips = [clip] };
            var document = new ProjectDocument("测试", 321, 180, new(30))
            {
                Sequence = new() { Tracks = [track] }
            };
            var file = new ProjectFile(Path.Combine(root.FullName, "test.nvproj"), document);
            var output = Path.Combine(root.FullName, "test.mp4");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => VideoExport.RunAsync(file, output, timeout.Token));
            Assert.Equal(LanguageCatalog.Get("ExportInvalidDimensionsOrRange"), error.Message);
            Assert.False(File.Exists(output));
            Assert.Empty(root.GetDirectories(".nanovideo-*"));
        }
        finally
        {
            LanguageCatalog.Use(original);
            root.Delete(true);
        }
    }
}
