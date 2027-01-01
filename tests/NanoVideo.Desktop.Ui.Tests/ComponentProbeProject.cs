using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class ComponentProbeProject
{
    internal static ProjectFile Create(string folder)
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Motion", """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [ComponentMenu("Motion / Offset")]
            public sealed class Motion
            {
                [Input("style", "Style", ObjectKind = ComponentObjectKind.TextStyle, Group = "Layout", Order = 2)]
                public Guid Style { get; set; }

                [Input("offset", "Offset", 24, Group = "Layout", Unit = "px", Order = 1), Range(0, 500)]
                public double Offset { get; set; }

                [Output("value", "Position", Unit = "px")]
                public double Position { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    Position = Offset + frame.TimeSeconds;
                    Debug.Log(inputs.InstanceId);
                }
            }
            """, []) { Path = "Assets/Motion.cs" };
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 44 });
        var layer = new Clip(Guid.NewGuid(), "Autumn", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Components = [new(Guid.NewGuid(), script.Id)]
        };
        var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [layer] };
        return ProjectCreationService.Create(folder, new ProjectDocument("ComponentReview", 320, 180, new(30))
        {
            Scripts = [script], Resources = [new(style.Id, "Assets/Heading.nvstyle", JsonSerializer.Serialize(style))],
            Sequence = new() { Tracks = [track] }
        });
    }
}
