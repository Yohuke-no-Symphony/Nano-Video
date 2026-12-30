using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class AssetWorkerTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
    private readonly Guid id = Guid.NewGuid();
    private readonly List<AssetReadRequest> reads = [];

    private AssetReader Assets(byte[] data) => new(new([new(id, "data", AssetType.Resource, "Assets/data", Guid.Empty, "Assets")], []),
        request =>
        {
            reads.Add(request);
            return new(data.AsSpan((int)request.Offset, request.Count).ToArray(), data.Length);
        });

    [Fact]
    public async Task ToolReadsOnlyTheRequestedRangesAndReturnsSeparateEditorActions()
    {
        var tool = new ScriptAsset(Guid.NewGuid(), "Code", "Inspect", """
            using System;
            using NanoVideo.Scripting;
            using NanoVideo.Core.Scripting;

            [EditorTool("Project/Inspect")]
            public sealed class Inspect
            {
                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    var reader = snapshot.AssetDatabase;
                    var id = reader.AssetPathToGUID("Assets/data");
                    if (id != selection.ActiveAssetId || reader.ReadBytes(id, 65537, 1)[0] != 8)
                    {
                        throw new InvalidOperationException();
                    }
                    Debug.Log("read");
                    snapshot.Editor.PingObject(id);
                    snapshot.Editor.SelectObjects(selection.AssetIds);
                    snapshot.Editor.OpenAsset(id, 17);
                    snapshot.Editor.RevealInFinder(id);
                    var builder = snapshot.CreateChangeSet();
                    var copy = builder.Assets.CreateAsset("Assets/copy.txt", "written");
                    snapshot.Editor.SelectObject(copy);
                    return builder.Build();
                }
            }
            """, []) { Path = "Assets/Inspect.cs" };
        var build = ProjectScripts.Compile([tool]);
        Assert.True(build.Success, build.Message);
        var bytes = new byte[130000];
        bytes[65537] = 8;
        var assets = Assets(bytes);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Show"), 1);
        var selection = new EditorSelection { ActiveAssetId = id, AssetIds = [id] };
        var denied = await worker.PlanAsync(tool.Id, snapshot, selection, timeout, false, assets: assets);
        Assert.False(denied.Success);
        Assert.Empty(reads);
        var logs = new List<ScriptLog>();
        var result = await worker.PlanAsync(tool.Id, snapshot, selection, timeout, true, onLog: logs.Add, assets: assets);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotEqual(Environment.ProcessId, result.WorkerProcessId);
        Assert.Equal("read", Assert.Single(logs).Message);
        Assert.Equal([EditorActionKind.Ping, EditorActionKind.Select, EditorActionKind.Open,
            EditorActionKind.RevealInFinder, EditorActionKind.Select], result.EditorActions.Select(a => a.Kind));
        Assert.Equal(17, result.EditorActions[2].Line);
        Assert.Equal(Assert.Single(result.Changes!.AssetEdits).Id, result.EditorActions[4].AssetId);
        Assert.Equal(65537, Assert.Single(reads, r => r.Count > 0).Offset);
        Assert.Equal(1, reads.Sum(r => r.Count));
    }

    [Fact]
    public async Task RuntimeReadsMultipleBlocksAndDoesNotExposeEditorMutations()
    {
        var data = new byte[130000];
        data[^1] = 75;
        await using var worker = new ScriptWorkerClient(Assets(data));
        const string SOURCE = """
            var id = frame.AssetDatabase.FindAssets("data")[0];
            frame.PingObject(id);
            return frame.AssetDatabase.ReadAllBytes(id)[^1];
            """;
        for (var index = 0; index < 2; index++)
        {
            var result = await worker.ExecuteAsync(SOURCE, new(index, new(30)), timeout);
            Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
            Assert.Equal(75d, result.Value);
            Assert.Equal(new EditorAction(EditorActionKind.Ping, id), Assert.Single(result.EditorActions));
        }
        Assert.All(reads, read => Assert.InRange(read.Count, 0, 65536));
        const string PREFIX = "return frame.AssetDatabase.ReadAllT";
        var completion = Assert.Single(ScriptLanguage.Complete(PREFIX, PREFIX.Length), item => item.Name == "ReadAllText");
        Assert.Contains("Guid", completion.Description);
        Assert.Contains("string", completion.Description);
    }

    [Fact]
    public async Task AReusedWorkerRefreshesDirectoryMetadataAndRejectsReadersFromTheOldSession()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Read", """
            using System;
            using NanoVideo.Scripting;
            using NanoVideo.Core.Assets;
            using NanoVideo.Core.Scripting;

            [EditorTool("Tools/Read")]
            public sealed class Read
            {
                private static AssetReader previous;

                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    var assets = snapshot.AssetDatabase;
                    var id = assets.AssetPathToGUID("Assets/data");
                    if (previous != null && previous != assets)
                    {
                        try
                        {
                            previous.GetFileSize(id);
                            throw new Exception("Stale reader accepted");
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    }
                    previous = assets;
                    Debug.Log(assets.GetFileSize(id));
                    return EditorChangeSet.Empty(snapshot);
                }
            }
            """, []) { Path = "Assets/Read.cs" };
        var build = ProjectScripts.Compile([script]);
        Assert.True(build.Success, build.Message);
        var first = Assets([0]);
        var logs = new List<ScriptLog>();
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var snapshot = EditorSnapshot.From(ProjectDocument.CreateDefault("Project"), 1);
        foreach (var assets in new[] { first, first, Assets([1, 2]) })
        {
            var result = await worker.PlanAsync(script.Id, snapshot, new(), timeout, true, onLog: logs.Add, assets: assets);
            Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        }
        Assert.Equal(["1", "1", "2"], logs.Select(log => log.Message));
        Assert.Equal(2, reads.Count);
    }

    [Fact]
    public async Task InspectorOnlyPingsAfterTheRegisteredButtonIsClicked()
    {
        var script = InspectorDeclarationTests.Asset(InspectorDeclarationTests.SOURCE);
        var editor = InspectorDeclarationTests.Asset("""
            using NanoVideo.Scripting;

            [CustomEditor(typeof(Curve))]
            public sealed class CurveEditor : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    ui.Default();
                    if (ui.Button("find", "Locate"))
                    {
                        ui.Editor.PingObject(ui.AssetDatabase.AssetPathToGUID("Assets/data"));
                    }
                }
            }
            """) with { Path = "Assets/Custom.cs" };
        var build = ProjectScripts.Compile([script, editor]);
        Assert.True(build.Success, build.Message);
        var schema = build.Components[script.Id];
        var binding = InspectorBinding.ForScript(schema, new(Guid.NewGuid(), script.Id), Guid.NewGuid());
        var request = binding.Request(build.Inspectors.Editor(schema.TypeName));
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        var assets = Assets([]);
        var layout = await worker.InspectAsync(request, timeout, true, assets: assets);
        Assert.Empty(layout.Inspector!.EditorActions);
        var action = await worker.InspectAsync(request with { Action = "find" }, timeout, true, assets: assets);
        Assert.Equal(id, Assert.Single(action.Inspector!.EditorActions).AssetId);
        Assert.Empty(action.Inspector.Changes);
        Assert.False(action.Inspector.ValidFor(request));
        Assert.Empty(reads);
    }
}
