using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private const string COMPONENT = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Core.Scripting;
        using NanoVideo.Scripting;

        [ComponentMenu("Benchmark/Motion")]
        public sealed class Motion
        {
            [Output("angle", "Angle")]
            public double Angle { get; private set; }

            public void Evaluate(FrameContext frame, ComponentInputs inputs)
            {
                Angle = frame.ClipSeconds * 12;
            }
        }
        """;

    private const string SHADER = """
        float2 resolution;
        float time;
        float4 PSMain(float4 position : SV_Position) : SV_Target
        {
            float2 uv = position.xy / resolution;
            float radius = length((uv - 0.5) * float2(1.78, 1.0));
            float pulse = 0.5 + 0.5 * cos(14 * radius - 2 * time);
            return float4(0.05 + 0.1 * uv.y, 0.14 + 0.45 * pulse, 0.28 + 0.35 * uv.x, 1);
        }
        """;

    private static ProjectFile Prepare(string root, int passes = 0)
    {
        const int DURATION = 32;
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "Motion", COMPONENT, []) { Path = "Assets/Motion.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), code.Id);
        var foreground = new Clip(Guid.NewGuid(), "Motion", ClipKind.Shape, 0, DURATION)
        {
            Shape = new() { Fill = 0xFF8FF3D8 },
            Transform = new() { Scale = new(.3, .09) },
            Components = [component],
            Drivers = new()
            {
                ["Rotation"] = [new(Guid.NewGuid(), DriverOperation.Replace) { ControllerId = component.Id, Output = "angle" }]
            }
        };
        var shader = NodeCatalog.Create("Shader", 0, 0) with { Source = SHADER };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Gradient",
            new([shader, output], [new(shader.Id, "layer", output.Id, "value")])) { Kind = GraphKind.Generator };
        var background = new Clip(Guid.NewGuid(), "Gradient", ClipKind.Effect, 0, DURATION)
        {
            Generator = new(Guid.NewGuid(), graph.Id)
        };
        var document = new ProjectDocument("Playback", 1920, 1080, new(FPS))
        {
            Scripts = [code],
            Graphs = [graph],
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "Script", TrackKind.Standard) { Clips = [foreground] },
                    new(Guid.NewGuid(), "HLSL", TrackKind.Standard) { Clips = [background] }
                ]
            }
        };
        if (passes > 0)
        {
            return ProjectCreationService.Create(root, QualityProject(document, passes));
        }
        var path = Path.Combine(root, "clock.wav");
        SourceTestAudio.Write(path, DURATION * AudioMix.SAMPLE_RATE, _ => (0, 0));
        return ProjectCreationService.Create(root, document, masterAudio: path, masterDuration: DURATION);
    }
}
