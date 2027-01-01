using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class TextStyleTests
{
    [Fact]
    public void RebindingKeepsExplicitOverridesAndRevertingOneScopeKeepsOtherScopes()
    {
        var a = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 72, FontAssetId = Guid.NewGuid(), FaceIndex = 2 });
        var b = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 48, FontAssetId = Guid.NewGuid(), FaceIndex = 3 });
        ProjectResource[] assets = [new(b.Id, "Assets/B.nvstyle", JsonSerializer.Serialize(b))];
        var text = TextStyles.Apply(new("AB") { Reveal = .5, Rise = 6 }, a.Style, a.Id);
        var changed = TextStyles.Change(text, text with { FontSize = 96 }, [nameof(TextStyle.FontSize)]);
        changed = TextStyles.SetFont(changed, a.Style.FontAssetId, assets, 0, 1);
        var linked = TextStyles.Apply(changed, b.Style, b.Id);
        Assert.Equal(96, linked.FontSize);
        Assert.Equal(b.Style.FontAssetId, linked.FontAssetId);
        Assert.Equal(a.Style.FontAssetId, TextStyles.At(linked, 0).FontAssetId);
        Assert.Equal(2, TextStyles.At(linked, 0).FaceIndex);
        Assert.Same(linked, TextStyles.SetFont(linked, a.Style.FontAssetId, assets, 0, 1));
        var paragraph = TextStyles.Revert(linked, assets);
        Assert.Equal(48, paragraph.FontSize);
        Assert.Empty(paragraph.Overrides);
        Assert.Single(paragraph.Runs);
        var restored = TextStyles.Revert(paragraph, assets, [nameof(TextStyle.FaceIndex)], 0, 1);
        Assert.Equal(b.Style.FontAssetId, TextStyles.At(restored, 0).FontAssetId);
        Assert.Equal(3, TextStyles.At(restored, 0).FaceIndex);
        Assert.Empty(restored.Runs);
        Assert.Equal(("AB", .5, 6d, b.Id), (restored.Content, restored.Reveal, restored.Rise, restored.StyleId));
    }

    [Fact]
    public void SelectingOneFontAcrossMixedRangesPreservesPinnedFacesAndNormalizesNewFaces()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var text = new TextLayer("abcde") { FontAssetId = a, FaceIndex = 4 };
        text = TextStyles.Change(text, new() { FontAssetId = a, FaceIndex = 2 }, ["FontAssetId", "FaceIndex"], 1, 2);
        text = TextStyles.Change(text, new() { FontAssetId = b, FaceIndex = 1 }, ["FontAssetId", "FaceIndex"], 2, 4);
        text = TextStyles.Change(text, new() { Bold = true }, ["Bold"], 1, 5);
        var changed = TextStyles.SetFont(text, a, [], 0, 4);
        Assert.Equal([4, 2, 0, 0, 4], Enumerable.Range(0, 5).Select(i => TextStyles.At(changed, i).FaceIndex));
        Assert.Same(changed, TextStyles.SetFont(changed, a, [], 0, 4));
        var restored = TextStyles.SetFont(changed, null, [], 1, 3);
        Assert.Equal([4, 4, 4, 0, 4], Enumerable.Range(0, 5).Select(i => TextStyles.At(restored, i).FaceIndex));
        Assert.True(TextStyles.At(restored, 2).Bold);
    }

    [Fact]
    public void ChoosingAnInheritedFontPinsTheCurrentFaceUntilReverted()
    {
        var a = new TextStyleAsset(Guid.NewGuid(), new() { FontAssetId = Guid.NewGuid(), FaceIndex = 4 });
        var text = TextStyles.Apply(new("Text"), a.Style, a.Id);
        var pinned = TextStyles.SetFont(text, a.Style.FontAssetId, []);
        Assert.Equal(4, pinned.FaceIndex);
        Assert.Contains(nameof(TextStyle.FontAssetId), pinned.Overrides);
        Assert.Contains(nameof(TextStyle.FaceIndex), pinned.Overrides);
        Assert.Same(pinned, TextStyles.SetFont(pinned, a.Style.FontAssetId, []));
        var replacement = a with { Style = new() { FontAssetId = Guid.NewGuid(), FaceIndex = 2 } };
        ProjectResource[] resources = [new(a.Id, "Assets/A.nvstyle", JsonSerializer.Serialize(replacement))];
        Assert.Equal(a.Style.FontAssetId, TextStyles.Resolve(pinned, resources).FontAssetId);
        Assert.Equal(0, TextStyles.SetFont(pinned, replacement.Style.FontAssetId, resources).FaceIndex);
        var restored = TextStyles.SetFont(pinned, null, resources);
        Assert.Empty(restored.Overrides);
        Assert.Equal(replacement.Style.FontAssetId, restored.FontAssetId);
        Assert.Equal(2, restored.FaceIndex);
    }

    [Fact]
    public void MultipleSelectionComparesOnlyStyleFieldsAndEditsOneProperty()
    {
        var first = new TextLayer("Hello") { FontSize = 70, Family = "A" };
        var second = new TextLayer("World") { FontSize = 50, Family = "B" };
        Assert.Equal(["Family", "FontSize"], TextStyles.MixedFields([first, second]).Order());
        var edited = TextStyles.Change(second, first, ["FontSize"]);
        Assert.Equal("B", edited.Family);
        Assert.Equal("World", edited.Content);
        Assert.Equal(70, edited.FontSize);
        Assert.Equal(["Family"], TextStyles.MixedFields([first, edited]));
    }

    [Fact]
    public void SharedStylePreservesLocalFieldsAndGraphemeRangesOnReplacement()
    {
        var id = Guid.NewGuid();
        var text = TextStyles.Apply(new("e\u0301猫🧑‍🚀星"), new() { FontSize = 30 }, id);
        text = TextStyles.Change(text, text with { Tracking = -3 }, ["Tracking"]);
        text = TextStyles.Change(text, text with { Color = 0xFFFF0000 }, ["Color"], 1, 4);
        Assert.Equal((0, 8), (text.Runs.Single().Start, text.Runs.Single().End));
        var resource = new ProjectResource(id, "Assets/Titles.nvstyle",
            JsonSerializer.Serialize(new TextStyleAsset(id, new() { Tracking = 12, FontSize = 64 })));
        var linked = TextStyles.Resolve(text, [resource]);
        Assert.Equal(-3, linked.Tracking);
        Assert.Equal(64, linked.FontSize);
        Assert.Equal(0xFFFF0000u, TextStyles.At(linked, 7).Color);
        Assert.Equal(0xFFFFFFFFu, TextStyles.At(linked, 8).Color);
        var inserted = TextStyles.Replace(linked, "1" + linked.Content);
        Assert.Equal((1, 9), (inserted.Runs.Single().Start, inserted.Runs.Single().End));
        var removed = TextStyles.Replace(inserted, "1e\u0301🧑‍🚀星");
        Assert.Equal((1, 8), (removed.Runs.Single().Start, removed.Runs.Single().End));
        var cleared = TextStyles.Clear(removed, 4, 6);
        Assert.Equal((1, 3), (cleared.Runs.Single().Start, cleared.Runs.Single().End));
        Assert.Equal(64, TextStyles.Apply(linked, linked).FontSize);
        Assert.Null(TextStyles.Apply(linked, linked).StyleId);
    }
}
