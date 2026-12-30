# Clip 组件、五种编辑模式与跨帧渲染验收

[English](clip-components.md) · 简体中文

2026-12-30 在 macOS 27.3 arm64、.NET SDK 10.0.404 上检查 Release 构建。对照版为 `7c8629f`。工程、首选项、脚本授权和测试素材均放在隔离目录。组件用法见[操作指南](../components.zh-CN.md)，渲染顺序见[渲染管线](../rendering.zh-CN.md)。

## 构建和测试

Release 构建通过，0 警告、0 错误。受限环境使用本地 NuGet 缓存，恢复时关闭在线审计，构建时禁用 Avalonia 产品使用记录。VSTest 在建立本机通信时被拒绝，改用进程内 xUnit 运行 v2 测试程序集，桌面项目直接运行 v3 测试程序。合计 1,511 项，1,490 通过，14 跳过，7 项因本机端口权限失败。

| 测试项目 | 通过 | 跳过 | 失败 |
| --- | ---: | ---: | ---: |
| Architecture、Core、Timeline、Application | 350 | 0 | 0 |
| Graph、Scripting | 187 | 0 | 0 |
| Rendering | 85 | 10 | 0 |
| Media | 70 | 4 | 0 |
| Export | 260 | 0 | 0 |
| Desktop.Ui | 538 | 0 | 3 |
| Mcp | 0 | 0 | 4 |

在允许本机监听的环境中，可从仓库根目录用标准入口复跑。Metal 用例需要对应硬件和可访问的设备。

```sh
dotnet build NanoVideo.sln -c Release
dotnet test NanoVideo.sln -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
```

## 组件与编辑器

- [组件栈](../../Tests/NanoVideo.Core.Tests/ClipComponentStackTests.cs)与[时间线操作](../../Tests/NanoVideo.Timeline.Tests/ClipComponentTests.cs)覆盖必备变换、主内容互斥、停用、空片段、组件依赖和过渡落点。用[主内容检查器](../../Tests/NanoVideo.Desktop.Ui.Tests/PrimaryContentInspectorTests.cs)和[短素材导出](../../Tests/NanoVideo.Export.Tests/ShortSourceTests.cs)检查替换、保留和恢复实例数据、画面停帧与原声结束。
- [组件检查器](../../Tests/NanoVideo.Desktop.Ui.Tests/ClipComponentInspectorTests.cs)、[粒子资产](../../Tests/NanoVideo.Desktop.Ui.Tests/VfxAssetTests.cs)和[图模式](../../Tests/NanoVideo.Desktop.Ui.Tests/GraphModeTests.cs)检查空槽、拖入、选择、新建、复制内置图和按阶段过滤节点。通过 Headless + Skia 核对 1600 × 1020 的整层与逐字动画、空图槽、粒子参数、粒子图和着色器图五张截图。
- [MCP 组件操作](../../Tests/NanoVideo.Desktop.Ui.Tests/McpComponentStackTests.cs)、[图模式发现](../../Tests/NanoVideo.Desktop.Ui.Tests/McpGraphModeTests.cs)和[直接请求](../../Tests/NanoVideo.Desktop.Ui.Tests/McpComponentClientTests.cs)覆盖实例编辑、批次预检、锁轨、失效修订、撤销和 160 × 90 原尺寸 PNG。工具与操作清单见 [MCP 工具](../mcp-tools.zh-CN.md)。
- 四项 `McpBrokerTests` 和三个桌面 SDK 用例均在 `TcpListener.Start` 申请本机端口时遇到 `SocketException: Permission denied`。桌面服务的直接请求验证通过，真实 SDK 连接、发现和往返仍须复跑。原生窗口探针启动时报告 `Avalonia.Native was not able to start the RenderTimer. Native error code is: -6661`，本轮未完成原生窗口交互核验。

以下探针分别使用独立的空输出目录。`--native-stack` 和 `--native-cards` 需要图形会话。后者检查三语组件标题、蒙版移动、材质槽定位、窄栏布局、共享 Shader 预览和切换后的撤销与重做。

```sh
dotnet build Tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
probe=Tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll
dotnet "$probe" "$PWD/artifacts/stack-headless" --headless-stack
dotnet "$probe" "$PWD/artifacts/stack-native" --native-stack
dotnet "$probe" "$PWD/artifacts/cards-native" --native-cards
```

## 历史状态、跳转和导出

| 范围 | 验收方法 |
| --- | --- |
| 兼容性 | 对照版和本版分别打开同一份 v1 工程。640 × 360、30 fps、5.5 秒，含两个视频实例、0.5 秒叠化、嵌套标题和双声道原声。静音和非静音各比较一组。两版导出的 H.264 经 `ffmpeg -f framemd5` 解码后逐帧一致，每组 165 帧。AAC 解码为 48 kHz 双声道 S16LE，每组 1,056,000 字节，逐字节相同。核对工程清单、两份时间线及元数据的 SHA-256 均未改变。 |
| 脚本与会话 | [状态组件](../../Tests/NanoVideo.Export.Tests/StatefulComponentPipelineTests.cs)和[会话关闭](../../Tests/NanoVideo.Export.Tests/RenderSessionTests.cs)检查顺播、回拖、重编译、嵌套实例、工作进程重启、过期绘制请求和释放时机。 |
| 着色器 | [网格](../../Tests/NanoVideo.Rendering.Tests/HlslMeshTests.cs)、[反馈纹理与缓冲](../../Tests/NanoVideo.Rendering.Tests/HlslHistoryTests.cs)和[独立导出](../../Tests/NanoVideo.Export.Tests/ShaderGraphPipelineTests.cs)走软件 Vulkan 路径。首次跳到含历史材质的绘制指令时，与从头顺播和独立 Worker 对照，防止第一次请求只计算目标帧。 |
| 着色器视频 | 同一份带反馈纹理和增益曲线的着色器图，分别作为独立组件和内容材质导出 16 × 16、4 fps、3 秒的 MP4。12 帧解码校验值完全匹配。从第 1 秒开始导出的 8 帧 RGB 与整片对应区间逐字节相同。勾选重启动画后，首帧中心蓝通道由 39 变为 8，符合重新累积的预期。 |
| 粒子与事件 | [模拟](../../Tests/NanoVideo.Graph.Tests/VfxSimulationTests.cs)和[粒子管线](../../Tests/NanoVideo.Export.Tests/VfxPipelineTests.cs)检查力场、碰撞、拖尾、跳转与恢复。30 fps 和 24000/1001 fps 两组均以 120 Hz 推进，用脚本触发与原生标记触发的粒子数对照，防止事件按视频帧被重复消费。 |
| 预览精度 | [交互预览](../../Tests/NanoVideo.Desktop.Ui.Tests/VfxPreviewInteractionTests.cs)和[画质选项](../../Tests/NanoVideo.Desktop.Ui.Tests/AdaptivePreviewTests.cs)覆盖默认值、播放、拖动与停止。停止后检查精确帧，并与独立 Worker 输出对照。 |
| 工程重开 | 两个动态标题分别叠加飘雪与星尘，含位移、逐字动画、节拍发射和切点过渡。把工程文件和资产打包，解压到新目录后再导出。两次 1280 × 720、30 fps、8 秒输出的 240 帧解码校验值全部一致。 |

原生媒体 CTest 在 Debug 和 Release 各通过 5 项。单独启用 Metal 后，`VfxRendererTests.HardwareInstancingMatchesSkia` 通过，未重复计入上表。真实 GPU 上的历史纹理和缓冲恢复、设备丢失以及 Windows 驱动仍需验证。

## 预览采样

以 Avalonia Headless + Skia 运行 CPU 预览，工程 640 × 360、30 fps，预览区域 960 × 540。每种配置运行三轮，每轮播放 5 秒并跳转 37 次。表内耗时为各轮分位值的中位数，单位为毫秒。丢帧数为三轮合计，分母为 450 帧。旧版没有播放时延分位统计。

| 场景 | 播放 P50 | 播放 P95 | 跳转 P50 | 跳转 P95 | 丢帧 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 对照版，无粒子 | — | — | 23.962 | 26.168 | 16 |
| 本版，无粒子 | 13.213 | 25.604 | 25.213 | 29.167 | 3 |
| 本版，三组粒子，精确预览 | 15.138 | 27.063 | 23.146 | 26.931 | 1 |
| 本版，三组粒子，简化预览 | 13.449 | 25.653 | 22.144 | 25.899 | 1 |

三组粒子为飘雪、萤火虫和星尘，工程还包含视频叠化与标题位移。此样本中简化预览的播放 P95 下降约 5.2%，两种模式各丢 1 帧。无粒子的本版跳转 P95 比对照版高 2.999 ms。数据不包含音频设备和完整工作台开销，不能据此推断高分辨率或其他硬件的耗时。

对最终构建再做四轮复测，每轮交换新旧版和两种预览模式的先后次序。无粒子时，旧版和本版的跳转 P95 中位数为 25.426 和 25.992 ms，差距缩小到 0.566 ms。带粒子时，精确和简化的播放 P95 分别为 26.778 和 25.710 ms，跳转 P95 分别为 27.113 和 25.326 ms，600 帧中分别丢 6 帧和 5 帧。两种模式停止后的八次像素采样校验值相同。首轮简化预览的跳转 P95 曾达到 36.422 ms，单次跳转仍有波动。

在可用的原生桌面上，使用同一份工程分别执行 `NanoVideo.Desktop --measure-preview <工程.nvproj>` 和 `NanoVideo.Desktop --measure-preview <工程.nvproj> --simplified`。比较时应记录后端、预览尺寸和项目缓存状态，并在停止交互后核对精确帧。
