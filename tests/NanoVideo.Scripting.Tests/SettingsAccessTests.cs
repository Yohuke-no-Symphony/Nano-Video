using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class SettingsAccessTests
{
    [Fact]
    public async Task RenderWorkersKeepIndependentSettingsSnapshotsWithoutRecompiling()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "SettingsReader", """
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            [ProjectSettings("Demo/Subtitles/Layout", Id = "demo.layout")]
            public sealed class Layout
            {
                [Input("limit", "Column limit")] public int MaxColumns { get; set; } = 20;
            }
            [NodeMenu("Demo/Columns")]
            public sealed class SettingsReader
            {
                [Output("result", "Result")] public double Result { get; set; }
                public void Evaluate(FrameContext frame) => Result = frame.GetSettings<Layout>().MaxColumns;
            }
            """, []) { Path = "Assets/SettingsReader.cs" };
        var compiled = ProjectScripts.Compile([script]);
        Assert.True(compiled.Success, compiled.Message);
        static AssetReader Assets(int limit) => new(AssetDirectory.Empty with
        {
            Settings = new SettingsValues().Set("demo.layout", JsonSerializer.SerializeToElement(new { limit }))
        });
        await using var export = new ScriptWorkerClient(Assets(16));
        await using var preview = new ScriptWorkerClient(Assets(42));
        await using var empty = new ScriptWorkerClient();
        var frame = new FrameContext(0, new(30));
        foreach (var (worker, expected) in new[] { (export, 16), (preview, 42), (empty, 20), (export, 16) })
        {
            worker.SetProject(compiled);
            var value = await worker.ExecuteAsync("", frame, TimeSpan.FromSeconds(20), scriptId: script.Id);
            Assert.True(value.Success, value.Diagnostics.FirstOrDefault()?.Message);
            Assert.Equal(expected, value.Value);
        }
    }
}
