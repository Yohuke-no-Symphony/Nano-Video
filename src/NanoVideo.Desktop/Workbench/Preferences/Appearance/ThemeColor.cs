using Avalonia.Media;
using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Workbench;

internal sealed record ThemeColor(string Group, string Key, string Dark, string Light)
{
    public static readonly ThemeColor[] Fields =
    [
        new("Interface", "Accent", "#73D8C1", "#006F62"),
        new("Interface", "Background", "#1B1D20", "#F6F7F9"),
        new("Interface", "Surface", "#242629", "#FFFFFF"),
        new("Interface", "Section", "#303337", "#E8EDF0"),
        new("Interface", "Border", "#34373B", "#D4DADF"),
        new("Interface", "Text", "#E1E5E7", "#202A30"),
        new("Interface", "Muted", "#ABB4B9", "#53616F"),
        new("Status", "Success", "#79DDB4", "#15754C"),
        new("Status", "Warning", "#E5AC74", "#98430F"),
        new("Status", "Error", "#FF8880", "#BA282D"),
        new("Timeline", "ClipVideo", "#354E63", "#C2DCF0"),
        new("Timeline", "ClipImage", "#3C536D", "#CEDCEF"),
        new("Timeline", "ClipAudio", "#20413C", "#C1E4DA"),
        new("Timeline", "ClipMidi", "#3C344F", "#E3D8F8"),
        new("Timeline", "ClipEffect", "#57496F", "#DCD1F3"),
        new("Timeline", "ClipSelected", "#365C59", "#A0DBCF"),
        new("Timeline", "Range", "#3373D8C1", "#44006F62"),
        new("Timeline", "Playhead", "#FFCA7E", "#B25612"),
        new("Timeline", "TimeGrid", "#0EFFFFFF", "#220D2D37"),
        new("Timeline", "TrackBorder", "#41454C", "#C7D2D8"),
        new("Audio", "Envelope", "#77D9BE", "#106D60"),
        new("Audio", "WaveLeft", "#85F5D6", "#0A7864"),
        new("Audio", "WaveRight", "#B2CCFF", "#365BBA"),
        new("Audio", "WaveOverlay", "#C6E9FFFD", "#DDE9FFFD"),
        new("Audio", "SpectrumLow", "#101526", "#101526"),
        new("Audio", "SpectrumMid", "#138FB5", "#138FB5"),
        new("Audio", "SpectrumHigh", "#FFF3D5", "#FFF3D5"),
        new("Graph", "GraphCanvas", "#191B1E", "#F1F4F6"),
        new("Graph", "GraphGrid", "#363A3D", "#CFD6DB"),
        new("Graph", "NodeTitle", "#303337", "#E1E9ED"),
        new("Graph", "NodeBorder", "#50555B", "#91A3AF"),
        new("Graph", "PortNumber", "#F3BA76", "#A95B00"),
        new("Graph", "PortVector", "#9DDF8A", "#347127"),
        new("Graph", "PortAudio", "#73D8C1", "#006F62"),
        new("Graph", "PortSeries", "#A79BF6", "#6049BA"),
        new("Graph", "PortNotes", "#F3A2BB", "#B12E5B"),
        new("Graph", "PortLayer", "#80BEF8", "#156FAD"),
        new("Graph", "PortMaterial", "#DBA4EC", "#8837AC"),
        new("Curve", "CurveX", "#73D8C1", "#006F62"),
        new("Curve", "CurveY", "#C5A1FF", "#6736AA"),
        new("Curve", "CurveZ", "#F3A391", "#AB382E"),
        new("Curve", "Keyframe", "#E5EBEF", "#263541"),
        new("Curve", "Tangent", "#F6C990", "#A86013"),
        new("Curve", "Guide", "#56616C", "#94A8B7"),
        new("Code", "Keyword", "#B1A3F2", "#6633AD"),
        new("Code", "CodeString", "#F3BC85", "#A34D1B"),
        new("Code", "Number", "#B7DA88", "#387124"),
        new("Code", "Comment", "#88989A", "#527266"),
        new("Code", "Namespace", "#94C8F0", "#2859A4"),
        new("Code", "Type", "#73D8C1", "#006F62"),
        new("Code", "Method", "#F1DAA5", "#835B14"),
    ];

    public bool Alpha => Dark.Length == 9;
    public string Label => "Theme.Color." + Key;
    public string Default(bool light) => light ? Light : Dark;

    public string Read(ThemeSettings settings, bool light)
    {
        var value = (light ? settings.Light : settings.Dark)?.GetValueOrDefault(Key);
        return value is not null && Valid(value) ? value : Default(light);
    }

    public bool Valid(string value) =>
        value.StartsWith('#') && (value.Length == 7 || Alpha && value.Length == 9) && Color.TryParse(value, out _);
}
