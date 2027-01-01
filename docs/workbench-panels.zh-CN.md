# 工作台面板与 AXAML

[English](workbench-panels.md) · 简体中文 · [开发者指南](development.zh-CN.md) · [编辑器窗口](editor-windows.zh-CN.md)

## 布局、绑定与样式范围

桌面视图使用 Avalonia 编译标记。绑定模型的视图或条目模板声明 `x:DataType`。面板停靠位置变化时沿用原工具的模型。草稿与命令绑定至 ViewModel，指针捕获、键盘焦点和宿主生命周期交给视图。目录或脚本可以在运行时决定字段数量和类型。控制器选择模板，提供字段编辑器与操作。[WorkbenchTemplates.axaml](../src/NanoVideo.Desktop/Workbench/WorkbenchTemplates.axaml) 统一定义可复用的页面、分组、字段行、关键帧与操作区布局。

[App.axaml](../src/NanoVideo.Desktop/App.axaml) 加载模板字典与 [WorkbenchTheme.axaml](../src/NanoVideo.Desktop/Workbench/WorkbenchTheme.axaml)。主题引入 [Inspector.Styles.axaml](../src/NanoVideo.Desktop/Workbench/Inspector.Styles.axaml)、[Playback.Styles.axaml](../src/NanoVideo.Desktop/Timeline/Playback.Styles.axaml)、[Graph.Styles.axaml](../src/NanoVideo.Desktop/NodeEditor/Graph.Styles.axaml) 和 [Code.Styles.axaml](../src/NanoVideo.Desktop/CodeEditing/Code.Styles.axaml)。首选项使用 [SettingsStyles.axaml](../src/NanoVideo.Desktop/Workbench/Preferences/SettingsStyles.axaml)。样式选择器按控件类型或样式类限定范围，通过 `DynamicResource` 使用 `WorkbenchMuted`、`WorkbenchAccent` 等主题画刷。单个面板的覆盖样式和资源放在该面板根节点。翻译标签和自动化名称使用 `NV.*` 资源或 `UiLanguage.Bind`。

## 共用控件

沿命令或选择追踪到控制器、视图模型和实际宿主，包含固定与浮动检查器。校验与撤销沿用已有编辑流程。复用控件通过具名根节点绑定自身属性，让内容继承调用方的数据上下文。

| 需求 | 控件与行为 |
| --- | --- |
| 调整相邻面板大小 | 将 [WorkbenchSplitter](../src/NanoVideo.Desktop/Workbench/WorkbenchSplitter.cs) 放入独立的 `Auto` 列或行。左右分栏用 `ResizeDirection="Columns"`，上下分栏用 `Rows`。编辑器在 1 DIP 细线两侧保留总宽 7 DIP 的拖动区域。Dock 共用[分隔条模板](../src/NanoVideo.Desktop/Workbench/Splitter.Styles.axaml)，自行管理尺寸与拖动预览。 |
| 引用项目资产、轨道或片段 | [对象引用字段](object-fields.zh-CN.md)的选择与拖放共用类型检查，时间轴引用限于当前时间轴。 |
| 折叠一组字段 | [InspectorSection](../src/NanoVideo.Desktop/Workbench/InspectorSection.axaml) 可用于 AXAML 和动态面板。整行标题独立切换本节，方向键 ← 收起、→ 展开，保留草稿与焦点反馈。外部需要持久化时订阅 `ExpansionChanged`。无关操作放在切换区域外。 |
| 编辑组件 | [InspectorCard](../src/NanoVideo.Desktop/Workbench/InspectorCard.axaml) 承载组件实例的启用状态和操作。排序后保留实例身份与展开状态。用 `InspectorRow` 排列标签、字段和操作。 |
| 编辑画布尺寸 | [CanvasSizeEditor](../src/NanoVideo.Desktop/Workbench/CanvasSizeEditor.axaml) 复用向量编辑器。将 `PixelWidth`、`PixelHeight` 双向绑定到文本草稿。各语言均显示 X、Y，保留宽高的无障碍名称。交换与预设放在字段旁，拖动尺寸每步两像素。 |
| 编辑动画值 | 参考 [VectorInspector](../src/NanoVideo.Desktop/Studio/StudioController.VectorInspector.cs) 和 `NumericDragLabel`，保留精度、轴顺序和字段各自的范围。无效草稿不能写入模型或产生撤销记录。 |
| 新增偏好设置或菜单 | 用 [SettingsSection](../src/NanoVideo.Desktop/Workbench/Preferences/SettingsSection.axaml) 提供可用键盘访问的帮助，标准对话框用 `WindowHeader.Attach`，菜单命令用 `WorkbenchMenu` 和 `WorkbenchIcon`。 |

沿用宿主的紧凑尺寸与 `tool`、`flat`、`primary` 样式类。检查悬停、选中、焦点和禁用状态。纯图标控件提供本地化提示和自动化名称。用户命名保持原样。用三种语言验证窄窗口布局。

### 编辑器控件标准

骨骼、动作、状态机、时序以及工程扩展窗口共用这套规范。新增面板先选现有控件。确实缺少一种交互时，在工作台实现并用独立测试覆盖，再开放给工程 AXAML。内置控件放在 [Workbench](../src/NanoVideo.Desktop/Workbench/)，工程扩展可用的标签见[编辑器窗口](editor-windows.zh-CN.md)。

| 场景 | 标准用法 |
| --- | --- |
| 视图与工具栏 | 视图根节点采用 `Classes="editorPanel"`。工具按钮用 `Button.tool`、16 DIP 的 `WorkbenchIcon`、本地化提示与自动化名称。按钮尺寸 `EditorToolSize` 为 28 DIP。长期操作和危险操作分别用明确文字和菜单。 |
| 标签页和滚动 | 横向 `TabControl` 使用 `Classes="workbenchTabs"` 复用工作台标签页样式。编辑器滚动容器用 `EditorScrollInset` 为收起的滚动条留出空间。 |
| 数值编辑 | 横向拖动字段标题或轴标签调整数值。无标题的字段可以在未聚焦时直接拖动数字。单击输入，Esc 取消。 |
| 资产文件名 | 「偏好设置 → 常规 → 素材 → 显示文件扩展名」控制工程面板、引用字段和骨骼动画编辑器的显示。路径、ID、文件搜索和重命名输入保留原值。 |
| 字段与分组 | 用 `InspectorRow` 对齐标签与内容，保持标题间距 `EditorCaptionGap` 6 DIP。用 `InspectorSection` 收纳次要属性。控件间距 `EditorGap` 4 DIP，列表行高下限 `EditorRowHeight` 26 DIP，标签 12 DIP。狭窄时字段换行或分栏改为上下布局。 |
| 数字与向量 | 单值用 `ScalarEditor`，向量用 `VectorEditor`。指定合法范围、拖动步长和整数约束。静态显示可缩短，编辑、拖动和保存保留原始精度。输入回车或失焦提交。拖动在 `DragStarted` 建立快照，预览期间不刷撤销栈，`DragFinished` 提交一次或还原。 |
| 列表行 | 与工程资产树共用透明底、`WorkbenchListHover` 悬停和 `WorkbenchListSelection` 选中背景。图标、名称、辅助数值分列。名称超长时省略并显示完整提示。键盘焦点用强调色边框，同一父项下叶节点预留展开箭头位置。 |
| 用户可以决定顺序的列表 | 首选 `EditableList`，统一行首手柄、插入线和列表底部的加减操作。需要自定义层级、多选或独立工具栏时，组合 `ReorderList` 和 `ListActions`。禁止用成对的上移、下移按钮排序。列表顺序由时间、名称等数据决定时隐藏手柄，编辑对应数据。 |
| 画布与反馈 | AXAML 绑定动态资源，自绘控件用 `WorkbenchPalette` 获取背景、表面、边框、选区、强调色与文字色。手柄、命中区和插入反馈保持同步，避免占用行内复选框或展开按钮。 |

选中行使用 5 DIP 圆角和 1 DIP 主题描边，背景与描边独立于内容布局，切换选择不能挤动字段。复杂行用编译绑定的 `ItemTemplate` 组合图标、开关、数值或按钮，排序仅从手柄开始。内置列表用 `EditorListDrop.Attach` 校验工程引用。先预览可接受的目标，释放时按稳定 ID 一次提交。目标索引 -1 表示列表空白处。行替换、空白新增和排序分别处理。工程脚本可用 [`dropExtensions`](editor-windows.zh-CN.md) 限定资产扩展名。

排序只在释放时触发 `Reordered(from, to)`。两个参数分别是源行索引和移动后的最终索引。ViewModel 按拖动前的稳定 ID 处理筛选、层级、多选和锁定，保留选中项及相对顺序。越界、无变化、Esc 和丢失捕获都不落盘。聚焦列表行时可用 Alt/Option + ↑ 或 ↓。测试应包含首尾移动、跨组限制、撤销、主题和窄面板。

### 编译型桌面视图中的向量字段

下例采用 [RigTarget](../src/NanoVideo.Desktop/Rigs/RigTarget.axaml) 的写法，不可变坐标和编辑事务由 ViewModel 管理。

```xml
<wb:InspectorRow xmlns:wb="using:NanoVideo.Desktop.Workbench" Title="{Binding Title}">
  <wb:VectorEditor X="{Binding Value.X, Mode=OneWay}" Y="{Binding Value.Y, Mode=OneWay}"
                   Step="0.25" PreviewCommand="{Binding Preview}"
                   CommitCommand="{Binding Commit}" CancelCommand="{Binding Cancel}"/>
</wb:InspectorRow>
```

* `InspectorRow.Title` 提供标签和辅助功能名称，子内容对应可绑定的 `Editor`。空间不足时标签、编辑器和操作可以分行。`InspectorSection` 支持绑定 `Title`、`Body` 和双向 `IsExpanded`。
* `VectorEditor` 的 `X` 和 `Y` 必须是有限数，`Step` 为正数。两个坐标默认双向绑定，适合可写草稿。如上例由命令负责提交时，使用单向绑定。每条命令收到 Avalonia `Point`。拖动标签预览临时坐标，松开后仅提交一次有变更的值。Esc、失去捕获或移出视图会取消拖动。直接输入时按 Enter 或失焦提交。
* 已有的二至四维字段继续传入各自的文本框与校验规则。画布尺寸在对话框校验前保留输入中的草稿。拖动预览共用同一套指针处理逻辑。
* 工程编辑器标记使用宿主注册的控件和属性。编译型桌面控件可公开额外成员，工程标记仅能使用允许的类型和成员。画面文字样式资源继续使用 `.nvstyle`。

## 面板入口与回归清单

下表按面板入口列出布局和相关测试。变更时逐项检查交互，并覆盖窄窗口、切换语言、键盘焦点与取消后重新进入。`TimelineBoard`、`SkiaFrameView`、`GraphCanvas`、`RigCanvas` 及源监视器等专用控件保留 C# 绘制与命中测试。动态弹出菜单项和快捷键绑定依据当前选择和命令目录生成。

| 入口 | AXAML | 检查动作 | 相关测试 |
| --- | --- | --- | --- |
| 主窗口、菜单和快捷键 | [MainWindow](../src/NanoVideo.Desktop/Views/MainWindow.axaml), [WindowHeader](../src/NanoVideo.Desktop/Workbench/WindowHeader.axaml) | 快捷键发往当前工具，输入框保有焦点，原生标题栏按钮可用。 | [MainWindow](../tests/NanoVideo.Desktop.Ui.Tests/MainWindowTests.cs), [WorkbenchMenu](../tests/NanoVideo.Desktop.Ui.Tests/WorkbenchMenuTests.cs) |
| 停靠、浮窗和布局 | [ToolLayout](../src/NanoVideo.Desktop/Workbench/ToolLayout.axaml), [FloatingWorkbenchWindow](../src/NanoVideo.Desktop/Workbench/FloatingWorkbenchWindow.axaml), [LayoutNameDialog](../src/NanoVideo.Desktop/Workbench/LayoutNameDialog.axaml) | 一起迁移 Body、Footer、Preview，检查焦点、草稿、阻止关闭与标签恢复。 | [WorkbenchLayout](../tests/NanoVideo.Desktop.Ui.Tests/WorkbenchLayoutTests.cs), [InspectorWorkbench](../tests/NanoVideo.Desktop.Ui.Tests/InspectorWorkbenchTests.cs) |
| 主 Inspector 和固定 Inspector | [InspectorHeader](../src/NanoVideo.Desktop/Workbench/InspectorHeader.axaml), [InspectorHeading](../src/NanoVideo.Desktop/Workbench/InspectorHeading.axaml), [InspectorSection](../src/NanoVideo.Desktop/Workbench/InspectorSection.axaml), [InspectorCard](../src/NanoVideo.Desktop/Workbench/InspectorCard.axaml) | 检查 InspectorMenu、InspectorSectionToggle、左右方向键、启用开关、排序与固定。旧 Effects 页签映射至 Properties。 | [ComponentHeader](../tests/NanoVideo.Desktop.Ui.Tests/ComponentHeaderTests.cs), [UnifiedInspector](../tests/NanoVideo.Desktop.Ui.Tests/UnifiedInspectorTests.cs) |
| 字段编辑 | [InspectorRow](../src/NanoVideo.Desktop/Workbench/InspectorRow.axaml), [VectorEditor](../src/NanoVideo.Desktop/Workbench/VectorEditor.axaml), [CanvasSizeEditor](../src/NanoVideo.Desktop/Workbench/CanvasSizeEditor.axaml) | 检查 X/Y 自动化名称、捕获拖动、Esc、Enter、失焦、无效草稿与单次撤销。 | [PanelBinding](../tests/NanoVideo.Desktop.Ui.Tests/PanelBindingTests.cs), [VectorInspector](../tests/NanoVideo.Desktop.Ui.Tests/VectorInspectorTests.cs), [InspectorAlignment](../tests/NanoVideo.Desktop.Ui.Tests/InspectorAlignmentTests.cs) |
| 引用、媒体与颜色 | [AssetReferencePicker](../src/NanoVideo.Desktop/Workbench/AssetReferencePicker.axaml), [AssetSelectionWindow](../src/NanoVideo.Desktop/Assets/AssetSelectionWindow.axaml), [InspectorMediaPreview](../src/NanoVideo.Desktop/Assets/InspectorMediaPreview.axaml), [ColorDialog](../src/NanoVideo.Desktop/Colors/ColorDialog.axaml) | 检查拖入与选择、预览、取消，以及替换后释放媒体。 | [ReferenceSelection](../tests/NanoVideo.Desktop.Ui.Tests/ReferenceSelectionTests.cs), [ColorPicker](../tests/NanoVideo.Desktop.Ui.Tests/ColorPickerTests.cs) |
| 选择组件与跟踪 | [ComponentBrowser](../src/NanoVideo.Desktop/Workbench/ComponentBrowser.axaml), [ComponentTraceView](../src/NanoVideo.Desktop/Workbench/ComponentTraceView.axaml) | 筛选、选择组件，查看错误并恢复默认表单。 | [ComponentInspector](../tests/NanoVideo.Desktop.Ui.Tests/ComponentInspectorTests.cs), [ComponentDebug](../tests/NanoVideo.Desktop.Ui.Tests/ComponentDebugTests.cs), [InspectorApi](../tests/NanoVideo.Desktop.Ui.Tests/InspectorApiTests.cs) |
| 文字和样式 | [StyleScopeView](../src/NanoVideo.Desktop/Studio/StyleScopeView.axaml), [StyleSampleView](../src/NanoVideo.Desktop/Studio/StyleSampleView.axaml), [TextFormatBar](../src/NanoVideo.Desktop/Workbench/TextFormatBar.axaml), [TextAnchorPicker](../src/NanoVideo.Desktop/Workbench/TextAnchorPicker.axaml), [TextTimingView](../src/NanoVideo.Desktop/Timeline/TextTimingView.axaml) | 检查 StyleContent、混合格式、方向键、作用范围、覆盖与时序。 | [StylePanel](../tests/NanoVideo.Desktop.Ui.Tests/StylePanelTests.cs), [PrimaryContentInspector](../tests/NanoVideo.Desktop.Ui.Tests/PrimaryContentInspectorTests.cs) |
| 材质与着色器 | [MaterialCompositionView](../src/NanoVideo.Desktop/Studio/MaterialCompositionView.axaml), [MaterialInstanceCard](../src/NanoVideo.Desktop/Studio/MaterialInstanceCard.axaml), [MaterialParameterRow](../src/NanoVideo.Desktop/Studio/MaterialParameterRow.axaml), [MaterialRecoveryRow](../src/NanoVideo.Desktop/Studio/MaterialRecoveryRow.axaml), [ShaderSelectionWindow](../src/NanoVideo.Desktop/Studio/ShaderSelectionWindow.axaml) | 编辑实例，沿连线跳转，恢复覆盖并找回缺失引用。 | [MaterialInstanceCard](../tests/NanoVideo.Desktop.Ui.Tests/MaterialInstanceCardTests.cs), [MaterialRecovery](../tests/NanoVideo.Desktop.Ui.Tests/MaterialRecoveryTests.cs), [ShaderInspector](../tests/NanoVideo.Desktop.Ui.Tests/ShaderInspectorTests.cs) |
| 驱动、绑定和烘焙 | [DriverStackView](../src/NanoVideo.Desktop/Studio/DriverStackView.axaml), [DriverEditorView](../src/NanoVideo.Desktop/Studio/DriverEditorView.axaml), [DriverValueEditor](../src/NanoVideo.Desktop/Studio/DriverValueEditor.axaml), [BakeRangeView](../src/NanoVideo.Desktop/Studio/BakeRangeView.axaml), [BakeKeyView](../src/NanoVideo.Desktop/Studio/BakeKeyView.axaml), [VariableBindingView](../src/NanoVideo.Desktop/Studio/VariableBindingView.axaml), [VariablePicker](../src/NanoVideo.Desktop/Studio/VariablePicker.axaml), [TimelineVariableHeader](../src/NanoVideo.Desktop/Studio/TimelineVariableHeader.axaml) | 检查 DriverApply、向量维度、通道选择、区间错误与撤销。 | [DriverInspector](../tests/NanoVideo.Desktop.Ui.Tests/DriverInspectorTests.cs), [BakeInspector](../tests/NanoVideo.Desktop.Ui.Tests/BakeInspectorTests.cs), [TimelineBlackboard](../tests/NanoVideo.Desktop.Ui.Tests/TimelineBlackboardTests.cs) |
| 工程资源和库 | [AssetTreeView](../src/NanoVideo.Desktop/Assets/AssetTreeView.axaml), [LibraryView](../src/NanoVideo.Desktop/Library/LibraryView.axaml) | 在窄面板中搜索、切换目录、新建、拖放与取消。 | [AssetTree](../tests/NanoVideo.Desktop.Ui.Tests/AssetTreeTests.cs), [AssetGrid](../tests/NanoVideo.Desktop.Ui.Tests/AssetGridTests.cs), [Library](../tests/NanoVideo.Desktop.Ui.Tests/LibraryTests.cs) |
| 源监视器 | [SourcePreviewView](../src/NanoVideo.Desktop/Source/SourcePreviewView.axaml), [SubclipBrowser](../src/NanoVideo.Desktop/Source/SubclipBrowser.axaml) | 检查 SourceScope 选帧、缩放、入出点以及插入和覆盖。 | [SourceMonitor](../tests/NanoVideo.Desktop.Ui.Tests/SourceMonitorTests.cs), [SourcePlacementUi](../tests/NanoVideo.Desktop.Ui.Tests/SourcePlacementUiTests.cs) |
| 预览 | [PreviewPanel](../src/NanoVideo.Desktop/Timeline/PreviewPanel.axaml), [CanvasTextEditor](../src/NanoVideo.Desktop/Timeline/CanvasTextEditor.axaml), [TransportBar](../src/NanoVideo.Desktop/Timeline/TransportBar.axaml) | 检查 PreviewPlay、PreviewTime、PreviewQuality、手柄、画布文字输入与重试。 | [PreviewEdit](../tests/NanoVideo.Desktop.Ui.Tests/PreviewEditTests.cs), [PreviewFrameRateMenu](../tests/NanoVideo.Desktop.Ui.Tests/PreviewFrameRateMenuTests.cs) |
| 时间线 | [TimelinePanel](../src/NanoVideo.Desktop/Timeline/TimelinePanel.axaml), [TimelineSummary](../src/NanoVideo.Desktop/Timeline/TimelineSummary.axaml), [TimelineSettingsView](../src/NanoVideo.Desktop/Timeline/TimelineSettingsView.axaml), [TransportBar](../src/NanoVideo.Desktop/Timeline/TransportBar.axaml) | 检查 TimelinePlay、TimelineRuler、TimelineBoard、Markers、Playhead，执行缩放、选帧、选键并返回上级。 | [TimelinePanel](../tests/NanoVideo.Desktop.Ui.Tests/TimelinePanelTests.cs), [TimelineKeySelection](../tests/NanoVideo.Desktop.Ui.Tests/TimelineKeySelectionTests.cs), [NestedTimelineInteraction](../tests/NanoVideo.Desktop.Ui.Tests/NestedTimelineInteractionTests.cs) |
| 节点图 | [GraphEditorView](../src/NanoVideo.Desktop/NodeEditor/GraphEditorView.axaml), [GraphNavigator](../src/NanoVideo.Desktop/NodeEditor/GraphNavigator.axaml), [GraphBranch](../src/NanoVideo.Desktop/NodeEditor/GraphBranch.axaml), [NodePalette](../src/NanoVideo.Desktop/NodeEditor/NodePalette.axaml), [GraphBlackboardView](../src/NanoVideo.Desktop/NodeEditor/GraphBlackboardView.axaml) | 聚焦 SearchBox，用方向键和 Enter 选节点，重连端口并将焦点还给 GraphCanvas。 | [NodeEditor](../tests/NanoVideo.Desktop.Ui.Tests/NodeEditorTests.cs), [SubgraphEditor](../tests/NanoVideo.Desktop.Ui.Tests/SubgraphEditorTests.cs), [VectorBlackboard](../tests/NanoVideo.Desktop.Ui.Tests/VectorBlackboardTests.cs) |
| 代码和控制台 | [CodeEditorView](../src/NanoVideo.Desktop/CodeEditing/CodeEditorView.axaml), [CodePortPanel](../src/NanoVideo.Desktop/CodeEditing/CodePortPanel.axaml), [ConsoleView](../src/NanoVideo.Desktop/Diagnostics/ConsoleView.axaml) | 检查 ScriptSource、TogglePorts、NextDiagnostic、草稿、补全与错误跳转。 | [CodeEditor](../tests/NanoVideo.Desktop.Ui.Tests/CodeEditorTests.cs), [VectorCodeEditor](../tests/NanoVideo.Desktop.Ui.Tests/VectorCodeEditorTests.cs), [Console](../tests/NanoVideo.Desktop.Ui.Tests/ConsoleTests.cs) |
| 启动与关于 | [WelcomeWindow](../src/NanoVideo.Desktop/Startup/WelcomeWindow.axaml), [NewProjectDialog](../src/NanoVideo.Desktop/Startup/NewProjectDialog.axaml), [AboutWindow](../src/NanoVideo.Desktop/Views/AboutWindow.axaml) | 聚焦 ProjectName，切换模板分组，检查 Submit、取消和副本错误。 | [WelcomeFlow](../tests/NanoVideo.Desktop.Ui.Tests/WelcomeFlowTests.cs), [ProjectDialog](../tests/NanoVideo.Desktop.Ui.Tests/ProjectDialogTests.cs), [AboutWindow](../tests/NanoVideo.Desktop.Ui.Tests/AboutWindowTests.cs) |
| 首选项和项目设置 | [设置开发指南](settings.zh-CN.md), [SettingsNavigation](../src/NanoVideo.Desktop/Workbench/Settings/SettingsNavigation.cs), [PreferencesWindow](../src/NanoVideo.Desktop/Workbench/Preferences/PreferencesWindow.axaml), [SettingsSection](../src/NanoVideo.Desktop/Workbench/Preferences/SettingsSection.axaml), [ShortcutKeycaps](../src/NanoVideo.Desktop/Workbench/Preferences/ShortcutKeycaps.axaml), [McpSettingsView](../src/NanoVideo.Desktop/Workbench/Preferences/Mcp/McpSettingsView.axaml), [ProjectSettingsWindow](../src/NanoVideo.Desktop/Workbench/ProjectSettings/ProjectSettingsWindow.axaml) | 检查快捷键录制、主题预览、应用、取消、MCP 配置与工程范围。 | [WorkbenchPreferences](../tests/NanoVideo.Desktop.Ui.Tests/WorkbenchPreferencesTests.cs), [McpSettings](../tests/NanoVideo.Desktop.Ui.Tests/McpSettingsTests.cs), [ProjectSettings](../tests/NanoVideo.Desktop.Ui.Tests/ProjectSettingsTests.cs), [CustomSettings](../tests/NanoVideo.Desktop.Ui.Tests/CustomSettingsTests.cs) |
| 音乐与轨道 | [MusicEditorWindow](../src/NanoVideo.Desktop/Music/MusicEditorWindow.axaml), [MusicReplacementWindow](../src/NanoVideo.Desktop/Music/MusicReplacementWindow.axaml), [TrackGroupWindow](../src/NanoVideo.Desktop/Scenes/TrackGroupWindow.axaml), [TrackGroupView](../src/NanoVideo.Desktop/Scenes/TrackGroupView.axaml) | 检查节拍选择、音乐替换、轨道分组、应用与取消。 | [MusicEditor](../tests/NanoVideo.Desktop.Ui.Tests/MusicEditorTests.cs), [MusicReplacementWindow](../tests/NanoVideo.Desktop.Ui.Tests/MusicReplacementWindowTests.cs), [TrackGroup](../tests/NanoVideo.Desktop.Ui.Tests/TrackGroupTests.cs) |
| 合成和效果 | [CompositionResourceWindow](../src/NanoVideo.Desktop/Compositions/CompositionResourceWindow.axaml), [CompositionExposureView](../src/NanoVideo.Desktop/Studio/CompositionExposureView.axaml), [CompositionFieldPicker](../src/NanoVideo.Desktop/Studio/CompositionFieldPicker.axaml), [CompositionLinkView](../src/NanoVideo.Desktop/Studio/CompositionLinkView.axaml), [SavedGeneratorView](../src/NanoVideo.Desktop/Studio/SavedGeneratorView.axaml), [SavedOverridesView](../src/NanoVideo.Desktop/Studio/SavedOverridesView.axaml), [LayerEffectEditorWindow](../src/NanoVideo.Desktop/Effects/LayerEffectEditorWindow.axaml), [EffectInputsView](../src/NanoVideo.Desktop/Studio/EffectInputsView.axaml) | 公开属性、选择关联并检查无效输入与取消后的恢复。 | [CompositionField](../tests/NanoVideo.Desktop.Ui.Tests/CompositionFieldTests.cs), [CompositionResourceWindow](../tests/NanoVideo.Desktop.Ui.Tests/CompositionResourceWindowTests.cs), [LayerEffectWindow](../tests/NanoVideo.Desktop.Ui.Tests/LayerEffectWindowTests.cs) |
| 输出版本与变体 | [OutputVersionWindow](../src/NanoVideo.Desktop/Variants/OutputVersionWindow.axaml), [VariantUpdateWindow](../src/NanoVideo.Desktop/Variants/VariantUpdateWindow.axaml), [VariantCreateView](../src/NanoVideo.Desktop/Studio/VariantCreateView.axaml), [VariantRecoveryView](../src/NanoVideo.Desktop/Studio/VariantRecoveryView.axaml) | 对比变体，创建副本、处理冲突并重新选择丢失的源。 | [StudioVariant](../tests/NanoVideo.Desktop.Ui.Tests/StudioVariantTests.cs), [VariantUpdate](../tests/NanoVideo.Desktop.Ui.Tests/VariantUpdateTests.cs) |
| 资产包和审查 | [AssetPackageWindow](../src/NanoVideo.Desktop/Assets/Packages/AssetPackageWindow.axaml), [EditorReviewWindow](../src/NanoVideo.Desktop/ScriptProjects/EditorReviewWindow.axaml), [ReviewView](../src/NanoVideo.Desktop/Studio/ReviewView.axaml) | 检查依赖、目标位置、代码审查、失败恢复与取消。 | [AssetPackageWindow](../tests/NanoVideo.Desktop.Ui.Tests/AssetPackageWindowTests.cs), [EditorReview](../tests/NanoVideo.Desktop.Ui.Tests/EditorReviewTests.cs) |
| 任务和导出 | [TaskCenterView](../src/NanoVideo.Desktop/Tasks/TaskCenterView.axaml), [TaskProgressView](../src/NanoVideo.Desktop/Tasks/TaskProgressView.axaml), [ExportWindow](../src/NanoVideo.Desktop/Workbench/Export/ExportWindow.axaml), [ExportOptionsView](../src/NanoVideo.Desktop/Workbench/Export/ExportOptionsView.axaml), [HardwareSelector](../src/NanoVideo.Desktop/Workbench/Export/HardwareSelector.axaml) | 检查取消、恢复、尺寸与帧率覆盖以及硬件选择。 | [TaskCenter](../tests/NanoVideo.Desktop.Ui.Tests/TaskCenterTests.cs), [ExportOptions](../tests/NanoVideo.Desktop.Ui.Tests/ExportOptionsTests.cs) |
| 命名、选择和确认 | [NameDialog](../src/NanoVideo.Desktop/Studio/NameDialog.axaml), [PickerDialog](../src/NanoVideo.Desktop/Studio/PickerDialog.axaml), [FormDialog](../src/NanoVideo.Desktop/Studio/FormDialog.axaml) | 聚焦 Input，切换语言后保持选择与草稿，检查 Accept、Cancel 和关闭。 | [PanelBinding](../tests/NanoVideo.Desktop.Ui.Tests/PanelBindingTests.cs), [StudioVariant](../tests/NanoVideo.Desktop.Ui.Tests/StudioVariantTests.cs) |
| 骨骼编辑 | [RigEditorWindow](../src/NanoVideo.Desktop/Rigs/RigEditorWindow.axaml), [RigInspector](../src/NanoVideo.Desktop/Rigs/RigInspector.axaml), [RigTarget](../src/NanoVideo.Desktop/Rigs/RigTarget.axaml), [RigMappingDialog](../src/NanoVideo.Desktop/Rigs/RigMappingDialog.axaml), [RigRecovery](../src/NanoVideo.Desktop/Rigs/RigRecovery.axaml) | 通过画布与向量字段移动目标，检查姿态、取消与插入关键帧。 | [RigEditor](../tests/NanoVideo.Desktop.Ui.Tests/RigEditorTests.cs) |
| [动作与状态机](rig-animation.zh-CN.md) | [RigAnimatorWindow](../src/NanoVideo.Desktop/Rigs/RigAnimatorWindow.axaml) | 编辑动作关键帧，叠加动画层，预览定时过渡，将已保存的资产应用到片段。 | [RigAnimator](../tests/NanoVideo.Desktop.Ui.Tests/RigAnimatorTests.cs) |
| 编辑器窗口和扩展 | [EditorWindowPane](../src/NanoVideo.Desktop/Editors/EditorWindowPane.axaml), [DesktopExtensionRegistry](../src/NanoVideo.Desktop/Extensions/DesktopExtensionRegistry.cs) | 检查标签生命周期、宿主授权、回退和工程样式隔离。 | [EditorWindow](../tests/NanoVideo.Desktop.Ui.Tests/EditorWindowTests.cs), [EditorAssetPlan](../tests/NanoVideo.Desktop.Ui.Tests/EditorAssetPlanTests.cs) |

## 验证命令

准备好原生依赖后，在仓库根目录执行。原生探针使用新的截图目录并自动关闭自己打开的窗口。

```sh
dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~PanelBindingTests
dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
probe=tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll
dotnet "$probe" "$(mktemp -d)"
dotnet "$probe" "$(mktemp -d)" --native-stack
dotnet "$probe" "$(mktemp -d)" --headless-stack
dotnet "$probe" "$(mktemp -d)" --headless-imports
dotnet "$probe" "$(mktemp -d)" --native-imports
dotnet "$probe" "$(mktemp -d)" --native-output
dotnet "$probe" "$(mktemp -d)" --native-text-timing
```

比较两个版本时保持构建模式、运行时、探针模式、测试数据与显示缩放一致，记录每版耗时、峰值驻留内存和截图。重复测量后再判断性能变化。默认原生探针抽查三种语言，stack 模式检查组件面板。跨显示器移动、物理键盘快捷键、输入法和其他操作系统需单独验收。
