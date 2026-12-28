<p align="center">
  <img src="src/VisualMusic.Desktop/Assets/AppIcon.png" width="112" alt="Visual Music 指挥家图标" />
</p>

<h1 align="center">Visual Music</h1>

<p align="center">在 macOS 和 Windows 上用节点制作音乐可视化视频</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#快速开始">快速开始</a> ·
  <a href="#工程模板">工程模板</a> ·
  <a href="#命令行">命令行</a> ·
  <a href="#从源码运行">从源码运行</a>
</p>

Visual Music 将音频、MIDI 和曲绘合成视频。选一套模板，导入一首歌就能看到画面。打开节点图，可以让频谱随音量弯曲，让每个音符点亮一段光轨，也可以跟着乐曲的段落切换场景和镜头。

![Visual Music 工作台中的「极光雪岭」模板、节点图与音频时间线](docs/assets/screenshot.png)

## 功能

- **音频与 MIDI**　单独试听和分析分轨，在时间线上对齐各声部，按 [MIDI 的速度图和拍号](docs/tracks.md)定位小节与节拍。
- **可视化编程**　把波形、频谱和音符接到图层，用[分支和循环](docs/visual-programming.md)切换画面、重复绘制图形，无需编写代码。
- **多时间轴**　在同一工程里制作横屏完整版和竖屏短版。各版独立设置构图、帧率和选段，通过子图共享效果。
- **工作台**　拖动[停靠面板](docs/workbench.md)，为创作、编程或预览安排布局。个人布局与工程分开保存。
- **自定义节点**　用 [C#](docs/scripting.md) 计算数值、[绘制二维图形](docs/drawing.md)，或用 [SkSL](docs/rendering.md) 编写光效。
- **视频导出**　将整曲或选段导出为 [MP4](docs/export.md)，支持 H.264、HEVC 和章节标记。

## 快速开始

1. 在欢迎页点击 **新建工程**，选择上图中的 **极光雪岭** 模板。
2. 为 **主音轨** 选择一个音频文件，填好工程名称，点击 **创建工程**。按 **空格键** 预览。
3. 在节点图里找到 **响度 → 弧高**，把 **输出终点** 从 `95` 改成 `60`，按 **Enter** 确认。再播放音量大的段落，频谱的弧度会变小。
4. 按 **Cmd/Ctrl + S** 保存，选择 **文件 → 导出视频** 生成 MP4。

成片只使用主音轨的声音。例如，可以用鼓组分轨控制粒子，保留原曲的完整混音。要更换成片音轨，在 **素材库** 中右击音频，选择 **设为主音轨**。

## 工程模板

[8 套内置模板](Templates/README.md)中有 6 套只需一条音频，初始画布均为 1920 × 1080、60 fps。可以在新建的工程里试试下面的改动。

| 霓虹落日 | 星轨日蚀 | 水墨远山 |
| :---: | :---: | :---: |
| ![落日下的粉色频谱与水面倒影](docs/assets/neon-sunset.png) | ![环绕日蚀旋转的波形](docs/assets/orbital-eclipse.png) | ![远山与湖面上的频谱](docs/assets/ink-mountains.png) |
| 把倒影的垂直缩放从 `-0.134` 改为 `-0.2`，拉长水面倒影。 | 把环绕复制从 24 份改为 12 份，角度间隔从 15° 改为 30°。 | 把不透明度下限从 `0.33` 调低，让安静段的频谱更淡。 |

有乐谱和曲绘时，可试试[环形频谱与横条谱](docs/march-effects.md)或[弧形光轨舞台](docs/suite-effects.md)。只想添加一种效果时，将[独立节点组](NodeGroups/README.md)拖进已有的节点图，把图层接到「图层合成」或「画面输出」。常用组合可以[保存为个人模板或节点组](docs/library.md)。

## 从横屏完整版制作竖屏短版

在时间线面板点击 **复制当前时间轴**，再点击齿轮打开 **时间轴设置与选段**。将画布改为 1080 × 1920，入点设为 20 秒，出点设为 30 秒。两种模式使用同一段 10 秒的音频。

| 动画模式 | 首帧的动画时间 | 适用场景 |
| --- | --- | --- |
| 原片截取 | 第 20 秒 | 保持完整版的镜头位置和粒子运动。 |
| 独立短版 | 第 0 秒 | 让片头标题或转场从头播放。 |

修改[共享子图](docs/timelines.md)会同步更新引用它的所有时间轴。把位置和缩放设为子图输入，就能分别调整横屏和竖屏的构图。

## 工程文件

| 文件 | 保存内容 |
| --- | --- |
| `.vmusic` | 工程清单、素材引用和当前时间轴 |
| `Assets/Timelines/*.vmtimeline` | 单条视频的轨道、主图、场景、画布、选段和导出设置 |
| `Assets/Graphs/*.vmgraph` | 可复用的子图 |
| `Assets/Scripts/` | 共享的 C# 和 SkSL 源文件 |

音频默认链接到原文件。移交工程前，先选择 **素材 → 收集项目素材**，再复制整个工程目录。`backup/` 保存备份，`caches/` 可在关闭工程后重建。

在 **素材库** 中选中「脚本」目录，点击 **新建脚本**。右击脚本并选择 **添加到节点图** 即可创建实例。要在 [Rider 中编辑脚本](docs/script-projects.md)，先将它设为外部编辑器，再选择 **代码 → 在 IDE 中打开脚本工程**。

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
