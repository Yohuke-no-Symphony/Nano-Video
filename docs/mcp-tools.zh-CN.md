# NanoVideo MCP 工具调用指南

[English](mcp-tools.md) · 简体中文

先完成[本机连接和客户端注册](mcp.zh-CN.md)。当前版本提供 48 个工具，`apply_edits` 包含 49 种操作。连接其他版本时，以 `tools/list` 和目标桌面的 `capabilities` 为准。以下 JSON 使用 `tools/call` 的 `arguments` 或其中的 `operations` 数组，示例 ID、修订号和路径需换成当前会话返回的值。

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
6. 核对工作台后调用 `project_save`。上面这批时间线编辑只更改工作副本。修改源材质或文字样式时会写入相应的资源文件，其他未保存的时间线编辑仍留在工作台。媒体导入、重连和结构命令各自有写盘范围，见下文。

## 工程会话与任务

| 工具 | 调用与结果 |
| --- | --- |
| `list_projects` | 无参数。返回在线实例、欢迎窗口、工程会话和能力。多个同名工程按路径及会话标识区分。 |
| `get_creation_requirements` | 无参数。读取本机偏好里的 Markdown 和修订信息。`requirementsRevision` 变化时重新读取。 |
| `list_jobs` | 按当前客户端列出任务。可按 `projectId`、`requestId` 或 `state` 过滤。指定 `instanceId` 可消除多桌面歧义。 |
| `get_job` | 传 `jobId`。查看阶段、进度、能否取消、成功结果或结构化错误。 |
| `cancel_job` | 传 `jobId` 和新的 `requestId`。检查 `accepted` 后继续轮询终态。 |
| `project_create` | 传 `instanceId`、`mode`、`parentDirectory`、`name`。可选 `template` 接受模板库名称或已登记路径。在父目录下新建工程目录。 |
| `project_open` | 传 `instanceId`、`mode` 和 `path`。支持工程和独立时间线文件。缺媒体时先核对清单，确认离线打开才传 `openWithoutMedia=true`。 |
| `project_activate` | 以 `projectId` 激活已有工作台。切前台不会改变其他请求的目标。 |
| `timeline_activate` | 指定 `timelineId` 切换作品。其他读取和编辑命令可直接指定非活动时间线。 |
| `project_save` | 保存当前已提交的工程内容，核对返回的 `savedRevision`、`hasUnsavedChanges`。 |
| `project_save_as` | 传 `parentDirectory` 和 `name`。新副本接管当前窗口，重新发现会话与内容标识。 |
| `project_close` | 关掉指定工程，最后一个工程关掉后回到欢迎页。旧会话不再接受新的编辑请求。 |

- 旧客户端需移除 `project_create` 的 `masterAudio` 参数。传入该参数会在创建文件前返回 `invalid_arguments`。查询结果不再包含 `masterId`。需要声音时，先调用 `import_media`，再通过 `apply_edits` 执行 `clip_insert`。如需新轨道，先执行 `track_add`。
- `mode=new` 新开窗口。`mode=current` 指定 `windowId`。替换工作台时还要给出旧工程的 `projectId` 和 `expectedRevision`。关闭和替换的 `unsavedChanges` 默认 `cancel`，确认用户意图后才传 `save` 或 `discard`。
- 修改、预检、启动输出和取消任务均使用新的 UUID 作为 `requestId`。已打开工程上的写入和输出还需最新 `expectedRevision`。激活工程、取消任务无需工程修订。重试同一次请求时沿用原请求号和完整参数。
- 长任务的受理回执给出 `jobId`。状态依次可能为 `queued`、`running`、`committing`，终态为 `succeeded`、`failed` 或 `cancelled`。断开连接不会主动取消已受理的任务。进入提交阶段后以实际结果为准。`get_job` 调用成功时，仍需检查任务自身的 `state` 和 `error`。

## 查询工作副本

以下工具传 `projectId`。支持分页的查询默认每次 100 条，可传 1 至 500 的 `limit`。继续读取时传上次的 `nextCursor` 作为 `cursor`，保持目标和筛选条件一致。工程修订变化后从第一页重新读取。

| 工具 | 目标与筛选 | 分页 |
| --- | --- | --- |
| `get_project` | 当前活动作品、工程版本、修订、草稿、未保存和外部变更状态 | 否 |
| `list_assets` | 按 `folderId` 或工程内目录 `folder`、`recursive`、`kind`、`missing`、`query` 过滤 | 是 |
| `list_asset_folders` | 按相同条件查询文件夹。指定父目录时默认只列直接子目录 | 是 |
| `get_asset` | 按 `assetId` 或 `path` 获取类型、逻辑位置、离线状态、依赖警告和子剪辑 | 否 |
| `read_asset` | 按 `assetId` 或 `path` 读取工作副本中的文本、JSON 或字节块 | 按字节分块 |
| `get_media_info` | 按 `assetId` 或 `path` 探测尺寸、时长、帧率、音频流和采样率等信息 | 否 |
| `list_dependencies` | 按 `assetId` 或 `path` 查询依赖，默认递归。指定 `recursive=false` 只查直接依赖。保留无法解析的 ID | 是 |
| `list_unused_assets` | 与 `list_assets` 使用相同筛选条件，返回没有登记引用的候选项。脚本仍可能动态读取它们 | 是 |
| `get_asset_selection` | 查询项目面板当前的 `assetIds`、`activeAssetId` 和 `activeFolderId` | 否 |
| `list_references` | 传一个 `assetId`、`resourceId`、`timelineId`、`graphId`、`componentId` 或 `effectId` 查询直接与嵌套引用，包括内置图、组件挂载及属性驱动 | 是 |
| `list_timelines` | 时间线文件、活动状态、预合成与变体关系 | 是 |
| `get_timeline` | 传 `timelineId`，查询画布、帧率、轨道层级、标记、对齐标记 ID 和导出配置 | 否 |
| `get_timeline_blackboard` | 传 `timelineId`，查询有序变量、默认值、公开状态、外层字段名和绑定地址 | 否 |
| `list_clips` | 传 `timelineId`，可按 `trackId` 和秒数区间 `[start, end)` 查询有交集的片段 | 是 |
| `get_clip` | 传 `timelineId` 和 `clipId`，读取源范围、转场、效果、组件和关联。`componentStack` 标明内容类型、执行阶段、实例 ID 和依赖状态 | 否 |
| `list_component_types` | 查询内置组件和 C# 静态声明。成对传入 `timelineId` 和 `hostId` 时返回该宿主上的 `canAttach` 和原因 | 是 |
| `get_properties` | 传 `objectId`，实例加 `timelineId`，嵌套实例加 `instancePath`，图节点用 `graphId`。可按 `field`、`time` 查看属性 | 是 |
| `list_keyframes` | 传 `timelineId`、`objectId`、`field`。按需指定 `instancePath`、`timeDomain` | 是 |
| `list_graphs` | 按 `kind` 过滤，检查定义是否只读 | 是 |
| `get_graph` | 传 `graphId`，检查节点、端口、现有连线与诊断。公开输入的 `field` 和输出的 `output` 可直接用于实例编辑 | 否 |
| `list_node_types` | 传 `graphId`，读取当前图可用的内置节点、已有脚本和兼容的图引用。着色器图可按 `stage` 筛选 `vertex`、`pixel`、`compute` 和函数输出 `subgraph` | 是 |
| `list_connection_targets` | 传 `graphId`、`nodeId`、`port`，按需传 `isOutput`，确认兼容端点和已占用的输入 | 是 |

### 查找、读取和定位资源

`query` 支持名称、双引号短语、类型 `t:`、扩展名 `ext:`、路径 `path:`、标识 `guid:`、直接依赖 `ref:`。多个正向类型满足其一即可，其他筛选同时生效。条件前加 `-` 排除匹配项。例如 `t:image t:video path:Assets/Intro -t:missing` 查找指定目录下没有缺失警告的图片和视频。`missing=true` 只查本体不可用的资源，`t:missing` 还包括依赖缺失的资源。

单资源工具用 `assetId` 或 `path` 二选一。路径只接受已登记的 `Assets/…` 工程逻辑路径。内嵌资源按 ID 查询。读取使用当前工程已应用的工作副本，未应用的代码草稿不参与。音视频不提供原始字节。

`read_asset` 默认 `format="text"`，返回 `text`。传 `format="json"` 可直接取 `json`。二进制资源或整段文本超过本机回复容量时用 `format="base64"` 读取 `data`，每次可指定 1 到 65536 字节的 `count`。从 `offset=0` 开始，后续请求把 `nextOffset` 传入 `offset`，同时传上一次返回的内容 `version`，直到没有 `nextOffset`。若收到 `asset_version_conflict`，丢弃已收集的块并重新读取。

定位命令传目标 `projectId`、最新 `expectedRevision` 和新的 `requestId`。重试使用相同参数。这些命令不会新增工程编辑历史。

- `ping_asset` 按 ID 或路径在项目面板短暂高亮目标。必要时清除过滤并展开目录，保留检查器和时间线选择。
- `select_assets` 传 `assetIds` 数组，选中并检查这些资源。空数组清除选择。
- `open_asset` 按 ID 或路径在工作台打开编辑器、时间线、文件夹或源监视器。脚本可加从 1 开始的 `line`。没有专用编辑器的文件显示在检查器中。

## 编辑与历史

`apply_edits`、`get_history`、`undo`、`redo` 都要求 `scope`。时间线使用 `{"kind":"timeline","timelineId":"…"}`。共享资源、图和结构变化使用 `{"kind":"project"}`。同一批次不可跨作品或混入工程操作。任一步失败，整批不提交。错误详情中的 `operationIndex` 从 0 开始，`op`、`ids` 和 `reason` 可用于定位对象。建轨、插入片段、附加组件等创建操作可传非 UUID 的 `tempId`，后续同批操作直接用这个字符串代替对象 ID。提交后从 `tempIds` 获取正式标识。

### 49 种批量操作

| 类型 | `operations[].op` | 核对事项 |
| --- | --- | --- |
| 轨道 | `track_add`、`track_update`、`track_move`、`track_remove` | 新建给出 `name`，按需指定 `parentId`、`index`、分组类型。先单独解除锁定。删除非空轨道会列出片段、效果、组件和子轨道。 |
| 作品 | `timeline_configure` | 可改 `width`、`height`、`frameRate` 和 `range`。帧率用分子和分母，例 `{"numerator":30000,"denominator":1001}`。 |
| 片段 | `clip_insert`、`clip_move`、`clip_trim`、`clip_split`、`clip_delete` | 插入需 `trackId` 和 `start`。媒体使用 `assetId`，放置模式为 `place`、`insert` 或 `overwrite`。分割给出 `time`，返回右段 `rightId`。 |
| 容器与内容 | `clip_empty_add`、`content_replace` | 空片段需 `trackId`、`start`、`duration`。替换时传 `clipId` 和 `kind`，使用 `empty` 清空主内容。 |
| 挂起的预合成覆盖 | `override_restore`、`override_discard` | 传 `clipId` 和 `overrideId`。恢复到新位置时，还需指定兼容的 `objectId`、`field` 和对应的 `instancePath`。 |
| 蒙版 | `mask_set` | 传 `clipId` 和 `enabled`。`true` 创建蒙版或重新启用检查器中停用的蒙版，`false` 沿用删除语义。启用时可指定 `kind` 为 `rectangle`、`ellipse` 或 `path`，用 `inverted` 反转。尺寸、位置、羽化通过 `property_set` 编辑。 |
| 挂起的生成器 | `generator_discard` | 传 `clipId` 和 `generatorId` 丢弃指定生成器。要恢复它则调用 `content_replace`。 |
| 文字 | `text_set` | 只更新指定 `clipId` 的 `text`。修改预合成中的某个实例用 `property_set` 和实例路径。 |
| 标记 | `marker_set`、`marker_remove` | 用 `markerId` 寻址。新建标记给出名称和起点，范围标记还需时长。检查章节位置冲突。 |
| 黑板 | `variable_add`、`variable_update`、`variable_remove`、`variable_bind`、`variable_unbind`、`variable_reset` | 在源时间线编辑变量定义。在父时间线按预合成 `clipId` 重置实例输入。 |
| 过渡 | `transition_apply`、`transition_set`、`transition_remove` | 自动落点用 `clipId`、`time`、`graphId`。明确指定切点时用 `leftId`、`rightId`。设置双片段转场时传 `duration`，已有转场可按 `transitionId` 复核。 |
| 效果 | `effect_attach`、`effect_reorder`、`effect_remove` | 传 `hostId`，挂接用 `graphId` 或 `materialId`。重排传 `effectId` 和 `destinationId`，删除按实例 ID。 |
| 组件 | `component_attach`、`component_set`、`component_rebind`、`component_reorder`、`component_remove` | 传 `hostId`，挂接时选择内置 `type`、已有 `graphId` 或 `scriptId`。其余操作用 `componentId` 寻址，重排还需 `destinationId`。挂接不授予执行权限。 |
| 属性 | `property_set` | 指定 `objectId`、`field` 和 `mode`。写入时按类型传 `value`、`text`、`assetId` 中的一项。恢复继承不传值。 |
| 关键帧 | `key_set`、`key_move`、`key_remove` | 新建用 `time`、`value`。修改已有键或移动时用 `oldTime` 确认源位置。删除指定 `time` 的键。 |
| 绑定 | `binding_set`、`binding_remove` | 数值驱动用属性 `source`、常量 `value` 或 `controllerId` 加 `output`。已有驱动按 `bindingId` 更新或移除。效果的音乐输入直接用 `controllerId`，贴图槽使用 `assetId`。 |
| 图文件 | `graph_add`、`graph_extract` | 使用工程范围。创建时传 `name` 与 `kind`，复制时用 `sourceGraphId` 替代 `kind`。提取选区时传 `name`、`graphId` 和 `nodeIds`。均可传 `folderId`。 |
| 节点 | `node_add`、`node_update`、`node_remove` | 使用工程范围，指定 `graphId`，先检查节点类型、公开输入、读写权限。添加时给出 `kind`，后续传 `nodeId`。 |
| 连线 | `edge_connect`、`edge_disconnect` | 一条边由 `from`、`output`、`to`、`input` 四个字段描述。替换已占用输入时传 `replace=true` 和完整旧边 `expected`。断开必须精确匹配。 |

先查看 `list_component_types` 的 `operation`。`Transform` 自动存在，使用 `property_set`。主内容共享 `ContentComponent` 名额，检查 `canReplace` 后用 `content_replace`。蒙版使用 `mask_set`，普通特效与 C# 组件使用 `component_attach`。`node_update.values` 支持手写着色器和子图节点的三、四通道数值数组。端口已有连线时先解除占用。

### 把时间线作为叠加层复用

在上方轨道调用 `clip_insert`，传入 `kind="composition"` 和子时间线的 `compositionId`。默认包含声音。只要画面时传 `streams="videoOnly"`。在子时间线用 `marker_set` 给一个点标记设 `alignment=true`，传 `false` 可取消。用 `get_timeline` 返回的 `alignmentMarkerId` 查找对应点。需要让它对齐父时间线的切点时，按 `start = cutSeconds - (marker.start - range.start - sourceInSeconds) / speed` 计算起点。确认标记在裁切后的片段内，且起点不小于零。

下面在子时间线用第一个文字片段的检查器字段创建变量，再让它控制另一个片段。请将示例 ID 换成实际文字片段的 ID。

```json
[
  { "op": "variable_add", "name": "Caption", "tempId": "title", "objectId": "106d7476-6fea-46ca-9246-9e224dca2cc6", "field": "Content" },
  { "op": "variable_bind", "variableId": "title", "objectId": "87ce8daa-d8da-47db-aa2c-cd148d77f92c", "field": "Content" }
]
```

- 也可用 `name`、`kind` 和默认值直接声明变量。数值 `number`、向量 `vector2`、`vector3`、`vector4`、颜色 `color`（无符号 ARGB）、开关 `boolean` 和枚举 `enum` 使用 `value`。枚举还需传 `choices`，值为选项名或从零开始的序号。字符串 `string` 使用 `text`，字体 `font` 和素材 `asset` 使用 `assetId`。素材还要用 `assetKind` 说明 `image`、`video`、`audio` 或 `midi`。变量默认公开。
- 向 `variable_update` 传 `variableId` 可修改名称、默认值、公开状态 `isPublic` 和从零开始的位置 `index`。改类型时同时传匹配的默认值。删除或改类型前先解除使用。已绑定属性返回 `boundVariableId`，直接写入会被拒绝。用 `variable_unbind` 和原来的 `objectId`、`field` 及适用的 `instancePath` 解绑，可恢复原编辑。
- 在父时间线用预合成片段 ID 作为 `objectId`，使用 `get_timeline_blackboard.variables` 返回的公开变量 `field`。先用 `get_properties` 核对覆盖值、关键帧和驱动支持，再向该片段应用 `property_set`、`key_set` 或 `binding_set`。多层嵌套时，在中间时间线将子输入绑定到本层公开变量，逐层传值。用 `property_set` 和 `mode="inherit"`，省略值，即可让单个手动值恢复继承。向 `variable_reset` 传 `clipId` 可清除此实例全部输入值、关键帧、驱动、烘焙和父级绑定，保留其他组件。

更换预合成后，`get_clip.suspendedOverrides` 中标有 `isInput=true` 的条目保存原输入。用 `content_replace` 切回原 `compositionId` 即可恢复。只有普通属性覆盖可以调用 `override_restore`。

### 文字、位移动画与过渡

例如要在第 0 帧创建两秒标题、添加逐字位移并设置入场，把下面的数组放在时间线范围的 `operations` 中。过渡图 ID 可从 `list_graphs` 的 `kind=transition` 结果里获取。

```json
[
  { "op": "track_add", "name": "标题", "tempId": "track" },
  { "op": "clip_empty_add", "trackId": "track", "start": { "frame": 0 }, "duration": { "seconds": 2 }, "tempId": "title" },
  { "op": "content_replace", "clipId": "title", "kind": "text", "text": "夜航" },
  { "op": "component_attach", "hostId": "title", "type": "TextMotion", "tempId": "motion" },
  { "op": "property_set", "objectId": "motion", "field": "Amplitude", "value": [0, -24] },
  { "op": "transition_apply", "clipId": "title", "time": { "localSeconds": 0 },
    "graphId": "22778a29-2a3c-4704-8f24-3ee9949d0684", "duration": { "seconds": 0.4 } }
]
```

- `content_replace` 保留片段 ID、时间位置和时长。替换为 `movie`、`image`、`audio`、`midi` 时传 `assetId`，生成图用 `kind=generator` 和 `graphId`，预合成用 `kind=composition` 和 `compositionId`。可用 `detachAudio=true` 保留原视频的声音。短源以 `extendSource` 提示末帧停留和超出部分静音。文字再次指定为 `text` 时省略 `text` 字段会保留原文和样式。
- 更换兼容的生成图会保留生成器实例和参数。端口不兼容或更换内容类型时，已编辑的生成器会挂起。`get_clip.suspendedGenerators` 保留完整实例，`list_references` 用 `suspended=true` 标记挂起引用。恢复时调用 `content_replace`，指定 `kind=generator` 和挂起实例的 `generatorId`，省略 `graphId`。
- 更换预合成后，原实例覆盖将挂起。`list_clips` 返回 `suspendedOverrideCount`，`get_clip` 的 `suspendedOverrides` 列出原合成、属性地址、编辑内容和 `overrideId`。传 `includeOverrideTargets=true` 可同时查询 `canRestore` 和 `compatibleTargets`。切回原合成后，调用 `override_restore` 可恢复到原地址。若要绑定到其他兼容属性，使用候选项的 `objectId`、`field` 和从当前片段开始的 `instancePath`。目标已有本地覆盖时操作会失败并回滚整批。确认无需保留后可用 `override_discard` 丢弃指定项。
- `component_set` 可传 `enabled`。主内容的 `componentId` 使用片段 ID，变换属性用 `property_set` 指向片段。效果还可指定局部 `start` 和 `duration`，支持空间切换的效果可传 `local`。重排只能在同一宿主、同类列表和同一执行阶段内进行。
- 失去依赖的组件会保留参数并停用。查看 `missingDependencies`，恢复内容后按依赖顺序调用 `component_rebind`。切换脚本、图或材质时分别指定兼容的 `scriptId`、`graphId` 或 `materialId`。删除仍有输出绑定的实例前先移除绑定。
- `transition_apply` 默认命中边界的一帧范围，可传 `tolerance` 时间对象。相接的两个画面优先使用双片段转场，已有转场的整个重叠区都可命中。孤立的首尾分别入场和出场。`placement` 返回 `cut`、`entrance` 或 `exit`，`tempId` 对应可编辑参数的 `effectId`。

### 图文件、参数和材质

1. `graph_add` 可创建 `filter`、`generator`、`transition`、`property`、`script`、`vfx`、`shader`。用 `list_node_types` 读取可引用的图，再用 `node_add` 传 `kind=Subgraph` 和 `definitionId` 添加实例。用 `GraphOutput` 公开多个结果，`graph_extract` 可将选中的节点提取为同类图。旧类型 `subgraph` 和 `shaderSubgraph` 仍可读取和引用。要编辑内置图的节点，在工程范围用 `graph_add` 和 `sourceGraphId` 复制一份，保存输入端口 ID 和已有外部引用。在另一个时间线批次中用正式 ID 挂接或重新绑定。若只调一个实例，直接用原图和实例字段。
2. `get_graph.inputs[].field` 是实例参数名。用 `property_set` 传实例 `objectId`、`field` 和数值或数组 `value`，纹理等资源用 `assetId`。用 `mode=inherit` 恢复默认值。属性图和事件图输出通过 `binding_set` 连接，`controllerId` 是组件实例 ID，`output` 取自 `get_graph.outputs[]`。只取一个通道时附加从 0 开始的 `channel`。
3. 着色器公开输入使用 `node_add`、`kind=GraphInput`、`label`、`portType`。数值或向量可传 `defaultValue`，`shaderSettings` 支持 `name`、`group`、`widget` 和标量的 `minimum`、`maximum`。函数节点可在 `shaderSettings` 中用已有工程着色器的 `scriptId` 和 `function` 选择入口。新增节点和连线后整批检查图接口及编译结果。
4. 给画面主体指定材质时，使用片段的 `ContentMaterial` 引用字段或唯一的 `ContentMaterial` 组件。叠加材质效果用 `MaterialEffect`，也可用 `effect_attach` 和 `materialId`。粒子组件 `VisualEffect` 可同时引用 `graphId` 与 `materialId`。使用 `get_properties` 确认具体的输入名和可写范围。

### 时间与实例

同一时间对象只给一个坐标。`{"frame":30}` 代表作品第 30 帧，以 0 为起点。`{"seconds":1.001}` 表示作品秒数。支持片段坐标的操作可用 `localSeconds`，已知源范围和速率时可用 `sourceSeconds`。以 30000/1001 fps 为例，第 30 帧与 1.001 秒是同一个点。导出单帧的索引另以导出区间为起点。

`instancePath` 从外到内排列合成片段 ID。`objectId` 指向里面要改的对象。二维和三维向量的分量共用时间键、独立保存曲线。下面是单个操作，精修已有键的 X 分量时会保留 Y，目标位置被其他键占用时返回 `key_conflict`。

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

用 `get_properties` 读取 `semantic`、`axes` 和 `animatable`。三维值可传 `[1, 2, 3]` 或 `{"x":1,"y":2,"z":3}`。整组写入时，Z 分量可用 `interpolationZ`、`inTangentZ`、`outTangentZ`。仅改一轴时传 `component="z"`、标量 `value` 和无后缀的插值与切线字段。插入单轴键会保留其他轴的轨迹。通道数不符时整批拒绝，不会丢弃 Z。

`field="LayoutSize"` 接受宽高两个像素值，各自至少为 1。单独编辑宽高可用 `component="width"` 或 `component="height"`，也可沿用 `x`、`y`。四通道向量和颜色可写静态值，是否可绑定由 `drivable` 指明。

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
| `import_media` | 传 `path` 或非空 `paths` 列表，可传 `folderId`。文件复制到工程 `Assets/` 下。放上轨道另发一笔时间线编辑。 |
| `relink_media` | 传 `assetId` 和新 `path`。把所选文件导入工程。保持素材 ID 并检查现有片段的可用范围。 |
| `timeline_create` | 传 `name`，可传 `folderId`。创建独立时间线文件，保持当前活动作品。 |
| `timeline_duplicate` | 传 `timelineId`、`name` 和 `mode=independent` 或 `linked`。核对需要共享的定义与素材，再决定是否激活。 |
| `list_output_versions` | 传 `timelineId`。分页查看保留版标识、可用性、依赖和脚本授权要求。 |
| `render_frame` | 传 `timelineId`、从导出区间起点计数的整数 `frame` 和新 PNG 的绝对 `outputPath`。 |
| `export_video` | 传 `timelineId` 和新 MP4 的绝对 `outputPath`。`options` 支持 `codec`、`encodeMode`、`decodeMode`、`copyCompatibleAudio`，仅对本次生效。 |

前四项都是支持 `dryRun` 的后台任务。创建和复制时间线会保存工程，执行前先处理未保存的其他编辑。导入、重连单独登记工程历史。撤销涉及已被更改或新增引用的文件时，先核对冲突。

输出可选传完整 `versionId`。结果中的 `frozenRevision` 对应本次冻结的工作副本修订，保留版内容依据 `versionId`。核对 `verified`、`width`、`height`、`frameCount`、`durationSeconds`、`hasAudio`、`codec`、实际后端和 `warnings`。有 `version_retention_failed` 警告时成片已经发布，应先核对现有文件。预览比例不会改变交付尺寸，参见[原尺寸渲染与验证](export.zh-CN.md)。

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

可复查[写盘回滚测试](../Tests/NanoVideo.Application.Tests/ProjectWritePlanTests.cs)、[联动测试](../Tests/NanoVideo.Desktop.Ui.Tests/McpNightVoyageTests.cs)、[发布包复跑命令](mcp.zh-CN.md#隔离启动与发布包验证)。
