using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class EditorToolPlanTests
{
    private const long REVISION = 9;

    [Fact]
    public void TransientPreviewSharesResourcesButCannotCommitOrBypassValidation()
    {
        var original = Document() with
        {
            Resources = [new(Guid.NewGuid(), "Assets/Layout.axaml", "<UserControl/>")],
            Scripts = [new(Guid.NewGuid(), "Code", "Tool", "public class Tool {}", []) { Path = "Assets/Editor/Tool.cs" }]
        };
        var track = original.Sequence.Tracks[0];
        var clip = track.Clips[0];
        var changes = Changes(original) with { TextChanges = [new(clip.Id, "Draft")] };
        var preview = EditorToolPlan.PreviewVisuals(original, REVISION, changes);
        Assert.Same(original.Resources, preview.Resources);
        Assert.Same(original.Scripts, preview.Scripts);
        Assert.Equal("Draft", preview.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Equal("Original", original.Sequence.Tracks[0].Clips[0].Text!.Content);

        var locked = original with { Sequence = original.Sequence with { Tracks = [track with { Locked = true }] } };
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.PreviewVisuals(locked, REVISION, changes));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.PreviewVisuals(original, REVISION + 1, changes));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.PreviewVisuals(original, REVISION,
            changes with { TimelineId = Guid.NewGuid() }));
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.PreviewVisuals(original, REVISION,
            changes with { TimingChanges = [new(clip.Id, [new(0, 10, 0, 1)])] }));

        var commit = changes with { TextChanges = [new(clip.Id, "Committed")] };
        var saved = EditorToolPlan.Preview(original, REVISION, commit).Apply(original, REVISION);
        Assert.Equal("Committed", saved.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Equal("Draft", preview.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Equal("Original", original.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Empty(clip.Text!.Timing);
    }

    [Fact]
    public async Task ChapterToolPreviewsTwelveTitlesAndAppliesAsOneUndoableChange()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "ChapterTitles",
            ScriptLanguage.DefaultSource("EditorTool"), []) { Path = "Assets/Mixed/ChapterTitles.cs" };
        var document = Document() with { Scripts = [script] };
        var snapshot = EditorSnapshot.From(document, REVISION);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(document.Scripts);
        var result = await worker.PlanAsync(script.Id, snapshot, new(), TimeSpan.FromSeconds(10), true);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(error => error.Message)));
        var changes = Assert.IsType<EditorChangeSet>(result.Changes);
        var plan = EditorToolPlan.Preview(document, REVISION, changes);
        Assert.Single(document.Sequence.Tracks);
        Assert.Single(plan.Before.Sequence.Tracks);
        Assert.Equal(12, plan.After.Sequence.Tracks[0].Clips.Length);

        // Proposals held by callers, confirmation dialogs and earlier previews cannot mutate the original project or pending result.
        changes.AddClips[0].Clip.Curves[0].Keys[0] = new(0, .9);
        plan.After.Sequence.Tracks[0].Clips[0] = Title("Modified", 0);
        plan.Before.Sequence.Tracks[0].Clips[0] = Title("Other", 0);
        plan.Changes.AddTracks[0] = new(Guid.NewGuid(), "Replacement");
        Assert.Equal("Original", document.Sequence.Tracks[0].Clips[0].Text?.Content);
        var applied = plan.Apply(document, REVISION);
        var first = applied.Sequence.Tracks[0].Clips[0];
        Assert.Null(first.RenderQueue);
        Assert.Null(applied.Sequence.Tracks[0].RenderQueue);
        Assert.Equal("Chapter 1", first.Text?.Content);
        Assert.Equal("Chapter titles", applied.Sequence.Tracks[0].Name);
        Assert.Equal(0, TimelineEngine.TransformAt(first.Transform, first.Curves, 0).Opacity);
        Assert.Equal(1, TimelineEngine.TransformAt(first.Transform, first.Curves, 1).Opacity);
        Assert.Same(document.Sequence.Tracks[0], applied.Sequence.Tracks[1]);
        Assert.Same(document.Scripts, applied.Scripts);
        var history = new ProjectHistory();
        history.Record(document);
        var prior = history.Undo(applied);
        Assert.Single(prior.Sequence.Tracks);
        Assert.Equal(12, history.Redo(prior).Sequence.Tracks[0].Clips.Length);
    }

    [Fact]
    public void TextAndTimingShareOneIsolatedUndoAndUseTheReplacementContent()
    {
        var document = Document();
        var clip = document.Sequence.Tracks[0].Clips[0];
        TextCue[] timing = [new(0, 2, .075, .3), new(2, 2, .625, 1.875)];
        var changes = Changes(document) with
        {
            TextChanges = [new(clip.Id, "e\u0301🎵")],
            TimingChanges = [new(clip.Id, timing)]
        };
        var plan = EditorToolPlan.Preview(document, REVISION, changes);
        timing[0] = new(0, 2, 0, 1);
        var applied = plan.Apply(document, REVISION);
        var snapshot = EditorSnapshot.From(applied, REVISION + 1);
        var edited = Assert.Single(snapshot.Clips);
        Assert.Equal("e\u0301🎵", edited.Text);
        Assert.Equal(.075, edited.Timing[0].StartSeconds.TotalSeconds);
        Assert.Equal(.625, edited.Timing[1].StartSeconds.TotalSeconds);
        var history = new ProjectHistory();
        history.Record(document);
        var before = history.Undo(applied);
        Assert.Equal("Original", before.Sequence.Tracks[0].Clips[0].Text!.Content);
        Assert.Empty(before.Sequence.Tracks[0].Clips[0].Text!.Timing);
        var after = history.Redo(before);
        Assert.Equal(edited.Timing.ToArray(), after.Sequence.Tracks[0].Clips[0].Text!.Timing);
        after.Sequence.Tracks[0].Clips[0].Text!.Timing[0] = new(0, 2, 0, .1);
        Assert.Equal(.075, edited.Timing[0].StartSeconds.TotalSeconds);
    }

    [Fact]
    public void InvalidTimingNeverAppliesPartialContentOrEntersNestedTimelines()
    {
        var document = Document();
        var clip = document.Sequence.Tracks[0].Clips[0];
        var duplicate = new EditorTimingChange(clip.Id, [new(0, 2, 0, 1)]);
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
            Changes(document) with { TimingChanges = [duplicate, duplicate] }));
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION,
            Changes(document) with { TimingChanges = [new(Guid.NewGuid(), [])] }));
        TextCue[][] invalid =
        [
            [new(0, 1, 0, .3)],
            [new(0, 2, 0, .5), new(2, 1, .4, .75)],
            [new(0, 2, 0, .5) { Motion = 1 }]
        ];
        foreach (var timing in invalid)
        {
            var changes = Changes(document) with
            {
                TextChanges = [new(clip.Id, "🎵a")],
                TimingChanges = [new(clip.Id, timing)]
            };
            Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION, changes));
            var malformed = clip with { Text = new("🎵a") { Timing = timing } };
            var child = new TimelineDocument(Guid.NewGuid(), "Bad timing", "Assets/Bad.nvtimeline", 100, 100, new(30))
            {
                Sequence = new() { Tracks = [document.Sequence.Tracks[0] with { Clips = [malformed] }] }
            };
            Assert.Throws<InvalidDataException>(() => CompositionGraph.Validate(document with { Timelines = [child] }));
        }
        Assert.Equal("Original", clip.Text!.Content);
        Assert.Empty(clip.Text.Timing);
    }

    [Fact]
    public void ApplyingRequiresTheSameDocumentRevisionAndUnmodifiedNestedData()
    {
        var document = Document();
        var title = document.Sequence.Tracks[0].Clips[0];
        var changes = Changes(document) with { TextChanges = [new(title.Id, "Changed")] };
        var plan = EditorToolPlan.Preview(document, REVISION, changes);
        Assert.Throws<InvalidOperationException>(() => plan.Apply(document, REVISION + 1));
        Assert.Throws<InvalidOperationException>(() => plan.Apply(document with { }, REVISION));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION - 1, changes));
        Assert.Throws<InvalidDataException>(() =>
            EditorToolPlan.Preview(document, REVISION, changes with { TimelineId = Guid.NewGuid() }));
        var applied = plan.Apply(document, REVISION);
        Assert.Equal("Changed", applied.Sequence.Tracks[0].Clips[0].Text?.Content);
        Assert.Equal("Original", title.Text?.Content);
        document.Sequence.Tracks[0].Clips[0] = title with { Name = "Intervening edit" };
        Assert.Throws<InvalidOperationException>(() => plan.Apply(document, REVISION));
        Assert.Equal("Original", plan.Before.Sequence.Tracks[0].Clips[0].Name);
    }

    [Fact]
    public void LockedAncestorProtectsTextBindingsTrackCreationAndMediaInsertion()
    {
        var source = Document();
        var parent = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Locked = true };
        var track = source.Sequence.Tracks[0] with { ParentId = parent.Id };
        var document = source with { Sequence = new() { Tracks = [track, parent] } };
        var changes = Changes(document);
        var title = track.Clips[0];
        EditorChangeSet[] illegal =
        [
            changes with { AddTracks = [new(Guid.NewGuid(), "Child", ParentId: parent.Id)] },
            changes with { AddClips = [new(track.Id, Title("Later", 4))] },
            changes with { TextChanges = [new(title.Id, "Modified")] },
            changes with { TimingChanges = [new(title.Id, [new(0, 1, 0, .125)])] },
            changes with { Bindings = [Opacity(title.Id)] }
        ];
        foreach (var change in illegal)
        {
            Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION, change));
        }
        Assert.Equal("Original", Assert.Single(track.Clips).Text?.Content);
        Assert.Empty(track.Clips[0].Drivers);
    }

    [Fact]
    public void NoOverwriteOrRippleAndNoPartialApplicationOnInvalidTargets()
    {
        var document = Document();
        var track = document.Sequence.Tracks[0];
        var changes = Changes(document);
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION, changes));
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION, changes with
        {
            AddTracks = [new(Guid.NewGuid(), "Discard")],
            AddClips = [new(track.Id, Title("Valid", 4)), new(track.Id, Title("Overlap", .5))]
        }));
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(document, REVISION,
            changes with { TextChanges = [new(Guid.NewGuid(), "Missing")] }));
        var group = Guid.NewGuid();
        var child = Guid.NewGuid();
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION, changes with
        {
            AddTracks = [new(group, "A", TrackKind.Group, child), new(child, "B", TrackKind.Group, group)]
        }));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION, changes with
        {
            AddTracks = [new(group, "Invalid parent", ParentId: track.Id)]
        }));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
            changes with { AddTracks = [new(track.Id, "Collision")] }));
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
            changes with { AddTracks = [new(Guid.NewGuid(), " ")] }));
        Assert.Single(document.Sequence.Tracks);
        Assert.Equal(0, Assert.Single(track.Clips).Start);
    }

    [Fact]
    public void NewTracksCanReferToANewParentAndBindToExistingObjectsById()
    {
        var document = Document();
        var original = document.Sequence.Tracks[0].Clips[0];
        var group = Guid.NewGuid();
        var child = Guid.NewGuid();
        var added = Title("New", 0) with
        {
            Curves = [new("Opacity", [new(0, .25), new(1, 1)])]
        };
        var first = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 };
        var second = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Source = new(original.Id, "Rotation") };
        var changes = Changes(document) with
        {
            AddTracks = [new(child, "Nested", ParentId: group), new(group, "Group", TrackKind.Group)],
            AddClips = [new(child, added)],
            TextChanges = [new(original.Id, "Changed")],
            Bindings = [Opacity(added.Id, first), Opacity(added.Id, second), Opacity(group)]
        };
        var applied = EditorToolPlan.Preview(document, REVISION, changes).Apply(document, REVISION);
        Assert.Equal("Changed", applied.Sequence.Tracks[2].Clips[0].Text?.Content);
        Assert.Equal("Original", original.Text?.Content);
        var output = applied.Sequence.Tracks[0].Clips[0];
        Assert.Equal([first.Id, second.Id], output.Drivers["Opacity"].Select(driver => driver.Id));
        var frame = new PropertyFrame(applied.Sequence, 0);
        Assert.Equal(.125, frame.Read(added.Id, "Opacity").Scalar);
        Assert.Equal(.5, frame.Read(group, "Opacity").Scalar);
    }

    [Fact]
    public void ChecksCurveNamesKeyTypesAndOrderingBeforeInsertion()
    {
        var document = Document();
        var track = document.Sequence.Tracks[0];
        AnimationCurve[] invalid =
        [
            new("Unknown", [new(0, 1)]),
            new("Position", [new(0, 1)]),
            new("Opacity", [new(0, new Vector2(1, 1))]),
            new("Opacity", [new(1, 1), new(.5, 0)]),
            new("Opacity", [new(-1, 0)])
        ];
        foreach (var curve in invalid)
        {
            var clip = Title("Added", 3) with { Curves = [curve] };
            Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
                Changes(document) with { AddClips = [new(track.Id, clip)] }));
        }
        Assert.Single(track.Clips);
    }

    [Fact]
    public void MediaAndFontReferencesMustExistAndMatchTheRequestedKind()
    {
        var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/Mixed/Video.mp4");
        var document = Document() with { Assets = [video] };
        var trackId = document.Sequence.Tracks[0].Id;
        var segment = new Clip(Guid.NewGuid(), "Audio", ClipKind.Audio, 3, 1) { AssetId = video.Id };
        var changes = Changes(document) with { AddClips = [new(trackId, segment)] };
        var plan = EditorToolPlan.Preview(document, REVISION, changes);
        Assert.Equal(2, plan.Apply(document, REVISION).Sequence.Tracks[0].Clips.Length);
        Clip[] invalid =
        [
            segment with { AssetId = Guid.NewGuid() },
            segment with { Kind = ClipKind.Midi },
            Title("Invalid", 3) with { Text = new("Unknown style") { StyleId = Guid.NewGuid() } },
            Title("Invalid", 3) with { Text = new("Missing font") { FontAssetId = Guid.NewGuid() } },
            Title("Invalid", 3) with { Text = new("Invalid size") { FontSize = -1 } },
            Title("Invalid", 3) with { Text = new("Invalid range") { Runs = [new(0, 500, new(), ["Bold"])] } },
            Title("Invalid", 3) with { Components = [new(Guid.NewGuid(), Guid.NewGuid())] },
            Title("Invalid", 3) with { FieldName = "Unexpected field" }
        ];
        foreach (var clip in invalid)
        {
            Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
                changes with { AddClips = [new(trackId, clip)] }));
        }
        Assert.Single(document.Sequence.Tracks[0].Clips);
    }

    [Fact]
    public void BindsKnownMusicAndScriptOutputsWithoutRunningTheComponent()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Component",
            ScriptLanguage.DefaultSource("Component").Replace("var amount = 1 + Gain * Energy;",
                "throw new System.Exception(\"must never run\"); var amount = 1 + Gain * Energy;"), []);
        var component = new ScriptComponent(Guid.NewGuid(), script.Id);
        var clock = new MusicController(Guid.NewGuid(), "Beat") { Beats = BeatMap.Manual(120, 0, 1) };
        var initial = Document();
        var track = initial.Sequence.Tracks[0] with { Components = [component] };
        var document = initial with { Scripts = [script], Sequence = new() { Tracks = [track], Controllers = [clock] } };
        var title = track.Clips[0];
        var vector = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "scale" };
        var value = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { ControllerId = clock.Id, Output = "Pulse" };
        var changes = Changes(document) with
        {
            Bindings = [new(new(title.Id, "Scale"), vector), Opacity(title.Id, value)]
        };
        var next = EditorToolPlan.Preview(document, REVISION, changes).Apply(document, REVISION);
        Assert.Equal(component.Id, Assert.Single(next.Sequence.Tracks[0].Clips[0].Drivers["Scale"]).ControllerId);
        Assert.Equal(clock.Id, Assert.Single(next.Sequence.Tracks[0].Clips[0].Drivers["Opacity"]).ControllerId);
        foreach (var invalid in new[] { vector, vector with { Output = "missing" }, value with { Output = "missing" } })
        {
            Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
                changes with { Bindings = [Opacity(title.Id, invalid)] }));
        }
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "NanoVideo.Project");
    }

    [Fact]
    public void ExistingCompositionCyclesCannotBeCommittedByAnOtherwiseValidTool()
    {
        var initial = Document();
        var source = initial.Sequence.Tracks[0];
        var cyclic = new Clip(Guid.NewGuid(), "Nested", ClipKind.Composition, 3, 1) { CompositionId = initial.TimelineId };
        var document = initial with
        {
            Sequence = new() { Tracks = [source with { Clips = [.. source.Clips, cyclic] }] },
            Timelines = [new(initial.TimelineId, "Self", "Assets/Self.nvtimeline", 1920, 1080, new(60))]
        };
        var changes = Changes(document) with { TextChanges = [new(source.Clips[0].Id, "New")] };
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION, changes));
        Assert.Equal("Original", document.Sequence.Tracks[0].Clips[0].Text?.Content);
    }

    [Fact]
    public void RejectsUnknownPropertiesShapeMismatchesMissingControllersAndUpstreamCycles()
    {
        var document = Document();
        var title = document.Sequence.Tracks[0].Clips[0];
        var original = Opacity(title.Id);
        var driver = original.Driver;
        EditorBinding[] invalid =
        [
            new(new(title.Id, "Unknown"), driver),
            new(new(Guid.NewGuid(), "Opacity"), driver),
            Opacity(title.Id, driver with { Source = new(Guid.NewGuid(), "Opacity") }),
            Opacity(title.Id, driver with { Source = new(title.Id, "Unknown") }),
            Opacity(title.Id, driver with { Source = new(title.Id, "Position") }),
            Opacity(title.Id, driver with { Source = new(title.Id, "Position"), Channel = 2 }),
            Opacity(title.Id, driver with { ControllerId = Guid.NewGuid(), Output = "Beat" }),
            Opacity(title.Id, driver with { Value = new(1, 2) }),
            Opacity(title.Id, driver with { Operation = DriverOperation.Clamp, Minimum = 2, Maximum = 1 })
        ];
        foreach (var binding in invalid)
        {
            Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION,
                Changes(document) with { Bindings = [binding] }));
        }
        var cycle = Changes(document) with
        {
            Bindings =
            [
                Opacity(title.Id, driver with { Source = new(title.Id, "Rotation") }),
                new(new(title.Id, "Rotation"), driver with { Id = Guid.NewGuid(), Source = new(title.Id, "Opacity") })
            ]
        };
        var error = Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(document, REVISION, cycle));
        Assert.Contains("Opacity", error.Message);
        Assert.Contains("Rotation", error.Message);
        Assert.Empty(title.Drivers);
    }

    private static ProjectDocument Document() => ProjectDocument.CreateDefault("Demo") with
    {
        TimelineId = Guid.NewGuid(),
        TimelineName = "Timeline",
        Graph = new([], []),
        Sequence = new()
        {
            Tracks = [new(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [Title("Original", 0)] }],
            Markers = [.. Enumerable.Range(0, 12).Select(index =>
                new TimelineMarker(Guid.NewGuid(), $"Chapter {index + 1}", index * 5, MarkerKind.Chapter))]
        }
    };

    private static EditorBinding Opacity(Guid id, PropertyDriver? driver = null) =>
        new(new(id, nameof(ClipTransform.Opacity)), driver ?? new(Guid.NewGuid(), DriverOperation.Replace) { Value = .5 });

    private static Clip Title(string name, double start) => new(Guid.NewGuid(), name, ClipKind.Text, start, 2)
    {
        Text = new(name)
    };

    private static EditorChangeSet Changes(ProjectDocument document) => new(REVISION, document.TimelineId);
}
