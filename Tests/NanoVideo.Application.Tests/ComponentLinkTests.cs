using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class ComponentLinkTests
{
    [Fact]
    public void ReplacingLinkedContentNeverCopiesAGeneratorIntoAnotherKind()
    {
        var generator = new EffectInstance(Guid.NewGuid(), Guid.NewGuid());
        var original = new Clip(Guid.NewGuid(), "First", ClipKind.Effect, 0, 2) { Generator = generator };
        var peer = original with { Id = Guid.NewGuid(), Start = 2, Generator = generator with { Id = Guid.NewGuid() } };
        var source = new ProjectDocument("Clips", 480, 270, new(24))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [original, peer] }] }
        };
        var linked = ClipLinks.Connect(source, peer.Id, original.Id, ClipLinkKind.Effects);
        var track = linked.Sequence.Tracks[0];
        var (a, b) = (track.Clips[0], track.Clips[1]);
        var title = a.WithContent(new TextContent { Text = new("Hello") });
        ProjectDocument Pair(Clip first, Clip second) => linked with
        {
            Sequence = linked.Sequence with { Tracks = [track with { Clips = [first, second] }] }
        };
        var replaced = ClipLinks.Propagate(linked, Pair(title, b));
        Assert.Same(b.Generator, replaced.Sequence.Tracks[0].Clips[1].Generator);
        var changed = b with { Generator = b.Generator! with { Parameters = new() { ["gain"] = .2 } } };
        var edited = ClipLinks.Propagate(replaced, Pair(title, changed));
        Assert.Same(title, edited.Sequence.Tracks[0].Clips[0]);
        var restored = ClipLinks.Propagate(edited, Pair(a, changed));
        Assert.Same(changed.Generator, restored.Sequence.Tracks[0].Clips[1].Generator);
        var final = ClipLinks.Propagate(restored, Pair(a, b));
        Assert.Equal(a.Generator!.Id, final.Sequence.Tracks[0].Clips[0].Generator!.Id);
        Assert.Empty(final.Sequence.Tracks[0].Clips[0].Generator!.Parameters);
    }
}
