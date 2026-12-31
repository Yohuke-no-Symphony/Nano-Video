using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using PortEntry = (NanoVideo.Core.Graph.NodePort Port, string? LabelId);

namespace NanoVideo.Graph;

internal static class ShaderNodes
{
    internal static Dictionary<string, PortEntry[]> Register(Dictionary<string, PortEntry[]> catalog)
    {
        static PortEntry In(string id, string label, string type) =>
            (new(id, LanguageCatalog.DefaultText(label), type, false), label);

        static PortEntry Out(string id, string label, string type) =>
            (new(id, LanguageCatalog.DefaultText(label), type, true), label);

        static PortEntry Scalar(string id, string label, double value = 0) =>
            (new(id, LanguageCatalog.DefaultText(label), "Number", false) { DefaultValue = value }, label);

        var uv = In("uv", "ShaderPortUV", "Vector2");
        TextNodes.Register(catalog, true);
        var color = In("color", "SequenceColor", "Vector4");
        var value = Out("value", "PortResult", "Vector4");
        var texture = Out("texture", "ShaderPortTexture", "Texture2D");
        var buffer = Out("buffer", "ShaderPortBuffer", "StructuredBuffer");
        var vector = Out("value", "PortResult", "Vector2");
        var xyz = Out("value", "PortResult", "Vector3");
        var a = In("a", "PortA", "Vector4");
        var b = In("b", "PortB", "Vector4");
        var x = Scalar("x", "VectorAxisX");
        var y = Scalar("y", "VectorAxisY");
        var z = Scalar("z", "ShaderPortZ");
        catalog.Add("ShaderVertex", [In("position", "ChannelPosition", "Vector2"), uv,
            Scalar("columns", "ShaderMeshColumns", 32), Scalar("rows", "ShaderMeshRows", 18)]);
        catalog.Add("ShaderPixel", [color]);
        catalog.Add("ShaderCompute", [color, texture]);
        catalog.Add("ShaderComputeBuffer", [color, Scalar("count", "PortCount", 256), buffer]);
        catalog.Add("ShaderHistory", [texture]);
        catalog.Add("ShaderBufferHistory", [buffer]);
        catalog.Add("ShaderIndex", [Out("value", "PortIndex", "Number")]);
        catalog.Add("ShaderBufferRead", [In("buffer", "ShaderPortBuffer", "StructuredBuffer"),
            Scalar("index", "PortIndex"), value]);
        catalog.Add("ShaderTexture", [texture]);
        catalog.Add("ShaderTextureB", [texture]);
        catalog.Add("ShaderUV", [vector]);
        catalog.Add("ShaderPosition", [vector]);
        catalog.Add("ShaderResolution", [vector]);
        catalog.Add("ShaderTime",
        [
            Out("time", "PortSeconds", "Number"), Out("clipTime", "PortClipSeconds", "Number"),
            Out("sourceTime", "PortSourceSeconds", "Number"), Out("progress", "PortProgress", "Number"),
            Out("energy", "PortEnergy", "Number")
        ]);
        catalog.Add("ShaderSample", [In("texture", "ShaderPortTexture", "Texture2D"), uv, value]);
        catalog.Add("ShaderVector3", [x, y, z, xyz]);
        catalog.Add("ShaderVector4", [x, y, z, Scalar("w", "ShaderPortW", 1), value]);
        catalog.Add("ShaderPackColor", [In("rgb", "ShaderPortRgb", "Vector3"), Scalar("alpha", "ShaderPortAlpha", 1), value]);
        catalog.Add("ShaderSplit",
        [
            color, Out("x", "VectorAxisX", "Number"), Out("y", "VectorAxisY", "Number"),
            Out("z", "ShaderPortZ", "Number"), Out("w", "ShaderPortW", "Number"),
            Out("xy", "ShaderPortXY", "Vector2"), Out("rgb", "ShaderPortRgb", "Vector3")
        ]);
        catalog.Add("ShaderAdd", [a, b, value]);
        catalog.Add("ShaderMultiply", [a, b, value]);
        catalog.Add("ShaderLerp", [a, b, Scalar("t", "PortProgress", .5), value]);
        catalog.Add("ShaderOffset", [In("position", "ChannelPosition", "Vector2"),
            In("offset", "ShaderPortOffset", "Vector2"), vector]);
        catalog.Add("ShaderScale", [In("vector", "GraphTypeVector2", "Vector2"), Scalar("scale", "ChannelScale", 1), vector]);
        catalog.Add("ShaderFunction", [color, value]);
        return catalog;
    }
}
