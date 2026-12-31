# Text timing in components, graphs and shaders

English · [简体中文](text-timing.zh-CN.md)

[Time the text](materials-and-styles.md#give-words-their-own-timing) first. Cue indices and motion groups start at zero. Seconds belong to the original source. Trimming and stretching preserve the written intervals. An active interval includes the start and excludes the end.

## Component scripts

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("Timing/Word")]
public sealed class Word
{
    [Input("lyrics", "Lyrics", ObjectKind = ComponentObjectKind.TextTrack)]
    public Guid Lyrics { get; set; }

    [Output("progress", "Progress")]
    public double Progress { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        var snapshot = Lyrics == Guid.Empty ? frame.Text : inputs.GetTextTiming("lyrics");
        Progress = snapshot?.Progress ?? 0;
    }
}
```

On a text clip, `frame.Text` is the current composition instance's immutable `TextTimingSnapshot`. Other owners receive null. Choose `ComponentObjectKind.TextClip` for a single clip. `TextTrack` accepts standard tracks containing text. The picker stores the selected ID on the component. A hidden track may still supply timing.

Use `ComponentObjectKind.TextTiming` when the same input can read either a text track or a text clip. See [Component sources](component-sources.md) for project media and timeline sources.

- `inputs.GetTextTiming(key)` returns the first active source, or null. `GetTextTimings(key)` returns all matching active clips. During a transition, the outgoing clip comes first until the midpoint, then the incoming clip comes first. The worker resolves both APIs at each historical simulation step. An inactive or unassigned source returns no samples. An incompatible or missing assigned ID also produces a warning.
- `ClipId`, `Content`, `Cues`, `Time` and `Speed` describe the source. During a pause `ActiveIndex` is −1, `Current` is null and `Progress` is zero.
- `Sample(index)` and `FindByOffset(offset)` return a nullable `TextCueSample`. Read `Index`, `Text`, `Start`, `Length`, `End` (exclusive UTF-16 offset), `StartSeconds`, `EndSeconds`, `Duration`, signed `LocalTime`, `Motion`, clamped `Progress` and `Phase` (`Before`, `Active`, `After`). Offsets use logical source order, including in bidirectional text.

## Effect and Shader Graph nodes

A text clip supplies its clock to attached effects. Choose **Timing source** on an instance to use a different text clip or track. The binding key is `TextTiming`. For a spatial mask on a different layer, also bind its text picture as an image or layer input. Timing alone supplies no pixels.

| Node | Result |
| --- | --- |
| Text Timing | Source time, count and current cue index, interval, activity and progress |
| Text Cue | Indexed interval, UTF-16 range, motion group, elapsed time, progress and activity |
| Text Cue Progress | Per-index progress, elapsed time and before, active and after flags |
| Text Cue Event | Start and end pulses for an index or all cues (−1), and a pause flag. Pulses use the interval from the previous frame, exclusive, through the current frame, inclusive |
| Text Cue Range | 1 when the index falls within the selected first index and count and matches the motion group. Negative count removes the upper limit. Negative motion matches all groups |
| Text Cue Map | Effect graphs emit a white alpha mask for one cue or all (−1). Shader graphs sample an index and coverage at UV. Wire the index into Text Cue Progress |

## HLSL

```hlsl
#include <NanoVideo/TextTiming.hlsli>
float4 PSMain(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 cue = nv_textCueAt(uv);
    float4 state = nv_textCueState(cue.x);
    float3 color = lerp(float3(0.1, 0.4, 0.8), float3(1, 0.8, 0.3), state.y);
    return float4(color, 1) * cue.y;
}
```

The [built-in header](../src/NanoVideo.Application/Projects/TextTiming.hlsli) ships with the application. The angle-bracket include creates no project dependency. The host owns the following uniforms.

- `nv_textTime`, `nv_textStep`, `nv_cueCount`, `nv_cueIndex`, `nv_cueProgress`, `nv_cueStart`, `nv_cueEnd`, `nv_cueActive`, `nv_cueStarted`, `nv_cueEnded` and `nv_cueGap` are floats. The start and end refer to the current cue.
- `Texture2D<float4> nv_cueMap` stores index plus one in R and coverage in G. Background is zero. `nv_textCueAt(uv)` point-loads the texture using `float2 nv_cueMapSize` and returns the decoded index (−1 for background) and coverage. Avoid linear filtering. Shaped clusters share the logical offset of their first character. Reveal, animated glyphs and paint order follow the text renderer. Local passes precede the clip mask and transform. Canvas passes include them. Subsequent custom pixel warps must apply the same UV mapping to the mask.
- `StructuredBuffer<float4> nv_cueData` stores two entries per cue. `nv_textCueRange(i)` reads start and end seconds, UTF-16 start and length. `nv_textCueState(i)` reads motion group, progress, phase (0, 1, 2) and signed elapsed seconds. Both helpers return zero for invalid indices. The map is generated on demand and shared by the passes of a material.
