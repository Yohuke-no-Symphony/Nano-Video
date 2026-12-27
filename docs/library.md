# 模板和节点组

在工作台的「模板与节点组」中搜索名称，按类型和来源筛选。选中模板后使用「从模板新建」，选中节点组后使用「插入节点组」，也可双击使用。将节点组拖到节点画布时，放置位置按当前缩放和平移换算。

在新建工程窗口选中内置模板时，工作台使用无素材状态下的第 8 秒画面生成静音缩略图。选好主音轨即可创建。个人模板不会自动运行缩略图预览。

## 保存和复用

- 「保存模板」复制当前工程的全部素材，包括原来链接的外部文件。个人模板保留工程的时间轴、共享子图、完整脚本库、主音轨和偏移，创建工程时复制模板内的素材。
- 「保存选区」递归收集选中节点引用的子图，保留脚本、参数、端口、分组和内部连线。选区包含 C# 节点时会一起收集普通辅助类。仅通过反射或代码间接使用的其他节点类可能需要另行导入。同一脚本在组内的多次引用共用一份副本，每次插入都会分配新的脚本标识。只收集显式绑定的素材，未绑定的输入继续跟随目标工程。导入时重新分配节点、分组和素材标识，保留端口 ID。目标工程的主音轨不变。
- 个人资源保存在用户数据目录的 `Library/Templates` 和 `Library/NodeGroups`。每项资源有独立文件夹和相对素材路径。删除时确认所选资源和库内副本，不影响已创建的工程。
- 内置资源从应用目录的 `Templates/Builtin/*.vmusic` 和 `NodeGroups/Builtin/*.json` 加载。内置模板使用 `ProjectDocument`，内置节点组使用 `NodeGraph`。内置项只读，用户自行绑定素材，资源库不会执行脚本。

## 维护与测试

`LibraryCatalog` 负责资源读写、素材收集和实例化。`LibraryView` 提供使用、删除、保存和拖动入口。通过 `SetContext` 更新工程及画布选区，`AttachDropTarget` 注册目标画布。模板调用 `TemplateRequested`，单纯的图变更调用 `GraphChanged`。导入素材或目录归属时调用 `ProjectChanged`，避免丢失脚本子目录。

运行 `dotnet test Tests/VisualMusic.Application.Tests -c Release --filter FullyQualifiedName~LibraryRoundTripTests` 验证跨工程复用、素材依赖与文件保护。运行 `dotnet test Tests/VisualMusic.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~LibraryTests` 验证无头窗口中的工程模板和节点组按钮。
