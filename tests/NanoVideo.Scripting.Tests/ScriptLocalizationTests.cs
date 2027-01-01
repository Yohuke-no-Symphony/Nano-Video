using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Scripting.Tests;

[Collection(nameof(ScriptLocalizationCollection))]
public sealed class ScriptLocalizationTests
{
    [Fact]
    public async Task CachedWarningsAndWorkerFailuresUseTheRequestLanguage()
    {
        const string SOURCE = """
            if (frame.FrameIndex == 1)
            {
                return double.NaN;
            }
            if (frame.FrameIndex == 2)
            {
                throw new InvalidOperationException("ScriptInvalidOutput");
            }
            return DateTime.UtcNow.Second;
            """;
        var original = LanguageCatalog.Current;
        var analysis = ScriptLanguage.Analyze(SOURCE);
        var warning = Assert.Single(analysis.Diagnostics, diagnostic => diagnostic.Id == "VM2004");
        await using var worker = new ScriptWorkerClient();
        Task<ScriptResult> Evaluate(int index) => worker.ExecuteAsync(SOURCE, new FrameContext(index, new(60)),
            TimeSpan.FromSeconds(20));
        try
        {
            foreach (var pack in LanguageCatalog.Packs)
            {
                LanguageCatalog.Use(pack.LanguageID);
                Assert.Equal(pack.Strings["ScriptUnstableEvaluation"], warning.Message);
                var result = await Evaluate(0);
                Assert.Equal(warning.Message, Assert.Single(result.Diagnostics, item => item.Id == "VM2004").Message);
                var error = Assert.Single((await Evaluate(1)).Diagnostics);
                Assert.Equal("VM1001", error.Id);
                Assert.Equal(pack.Strings["ScriptInvalidOutput"], error.Message);
                Assert.Equal("ScriptInvalidOutput", Assert.Single((await Evaluate(2)).Diagnostics).Message);
            }
        }
        finally
        {
            LanguageCatalog.Use(original);
        }
    }
}
