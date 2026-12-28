# 项目结构与引用方向

`VisualMusic.sln` 用 `src` 和 `Tests` 两个解决方案文件夹区分产品与测试。九个产品项目面向 .NET 10。`Desktop` 组装各模块，桌面与命令行共用工程读写、求值和导出代码。

| 项目 | 直接引用的产品项目 | 职责 |
| --- | --- | --- |
| Core | 无 | 工程、素材目录、轨道、片段、标记、动画曲线、节点与端口模型，有理数帧率、帧上下文和绘图命令 |
| Timeline | Core | 剪辑、分组和转场命令，按时间计算活动片段、采样位置、变换、章节及完整时长 |
| Application | Core | 工程保存、备份、另存和收集，素材归类与重定位，模板和节点组复用 |
| Media | Core | 音视频解码、立体声混音、播放时钟、分析缓存，MIDI 速度图、拍号和事件查询 |
| Graph | Core | 节点目录、特效图编译、转场预设、端口和连线校验、变量依赖、分支与循环求值。通过回调处理具体图层类型 |
| Scripting | Core | Roslyn 分析、补全和编译，独立 C# 工作进程及通信 |
| Rendering | Core | SkiaSharp 绘图命令、内置效果、图层合成与 SkSL |
| Export | Core | 按帧号有序写入 FFmpeg，选择编码器、处理音轨与章节、保护目标文件 |
| Desktop | 其余八个模块 | Avalonia 工作台、编辑器、播放与帧管线，图形界面和命令行导出入口 |

## 工程与工作台

`Program.Main` 默认启动 Avalonia。`App.CreateStudioWindow` 创建 `StudioHost`，根据参数打开指定工程或显示欢迎页。`StudioController` 连接[工作台面板](workbench.md)、菜单和撤销历史。Studio 默认布局上方左侧为素材库与模板库，中间为预览、节点图和代码标签，右侧为属性面板。底部时间线占 38%。用户布局与工程文件分开存放。

`ProjectDocument.Sequence` 是当前时间线的工作副本。`TimelineFiles.Capture` 把轨道、片段、特效实例、转场和标记组成的 `TimelineSequence` 连同画布、帧率、主音频素材标识、选段和导出设置写回 `TimelineDocument`。`Select` 先保存当前状态，再由 `Activate` 载入目标时间线。复制时 `SequenceCopy.Duplicate` 为副本重建内部标识和绑定，保留对工程素材和图文件的引用。

`ProjectStore.Persist` 分别写入 `.vmtimeline`、`.vmgraph` 和脚本，再由 `ProjectManifest.Capture` 生成 v2 的 `.vmusic` 清单。清单记录素材、目录、文件引用和当前时间线标识。备份保留可恢复的工程快照。打开和恢复会检查格式版本。[模板列表](library.md)过滤旧版本。节点组使用独立的 `NodeGraph` 格式。

`ProjectFile` 提供工程位置。`AssetFolders` 组织时间线、媒体、特效图、子图、脚本五个根目录与子目录，`AssetDisk` 负责工程内文件落盘和刷新。`TimelineFiles` 和 `ScriptFiles` 根据上次读取的文件摘要检测外部冲突。文件引用和两种动画时间模式见[时间线与特效图](timelines.md)。

`Assets/Scripts/` 中的 `.cs` 和 `.sksl` 是脚本源文件。`ScriptAssets.Normalize` 将节点携带的源码整理为工程脚本，节点按 `ScriptId` 共享脚本，保留各实例的参数与位置。`ScriptFiles.SaveEdits` 写入新增脚本和当前编辑的文件。工作台通过资产扫描发现外部更改，只有脚本变动时用 `ScriptFiles.Refresh` 读取源码并在后台编译。切回窗口时也会核对源码。`ScriptWorkspace.UpdateProject` 只维护[本地脚本工程](script-projects.md)的文件清单和程序集引用。节点组导入会映射脚本、子图、节点与目录标识。

## 从时间线到一帧画面

1. `FramePipeline.LoadAsync` 检查脚本授权和素材绑定。`ProjectReferences` 汇总当前时间线的实例与媒体引用。`EffectProgramCache.Resolve` 按图和子图依赖复用程序，`EffectGraphs.Compile` 处理图输入和唯一的图层输出，展开子图。工程图与只读转场预设走同一条求值路径。桌面端加载所需图像、视频、音频缓存、谱面、脚本工作进程和 SkSL，并为可听片段创建 [AudioMix](tracks.md)。
2. 播放器使用完整时间线上的绝对位置。桌面端减去选段入点后计算预览帧号。`FramePipeline.EvaluateAsync` 通过 `VideoRange.Map` 把选段帧号映射为动画时间和源时间。`TimelineEngine.At` 以源时间查找活动片段、转场和章节。构造给脚本的 [FrameContext](scripting.md) 时再补充片段时间、采样位置、画布和绑定的画面焦点。
3. 画面来源可以是图片、视频或生成图。依次应用片段基础变换、片段处理图、同轨双画面转场、轨道变换与效果，再递归合成各组。组变换与处理图作用于整组结果。`FlowProgram<Action<SKCanvas>>` 决定图中分支、循环和变量的求值顺序，由桌面回调读取媒体、执行脚本或产生图层。详见[图与转场](visual-programming.md)和[合成顺序](rendering.md)。
4. 预览将绘制逻辑交给窗口画布。`VideoExport.RunAsync` 在 CPU 离屏画布生成 BGRA 帧，按选段截取混音和具名章节，交给 `FfmpegVideoWriter` 有序写入。命令行 `--export` 通过 `ProjectStore.Open` 读取快照，调用同一入口，无需启动桌面窗口。

## 验证范围

`VisualMusic.Architecture.Tests` 核对解决方案成员和项目文件直接声明的依赖。Core 与 Timeline 不应声明外部依赖，Graph 不得直接引入 Avalonia、SkiaSharp 和 Roslyn。它不展开 MSBuild 导入或传递包依赖。

各模块测试分别覆盖工程持久化、剪辑和转场边界、混音与分轨分析、图求值、脚本和离屏绘制。`VisualMusic.Export.Tests` 包含实际生成并解码 MP4 的用例。`VisualMusic.Desktop.Ui.Tests` 通过 Avalonia Headless 加载工作台和控件。原生窗口管理、实际播放性能和系统 GPU 后端需要另行验证。构建和测试命令见 [README](../README.md)。
