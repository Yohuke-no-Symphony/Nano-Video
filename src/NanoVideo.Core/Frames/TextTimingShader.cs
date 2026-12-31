namespace NanoVideo.Core.Frames;

/// <summary>Shared field types for the text timing shader ABI.</summary>
public static class TextTimingShader
{
    public static string? FieldType(string name) => name switch
    {
        "nv_textTime" or "nv_textStep" or "nv_cueCount" or "nv_cueIndex" or "nv_cueProgress" or
        "nv_cueStart" or "nv_cueEnd" or "nv_cueActive" or "nv_cueStarted" or "nv_cueEnded" or "nv_cueGap" => "float",
        "nv_cueData" => "StructuredBuffer<float4>",
        "nv_cueMap" => "Texture2D",
        "nv_cueMapSize" => "float2",
        _ => null
    };

    public static float[] CueData(TextTimingSnapshot? text)
    {
        if (text is null || text.Cues.IsEmpty)
        {
            // Keep speculative loads of the first entry in a branchless shader in bounds.
            return new float[8];
        }
        var data = new float[checked(text.Cues.Length * 8)];
        for (var i = 0; i < text.Cues.Length; i++)
        {
            var cue = text.Sample(i)!.Value;
            var offset = i * 8;
            data[offset] = (float)cue.StartSeconds;
            data[offset + 1] = (float)cue.EndSeconds;
            data[offset + 2] = cue.Start;
            data[offset + 3] = cue.Length;
            data[offset + 4] = cue.Motion;
            data[offset + 5] = (float)cue.Progress;
            data[offset + 6] = (float)cue.Phase;
            data[offset + 7] = (float)cue.LocalTime;
        }
        return data;
    }
}
