using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class TextStyleTests
{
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
