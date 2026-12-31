using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using PortEntry = (NanoVideo.Core.Graph.NodePort Port, string? LabelId);

namespace NanoVideo.Graph;

internal static class TextNodes
{
    public static void Register(Dictionary<string, PortEntry[]> entries, bool shader)
    {
        static PortEntry Out(string id, string label, string type = "Number") =>
            (new(id, LanguageCatalog.DefaultText(label), type, true), label);
        static PortEntry In(string id, string label, double value = 0) =>
            (new(id, LanguageCatalog.DefaultText(label), "Number", false) { DefaultValue = value }, label);

        var prefix = shader ? "Shader" : "";
        var active = Out("active", "PortActive");
        var progress = Out("progress", "PortProgress");
        var start = Out("start", "PortCueStart");
        var end = Out("end", "PortCueEnd");
        var cue = In("cue", "PortCueLookup");
        var index = Out("index", "PortCueLookup");
        var elapsed = Out("elapsed", "PortElapsed");
        entries.Add(prefix + "TextTiming", [Out("time", "PortCueTime"), Out("count", "PortCueCount"),
            index, start, end, active, progress]);
        entries.Add(prefix + "TextCue", [cue, start, end, Out("duration", "SequenceDuration"),
            Out("offset", "PortCueFirst"), Out("length", "PortCueLength"), Out("motion", "PortCueMotion"),
            elapsed, progress, active]);
        entries.Add(prefix + "TextCueProgress", [cue, progress, elapsed, Out("before", "PortCueBefore"),
            active, Out("after", "PortCueAfter")]);
        entries.Add(prefix + "TextCueEvent", [In("cue", "PortCueLookup", -1), Out("started", "PortCueStarted"),
            Out("ended", "PortCueEnded"), Out("gap", "PortCueGap")]);
        entries.Add(prefix + "TextCueRange", [cue, In("first", "PortIndex"), In("count", "PortCueCount", -1),
            In("motion", "PortCueMotion", -1), Out("value", "PortResult")]);
        entries.Add(prefix + "TextCueMap", shader
            ? [(new("uv", LanguageCatalog.DefaultText("PortCueCoord"), "Vector2", false), "PortCueCoord"), index,
                Out("coverage", "PortCueCoverage")]
            : [In("cue", "PortCueLookup", -1), Out("layer", "SequenceLayer", "Layer")]);
    }

    public static void Evaluate(FlowStep step, FrameContext frame)
    {
        var text = frame.Text;
        var kind = step.Node.Kind;
        var index = kind == "TextTiming" ? text?.ActiveIndex ?? -1 : (int)Math.Floor(step.Number("cue"));
        var sample = text?.Sample(index);
        void Output(string port, double value) => step.Set(port, value);
        void Flag(string port, bool value) => Output(port, value ? 1 : 0);
        switch (kind)
        {
            case "TextCueEvent":
                var duration = frame.EndSeconds - frame.TimeSeconds;
                int? selected = index == -1 ? null : index;
                Flag("started", text?.Crossed(duration, false, selected) == true);
                Flag("ended", text?.Crossed(duration, true, selected) == true);
                Flag("gap", text is { Current: null, Cues.IsEmpty: false });
                return;
            case "TextCueRange":
                var first = Math.Floor(step.Number("first"));
                var count = Math.Floor(step.Number("count"));
                var motion = Math.Floor(step.Number("motion"));
                Flag("value", sample.HasValue && index >= first && (count < 0 || index < first + count) &&
                    (motion < 0 || sample.Value.Motion == motion));
                return;
            case "TextTiming":
                Output("time", text?.Time ?? 0);
                Output("count", text?.Cues.Length ?? 0);
                Output("index", index);
                break;
            case "TextCue":
                Output("offset", sample?.Start ?? 0);
                Output("length", sample?.Length ?? 0);
                Output("duration", sample?.Duration ?? 0);
                Output("motion", sample?.Motion ?? 0);
                break;
            case "TextCueProgress":
                Flag("before", sample?.Phase == TextCuePhase.Before);
                Flag("after", sample?.Phase == TextCuePhase.After);
                break;
        }
        if (kind != "TextCueProgress")
        {
            Output("start", sample?.StartSeconds ?? 0);
            Output("end", sample?.EndSeconds ?? 0);
        }
        if (kind != "TextTiming")
        {
            Output("elapsed", sample?.LocalTime ?? 0);
        }
        Output("progress", sample?.Progress ?? 0);
        Flag("active", sample?.Phase == TextCuePhase.Active);
    }
}
