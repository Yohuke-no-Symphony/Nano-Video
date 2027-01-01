using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Tests;

public sealed class ProjectDocumentTests
{
    [Fact]
    public void MediaCannotSmuggleStorageFlagsThroughExtensionData()
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Icon.png")
        {
            ExtensionData = new() { ["studio"] = JsonSerializer.SerializeToElement(2) }
        };
        var json = JsonSerializer.Serialize(asset);
        Assert.Equal(2, JsonSerializer.Deserialize<ProjectAsset>(json)!.ExtensionData!["studio"].GetInt32());
        var rejected = json.Replace("\"studio\"", "\"Linked\"");
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ProjectAsset>(rejected));
        asset.ExtensionData["linked"] = JsonSerializer.SerializeToElement(true);
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(asset));
    }

    [Fact]
    public void DefaultCanvasIsFullHdAtSixtyFramesPerSecond()
    {
        var project = ProjectDocument.CreateDefault("夜间演出");

        Assert.Equal("夜间演出", project.Name);
        Assert.Equal(1920, project.Width);
        Assert.Equal(1080, project.Height);
        Assert.Equal(new FrameRate(60, 1), project.FrameRate);
    }

    [Fact]
    public void CustomCanvasPreservesTheExactFrameRate()
    {
        var project = new ProjectDocument("竖屏", 1080, 1920, new(30000, 1001));

        Assert.Equal(1080, project.Width);
        Assert.Equal(1920, project.Height);
        Assert.Equal(30000, project.FrameRate.Numerator);
        Assert.Equal(1001, project.FrameRate.Denominator);
    }

    [Fact]
    public void RejectsBlankProjectName()
    {
        Assert.Throws<ArgumentException>("name", () => ProjectDocument.CreateDefault("  "));
    }

    [Theory]
    [InlineData(0, 1080, "width")]
    [InlineData(1920, -1, "height")]
    public void RejectsInvalidCanvas(int width, int height, string parameter)
    {
        Assert.Throws<ArgumentOutOfRangeException>(parameter,
            () => new ProjectDocument("画布", width, height, new(60)));
    }

    [Theory]
    [InlineData(0, 1, "numerator")]
    [InlineData(30, 0, "denominator")]
    [InlineData(-24, 1, "numerator")]
    [InlineData(60, -1, "denominator")]
    public void RejectsInvalidFrameRate(int numerator, int denominator, string parameter)
    {
        Assert.Throws<ArgumentOutOfRangeException>(parameter, () => new FrameRate(numerator, denominator));
    }
}
