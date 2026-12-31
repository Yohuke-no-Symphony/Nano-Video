using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BatchIsolationTests
{
    [AvaloniaFact]
    public Task ReattachingTheSameProjectFileInvalidatesAPlannedEdit() =>
        Verify((studio, file, _) =>
        {
            var id = studio.Document.TimelineId;
            var previous = studio.ProjectId;
            var revision = studio.Revision;
            var proposed = studio.Edits.Plan(id, document => document with { Width = 632 });
            studio.Attach(file);
            Assert.NotEqual(previous, studio.ProjectId);
            Assert.Equal(revision, studio.Revision);
            Assert.Throws<InvalidOperationException>(() => studio.Edits.Commit(proposed));
            Assert.Equal(file.Document.Width, studio.Document.Width);
            Assert.Null(studio.Edits.Peek(id, true));
        });

    [AvaloniaFact]
    public Task RejectedCallbackCannotMutateLiveArraysOrDictionaries() =>
        Verify((studio, _, editor) =>
        {
            var original = studio.Document;
            var revision = studio.Revision;
            var clip = original.Sequence.Tracks[0].Clips[0];
            editor.Select(new(original.Sequence.Tracks[0].Id, clip.Id));
            var selected = editor.Selection;
            Assert.Throws<InvalidOperationException>(() => studio.Edits.Plan(original.TimelineId, project =>
            {
                var items = project.Sequence.Tracks[0].Clips;
                items[0].Drivers["Opacity"] = [new(Guid.NewGuid(), DriverOperation.Add) { Value = new(.01) }];
                items[0] = items[0] with { Name = "Temporary" };
                throw new InvalidOperationException("Rejected during validation");
            }));
            Assert.Empty(clip.Drivers);
            Assert.Same(clip, studio.Document.Sequence.Tracks[0].Clips[0]);
            Assert.Equal(selected, editor.Selection);
            Assert.Equal(revision, studio.Revision);
            Assert.False(studio.Modified);
            Assert.Null(studio.Edits.Peek(original.TimelineId, true));
        });

    [AvaloniaFact]
    public Task RawBatchAgainstAChildOfALockedGroupIsRejected() =>
        Verify((studio, _, editor) =>
        {
            var original = studio.Document;
            var revision = studio.Revision;
            var track = original.Sequence.Tracks[0];
            editor.Select(new(track.Id, track.Clips[0].Id));
            var selected = editor.Selection;
            Assert.Throws<InvalidOperationException>(() => studio.Edits.Plan(original.TimelineId, project =>
            {
                var sequence = project.Sequence;
                var rows = sequence.Tracks.Select(item => item.Clips.Length == 0 ? item : item with
                {
                    Clips = item.Clips.Select(clip => clip with { Text = new("Must not publish") }).ToArray()
                }).ToArray();
                return project with { Sequence = sequence with { Tracks = rows } };
            }));
            Assert.Equal("Original", studio.Document.Sequence.Tracks[0].Clips[0].Text!.Content);
            Assert.Equal("Protected", studio.Document.Sequence.Tracks[2].Clips[0].Text!.Content);
            Assert.Equal(selected, editor.Selection);
            Assert.Equal(revision, studio.Revision);
            Assert.Null(studio.Edits.Peek(original.TimelineId, true));
        });

    [AvaloniaFact]
    public Task InvalidKeyDragReportsOnlyTheRejectedReleaseToTheConsole() =>
        Verify((studio, _, editor) =>
        {
            var original = studio.Document;
            var track = original.Sequence.Tracks[0];
            var key = new TimelineSelection(track.Id, track.Clips[0].Id, Property: "Opacity", KeyTime: .5);
            editor.SelectMany([key], true, false);
            var console = studio.ConsoleModel;
            console.ShowHistory = true;
            console.Collapse = false;
            console.Clear.Execute(null);
            foreach (var delta in new[] { .6, .7, .8 })
            {
                Assert.Null(editor.MoveSelectedKeys(original.Sequence, key, delta, new(.5 + delta, .8), true));
            }
            Assert.Empty(console.Rows);
            editor.ReportRejectedKeyMove();
            var entry = Assert.Single(console.Rows);
            Assert.True(entry.Warning);
            Assert.Equal("Timeline", entry.Origin);
            Assert.Equal(original.TimelineId, entry.TimelineId);
            Assert.Equal(UiLanguage.Get("SequenceInvalidKeyframe"), entry.Message);
            Assert.Same(original, studio.Document);
        });

    [AvaloniaFact]
    public Task DragPreviewProducesOneEditAndUndoOfTheNextBatchKeepsManualKeyTimes() =>
        Verify((studio, _, editor) =>
        {
            var original = studio.Document;
            var timeline = original.TimelineId;
            var track = original.Sequence.Tracks[0];
            var a = track.Clips[0];
            var b = track.Clips[1];
            var anchor = new TimelineSelection(track.Id, a.Id, Property: "Opacity", KeyTime: .5);
            editor.SelectMany([anchor, anchor with { ClipId = b.Id }], true, false);
            var revision = studio.Revision;
            foreach (var delta in new[] { .1, .25, .125 })
            {
                Assert.NotNull(editor.MoveSelectedKeys(original.Sequence, anchor, delta, new(.5 + delta, .8), true));
                Assert.Null(studio.Edits.Peek(timeline, true));
                Assert.Equal(revision, studio.Revision);
            }
            Assert.NotNull(editor.MoveSelectedKeys(original.Sequence, anchor, .25, new(.75, .8), false));
            var manual = studio.Edits.Peek(timeline, true)!.Id;
            Assert.Equal(revision + 1, studio.Revision);
            var same = new EditorChangeSet(studio.Revision, timeline) { TextChanges = [new(a.Id, "Original")] };
            Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(studio.Document, studio.Revision, same));
            Assert.Equal(manual, studio.Edits.Peek(timeline, true)?.Id);
            var batch = studio.Edits.Plan(timeline, project => project with
            {
                Sequence = TimelineProperties.ChangeClip(TimelineProperties.ChangeClip(project.Sequence, a.Id,
                    clip => clip with { Text = new("first") }), b.Id, clip => clip with { Text = new("second") })
            });
            var step = studio.Edits.Commit(batch)!.Value;
            Assert.NotEqual(step, manual);
            Assert.Equal(revision + 2, studio.Revision);
            studio.Edits.RestoreTimeline(timeline, true, step);
            Assert.Equal(manual, studio.Edits.Peek(timeline, true)?.Id);
            Assert.All(studio.Document.Sequence.Tracks[0].Clips, clip =>
            {
                Assert.Equal("Original", clip.Text!.Content);
                Assert.Equal(.75, clip.Curves[0].Keys[0].Time.TotalSeconds);
            });
            studio.Edits.RestoreTimeline(timeline, true, manual);
            Assert.Null(studio.Edits.Peek(timeline, true));
            Assert.All(studio.Document.Sequence.Tracks[0].Clips, clip => Assert.Equal(.5, clip.Curves[0].Keys[0].Time.TotalSeconds));
            studio.Edits.RestoreTimeline(timeline, false, manual);
            studio.Edits.RestoreTimeline(timeline, false, step);
            Assert.Equal(["first", "second"], studio.Document.Sequence.Tracks[0].Clips.Select(clip => clip.Text!.Content));
            Assert.All(studio.Document.Sequence.Tracks[0].Clips, clip => Assert.Equal(.75, clip.Curves[0].Keys[0].Time.TotalSeconds));
        });

    private static async Task Verify(Action<StudioController, ProjectFile, TimelineEditorViewModel> run)
    {
        var root = Directory.CreateTempSubdirectory("nv-batch-isolation-");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1)
        {
            Text = new("Original"), Curves = [new("Opacity", [new(.5, .8)])]
        };
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group) { Locked = true };
        var sequence = new TimelineSequence
        {
            Tracks =
            [
                new(Guid.NewGuid(), "Editable", TrackKind.Standard)
                {
                    Clips = [clip, clip with { Id = Guid.NewGuid(), Start = 1, Drivers = [] }]
                },
                group,
                new(Guid.NewGuid(), "Locked", TrackKind.Standard)
                {
                    ParentId = group.Id,
                    Clips = [clip with { Id = Guid.NewGuid(), Text = new("Protected"), Drivers = [] }]
                }
            ]
        };
        var file = ProjectCreationService.Create(root.FullName,
            new ProjectDocument("Scene", 320, 180, new(30)) { Sequence = sequence });
        try
        {
            studio.Attach(file);
            var panel = Assert.IsType<TimelinePanel>(window.Workbench.Tools
                .Single(item => item.Panel == WorkbenchPanel.Timeline).Body.Content);
            var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
            run(studio, file, editor);
        }
        finally
        {
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
            root.Delete(true);
        }
    }
}
