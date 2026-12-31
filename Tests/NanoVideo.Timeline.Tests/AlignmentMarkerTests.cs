using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline.Tests;

public sealed class AlignmentMarkerTests
{
    [Fact]
    public void OnlyOnePointCanBeDesignatedAndDeletionOrKindChangeClearsIt()
    {
        var first = new TimelineMarker(Guid.NewGuid(), "First", 1, MarkerKind.Point);
        var second = new TimelineMarker(Guid.NewGuid(), "Second", 2, MarkerKind.Point);
        var section = new TimelineMarker(Guid.NewGuid(), "Chapter", 3, MarkerKind.Chapter);
        var source = new TimelineSequence { Markers = [first, second, section] };
        var one = TimelineProperties.SetAlignmentMarker(source, first.Id);
        var two = TimelineProperties.SetAlignmentMarker(one, second.Id);
        Assert.Null(source.AlignmentMarkerId);
        Assert.Equal(first.Id, one.AlignmentMarkerId);
        Assert.Same(two, TimelineProperties.SetAlignmentMarker(two, second.Id));
        Assert.Equal(second.Id, TimelineProperties.RemoveMarker(two, first.Id).AlignmentMarkerId);
        Assert.Equal(second.Id, TimelineProperties.SetMarker(two, second with { Start = 2.5 }).AlignmentMarkerId);
        Assert.Null(TimelineProperties.SetMarker(two, second with { Kind = MarkerKind.Chapter }).AlignmentMarkerId);
        Assert.Null(TimelineProperties.RemoveMarker(two, second.Id).AlignmentMarkerId);
        Assert.Null(TimelineProperties.SetAlignmentMarker(two, null).AlignmentMarkerId);
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetAlignmentMarker(two, section.Id));
        Assert.Throws<InvalidOperationException>(() => TimelineProperties.SetAlignmentMarker(two, Guid.NewGuid()));
    }
}
