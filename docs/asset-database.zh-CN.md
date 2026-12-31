# 在脚本中查找、读取和定位工程资源

[English](asset-database.md) · 简体中文

要从时间线上的片段找到源文件，先读 `EditorClip.AssetId`，再用同一个 GUID 查询资源和请求定位。要让脚本参与逐帧渲染，改用帧或组件上下文提供的只读目录。外部自动化客户端可使用 [MCP 工具](mcp-tools.zh-CN.md)中的 `list_assets`、`read_asset` 和 `ping_asset`。

创建和编辑类型化配置，或扩展文件导入、项目菜单与检查器，请参阅[数据资产、导入器与编辑器菜单](asset-scripts.zh-CN.md)。

## 选择入口

| 脚本入口 | 读取 | 与工作台交互 |
| --- | --- | --- |
| `[EditorTool]` 的 `Plan(snapshot, selection)` | `snapshot.AssetDatabase` | `snapshot.Editor` 可请求定位、选择、打开文件。修改通过返回的 `EditorChangeSet` 审阅 |
| `IInspectorEditor.Build(ui)` | `ui.AssetDatabase` | `ui.Button(...)` 返回 `true` 后才可使用 `ui.Editor` 或提交字段修改 |
| 节点、实时组件与模拟 | `frame.AssetDatabase`，组件准备阶段用 `context.AssetDatabase` | `frame.PingObject(id)` 只在交互预览中显示。模拟步、历史预热和导出不改变工作台 |

三种入口使用同一个 [AssetReader](../src/NanoVideo.Core/Assets/AssetReader.cs) API。目录来自当前工程已应用的工作副本，包括未落盘的设计。内置代码编辑器中尚未应用的草稿不参与。查询不会自动刷新磁盘或补写 `.meta`。外部修改须经过正常的资产刷新流程。

## 定位选中片段的素材

把下面的文件保存为 `Assets/LocateSource.cs`。在时间线上选择一个图片或音视频片段，打开「代码 → 工程编辑工具」，运行「素材/定位源文件」。控制台记录文件名和直接引用它的资源数，项目面板短暂高亮目标，检查器继续显示当前片段。

```csharp
using System.Linq;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("素材/定位源文件")]
public sealed class LocateSource
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var selected = snapshot.Clips.FirstOrDefault(clip =>
            selection.ClipIds.Contains(clip.Id) && clip.AssetId.HasValue);
        var db = snapshot.AssetDatabase;
        if (selected?.AssetId is { } id && db.GetAssetInfo(id) is { } asset)
        {
            Debug.Log($"{asset.Name} · {db.GetReferences(id).Length} 个直接引用");
            snapshot.Editor.PingObject(id);
        }
        return EditorChangeSet.Empty(snapshot);
    }
}
```

`selection.TrackId`、`ClipIds` 和 `Time` 描述时间线选区。`AssetIds`、`ActiveAssetId` 和 `ActiveFolderId` 描述项目面板选区。`snapshot.Assets` 延续原有的媒体列表，查询目录、图、脚本和其他工程文件请使用 `snapshot.AssetDatabase`。

- `PingObject(id)` 只高亮目标。面板可能展开目录或清除过滤条件，使目标可见。
- `SelectObject(id)` 和 `SelectObjects(ids)` 主动更改项目选择。多选传入非空集合。
- `OpenAsset(id)` 在工作台打开目标。脚本和 include 可用 `OpenAsset(id, line)` 跳到从 1 开始的行号。
- `RevealInFinder(id)` 请求系统文件管理器显示实体文件，需要目标文件存在。

纯查询或定位返回 `EditorChangeSet.Empty(snapshot)`，无需弹出修改预览，也不创建撤销记录。附带修改时，宿主在用户确认且修改成功后才处理定位请求。切换工程、撤销信任或更换脚本版本后，旧请求不能继续应用。

## 查询目录和引用

以下示例中的 `db` 指任一入口的 `AssetDatabase`。工程逻辑路径以 `Assets/` 开始，用正斜线分隔。内嵌对象可能没有逻辑路径，使用 GUID 查找。项目内移动文件时保留同名 `.meta`，长期引用优先保存 GUID。

| 目的 | 调用 |
| --- | --- |
| 递归查找目录下的图片和视频 | `db.FindAssets("t:image t:video -t:missing", ["Assets/Intro"])` |
| 查询单个对象 | `db.GetAssetInfo(id)` 或 `db.GetAssetInfo("Assets/Intro/title.png")` |
| 路径与 GUID 互查 | `db.AssetPathToGUID(path)` 未命中返回 `Guid.Empty`。`db.GUIDToAssetPath(id)` 和 `db.GetAssetPath(id)` 可返回 `null` |
| 检查目录和路径 | `IsValidFolder(path)`、`GetSubFolders(path)`、`GetAllAssetPaths()`、`AssetPathExists(path)`、`GetMainAssetTypeAtPath(path)` |
| 查依赖和反向引用 | `GetDependencies(id)` 默认递归，`GetReferences(id)` 默认只查直接引用。可指定 `recursive`，两者均去重并排除起点 |
| 查具体引用位置 | `GetUsages(id)` 返回所属文件、对象、属性和可用的轨道、片段等标识。`GetSubclips(id)` 返回源选段 |
| 排查缺失和未使用项 | `GetMissingDependencies(id)` 沿依赖递归检查。`FindUnusedAssets()` 给出未发现登记引用的候选项，动态脚本仍可能使用它们 |
| 比较内容变化 | `GetAssetDependencyHash(id)` 计算资源和依赖的内容摘要，可能触发文件读取 |

`FindAssets` 返回 `Guid[]`。名称匹配忽略大小写，支持双引号短语和上级目录名称。多个正向 `t:` 条件取并集，其他条件同时匹配。可组合 `ext:json`、`path:Assets/Data`、`guid:<GUID>`、`ref:<GUID>`，用 `-` 排除匹配项。`ref:` 查直接依赖指定目标的对象。`t:missing` 包含本体缺失或直接引用缺失。`t:audio` 按文件类型筛选，判断视频是否带声音请读取 `HasAudio`。

### 定位可编辑的骨骼子资产

在「项目」中展开 `.nvrig` 或 `.nvcontroller`。每个子资产都有自己的 GUID 和带扩展名的逻辑名称。通过 `db.GetSubAssets(parentId)` 列出子项，也可以用 `db.FindAssets("t:subasset ext:nvanim")` 查找动画。用 `db.LoadAsset<RigAnimation>(id)` 读取动作或固定姿势。绑定某个子项时请保存它的 GUID。`db.GUIDToAssetPath(id)` 返回父文件的实际路径。移动或重命名父文件后，子项引用保持有效。

### 定位生成的子资产

以 `Assets/Theme.mid` 为例，用 `db.AssetPathToGUID(path)` 查询源文件 ID，再用 `db.GetSubAssets(parentId)` 展开子资产。内置事件谱的 `LocalKey == "score"`。按默认设置导入后，可用 `db.TryLoadAsset<EventScoreAsset>(path, out var score)` 读取这份谱面。

| 目的 | 查询方式 |
| --- | --- |
| 显示文件与全部产物 | `db.LoadAllAssetsAtPath(path)` 先返回源文件，再列出子资产。 |
| 查找主对象 | `db.GetMainAssetAtPath(path)` 返回标有 `IsMainOutput` 的产物，未指定时返回源文件。按路径查询指定类型时优先使用类型匹配的主产物。 |
| 绑定多个同类型产物中的一个 | 按 `ParentAssetId` 和 `LocalKey` 找到子资产，再保存 `db.GetReference<T>(child.Id)`。`db.GUIDToAssetPath(child.Id)` 返回父资产路径，单靠路径无法区分这些子资产。 |

重新导入后，用保存的 ID 再次查询。修改显示名会沿用原 ID，修改产物的键会生成新 ID。详见[导入流程](development.zh-CN.md#资产导入与脚本构建)和[读写往返测试](../Tests/NanoVideo.Export.Tests/ProjectImportTests.cs)。

## 读取内容

- **类型化对象**。用 `db.LoadAsset<MaterialAsset>(id)`、`db.LoadAssetAtPath<TextStyleAsset>(path)` 或 `db.TryLoadAsset<ScriptAsset>(id, out var script)`。可按 `AssetInfo`、`AssetFolder`、`ProjectAsset`、`AssetMediaInfo`、`TimelineDocument`、`GraphAsset`、`ScriptAsset`、`MaterialAsset`、`TextStyleAsset`、`ProjectResource` 读取匹配的对象。修改返回的对象不会写回工程。
- **类型化引用**。用 `db.GetReference<MaterialAsset>(id)` 取得 `AssetRef<MaterialAsset>`，需要时调用 `reference.Load(db)`。类型不符或未登记时引用的 `Id` 为 `Guid.Empty`。跨快照使用时由目标目录重新解析。
- **文本与数据**。用 `ReadAllText`、`ReadAllLines`、`ReadJson<T>` 读取文本、行或 JSON。例如 `db.ReadJson<double[]>("Assets/Data/weights.json")`。普通文本文件要从读取接口取内容，`ProjectResource.Source` 只为部分工程格式保留源文本。
- **按需二进制**。`GetFileSize(id)` 返回字节数。`ReadBytes(id, offset, count)` 从零起算的偏移处读取，遇到结尾可少于请求量。大文件用 `using var stream = db.OpenRead(id);` 分段读取和定位。`ReadAllBytes` 会分配完整数组。音视频不提供原始字节。
- **媒体**。`GetMediaInfo(id)` 提供 `DurationSeconds`、`Width`、`Height`、`HasAudio`、`HasVideo`、`FrameRate`、`SampleRate` 和 `Channels`。视频使用旋转后的显示尺寸和平均帧率，静态图片提供尺寸，MIDI 或谱面提供时长。不可用的数值字段为零。

逐帧节点每次求值都会创建实例。反复使用同一份配置时，可以在组件准备阶段读取，或用 `ConditionalWeakTable<AssetReader, T>` 按当前目录实例缓存解析结果。切换工程或资源版本后，新的读取器会取得对应的新配置。只用路径或 GUID 作为全局缓存键会把旧内容带到新版本。

### 角色动作与状态机

[动作与状态机](rig-animation.zh-CN.md)都登记为 `AssetType.DataAsset`，通过 `AssetInfo.DataType` 区分 `RigAnimation.TYPE_ID` 和 `RigAnimator.TYPE_ID`。用 `t:DataAsset` 查两类文件，用 `t:RigAnimator` 查状态机或用 `ext:nvanim` 查动作。`t:file` 和 `t:Resource` 仍包含这些文件。

| 目标 | 调用 |
| --- | --- |
| 查找并读取状态机 | `db.FindAssets<RigAnimator>()` 后调用 `db.LoadAsset<RigAnimator>(id)` |
| 读取状态引用的动作，兼容旧版文件 | `db.LoadAsset<RigAnimation>(state.AnimationId)` |
| 读取类型、数据和可选图标 | `db.LoadAsset<DataAssetDocument>(id)` |
| 查看原始文件文本 | `db.LoadAsset<ProjectResource>(id)?.Source` |

动作与状态机类型位于 `NanoVideo.Core.Projects`，资产目录与 `DataAssetDocument` 位于 `NanoVideo.Core.Assets`。按类型读取会自动识别旧版直接 JSON 与新版封装。状态机的直接依赖包含源角色和每个状态使用的动作。

## 在组件和检查器里复用绑定

下面两段分别保存为 `Assets/ImageWidth.cs` 和 `Assets/ImageWidthInspector.cs`。给组件的「图片」输入绑定工程图片。组件按 GUID 查询尺寸，检查器按钮用同一个 GUID 定位。字段查找使用声明中的 ID `source`。

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("素材/图片宽度")]
public sealed class ImageWidth
{
    [Input("source", "图片", ObjectKind = ComponentObjectKind.Image)]
    public Guid Source { get; set; }

    [Output("width", "宽度")]
    public double Width { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Width = Source == Guid.Empty ? 0 : frame.AssetDatabase.GetMediaInfo(Source).Width;
    }
}
```

```csharp
using System;
using NanoVideo.Scripting;

[CustomEditor(typeof(ImageWidth))]
public sealed class ImageWidthInspector : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        var id = ui.GetReference("source");
        if (id != Guid.Empty && ui.AssetDatabase.GetAssetInfo(id) is { } item &&
            ui.Button("locate", $"定位 {item.Name}"))
        {
            ui.Editor.PingObject(id);
        }
    }
}
```

按钮还可以用 `ui.SetReference(key, id)` 和 `ui.ClearReference(key)` 提议更改绑定。宿主验证字段范围、只读状态和对象类型。构建布局时不要发出定位请求。更多约定见 [Inspector API](inspector-api.zh-CN.md)。

读取大表或准备自定义资源时，可实现 [IComponentPreparation](scripting.zh-CN.md#组件的准备和释放)。在 `Prepare(context)` 里用 `context.Objects` 取得绑定，通过 `context.AssetDatabase` 读取和解析，返回可释放的只读对象。求值时通过 `inputs.Resources` 复用。更换绑定或切换资源快照会重新准备。模拟的 `Initialize` 和 `Advance` 也可读取 `frame.AssetDatabase`。

## 提议写入并审阅

将下面的编辑工具保存为 `Assets/MissingReport.cs`，运行「素材/生成缺失项清单」。先用 `GenerateUniqueAssetPath` 从当前目录建议一个空闲路径，再用 `CreateAsset` 返回的 GUID 请求定位。该 GUID 在确认成功后才对应实体文件。

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("素材/生成缺失项清单")]
public sealed class MissingReport
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var db = snapshot.AssetDatabase;
        var rows = db.FindAssets("t:missing").Select(id => $"{id} {db.GetAssetInfo(id)?.Name}");
        var path = db.GenerateUniqueAssetPath("Assets/Missing.txt");
        var changes = snapshot.CreateChangeSet();
        var report = changes.Assets.CreateAsset(path, string.Join(Environment.NewLine, rows));
        snapshot.Editor.PingObject(report);
        return changes.Build();
    }
}
```

`changes.Assets` 支持 `CreateFolder(parent, name)`、`CreateAsset(path, text)`、`SaveText(id, text)`、`Move(id, path)`、`Copy(id, path)` 和 `Delete(id)`。可先建目录，再在同一提案中向该目录添加文件。每个现有源对象在同一批提案中只处理一次。资源操作与时间线操作要分开提交。

现有文件操作限于已登记、可用的 `ProjectResource`。移动和复制须保留扩展名。文本写入支持 `.txt`、`.csv`、`.tsv`、`.json`、`.xml`、`.dat`、`.hlsli`、`.nvmat` 和 `.nvstyle`。字体和 `.bin` 文件只支持移动、复制和删除。JSON 必须有效，不能借此创建谱面。材质和文字样式的内嵌 ID 必须匹配资源 ID。脚本、时间线、图和媒体有各自的编辑流程。

宿主检查目标路径、同名文件、元数据和引用，显示操作清单与拟写文本。仍有引用的文件受删除保护。移动时如果脚本的路径引用或 include 会失效，宿主会拒绝提案。确认前若工作副本或文件发生冲突，需重新运行工具。确认后整批记入工程历史。取消不会应用提案。C# 工作进程拥有当前用户权限，审阅机制只能约束通过此 API 提议的修改，不能撤销脚本自行执行的文件或网络操作。

## 预览、冻结和错误处理

运行时脚本需要让导出系统知道会读取哪些内容。冻结时从活动脚本的 `Evaluate`、`Prepare`、`Initialize` 和 `Advance` 等方法追踪可识别的常量 GUID、工程路径、辅助调用及固定搜索条件。根据外部配置拼接路径、动态查表或运行时选择文件时，在入口脚本中用独占一行的注释声明依赖。下面两种写法按需选择，替换为工程中的真实 GUID 或目录。

```csharp
// @resource b8c16ef0-2aab-454c-b74c-4e1d1e2fca25
// @resource-folder Assets/Data
```

目录声明会递归收集对应目录下的文件。声明越宽，冻结时需要保存的内容越多。冻结版本保留查询使用的逻辑目录，实际文件按依赖收集。**能在目录中找到 GUID，不代表版本中已经包含它的内容。** 版本缺少被动态读取的文件时，读取会失败。补充声明后重新冻结，旧版本不会回到当前工程读取同名文件。

宿主通过 [AssetDatabase.Open](../src/NanoVideo.Application/Projects/AssetDatabase.Index.cs) 创建只读会话。工作台和管线用 [ScriptAssetsSession.Create](../src/NanoVideo.Pipeline/ScriptAssetsSession.cs) 注入媒体探测与冻结目录。独立宿主可向 `new ScriptWorkerClient(reader)` 传入运行时目录，或给 `PlanAsync`、`InspectAsync` 传 `assets: reader`。生成的脚本工程引用 Core、Builtins 和 Scripting。

同一工作进程在切换快照时接收目录。读取内容时按 GUID 和字节范围向宿主请求，每块最多 64 KiB。工作进程在同一快照内缓存媒体信息、长度与内容摘要。不要把旧读取器、打开的流或编辑请求保存到下一次工程会话中。读取和脚本执行共用超时预算。

`GetAssetInfo` 未命中返回 `null`。`LoadAsset<T>` 对缺失或类型不匹配的对象返回 `null`。处理可选资源可用 `TryLoadAsset<T>`。文件不可用、内容格式错误、快照过期等情况仍需处理异常。工作进程返回失败时先检查 `ScriptResult.Success` 和 `Diagnostics`，结合[控制台日志](scripting.zh-CN.md#运行日志)核对脚本、文件和行号。取消或超时后应丢弃未完成的结果。
