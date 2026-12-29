<p align="center">
  <img src="src/NanoVideo.Desktop/Assets/AppIcon.png" width="112" alt="NanoVideo 指挥家图标" />
</p>

<h1 align="center">NanoVideo</h1>

<p align="center">适用于 macOS 和 Windows 的二维动效与视频合成软件</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#快速开始">快速开始</a> ·
  <a href="#工程模板">工程模板</a> ·
  <a href="#命令行">命令行</a> ·
  <a href="#从源码运行">从源码运行</a>
</p>

在画布上编辑文字、图片和路径，在时间线上编排动画。每条通用轨道都能放入文字、形状、图片、视频、音频、MIDI、特效和预合成。做片头和节目过场可以从空白工程开始。需要自定义效果或让音频驱动画面时，再打开节点图。

![NanoVideo 早期版本的工作台](docs/assets/screenshot.png)

## 功能

- **[二维动效与预合成](docs/motion.md)**　给文字、描边和蒙版添加关键帧。把一组图层作为预合成插入其他时间线，分别替换各实例的文案和图片。默认独立复制，也可以主动关联。

- **剪辑与转场**　裁剪、移动片段或调整速率，在切点使用 30 种内置转场。展开片段和轨道组，给位置、缩放、不透明度或特效参数添加关键帧。
- **音频与 MIDI**　[混合多条音频轨](docs/tracks.md)，独立选择驱动频谱和音符的采样来源。标记段落和章节，按 MIDI 的速度图与拍号定位小节。
- **可视化编程**　用生成图绘制图层，给片段或轨道组附加处理图，或编辑自己的[双输入转场](docs/visual-programming.md)。用 [C#](docs/scripting.md) 计算数值、[绘制二维图形](docs/drawing.md)，或用 [SkSL](docs/rendering.md) 编写光效。
- **多时间线**　横屏完整版和竖屏短版共享素材和特效图，各自保存轨道、画布、帧率、选段和导出设置。
- **工作台**　Studio 上方左侧是素材库，中间用标签切换预览、节点图和代码，右侧是属性。底部时间线默认占 38%。可调整[停靠面板](docs/workbench.md)，个人布局与工程分开保存。
- **视频导出**　将整条时间线或选段导出为 [MP4](docs/export.md)，支持 H.264、HEVC 和章节标记。

## 快速开始

1. 在欢迎页选择 **新建工程 → 空白工程**。可以在创建时选一首歌，也可以稍后把音频拖到时间线。
2. 从文件管理器把两张曲绘拖到 **素材库**，再把它们首尾相接地放到同一条通用轨道上。也可以直接把文件拖到时间线，导入和编排一次完成。
3. 将 **内置预设 → 基础剪辑 → 交叉溶解** 拖到两张图片的切点。选中转场，在属性中把 **转场时长** 设为 2 秒。两张各 5 秒的图片重叠 2 秒，画面共 8 秒。按 **空格键** 预览。
4. 需要持续显示的可视化效果时，在 **特效图** 下新建生成图，拖到上方轨道的起点。将这个特效片段延伸到歌曲末尾，就能跨过曲绘切点连续播放。
5. 按 **Cmd/Ctrl + S** 保存，选择 **文件 → 导出视频** 生成 MP4。

只拖到素材库的音频不会自动播放。预览和导出使用时间线上可听轨道的混音。转场只改变所在轨道的编排，音乐更长时会继续播放。可以拉长最后一张曲绘来覆盖余下音乐，或设置导出选段。

## 工程模板

8 个内置工程模板都使用 v2 格式。在欢迎页选择模板创建工程，或在模板库中把它添加到当前工程。

| 霓虹落日 | 星轨日蚀 | 水墨远山 |
| :---: | :---: | :---: |
| ![落日下的粉色频谱与水面倒影](docs/assets/neon-sunset.png) | ![环绕日蚀旋转的波形](docs/assets/orbital-eclipse.png) | ![远山与湖面上的频谱](docs/assets/ink-mountains.png) |

效果组合可参考[轨道分组](docs/note-groups.md)和[音符与频谱效果](docs/music-effects.md)。在可编辑图中拖入[节点组](NodeGroups/README.md)，把图层接到图输出或先合成多层。常用编排可[保存为个人模板](docs/library.md)。在已打开的工程中套用模板会创建一条新时间线，保留当前音频、MIDI、标记和选段。请在属性中为导入的特效重新指定采样来源。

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
| `.nvproj` | v4 工程清单、素材与文件引用、当前时间线标识 |
| `Assets/Timelines/*.nvtimeline` | 轨道和分组、片段、特效实例、转场、关键帧、标记、画布、选段和导出设置 |
| `Assets/Media/` | 复制进工程的图片、视频、音频、MIDI 与事件谱 |
| `Assets/Effects/*.nvgraph` | 生成图、处理图和转场图 |
| `Assets/Graphs/*.nvgraph` | 可复用的子图 |
| `Assets/Scripts/` | 共享的 C# 和 SkSL 源文件 |

本版可打开 v2 至 v4 工程，保存时写入 v4。打开旧工程时先在内存中转换，首次覆盖保存前将原文件备份到 `backup/v2-*/` 或 `backup/v3-*/`，媒体仍沿用原引用。旧客户端无法打开 v4 工程。

新用户导入媒体时默认复制，包括音频。也可选择链接到外部原件。移交含外链的工程前，先选择 **素材 → 收集项目素材**，再复制整个工程目录。`backup/` 保存备份，`caches/` 可在关闭工程后重建。

先打开一份可编辑的特效图或子图，再在 **素材库** 中选中「脚本」目录，点击 **新建脚本**。右击脚本并选择 **添加到节点图** 即可创建实例。要在 [Rider 中编辑脚本](docs/script-projects.md)，先将它设为外部编辑器，再选择 **代码 → 在 IDE 中打开脚本工程**。

**脚本权限**　打开陌生工程时，选择 **安全模式打开**，先检查源码。脚本工作进程可使用当前用户的文件和网络权限。在本机记住的信任也涵盖日后从外部写入的修改，可通过 **代码 → 停止并撤销授权** 清除。

## 命令行

将 `NanoVideo.Desktop` 所在目录加入 `PATH` 后，可以打开工程、导出当前或指定时间轴，也可以测量预览性能。

```sh
NanoVideo.Desktop "Aurora/Aurora.nvproj"
NanoVideo.Desktop --export "Aurora/Aurora.nvproj" "full.mp4"
NanoVideo.Desktop --export "Aurora/Assets/Timelines/Portrait.nvtimeline" "portrait.mp4"
NanoVideo.Desktop --measure-preview "Aurora/Aurora.nvproj"
```

命令行导出拒绝覆盖已有文件。只有在审阅并信任工程脚本后，才可在导出命令末尾加上 `--trust-code`。性能采样完成后，预览窗口会自动关闭。

## 从源码运行

桌面版使用 Avalonia 和 SkiaSharp。在本机准备 Git 和原生架构的 PowerShell 7.2+。Apple 芯片 Mac 需要 macOS 14+、Homebrew 和 Xcode Command Line Tools。Windows x64 需要 Scoop 和 WinGet。安装脚本负责准备 Git LFS、[global.json](global.json) 指定的 .NET SDK、编译工具和锁定版本的 FFmpeg SDK。首次安装和还原 NuGet 需要网络或本机缓存。

预览解码、导出解码和 H.264 / HEVC 编码可分别选择自动、CPU 或 GPU。自动模式允许在启动阶段回退到软件处理。强制 GPU 时，硬件不可用会明确报错。[音频播放](docs/media.md)使用 CoreAudio 或 WASAPI。发布包自带用于准备音轨的 `ffmpeg` 和探测媒体的 `ffprobe`。

### 构建与启动

在仓库根目录运行以下命令。Git LFS 用于获取图标和 README 配图。

```sh
pwsh -NoProfile -File ./install-dependency.ps1
git lfs install --local
git lfs pull
pwsh -NoProfile -File ./build-native.ps1 -Configuration Release
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Release --no-restore
dotnet run --project src/NanoVideo.Desktop -c Release --no-build
```

### 测试与打包

```sh
dotnet test NanoVideo.sln -c Release --no-build
```

使用 Rider 打开 [NanoVideo.sln](NanoVideo.sln) 时，先编译相同配置的原生库。执行 `pwsh -NoProfile -File ./scripts/build.ps1` 可一次构建原生库、托管项目并运行测试。执行 `pwsh -NoProfile -File ./scripts/publish.ps1` 可生成本机便携 ZIP。检出正式发布标签后，执行 `pwsh -NoProfile -File ./release.ps1` 还会生成本机 DMG 或 Windows 安装器。

NanoVideo 采用 [GPLv3](LICENSE)。AegiNext 代码来源及运行时依赖见[第三方声明](THIRD-PARTY-NOTICES.md)。

详见[模块与引用](docs/architecture.md)、[桌面应用打包](docs/publishing.md)和[各平台验收记录](docs/validation/README.md)。

个人工程放在 `LocalProjects/`，参考素材放在 `References/`，构建产物放在 `artifacts/`。请勿提交参考音乐、谱面、曲绘或本机路径。
