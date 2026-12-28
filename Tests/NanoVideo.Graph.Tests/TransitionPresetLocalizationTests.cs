using NanoVideo.Localization;

namespace NanoVideo.Graph.Tests;

public sealed class TransitionPresetLocalizationTests
{
    [Fact]
    public void EveryBuiltInNameCategoryAndPublicPortHasAnExplicitResourceId()
    {
        Assert.Equal(TransitionPresets.All.Count, TransitionPresets.All.Select(TransitionPresets.NameId).Distinct().Count());
        foreach (var group in TransitionPresets.ByCategory)
        {
            foreach (var preset in group)
            {
                Assert.Equal(group.Key, TransitionPresets.CategoryId(preset));
                Check(group.Key, preset.Category);
                Check(TransitionPresets.NameId(preset), preset.Name);
                foreach (var port in Subgraphs.Ports(preset))
                {
                    Check(TransitionPresets.PortId(preset, port), port.Name);
                }
            }
        }

        static void Check(string? key, string original)
        {
            Assert.NotNull(key);
            Assert.Equal(LanguageCatalog.DefaultText(key), original);
            Assert.All(LanguageCatalog.Packs, pack => Assert.Contains(key, pack.Strings.Keys));
        }
    }

    [Fact]
    public void EquivalentProjectDataDoesNotInheritPresetLabels()
    {
        var preset = TransitionPresets.All[0];
        var projectGraph = preset with { };
        Assert.Null(TransitionPresets.NameId(projectGraph));
        Assert.Null(TransitionPresets.CategoryId(projectGraph));
        Assert.All(Subgraphs.Ports(projectGraph), port => Assert.Null(TransitionPresets.PortId(projectGraph, port)));
        Assert.Same(projectGraph, TransitionPresets.Localize(projectGraph));
    }
}
