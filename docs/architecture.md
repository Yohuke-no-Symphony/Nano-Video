# 项目结构与引用方向

`VisualMusic.sln` 用 `src` 和 `Tests` 两个解决方案文件夹区分产品与测试。八个产品项目面向 .NET 10。`Desktop` 组装各模块，桌面与命令行共用工程读写、求值和导出代码。

| 项目 | 直接引用的产品项目 | 职责 |
| --- | --- | --- |
| Core | 无 | 工程、素材目录、场景、节点与端口模型，有理数帧率、帧上下文和绘图命令 |
| Application | Core | 工程保存、备份、另存和收集，素材归类与重定位，模板和节点组复用 |
| Media | Core | 音频解码、播放时钟、分析缓存，MIDI 速度图、拍号和事件查询 |
| Graph | Core | 节点目录、端口和连线校验、变量依赖、分支与循环求值。通过回调处理具体图层类型 |
| Scripting | Core | Roslyn 分析、补全和编译，独立 C# 工作进程及通信 |
| Rendering | Core | SkiaSharp 绘图命令、内置效果、图层合成与 SkSL |
| Export | Core | 按帧号有序写入 FFmpeg，选择编码器、处理音轨与章节、保护目标文件 |
| Desktop | 其余七个模块 | Avalonia 工作台、编辑器、播放与帧管线，图形界面和命令行导出入口 |

## 工程与工作台

`Program.Main` 默认启动 Avalonia。`App.CreateStudioWindow` 创建 `StudioHost`，根据参数打开指定工程或显示欢迎页。`StudioController` 连接七个[工作台面板](workbench.md)、菜单和撤销历史。用户布局与工程文件分开存放。

`ProjectDocument` 保存工程数据。`ProjectFile` 提供解析相对路径所需的工程位置。`AssetFolders` 用稳定标识组织「视觉」「脚本」「音频」下的多级目录，脚本资产独立于节点保存。

`ProjectDocument.Scripts` 中的 `ScriptAsset` 是源码和端口的权威副本。实例通过 `ScriptId` 引用它，同时保留用于求值和兼容旧版的快照。`ScriptAssets.Normalize` 会在读取旧工程时将内嵌脚本转成资产。`ScriptAssets.Update` 一次更新所有引用，节点保留各自的参数与位置。导入[节点组](../NodeGroups/README.md)会重建脚本、节点与目录映射，组内重复引用仍共享同一份源码。

`ScriptWorkspace` 根据已保存的工程生成[本地脚本工程](script-projects.md)。同步使用文件和源码两份摘要识别冲突，按文件原子替换，最后写同步记录。工作台从源码重新编译执行。

## 从节点到一帧画面

1. `FramePipeline.LoadAsync` 检查脚本授权和素材绑定，加载音频缓存、谱面与曲绘，为输出所需的代码节点准备工作进程和 SkSL 效果。
2. `FramePipeline.EvaluateAsync` 将当前帧、时长和节点求值回调交给 `FlowProgram<Action<SKCanvas>>`。图模块决定分支、循环和变量的求值顺序，桌面回调按需取得媒体数据、调用脚本或产生图层。编程实例见[无代码指南](visual-programming.md)。
3. 预览把同一套绘制逻辑交给窗口画布，`VideoExport.RunAsync` 在 CPU 离屏画布生成 BGRA 帧，交由 `FfmpegVideoWriter` 按顺序写入。运行 `--export` 时，`Program.Main` 直接通过 `ProjectStore.Open` 读取快照并调用该导出入口，无需启动桌面窗口。[导出说明](export.md)列出了并发条件和音轨处理方式。

## 验证范围

`VisualMusic.Architecture.Tests` 检查解决方案成员及项目文件直接声明的依赖，包含 Graph 禁止直接引入 Avalonia、SkiaSharp 和 Roslyn 的检查。它不展开 MSBuild 导入或传递包依赖。

各模块测试分别覆盖工程持久化、分轨分析、图求值、脚本和离屏绘制。`VisualMusic.Export.Tests` 包含实际生成并解码 MP4 的用例。`VisualMusic.Desktop.Ui.Tests` 通过 Avalonia Headless 加载工作台和控件。原生窗口管理、实际播放性能和系统 GPU 后端需要另行验证。构建和测试命令见 [README](../README.md)。
