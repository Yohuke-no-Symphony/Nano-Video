using System.Globalization;
using NanoVideo.Core.Projects;
using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Rendering;
using NanoVideo.Rendering.Effects;
using NanoVideo.Localization;
using NanoVideo.Graph;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, ScorePerformance> scores = [];

    private Action<SKCanvas> Effect(VisualNode node, FrameContext frame,
        ScorePerformance? performance, NoteGroupScheme? scheme, float[] spectrum, float arcHeight)
    {
        float Parameter(string name, float fallback)
        {
            if (!node.Settings.TryGetValue(name, out var text))
            {
                return fallback;
            }
            return float.TryParse(text, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
                ? value : throw new InvalidDataException(LanguageCatalog.Format("PipelineInvalidParameter", NodeLabels.Title(node), name));
        }

        var score = performance?.Score;
        var speed = Parameter("Speed", 300);
        if (speed <= 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("PipelineScrollSpeed"));
        }
        var now = frame.TimeSeconds;
        var notes = node.Kind switch
        {
            "GroupedBars" => performance?.Query(now - 960 / speed - .5, now + 960 / speed),
            "Lanes" or "MirrorSpectrum" => performance?.Query(now - .34, now + 474 / speed),
            _ => null
        };
        var grouped = notes is null ? null : performance?.Grouped(scheme);
        var layout = node.Kind switch
        {
            "GroupedBars" => grouped?.Rows,
            "Lanes" => grouped?.Lanes,
            _ => null
        };
        var anchor = new SKPoint(Parameter("AnchorX", .5f), Parameter("AnchorY", .5f));
        var data = new EffectFrame(frame, spectrum, notes ?? [], score?.Bars ?? [], score?.TrackNames ?? [],
            grouped?.Groups ?? [], frame.Chapter.Index, frame.Chapter.ElapsedSeconds, frame.Chapter.DurationSeconds,
            anchor.X, anchor.Y, (float)node.Gain, node.Color,
            Parameter("SwitchTime", 0), speed, frame.Chapter.Title, score?.LowPitches, score?.HighPitches,
            GroupNames: grouped?.Names, Layout: layout, ArcHeight: arcHeight, Definitions: grouped?.Definitions,
            Style: NoteStyle.Read(node.Settings));
        return canvas =>
        {
            using var restore = new SKAutoCanvasRestore(canvas);
            EffectViewport.Apply(canvas, Size, node.Settings);
            switch (node.Kind)
            {
                case "Stage":
                    ArcEffects.DrawStage(canvas, data);
                    break;
                case "Lanes":
                    ArcEffects.DrawLanes(canvas, data);
                    break;
                case "MirrorSpectrum":
                    ArcEffects.DrawSpectrum(canvas, data);
                    break;
                case "Ring":
                    NoteEffects.DrawRing(canvas, data);
                    break;
                case "GroupedBars":
                    NoteEffects.DrawBars(canvas, data);
                    break;
            }
        };
    }
}
