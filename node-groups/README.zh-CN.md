# 独立节点组

[English](README.md) · 简体中文

在「模板与节点组」选择「节点组」，双击或将一组节点拖入画布。8 个内置组都不含「画面输出」。将组的图层接到已有的「图层合成」或「画面输出」。空白工程需要先添加「图层与输出 → 画面输出」。

选中组后用 Ctrl/⌘ + G 展开或折叠，用 Ctrl/⌘ + Shift + G 解除分组并保留内部连线。选中要复用的节点，点击「保存选区」即可保存个人版本。每次插入都会生成新标识，修改实例不会改动库内原件。

| 组 | 主要输入与用途 |
| --- | --- |
| [环形频谱](Builtin/Builtin.NodeKindRing.json) | 音频驱动环形频谱，谱面提供小节位置 |
| [分组横条谱](Builtin/Builtin.NodeKindGroupedBars.json) | MIDI 或事件谱驱动横条，默认按源轨道排布 |
| [分章舞台](Builtin/Builtin.NodeKindStage.json) | 双窗频谱和工程场景驱动舞台与标题。需要底图时另接曲绘与图层合成 |
| [弧形光轨](Builtin/Builtin.NodeKindLanes.json) | MIDI 或事件谱驱动各轨音符、和弦与长音 |
| [镜像频谱](Builtin/Builtin.NodeKindMirrorSpectrum.json) | 可由频谱独立驱动，接入音符后按组调整辉光 |
| [呼吸缩放](Builtin/Builtin.LibraryBreathingZoom.json) | 将已有图层接到组内「图层变换」的图层输入。时间经正弦与区间映射，使缩放在 0.92 至 1.08 间变化 |
| [声控微粒](Builtin/Builtin.LibraryAudioParticles.json) | 音量与 0.16 比较，分支为粒子选择 1.05 或 0.48 的强度 |
| [波形倒影](Builtin/Builtin.LibraryWaveMirror.json) | 以 0.45 和 −0.28 的垂直缩放叠加两层波形。非 1080 高度的画布可调整中心 Y 和垂直偏移 |

完整组合见[工程模板](../templates/README.zh-CN.md)。从零连线可参考[位移、换色和循环复制](../docs/visual-programming.zh-CN.md)。
