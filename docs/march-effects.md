# 环形频谱和横条谱

在本地示例 `Example.vmusic` 中，从素材库的「时间线」目录打开《夜半节日进行曲》。七人合奏曲绘、环形频谱和分组横条谱分占三条视觉轨道。打开对应的特效图可以修改视觉逻辑，移动曲绘片段只影响背景。

环形频谱的音频输入绑定主混音轨，小节位置与分组横条谱都绑定同一条「同步横条谱」MIDI 轨。两张特效图各有独立实例。素材库还保留了原始编配 MIDI，默认画面读取已同步的事件谱。

`MarchEffects.DrawRing` 将频谱重采样到 80 根放射线，并在圆心显示当前小节。输入的 `Spectrum` 从低频排到高频，乘以 `Gain` 后按 0 到 1 解释。输入为空时保留刻度和小节位置。`Bars` 是按时间递增、单位为秒的小节起点，第一条对应第 1 小节。

`MarchEffects.DrawBars` 以每秒 `Speed` 个设计像素从右向左移动，音符左端在起音时经过判定线。小军鼓的视觉尾迹受下一击限制，原始音符时值不变。两种效果均采用 1920 × 1080 设计坐标，默认锚点为 (0.5, 0.5)。调整锚点会平移对应图层。`Color` 使用 ARGB，0 使用预设金色。

## 输入与分组

- `MarchScore.Load(path)` 接受横条谱 JSON 文件或含 `score.json` 的目录。每条轨道有名称和 `notes` 数组。每个事件依次记录起止秒数、MIDI 音高和力度。此格式使用固定速度，变速工程可直接传入 MIDI 换算后的时间表。
- `InstrumentGroups.March(trackNames, groups)` 按下标依次分成小号、圆号、长号、大号、打击组、长笛。轨道的显式 0 到 5 号分组优先，未指定或为 -1 时按中英文轨名匹配。没有匹配项的轨道放入第 0 组。`GroupNames` 可覆盖显示名称。
- `SwitchTime` 为正时开启鼓笛引奏布局。固定组名按播放头位置切换，移动的音符按各自的起音时间分组。设成 0 可直接显示合奏。
- 载入完整谱面后调用 `NoteLayout.Create(notes, groups, false)`，将结果传给每一帧的 `Layout`。音符或分组变化时重建。每帧 `Notes` 可仅保留横跨可见窗口的事件，包括此前开始且未结束的长音。窗口至少向前后各延伸 `960 / Speed` 秒，并为军鼓尾迹留出余量。

## 参考工程复验

以《夜半节日进行曲》引鼓版为基准，使用已包含引奏的 291 秒谱面，避免二次延迟 8 秒。锚点取默认值，`SwitchTime` 为 40 秒，`Speed` 为 300。设置本地路径后执行以下命令。

```sh
VISUAL_MUSIC_MARCH_SCORE="/path/to/score.json" dotnet test Tests/VisualMusic.Rendering.Tests -c Release --filter FullyQualifiedName~MarchEffectsTests
```

原参考谱有 6,295 条事件。若使用 Example 的「同步横条谱.json」，同时指定 `VISUAL_MUSIC_MARCH_VARIANT=Example`，该版有 6,214 条事件。两个版本均检查 16 轨、长笛和铜管的进入时间、圆号双音分行、末拍命中。在独立的单音测试中检查每 12 帧左移 60 ± 1 像素。可另设 `VISUAL_MUSIC_EFFECT_FRAMES` 指向空目录，保存第 2900 帧的黑底谱面对照图。测试无需原曲绘或音轨，图中的频谱只显示静音刻度。素材文件留在本地。
