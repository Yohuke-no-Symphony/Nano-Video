using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Timeline;
using Avalonia.Headless.XUnit;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class BatchHistoryTests
{
    [AvaloniaFact]
    public void TwoTextChangesPreserveTheActiveViewAndHaveOneDurableHistoryId()
    {
        var root = Directory.CreateTempSubdirectory("nv-scope-");
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, new StudioHost(root.FullName));
        try
        {
            var file = TimelineFiles.Prepare(new ProjectFile(Path.Combine(root.FullName, "a.nvproj"), ProjectDocument.CreateDefault("A")));
            var active = file.Document.TimelineId;
            var a = new Clip(Guid.NewGuid(), "A", ClipKind.Text, 0, 1) { Text = new("a") };
            var b = new Clip(Guid.NewGuid(), "B", ClipKind.Text, 1, 1) { Text = new("b") };
            var row = new Track(Guid.NewGuid(), "Text", TrackKind.Standard) { Clips = [a, b] };
            var other = TimelineFiles.Create(file.Document, "B") with { Sequence = new() { Tracks = [row] } };
            var target = other.TimelineId;
            studio.Attach(file with { Document = TimelineFiles.Select(other, active) });
            var current = studio.Document.Sequence;
            var revision = studio.Revision;
            var edits = studio.Edits;
            var plan = edits.Plan(target, input => input with
            {
                Sequence = Set(Set(input.Sequence, a.Id, "first"), b.Id, "second")
            });
            Assert.Null(edits.Peek(target, true));
            Assert.Equal("a", Read()[0].Text!.Content);
            Assert.Equal(revision, studio.Revision);
            var id = edits.Commit(plan);
            Assert.NotNull(id);
            Assert.Equal(id, edits.Peek(target, true)?.Id);
            Assert.Same(current, studio.Document.Sequence);
            Assert.Equal(active, studio.Document.TimelineId);
            Assert.Equal(revision + 1, studio.Revision);
            Assert.Equal(["first", "second"], Read().Select(c => c.Text!.Content));
            Assert.Throws<InvalidOperationException>(() => edits.Commit(plan));
            Assert.Equal(id, edits.Peek(target, true)?.Id);
            Assert.Throws<InvalidOperationException>(() => edits.Plan(target, input => input with
            {
                Sequence = Set(Set(input.Sequence, a.Id, "never"), Guid.NewGuid(), "missing")
            }));
            Assert.Equal(["first", "second"], Read().Select(c => c.Text!.Content));
            studio.ActivateTimeline(TimelineFiles.Select(studio.Document, target), true);
            Assert.Equal(id, edits.Peek(target, true)?.Id);
            studio.ActivateTimeline(TimelineFiles.Select(studio.Document, active), true);
            edits.RestoreTimeline(target, true, id!.Value);
            Assert.Equal(["a", "b"], Read().Select(c => c.Text!.Content));
            Assert.Null(edits.Peek(target, true));
            Assert.Equal(id, edits.Peek(target, false)?.Id);
            edits.RestoreTimeline(target, false, id.Value);
            Assert.Equal(["first", "second"], Read().Select(c => c.Text!.Content));
            Assert.Equal(active, studio.Document.TimelineId);
            Assert.Null(edits.Commit(edits.Plan(target, input => input)));
            Assert.Equal(id, edits.Peek(target, true)?.Id);
            var stale = edits.Plan(target, input => input);
            studio.Attach(file);
            Assert.Throws<InvalidOperationException>(() => edits.Commit(stale));

            Clip[] Read() => studio.Document.Timelines.Single(line => line.Id == target).Sequence.Tracks[0].Clips;
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }

        static TimelineSequence Set(TimelineSequence sequence, Guid id, string text) =>
            TimelineProperties.ChangeClip(sequence, id, c => c with { Text = TextStyles.Replace(c.Text!, text) });
    }
}
