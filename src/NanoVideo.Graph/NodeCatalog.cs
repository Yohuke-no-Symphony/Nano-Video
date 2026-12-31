using System.Collections.Frozen;
using NanoVideo.Core;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using PortEntry = (NanoVideo.Core.Graph.NodePort Port, string? LabelId);

namespace NanoVideo.Graph;

public static class NodeCatalog
{
    private static readonly FrozenDictionary<string, PortEntry[]> definitions = DefinePorts();

    public static IReadOnlyDictionary<string, string> Kinds { get; } = definitions.Keys.ToFrozenDictionary(
        kind => kind, kind => LanguageCatalog.DefaultText(NodeLabels.KindId(kind)));

    internal static bool IsBuiltIn(string kind) => definitions.ContainsKey(kind);

    internal static ReadOnlySpan<PortEntry> PortsFor(string kind) => definitions.GetValueOrDefault(kind);

    private static FrozenDictionary<string, PortEntry[]> DefinePorts()
    {
        static PortEntry Input(string id, string labelId, string type = "Number") =>
            (new(id, LanguageCatalog.DefaultText(labelId), type, false), labelId);

        static PortEntry Output(string id, string labelId, string type = "Number") =>
            (new(id, LanguageCatalog.DefaultText(labelId), type, true), labelId);

        var audio = Input("audio", "AssetAudio", "Audio");
        var energy = Input("energy", "PortEnergy");
        var layer = Input("layer", "SequenceLayer", "Layer");
        var series = Input("series", "PortData", "Series");
        var notes = Input("notes", "NodeNotes", "Notes");
        var output = Output("layer", "SequenceLayer", "Layer");
        var result = Output("value", "PortResult");
        var value = Input("value", "SequenceValue");
        var motion = Input("motion", "PortMotion");
        var picture = Input("input", "SequenceLayer", "Layer");
        var material = Input("material", "ProjectMaterial", "Material");
        var instance = Output("material", "ProjectMaterial", "Material");
        var active = Output("active", "PortActive");
        var progress = Output("progress", "PortProgress");
        var seconds = Input("seconds", "PortSeconds");
        var phase = Output("phase", "PortPhase");
        var condition = Input("condition", "PortCondition");
        PortEntry[] analysis = [audio, Output("series", "PortData", "Series")];
        PortEntry[] operands = [Input("a", "PortA"), Input("b", "PortB"), result];
        PortEntry[] marker =
        [
            Output("index", "PortSequenceNumber"), Output("elapsed", "PortElapsed"),
            Output("duration", "SequenceDuration"), progress, active
        ];

        var entries = new Dictionary<string, PortEntry[]>()
        {
            ["Audio"] = [Output("audio", "AssetAudio", "Audio")],
            ["Spectrum"] = analysis,
            ["Waveform"] = analysis,
            ["Energy"] = [audio, Output("energy", "PortEnergy")],
            ["Map"] = [energy, result],
            ["Bars"] = [series, energy, output],
            ["SpectrumBand"] =
            [
                Input("series", "NodeSpectrum", "Series"), Input("start", "PortStart"), Input("end", "PortEnd"),
                Output("rms", "PortRms"), Output("peak", "PortPeak")
            ],
            ["Beat"] =
            [
                seconds, Input("bpm", "PortBpm"), Input("offset", "PortOffset"),
                Output("beats", "PortBeats"), Output("index", "PortBeatIndex"), phase
            ],
            ["Oscillator"] =
            [
                seconds, Input("frequency", "PortFrequency"), Input("shift", "PortPhaseShift"),
                Output("sine", "PortSine"), Output("triangle", "PortTriangle"), Output("square", "PortSquare"), phase
            ],
            ["Pulse"] =
            [
                Input("phase", "PortPhase"), Input("width", "PortWidth"), Input("attack", "PortAttack"),
                Output("value", "PortEnvelope"), Output("gate", "PortGate")
            ],
            ["Number"] = [value, result],
            ["OnClipEnter"] = [Output("value", "ScriptEventCount"), Output("elapsed", "PortElapsed")],
            ["OnBeat"] = [Input("bpm", "PortBpm"), Output("value", "ScriptEventCount"),
                Output("index", "PortBeatIndex"), Output("elapsed", "PortElapsed")],
            ["OnMarker"] = [Output("value", "ScriptEventCount"), Output("index", "PortSequenceNumber"),
                Output("elapsed", "PortElapsed")],
            ["Emit"] = [Input("trigger", "ScriptEventTrigger"), Input("count", "ScriptPulseCount"), result],
            ["SetProperty"] = [Input("trigger", "ScriptEventTrigger"), value, Input("fallback", "ScriptEventIdle"), result],
            ["Time"] =
            [
                Output("seconds", "PortSeconds"), Output("frame", "PortFrame"),
                Output("clipSeconds", "PortClipSeconds"), Output("clipSourceSeconds", "PortClipSourceSeconds"), progress,
                Output("timelineSeconds", "PortTimelineSeconds"), Output("sourceSeconds", "PortSourceSeconds"),
                Output("timelineProgress", "PortTimelineProgress"), Output("sourceProgress", "PortSourceProgress")
            ],
            ["Math"] = operands,
            ["Compare"] = operands,
            ["Chapter"] = marker,
            ["Marker"] = marker,
            ["Branch"] = [condition, Input("true", "PortTrue"), Input("false", "PortFalse"), result],
            ["LayerBranch"] = [condition, Input("true", "PortTrue", "Layer"), Input("false", "PortFalse", "Layer"), output],
            ["Transform"] =
            [
                picture, Input("position", "ChannelPosition", "Vector2"), Input("opacity", "ChannelOpacity"),
                (new("scale", LanguageCatalog.DefaultText("ChannelScale"), "Vector2", false)
                    { VectorDefaultValue = new(1, 1) }, "ChannelScale"),
                Input("angle", "ChannelRotation"), Input("pivot", "SequencePivot", "Vector2"), output
            ],
            ["Remap"] =
            [
                value, Input("inMin", "PortInMin"), Input("inMax", "PortInMax"),
                Input("outMin", "PortOutMin"), Input("outMax", "PortOutMax"), Input("clamp", "PortClamp"), result
            ],
            ["CombineVector3"] = [Input("x", "VectorAxisX"), Input("y", "VectorAxisY"), Input("z", "ShaderPortZ"),
                Output("value", "PortResult", "Vector3")],
            ["SplitVector3"] = [Input("value", "SequenceValue", "Vector3"), Output("x", "VectorAxisX"),
                Output("y", "VectorAxisY"), Output("z", "ShaderPortZ")],
            ["CombineColor"] = [Input("r", "ColorRed"), Input("g", "ColorGreen"), Input("b", "ColorBlue"),
                (new("a", LanguageCatalog.DefaultText("ColorAlpha"), "Number", false) { DefaultValue = 1 }, "ColorAlpha"),
                Output("value", "PortResult", "Vector4")],
            ["SplitColor"] = [Input("value", "SequenceValue", "Vector4"), Output("r", "ColorRed"),
                Output("g", "ColorGreen"), Output("b", "ColorBlue"), Output("a", "ColorAlpha")],
            ["CombineVector2"] = [Input("x", "VectorAxisX"), Input("y", "VectorAxisY"), Output("value", "PortResult", "Vector2")],
            ["SplitVector2"] = [Input("value", "SequenceValue", "Vector2"), Output("x", "VectorAxisX"), Output("y", "VectorAxisY")],
            ["SetVariable"] = [value, result],
            ["GetVariable"] = [result],
            ["LoopInput"] = [Output("index", "PortIndex"), Output("accumulator", "PortAccumulator")],
            ["For"] =
            [
                Input("count", "PortCount"), Input("initial", "PortInitial"), Input("next", "PortNext"),
                Input("item", "PortIterationLayer", "Layer"), result, output
            ],
            ["Midi"] = [Output("notes", "NodeNotes", "Notes")],
            ["Notes"] = [notes, output],
            ["NoteGroups"] = [notes, Output("result", "NodeNotes", "Notes")],
            ["Image"] = [output],
            ["Blend"] = [Input("bottom", "PortBackground", "Layer"), Input("top", "PortForeground", "Layer"), output],
            ["LayerProperties"] =
            [
                active, Output("position", "ChannelPosition", "Vector2"), Output("anchor", "ChannelAnchor", "Vector2"),
                Output("scale", "ChannelScale", "Vector2"),
                Output("rotation", "ChannelRotation"), Output("opacity", "ChannelOpacity")
            ],
            ["DualSpectrum"] = analysis,
            ["Particles"] = [energy, output],
            ["Mask"] = [picture, Input("mask", "PortMask", "Layer"), output],
            ["Backdrop"] = [energy, motion, series, output],
            ["Code"] = [(energy.Port with { Name = "Energy" }, null), (result.Port with { Name = "Result" }, null)],
            ["Draw"] = [(energy.Port with { Name = "Energy" }, null), (output.Port with { Name = "Layer" }, null)],
            ["LoadMaterial"] = [instance],
            ["SetMaterialFloat"] = [material, value, instance],
            ["SetMaterialVector"] = [material, Input("value", "SequenceValue", "Vector2"), instance],
            ["ApplyMaterial"] = [picture, material, output],
            ["Shader"] =
            [
                picture, Input("inputB", "PortLayerB", "Layer"), Input("progress", "PortTransitionProgress"),
                energy, motion, series, output
            ],
            ["Output"] = [layer]
        };
        TextNodes.Register(entries, false);
        var catalog = new ModuleCatalog<string, KeyValuePair<string, PortEntry[]>>(item => item.Key,
            ("Flow", entries), ("Shader", ShaderNodes.Register(new())), ("Vfx", VfxNodes.Register(new())),
            ("Music", MusicVisual.Catalog.All.ToDictionary(item => item.Kind, item => item.Ports().ToArray())));
        return catalog.All.ToFrozenDictionary();
    }

    public static VisualNode Create(string kind, double x, double y)
    {
        if (!definitions.TryGetValue(kind, out var ports))
        {
            throw new ArgumentException(LanguageCatalog.Format("NodeUnknownKind", kind));
        }
        var source = kind switch
        {
            "Code" => "return energy * energy;",
            "Draw" => "return new DrawCommand(frame.CanvasWidth / 8f, frame.CanvasHeight * 13f / 27, (float)(frame.CanvasWidth * .75 * energy), frame.CanvasHeight / 27f, 0xFF73D8C1);",
            "Shader" => HlslTemplates.FILTER,
            _ => ""
        };
        return new(Guid.NewGuid(), kind, Kinds[kind], x, y)
        {
            Ports = ports.Select(entry => entry.Port).ToArray(),
            Source = source,
            Color = MusicVisual.Catalog.TryGet(kind, out _) ? 0 : 0xFF73D8C1
        };
    }

    public static NodeGraph Default()
    {
        var input = Create("Audio", 30, 75);
        var spectrum = Create("Spectrum", 235, 20);
        var energy = Create("Energy", 235, 155);
        var bars = Create("Bars", 445, 20);
        var shader = Create("Shader", 655, 70);
        var output = Create("Output", 865, 70);
        return new([input, spectrum, energy, bars, shader, output],
        [
            new(input.Id, "audio", spectrum.Id, "audio"),
            new(input.Id, "audio", energy.Id, "audio"),
            new(spectrum.Id, "series", bars.Id, "series"),
            new(bars.Id, "layer", shader.Id, "input"),
            new(energy.Id, "energy", shader.Id, "energy"),
            new(shader.Id, "layer", output.Id, "layer")
        ]);
    }
}
