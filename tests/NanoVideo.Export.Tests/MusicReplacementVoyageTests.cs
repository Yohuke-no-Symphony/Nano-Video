using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class MusicReplacementVoyageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NightVoyageRequiresAnEmptyDestinationAndKeepsTheOtherTimelines(bool includeCode)
    {
        var directory = Directory.CreateTempSubdirectory("nv-voyage-soundtrack-");
        try
        {
            var file = await NightVoyage.CreateAsync(directory.FullName, includeCode: includeCode);
            var original = file.Document;
            var clip = Soundtrack(original);
            var song = original.Assets.Single(a => a.Kind == AssetKind.Audio && a.Id != clip.AssetId);
            var chapter = original.Sequence.Markers.Single(marker => marker.Start == 8);
            var occupied = original.Sequence.Markers.Single(marker => marker.Start == 10);
            var targets = new BeatFollowTargets([], [chapter.Id], []);
            var newBeats = BeatMap.Manual(96, 0, 24);
            ProjectDocument Preview(ProjectDocument document)
            {
                var plan = new MusicReplacementPlan(document, clip.Id);
                var follow = plan.Inputs.Where(input => input.Route == MusicInputRoute.Direct).ToHashSet();
                var input = Assert.Single(follow);
                if (includeCode)
                {
                    Assert.Equal(Assert.Single(ProjectReferences.Components(document.Sequence)).Id, input.OwnerId);
                }
                var replaced = plan.Replace(new(song.Id, 0, 24), 24, newBeats, follow);
                Assert.Same(document.Sequence.Markers, replaced.Sequence.Markers);
                Assert.Equal(clip.Id, Soundtrack(replaced).Id);
                return plan.Follow(replaced, targets, plan.ExistingBeats(clip.AssetId!.Value), newBeats, 0, 0, []);
            }

            var error = Assert.Throws<InvalidOperationException>(() => Preview(original));
            Assert.Contains(chapter.Name, error.Message);
            Assert.Contains(occupied.Name, error.Message);
            Assert.Equal(clip.AssetId, Assert.Single(original.Sequence.Controllers).AssetId);
            var free = original with
            {
                Sequence = original.Sequence with
                {
                    Markers = original.Sequence.Markers.Where(marker => marker.Id != occupied.Id).ToArray()
                }
            };
            var result = Preview(free);
            var history = new ProjectHistory();
            history.Record(free);
            Assert.Equal(song.Id, Soundtrack(result).AssetId);
            Assert.Equal(10, result.Sequence.Markers.Single(item => item.Id == chapter.Id).Start);
            Assert.Equal(24, new TimelineEngine(result.Sequence).Duration);
            Assert.Equal(free.Sequence.Tracks.TakeWhile(t => t.Clips.All(c => c.Kind != ClipKind.Audio)),
                result.Sequence.Tracks.TakeWhile(t => t.Clips.All(c => c.Kind != ClipKind.Audio)));
            foreach (var timeline in original.Timelines.Where(item => item.Id != original.TimelineId))
            {
                var other = TimelineFiles.Select(result, timeline.Id);
                Assert.Same(timeline.Sequence, other.Sequence);
            }
            var restored = history.Undo(result);
            Assert.Equal(free, restored);
            Assert.Equal(result, history.Redo(restored));
            ProjectStore.Save(file with { Document = result });
            var reopened = ProjectStore.Open(file.Path);
            Assert.Equal(song.Id, Soundtrack(reopened.Document).AssetId);
            Assert.Equal(10, reopened.Document.Sequence.Markers.Single(marker => marker.Id == chapter.Id).Start);
            var controller = Assert.Single(reopened.Document.Sequence.Controllers);
            Assert.Equal(reopened.Document.Sequence.Tracks.Single(t => t.Clips.Any(c => c.Id == clip.Id)).Id, controller.TrackId);
            Assert.Equal(96, controller.BeatsFor(song.Id)!.Bpm);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static Clip Soundtrack(ProjectDocument document) =>
        Assert.Single(document.Sequence.Tracks.SelectMany(t => t.Clips), c => c.Kind == ClipKind.Audio);
}
