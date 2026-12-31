# 组件来源

[English](component-sources.md) · 简体中文

在组件上声明 `Guid` 输入并设置 `ComponentObjectKind`。[属性检查器](inspector-api.zh-CN.md)保存[对象字段](object-fields.zh-CN.md)中选中的对象 ID。引用整条轨道时，即使播放到另一个片段，绑定仍指向原轨道。组件在 `Evaluate` 或每个模拟步通过 [ComponentInputs](../src/NanoVideo.Core/Scripting/ComponentInputs.cs) 读取当前活动来源。

| 声明 | 可选对象 | 按输入键读取 |
| --- | --- | --- |
| `TextTiming` | 文字片段或含文字的标准轨道 | `GetTextTiming`、`GetTextTimings` |
| `AudioSource` | 音频、带声音的视频、有声音的片段或含这类片段的标准轨道 | `GetAudioSource` |
| `ImageSource` | 图片、视频、有画面的片段或含这类片段的标准轨道 | `GetImageSource` |
| `MidiSource` | MIDI、谱面资产、MIDI 片段或含这类片段的标准轨道 | `GetMidiSource` |

`TextTrack` 和 `TextClip` 仍各自限定一种[文字时序来源](text-timing.zh-CN.md)。`Audio`、`Image`、`Texture`、`Midi` 等已有项目资产声明保留原有类型限制。通用对象 ID 可以使用 `Any`。轨道和片段的范围限于组件所在合成实例的时间轴。

## 读取音频输入

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("Analysis/Level")]
public sealed class Level
{
    [Input("sound", "Sound", ObjectKind = ComponentObjectKind.AudioSource)]
    public Guid Sound { get; set; }

    [Output("energy", "Energy")]
    public double Energy { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Energy = inputs.GetAudioSource("sound")?.Audio?.Energy ?? 0;
    }
}
```

传入稳定的输入路径，嵌套列表的路径包含元素 ID。三类媒体输入都可使用 `GetMediaSource(key)`，专用方法还会检查类型。未指定、时间轴空档或当前没有活动内容时返回 null。引用丢失或类型不符时保留原 GUID 并发出警告。加载及[导出](export.zh-CN.md)仍需要能够读取依赖文件。

黑板的资产变量只保存项目资产。若字段已选择轨道或片段，创建变量时需另选一个兼容的项目资产作为默认值。

## 读取时间与内容

- `ObjectId` 是所选对象的 ID。`Sources` 中每个活动来源都提供 `TrackId`、`ClipId`、`ClipKind`、`AssetId`、`SourceTime`、`Speed` 和可用的媒体信息。直接引用项目资产时没有轨道或片段。生成画面可能没有素材。转场前半段优先返回离场片段，从中点起优先返回入场片段。
- `SourceTime` 的类型为 `VideoTime`。项目媒体从时间轴零点开始计时。片段按源入点加上已播放的时间乘以速度求值。`Time` 表示采样时刻，视频音轨会扣除音频偏移，混合来源使用时间轴时刻。有效区间含起点、不含终点。
- `Audio` 提供能量、波形和频谱。音频发生重叠时先混音再分析。`Notes` 包含 `Time` 时刻正在演奏的音符，合并谱面采用时间轴坐标。图像来源在合成之前的属性求值阶段提供时序与媒体信息，不提供最终合成像素。
- 预览、历史模拟和导出按各自请求的时刻生成不可变快照。查询[资产数据库](asset-database.zh-CN.md)时使用 `AssetId`。组件准备阶段可以缓存项目数据，活动片段仍需逐帧读取。
