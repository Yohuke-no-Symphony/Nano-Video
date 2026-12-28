using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class HardwareSettingsTests
{
    [Theory]
    [InlineData("{}", HardwareMode.Auto)]
    [InlineData("""{"PreferHardware":true}""", HardwareMode.Auto)]
    [InlineData("""{"PreferHardware":false}""", HardwareMode.Cpu)]
    [InlineData("""{"EncodeMode":"Gpu","PreferHardware":false}""", HardwareMode.Gpu)]
    [InlineData("""{"PreferHardware":false,"EncodeMode":"Auto"}""", HardwareMode.Auto)]
    public void MigratesOnlyLegacyValues(string json, HardwareMode expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            var settings = JsonFile.Read<ExportSettings>(path);
            Assert.Equal(expected, settings.EncodeMode);
            Assert.Equal(HardwareMode.Auto, settings.DecodeMode);
            Assert.True(settings.CopyCompatibleAudio);
            JsonFile.Write(path, settings);
            Assert.DoesNotContain("PreferHardware", File.ReadAllText(path));
            Assert.Equal(settings, JsonFile.Read<ExportSettings>(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CaptureAndSwitchKeepIndependentModes()
    {
        var project = TimelineFiles.Prepare(new("Test.nvproj", ProjectDocument.CreateDefault("Test"))).Document;
        var settings = new ExportSettings(DecodeMode: HardwareMode.Cpu, EncodeMode: HardwareMode.Gpu);
        var copy = TimelineFiles.Create(project with { Export = settings }, "Copy", project.TimelineId);
        Assert.Equal(settings, copy.Export);
        var restored = TimelineFiles.Select(copy with { Export = new() }, project.TimelineId);
        Assert.Equal(settings, restored.Export);
        Assert.Equal(new ExportSettings(), TimelineFiles.Select(restored, copy.TimelineId).Export);
    }
}
