# 模板、节点组和资产包

[English](library.md) · 简体中文

在工作台的「模板与节点组」中搜索名称，按类型和来源筛选。可点击下方按钮、双击条目或按回车。新建工程默认使用空白时间线。模板列表只显示版本与当前工程格式相符的条目。旧版工程与模板不会自动转换或覆盖。

| 入口 | 使用结果 |
| --- | --- |
| 已打开工程，在「模板与节点组」选模板并点「新建时间轴」 | 当前工程新增一条时间轴，自动保存并切换到新画面。名称取自模板，重名时追加序号。 |
| 欢迎页或「文件 → 新建工程」选模板 | 创建完整工程，保留模板的全部时间轴、素材、图和脚本。未打开工程时，资源库的「从模板新建」也进入此窗口。 |
| 选节点组并点「插入节点组」 | 在已打开的特效图或子图中追加节点。也可拖到画布上指定位置。未打开图或当前图是只读预设时，插入命令不可用。 |

### 在已有工程中独立套用模板

「新建工程」中的分类默认收起。展开「视频特效」可选[两套片头和两套过场](../templates/README.zh-CN.md)，展开「音乐可视化」可选 8 套音乐模板。在已有工程中套用模板时，始终新建一条独立时间轴。原时间轴的片段、标记和选段保持原样。例如，在已有配乐的工程套用无声模板，新时间轴仍然无声。

复制以模板保存时选中的时间轴为起点，保留模板自身的画布、帧率、轨道、音频和 MIDI 片段、转场、标记、选段、动画时间模式、导出设置和显式采样绑定。嵌套合成及所需素材会分配新标识。未绑定的输入保持未绑定。已信任的工程在导入外部脚本前会请求确认。

只有当前版本、不依赖用户素材且不带自定义脚本的内置模板会自动渲染预览帧。内置模板可以用 `PreviewSeconds` 指定取帧时间，单位为整秒，默认值为 8。

## 安装模板并设置分类

macOS 的默认模板目录是 `~/Library/Application Support/NanoVideo/Library/Templates`，Windows 是 `%LOCALAPPDATA%\NanoVideo\Library\Templates`。如果[自定义了用户数据目录](mcp.zh-CN.md)，则使用该目录下的 `Library/Templates`。

1. 将完整的 v1 工程副本解压或复制到模板目录。每份模板单独一个文件夹，例如 `Library/Templates/冬日/冬日.nvproj`。文件夹名与工程文件名保持一致，保留 `Assets/` 和 `.meta` 文件。请使用实际文件和目录，避免符号链接。
2. 已经带有分类的模板可以直接使用。制作自己的模板时，在副本的 `.nvproj` 根对象里加入下面的可选字段，保留原有工程字段。
3. 重新打开「新建工程」，展开「视频特效 → 片头 → 冬季」即可选择「冬日」。安装更多模板时重复以上步骤即可，无需修改程序。

```json
{
  "TemplateCategory": ["VideoEffects", "片头", "冬季"],
  "TemplateOrder": 30,
  "TemplateHint": "替换镜头 A，再修改片头标题。"
}
```

- `TemplateCategory` 也可写成 `"VideoEffects/片头/冬季"`。首层的 `VideoEffects` 与 `MusicVisualization` 会跟随界面语言显示，其余自定义名称按原文显示。可以自定义顶层分类。未指定分类的模板保留在外层。
- 内置和个人模板按完整路径合并，同名子分类在不同父分类下各自独立。打开预选模板时只展开它所在的分支。
- `TemplateOrder` 为整数，同级模板按升序排列，未指定时排在最后。子分类按其中最小的排序值排列。`TemplateHint` 是个人模板的使用说明，按原文显示。
- 这些字段只用于模板列表。从模板创建的普通工程不会写入这些字段。个人模板不会自动渲染预览帧。

## 保存和复用

- 「保存模板」复制当前工程的全部素材。个人模板保留工程的所有时间线、特效图、共享子图、完整脚本库及片段时间，创建工程时复制模板内的素材。
- 「保存选区」递归收集选中节点引用的子图，保留脚本、参数、端口、分组和内部连线。选区包含 C# 节点时会一起收集普通辅助类。仅通过反射或代码间接使用的其他节点类可能需要另行导入。同一脚本在组内的多次引用共用一份副本，每次插入都会分配新的脚本标识。只收集显式绑定的素材，需要采样时可在特效实例中指定来源。导入时重新分配节点、分组和素材标识，并同步更新按接口节点标识建立的连线与参数。
- 个人资源保存在用户数据目录的 `Library/Templates` 和 `Library/NodeGroups`。每项资源有独立文件夹和相对素材路径。删除时确认所选资源和库内副本，不影响已创建的工程。
- 应用目录的 `Templates/Builtin/*.nvproj` 包含 12 份可直接打开的 v1 工程。`NodeGroups/Builtin/*.json` 使用独立的 `NodeGraph` 格式，可继续插入。转场预设位于 `Presets/Transitions/*.nvgraph`，从「项目」面板的「内置预设」区拖到切点。

## 把一个效果带到另一份工程

例如要在另一支视频里沿用随音乐变化的光晕，可以从图层提取可复用效果，或在「项目」中创建效果。把需要接收方指定的贴图、音乐和图层作为输入公开。

1. 在「项目」面板选中图、其他资产或目录，选择「导出资产包…」。勾选需要携带的依赖并核对内容。如果脚本动态选取素材，请在源码中[声明依赖](materials-and-styles.zh-CN.md#节点图与脚本)，并手动检查反射或动态路径可能遗漏的文件。
2. 在目标工程选择「导入资产包…」，或拖入 `.nvpackage`。按目录选择条目，检查目标路径、冲突、脚本和缺失依赖。遇到同一 GUID，可更新、跳过或导入独立副本。更新会影响原有引用。导入和更新均可通过工程历史撤销或重做。
3. 在目标图层放置效果，在检查器中为实例指定新作品的贴图、音乐控制器或目标图层。确认多个时刻的画面后保存。移走原工程和资产包后，已导入的资产保留在目标工程中。

分发前检查素材与字体授权，排查源码中的私人路径和凭据。导入不会授予脚本执行权限。收到含 C# 的包时先检查来源和代码。详见[资产包](asset-packages.zh-CN.md)。

## 维护与测试

[Templates 模块](../src/NanoVideo.Templates/Library)提供 `BuiltinLibrary`、`LibraryEntry`、`TimelineTemplate` 和 `LibraryCatalog`。`LibraryCatalog` 负责资源读写和依赖收集。`LibraryView` 通过 `SetContext` 更新工程及画布选区，`AttachDropTarget` 注册目标画布。模板按工程状态分流到 `CreateProject` 或 `CreateTimeline`，后者使用同一份 `TimelineTemplate` 检查脚本并导入。节点组按变更范围调用 `GraphChanged` 或 `ProjectChanged`。

运行 `dotnet test tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~Library` 验证跨工程复用、素材依赖与文件保护。运行 `dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~LibraryTests` 验证无头窗口中的工程模板和节点组按钮。

将测试筛选改为 `FullyQualifiedName~AssetPackage`，分别运行 `tests/NanoVideo.Application.Tests`、`tests/NanoVideo.Desktop.Ui.Tests` 和 `tests/NanoVideo.Export.Tests`，可验证资产包依赖、冲突与回滚、窗口交互及[独立输出](export.zh-CN.md#输出从其他工程导入的效果)。
