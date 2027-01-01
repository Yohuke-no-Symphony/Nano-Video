using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class NoteGroupSchemeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(20)]
    public void StableIdsPreserveManualAssignmentsAcrossGroupEdits(int count)
    {
        var asset = Guid.NewGuid();
        var tracks = Enumerable.Range(0, count).Select(i => $"track {i}").ToArray();
        var groups = tracks.Select(_ => new NoteGroupDefinition(Guid.NewGuid(), "同名")).ToArray();
        var ids = groups.Select(g => (Guid?)g.Id).ToArray();
        var scheme = new NoteGroupScheme(Guid.NewGuid(), "用户方案")
        {
            Groups = groups.Reverse().ToArray(),
            Assignments = [new(asset, tracks, ids)]
        };
        Assert.Equal(ids, scheme.Resolve(asset, tracks));
        Assert.All(scheme.Resolve(Guid.NewGuid(), tracks), Assert.Null);
        var removed = scheme with { Groups = groups.Skip(1).ToArray() };
        Assert.Equal(ids.Select((id, index) => index == 0 ? null : id), removed.Resolve(asset, tracks));
        var copy = Guid.NewGuid();
        var mapped = scheme.RemapAssets(new Dictionary<Guid, Guid> { [asset] = copy });
        Assert.Equal(ids, mapped.Resolve(copy, tracks));
        Assert.Empty(scheme.RemapAssets(new Dictionary<Guid, Guid>()).Assignments);
    }

    [Fact]
    public void SourceContentOutranksNameOrIndexWhenRelinking()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var mapping = new NoteGroupAssignment(Guid.NewGuid(), ["A", "A", ""], [first, second, null])
        {
            TrackKeys = ["a", "b", ""]
        };
        Assert.Equal(new Guid?[] { second, first, null }, mapping.Remap(["A", "A", ""], ["b", "a", ""]));
        Assert.False(mapping.NeedsReview(["New", "A"], ["b", "a"]));
        Assert.True(mapping.NeedsReview(["A", "A"], ["b", "b"]));
        Assert.All(mapping.Remap(["A", "A", ""], ["c", "d", ""]), Assert.Null);
        Assert.Equal(new Guid?[] { null, first }, mapping.Remap(["x", "y"], ["", "a"]));
    }

    [Fact]
    public void OnlyExplicitRulesMatchAndManualChoicesAreScopedToOneAsset()
    {
        var asset = Guid.NewGuid();
        var a = new NoteGroupDefinition(Guid.NewGuid(), "一") { MatchNames = ["Wave", "波"] };
        var b = new NoteGroupDefinition(Guid.NewGuid(), "二") { MatchNames = ["wave", ""] };
        string[] tracks = ["波形", "WAVE", "unknown", ""];
        var scheme = new NoteGroupScheme(Guid.NewGuid(), "自定义")
        {
            Groups = [a, b],
            Assignments = [new(asset, tracks, [null, b.Id, null, null])]
        };
        Assert.Equal(new Guid?[] { a.Id, b.Id, null, null }, scheme.Resolve(asset, tracks));
        Assert.Equal(new Guid?[] { a.Id, a.Id, null, null }, scheme.Resolve(Guid.NewGuid(), tracks));
    }
}
