using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class LogicBinding
{
    private readonly Clip clip;
    private readonly EffectInstance effect;
    private readonly LogicProgram? program;
    private readonly FrameRate frameRate;
    private readonly VideoRange range;
    private readonly TimelineEngine timeline;
    private readonly Dictionary<Guid, double[]> triggers = [];

    private LogicBinding(ProjectDocument document, Clip clip, EffectInstance effect, LogicProgram? program, TimelineEngine timeline)
    {
        this.clip = clip;
        this.timeline = timeline;
        this.effect = effect;
        this.program = program;
        frameRate = document.FrameRate;
        range = document.Range;
        if (program is null)
        {
            return;
        }
        foreach (var node in program.Nodes.Where(n => n.Kind is "OnBeat" or "OnMarker"))
        {
            var source = effect.Sources(node.Id.ToString("N"), node.AssetId);
            if (node.Kind == "OnMarker")
            {
                triggers[node.Id] = document.Sequence.Markers.Where(m => source.Length == 0 || source.Contains(m.Id))
                    .Select(m => m.Start.TotalSeconds).Order().ToArray();
            }
            else if (source.Length > 0)
            {
                var controller = document.Sequence.Controllers.SingleOrDefault(c => c.Id == source[0])
                    ?? throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", source[0]));
                triggers[node.Id] = Beats(document, controller);
            }
        }
    }

    private static double[] Beats(ProjectDocument document, MusicController controller)
    {
        var offsets = document.Assets.ToDictionary(a => a.Id, a => a.OffsetSeconds);
        if (controller.TrackId is not { } id)
        {
            var shift = controller.AssetId.HasValue ? offsets.GetValueOrDefault(controller.AssetId.Value) : 0;
            return controller.Beats?.Points.Select(t => (t + shift).TotalSeconds).ToArray() ?? [];
        }
        return document.Sequence.Tracks.Where(track => document.Sequence.Hierarchy(track).Any(t => t.Id == id))
            .SelectMany(track => track.Clips).Where(c => c.AssetId.HasValue).SelectMany(c =>
            {
                var asset = c.AssetId!.Value;
                var offset = offsets.GetValueOrDefault(asset);
                return (controller.BeatsFor(asset)?.Points ?? []).Select(t => c.Start + (t + offset - c.SourceIn) / c.Speed)
                    .Where(t => t >= c.Start && t < c.End).Select(t => t.TotalSeconds);
            }).Order().ToArray();
    }

    internal static Dictionary<Guid, LogicBinding> Compile(ProjectDocument document, TimelineEngine? timeline = null,
        IReadOnlyDictionary<Guid, LogicBinding>? sameGraphs = null)
    {
        Dictionary<Guid, LogicBinding> results = [];
        Dictionary<Guid, LogicProgram> programs = [];
        foreach (var clip in document.Sequence.Tracks.SelectMany(t => t.Clips))
        {
            foreach (var effect in clip.Effects.Where(e => e.Role is EffectRole.PropertyGraph or EffectRole.ScriptMachine))
            {
                LogicProgram? program = null;
                if (effect.Enabled && effect.UsesGraph && !effect.MissingDependency &&
                    !programs.TryGetValue(effect.GraphId, out program))
                {
                    // Sampling an animated input changes values and clocks, never the compiled graph definition.
                    program = sameGraphs?.GetValueOrDefault(effect.Id)?.program;
                    if (program is null)
                    {
                        var graph = document.Graphs.FirstOrDefault(g => g.Id == effect.GraphId &&
                            g.Kind == ComponentCatalog.Get(effect.Role).Graph)
                            ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineMissingEffect", effect.GraphId));
                        program = LogicGraphs.Compile(graph, document.Graphs);
                    }
                    programs.Add(effect.GraphId, program);
                }
                timeline ??= new(document.Sequence);
                results.Add(effect.Id, new(document, clip, effect, program, timeline));
            }
        }
        return results;
    }

    public bool Active(VideoTime time) => program is not null && time < clip.End && effect.ActiveAt(time - clip.Start);

    public PropertyValue Read(PropertyFrame properties, string output, FrameContext? context, CancellationToken token, double? eventWindow)
    {
        var time = properties.Time;
        var local = time - clip.Start - effect.Start + effect.SimulationOffset;
        var frame = (context ?? ContextAt(time)) with
        {
            ClipSeconds = local, ClipSourceSeconds = clip.SourceTime(time)
        };
        return program!.Evaluate(output, frame, (effect.Duration ?? clip.Duration - effect.Start) + effect.SimulationOffset,
            node => properties.Read(effect.Id, node.Id.ToString("N")), node => triggers.GetValueOrDefault(node.Id), token, eventWindow);
    }

    private FrameContext ContextAt(VideoTime time)
    {
        var local = time - range.Start;
        var animation = range.RestartAnimation ? local : time;
        var index = (long)Math.Floor(Math.BitIncrement(animation * frameRate.Numerator / frameRate.Denominator));
        var length = (range.End ?? timeline.Duration) - range.Start;
        return new(index, frameRate)
        {
            LocalSeconds = local, MediaSeconds = time, AnimationSeconds = animation,
            TimelineProgress = length > 0 ? Math.Clamp(local / length, 0, 1) : 0,
            SourceProgress = timeline.Duration > 0 ? Math.Clamp(time / timeline.Duration, 0, 1) : 0,
            Chapter = timeline.ChapterAt(time) is { } chapter
                ? new(chapter.Index, chapter.Marker.Name, chapter.Elapsed, chapter.Duration) : new(-1, "", 0, 0)
        };
    }
}
