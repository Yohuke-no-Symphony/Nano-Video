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

在画布上编辑文字、图片和路径，在时间线上编排动画。每条通用轨道都能放入文字、形状、图片、视频、音频、MIDI、特效和预合成。做片头和节目过场可以从空白工程开始，也可以直接替换[内置模板](#工程模板)里的镜头。需要自定义效果或让音频驱动画面时，再打开节点图。

**试做一个片头**　在新建工程窗口选择[《夜航》](templates/NightVoyage/README.zh-CN.md)。改一次标题，比较横屏、竖屏和另一部作品，再打开[创作指南](docs/creator-workflow.zh-CN.md)尝试素材选段、音乐驱动和可复用的效果。

[![《夜航》首帧，灯塔前的帆船掠过月光](templates/NightVoyage/Assets/封面.png)](templates/NightVoyage/README.zh-CN.md)

## 功能

- **[2D 骨骼动画](docs/rig-animation.zh-CN.md)**　在项目面板创建 2D 角色，双击打开可停靠的骨骼编辑器。编辑网格、权重和双骨 IK，在多个镜头间复用姿势与动作。
- **[字词时序](docs/materials-and-styles.zh-CN.md#单独设置字词时序)**　选中文字，分别设置各组起止时间与动画。正文和沿文字轮廓发射的粒子会一起运动。
- **[编辑器窗口](docs/editor-windows.zh-CN.md)**　用工程 C# 与 AXAML 编写工具窗口和自定义检查器。授权工程后可从源码编译完整 Avalonia 控件，或直接加载工程内的托管 DLL。
- **[二维动效与预合成](docs/motion.zh-CN.md)**　给文字、描边和蒙版添加关键帧。把选区提取为预合成，公开需要替换的参数。各实例可分别改值、调整动画和添加驱动。需要继承源合成的结构修改时，可以创建变体。普通粘贴会创建独立副本，关联粘贴会共享设计。
- **剪辑与转场**　用独立的素材预览标记入出点，保存命名选段，插入或覆盖镜头。裁剪、移动片段或调整速率，在切点使用 30 种内置转场。展开片段和轨道组，给位置、缩放、不透明度或特效参数添加关键帧。
- **音频与 MIDI**　[混合多条音频轨](docs/tracks.zh-CN.md)，独立选择驱动频谱和音符的采样来源。标记段落和章节，按 MIDI 的速度图与拍号定位小节。
- **[片段与组件](docs/components.zh-CN.md)**　从空片段开始或替换已有内容，组合逐字动画、图层运动、材质和粒子。将内置 VFX 图拖到标题或空轨道上，再在检查器中调整实例。
- **可视化编程**　用生成图绘制图层，给片段或轨道组附加处理图，或编辑自己的[双输入转场](docs/visual-programming.zh-CN.md)。用 [C#](docs/scripting.zh-CN.md) 计算数值、[绘制二维图形](docs/drawing.zh-CN.md)，或用 [HLSL](docs/hlsl.zh-CN.md) 编写多 Pass 材质。脚本组件可挂到片段、轨道或组，工程编辑工具支持预览后整批应用。
- **多时间线**　横屏完整版和竖屏短版共享素材和特效图，各自保存轨道、画布、帧率和选段。
- **[材质和文字样式](docs/materials-and-styles.zh-CN.md)**　多个镜头可共用外观，单个片段可单独覆盖。默认按轨道顺序合成，也可以显式指定渲染队列。
- **[检查器预览](docs/inspector-previews.zh-CN.md)**　单击资产进行试播，拖入骨骼切换预览角色。脚本和原生扩展均可自定义绘制和交互。
- **[组件检查器](docs/inspector-api.zh-CN.md)**　用「添加组件」按分类搜索，也可将组件脚本拖到可编辑图层。各卡片可单独展开。点击图片、视频或材质引用旁的选择按钮即可查找、预览和更换工程资源。
- **工作台**　左侧为项目文件，中间显示合成预览、素材预览、节点图或代码，右侧检查器跟随选择。可另开检查器并固定对象。底部时间线默认占 38%。[停靠面板](docs/workbench.zh-CN.md)的布局在本机保存。
- **视频导出**　为[本次导出](docs/export.zh-CN.md)设置画幅、帧率和编码，支持 MP4、MKV、WebM 及带透明通道的 ProRes 4444 / 4444 XQ MOV。
- **可复用效果**　从现有图层提取效果并自动关联，也可以从零创建。为不同作品保留局部覆盖，用[资产包](docs/asset-packages.zh-CN.md)把定义和依赖移到另一工程。
- **本机自动化**　从[已注册的 MCP 客户端](docs/mcp.zh-CN.md)读取工作台内容、预检一组修改、撤销或重做，按原尺寸渲染单帧和视频。

## 快速开始

1. 在欢迎页选择 **新建工程 → 空白工程**，设置工程名称、目录、画布尺寸和帧率。
2. 从文件管理器把两张图片拖到 **项目** 面板，再把它们首尾相接地放到同一条通用轨道上。也可以直接把文件拖到时间线，导入和编排一次完成。
3. 将 **内置预设 → 基础剪辑 → 交叉溶解** 拖到两张图片的切点。选中转场，在属性中把 **转场时长** 设为 2 秒。两张各 5 秒的图片重叠 2 秒，画面共 8 秒。按 **空格键** 预览。
4. 要让一层效果持续覆盖两个镜头，在项目面板选择 **创建 → 节点图 → 新建生成图**，把图拖到上方轨道的起点，将特效片段延伸到第 8 秒。
5. 按 **Cmd/Ctrl + S** 保存，选择 **文件 → 导出视频**，确认画面和编码参数后开始导出。

整段画面可以直接预览并导出。需要声音时，把音频拖到时间线轨道上。仅导入项目面板的音频不会播放。预览和导出混合可听片段的声音，音频驱动的特效可另行指定采样来源。

### 预览和检查画面

在时间刻度行按下并拖动可以定位。单击轨道空白处清除选择，从空白处拖动可框选。两种选择操作都保留播放头位置。首次播放为全清，预览面板标题栏的画质菜单可选全清、1/2、1/4 或自动。选择会同步到其他窗口，重启后沿用。手动档位作用于整幅画面，包括文字、线条和粒子。暂停、松手和逐帧时保持所选分辨率，恢复准确的素材帧和特效细节。自动档随负载调整，停住后恢复全清。导出按本次输出设置渲染。

单击同一标题栏的 **fps** 按钮可跟随时间轴，或将播放上限设为 15、24、25、30、50、60 fps。以 30 fps 预览 60 fps 时间线时，每两帧显示一帧，画质和音频速度不变。暂停后仍可查看每一帧，导出时仍可使用原帧率。帧率与画质独立记忆，跨工程和重启后保留。

在预览底栏点击喇叭静音，拖动滑杆调整监听音量。导出音量保持不变。要在播放头位置添加文字或形状，请使用创作布局左下方的「工具栏」，也可以从 **视图 → 工具栏** 打开。

在项目面板单击文件，检查器会跟随选择。需要对照两个对象时可以固定检查器。把图片或视频拖到兼容的贴图槽即可建立引用。在「主内容」的「来源」选择窗中，点「内置」下的「文字」即可输入正文。把文字样式拖到检查器或时间线上的文字片段都会建立关联。字体文件先拖入「项目」，再通过「工程字体」字段引用。

在欢迎页或工作台打开 **偏好设置 → MCP**，注册需要的本机客户端。持有凭据的客户端可以操作同一配置下打开的工程。使用前请查看[注册与权限](docs/mcp.zh-CN.md)和[工具示例与恢复步骤](docs/mcp-tools.zh-CN.md)。

## 工程模板

在 **新建工程** 中展开 **视频特效**，选择[电影遮幅片头、飘雪片头、彩带推幕过场或竖屏快切过场](templates/README.zh-CN.md)。导入视频，选中「镜头 A」等示例片段，在「主内容 → 来源」中替换画面。动画曲线和转场会保留。

| 电影遮幅片头 | 飘雪片头 | 彩带推幕过场 | 竖屏快切过场 |
| :---: | :---: | :---: | :---: |
| ![电影遮幅片头](docs/assets/cinematic-opener.png) | ![飘雪片头](docs/assets/snowfall-opener.png) | ![彩带推幕过场](docs/assets/ribbon-transition.png) | ![竖屏快切过场](docs/assets/vertical-cuts.png) |

《夜航》包含可编辑图层和自制测试音频，也可启用编程版。展开默认收起的 **音乐可视化** 分类，可选另外 8 套模板。

<details>
<summary>查看音乐可视化示例</summary>

| 霓虹落日 | 星轨日蚀 | 水墨远山 |
| :---: | :---: | :---: |
| ![落日下的粉色频谱与水面倒影](docs/assets/neon-sunset.png) | ![环绕日蚀旋转的波形](docs/assets/orbital-eclipse.png) | ![远山与湖面上的频谱](docs/assets/ink-mountains.png) |

</details>

效果组合可参考[轨道分组](docs/note-groups.zh-CN.md)和[音符与频谱效果](docs/music-effects.zh-CN.md)。在可编辑图中拖入[节点组](node-groups/README.zh-CN.md)，把图层接到图输出或先合成多层。常用编排可[保存为个人模板或安装到自定义分类](docs/library.zh-CN.md)。在已打开的工程中套用模板会独立复制模板保存时选中的时间线，保留模板自身的片段、标记、选段和采样绑定。

## 从横屏完整版制作竖屏短版

要做独立编排，请在项目面板右击完整版并复制时间轴。若希望继续接收原版更新，选择 **创建变体**。选择 **画面 → 时间轴设置与选段**，在属性检查器中将画布改为 1080 × 1920，入点设为 20 秒，出点设为 30 秒。双击项目里的时间线文件可以切换版本。

| 动画模式 | 首帧的动画时间 | 用途 |
| --- | --- | --- |
| 原片截取 | 第 20 秒 | 保持基于全局时间的粒子和镜头运动 |
| 独立短版 | 第 0 秒 | 让使用全局时间的标题动画重新开始 |

两种模式都采样原时间线的第 20 至 30 秒，片段位置、转场和章节保持对齐。修改[共享特效图或子图](docs/timelines.zh-CN.md)会更新所有引用。为单个片段调整参数时，修改实例属性即可。

## 工程文件

每个工程以 `Assets/` 作为唯一资源根目录。子目录可以按作品、场景或团队习惯组织，视频、标题样式和着色器可以放在一起。用名称、扩展名或 `t:Timeline`、`t:Shader`、`t:Material`、`t:TextStyle` 搜索。文件列表保留名称、类型和需要处理的异常。选中后可看详情和引用。

| 文件 | 保存内容 |
| --- | --- |
| `.nvproj` | v1 工程清单、资源引用、命名选段和当前时间线标识 |
| `.nvtimeline` | 可独立打开的合成，含画布、图层、动画、音乐控制器、帧率和选段 |
| `.nvgraph` | 生成图、处理图、双输入转场等。端口和节点兼容的图可以直接嵌套 |
| `.nvasset` | 带类型的 DataAsset，例如可编辑事件谱或共享配置 |
| `.cs` | C# 节点、组件、编辑工具与共享类 |
| `.asmdef`、`.asmref` | 脚本程序集定义与目录归属 |
| `.hlsl`、`.hlsli` | 着色器入口和共用代码 |
| `.nvmat` | 材质、着色器引用、处理步骤、参数和贴图 |
| `.nvstyle` | 可选的共享文字样式，支持片段和选区的局部覆盖 |
| `.ttf`、`.otf`、`.ttc`、`.otc` | 通过资源标识和字面索引引用的字体或字体集合 |
| `.nvpackage` | 在工程之间传递的资产包，可携带所选文件、目录、依赖和变体关系 |
| `.meta` | 文件或目录的稳定标识、类型及适用的导入设置 |
| `.sln`、`.csproj` | 在工程清单旁维护的 IDE 解决方案和项目文件 |

优先在项目面板中移动或复制资源。在外部移动文件或目录时，连同对应的 `.meta` 一起移动。版本控制也要包含它们。当前读写格式为 v1。首次使用新版功能前建议保留独立备份。旧程序无法执行新式效果定义，另存时可能丢弃新字段。回退请使用升级前的副本。

工程外的媒体（含音频）会复制进 `Assets/`。已在该目录中的文件原位登记。交付时请复制整个工程目录。`backup/` 用于备份。`Caches/` 存放导入产物、媒体分析、IDE 同步数据和编译程序集，建议从版本控制中排除。关闭工程后可以删除该目录，下次打开时按需重建。自定义导入器需要脚本编译成功并获授权才能重新生成产物。`versions/` 保存变体及输出依赖，交付时一起保留。通过 **文件 → 输出版本** 管理已保留的内容。

打开或刷新工程时，工作台会检查所有资产的缓存，包括文件夹、时间线、节点图、脚本、字体和数据文件。右键选择资产或文件夹，点击**重新导入**即可重建所选内容。重新导入生成的子资产时会运行父资产的导入器。**素材 → 全部重新导入**还会重新生成 IDE 引用并编译工程脚本。

在任何目录都可以创建脚本。右击脚本将它添加到节点图，或把支持的组件拖到目标对象。双击源码默认在[外部编辑器](docs/script-projects.zh-CN.md)中打开，也可通过打开方式使用内置编辑器。

本机偏好、共享默认值和自定义 C# 页面见[设置页和工程默认值](docs/settings.zh-CN.md)。获授权的编辑器工具可在桌面主进程中运行。

**脚本权限**　打开陌生工程时，选择 **安全模式打开**，先检查源码。脚本工作进程可使用当前用户的文件和网络权限。完整 Avalonia 工具在桌面主进程中运行。在本机记住的信任也涵盖日后从外部写入的修改，可通过 **代码 → 停止并撤销授权** 清除。

在项目面板选中图片、音频、视频或 MIDI，可在检查器调整[导入设置](docs/media.zh-CN.md#媒体导入设置)。展开 MIDI 即可找到只读事件谱。要改变生成结果，请调整父资产并重新导入。要手工编排音符，请先提取为独立的 `.nvasset`。普通 JSON 仍按文本资产读取。扩展示例见[数据资产、自定义导入器与菜单](docs/asset-scripts.zh-CN.md)，实现与验证见[开发者指南](docs/development.zh-CN.md#资产导入与脚本构建)。

## 命令行

将 `nano-video` 所在目录加入 `PATH` 后，可以打开工程、导出当前或指定时间轴，也可以测量预览性能。

```sh
nano-video "Aurora/Aurora.nvproj"
nano-video --export "Aurora/Aurora.nvproj" "full.mp4"
nano-video --export "Aurora/Assets/Portrait.nvtimeline" "portrait.mp4"
nano-video --export "Aurora/Assets/Portrait.nvtimeline" "approved.mp4" --version "$VERSION_ID"
nano-video --script-project "Aurora/Aurora.nvproj"
nano-video --measure-preview "Aurora/Aurora.nvproj"
nano-video --measure-preview "Aurora/Aurora.nvproj" --simplified
```

命令行导出拒绝覆盖已有文件。当前合成或其依赖有更新冲突时，先处理冲突，或在「输出版本」复制完整的版本 ID 并用 `--version` 指定。缺少对应的依赖内容时导出会停止。脚本授权独立于版本，只有在读过并信任相关版本的脚本后才添加 `--trust-code`。性能采样完成后，预览窗口会自动关闭。可加 `--simplified` 评测播放和拖动时的简化粒子绘制。首帧、暂停和导出仍保留完整细节。

## 从源码运行

引擎提供数据类型、生命周期和编译、渲染基础设施。预编译的内置模块随引擎发布并自动注册，无需授权工程脚本。详见[开发者指南](docs/development.zh-CN.md)。

桌面版使用 Avalonia 和 SkiaSharp。在本机准备 Git 和原生架构的 PowerShell 7.2+。Apple 芯片 Mac 需要 macOS 14+、Homebrew 和 Xcode Command Line Tools。Windows x64 需要 Scoop 和 WinGet。安装脚本负责准备 Git LFS、[global.json](global.json) 指定的 .NET SDK、编译工具和锁定版本的 FFmpeg SDK。首次安装和还原 NuGet 需要网络或本机缓存。

预览解码、导出解码和 H.264 / HEVC 编码可分别选择自动、CPU 或 GPU。自动模式允许在启动阶段回退到软件处理。强制 GPU 时，硬件不可用会明确报错。[音频播放](docs/media.zh-CN.md)使用 CoreAudio 或 WASAPI。发布包自带用于准备音轨的 `ffmpeg` 和探测媒体的 `ffprobe`。

### 构建与启动

在仓库根目录运行以下命令。Git LFS 用于获取图标、案例图层和 README 配图。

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

NanoVideo 采用 [GPLv3](LICENSE)。AegiNext 代码来源及运行时依赖见[第三方声明](THIRD-PARTY-NOTICES.zh-CN.md)。

详见[开发者指南](docs/development.zh-CN.md)、[模块与引用](docs/architecture.zh-CN.md)、[桌面应用打包](docs/publishing.zh-CN.md)和[各平台验收记录](docs/validation/README.zh-CN.md)。

个人工程放在 `LocalProjects/`，参考素材放在 `References/`，构建产物放在 `artifacts/`。请勿提交参考音乐、谱面、曲绘或本机路径。
