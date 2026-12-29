# NanoVideo MCP 工具调用指南

先完成[本机连接和客户端注册](mcp.md)。当前版本提供 37 个工具，`apply_edits` 包含 31 种操作。连接其他版本时，以 `tools/list` 和目标桌面的 `capabilities` 为准。以下 JSON 都是 `tools/call` 的 `arguments`，示例 ID、修订号和路径需换成当前会话返回的值。

## 一次改两行标题

1. 用 `list_projects` 按完整路径定位工程，记下 `instanceId`、`windowId`、`projectId`、`revision`。先读 `get_creation_requirements`，创作要求变化时重读。这里的要求仅描述内容偏好。
2. 用 `list_timelines` 和 `list_clips` 确认两个文字片段属于同一作品。若两个作品共用片头，修改片头源会影响两者。只改一处时先查外层片段的 `instancePath` 和可覆盖字段。
3. 向 `apply_edits` 传下列参数。检查 `changed`、`affectedIds` 与按顺序返回的 `results`。预检时 `committed` 为假，工作台、历史和工程文件保持原状。

```json
{
  "projectId": "ac2e0d4e-a393-47b2-b0fb-a54e8c712623",
  "expectedRevision": 18,
  "requestId": "c649eb1a-e03a-44dc-95bb-12fbf351e995",
  "scope": { "kind": "timeline", "timelineId": "c66627e0-ea50-4ad3-8738-42b829bec542" },
  "dryRun": true,
  "operations": [
    { "op": "text_set", "clipId": "277ff75f-9fd3-4be8-85b0-f34a93900a51", "text": "夜航" },
    { "op": "text_set", "clipId": "864256d0-93dd-4a64-af2f-1bddc78ff3b9", "text": "潮声渐远" }
  ]
}
```

4. 确认修订仍为 18，把 `dryRun` 改成 `false`，换一个新的 `requestId` 提交。仅当 `committed=true` 时记录返回的 `editId`。如果期间有人改过内容，重新读取并预检。预检产生的临时对象 ID 不用于另一个请求。
5. 两行标题共用一条时间线历史。用同一个 `scope` 调用 `get_history`。确认 `undo.editId` 仍是这笔操作，再以当前 `expectedRevision`、新 `requestId` 和 `expectedEditId` 调用 `undo`。重做前同样核对 `redo.editId`。有人在两次调用之间改过内容时，停在当前历史位置。
6. 核对工作台后调用 `project_save`。上面这批时间线编辑只更改工作副本。修改源材质或文字样式时会写入相应的资源文件，其他未保存的时间线编辑仍留在工作台。媒体复制、收集和结构命令各自有写盘范围，见下文。

## 工程会话与任务

| 工具 | 调用与结果 |
| --- | --- |
| `list_projects` | 无参数。返回在线实例、欢迎窗口、工程会话和能力。多个同名工程按路径及会话标识区分。 |
| `get_creation_requirements` | 无参数。读取本机偏好里的 Markdown 和修订信息。`requirementsRevision` 变化时重新读取。 |
| `list_jobs` | 按当前客户端列出任务。可按 `projectId`、`requestId` 或 `state` 过滤。指定 `instanceId` 可消除多桌面歧义。 |
| `get_job` | 传 `jobId`。查看阶段、进度、能否取消、成功结果或结构化错误。 |
| `cancel_job` | 传 `jobId` 和新的 `requestId`。检查 `accepted` 后继续轮询终态。 |
| `project_create` | 传 `instanceId`、`mode`、`parentDirectory`、`name`。可传模板、主音轨和外链选项。目标为父目录下的新工程目录。 |
| `project_open` | 传 `instanceId`、`mode` 和 `path`。支持工程和独立时间线文件。缺媒体时先核对清单，确认离线打开才传 `openWithoutMedia=true`。 |
| `project_activate` | 以 `projectId` 激活已有工作台。切前台不会改变其他请求的目标。 |
| `timeline_activate` | 指定 `timelineId` 切换作品。其他读取和编辑命令可直接指定非活动时间线。 |
| `project_save` | 保存当前已提交的工程内容，核对返回的 `savedRevision`、`hasUnsavedChanges`。 |
| `project_save_as` | 传 `parentDirectory` 和 `name`。新副本接管当前窗口，重新发现会话与内容标识。 |
| `project_close` | 关掉指定工程，最后一个工程关掉后回到欢迎页。旧会话不再接受新的编辑请求。 |

- `mode=new` 新开窗口。`mode=current` 指定 `windowId`。替换工作台时还要给出旧工程的 `projectId` 和 `expectedRevision`。关闭和替换的 `unsavedChanges` 默认 `cancel`，确认用户意图后才传 `save` 或 `discard`。
- 修改、预检、启动输出和取消任务均使用新的 UUID 作为 `requestId`。已打开工程上的写入和输出还需最新 `expectedRevision`。激活工程、取消任务无需工程修订。重试同一次请求时沿用原请求号和完整参数。
- 长任务的受理回执给出 `jobId`。状态依次可能为 `queued`、`running`、`committing`，终态为 `succeeded`、`failed` 或 `cancelled`。断开连接不会主动取消已受理的任务。进入提交阶段后以实际结果为准。`get_job` 调用成功时，仍需检查任务自身的 `state` 和 `error`。

## 查询工作副本

以下工具传 `projectId`。支持分页的查询默认每次 100 条，可传 1 至 500 的 `limit`。继续读取时传上次的 `nextCursor` 作为 `cursor`，保持目标和筛选条件一致。工程修订变化后从第一页重新读取。

| 工具 | 目标与筛选 | 分页 |
| --- | --- | --- |
| `get_project` | 当前活动作品、工程版本、修订、草稿、未保存和外部变更状态 | 否 |
| `list_assets` | 按 `folderId` 或工程内目录、`recursive`、`kind`、`missing` 过滤 | 是 |
| `list_references` | 传一个 `assetId`、`resourceId`、`timelineId`、`graphId` 或 `effectId` 查询直接与嵌套引用 | 是 |
| `list_timelines` | 时间线文件、活动状态、预合成与变体关系 | 是 |
| `get_timeline` | 传 `timelineId`，查询画布、帧率、轨道层级、标记和导出配置 | 否 |
| `list_clips` | 传 `timelineId`，可按 `trackId` 和秒数区间 `[start, end)` 查询有交集的片段 | 是 |
| `get_clip` | 传 `timelineId` 和 `clipId`，读取源范围、转场、效果、组件和关联 | 否 |
| `get_properties` | 传 `objectId`，实例加 `timelineId`，嵌套实例加 `instancePath`，图节点用 `graphId`。可按 `field`、`time` 查看属性 | 是 |
| `list_keyframes` | 传 `timelineId`、`objectId`、`field`。按需指定 `instancePath`、`timeDomain` | 是 |
| `list_graphs` | 按 `kind` 过滤，检查定义是否只读 | 是 |
| `get_graph` | 传 `graphId`，检查节点、端口、现有连线与诊断 | 否 |
| `list_node_types` | 传 `graphId`，读取适用的内置节点、已有脚本和子图 | 是 |
| `list_connection_targets` | 传 `graphId`、`nodeId`、`port`，按需传 `isOutput`，确认兼容端点和已占用的输入 | 是 |

## 编辑与历史

`apply_edits`、`get_history`、`undo`、`redo` 都要求 `scope`。时间线使用 `{"kind":"timeline","timelineId":"…"}`。共享资源、图和结构变化使用 `{"kind":"project"}`。同一批次不可跨作品或混入工程操作。任一步失败，整批不提交。错误详情中的 `operationIndex` 从 0 开始，`op`、`ids` 和 `reason` 可用于定位对象。建轨、插入片段、附加组件等创建操作可传非 UUID 的 `tempId`，后续同批操作直接用这个字符串代替对象 ID。提交后从 `tempIds` 获取正式标识。

### 31 种批量操作

| 类型 | `operations[].op` | 核对事项 |
| --- | --- | --- |
| 轨道 | `track_add`、`track_update`、`track_move`、`track_remove` | 新建给出 `name`，按需指定 `parentId`、`index`、分组类型。先单独解除锁定。删除非空轨道会列出片段、效果、组件和子轨道。 |
| 作品 | `timeline_configure` | 可改 `width`、`height`、`frameRate` 和 `range`。帧率用分子和分母，例 `{"numerator":30000,"denominator":1001}`。 |
| 片段 | `clip_insert`、`clip_move`、`clip_trim`、`clip_split`、`clip_delete` | 插入需 `trackId` 和 `start`。媒体使用 `assetId`，放置模式为 `place`、`insert` 或 `overwrite`。分割给出 `time`，返回右段 `rightId`。 |
| 文字 | `text_set` | 只更新指定 `clipId` 的 `text`。修改预合成中的某个实例用 `property_set` 和实例路径。 |
| 标记 | `marker_set`、`marker_remove` | 用 `markerId` 寻址。新建标记给出名称和起点，范围标记还需时长。检查章节位置冲突。 |
| 转场 | `transition_set`、`transition_remove` | 传相邻片段 `leftId`、`rightId`。设置时指定 `duration`，可传 `graphId`，已有转场可按 `transitionId` 复核。 |
| 效果 | `effect_attach`、`effect_reorder`、`effect_remove` | 传 `hostId`，挂接用 `graphId` 或 `materialId`。重排传 `effectId` 和 `destinationId`，删除按实例 ID。 |
| 组件 | `component_attach`、`component_remove` | 传 `hostId`，挂接用已有的 `scriptId`，移除用 `componentId`。挂接不授予执行权限。 |
| 属性 | `property_set` | 指定 `objectId`、`field` 和 `mode`。写入时按类型传 `value`、`text`、`assetId` 中的一项。恢复继承不传值。 |
| 关键帧 | `key_set`、`key_move`、`key_remove` | 新建用 `time`、`value`。修改已有键或移动时用 `oldTime` 确认源位置。删除指定 `time` 的键。 |
| 绑定 | `binding_set`、`binding_remove` | 数值驱动用属性 `source`、常量 `value` 或 `controllerId` 加 `output`。已有驱动按 `bindingId` 更新或移除。效果的音乐输入直接用 `controllerId`，贴图槽使用 `assetId`。 |
| 节点 | `node_add`、`node_update`、`node_remove` | 使用工程范围，指定 `graphId`，先检查节点类型、公开输入、读写权限。添加时给出 `kind`，后续传 `nodeId`。 |
| 连线 | `edge_connect`、`edge_disconnect` | 一条边由 `from`、`output`、`to`、`input` 四个字段描述。替换已占用输入时传 `replace=true` 和完整旧边 `expected`。断开必须精确匹配。 |

### 时间与实例

同一时间对象只给一个坐标。`{"frame":30}` 代表作品第 30 帧，以 0 为起点。`{"seconds":1.001}` 表示作品秒数。支持片段坐标的操作可用 `localSeconds`，已知源范围和速率时可用 `sourceSeconds`。以 30000/1001 fps 为例，第 30 帧与 1.001 秒是同一个点。导出单帧的索引另以导出区间为起点。

`instancePath` 从外到内排列合成片段 ID。`objectId` 指向里面要改的对象。向量的两个分量共用时间键、独立保存曲线。下面是单个操作，精修已有键的 X 分量时会保留 Y，目标位置被其他键占用时返回 `key_conflict`。

```json
{
  "op": "key_set",
  "objectId": "277ff75f-9fd3-4be8-85b0-f34a93900a51",
  "field": "Position",
  "oldTime": { "frame": 60 },
  "time": { "frame": 60 },
  "component": "x",
  "value": 15
}
```

### 同一个贴图槽

先用 `get_properties` 查看目标上的实际字段名、`acceptedTypes`、`assetId`、`inheritedFrom`、`isOverride`、`writable` 和 `readOnlyReason`。普通纹理接受本工程内可用的图片和视频。不可把素材直接赋给已由其他通道接管的输入。检查器拖放、选择器和客户端共用引用校验。

| 目的 | 范围与目标 | `property_set` 参数 |
| --- | --- | --- |
| 只改一个效果 | 时间线上的效果实例 ID，必要时加 `instancePath` | `field="Textures.pattern"`、`mode="override"`、`assetId`。与源同值也能建立局部覆盖。 |
| 恢复源贴图 | 同一实例和字段 | `mode="inherit"`。回执返回当前生效的贴图标识和继承来源。 |
| 改材质源 | 工程范围的 `.nvmat` 资源 ID | `mode="shared"`、`assetId`。先预检，已覆盖该字段的实例保持原样。 |

这里的 `pattern` 是示例材质的槽名。图输入和组件对象引用也要使用查询到的完整字段名。不要用显示标签或同名文件替代 ID。

## 读写文件与交付

| 工具 | 影响与检查 |
| --- | --- |
| `import_media` | 传 `path` 或非空 `paths` 列表、`mode=copy` 或 `link`，可传 `folderId`。仅添加到工程。放上轨道另发一笔时间线编辑。 |
| `relink_media` | 传 `assetId` 和新 `path`。可指定复制或外链，默认沿用该素材的模式。保持素材 ID 并检查现有片段的可用范围。 |
| `collect_media` | 先传 `dryRun=true` 查看外链和目标。处理缺件、保存其他修改后，明确收集并保存才传 `confirmSave=true`。 |
| `timeline_create` | 传 `name`，可传 `folderId`。创建独立时间线文件，保持当前活动作品。 |
| `timeline_duplicate` | 传 `timelineId`、`name` 和 `mode=independent` 或 `linked`。核对需要共享的定义与素材，再决定是否激活。 |
| `list_output_versions` | 传 `timelineId`。分页查看保留版标识、可用性、依赖和脚本授权要求。 |
| `render_frame` | 传 `timelineId`、从导出区间起点计数的整数 `frame` 和新 PNG 的绝对 `outputPath`。 |
| `export_video` | 传 `timelineId` 和新 MP4 的绝对 `outputPath`。`options` 支持 `codec`、`encodeMode`、`decodeMode`、`copyCompatibleAudio`，仅对本次生效。 |

前五项都是支持 `dryRun` 的后台任务。收集、创建和复制时间线会保存工程，执行前先处理未保存的其他编辑。导入、重连单独登记工程历史。撤销涉及已被更改或新增引用的文件时，先核对冲突。

输出可选传完整 `versionId`。结果中的 `frozenRevision` 对应本次冻结的工作副本修订，保留版内容依据 `versionId`。核对 `verified`、`width`、`height`、`frameCount`、`durationSeconds`、`hasAudio`、`codec`、实际后端和 `warnings`。有 `version_retention_failed` 警告时成片已经发布，应先核对现有文件。预览比例不会改变交付尺寸，参见[原尺寸渲染与验证](export.md)。

## 失败后怎样继续

| 状态或错误 | 下一步 |
| --- | --- |
| 请求丢失、`request_conflict`、`result_unknown` | 用原请求号查任务或原样重试。参数改变必须换号。桌面回执保留 24 小时，过期或进程退出后先查工程和磁盘，避免重复执行。 |
| `target_ambiguous`、`project_not_open`、`revision_conflict`、`history_conflict`、`stale_cursor` | 重新发现实例、会话、修订、历史头或从第一页查询，保留期间发生的手工编辑。 |
| `pending_draft`、`project_busy`、`external_changes`、`unsaved_changes` | 在工作台确认草稿、任务、外部文件及未保存的修改。 |
| `track_locked`、`track_not_empty`、`invalid_reference`、`read_only`、`port_occupied`、`graph_cycle` | 根据出错位置和对象检查父轨、目标类型、旧连线及依赖。修正后重新预检整批。 |
| `output_exists`、`script_untrusted`、`missing_dependency`、`version_conflict` | 分别选择新路径、在桌面审查脚本、补齐依赖、解决受影响的变体冲突或选可用保留版。 |
| `recovery_required` | 先保留工程和恢复目录，按以下步骤核对。 |

### 处理中断的写盘

写入计划在工程内的 `.nv-write-<UUID>/` 暂存新文件和原件。`recovery.json` 记录源、目标、备份和文件摘要。`pending.json` 在开始发布前写入，保留未完成批次的目标范围。若一个已提交的文件又被外部程序改写，回滚会保留外部内容和可恢复的原件。后续覆盖同一批文件的写入会被阻止。

1. 暂停写入，保留工程副本和完整 `recoveryDirectory`。核对 `committedPaths`、`restoredPaths`、`remainingPaths`。进程突然中断时，清单可能只记录了计划，逐一检查全部目标。
2. 将磁盘现有内容和清单中的旧摘要、新摘要及 `.old` 备份逐一比对。遇到第三种内容时另存，人工确认要保留的版本。同步核对素材及其 `.meta`、时间线、图和工程清单。不要照着诊断文件自动执行移动或删除。
3. 核对一致后将完整恢复目录移出工程、重新打开工程，检查文件与引用，再用最新会话和修订执行需要的操作。

可复查[写盘回滚测试](../Tests/NanoVideo.Application.Tests/ProjectWritePlanTests.cs)、[联动测试](../Tests/NanoVideo.Desktop.Ui.Tests/McpNightVoyageTests.cs)、[发布包复跑命令](mcp.md#隔离启动与发布包验证)。
