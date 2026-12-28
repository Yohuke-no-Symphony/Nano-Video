using System.Globalization;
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
        ScorePerformance? performance, float[] spectrum, float arcHeight)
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
        var suite = node.Kind is "Stage" or "Lanes" or "MirrorSpectrum";
        var notes = node.Kind switch
        {
            "MarchBars" => performance?.Query(now - 960 / speed - .5, now + 960 / speed),
            "Lanes" or "MirrorSpectrum" => performance?.Query(now - .34, now + 474 / speed),
            _ => null
        };
        var groups = suite ? performance?.SuiteGroups : performance?.Groups;
        var anchor = new SKPoint(Parameter("AnchorX", .5f), Parameter("AnchorY", .5f));
        var data = new EffectFrame(frame, spectrum, notes ?? [], score?.Bars ?? [], score?.TrackNames ?? [],
            groups ?? [], frame.Chapter.Index, frame.Chapter.ElapsedSeconds, frame.Chapter.DurationSeconds,
            anchor.X, anchor.Y, (float)node.Gain, node.Color,
            Parameter("SwitchTime", 0), speed, frame.Chapter.Title, score?.LowPitches, score?.HighPitches,
            Layout: suite ? performance?.SuiteLayout : performance?.Layout, ArcHeight: arcHeight);
        return canvas =>
        {
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Scale(Size.Width / 1920f, Size.Height / 1080f);
            switch (node.Kind)
            {
                case "Stage":
                    SuiteEffects.DrawStage(canvas, data);
                    break;
                case "Lanes":
                    SuiteEffects.DrawLanes(canvas, data);
                    break;
                case "MirrorSpectrum":
                    SuiteEffects.DrawSpectrum(canvas, data);
                    break;
                case "Ring":
                    MarchEffects.DrawRing(canvas, data);
                    break;
                case "MarchBars":
                    MarchEffects.DrawBars(canvas, data);
                    break;
            }
        };
    }
}
