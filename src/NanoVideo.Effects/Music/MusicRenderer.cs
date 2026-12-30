using System.Globalization;
using NanoVideo.Core;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Rendering.Effects;
using SkiaSharp;

namespace NanoVideo.Pipeline;

/// <summary>Pairs each layer with the score window, layout and drawing code it needs.</summary>
public sealed record MusicRenderer(MusicVisual Definition, Action<SKCanvas, EffectFrame> Draw,
    Func<ScorePerformance, double, float, NoteEvent[]>? Window = null, Func<GroupedScore, NoteLayout>? Layout = null)
{
    public static ModuleCatalog<string, MusicRenderer> Catalog { get; } = new(renderer => renderer.Definition.Kind,
        ("Music", [
            new(MusicVisual.Stage, ArcEffects.DrawStage),
            new(MusicVisual.Ring, NoteEffects.DrawRing),
            new(MusicVisual.Mirror, ArcEffects.DrawSpectrum, ArcWindow),
            new(MusicVisual.Lanes, ArcEffects.DrawLanes, ArcWindow, score => score.Lanes),
            new(MusicVisual.Bars, NoteEffects.DrawBars,
                (score, now, speed) => score.Query(now - 960 / speed - .5, now + 960 / speed), score => score.Rows)
        ]));

    private static NoteEvent[] ArcWindow(ScorePerformance score, double now, float speed) =>
        score.Query(now - .34, now + 474 / speed);

    public Action<SKCanvas> Evaluate(SKSizeI size, VisualNode node, string label, FrameContext frame,
        ScorePerformance? performance, NoteGroupScheme? scheme, float[] spectrum, float arcHeight, FontResolver? fonts = null)
    {
        float Parameter(string name, float fallback)
        {
            if (!node.Settings.TryGetValue(name, out var text))
            {
                return fallback;
            }
            return float.TryParse(text, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
                ? value : throw new InvalidDataException(LanguageCatalog.Format("PipelineInvalidParameter", label, name));
        }

        var score = performance?.Score;
        var speed = Parameter("Speed", 300);
        if (speed <= 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("PipelineScrollSpeed"));
        }
        var now = frame.TimeSeconds;
        var notes = performance is not null && Window is not null ? Window(performance, now, speed) : null;
        var grouped = notes is null ? null : performance?.Grouped(scheme);
        var layout = grouped is null ? null : Layout?.Invoke(grouped);
        var anchor = new SKPoint(Parameter("AnchorX", .5f), Parameter("AnchorY", .5f));
        var data = new EffectFrame(frame, spectrum, notes ?? [], score?.Bars ?? [], score?.TrackNames ?? [],
            grouped?.Groups ?? [], frame.Chapter.Index, frame.Chapter.ElapsedSeconds, frame.Chapter.DurationSeconds,
            anchor.X, anchor.Y, (float)node.Gain, node.Color,
            Parameter("SwitchTime", 0), speed, frame.Chapter.Title, score?.LowPitches, score?.HighPitches,
            GroupNames: grouped?.Names, Layout: layout, ArcHeight: arcHeight, Definitions: grouped?.Definitions,
            Style: NoteStyle.Read(node.Settings)) { Fonts = fonts };
        return canvas =>
        {
            using var restore = new SKAutoCanvasRestore(canvas);
            EffectViewport.Apply(canvas, size, node.Settings);
            Draw(canvas, data);
        };
    }
}
