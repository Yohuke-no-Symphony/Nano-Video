# 夜航 · Night Voyage

[English](README.md) · 简体中文

![月光下帆船驶过港湾的开场画面](Assets/封面.png)

从「新建工程」打开示例。普通版可以直接编辑。可编程版在相同合成中加入 C# 组件、编辑工具和着色器材质。创建工程不改变脚本权限。

两种版本都会在工程内的 `Assets/潮汐来信` 生成四份独立时间线文件。三部成片均为 24 秒、30 fps。曲绘、图、文字样式、测试音频及可选脚本都在此目录。

[story.json](Assets/story.json) 保存两部作品的标题、章节名、图层标签和素材文件名。它们随作品保存，不随界面语言变化。重命名图片、图或着色器时，先更新此文件再重新生成示例。

| 时间线 | 可以尝试的调整 |
| --- | --- |
| `夜航.nvtimeline` | 在 1920 × 1080 横屏画面上拖动播放头，选中「远帆」，调整位置或旋转关键帧来改变航线。 |
| `夜航 · 竖屏.nvtimeline` | 比较 1080 × 1920 的竖屏布局。变体有单独的背景、重新定位的标题和本地流星轨。修改横屏版章节名，观察兼容更改如何传播到变体。 |
| `雨停以前.nvtimeline` | 打开片头实例，编辑「主标题」或「英文副题」。这两个字段只在当前作品覆盖共享默认值。 |
| `共享片头.nvtimeline` | 编辑共享文字或 `主标题.nvstyle`，比较《夜航》的两种布局和《雨停以前》的局部文字。 |

## 试用普通版

- 在素材监视器中打开任一 WAV 文件。从具名选段「灯塔亮起」或「雨声渐远」开始，调整入点和出点，把选段放上空闲轨道。
- 在「星屑」图层中调整「星轨」滤镜的「星光强度」。设为零时闪光消失，天空和船保持原样。图层不透明度也跟随共享音频控制器，可调整起音和释放时间来改变响应。
- 将合成作为实例使用时，可以在公开的「背景画面」参数中指定自己的曲绘。轨道顺序决定默认图层顺序。

两个 WAV 文件用不同包络的滤波噪声检查波形、选段和音频响应。所有图片都由[本地图形源文件](Illustration/Illustration.cs)绘制，无需个人曲目、乐谱或参考图。

## 试用可编程版

启用执行前请审查工程脚本。包含以下三份可编辑源码。

| 文件 | 调整方法 |
| --- | --- |
| [Pulse.cs](Assets/Pulse.cs) | 调整「星屑」组件的「起伏幅度」。输入读取测试信号的归一化 RMS，输出「星光亮度」与图层不透明度相乘。 |
| [星光.hlsl](Assets/星光.hlsl) | 修改生成的 `星光.nvmat` 材质中的 `warmth`，调整漂浮光点的辉光颜色。 |
| [Chapters.cs](Assets/Chapters.cs) | 打开任一成片，执行「潮汐来信 → 生成章节标题」。检查计划生成的轨道、十二个片段及入场关键帧。确认后一次应用，取消时保持原样。撤销一次即可移除全部更改。 |

## 重新生成与验证

按[仓库说明](../../README.zh-CN.md)完成环境配置，从仓库根目录运行以下命令。第一条命令重绘五张图层图片并写入可编辑的节点图。测试覆盖工程创建与复制、普通及受信任渲染、编辑工具输出、目录内容和短片离线导出。

```sh
dotnet run --project Templates/NightVoyage/Illustration -c Release -- Templates/NightVoyage/Assets
dotnet test Tests/NanoVideo.Application.Tests -c Release --filter 'FullyQualifiedName~NightVoyageProjectTests'
dotnet test Tests/NanoVideo.Export.Tests -c Release --filter 'FullyQualifiedName~NightVoyageRenderTests'
```

设置 `NANOVIDEO_VOYAGE_PROJECTS` 指向空目录，可保留应用测试生成的两个工程。设置 `NANOVIDEO_VOYAGE_PREVIEWS` 指向输出目录，可保留导出测试生成的预览。生成的 `封面.png` 是普通版第一帧的 960 × 540 渲染图。检查后将它复制到 `Templates/NightVoyage/Assets`。PNG 使用 Git LFS。
