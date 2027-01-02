using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static ProjectFile CopyReviewedCase(string root, int seconds)
    {
        var path = Environment.GetEnvironmentVariable("NANOVIDEO_TRUSTED_CASE");
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("Set NANOVIDEO_TRUSTED_CASE only for a project whose scripts you trust.");
        }
        var original = ProjectStore.Open(path);
        var document = original.Document;
        var end = document.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty().Max();
        if (document.FrameRate != new FrameRate(FPS) || document.Range.Duration(end) < Math.Max(32, seconds + 2))
        {
            throw new InvalidDataException("Playback probes require a 60 fps timeline covering the entire measurement.");
        }
        return ProjectCreationService.Create(root, document, original);
    }

    private static ProjectFile AddParticleStress(ProjectFile project)
    {
        var document = project.Document;
        var sequence = document.Sequence;
        var duration = sequence.Tracks.SelectMany(t => t.Clips).Max(c => c.End);
        // Keep the same simulation instance IDs and preset seed in every comparison.
        var particles = new Track(new("55710a82-61ce-4423-ac4a-3d09cbddd9fd"), "Particle stress", TrackKind.Standard)
        {
            Clips = [new Clip(new("cf1244a2-3561-4a9c-8b2f-1cfc674ba4fe"), "Stars", ClipKind.Empty, 0, duration)
            {
                Effects = [new(new("bc3882bc-9496-446b-9bba-b903b82ee27e"), VfxPresets.All[2].Id) { Role = EffectRole.VisualEffect }]
            }]
        };
        return project with
        {
            Document = document with { Sequence = sequence with { Tracks = [particles, .. sequence.Tracks] } }
        };
    }

    private static ProjectFile AddFeedbackStress(ProjectFile project)
    {
        var document = project.Document;
        var sequence = document.Sequence;
        var duration = sequence.Tracks.SelectMany(t => t.Clips).Max(c => c.End);
        var old = ShaderGraphs.CreateNode("ShaderHistory", 0, 0);
        var history = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var clock = ShaderGraphs.CreateNode("ShaderTime", 0, 0);
        var entry = ShaderGraphs.Function(ShaderGraphs.CreateNode("ShaderFunction", 0, 0), """
            float4 Trail(float4 before, float t)
            {
                return float4(before.r * 0.9 + 0.05 * (1 + sin(t)), 0.1, 0.2, 0.15);
            }
            """, "Trail");
        var compute = ShaderGraphs.CreateNode("ShaderCompute", 0, 0);
        var sample = ShaderGraphs.CreateNode("ShaderSample", 0, 0);
        var pixel = ShaderGraphs.CreateNode("ShaderPixel", 0, 0);
        var graph = new GraphAsset(new("7a5232cc-dc56-411b-a0ab-75854fbd876c"), "Feedback stress", new(
            [old, history, clock, entry, compute, sample, pixel],
            [
                new(old.Id, "texture", history.Id, "texture"),
                new(history.Id, "value", entry.Id, "before"),
                new(clock.Id, "time", entry.Id, "t"),
                new(entry.Id, "value", compute.Id, "color"),
                new(compute.Id, "texture", sample.Id, "texture"),
                new(sample.Id, "value", pixel.Id, "color")
            ])) { Kind = GraphKind.Shader };
        var track = new Track(new("f4bc196a-f545-42f2-88a7-ee8a93cb1d5e"), "Feedback stress", TrackKind.Standard)
        {
            Clips = [new Clip(new("f3b91598-9512-4488-8494-046e6a7b7efa"), "Trail", ClipKind.Shape, 0, duration)
            {
                Shape = new(),
                Effects = [new(new("64e05236-e3ba-4cab-bbfd-e948bf22f89b"), graph.Id) { Role = EffectRole.ShaderGraph }]
            }]
        };
        return project with
        {
            Document = document with
            {
                Graphs = [.. document.Graphs, graph],
                Sequence = sequence with { Tracks = [track, .. sequence.Tracks] }
            }
        };
    }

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

    private static ProjectFile Prepare(string root, int passes = 0, int? continuous = null, bool silentClock = false,
        bool fullHd = false)
    {
        var duration = continuous ?? 32;
        var code = new ScriptAsset(Guid.NewGuid(), "Code", "Motion", COMPONENT, []) { Path = "Assets/Motion.cs" };
        var component = new ScriptComponent(Guid.NewGuid(), code.Id);
        var foreground = new Clip(Guid.NewGuid(), "Motion", ClipKind.Shape, 0, duration)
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
        var background = new Clip(Guid.NewGuid(), "Gradient", ClipKind.Effect, 0, duration)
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
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_SCRIPT_WINDOW") == "1")
        {
            const string SOURCE = """
                using NanoVideo.Scripting;

                [EditorWindowMenu("Benchmark/Clock")]
                public sealed class PreviewClock : EditorWindow
                {
                    public override void CreateGUI(EditorWindowContext ui)
                    {
                        ui.Label("time", ui.Selection.Time.TotalSeconds.ToString("F6"));
                    }
                }
                """;
            var tool = new ScriptAsset(Guid.NewGuid(), "Code", "PreviewClock", SOURCE, []) { Path = "Assets/Editor/PreviewClock.cs" };
            document = document with { Scripts = [.. document.Scripts, tool] };
        }
        if (passes > 0)
        {
            document = QualityProject(document, passes, continuous);
            if (fullHd)
            {
                document = document with { Width = 1920, Height = 1080 };
            }
            if (continuous is null || silentClock)
            {
                return ProjectCreationService.Create(root, document);
            }
        }
        var path = Path.Combine(root, "clock.wav");
        SourceTestAudio.Write(path, duration * AudioMix.SAMPLE_RATE, _ => (0, 0));
        return SourceTestAudio.CreateProject(root, document, path, duration);
    }
}
