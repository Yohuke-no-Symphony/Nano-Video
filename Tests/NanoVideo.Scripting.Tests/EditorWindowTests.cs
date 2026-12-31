using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class EditorWindowTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string SOURCE = """
        using NanoVideo.Scripting;
        using NanoVideo.Core.Scripting;
        [EditorWindowMenu("Tools / Counter", Id = "sample", View = "Counter.axaml")]
        public sealed class Counter : EditorWindow
        {
            private int value;
            public override string SaveState() => value.ToString();
            public override void RestoreState(string input) => value = int.Parse(input);
            public override void CreateGUI(EditorWindowContext ui)
            {
                if (ui.Event.Kind == "slow")
                {
                    System.Threading.Thread.Sleep(2000);
                }
                if (ui.Button("add", "+"))
                {
                    value++;
                }
                var canvas = ui.Canvas("curve", height: 80);
                if (canvas.Event.Kind == "drag")
                {
                    value = (int)canvas.Event.X;
                }
                canvas.Text(value.ToString(), 0, 20, 14, 0xFFFFFFFF);
                ui.Label("title", "Counter");
            }
        }
        """;

    private static ScriptAsset Script(string source = SOURCE) =>
        new(Guid.NewGuid(), "Code", "Tool", source, []) { Path = "Assets/Editor/Tool.cs" };

    [Fact]
    public void InvalidRegistrationReportsOwnerWithoutLoadingTheType()
    {
        var outside = Script() with { Path = "Assets/Tool.cs" };
        Assert.Contains(ProjectScripts.Compile([outside]).Diagnostics, item =>
            item.IsError && item.Id == "VM2040" && item.ScriptId == outside.Id && item.Line > 0);
        var duplicate = Script(SOURCE.Replace("Counter", "Other")) with { Path = "Assets/Editor/Other.cs" };
        Assert.Contains(ProjectScripts.Compile([Script(), duplicate]).Diagnostics, item =>
            item.Id == "VM2040" && item.FilePath == duplicate.Path);
    }

    [Fact]
    public async Task StructuredRowsUseStableKeysAndRejectDuplicateKeysWithinAList()
    {
        var script = Script("""
            using NanoVideo.Scripting;
            [EditorWindowMenu("Tools / Rows", Id = "rows")]
            public sealed class Rows : EditorWindow
            {
                public override void CreateGUI(EditorWindowContext ui)
                {
                    var enabled = ui.Event is { Kind: "rowToggle", Target: "layers", RowKey: "a", RowIndex: 0, Number: 1 };
                    var row = new EditorListRow("a", "Title", "Detail", "Image", enabled, "Open");
                    ui.ListRows("layers", [row]);
                    var second = ui.Event.Kind == "invalid" ? row : new EditorListRow("b", "Other");
                    ui.ReorderRows("ordered", [second, row], dropExtensions: [".png"]);
                    ui.List("empty", []);
                }
            }
            """);
        var project = ProjectScripts.Compile([script]);
        Assert.True(project.Success, project.Message);
        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Tool"), 1);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var instance = Guid.NewGuid();
        Task<ScriptResult> Draw(EditorWindowEvent input) => worker.DrawWindowAsync(new("rows", instance, input),
            snapshot, new(), TimeSpan.FromSeconds(10), true, CancellationToken.None);
        var toggle = await Draw(new("rowToggle", "layers", Number: 1) { RowKey = "a", RowIndex = 0 });
        Assert.True(toggle.Success, toggle.Diagnostics.FirstOrDefault()?.Message);
        var widgets = toggle.Window!.Widgets;
        Assert.Equal(new EditorListRow("a", "Title", "Detail", "Image", true, "Open"), Assert.Single(widgets[0].Rows!));
        Assert.Equal([".png"], widgets[1].DropExtensions!);
        Assert.Null(widgets[1].Items);
        Assert.Empty(widgets[2].Items!);
        var moved = await Draw(new("change", "ordered", Number: 0) { RowKey = "a", RowIndex = 0 });
        Assert.Equal(1, moved.Window!.Widgets[1].Number);
        var invalid = await Draw(new("invalid"));
        Assert.False(invalid.Success);
        Assert.Contains(invalid.Diagnostics, error => error.Message.Contains("ordered/a", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ListDropsCarryReferenceAndRowWithoutChangingSelection()
    {
        var script = Script("""
            using NanoVideo.Scripting;
            [EditorWindowMenu("Tools / Layers", Id = "layers")]
            public sealed class Layers : EditorWindow
            {
                public override void CreateGUI(EditorWindowContext ui)
                {
                    var selected = ui.List("images", ["A", "B"], 1, dropExtensions: ["png", ".PNG", " .webp "]);
                    var motion = ui.ReorderList("motions", [], dropExtensions: [".nvanim"]);
                    ui.List("labels", []);
                    if (ui.Event is { Kind: "drop", AssetId: { } id, ToIndex: var row })
                    {
                        ui.Label("result", $"{ui.Event.Target}/{id}/{row}/{selected}/{motion}");
                    }
                }
            }
            """);
        var project = ProjectScripts.Compile([script]);
        Assert.True(project.Success, project.Message);
        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Tool"), 1);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var instance = Guid.NewGuid();
        foreach (var (target, row) in new[] { ("images", 0), ("motions", -1) })
        {
            var asset = Guid.NewGuid();
            var request = new EditorWindowRequest("layers", instance, new("drop", target, AssetId: asset) { ToIndex = row });
            var result = await worker.DrawWindowAsync(request, snapshot, new(), TimeSpan.FromSeconds(10), true, CancellationToken.None);
            Assert.True(result.Success, result.Diagnostics.FirstOrDefault()?.Message);
            var widgets = result.Window!.Widgets;
            Assert.Equal([".png", ".webp"], widgets[0].DropExtensions!);
            Assert.Equal([".nvanim"], widgets[1].DropExtensions!);
            Assert.Null(widgets[2].DropExtensions);
            Assert.Equal($"{target}/{asset}/{row}/1/-1", widgets[3].Text);
        }
    }

    [Fact]
    public async Task TrustedWorkerKeepsInstancesAndRehydratesOnlyExplicitState()
    {
        var token = CancellationToken.None;
        var script = Script();
        var project = ProjectScripts.Compile([script], token);
        Assert.True(project.Success, project.Message);
        var schema = Assert.Single(ProjectScripts.Compile([script], token).Windows).Value;
        Assert.Equal("Tools/Counter", schema.MenuPath);
        Assert.Equal("Counter.axaml", schema.View);
        Assert.Empty(project.Components);
        Assert.Empty(project.EditorTools);
        Assert.Null(project.Scripts.Single().MenuPath);
        var clips = Enumerable.Range(0, 300).Select(index => new Clip(Guid.NewGuid(), "Title", ClipKind.Text, index, 1)
        {
            Text = new("Test") { Timing = [new(0, 1, 0, .4), new(1, 3, .5, 1)] }
        }).ToArray();
        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Tool") with
        {
            TimelineId = Guid.NewGuid(),
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips }] }
        }, 1);
        var request = new EditorWindowRequest("sample", Guid.NewGuid(), new("click", "add"));
        var timeout = TimeSpan.FromSeconds(10);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        Assert.False((await worker.DrawWindowAsync(request, snapshot, new(), timeout, false, token)).Success);
        var first = await worker.DrawWindowAsync(request, snapshot, new(), timeout, true, token);
        Assert.True(first.Success, first.Diagnostics.FirstOrDefault()?.Message);
        Assert.NotEqual(Environment.ProcessId, first.WorkerProcessId);
        Assert.Equal("1", first.Window!.State);
        var second = await worker.DrawWindowAsync(request, snapshot, new(), timeout, true, token);
        Assert.Equal(first.WorkerProcessId, second.WorkerProcessId);
        Assert.Equal("2", second.Window!.State);
        var elapsed = Stopwatch.StartNew();
        for (var x = 0; x < 40; x++)
        {
            var draw = await worker.DrawWindowAsync(request with { Event = new("drag", "curve", X: x) },
                snapshot, new(), timeout, true, token);
            Assert.Equal(x.ToString(), Assert.Single(draw.Window!.Widgets[1].Drawing!).Text);
        }
        output.WriteLine($"40 worker round trips: {elapsed.Elapsed.TotalMilliseconds:F2} ms");
        await using var replacement = new ScriptWorkerClient();
        replacement.SetProject(project);
        var restored = await replacement.DrawWindowAsync(request with { State = second.Window.State },
            snapshot, new(), timeout, true, token);
        Assert.Equal("3", restored.Window!.State);
        Assert.NotEqual(first.WorkerProcessId, restored.WorkerProcessId);
        var stale = await worker.DrawWindowAsync(request with { InstanceId = Guid.NewGuid() }, snapshot, new(), timeout, true, token);
        Assert.False(stale.Success);
        await Assert.ThrowsAsync<TimeoutException>(() => worker.DrawWindowAsync(request with { Event = new("slow") },
            snapshot, new(), TimeSpan.FromMilliseconds(100), true, token));
        var resumed = await worker.DrawWindowAsync(request with { State = "41" }, snapshot, new(), timeout, true, token);
        Assert.NotEqual(first.WorkerProcessId, resumed.WorkerProcessId);
        Assert.Equal("42", resumed.Window!.State);
    }
}
