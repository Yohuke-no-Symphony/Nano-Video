using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using PortEntry = (NanoVideo.Core.Graph.NodePort Port, string? LabelId);

namespace NanoVideo.Graph;

public static class VfxNodes
{
    public static bool IsSupported(string kind) => kind switch
    {
        "Number" or "Time" or "Math" or "Compare" or "Branch" or "Remap" or "Map" or "Beat" or "Oscillator" or
            "Pulse" or "CombineVector2" or "SplitVector2" or "SetVariable" or "GetVariable" or "Image" or "Midi" or
            "LoadMaterial" or "SetMaterialFloat" or "SetMaterialVector" or "GraphInput" or "GraphOutput" or
            "BlackboardRead" or "Subgraph" => true,
        _ => kind.StartsWith("Vfx", StringComparison.Ordinal) && NodeCatalog.IsBuiltIn(kind)
    };

    internal static Dictionary<string, PortEntry[]> Register(Dictionary<string, PortEntry[]> catalog)
    {
        static PortEntry In(string id, string label, string type) =>
            (new(id, LanguageCatalog.DefaultText(label), type, false), label);

        static PortEntry Out(string id, string label, string type) =>
            (new(id, LanguageCatalog.DefaultText(label), type, true), label);

        static PortEntry Number(string id, string label, double initial = 0, double? min = 0, double? max = null) =>
            (new(id, LanguageCatalog.DefaultText(label), "Number", false)
            {
                DefaultValue = initial, Minimum = min, Maximum = max
            }, label);

        static PortEntry Vector(string id, string label, double x = 0, double y = 0) =>
            (new(id, LanguageCatalog.DefaultText(label), "Vector2", false) { VectorDefaultValue = new(x, y) }, label);

        var origin = Vector("origin", "ChannelPosition", .5, .5);
        var extent = Vector("extent", "VfxHalfExtent", .5, .5);
        var source = Out("source", "VfxSource", "VfxSource");
        var mask = In("mask", "PortMask", "Layer");
        var particles = In("particles", "VfxParticles", "VfxParticles");
        var result = Out("particles", "VfxParticles", "VfxParticles");
        var events = Out("events", "VfxEvents", "Number");
        catalog.Add("VfxPoint", [origin, source]);
        catalog.Add("VfxRectangle", [origin, extent, source]);
        catalog.Add("VfxCircle", [origin, extent, source]);
        catalog.Add("VfxTextOutline", [mask, origin, extent, source]);
        catalog.Add("VfxImageMask", [mask, origin, extent, source]);
        catalog.Add("VfxBeat", [Number("bpm", "PortBpm", 120), Number("offset", "PortOffset", 0, null), events]);
        catalog.Add("VfxMarker", [events]);
        catalog.Add("VfxNote", [In("notes", "NodeNotes", "Notes"), events]);
        catalog.Add("VfxEmit",
        [
            In("source", "VfxSource", "VfxSource"), Number("rate", "VfxRate", 30), Number("burst", "VfxBurst", 1),
            Number("events", "VfxEvents"), Number("perEvent", "VfxPerEvent", 1), Number("seed", "VfxSeed", 1, null),
            Number("capacity", "VfxCapacity", 4096), Out("spawn", "VfxSpawn", "VfxSpawn")
        ]);
        catalog.Add("VfxInitialize",
        [
            In("spawn", "VfxSpawn", "VfxSpawn"), Number("life", "VfxLife", 3), Number("lifeSpread", "VfxLifeSpread"),
            Vector("velocity", "VfxVelocity", 0, -.1), Vector("velocitySpread", "VfxVelocitySpread", .1, .1),
            Number("radius", "VfxRadius", .004), Number("radiusSpread", "VfxRadiusSpread"), result
        ]);
        catalog.Add("VfxParticle",
        [
            Out("position", "ChannelPosition", "Vector2"), Out("velocity", "VfxVelocity", "Vector2"),
            Out("age", "VfxAge", "Number"), Out("progress", "PortProgress", "Number")
        ]);
        catalog.Add("VfxField", [Vector("acceleration", "VfxAcceleration"), Out("force", "VfxField", "VfxForce")]);
        catalog.Add("VfxMotion",
        [
            particles, Vector("gravity", "VfxGravity"), Vector("wind", "VfxWind"), Number("drag", "VfxDrag"),
            Number("noise", "VfxNoise"), Number("frequency", "PortFrequency", 1),
            In("force", "VfxField", "VfxForce"), result
        ]);
        catalog.Add("VfxCollision",
        [
            particles, mask, Number("bounds", "VfxBounds", 1, 0, 1), Number("bounce", "VfxRestitution", .8, 0, 1),
            Number("kill", "VfxKill", 0, 0, 1), result
        ]);
        catalog.Add("VfxTrail", [particles, Number("duration", "SequenceDuration", .12), result]);
        catalog.Add("VfxColor",
        [
            Number("red", "VfxRed", 1, 0, 1), Number("green", "VfxGreen", 1, 0, 1), Number("blue", "VfxBlue", 1, 0, 1),
            Number("alpha", "ChannelOpacity", 1, 0, 1), Out("color", "VfxColor", "VfxColor")
        ]);
        catalog.Add("VfxDraw",
        [
            particles, In("startColor", "VfxStartColor", "VfxColor"), In("endColor", "VfxEndColor", "VfxColor"),
            Number("endScale", "VfxEndScale", 1), Number("glow", "VfxGlow"), Number("twinkle", "VfxTwinkle"),
            In("texture", "VfxTexture", "Layer"), In("material", "ProjectMaterial", "Material"),
            Out("layer", "SequenceLayer", "Layer")
        ]);
        return catalog;
    }
}
