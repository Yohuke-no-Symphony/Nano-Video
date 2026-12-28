<p align="center">
  <img src="src/VisualMusic.Desktop/Assets/AppIcon.png" width="112" alt="Visual Music 指挥家图标" />
</p>

<h1 align="center">Visual Music</h1>

<p align="center">在 macOS 和 Windows 上剪辑音乐可视化视频</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#快速开始">快速开始</a> ·
  <a href="#工程模板">工程模板</a> ·
  <a href="#命令行">命令行</a> ·
  <a href="#从源码运行">从源码运行</a>
</p>

把曲绘或视频拖到时间线，排好镜头，在切点加转场。想让音符或频谱贯穿整首歌，可以把生成图放在上方的独立画面轨，绑定音频或 MIDI。只有自定义效果才需要打开节点图。

![Visual Music 早期版本的工作台](docs/assets/screenshot.png)

## 功能

- **剪辑与转场**　裁剪、移动片段或调整速率，在切点使用 30 种内置转场。展开片段和轨道组，给位置、缩放、不透明度或特效参数添加关键帧。
- **音频与 MIDI**　[混合多条音频轨](docs/tracks.md)，独立选择驱动频谱和音符的采样来源。标记段落和章节，按 MIDI 的速度图与拍号定位小节。
- **可视化编程**　用生成图绘制图层，给片段或轨道组附加处理图，或编辑自己的[双输入转场](docs/visual-programming.md)。用 [C#](docs/scripting.md) 计算数值、[绘制二维图形](docs/drawing.md)，或用 [SkSL](docs/rendering.md) 编写光效。
- **多时间线**　横屏完整版和竖屏短版共享素材和特效图，各自保存轨道、画布、帧率、选段和导出设置。
- **工作台**　Studio 上方左侧是素材库，中间用标签切换预览、节点图和代码，右侧是属性。底部时间线默认占 38%。可调整[停靠面板](docs/workbench.md)，个人布局与工程分开保存。
- **视频导出**　将整条时间线或选段导出为 [MP4](docs/export.md)，支持 H.264、HEVC 和章节标记。

## 快速开始

1. 在欢迎页选择 **新建工程 → 空白工程**。可以在创建时选一首歌，也可以稍后把音频拖到时间线。
2. 从文件管理器把两张曲绘拖到 **素材库**，再把它们首尾相接地放到同一条画面轨上。也可以直接把文件拖到时间线，导入和编排一次完成。
3. 将 **内置预设 → 基础剪辑 → 交叉溶解** 拖到两张图片的切点。选中转场，在属性中把 **转场时长** 设为 2 秒。两张各 5 秒的图片重叠 2 秒，画面共 8 秒。按 **空格键** 预览。
4. 需要持续显示的可视化效果时，在 **特效图** 下新建生成图，拖到独立画面轨的起点。将这个特效片段延伸到歌曲末尾，就能跨过曲绘切点连续播放。
5. 按 **Cmd/Ctrl + S** 保存，选择 **文件 → 导出视频** 生成 MP4。

只拖到素材库的音频不会自动播放。预览和导出使用时间线上可听轨道的混音。转场只改变所在轨道的编排，音乐更长时会继续播放。可以拉长最后一张曲绘来覆盖余下音乐，或设置导出选段。

## 工程模板

新工程使用 v2 格式。欢迎页和资源库只列出兼容的模板。旧版内置模板仍保留在仓库中，以下配图展示它们的视觉风格。

| 霓虹落日 | 星轨日蚀 | 水墨远山 |
| :---: | :---: | :---: |
| ![落日下的粉色频谱与水面倒影](docs/assets/neon-sunset.png) | ![环绕日蚀旋转的波形](docs/assets/orbital-eclipse.png) | ![远山与湖面上的频谱](docs/assets/ink-mountains.png) |

效果组合可参考[环形频谱与横条谱](docs/march-effects.md)和[弧形光轨舞台](docs/suite-effects.md)。在可编辑图中拖入[节点组](NodeGroups/README.md)，把图层接到图输出或先合成多层。常用编排可[保存为个人模板](docs/library.md)。在已打开的工程中套用模板会创建一条新时间线，保留当前音频、MIDI、标记和选段。请在属性中为导入的特效重新指定采样来源。

## 从横屏完整版制作竖屏短版

在 **素材库 → 时间线** 中右击完整版并选择 **复制时间轴**。打开 **画面 → 时间轴设置与选段**，将画布改为 1080 × 1920，入点设为 20 秒，出点设为 30 秒。双击素材库里的时间线文件可以切换版本。

| 动画模式 | 首帧的动画时间 | 用途 |
| --- | --- | --- |
| 原片截取 | 第 20 秒 | 保持基于全局时间的粒子和镜头运动 |
| 独立短版 | 第 0 秒 | 让使用全局时间的标题动画重新开始 |

两种模式都采样原时间线的第 20 至 30 秒，片段位置、转场和章节保持对齐。修改[共享特效图或子图](docs/timelines.md)会更新所有引用。为单个片段调整参数时，修改实例属性即可。

## 工程文件

| 文件 | 保存内容 |
| --- | --- |
| `.vmusic` | v2 工程清单、素材与文件引用、当前时间线标识 |
| `Assets/Timelines/*.vmtimeline` | 轨道和分组、片段、特效实例、转场、关键帧、标记、画布、选段和导出设置 |
| `Assets/Media/` | 复制进工程的图片、视频、音频、MIDI 与事件谱 |
| `Assets/Effects/*.vmgraph` | 生成图、处理图和转场图 |
| `Assets/Graphs/*.vmgraph` | 可复用的子图 |
| `Assets/Scripts/` | 共享的 C# 和 SkSL 源文件 |

本版只打开 v2 工程。旧版工程不会自动转换或覆盖。

音频默认链接到原文件。移交工程前，先选择 **素材 → 收集项目素材**，再复制整个工程目录。`backup/` 保存备份，`caches/` 可在关闭工程后重建。

先打开一份可编辑的特效图或子图，再在 **素材库** 中选中「脚本」目录，点击 **新建脚本**。右击脚本并选择 **添加到节点图** 即可创建实例。要在 [Rider 中编辑脚本](docs/script-projects.md)，先将它设为外部编辑器，再选择 **代码 → 在 IDE 中打开脚本工程**。

**脚本权限**　打开陌生工程时，选择 **安全模式打开**，先检查源码。脚本工作进程可使用当前用户的文件和网络权限。在本机记住的信任也涵盖日后从外部写入的修改，可通过 **代码 → 停止并撤销授权** 清除。

## 命令行

将 `VisualMusic.Desktop` 所在目录加入 `PATH` 后，可以打开工程、导出当前或指定时间轴，也可以测量预览性能。

```sh
VisualMusic.Desktop "Aurora/Aurora.vmusic"
VisualMusic.Desktop --export "Aurora/Aurora.vmusic" "full.mp4"
VisualMusic.Desktop --export "Aurora/Assets/Timelines/Portrait.vmtimeline" "portrait.mp4"
VisualMusic.Desktop --measure-preview "Aurora/Aurora.vmusic"
```

命令行导出拒绝覆盖已有文件。只有在审阅并信任工程脚本后，才可在导出命令末尾加上 `--trust-code`。性能采样完成后，预览窗口会自动关闭。

## 从源码运行

桌面版使用 Avalonia 和 SkiaSharp，面向 Apple 芯片 Mac 和 Windows x64。安装 Git LFS 和 [global.json](global.json) 指定的 .NET 10.0.4xx SDK。将 `ffmpeg`、`ffprobe` 和 `ffplay` 加入 `PATH`，或[指定媒体工具位置](docs/media.md)。首次还原需要访问 NuGet 或使用本地包缓存。

### 构建与启动

在仓库根目录运行以下命令。Git LFS 用于获取图标和 README 配图。

```sh
git lfs install --local
git lfs pull
dotnet restore VisualMusic.sln
dotnet build VisualMusic.sln -c Release --no-restore
dotnet run --project src/VisualMusic.Desktop -c Release --no-build
```

### 测试与打包

```sh
dotnet test VisualMusic.sln -c Release --no-build
```

也可以在 Rider 中打开 [VisualMusic.sln](VisualMusic.sln) 并启动 `VisualMusic.Desktop`，或使用 PowerShell 7 执行 `pwsh -NoProfile -File ./scripts/build.ps1` 构建并测试。

详见[模块与引用](docs/architecture.md)、[桌面应用打包](docs/publishing.md)和[各平台验收记录](docs/validation/README.md)。

个人工程放在 `LocalProjects/`，参考素材放在 `References/`，构建产物放在 `artifacts/`。请勿提交参考音乐、谱面、曲绘或本机路径。
