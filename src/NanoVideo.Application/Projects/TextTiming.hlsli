#ifndef NANOVIDEO_TEXT_TIMING_INCLUDED
#define NANOVIDEO_TEXT_TIMING_INCLUDED
float nv_textTime, nv_textStep, nv_cueCount, nv_cueIndex, nv_cueProgress;
float nv_cueStart, nv_cueEnd, nv_cueActive, nv_cueStarted, nv_cueEnded, nv_cueGap;
float2 nv_cueMapSize;
Texture2D<float4> nv_cueMap;
StructuredBuffer<float4> nv_cueData;

// A point load is required: linear filtering would interpolate logical cue IDs.
float2 nv_textCueAt(float2 uv)
{
    int2 pixel = int2(min(saturate(uv) * nv_cueMapSize, nv_cueMapSize - 1));
    float2 texel = nv_cueMap.Load(int3(pixel, 0)).rg;
    return float2(texel.r - 1, texel.g);
}

// Start and end seconds, UTF-16 start, length.
float4 nv_textCueRange(float index)
{
    uint safeIndex = (uint)clamp(index, 0, max(0, nv_cueCount - 1));
    return index >= 0 && index < nv_cueCount ? nv_cueData[2 * safeIndex] : 0;
}

// Motion group, progress, phase (before/active/after), signed elapsed seconds.
float4 nv_textCueState(float index)
{
    uint safeIndex = (uint)clamp(index, 0, max(0, nv_cueCount - 1));
    return index >= 0 && index < nv_cueCount ? nv_cueData[2 * safeIndex + 1] : 0;
}
#endif
