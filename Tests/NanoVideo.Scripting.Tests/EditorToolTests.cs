using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting.Tests;

public sealed class EditorToolTests
{
    private const string TOOL = """
        using System;
        using System.Linq;
        using NanoVideo.Core.Projects;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;
        using Command = NanoVideo.Scripting.EditorToolAttribute;

        namespace Show;

        public sealed class EditorToolAttribute(string name) : Attribute;

        [EditorTool("Local/Unrelated")]
        public class Unrelated;

        [Command(" Batch / Edit titles ")]
        public sealed class EditTitles
        {
            public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
            {
                Debug.Log(selection.Time);
                var changes = new EditorChangeSet(snapshot.Revision, snapshot.TimelineId);
                if (selection.ClipIds.Length == 0)
                {
                    return changes;
                }
                var clip = snapshot.Clips.Single(clip => clip.Id == selection.ClipIds[0]);
                return changes with
                {
                    TextChanges = [new(clip.Id, Environment.ProcessId + ":" + clip.Text)],
                    Bindings = [new(new(clip.Id, nameof(ClipTransform.Opacity)),
                        new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .75 })]
                };
            }
        }
        """;

    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GeneratedToolPlansTwelveChapterTitlesInOrderWithEntranceKeysWithoutEditingTheHost()
    {
        var name = ScriptLanguage.NextClassName("EditorTool", []);
        var script = Tool(ScriptLanguage.CreateClass("EditorTool", name, Guid.NewGuid(), "MyShow.Tools"));
        Assert.Equal("ChapterTitles2", ScriptLanguage.NextClassName("EditorTool", [script]));
        var compiled = ProjectScripts.Compile([script]);
        Assert.True(compiled.Success, compiled.Message);
        var descriptor = Assert.Single(compiled.EditorTools).Value;
        Assert.Equal("MyShow.Tools.ChapterTitles", descriptor.TypeName);
        Assert.Equal("Project Scripts/ChapterTitles", descriptor.MenuPath);
        var chapters = Enumerable.Range(0, 12).Select(index => new TimelineMarker(
            Guid.NewGuid(), $"标题 {index + 1}", index == 0 ? 0 : index * 4 - 3.75, MarkerKind.Chapter)).ToArray();
        var project = Project() with
        {
            Sequence = new()
            {
                Markers = [new(Guid.NewGuid(), "Ignore", 2, MarkerKind.Point), .. chapters.Reverse()]
            }
        };
        var snapshot = EditorSnapshot.From(project, 1001);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(compiled);
        var result = await worker.PlanAsync(script.Id, snapshot, new(), timeout, true);
        Assert.True(result.Success, Message(result));
        var changes = Assert.IsType<EditorChangeSet>(result.Changes);
        Assert.True(changes.IsValidFor(snapshot));
        Assert.False(changes.IsValidFor(snapshot with { Revision = 1002 }));
        Assert.False(changes.IsValidFor(snapshot with { TimelineId = Guid.NewGuid() }));
        var track = Assert.Single(changes.AddTracks);
        Assert.Equal(12, changes.AddClips.Length);
        Assert.Equal(12, changes.AddClips.Select(add => add.Clip.Id).Distinct().Count());
        for (var i = 0; i < chapters.Length; i++)
        {
            var add = changes.AddClips[i];
            Assert.Equal(track.Id, add.TrackId);
            Assert.Equal(ClipKind.Text, add.Clip.Kind);
            Assert.Equal(chapters[i].Name, add.Clip.Text?.Content);
            Assert.Equal(chapters[i].Start, add.Clip.Start);
            Assert.Equal(i == 0 ? .25 : 3, add.Clip.Duration.TotalSeconds);
            var curve = Assert.Single(add.Clip.Curves);
            Assert.Equal(nameof(ClipTransform.Opacity), curve.Property);
            Assert.Equal(0, curve.Evaluate(0));
            Assert.Equal(1, curve.Evaluate(add.Clip.Duration));
            Assert.InRange(curve.Keys[1].Time, 0, add.Clip.Duration);
        }
        Assert.Empty(project.Sequence.Tracks);
        Assert.Empty(snapshot.Tracks);
        Assert.Empty(changes.TextChanges);
        Assert.Empty(changes.Bindings);
        var logs = new List<ScriptLog>();
        var empty = await worker.PlanAsync(script.Id, snapshot with { Markers = [] }, new(), timeout, true, onLog: logs.Add);
        Assert.True(empty.Success, Message(empty));
        Assert.Empty(Assert.IsType<EditorChangeSet>(empty.Changes).AddTracks);
        Assert.Empty(empty.Changes.AddClips);
        Assert.Equal("Warning", Assert.Single(logs).Level);
        Assert.Contains("chapter", logs[0].Message);
    }

    [Fact]
    public async Task AliasedToolAndOrdinaryScriptsCoexistOnDiskAndInTheWorkerWithoutLoadingTheAssemblyInTheHost()
    {
        var tool = Tool(TOOL);
        var node = new ScriptAsset(Guid.NewGuid(), "Code", "Legacy", "return energy;", []);
        var component = Tool(ScriptLanguage.DefaultSource("Component")) with { Label = "Pulse", Path = "Assets/Mixed/Pulse.cs" };
        var compiled = ProjectScripts.Compile([tool, node, component]);
        Assert.True(compiled.Success, compiled.Message);
        var cached = ProjectScripts.Compile([tool, node, component]);
        Assert.True(cached.FromCache);
        Assert.Equal(Assert.Single(compiled.EditorTools), Assert.Single(cached.EditorTools));
        var schema = cached.EditorTools[tool.Id];
        Assert.Equal("Show.EditTitles", schema.TypeName);
        Assert.Equal("Batch/Edit titles", schema.MenuPath);
        Assert.Equal(tool.Path, schema.Path);
        Assert.True(cached.Analysis(tool.Id).IsEditorTool);
        Assert.True(ScriptLanguage.Analyze(TOOL).IsEditorTool);
        Assert.Equal(component.Id, Assert.Single(cached.Components).Key);
        Assert.False(cached.Scripts[0].IsNode);
        Assert.Empty(cached.Scripts[0].Ports);
        Assert.True(cached.Scripts[1].IsNode);
        var project = Project();
        var snapshot = EditorSnapshot.From(project, 5);
        Assert.DoesNotContain("private/media", JsonSerializer.Serialize(snapshot));
        var clip = Assert.Single(snapshot.Clips);
        var selection = new EditorSelection(clip.TrackId, [clip.Id], 1.25);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(cached);
        var logs = new List<ScriptLog>();
        var result = await worker.PlanAsync(tool.Id, snapshot, selection, timeout, true, onLog: logs.Add);
        Assert.True(result.Success, Message(result));
        var changes = Assert.IsType<EditorChangeSet>(result.Changes);
        var edit = Assert.Single(changes.TextChanges);
        Assert.Equal(clip.Id, edit.ClipId);
        Assert.EndsWith(":Original", edit.Text);
        Assert.NotEqual($"{Environment.ProcessId}:Original", edit.Text);
        Assert.Equal("Original", project.Sequence.Tracks[0].Clips[0].Text?.Content);
        var binding = Assert.Single(changes.Bindings);
        Assert.Equal(new(clip.Id, nameof(ClipTransform.Opacity)), binding.Target);
        Assert.Equal(.75, binding.Driver.Value.Scalar);
        var log = Assert.Single(logs);
        Assert.Equal(project.TimelineId, log.TimelineId);
        Assert.Equal(75, log.FrameIndex);
        Assert.Equal(tool.Id, log.ScriptId);
        Assert.Equal(tool.Path, log.Path);
        Assert.Equal("Debug.Log(selection.Time);", TOOL.Split('\n')[log.Line - 1].Trim());
        Assert.Equal(3d, (await worker.ExecuteAsync("", new(0, new(60)), 3, timeout, scriptId: node.Id)).Value);
        var frame = await worker.ExecuteComponentAsync(component.Id, new(0, new(60)),
            new(Guid.NewGuid(), clip.Id), timeout, true);
        Assert.Equal(new PropertyValue(1, 1), frame.ComponentOutputs["scale"]);
        var empty = await worker.PlanAsync(tool.Id, snapshot, new(), timeout, true);
        Assert.True(empty.Success, Message(empty));
        Assert.Empty(Assert.IsType<EditorChangeSet>(empty.Changes).TextChanges);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "NanoVideo.Project");
    }

    [Fact]
    public async Task UntrustedToolInvalidSelectionsAndWrongEntryPointsNeverRunPlan()
    {
        var tool = Tool(TOOL);
        var snapshot = EditorSnapshot.From(Project(), 99);
        var compiled = ProjectScripts.Compile([tool]);
        Assert.True(compiled.Success, compiled.Message);
        await using var worker = new ScriptWorkerClient();
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        worker.SetProject(compiled);
        var denied = await worker.PlanAsync(tool.Id, snapshot, new(), timeout, false);
        Assert.Equal("VM2013", Assert.Single(denied.Diagnostics).Id);
        var missing = await worker.PlanAsync(Guid.NewGuid(), snapshot, new(), timeout, true);
        Assert.Equal("VM2022", Assert.Single(missing.Diagnostics).Id);
        var node = await worker.ExecuteAsync("", new(0, new(60)), timeout, scriptId: tool.Id);
        Assert.Equal("VM2022", Assert.Single(node.Diagnostics).Id);
        var raw = await worker.ExecuteAsync(TOOL, new(0, new(60)), timeout);
        Assert.Contains(raw.Diagnostics, issue => issue.Id == "VM2022");
        var component = await worker.ExecuteComponentAsync(tool.Id, new(0, new(60)),
            new(Guid.NewGuid(), Guid.NewGuid()), timeout, true);
        Assert.Equal("VM2011", Assert.Single(component.Diagnostics).Id);
        var clip = Assert.Single(snapshot.Clips);
        EditorSelection[] invalid =
        [
            new(Guid.NewGuid()), new(ClipIds: [Guid.NewGuid()]), new(ClipIds: [clip.Id, clip.Id]),
            new(Time: double.NaN), new(Time: -1), new(Time: double.MaxValue)
        ];
        foreach (var selection in invalid)
        {
            var result = await worker.PlanAsync(tool.Id, snapshot, selection, timeout, true);
            Assert.Equal("VM2024", Assert.Single(result.Diagnostics).Id);
            Assert.Null(result.Changes);
        }
        Assert.Empty(logs);
    }

    [Fact]
    public void CustomAttributeWithTheSameFullyQualifiedNameCannotBecomeAnEditorTool()
    {
        var impostor = Tool("""
            namespace NanoVideo.Scripting;
            public sealed class EditorToolAttribute(string label) : System.Attribute;
            [EditorTool("Unrelated")]
            public class Unrelated;
            """);
        var build = ProjectScripts.Compile([impostor]);
        Assert.True(build.Success, build.Message);
        Assert.Empty(build.EditorTools);
        Assert.Empty(build.Components);
        Assert.False(Assert.Single(build.Scripts).IsNode);
    }

    [Theory]
    [InlineData("public EditorChangeSet Plan", "public static EditorChangeSet Plan", "VM2021")]
    [InlineData("public EditorChangeSet Plan", "private EditorChangeSet Plan", "VM2021")]
    [InlineData("EditorSelection selection", "ref EditorSelection selection", "VM2021")]
    [InlineData("public EditorChangeSet Plan", "public object Plan", "VM2021")]
    [InlineData("public sealed class EditTitles", "public abstract class EditTitles", "VM2020")]
    [InlineData("[Command(", "[NodeMenu(\"Test\")][Command(", "VM2020")]
    [InlineData("[Command(", "[ComponentMenu(\"Test\")][Command(", "VM2020")]
    [InlineData(" Batch / Edit titles ", "Batch//Titles", "VM2020")]
    public void ReportsInvalidEntriesAndPlanSignaturesAtTheDeclaration(string from, string to, string expected)
    {
        var tool = Tool(TOOL.Replace(from, to));
        var build = ProjectScripts.Compile([tool]);
        var issue = Assert.Single(build.Diagnostics, item => item.Id == expected && item.IsError && item.ScriptId == tool.Id &&
            item.FilePath == tool.Path && item.Line > 0 && item.Column > 0);
        Assert.Equal("EditTitles", tool.Source.Split('\n')[issue.Line - 1].Substring(issue.Column - 1, issue.Length));
    }

    [Fact]
    public async Task InvalidSuggestionsAndUnknownChangesAreRejectedWithoutLeavingPartialResults()
    {
        var snapshot = EditorSnapshot.From(Project(), 5);
        var tool = Tool("""
            using System;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;
            [EditorToolAttribute("Batch/Check")]
            public class Check
            {
                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    var result = new EditorChangeSet(snapshot.Revision, snapshot.TimelineId);
                    var target = snapshot.Tracks[0].Id;
                    var id = Guid.NewGuid();
                    var clip = new Clip(id, "Title", ClipKind.Text, 0, 1) { Text = new("Title") };
                    return selection.Time.TotalSeconds switch
                    {
                        0 => null,
                        1 => result with { Revision = snapshot.Revision + 1 },
                        2 => result with { TimelineId = Guid.NewGuid() },
                        3 => result with { AddTracks = [new(target, "Duplicate id")] },
                        4 => result with { AddClips = [new(target, clip with { Kind = ClipKind.Composition })] },
                        5 => result with { AddClips = [new(target, clip with { AnimationLink = id })] },
                        6 => result with { AddClips = [new(target, clip with { Duration = -1 })] },
                        7 => result with { AddClips = [new(target, clip with { Text = new("Invalid") { FontSize = double.NaN } })] },
                        8 => result with { TextChanges = [new(id, "One"), new(id, "Two")] },
                        9 => result with { Bindings = [new(new(id, ""), new(Guid.NewGuid(), DriverOperation.Add))] },
                        10 => result with { AddClips = [new(target, clip with { Drivers = new() { ["Opacity"] = [] } })] },
                        11 => result with { AddTracks = null },
                        12 => result with { AddClips = [new(target, clip with { Components = [new(Guid.NewGuid(), id)] })] },
                        13 => result with { AddClips = [new(target, clip with { Bakes = new() { ["Opacity"] = [] } })] },
                        14 => result with { AddClips = [new(target, clip with { Effects = [new(Guid.NewGuid(), id)] })] },
                        _ => result with { AddClips = [new(target, clip)] }
                    };
                }
            }
            """);
        var build = ProjectScripts.Compile([tool]);
        Assert.True(build.Success, build.Message);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(build);
        for (var i = 0; i <= 14; i++)
        {
            var invalid = await worker.PlanAsync(tool.Id, snapshot, new(Time: i), timeout, true);
            Assert.Equal("VM2023", Assert.Single(invalid.Diagnostics).Id);
            Assert.Null(invalid.Changes);
        }
        var recovered = await worker.PlanAsync(tool.Id, snapshot, new(Time: 15), timeout, true);
        Assert.True(recovered.Success, Message(recovered));
        Assert.Single(Assert.IsType<EditorChangeSet>(recovered.Changes).AddClips);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EditorChangeSet>("""{"DeleteClips":[]}"""));
    }

    [Fact]
    public async Task ExceptionsLocateTheToolAndKeepTheTimelineContext()
    {
        var script = Tool(TOOL.Replace("Debug.Log(selection.Time);", "throw new InvalidOperationException(\"planned failure\");"));
        var project = ProjectScripts.Compile([script]);
        Assert.True(project.Success, project.Message);
        var snapshot = EditorSnapshot.From(Project(), 123);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project);
        var logs = new List<ScriptLog>();
        var result = await worker.PlanAsync(script.Id, snapshot, new(), timeout, true, onLog: logs.Add);
        Assert.False(result.Success);
        Assert.Null(result.Changes);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("VM1000", error.Id);
        Assert.Equal("planned failure", error.Message);
        Assert.Contains("throw new InvalidOperationException", script.Source.Split('\n')[error.Line - 1]);
        Assert.Equal(script.Id, error.ScriptId);
        Assert.Equal(script.Path, error.FilePath);
        var log = Assert.Single(logs);
        Assert.Equal(snapshot.TimelineId, log.TimelineId);
        Assert.Contains("Show.EditTitles.Plan", log.StackTrace);
    }

    private static ScriptAsset Tool(string source) =>
        new(Guid.NewGuid(), "Code", "Batch", source, []) { Path = "Assets/Mixed/Batch.cs" };

    private static ProjectDocument Project() => ProjectDocument.CreateDefault("Show") with
    {
        TimelineId = Guid.NewGuid(),
        TimelineName = "Timeline",
        Assets = [new(Guid.NewGuid(), AssetKind.Video, "/private/media/movie.mp4")],
        Sequence = new()
        {
            Tracks =
            [
                new(Guid.NewGuid(), "Titles", TrackKind.Standard)
                {
                    Clips = [new(Guid.NewGuid(), "Title", ClipKind.Text, 0, 5) { Text = new("Original") }]
                }
            ]
        }
    };

    private static string Message(ScriptResult result) => string.Join(", ", result.Diagnostics.Select(item => item.Message));
}
