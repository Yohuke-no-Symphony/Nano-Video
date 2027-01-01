using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ShaderParameterPreviewTests
{
    [Fact]
    public void ReflectedDefaultsAndUnmatchedSavedValuesAreShownSeparatelyWithoutChangingTheMaterial()
    {
        var asset = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Values = new() { ["gain"] = [.75f], ["offset"] = [.9f], ["accent"] = [0, .5f, 1, .25f] },
            Textures = new() { ["oldMask"] = Guid.NewGuid() }
        };
        var before = JsonSerializer.Serialize(asset);
        using var program = new MaterialProgram(asset, _ => """
            // @range "Strength" default=0.5
            float gain;
            // @vector "Position" default=(0.25,0.5)
            float2 offset;
            // @color "Accent" default=#FFFFFFFF
            float4 accent;
            // @hide
            float hidden;
            float4 PSMain() : SV_Target { return accent * gain + float4(offset, hidden, 0); }
            """);
        var rows = ShaderParameterPreview.List(asset, program);
        Assert.Equal(5, rows.Length);
        Assert.Contains(new ShaderParameterPreview("Strength", "gain", "0.75", null, true, false), rows);
        Assert.Contains(new ShaderParameterPreview("Position", "offset", "0.25, 0.5", null, false, false), rows);
        Assert.Contains(new ShaderParameterPreview("Accent", "accent", "#400080FF", "#400080FF", true, false), rows);
        Assert.Contains(new ShaderParameterPreview("offset", "offset", "0.9", null, false, true), rows);
        Assert.Contains(rows, row => row.Key == "oldMask" && row.Unmatched && !row.Inherited);
        Assert.Equal(before, JsonSerializer.Serialize(asset));
    }
}
