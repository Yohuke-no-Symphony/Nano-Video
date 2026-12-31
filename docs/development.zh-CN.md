# NanoVideo 开发者指南

[English](development.md) · 简体中文 · [模块与引用](architecture.zh-CN.md) · [资产包](asset-packages.zh-CN.md) · [工作台面板](workbench-panels.zh-CN.md)

## 按任务查找开发文档

| 任务 | 从哪里开始 | 交付前核对 |
| --- | --- | --- |
| 修改工程文件或引用 | [格式基线](#工程格式基线)、[资产查询](asset-database.zh-CN.md) | [跨工程传递](#跨工程传递)、重开与恢复 |
| 新增导入器、DataAsset、图标或 MenuItem | [编写示例](asset-scripts.zh-CN.md)、[导入管线](#资产导入与脚本构建) | [检查器 API](inspector-api.zh-CN.md)、重新导入与撤销 |
| 改动媒体设置或 MIDI 事件 | [导入设置](media.zh-CN.md#媒体导入设置)、[导入管线](#资产导入与脚本构建) | 交互预览、暂停定位与独立导出 |
| 修改编译或 IDE 支持 | [程序集定义](script-projects.zh-CN.md#程序集定义与引用)、[脚本工作进程](scripting.zh-CN.md) | [随包 SDK](publishing.zh-CN.md#内置脚本-sdk) 与离线探针 |
| 构建或排查 Debug 运行环境 | [环境准备](publishing.zh-CN.md#首次准备开发环境)、[Debug 运行检查](publishing.zh-CN.md#debug-运行检查) | 从实际启动目录核对运行库 |
| 实现或审查桌面界面 | [共用控件](workbench-panels.zh-CN.md#共用控件)、[面板测试](workbench-panels.zh-CN.md#验证命令) | 无头测试与原生窗口交互 |
| 自动化操作运行中的编辑器 | [桌面 MCP](mcp.zh-CN.md)、[工具约定](mcp-tools.zh-CN.md) | 核对当前修订号与任务结果 |

工作流程统一维护在表中链接的文档里。开发技能 [nanovideo-project-format](../.agents/skills/nanovideo-project-format/SKILL.md)、[nanovideo-debug](../.agents/skills/nanovideo-debug/SKILL.md) 和 [nanovideo-ui](../.agents/skills/nanovideo-ui/SKILL.md) 指向本指南。重命名章节时同步更新入口。

## 先确定改动属于哪一层

以新增一类音符图层为例。先定义输入、参数和分类，再提供绘制实现。编辑器和渲染会话读取同一份描述。日后替换画法时，已有工程里的节点标识和端口仍然有效。

| 位置 | 新功能放在哪里 | 验收依据 |
| --- | --- | --- |
| 引擎底层 | `Core` 定义稳定 ID、序列化数据、向量、帧上下文、组件接口、图调度和状态历史。`Compiler` 接收语法树和引用。`Rendering` 提供绘制、合成、着色器后端和帧会话 API。 | 这些项目能独立构建，不读取模板、转场或粒子预设。基础测试能在没有具体节点的情况下完成排序、循环检测和释放。 |
| 预编译上层 | `Builtins` 定义组件、音乐图层、图挂载规则、VFX 模拟和预设。`Graph` 实现节点端口、图模式和图语言。`Effects` 实现绘制和谱面布局。`Timeline` 与 `Scripting` 分别实现编辑规则和脚本宿主。`Templates` 负责模板及节点组。 | 通过上层注册新增实现，禁止让底层按具体效果名分支。保持节点 Kind、枚举值、图 GUID、端口 ID 和输入语义稳定。 |
| 工程与宿主 | `Application` 负责工程、资源、历史版本和写入事务。`Pipeline` 负责组合实现与逐帧求值。`Desktop` 负责工作台、命令行和 MCP 桌面操作。`Export.Worker` 使用同一套模块。 | 新建空工程可直接使用默认实现，无需生成内置脚本或授予工程代码执行权限。工作台与导出进程取自同一构建。 |

### 注册和运行

1. 在 [MusicVisual](../src/NanoVideo.Builtins/MusicVisual.cs) 里定义图层的稳定名称、类别、端口和可编辑参数，在 [MusicRenderer](../src/NanoVideo.Effects/Music/MusicRenderer.cs) 里注册采样窗口、布局和绘制委托。沿用通用参数时，节点面板、属性编辑器和运行时均从描述获取信息。新参数还需补充读写、默认值、边界校验和三语文案。
2. [ModuleCatalog](../src/NanoVideo.Core/ModuleCatalog.cs) 按模块建立只读索引。重复键的错误包含键及双方模块名。[EngineModules.LoadDefaults](../src/NanoVideo.Pipeline/EngineModules.cs) 在桌面、命令行及独立导出入口装配默认目录，并核对节点和绘制实现。直接创建帧会话也会得到这些默认值。模板和节点组从安装包按需列出。MCP 服务把操作路由给桌面实例。
3. 可用 `WithMusic` 在独立宿主或测试中创建派生目录，用 `CreateNode` 创建节点，向帧会话及其子合成传入同一目录。默认目录保持不变。示例见 [EngineModulesTests](../Tests/NanoVideo.Export.Tests/EngineModulesTests.cs)。随产品分发的功能须在默认注册表中提供，并通过发布检查。工程文件不能指定任意程序集。
4. 由 `GraphSchedule` 按显式连线和合成依赖执行可达性、拓扑排序和环检测。`FlowProgram` 决定分支、循环和按需求值语义。`ComponentLifecycle` 校验挂载、变更及移除。`IStatefulComponent` 与 `ComponentHistory` 处理脚本或模拟状态。每个实例和会话独立持有可变状态，编译缓存要区分注册目录及子图依赖。
5. 用 [IFrameSession](../src/NanoVideo.Rendering/Sessions/IFrameSession.cs) 做精确求值。`FrameSessionLifetime.Enter` 返回的租约须在请求结束时释放。关闭时取消在途工作，最后一个租约归还后释放资源。交互预览的限帧、缓存和降采样策略不能改变暂停定位和离线输出。
6. 解析图时优先使用工程内定义，再查内置图。冻结输出或保存版本时，`VersionScope` 固定引用的内置转场和 VFX 图。对照重开、历史版本和独立 Worker 的同帧结果。随包着色器按完整源码识别，编辑过的代码仍要检查授权。工程脚本编译失败时，预览可以继续使用上次成功版本，导出必须报告错误。

## 工程格式基线

修改序列化数据前，将 [ProjectDocument.CURRENT_VERSION](../src/NanoVideo.Core/Projects/ProjectDocument.cs)、读取逻辑和测试样本与当前分支最近可达的发布版本比较。按[发布规则](publishing.zh-CN.md#版本和安装包)筛选四段数字标签，包含测试版。历史或标签不完整时，先核实发布基线再决定能否取消兼容。

```sh
git rev-parse --is-shallow-repository
git tag --merged HEAD --list 'rel/beta/*' 'rel/stable/*'
```

首次发布前以 v1 为基线。实验工程与随包资源直接更新，用户原件保留。兼容性新增沿用当前格式号。若已发布格式需要不兼容变更，同一开发周期内的迁移合并到一个新格式号。应用版本、工作进程协议和可重建缓存独立编号。验证读写往返、快照恢复、模板、节点组、命令行和工作进程输入。

## 工程只引用已导入的素材

- 外部文件路径只用于当前读取和复制。文件选择、拖放、模板、另存、替换和 MCP 都要走同一导入规则。通过 `AssetCatalog`、`AssetCopy` 和 `MediaBindingPlan` 写入工程。素材位于 `Assets/` 内时原位登记或复用 GUID。路径校验同时检查相对路径、目录边界和符号链接。
- 持久化时保存相对路径和 GUID，并维护文件、目录及对应的 `.meta`。替换缺件保留原 GUID。不要重新引入媒体外链、收集命令或隐藏的外部回退路径。工程内的关联副本、共享图和变体依然有效。
- 直接修改案例工程和生成器。当前工程清单使用 v1。不要为旧案例加入升级逻辑。验证时移走原件，重开工程，检查历史版本、变体刷新和独立导出。个人素材、绝对路径和脚本信任设置留在本机。

## 资产导入与脚本构建

### 从源文件追踪到成片

1. [资产刷新](../src/NanoVideo.Desktop/Studio/StudioController.AssetRefresh.cs)调用 `ProjectWritePlan.PrepareRefresh`。[AssetScan](../src/NanoVideo.Application/Projects/AssetScan.cs) 核对源文件、GUID、媒体设置与自定义导入参数。同一工程的工作台显示[索引进度](../src/NanoVideo.Desktop/Tasks/RefreshOverlay.axaml)并暂停编辑。提交前允许取消，应用计划前复查当前文件和未应用的代码草稿。
2. [导入调度](../src/NanoVideo.Desktop/Studio/StudioController.Imports.cs)在后台准备素材，允许取消。对子资产执行重新导入会定位到父资产。新请求取代旧任务。合并结果时保留期间发生的无关编辑，切换工程或信任状态后丢弃旧结果。脚本编译有独立的进度指示。
3. [MediaImporter](../src/NanoVideo.Pipeline/Import/MediaImporter.cs) 准备多级图像、可选的视频代理、音频与 MIDI 事件。交互代理只供预览使用。用暂停帧和实际导出检查图片尺寸、采样与透明边缘，用成片混音检查声道选择、增益与重采样。默认值见[媒体导入设置](media.zh-CN.md#媒体导入设置)。
4. [ProjectImports](../src/NanoVideo.Pipeline/Import/ProjectImports.cs) 运行受信任工程的 C# 导入器，并生成 MIDI 事件谱。导入记录存放在 `Caches/Imported/`，列出产物和依赖。复用时要检查源文件、参数、导入器 ID 与版本、脚本构建和已声明依赖的哈希。[ImportBatch.Apply](../src/NanoVideo.Pipeline/Import/ImportBatch.cs) 按父资产整组替换成功的结果。失败时保留上次产物并报告诊断。通过 `AssetDisk.Resolve` 将保留的 `Assets/.nvimport-*` 逻辑路径映射到 `Caches/Imported/Objects/` 下的不可变文件。通过修改父资产或导入器重新生成。
5. [AssetImportStore](../src/NanoVideo.Pipeline/Import/AssetImportStore.cs) 在 `Caches/AssetDatabase/` 中按资产 GUID 保存导入记录，核对源文件和 `.meta` 哈希、导入设置、导入器版本和产物。记录更新时，直接与间接依赖它的记录都会更新，支持循环引用。[AssetImportIndex](../src/NanoVideo.Pipeline/Import/AssetImportIndex.cs) 在打开工程时复用输入一致的编辑引用。导出和资产包检查独立解析各自的输入。只有完整扫描成功后才清理已删除资产的记录和非共享产物。
6. [AssetCatalog.ResolvePlayback](../src/NanoVideo.Application/Projects/AssetCatalog.cs) 可选择同类主产物供播放使用，文件操作仍读取原件。[VersionExport.FreezeAsync](../src/NanoVideo.Pipeline/Versions/VersionExport.cs) 在当前工程导出入队前刷新产物，检查失败项是否影响引用的子资产。导入器更新后，历史导出仍使用该版本冻结的产物。

### 保持资产引用稳定

- **MIDI** 文件（`.mid` 或 `.midi`）自动生成只读的 `EventScoreAsset`，局部键固定为 `score`。在父资产上筛选轨道或通道、移调或调整力度，保留速度图、拍号和源分组身份。手工编排时，先提取为独立可编辑的 `.nvasset`，再将使用方的引用改到该副本。副本独立于后续导入。普通 `.json` 是 `TextAsset`，MIDI 无需配套 JSON。
- 生成**自定义产物**时，按[导入器示例](asset-scripts.zh-CN.md#导入自定义后缀)注册新后缀，或用 `Preprocess = true` 处理已有格式。声明依赖，为媒体或数据子资产分配键，再选择主对象。[AssetOrigin](../src/NanoVideo.Core/Projects/AssetOrigin.cs) 根据父 GUID 和局部键生成子资产 ID。改显示名时保持两者稳定。用 `GetSubAssets` 和类型化引用[定位子资产](asset-database.zh-CN.md#定位生成的子资产)。通过资产包创建独立副本后验证引用重映射。
- 开发**配置和命令**时，给运行时 `DataAsset` 分配稳定的类型与字段 ID，将编辑器代码放在编辑器程序集。类型图标、实例覆盖、校验、排序和快捷键见[调色板与菜单示例](asset-scripts.zh-CN.md)。联查[数据编辑](../src/NanoVideo.Desktop/Studio/StudioController.DataAssets.cs)、[图标解析](../src/NanoVideo.Desktop/Assets/AssetIcons.cs)和[菜单分发](../src/NanoVideo.Desktop/Studio/StudioController.ScriptMenus.cs)。验证项目树、网格、创建菜单、引用选择器和检查器。

### 排查脚本构建

[ProjectScripts.CompileProject](../src/NanoVideo.Scripting/ProjectScripts.Assemblies.cs) 按程序集组织源码快照，解析显式引用的库并等待依赖。独立程序集可并行编译。缓存命中时复用 `Caches/ScriptAssemblies/` 中的 DLL、Portable PDB 和注册信息。排队导出时使用 `ProjectFile.CacheProjectDirectory` 传入所属工程目录。未命中时启动[编译进程](../src/NanoVideo.Scripting/ScriptCompilerProcess.cs)，由 [ScriptSdk](../src/NanoVideo.Scripting/ScriptSdk.cs) 使用宿主提供的输入和引用调用 MSBuild。生成的 IDE 解决方案用于编辑，在其中添加 NuGet 引用不会改变正式构建。

打包时下载与目标主机匹配的完整 SDK 并校验摘要。[离线探针](publishing.zh-CN.md#内置脚本-sdk)会在 PATH 为空的环境中编译并执行一个新工程。冷构建包含进程启动开销。分别测量首次构建、重复构建和只改一个叶子程序集的耗时，结合 `FromCache` 与 `RebuiltAssemblies` 判断时间花在哪里。授权后，[执行进程](../src/NanoVideo.Scripting/ScriptWorkerClient.cs)加载已编译的代码。受信任工程的预览可沿用上次成功版本，直到候选版本完成准备和当前帧求值。导出前修复影响目标的错误。运行时快照排除仅编辑器程序集。

### 运行专项测试

先准备对应配置的原生运行库，按改动选择下列测试组。涉及界面时继续执行[工作台验证](workbench-panels.zh-CN.md#验证命令)。

```sh
dotnet test Tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~ImportMetadataTests
dotnet test Tests/NanoVideo.Media.Tests -c Release --filter FullyQualifiedName~MediaImportAudioTests
dotnet test Tests/NanoVideo.Scripting.Tests -c Release --filter "FullyQualifiedName~ScriptAssemblyTests|FullyQualifiedName~ScriptExtensionTests"
dotnet test Tests/NanoVideo.Export.Tests -c Release --filter "FullyQualifiedName~MediaImportTests|FullyQualifiedName~ProjectImportTests|FullyQualifiedName~ScriptedAssetPackageTests|FullyQualifiedName~VersionExportTests"
dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Release --filter "FullyQualifiedName~DataAssetUiTests|FullyQualifiedName~ImportRefreshTests|FullyQualifiedName~IdeSyncTests"
```

## 跨工程传递

[资产包说明](asset-packages.zh-CN.md) 介绍 `.nvpackage` 的操作和格式。通过 `AssetPackage.Browse` 构建选择树，用 `Select` 计算根条目、父目录和依赖。只使用通用资产包入口。动态读取无法静态识别时，手动补选所需资产或全部 C# 脚本。

导入先调用 `Open` 和 `Review`，列出目标路径、冲突、缺件和受影响对象。相同内容可以复用。更新保留 GUID 和目标位置，跳过保留原文件，独立副本分配新 GUID 并统一重映射引用。选择兼容的工程资产补齐包外依赖。变体必须保留来源、`BaseVersion`、历史对象及未匹配修改。禁止在预览时执行工程代码或继承信任。

确认选择后调用 `Prepare`，用 `ProjectWritePlan` 暂存写入。提交前重新核对工程修订、包和文件，执行代码授权及新增编译错误检查。桌面提交只记录一次工程历史。备份被覆盖内容，撤销和重做复核文件摘要，用户在外部修改过的文件必须保留。

## 语言和验证

所有源码注释、XML 文档注释、模板代码注释和构建脚本注释使用英文。保留真实的本地化值、脚本参数和测试输入。文档按英文 `name.md` 和简体中文 `name.zh-CN.md` 成对维护，标题后提供互链，目录和正文优先链接同语种版本。示例、路径和验证数据两版一致。代理指令和 Skill 文件使用英文。界面文本同时维护 `zh-CN`、`en-US` 和 `ja-JP`，格式参数保持一致。

从仓库根目录使用 `global.json` 指定的 SDK。按 [README](../README.zh-CN.md) 准备依赖和原生库。先跑受影响的测试，再检查完整解决方案。

```sh
dotnet test Tests/NanoVideo.Core.Tests -c Release --filter FullyQualifiedName~ModuleCatalog
dotnet test Tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~EngineModules
dotnet test Tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet build NanoVideo.sln -c Release
dotnet test NanoVideo.sln -c Release --no-build
```

界面变动还要在原生窗口检查三种语言、取消、冲突选择和目标路径。打包时运行[发布验证](publishing.zh-CN.md)，检查预编译程序集、预设和模板。区分 Headless 测试、原生窗口、实际导出和未验证的平台。
