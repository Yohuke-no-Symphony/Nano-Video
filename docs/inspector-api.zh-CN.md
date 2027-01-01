# 用 Inspector API 编辑工程组件和内置组件

[English](inspector-api.md) · 简体中文

在工程的 `Assets/` 下按下文文件名保存每段 C#，再通过「添加组件」选择「动画 / 脉冲」。组件挂在片段、轨道或组上，每个实例各自保存输入。把 `energy` 关联到音乐输出，用 `light` 驱动画面。查看普通字段和使用预设无需运行脚本。自定义布局、按钮和画面求值需要信任当前工程。

AXAML 布局、字段插槽与局部样式见[编辑器窗口与桌面扩展](editor-windows.zh-CN.md)。

声明时间字段与换算单位见[视频时间](video-time.zh-CN.md)。引用轨道、片段与项目媒体见[组件来源](component-sources.zh-CN.md)。

## 从字段声明开始

在 `PulseMode.cs` 定义枚举。枚举以成员名称保存，调整顺序不会改变已有选择。

```csharp
public enum PulseMode
{
    Direct,
    Custom
}
```

在 `PulsePart.cs` 定义可重复使用的一组输入。只保存声明为 `[Input]` 的属性。可序列化类型需有公开的无参构造器，不能递归包含自身。

```csharp
using System;
using NanoVideo.Scripting;

[Serializable]
public sealed class PulsePart
{
    [Input("weight", "权重", 1), Range(0, 1)]
    public double Weight { get; set; }

    [Input("caption", "备注", "新段落")]
    public string Caption { get; set; } = "";
}
```

将实时组件保存到 `PulseSignal.cs`。起伏幅度默认是 0.36。修改为 0.38 后，点击旁边的重置图标可清除手动覆盖，保持曲线和音乐关联。预设为手动值赋值，已有动画或音乐驱动仍会影响最终输出。

```csharp
using System;
using System.Collections.Generic;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("动画/脉冲")]
public sealed class PulseSignal
{
    [Input("energy", "音量", 0, Group = "强度"), Range(0, 1)]
    public double Energy { get; set; }

    [Input("gain", "起伏幅度", 0.36, Group = "强度"), Range(0, 1)]
    [Preset("柔和", 0.18), Preset("标准", 0.36), Preset("强烈", 0.82)]
    public double Gain { get; set; }

    [Input("enabled", "启用分段", true), HorizontalGroup("分段")]
    public bool UseParts { get; set; }

    [Input("mode", "模式", PulseMode.Direct), HorizontalGroup("分段")]
    public PulseMode Mode { get; set; }

    [Input("parts", "分段"), ShowIf(nameof(UseParts)), EnableIf(nameof(Mode), PulseMode.Custom)]
    public List<PulsePart> Parts { get; set; } = [];

    [Input("offset", "偏移", 0, 0, 0, Unit = "px")]
    public Vector3 Offset { get; set; }

    [Input("texture", "贴图", ObjectKind = ComponentObjectKind.Texture, Thumbnail = true)]
    public Guid Texture { get; set; }

    [Output("light", "亮度")]
    public double Light { get; private set; }

    [Button("切换到自定义模式")]
    public void EnableParts()
    {
        UseParts = true;
        Mode = PulseMode.Custom;
    }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        var weight = UseParts && Mode == PulseMode.Custom && Parts.Count > 0 ? Parts[0].Weight : 1;
        Light = Energy * Gain * weight;
    }
}
```

| 声明 | 字段行为 |
| --- | --- |
| `double`、`Vector2`、`Vector3`、`uint` | 输入和输出均可用。向量来自 `NanoVideo.Core.Projects`。颜色用 ARGB 的 `uint`，如 `0xff336699u`。数值与向量可设置关键帧，向量各分量共享时间。 |
| `Guid`、`float[]` | 分别表示对象引用和采样序列。`ObjectKind` 限定可接收的轨道、片段或资源。兼容图片、视频和材质的选择器默认显示缩略图，可设 `Thumbnail = false`。 |
| `bool`、枚举、`string` | 显示复选框、选项或文本输入。通过 `[Input]` 第三个参数给出默认值。无显式值时分别使用 `false`、枚举的首个成员或空字符串。 |
| `[Serializable]` 类或结构、`List<T>`、一维数组 | 支持嵌套。用检查器的添加、上移、下移和移除按钮管理列表结构。只有删除元素才移除这个元素的绑定与关键帧。 |
| `Group`、`Order`、`HorizontalGroup` | 同组字段放入一个折叠区，按 `Order` 升序排列。同一折叠区内同名的水平组共用一行。 |
| `Range`、`Unit` | 每个数值分量分别校验范围，单位只改变显示。 |
| `ShowIf`、`EnableIf` | 条件读取同层的手动输入或默认值，支持布尔、枚举、字符串或数值。布尔条件省略第二个参数表示比较 `true`。编译时解析 `nameof` 指定的成员并检查依赖环。 |
| `Preset`、`Button` | 预设支持数值、布尔、枚举和文本。按钮方法必须是公开、无参数、非静态的同步 `void` 方法。按钮处理已有元素的值，增删和重排请使用列表控件。 |

上例的 `ComponentObjectKind.Texture` 接受图片和视频。若贴图只能使用静态图片，把特性改为 `[Input("texture", "贴图", ObjectKind = ComponentObjectKind.Image)]`，属性仍用 `Guid`。选择器会过滤候选，拖入视频也会被拒绝。省略 `ObjectKind` 时默认为 `Any`。完整列表见 [ComponentObjectKind](../src/NanoVideo.Scripting/ComponentObjectKind.cs)。

输入的第一个参数是稳定键。保留它即可调整显示名称或重命名 C# 属性。重排列表时保留每个元素的 GUID，输入路径、关键帧、音乐绑定和对象引用都随它移动。声明不兼容时会提示检查原数据。切换脚本前还会递归核对字段结构。

## 调整当前实例

将 `PulseInspector.cs` 保存在同一工程。实现 [IInspectorEditor](../src/NanoVideo.Scripting/IInspectorEditor.cs) 后，`Build` 可使用 [InspectorContext](../src/NanoVideo.Scripting/InspectorContext.cs) 排列字段、设置只读状态、读取手动值或声明操作。没有显式排列的输入沿用默认控件。下例点击一次便会同时设置两个字段，只产生一条可撤销记录。

```csharp
using NanoVideo.Scripting;

[CustomEditor(typeof(PulseSignal))]
public sealed class PulseInspector : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Field("gain", "呼吸强度", group: "强度");
        ui.Field("energy", "输入音量", group: "强度");
        if (ui.Button("gentle", "低强度直通"))
        {
            ui.Set("gain", 0.18);
            ui.Set("mode", nameof(PulseMode.Direct));
        }
    }
}
```

- `ui.InstanceId` 和 `ui.OwnerId` 分别标识组件及其宿主。`ui.Read(key)` 返回 [InspectorValue](../src/NanoVideo.Scripting/InspectorValue.cs)，数值、向量、颜色读 `Number`，文字、枚举和布尔读 `Literal`，引用读 `Reference`，序列读 `Series`。
- `ui.Button(id, label)` 在布局时返回 `false`，只有点击对应按钮后重新调用 `Build` 时才返回 `true`。请把 `Set` 写在对应分支内。要改引用或序列，可传 `new InspectorValue(Reference: id)` 或 `new InspectorValue(Series: samples)`。
- `[CustomEditor(typeof(BaseComponent), true)]` 可用于派生组件。内置效果共用 `EffectInstance`，用 `[CustomEditor(EffectRole.PositionMotion)]` 指定一种角色。内置变换的目标是 `typeof(ClipTransform)`。
- 只需让当前对象的一组输入联动时使用按钮。跨片段和轨道的批量操作请用 [EditorTool](script-projects.zh-CN.md#先选脚本的用途)。

## 复用同一字段的绘制方式

将 `UnitIntervalDrawer.cs` 保存到工程。这个绘制器负责片段和轨道变换中的透明度、列表里的每个权重字段，也可以用在有相同值域的内置效果参数上。

```csharp
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity))]
[PropertyDrawer(typeof(PulsePart), nameof(PulsePart.Weight))]
public sealed class UnitIntervalDrawer : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        if (ui.Button("half", "设为一半"))
        {
            ui.Set(ui.Property!, 0.5);
        }
    }
}
```

绘制器的 `ui.Property` 是当前字段的完整稳定路径。`ui.Keys` 只包含该字段及其子值。`ui.Default()` 使用标准控件，不会递归调用绘制器。可用 `[PropertyDrawer(EffectRole.PositionMotion, "Frequency")]` 定位内置参数。匹配时先检查指定字段，再检查特性、精确值类型、允许继承的最近基类。例如 `[PropertyDrawer(typeof(RangeAttribute))]` 可统一处理带范围的字段。重复登记同一目标会给出源文件诊断。

## 查看和批量修改

MCP 的 `get_properties` 返回字段路径、手动值、枚举候选和可写状态。列表的 `manual` 是当前顺序的元素 ID。下面是 `apply_edits` 的 `operations` 示例。将 `objectId` 换成当前组件实例的 ID，插入时选择一个未使用的元素 ID。路径中的元素 ID 使用去掉连字符的 32 位格式。

```json
[
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "mode", "value": "Custom" },
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "parts", "value": { "action": "insert", "id": "ae06dab2-26bc-47cf-b2be-a6680caf6403" } },
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "parts/ae06dab226bc47cfb2bea6680caf6403/weight", "value": 0.65 }
]
```

`move` 要求 `id` 与从零开始的目标 `index`。`remove` 只需要 `id`。列表的 `mode: "inherit"` 会重置现有元素的手动输入，保留顺序、关键帧和绑定。嵌套预合成通过公开参数修改。锁轨、类型错误或无效路径会拒绝整批操作。

## 时间线变量与预合成输入

绑定脚本组件输入时，使用包含列表元素 ID 的完整稳定路径。绑定后该字段跟随时间线变量，解除绑定会重新启用原值、关键帧和驱动。可用 [MCP 黑板命令](mcp-tools.zh-CN.md#把时间线作为叠加层复用) 查询和编辑绑定。

组件运行时通过 `FrameContext.Blackboard` 读取当前实例的值。例如 `frame.Blackboard.TryGetNumber("Gain", out var gain)` 在变量不存在或类型不匹配时返回 `false`。各类型的读取方法也接受变量 GUID，改名后仍能使用。用 `TryGetAsset` 获取媒体或字体在工程内的资源 ID。

编辑器工具读取 `EditorSnapshot.Variables`、`VariableBindings` 和 `AlignmentMarkerId`。预合成片段的 `EditorClip.Inputs` 列出公开定义，`BlackboardInputs` 存放手动覆盖值。下面的 `SetCaption.cs` 对选中的实例查找名为 Caption 的字符串输入，为匹配的实例生成标题修改提案。核对预览后再应用。

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("Titles/Set caption")]
public sealed class SetCaption
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var changes = snapshot.CreateChangeSet();
        foreach (var clip in snapshot.Clips.Where(c => selection.ClipIds.Contains(c.Id)))
        {
            var input = clip.Inputs.FirstOrDefault(v => v.Name == "Caption" && v.Kind == BlackboardKind.String);
            if (input is not null)
            {
                changes.Blackboard.SetInput(clip.Id, input.Id, new() { Text = "Opening" });
            }
        }
        return changes.Build();
    }
}
```

`changes.Blackboard` 提供 `Add`、`Update`、`Remove`、`Bind`、`Unbind` 和 `SetInput`。创建变量时使用带新 GUID 的 `TimelineVariable`。用变量 ID 和 `CompositionAddress` 可把同一个变量绑定到多个兼容字段。向 `SetInput` 传 `null` 可以恢复默认值。宿主按顺序校验 `EditorChangeSet.BlackboardEdits`，确认后的修改进入同一条时间线的撤销历史。资源文件操作需单独提交。

## 授权、刷新和恢复

- 静态分析只读取声明。控件布局与按钮在专用工作进程执行，与预览和导出分开。工程代码仍拥有当前用户的文件和网络权限，请先审查来源。
- 只有当前注册、修订、授权和绑定仍匹配时才提交结果。关闭、折叠或切换选择后返回的过期请求会被丢弃。执行异常、超时或建议越界时，标准表单可继续编辑。展开卡片后，在卡片标题的「…」中选择「使用默认表单」或「使用自定义表单」。切换表单不会修改组件数据。
- `Build` 不参与每帧求值。当前帧调试读取已完成帧。脚本资源、状态快照和释放约定见[脚本运行时](scripting.zh-CN.md#组件的准备和释放)。
- 脚本热重载时，获授权的预览在候选版本准备并成功求值当前帧后才切换。失败时保留草稿，并在可用时继续显示上次成功版本。当前版本的导出会被阻止，可修复后重新导出或明确选择已冻结的工作版本。

## 校验示例

[文档回归测试](../tests/NanoVideo.Scripting.Tests/InspectorDocumentationTests.cs)直接编译本页的 C# 片段。[原生窗口探针](../tests/NanoVideo.Desktop.Ui.Tests/NativeInspectorExample.cs)使用临时工程打开相同示例，分别在内置变换和列表中调用「设为一半」。预期透明度为 0.5，输入音量为 1，呼吸强度为 0.18，首项权重为 0.5，实时亮度输出为 0.09。

```sh
ui=tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoVariantProbe=true
output=$(mktemp -d)
dotnet "$ui/bin/VariantProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll" "$output" --inspector-api
printf '%s\n' "$output"
```
