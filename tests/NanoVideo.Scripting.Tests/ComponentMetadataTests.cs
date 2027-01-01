using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class ComponentMetadataTests
{
    private const string SCRIPT = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Core.Projects;
        using NanoVideo.Scripting;
        [ComponentMenu("Motion/Metadata")]
        public sealed class Metadata
        {
            [Input("radius", "Radius", 25, Unit = "px", Order = 3, Group = "Motion"), Range(0, 200)]
            public double Radius { get; set; }

            [Input("image", "Texture", Order = 1, ObjectKind = ComponentObjectKind.Texture)]
            public System.Guid Image { get; set; }

            [Input("speed", "Speed", 2, 4, Unit = "px/s", Group = "Motion", Order = 2)]
            public Vector2 Speed { get; set; }

            [Output("value", "Value", Unit = "px")]
            public double Value { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs input) { Value = Radius; }
        }
        """;

    [Fact]
    public void StablePortIdsAndDisplayMetadataSurviveCacheAndSourceEdits()
    {
        var item = new ScriptAsset(Guid.NewGuid(), "Code", "Metadata", SCRIPT, []) { Path = "Assets/Metadata.cs" };
        var project = ProjectScripts.Compile([item]);
        Assert.True(project.Success, project.Message);
        var cached = ProjectScripts.Compile([item]);
        Assert.True(cached.FromCache);
        Assert.True(File.Exists(cached.DebugSymbolsPath));
        var schema = cached.Components[item.Id];
        Assert.Equal(["radius", "image", "speed"], schema.Inputs.Select(port => port.Id));
        Assert.Equal(["image", "speed", "radius"], schema.InspectorInputs.Select(port => port.Id));
        Assert.Equal("Value (px)", schema.InspectorOutputs.Single().DisplayName);
        var image = schema.InspectorInputs.First();
        var radius = schema.InspectorInputs.Last();
        Assert.Equal("Radius (px)", radius.DisplayName);
        Assert.Equal("Motion", radius.Group);
        Assert.Equal(200, radius.Maximum);
        Assert.Equal(ComponentObjectKind.Texture, image.ObjectKind);
        var modified = ScriptLanguage.ChangePort(SCRIPT, radius with { Name = "Size" });
        modified = ScriptLanguage.ChangePort(modified, image with { Name = "Source" });
        var next = ProjectScripts.Compile([item with { Source = modified }]);
        Assert.True(next.Success, next.Message);
        Assert.Equal("Size (px)", next.Components[item.Id].InspectorInputs.Last().DisplayName);
        Assert.Equal(ComponentObjectKind.Texture, next.Components[item.Id].InspectorInputs.First().ObjectKind);
        Assert.Equal(schema.Inputs.Select(p => p.Id), next.Components[item.Id].Inputs.Select(p => p.Id));
    }

    [Theory]
    [InlineData("Unit = \"px\"", "Unit = \" \"", 9)]
    [InlineData("Order = 3", "ObjectKind = ComponentObjectKind.Clip", 9)]
    [InlineData("ComponentObjectKind.Texture", "(ComponentObjectKind)100", 12)]
    [InlineData("Order = 1", "Unit = \"px\"", 12)]
    [InlineData("\"speed\", \"Speed\"", "\"radius\", \"Speed\"", 15)]
    [InlineData("\"radius\", \"Radius\"", "\"radius\", \"\"", 9)]
    public void InvalidMetadataPointsToTheDeclaringProperty(string oldText, string newText, int line)
    {
        var item = new ScriptAsset(Guid.NewGuid(), "Code", "Metadata", SCRIPT.Replace(oldText, newText), [])
        {
            Path = "Assets/Metadata.cs"
        };
        var project = ProjectScripts.Compile([item]);
        Assert.False(project.Success);
        Assert.Contains(project.Diagnostics, issue => issue.Id == "VM2001" && issue.Line == line &&
            issue.ScriptId == item.Id && issue.FilePath == item.Path && issue.Column > 1);
    }
}
