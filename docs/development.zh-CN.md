# NanoVideo 开发者指南

[English](development.md) · 简体中文 · [模块与引用](architecture.zh-CN.md) · [资产包](asset-packages.zh-CN.md) · [工作台面板](workbench-panels.zh-CN.md)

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

## 工程只引用已导入的素材

- 外部文件路径只用于当前读取和复制。文件选择、拖放、模板、另存、替换和 MCP 都要走同一导入规则。通过 `AssetCatalog`、`AssetCopy` 和 `MediaBindingPlan` 写入工程。素材位于 `Assets/` 内时原位登记或复用 GUID。路径校验同时检查相对路径、目录边界和符号链接。
- 持久化时保存相对路径和 GUID，并维护文件、目录及对应的 `.meta`。替换缺件保留原 GUID。不要重新引入媒体外链、收集命令或隐藏的外部回退路径。工程内的关联副本、共享图和变体依然有效。
- 直接修改案例工程和生成器。当前工程清单使用 v1。不要为旧案例加入升级逻辑。验证时移走原件，重开工程，检查历史版本、变体刷新和独立导出。个人素材、绝对路径和脚本信任设置留在本机。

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
