using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class InspectorPreviewTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);
    private static readonly AssetInfo asset = new(Guid.NewGuid(), "Pulse", AssetType.DataAsset,
        "Assets/Pulse.nvasset", Guid.Empty, "Assets") { DataType = "example.pulse" };
    private const string EDITOR = """
        using NanoVideo.Scripting;

        [CustomEditor(typeof(Pulse))]
        public sealed class Editor : IInspectorEditor, IInspectorPreview
        {
            private int clicks;

            public void Build(InspectorContext ui) => ui.Field("seconds");

            public void Draw(InspectorPreviewContext preview)
            {
                var input = preview.Canvas.Event;
                if (input.Kind == "down")
                {
                    clicks++;
                }
                if (input.Kind == "bad")
                {
                    preview.Duration = double.NaN;
                }
                if (input.Kind == "image")
                {
                    preview.Canvas.Image(preview.AssetId, 0, 0, 1, 1);
                }
                if (input.Kind == "slow")
                {
                    System.Threading.Thread.Sleep(10000);
                }
                preview.Canvas.Text(clicks.ToString(), input.X, input.Y, 12, "WorkbenchText");
            }
        }
        """;

    private static ScriptAsset Sample(string path)
    {
        using var stream = typeof(InspectorPreviewTests).Assembly.GetManifestResourceStream(
            $"PreviewSample.{Path.GetFileName(path)}")!;
        using var reader = new StreamReader(stream);
        return new(Guid.NewGuid(), "Code", path, reader.ReadToEnd(), []) { Path = path };
    }

    private static ProjectScripts Compile(string? editor = null)
    {
        var source = Sample("Assets/Editor/PulsePreview.cs");
        var scripts = ProjectScripts.Compile([Sample("Assets/Pulse.cs"), source with { Source = editor ?? source.Source }]);
        Assert.True(scripts.Success, scripts.Message);
        return scripts;
    }

    private static AssetReader Assets(double seconds)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new DataAssetDocument(asset.DataType!,
            JsonSerializer.SerializeToElement(new { seconds })));
        return new(new([asset], []), request =>
            new(data.AsSpan((int)request.Offset, request.Count).ToArray(), data.Length));
    }

    [Fact]
    public async Task ExampleReadsTypedAssetsHandlesPlaybackAndNeverWritesTheProject()
    {
        var scripts = Compile();
        Assert.True(scripts.PreviewFor(asset) is { Executable: false, Preview: true });
        Assert.Null(scripts.PreviewFor(asset with { DataType = "other" }));
        Assert.Null(scripts.PreviewFor(asset with { Missing = true }));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(scripts);
        var request = new InspectorPreviewRequest(Guid.NewGuid(), asset.Id, 180, 0, true,
            new("drag", X: 750) { Button = "Left" }) { Width = 320, FrameRate = new(30000, 1001) };
        var reader = Assets(4);
        var denied = await worker.DrawPreviewAsync(request, reader, timeout, false);
        Assert.Equal("VM2013", Assert.Single(denied.Diagnostics).Id);
        var missing = await worker.DrawPreviewAsync(request, AssetReader.Empty, timeout, true);
        Assert.False(missing.Success);
        Assert.Equal(0, worker.WorkerStartCount);
        var result = await worker.DrawPreviewAsync(request, reader, timeout, true);
        Assert.True(result.Success, result.Diagnostics.FirstOrDefault()?.Message);
        var frame = Assert.IsType<InspectorPreviewFrame>(result.Preview);
        Assert.Equal(4, frame.Duration);
        Assert.Equal(3, frame.Seek);
        Assert.False(frame.Playing);
        Assert.Equal(705, frame.Drawing.Single(item => item.Kind == "ellipse").X);
        Assert.Empty(result.EditorActions);
        Assert.Null(result.Changes);
        Assert.Null(result.Inspector);
        var wheel = await worker.DrawPreviewAsync(request with
        {
            Position = 3, Event = new("wheel", Delta: 1)
        }, reader, timeout, true);
        Assert.Equal(3 + 1001d / 30000, wheel.Preview!.Seek);
        var right = await worker.DrawPreviewAsync(request with
        {
            Event = new("drag", X: 250) { Button = "Right" }
        }, reader, timeout, true);
        Assert.Null(right.Preview!.Seek);
        Assert.False((await worker.DrawPreviewAsync(request with { Zoom = 0 }, reader, timeout, true)).Success);
        var second = await worker.DrawPreviewAsync(request with
        {
            Position = 3, IsPlaying = false, Event = new("key", Key: "Space")
        }, Assets(6), timeout, true);
        Assert.True(second.Success, second.Diagnostics.FirstOrDefault()?.Message);
        Assert.Equal(6, second.Preview!.Duration);
        Assert.True(second.Preview.Playing);
        Assert.Equal(1, worker.WorkerStartCount);
    }

    [Fact]
    public async Task PersistentInstancesAreIsolatedAndReplacedOnReload()
    {
        var scripts = Compile(EDITOR);
        Assert.True(scripts.PreviewFor(asset) is { Executable: true, Preview: true });
        await using var first = new ScriptWorkerClient();
        await using var second = new ScriptWorkerClient();
        first.SetProject(scripts);
        second.SetProject(scripts);
        var reader = Assets(4);
        var request = new InspectorPreviewRequest(Guid.NewGuid(), asset.Id, 180, 0, false, new("down"));
        var click = await first.DrawPreviewAsync(request, reader, timeout, true);
        Assert.Equal("1", Assert.Single(click.Preview!.Drawing).Text);
        request = request with { Event = new() };
        var refresh = await first.DrawPreviewAsync(request, reader, timeout, true);
        Assert.Equal("1", Assert.Single(refresh.Preview!.Drawing).Text);
        var other = request with { InstanceId = Guid.NewGuid() };
        var rejected = await first.DrawPreviewAsync(other, reader, timeout, true);
        Assert.False(rejected.Success);
        var separate = await second.DrawPreviewAsync(other, reader, timeout, true);
        Assert.Equal("0", Assert.Single(separate.Preview!.Drawing).Text);
        Assert.NotEqual(click.WorkerProcessId, separate.WorkerProcessId);
        first.SetProject(Compile(EDITOR.Replace("int clicks;", "int clicks = 5;")));
        var replacement = await first.DrawPreviewAsync(request, reader, timeout, true);
        Assert.Equal("5", Assert.Single(replacement.Preview!.Drawing).Text);
    }

    [Fact]
    public async Task InvalidFramesAndCancelledCallsCannotReplaceTheCanvas()
    {
        var scripts = Compile(EDITOR);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(scripts);
        var reader = Assets(4);
        var request = new InspectorPreviewRequest(Guid.NewGuid(), asset.Id, 180, 0, false, new());
        foreach (var kind in new[] { "bad", "image" })
        {
            var result = await worker.DrawPreviewAsync(request with { Event = new(kind) }, reader, timeout, true);
            Assert.False(result.Success);
            Assert.Null(result.Preview);
            Assert.Equal("VM2034", Assert.Single(result.Diagnostics).Id);
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            worker.DrawPreviewAsync(request with { Event = new("slow") }, reader, timeout, true, stop.Token));
        var recovered = await worker.DrawPreviewAsync(request, reader, timeout, true);
        Assert.True(recovered.Success);
        Assert.Equal(2, worker.WorkerStartCount);
    }
}
