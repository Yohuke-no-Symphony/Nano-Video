using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

internal sealed partial class ShaderGraphCompiler
{
    private string TextExpression(VisualNode node, string output)
    {
        string Scalar(string name) => Declare("nv_" + name, "float");
        if (node.Kind == "ShaderTextTiming")
        {
            return Scalar(output switch
            {
                "time" => "textTime",
                "count" => "cueCount",
                "index" => "cueIndex",
                "progress" => "cueProgress",
                "start" => "cueStart",
                "end" => "cueEnd",
                _ => "cueActive"
            });
        }
        if (node.Kind == "ShaderTextCueMap")
        {
            var uv = Input(node, "uv", "nv_uv");
            var size = Declare("nv_cueMapSize", "float2");
            var map = Declare("nv_cueMap", "Texture2D<float4>");
            var texel = $"{map}.Load(int3(min(saturate({uv}) * {size}, {size} - 1), 0))";
            return output == "index" ? $"{texel}.r - 1" : $"{texel}.g";
        }
        if (output == "gap")
        {
            return Scalar("cueGap");
        }

        string Integer(string name) => $"floor({Input(node, name)})";
        var cue = Integer("cue");
        var total = Scalar("cueCount");
        var valid = $"({cue} >= 0 && {cue} < {total})";
        var index = $"(2u * (uint)clamp({cue}, 0, max(0, {total} - 1)))";
        var buffer = Declare("nv_cueData", "StructuredBuffer<float4>");
        var range = $"{buffer}[{index}]";
        var state = $"{buffer}[{index} + 1u]";
        if (node.Kind == "ShaderTextCueRange")
        {
            var first = Integer("first");
            var count = Integer("count");
            var motion = Integer("motion");
            return $"{valid} && {cue} >= {first} && ({count} < 0 || {cue} < {first} + {count}) && " +
                $"({motion} < 0 || {motion} == {state}.x) ? 1.0 : 0.0";
        }
        if (node.Kind == "ShaderTextCueEvent")
        {
            var all = Scalar(output == "started" ? "cueStarted" : "cueEnded");
            var time = Scalar("textTime");
            var step = Scalar("textStep");
            var point = range + (output == "started" ? ".x" : ".y");
            return $"{cue} == -1 ? {all} : ({valid} && {time} - {step} < {point} && {point} <= {time} ? 1.0 : 0.0)";
        }

        var value = output switch
        {
            "start" => range + ".x",
            "end" => range + ".y",
            "offset" => range + ".z",
            "length" => range + ".w",
            "duration" => $"{range}.y - {range}.x",
            "motion" => state + ".x",
            "progress" => state + ".y",
            "elapsed" => state + ".w",
            "before" => $"({state}.z == 0 ? 1.0 : 0.0)",
            "active" => $"({state}.z == 1 ? 1.0 : 0.0)",
            "after" => $"({state}.z == 2 ? 1.0 : 0.0)",
            _ => throw new ArgumentException(output)
        };
        return $"{valid} ? {value} : 0.0";
    }
}
