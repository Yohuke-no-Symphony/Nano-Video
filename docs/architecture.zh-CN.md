# 项目结构与引用方向

[English](architecture.md) · 简体中文

`NanoVideo.sln` 用 `src` 和 `Tests` 两个解决方案文件夹区分产品与测试。二十个产品项目面向 .NET 10。`Pipeline` 组装各宿主共用的运行模块，桌面与命令行共用工程读写、求值和导出代码。

| 项目 | 直接引用的产品项目 | 职责 |
| --- | --- | --- |
| Localization | 无 | 共享语言包、按 ID 查找文案和格式化消息 |
| Core | Localization | 工程、素材目录、轨道、片段、标记、动画曲线、节点与端口模型，有理数帧率、帧上下文和绘图命令 |
| Compiler | 无 | 在显式程序集引用和系统库上构建 Roslyn 编译，输出程序集、诊断及可移植 PDB |
| Builtins | Core | 内置组件、图挂载规则、音乐节点描述、转场和 VFX 预设、粒子模拟 |
| Effects | Builtins、Rendering、Media | 内置图层绘制、谱面采样、音符布局、粒子和 VFX 绘制 |
| Templates | Application | 内置及个人模板、节点组目录、时间线模板实例化、《夜航》工程生成 |
| Timeline | Core、Builtins | 剪辑、同步插入和转场，活动片段、采样位置、变换、动画与属性驱动求值 |
| Application | Core、Builtins | 资源数据库、工程读写、合成实例、变体合并、依赖版本、资产包和资源复制 |
| Media.Interop | Localization | 原生音视频接口、句柄和错误转换 |
| Media | Core、Media.Interop | 音视频解码、立体声混音、播放时钟、分析缓存，MIDI 速度图、拍号和事件查询 |
| Graph | Core、Builtins | 节点目录、特效图编译、端口和连线校验、变量依赖、分支与循环求值。通过回调处理具体图层类型 |
| Scripting | Core、Builtins、Compiler | Roslyn 分析、补全和编译，独立 C# 工作进程及通信 |
| Rendering | Core | SkiaSharp 绘图命令、HarfBuzz 文字排版、图层合成与 HLSL 材质 |
| Export | Core、Media.Interop | 导出客户端、进程协议、帧排序、音轨与章节、原生编码封装及目标文件保护 |
| Pipeline | Core、Application、Timeline、Graph、Rendering、Media、Scripting、Effects | 按帧调度音乐信号、组件、图层和预合成，验证编辑工具结果并冻结导出依赖 |
| Export.Worker | Core、Application、Media、Pipeline、Export、Rendering | 在独立进程中渲染和编码 |
| Mcp.Protocol | 无 | 本机管道消息、桌面窗口及能力描述、客户端和服务设置协议 |
| Mcp | Mcp.Protocol | 独立的本机 MCP 服务，负责 Streamable HTTP、认证、实例路由与注册管理 |
| EditorMarkup | 无 | 嵌入 Desktop 的引用程序集，供 IDE 分析工程 AXAML。控件和属性声明须与 [EditorTemplate](../src/NanoVideo.Desktop/Editors/EditorTemplate.cs) 保持一致 |
| Desktop | Core、Application、Timeline、Graph、Rendering、Media、Pipeline、Export、Scripting、Mcp.Protocol、Templates | Avalonia 工作台、脚本授权、播放、工程会话、桌面自动化及命令行入口。构建时另生成 Export.Worker 和 Mcp，均为独立进程 |

## 底层与预编译模块

`Core`、`Compiler`、`Rendering` 分别提供数据与调度、编译服务和绘制与帧生命周期。独立的媒体编解码和输出服务也不引用随包效果。内置功能由上表中的上层项目实现，启动时由 [EngineModules](../src/NanoVideo.Pipeline/EngineModules.cs) 组装。模板和节点组由桌面端的 `LibraryCatalog` 按需读取。预设保留稳定 ID，工程内同 ID 的定义优先。冻结输出时把实际用到的 VFX 和转场图写入快照。

扩展步骤见[开发者指南](development.zh-CN.md)，跨工程依赖及变体基线见[资产包](asset-packages.zh-CN.md)。所有媒体先导入 `Assets/`。工程内共享引用、时间线关联副本和变体仍可用。

### 角色、文字与编辑器的职责

`Core` 保存角色、姿势、动作、分层状态机和文字时序。动作与状态机共用 `DataAssetDocument` 封装。`Builtins` 按请求时间采样各层并求解[角色绑定](rig-animation.zh-CN.md)，`Pipeline` 解析各实例的依赖，并将变形后的三角形交给 `Rendering` 绘制。正文和 VFX 在排版后共用[字形时序与变换](materials-and-styles.zh-CN.md#单独设置字词时序)。独立复制合成时会复制运行时辅助代码，继续使用工程已有的编辑工具注册。

`Desktop` 管理[工作台控件](workbench-panels.zh-CN.md)、停靠和原生扩展的生命周期。工程[编辑器窗口和检查器](editor-windows.zh-CN.md)通过脚本 Worker 交换视图状态与编辑请求，宿主按当前修订校验修改。渲染快照排除编辑器专用工具。工程授权同时覆盖在桌面主进程中运行的工具和工程插件。

## 本地化

[Localization](../src/NanoVideo.Localization) 将三份语言包复制到输出目录的 `i18n`。各模块通过 `LanguageCatalog` 按 ID 读取文案，桌面端通过 `UiLanguage` 更新 Avalonia 资源，脚本和导出进程接收调用方的语言 ID。添加文案时同步维护三份 JSON，并保持格式参数一致。

内置模板和节点组使用 `Builtin.<ID>` 文件名，资源库在打开时解析其中的文案。保存后的工程和个人资源保留用户命名。内置节点和端口在序列化时保留兼容旧工程的默认名称，显示时由 `NodeLabels` 根据类型和端口标识解析文案。

## 原生媒体边界

[native/media](../native/media) 通过 [C 接口](../native/media/include) 传递时间戳、像素、采样和错误。只有 [Media.Interop](../src/NanoVideo.Media.Interop) 绑定这些入口。工程文件、时间线、图、脚本授权和界面均留在上层。原生库负责解码、系统音频输出、视频编码和 MP4、MKV、WebM、MOV 封装。随包工具负责探测和导出音轨准备，详见[媒体](media.zh-CN.md)和[导出](export.zh-CN.md)。

当前保留仓内模块，允许同一变更同时升级 ABI、托管绑定和测试。AegiNext 与 NanoVideo 的字幕合成、图层渲染和任务协议各自演进。等两个产品实际采用同一套接口、版本策略和跨平台测试后，再评估独立仓库。优先考察设备探测、帧传输、音频输出和 SDK 构建，保留各产品的工程模型与发布入口。

## 工程与工作台

`Program.Main` 默认启动 Avalonia。`App.StartDesktop` 创建 `StudioHost` 与 `DesktopStartupCoordinator`。无工程时只显示欢迎页。启动参数、欢迎页、文件菜单及 MCP 共用 `StudioHost.OpenAsync`，先由 `ProjectOpenPlan` 检查清单、时间线和离线媒体，再交接窗口。关闭最后一个工程后回到欢迎页，退出应用时先确认所有窗口的未保存状态。窗口、桌面实例和工程会话各有独立标识，替换及另存会发布新会话。

交互式打开工程时，[加载窗口](../src/NanoVideo.Desktop/Startup/ProjectSplashWindow.axaml)跟踪当前任务。文件计数和百分比表示本轮扫描或引用分析的进度，无法确定总量时显示滚动进度条。刷新元数据前可取消读取。[ProjectAttachment](../src/NanoVideo.Desktop/Studio/ProjectAttachment.cs) 在后台准备磁盘快照、脚本描述和素材引用。工作台只对同一份文档实例复用这份索引。媒体准备和预览在工作台中继续。

`StudioController` 连接[工作台面板](workbench.zh-CN.md)、菜单和撤销历史。Studio 默认布局上方左侧为项目与模板库，中间为预览、节点图和代码标签，右侧为检查器与样式。底部可切换时间线和控制台。用户布局与工程文件分开存放。

工程清单读入时，`ProjectFile.ManifestRevision` 记录所读字节的摘要。保存先核对这份基线，`ProjectWritePlan` 在暂存、发布和回滚时逐文件核对。成功后用已发布内容更新基线。会话的内存修订号另由桌面端维护，切换焦点不增加修订号。

## 本机 MCP 服务

客户端注册、权限与多窗口操作见[本机 MCP 使用指南](mcp.zh-CN.md)。各工具的参数和示例见[工具调用指南](mcp-tools.zh-CN.md)。

常规桌面入口启动 `McpDesktopAutomation`。同一偏好目录下的桌面通过仅限当前用户的命名管道登记到一个 `nv-mcp` 进程。命令行、预览探针和导出工作进程不会自动启动服务。最后一个桌面断开后，服务短暂等待重连，随后释放端口。关闭 HTTP 监听仍保留本机管理通道与注册记录。

服务只在 `127.0.0.1` 的 `/mcp` 接受 Streamable HTTP，校验 Host、Origin 和每个客户端的 Bearer 凭据。默认启用监听，初始没有获授权的客户端。偏好设置的 MCP 页维护 `mcp-settings.json` 中的端口、服务开关与全局创作要求。客户端配置只写 NanoVideo 自有的条目，随包的 [nanovideo-mcp Skill](../src/NanoVideo.Desktop/Automation/Skills/nanovideo-mcp/SKILL.md) 独立安装。每次成功调用工具后更新客户端连接状态。

服务通过 `tools/list` 汇总在线实例登记的能力，通过 `list_projects` 返回各实例可用工具、欢迎窗口和打开的工程。工程工具在桌面的 UI 线程选定目标，后台读取工作副本并核对修订，再将结果送回调用方。变更请求通过 `requestId` 和参数摘要识别重试。工程关闭后仍能按原请求号查阅保留期内的结果。原进程退出且结果未知时需检查磁盘和工作台。耗时任务共用任务中心、文件资源锁、取消和提交语义。

`ProjectDocument.Sequence` 是当前时间线的工作副本。`TimelineFiles.Capture` 把轨道、片段、特效实例、转场和标记组成的 `TimelineSequence` 连同画布、帧率、选段和导出设置写回 `TimelineDocument`。`Select` 先保存当前状态，再由 `Activate` 载入目标时间线。普通复制为嵌套合成、图与脚本分配新标识，重映射绑定和公开字段，共用原始媒体。主动关联的实例保留共享设计引用。

`ProjectStore.Persist` 分别写入时间线、图、脚本和文本资源，再由 `ProjectManifest.Capture` 生成 v1 的 `.nvproj` 清单。清单记录资源标识、路径和当前时间线。打开和恢复均检查版本。工程及[模板](library.zh-CN.md)使用 v1 格式，案例直接修正清单，程序不提供旧格式升级路径。详见[工程文件](timelines.zh-CN.md)。节点组使用独立的 `NodeGraph` 格式。媒体层的 `EventScore` 只描述谱面。图节点和实例持有[轨道分组](note-groups.zh-CN.md)，`ScorePerformance` 按来源与方案缓存分配，按需构建横条和光轨的布局。

`NanoVideo.Core.Projects.Vector2` 和 `Vector3` 分别保存两个、三个双精度分量。`NumericLayout` 描述通道数、语义、轴名和动画能力，`PropertyValue` 传递一至四个数值。旧二维端口、实例与键仍用 `VectorDefaultValue`、`VectorParameters` 和 `Vector`。三维端口与实例用 `ExtendedDefaultValue`、`ExtendedParameters`，三维键增加可选的 `Vector3` 和 Z 插值、切线。各轴共享时间点。插入单轴键时，曲线分段保留其他轴的轨迹。导出工作进程协议为 3，工程快照为 v1。桌面端与工作进程应来自同一构建。

`ProjectFile` 提供工程位置。`AssetFolders.Root` 对应单一 `Assets/` 根目录。`AssetDatabase` 使用同名 `.meta` 的 GUID 识别文件和子目录。应用层通过 `AssetDatabase.Open` 构建只读目录，脚本工作进程按 GUID 向宿主读取内容。编辑器操作和运行时快照的边界见[资源数据库 API](asset-database.zh-CN.md)。`AssetOperations` 同步更新物理文件和引用，移动源码时重写相对 include。时间线、脚本和文本资源在覆盖前检查文件摘要。文件引用和两种动画时间模式见[时间线与特效图](timelines.zh-CN.md)。

`ScriptAssets.Normalize` 按 `ScriptId` 关联节点和工程脚本。工作台扫描外部更改，切回窗口时也会核对源码。`ScriptWorkspace` 同步[解决方案与脚本项目](script-projects.zh-CN.md)。`ProjectScripts` 按源码与引用缓存 C# 程序集、Portable PDB 和分析结果。工作进程执行工程代码并回传日志。可信工程的源码编译失败时，预览可以使用上次成功版本，磁盘保留待修正的源码。HLSL 及其 include 由 `ScriptVersion` 诊断，按材质使用的入口和关键字编译，播放只检查启用的依赖。

## 组件与图的开发边界

- `Clip`、`Track`、`Transition` 实现 `IComponentHost`。`ClipComponentStack` 的固定槽和有序数组保存具体组件。`Clip.Kind` 由主内容推导，v1 字段直接投影到对应槽，工程里每份数据只写一次。
- `ComponentCatalog` 描述角色、空间、互斥和依赖。时间线编辑由 `ClipComponents`、`ComponentLifecycle` 和脚本声明规则约束。桌面与 MCP 调用同一组操作。主内容替换、依赖停用和挂起数据属于同一次可撤销编辑。
- [Inspector API](inspector-api.zh-CN.md) 让内置和工程组件共用卡片、字段操作和可撤销的编辑命令。声明信息随脚本编译缓存，授权后由工作进程求值自定义界面，桌面负责实际控件、焦点与引用选择。组件实例和渲染会话的生命周期独立于面板折叠和固定状态。
- `GraphModes` 约束节点和接口。`FlowProgram` 负责按需求值，`LogicProgram` 处理属性与事件，`VfxProgram` 编排模拟参数和力场，`ShaderGraphs` 编译着色器阶段。各实例通过稳定 ID 读取共享图的参数。参阅[组件与图](components.zh-CN.md)。
- `IFrameSession` 定义精确求值。`IPreviewSession` 接收交互渲染请求，`IExportSession` 另提供混音与并行能力。`FrameSessionLifetime` 管理取消与最后一次释放。`ComponentHistory` 管理可回收的模拟快照，粒子、着色器和脚本分别负责自己的状态格式与重放。

## 从创作界面到帧求值

- `SourcePreviewViewModel` 和 `SourcePlayer` 拥有独立的素材选择、播放时钟、解码器和播放头。`SourceViewState` 在本机按工程路径与素材 ID 保存浏览状态。命名选段写入工程。放入时间线时将范围和所选音画通道转换为片段，剪辑不依赖选段日后的改名或删除。
- `PropertyFrame` 计算一个时刻的手动值、动画、驱动列表与结果键。管线提供 `MusicSignals` 和可信脚本的输出。嵌套合成每次按片段路径收集已求出的值。`CompositionFrameResults` 供检查器只读查询，不在 UI 刷新时重跑脚本。实时组件和编辑工具分别通过帧求值和显式命令进入工作进程。`EditorToolPlan` 检查版本、选区和引用，再将预览过的修改提交为一次历史操作。
- `TimelineBlackboardEditor` 编辑每条时间线独立的变量和绑定地址。`BlackboardResolver` 在求值副本上应用绑定，保留源动画和驱动。`CompositionGraph.Resolve` 提供实例默认值，帧管线按父层片段时钟采样动画输入。`CompositionAudio` 把嵌套音量曲线映射到混音时钟。脚本工作进程通过 `FrameContext.Blackboard` 读取当前实例。
- `CompositionVariants` 按上次来源、当前变体和新来源合并，`ProjectVersions` 管理基线与输出所需的内容。`VersionScope` 限定当前作品的依赖。Application 使用 `Microsoft.CodeAnalysis.CSharp` 对活动 Draw 脚本做静态资源分析，不加载或调用工程程序集。Pipeline 在准备当前输出时解析有效 Pass 与实例纹理，检查脚本授权和编译结果。
- `PlaybackTicker` 负责唤醒工作台。音频设备给出播放时间，`PreviewCadence` 把时间划分为显示时窗，再按有理数帧率从绝对窗号求源帧号。60 fps 时间线以 24 fps 预览时依次取第 0、2、5、7 帧。检查器与预览共用这条映射。暂停和定位用时间线帧率。导出按任务指定的帧率求值，选段末帧由 `FrameRate.CountFrames` 确定。
- `PreviewScheduler` 决定预取、丢弃过期的待办请求和追帧位置。起播时至多准备一批 3 帧，音频时钟开始后，全清顺播可以再准备一批，最多向前看 100 ms、6 帧。限帧时仍只准备一批。`PlaybackFrames` 在合成回调中按音频时钟选择画面，镜像和主视图共享不可变的 `SKPicture`。切换帧率或定位后旧队列失效。在途回调借用的画面保留到绘制完成。
- 所有预览档位和简化模式下，拖动时保留正在录制的一帧，只替换尚未开始的目标。松手后优先显示最终位置。根画面在完整的反馈步之后响应定位取消。整棵合成树共用一个按素材实例和源显示时间戳查找的原始视频帧缓存，预算为进程可用内存的 1/64。脚本、动画和材质按目标时间重新求值。详见[场景求值与画面显示](scene-rendering.zh-CN.md)。
- 在单一 Metal 设备上，`MetalPlaybackCompositor` 用独立的 Skia 上下文在后台按画布原尺寸预合成全清画面。GPU 完成后才发布纹理，窗口只借用已就绪的纹理。放大查看、纹理未就绪、设备不匹配或资源分配失败时，窗口直接重放原绘制指令。结束播放时关闭入队，后台线程回收在途帧。全清拖动直接重放录制指令，跳过顺播预合成队列。
- 每条后台队列有独立的 `MetalTexturePool`。帧和每次导入纹理的 Skia 图像分别持有引用，所有读者归还后才能重新绘入。空闲纹理至多保留一批 3 张，画布变更或停止播放时释放。池内的原生画布与 Skia 的资源缓存分别计量。
- `PreviewGpuCache` 在 Skia 租约内设置每个上下文的资源缓存上限。Metal 自动模式按 64 张 BGRA 画布估算，增长受进程可用内存的 1/32 限制，保留共享上下文已有的较高预算。自定义上限允许调低，恢复自动时排除手动值。详见[渲染管线验收](validation/gpu-playback-reuse.zh-CN.md)。
- `FramePipeline.RecordPreviewAsync` 保持子合成的逻辑尺寸和混合边界。`PreviewRecording` 区分待显示的帧与历史热身，后者仍按原始帧率演进，临时组件结果不会挤掉 `PreviewResults` 中的显示帧。反馈快照由整棵合成树按字节共用预算，实例按路径独立恢复。
- [视频读取](../src/NanoVideo.Pipeline/FramePipeline.Video.cs)按真实 PTS 读取全分辨率视频。顺播预读相邻帧，限帧时可按下一个源帧、片段入点和速度预读。共享解码器有多处取样或中间帧仍需视频输入时，放弃跨帧预读。
- `VideoFrameStorage` 让解码缓存、录制任务和 Skia 图像分别持有像素。最后一次释放后，原解码器最多回收一个显示区间两端的同尺寸 BGRA 缓冲。交给公开 API 的快照永久退出复用。着色器最后一遍输出使用由 Skia 释放的原生映射缓冲。图像存活期间禁止复写，尺寸改变后旧图像仍有效。
- 同一源帧内，相邻且输入独立的无状态脚本组件可以共用一次工作进程请求。每项仍独立构造实例、按序执行和记录结果。遇到首个错误停止后续执行，遇到日志先返回宿主处理。模拟、依赖对象和发布绑定保留单项求值。
- `AdaptivePreview` 决定输出比例。手动档位对静止画面也生效，自动档只采集播放样本，停住后恢复全清。`PreviewRender.OutputDivisor` 控制整幅画面，`Divisor` 控制内部采样。高精度、反馈和多遍材质的输入保留原尺寸。暂停或逐帧时按所选比例恢复准确的素材帧，关闭简化绘制。`PreviewVideoFrames` 按解码源、后端、分辨率和显示时间区间在内存中缓存缩小的原视频帧。新来源拥有独立缓存。停止交互和导出使用原帧。波形、频谱等磁盘分析缓存可以重建，变体和输出依赖所在的 `versions/` 需要随工程保存。

## 桌面异步任务

同一 `StudioHost` 的各窗口共享 [IStudioTaskService](../src/NanoVideo.Application/Tasks/IStudioTaskService.cs)。`Submit` 接受 `StudioTask` 或 `StudioTask<T>`。调度器遵守 `MaximumConcurrentTasks` 上限，共用资源的任务按提交顺序执行。无冲突的任务可以先启动。排队结束后仍在提交方的同步上下文开始执行，任务自行将耗时计算放到后台，通过显式传入的 `StudioTaskContext` 报告阶段和实际工作量。

每个工作台有独立的 [StudioTaskScope](../src/NanoVideo.Desktop/Tasks/StudioTaskScope.cs)。写入任务声明窗口、工程及目标路径，排队期间即限制窗口内的编辑命令和所有工具面板，包括浮窗。预览、导出及脚本草稿编译基于快照运行。多个步骤共用一次提交，后续独立任务在前一任务释放执行名额后再等待，保证并发数设为 1 时也能完成。

句柄的 `WaitAsync` 可单独取消等待，`RequestCancel` 才请求中止任务。关闭窗口时先用 `FinishEditsAsync` 取消可中止的编辑并等待写入完成，再确认未保存内容。确认关闭后只取消和等待该窗口的任务。任务清理后服务只保存轻量的状态快照。逐帧播放、文件轮询和同步编辑事件沿用自身生命周期，实际的素材刷新和脚本编译由任务服务调度。

每个窗口的 `TaskCenterViewModel` 在 UI 线程合并后台通知，按任务标识更新列表。预览区复用相同的任务行和进度控件。`MediaTaskProgress` 将频谱分析和导出进程的进度映射为本地化阶段、完成量和总量。预览准备切换管线时、导出校验完目标准备替换文件时调用 `EnterCommit`。已接受的取消会阻止提交，提交开始后取消请求会被拒绝。载入完成后逐帧绘制使用独立的取消令牌，切换时间线或关闭窗口时失效。

## 从时间线到一帧画面

1. `FramePipeline.LoadAsync` 检查脚本授权和素材绑定。`ProjectReferences` 汇总当前时间线的实例与媒体引用。`EffectProgramCache.Resolve` 按图和子图依赖复用程序，`EffectGraphs.Compile` 处理图输入和唯一的图层输出，展开子图。工程图与只读转场预设走同一条求值路径。桌面端加载所需图像、视频、音频缓存、谱面、脚本工作进程和 [HLSL 管线](hlsl.zh-CN.md)，并为可听片段创建 [AudioMix](tracks.zh-CN.md)。
2. 播放器使用完整时间线上的绝对位置。桌面端减去选段入点后计算预览帧号。`FramePipeline.EvaluateAsync` 通过 `VideoRange.Map` 把选段帧号映射为动画时间和源时间。`TimelineEngine.At` 以源时间查找活动片段、转场和章节。构造给脚本的 [FrameContext](scripting.zh-CN.md) 时再补充片段时间、采样位置、画布和绑定的画面焦点。
3. 画面来源包括文字、矢量形状、图片、视频、预合成和生成图。`ComponentRenderPlan` 按固定阶段划分效果。文字排版后应用逐字动画，再处理内容材质、局部效果、蒙版、片段基础变换、画布效果、不透明度、单边过渡、同轨双画面转场和轨道变换与效果，再按各组独立的 RenderQueue 递归合成。调整层以上一步的下方合成结果为输入，见[材质与样式](materials-and-styles.zh-CN.md)。组变换与处理图作用于整组结果。`FlowProgram<Action<SKCanvas>>` 决定图中分支、循环和变量的求值顺序，由帧管线回调读取媒体、执行脚本或产生图层。详见[图与转场](visual-programming.zh-CN.md)和[合成顺序](rendering.zh-CN.md)。
4. 预览将绘制逻辑交给窗口画布。桌面在任务入队前、命令行在导出前调用 `VersionExport.FreezeAsync` 固定当前设计及其依赖，或打开明确选择的保留版。本次脚本授权独立传递。`ExportClient` 用带版本和任务标识的逐行 JSON 将快照传给 Worker。工程字体复制到任务目录并按摘要验证。Worker 复用帧管线，在 CPU 离屏画布生成 BGRA 帧，按选段截取混音和具名章节，交给 `FfmpegVideoWriter` 有序写入。父进程收到完成消息并确认正常退出后才提交文件。

## 验证范围

`NanoVideo.Architecture.Tests` 核对解决方案成员和项目文件直接声明的依赖。Core 与 Timeline 不应声明外部依赖，Graph 不得直接引入 Avalonia、SkiaSharp 和 Roslyn。它不展开 MSBuild 导入或传递包依赖。

各模块测试分别覆盖工程持久化、剪辑和转场边界、混音与分轨分析、图求值、脚本和离屏绘制。`NanoVideo.Export.Tests` 包含实际生成并解码多种容器和透明 ProRes 的用例。`NanoVideo.Desktop.Ui.Tests` 通过 Avalonia Headless 加载工作台和控件。原生窗口管理、实际播放性能和系统 GPU 后端需要另行验证。构建和测试命令见 [README](../README.zh-CN.md)。

## 时间轴音频分析的边界

`FramePipeline` 向桌面端提供素材内容摘要和视频原声偏移。`TimelineAnalysisStore` 在媒体层按摘要独立打开工程双声道 PCM，按源采样帧读取分析块。块写入按源、算法和位置互斥，临时文件回读校验后原子发布。波形和频谱不参与预览首帧、脚本分析和导出路径。

`StudioHost` 的 `TimelineAudioLibrary` 在各窗口间共享同一工程同一素材的分析会话。分析块和绘制图块各有 64 MiB 的 LRU 预算。每个会话通过任务中心分批工作，在批次之间重新选择可见区和播放头附近的请求。绘制只查询内存、提交需求并按片段换算坐标。最后一个窗口解除订阅时取消任务，释放读取句柄和图块。轨道偏好由 `TimelineViewStore` 单独保存在本机的 `TimelineViews/` 下。
