# 组件、图与着色器中的字词时序

[English](text-timing.md) · 简体中文

先在文字片段中[设置字词时序](materials-and-styles.zh-CN.md#单独设置字词时序)。字词索引和动作组从 0 开始。起止秒数以原始文字为准，裁切和变速都保留原始时段。播放区间包含起点，不含终点。

## 组件脚本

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

文字片段上的 `frame.Text` 是当前合成实例的不可变快照 `TextTimingSnapshot`。其他对象读取此属性得到 null。指定单个文字片段时使用 `ComponentObjectKind.TextClip`，选择含有文字的标准轨道时使用 `TextTrack`。属性面板将所选 ID 保存到组件上。隐藏轨道仍可提供时序。

同一字段允许选文字轨道或单个文字片段时，使用 `ComponentObjectKind.TextTiming`。项目媒体与时间轴来源的读取方法见[组件来源](component-sources.zh-CN.md)。

- `inputs.GetTextTiming(key)` 读取当前有效的第一个来源，缺省返回 null。`GetTextTimings(key)` 枚举当前所有匹配片段。转场前半段优先返回离场片段，从中点起优先返回入场片段。脚本进程在每个历史模拟步都按当时的时刻读取。未指定来源或来源当前未播放时返回空结果。已指定的引用丢失或类型不符时还会给出警告。
- `ClipId`、`Content`、`Cues`、`Time` 和 `Speed` 描述文字来源。空档时 `ActiveIndex` 为 −1，`Current` 为 null，`Progress` 为 0。
- `Sample(index)` 和 `FindByOffset(offset)` 返回可空的 `TextCueSample`。可读取 `Index`、`Text`、`Start`、`Length`、`End`（不含该位置）、`StartSeconds`、`EndSeconds`、`Duration`、可为负数的 `LocalTime`、`Motion`、限制在 0 至 1 的 `Progress` 和 `Phase`（`Before`、`Active`、`After`）。双向文字同样使用原文逻辑顺序的 UTF-16 偏移。

## 效果图和 Shader Graph 节点

文字片段默认向自身效果提供时序。在效果实例的「时序来源」中可以改选其他文字片段或轨道，绑定键为 `TextTiming`。若其他图层需要空间遮罩，还要通过图像或图层输入绑定文字画面。只绑定时序时不会提供像素。

| 节点 | 结果 |
| --- | --- |
| 字词时序 | 原文时间、字词总数、当前索引、起止时间、激活状态与进度 |
| 指定字词 | 给定索引的起止秒数、UTF-16 范围、动作组、局部时间、进度与激活状态 |
| 字词进度 | 给定索引的进度、局部时间以及开始前、播放中、结束后标记 |
| 字词事件 | 给定索引或全部字词（−1）的开始与结束脉冲，以及停顿标记。脉冲包含本帧时刻，排除上一帧时刻 |
| 字词范围 | 给定索引落在首项与数量限定的范围内且动作组匹配时返回 1。数量为负表示没有上限，动作组为负表示不限组别 |
| 字词遮罩 | 效果图输出单个字词或全部字词（−1）的白色透明度遮罩。Shader Graph 按 UV 输出索引和覆盖率，可将索引接到「字词进度」 |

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

[内置头文件](../src/NanoVideo.Application/Projects/TextTiming.hlsli)随应用分发，使用尖括号引用时无需额外工程文件。以下参数由引擎提供。

- `nv_textTime`、`nv_textStep`、`nv_cueCount`、`nv_cueIndex`、`nv_cueProgress`、`nv_cueStart`、`nv_cueEnd`、`nv_cueActive`、`nv_cueStarted`、`nv_cueEnded`、`nv_cueGap` 均为 float。起止时间对应当前字词。
- `Texture2D<float4> nv_cueMap` 的 R 通道为索引加一，G 通道为覆盖率，背景为零。`nv_textCueAt(uv)` 根据 `float2 nv_cueMapSize` 做点采样，返回原始索引（背景为 −1）和覆盖率。避免对索引做线性插值。连字等字簇使用首字符的逻辑偏移。逐字显现、字形动画和绘制顺序与正文一致。局部效果在片段蒙版和变换前执行，画布效果包含蒙版与变换。后续自定义像素扭曲应给遮罩应用相同的 UV 映射。
- `StructuredBuffer<float4> nv_cueData` 每个字词占两项。`nv_textCueRange(i)` 读取起止秒数、UTF-16 起点和长度。`nv_textCueState(i)` 读取动作组、进度、阶段（0、1、2）以及可为负数的局部时间。两个函数在索引无效时都返回零。遮罩按需生成，同一材质的多个 Pass 共用。
