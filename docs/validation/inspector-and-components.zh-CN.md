# 检查器、资产引用与组件验收

[English](inspector-and-components.md) · 简体中文

本轮在基于 `56f867a` 的开发工作区执行，使用 Apple M5 Max、macOS 27.3 arm64 和 .NET SDK 10.0.404。项目文件、媒体及脚本均由测试在临时目录创建。回归测试用 Debug 配置，独立窗口与无头截图探针用 Release 配置。以下计数只覆盖指定用例。

| 范围 | 结果 | 核验内容 |
| --- | --- | --- |
| 工作台与编辑器 | 147 项通过 | 文件选择、固定检查器、折叠区、引用拖放、撤销重做、脚本诊断、外部文件同步和撤权 |
| 脚本工作进程 | 105 项通过 | 静态端口、实例准备和释放、日志与实例定位、逆序求值、崩溃恢复 |
| 渲染与导出 | 50 项通过 | 组件输入输出、图和材质、视频贴图、预合成字体与工作进程 MP4 |
| 检查器专项 | 22 张原生截图 | 简中、英语和日语各 4 张，组件调试 1 张，文件、贴图悬停与固定窗 9 张 |
| 工作台对照 | 8 次通过 | 原生与无头各运行 4 个场景，各输出 56 张截图 |

## 复查交互和输出

1. [选择与固定](../../Tests/NanoVideo.Desktop.Ui.Tests/UnifiedInspectorTests.cs)。单击项目文件或使用键盘移动选择，检查器显示当前文件。拖动开始时保留先前目标。固定的多个文字实例互不改写，删除后撤销可恢复对应面板。渲染顺序的自动和手动状态即使数值相同也可区分。
2. [引用字段](../../Tests/NanoVideo.Desktop.Ui.Tests/ProjectDropTests.cs)。将文字样式拖到检查器和时间线，两处均应建立引用。换绑后检查局部覆盖并还原。向继承中的实例拖入与来源相同的贴图会建立显式覆盖。对已经写入的引用重复拖入同一文件，不产生变更。重复拖入工程字体保留所选字面。被移动或改名的文件仍按对象 ID 关联。
3. [视频贴图](../../Tests/NanoVideo.Export.Tests/CompositionTextureVersionTests.cs)。为继承值和实例覆盖分别生成红、蓝两段视频，在第 3 帧和第 24 帧检查预览，再解码导出成片检查对应颜色。另用[预合成字体测试](../../Tests/NanoVideo.Export.Tests/CompositionInstanceTests.cs)核对工程字体、实例覆盖、还原与文本内容的像素差异。
4. [组件和工作进程](../../Tests/NanoVideo.Scripting.Tests/ComponentLifetimeTests.cs)。同一脚本跨实例和预合成路径求值，分别核对帧号、编译版本、实例标识与进程号。按第 9、2、9 帧重复调用，切换版本后检查旧资源释放和新资源准备。强制终止工作进程后，重新执行不会使用旧进程的资源。
5. [错误和撤权](../../Tests/NanoVideo.Desktop.Ui.Tests/ComponentDebugTests.cs)。合法脚本先运行一帧，再写入含未定义符号的源文件。授权预览标记上次成功版本，诊断指向新草稿。执行「停止并撤销授权」后，旧帧输入输出和 PID 消失，重开仍保留错误草稿。修复脚本不会自动恢复授权。另用[着色器测试](../../Tests/NanoVideo.Desktop.Ui.Tests/ScriptProjectTests.cs)实际编译含相对引用的 HLSL，检查错误位于对应 `.hlsli` 第 2 行、只影响启用该 Pass 的材质，修正后重新编译通过。
6. [组合工程](../../Tests/NanoVideo.Export.Tests/DrawVersionTests.cs)。C# 编辑工具根据章节生成标题，保存重开后实时组件输出缩放向量 `(1.5, 1.5)`。绘制脚本使用带贴图的 HLSL 材质，预览和独立进程导出 MP4 解码后的中心像素均满足红通道大于绿通道、绿通道大于蓝通道。未授权时管线拒绝运行项目代码。

## 复跑命令

在仓库根目录按 [README](../../README.zh-CN.md) 完成依赖准备后运行。筛选器按测试类名称匹配。

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
desktopFilter=$(printf 'FullyQualifiedName~%s|' \
        ProjectDropTests CompositionFieldTests MaterialInspectorTests StylePanelTests \
        UnifiedInspectorTests BlackboardTests MusicEditorTests MaterialGraphTests \
        SubgraphEditorTests ComponentInspectorTests AssetListInteractionTests ScopedHistoryTests \
        MaterialTableTests CompositionResourceWindowTests SourceMonitorTests AssetTreeTests \
        ScriptProjectTests ComponentDebugTests ConsoleTests IdeSyncTests InspectorFileTests)
exportFilter=$(printf 'FullyQualifiedName~%s|' \
        ComponentPipelineTests VectorScriptPipelineTests MaterialConsistencyTests \
        EditorToolPlanTests CompositionTextureVersionTests DrawVersionTests \
        CompositionInstanceTests WorkerProtocolTests)
dotnet test "$ui" -c Debug --no-restore -m:1 --filter "${desktopFilter%|}"
dotnet test Tests/NanoVideo.Scripting.Tests -c Debug --no-restore -m:1 --filter 'FullyQualifiedName~NanoVideo.Scripting.Tests'
dotnet test Tests/NanoVideo.Export.Tests -c Debug --no-restore -m:1 --filter "${exportFilter%|}"
```

## 原生窗口

[原生窗口探针](../../Tests/NanoVideo.Desktop.Ui.Tests/NativeVariantProbe.cs)打开 1600 × 1020 的工作台。将检查器宽度设为 264 逻辑像素，依次选择样式文件、图形片段和文字片段，检查文件名只显示一次、渲染顺序默认折叠、展开后可见参数、关联样式的下拉框保留所选项。组件面板宽 320 逻辑像素。第 0 帧的实时输出与「当前帧调试」同时显示 24，单位为 px，另核对 PID 和可用的 `Project.pdb` 路径。

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoVariantProbe=true
images=$(mktemp -d)
dotnet "$ui/bin/VariantProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll" "$images" --inspectors
printf '%s\n' "$images"
```

[文件切换和贴图测试](../../Tests/NanoVideo.Desktop.Ui.Tests/InspectorFileTests.cs)在 264 和 380 两种逻辑宽度轮换图片、视频、静音音频、无音符 MIDI、字体、样式、材质、时间线、图、C#、HLSL、包含文件、目录、未知类型和缺失文件，再检验混选与片段选择。每步核对标题，媒体预览核对对象 ID。整个切换过程保留未授权状态。原生截图按每逻辑像素 1 个输出像素保存。

在这两个宽度下，用 Avalonia 事件分别向特效实例的 `Textures.pattern` 投递音频与图片。橙色提示要求图片或视频，绿色提示允许引用。离开和拒绝都保留原工程。放下 `Card.png` 后断言实例覆盖生效、共享材质未被改写。固定检查器，再切换主面板到音频，固定窗仍显示该图片。可在 `inspector-drop.json` 核对实例、字段、来源、覆盖状态与资产 ID。

## Release 工作台对照

[工作台探针](../../Tests/NanoVideo.Desktop.Ui.Tests/NativeWorkbenchProbe.cs)对原生窗口与无头环境执行同一组操作。每次使用独立的工程、偏好设置和输出目录。

| 场景 | 每种环境的截图数 | 核对项 |
| --- | ---: | --- |
| `inspector` | 6 | 固定文字面板、驱动与关键帧 |
| `project` | 34 | 项目双栏、样式资产与片段正文切换、字符格式、锚点、控制台和菜单 |
| `components` | 4 | 节拍和组件绑定、章节工具预览与执行 |
| `source` | 12 | 素材与成片播放头独立、选段、失联项与浮窗 |

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoNativeCheck=true
probe="$ui/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
images=$(mktemp -d)
for mode in native headless
do
    for scene in inspector project components source
    do
        dotnet "$probe" "$images/$mode-$scene" "--$mode-$scene" || exit 1
    done
done
printf '%s\n' "$images"
```

工作台局部图按 2 倍比例保存。三语字符格式和锚点共 12 对局部图的尺寸及选中状态一致，原生与无头的像素存在差异。首次运行时显示器休眠，原生渲染计时器返回 `-6661`，短时保持显示器唤醒后四组原生场景均通过。

**未验证项。** 另在探针自己的 macOS 窗口投递 AppKit 鼠标事件。按下时左键状态为真，移动 17 次时均为假，系统没有启动拖放会话。原生窗口中的贴图提示与落下验证采用 Avalonia 拖放事件，物理鼠标按住、拖动、松手及跨窗拖动仍待验。本轮未实际附加 Rider 调试器，未验证 Windows 和 Linux 原生窗口。
