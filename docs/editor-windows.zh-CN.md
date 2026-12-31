# 编辑器窗口与桌面扩展

[English](editor-windows.md) · 简体中文

通过「视图 → 编辑器窗口」打开工具。再次选择同一窗口会聚焦已有实例，选择「新建实例」可同时打开多个窗口。拖动标签或通过右键菜单切换停靠和浮动。工程未授权运行 C# 时，内置编辑器仍可使用。

## 编写常驻工程窗口

[工程示例](../Examples/EditorWindows/Project/Assets/Editor/Guides.cs)包含窗口、局部样式与 [Inspector 绘制器](../Examples/EditorWindows/Project/Assets/Editor/Fade.cs)。将下面三个窗口文件放在 `Assets/Editor/` 下，刷新素材。审阅 C# 并授予工程信任后，打开「Tools → Guides」。再新建一个实例，比较两组独立的参考线。向量输入和画布共用工作进程维护的坐标。工作进程拥有当前用户的系统权限，请只运行可信脚本。

**Guides.cs**

```csharp
using System;
using System.Globalization;
using NanoVideo.Scripting;

[EditorWindowMenu("Tools/Guides", Id = "sample.guides", View = "Guides.axaml")]
public sealed class Guides : EditorWindow
{
    private double x = 500;
    private double y = 80;
    private (double X, double Y)? drag;

    public override string SaveLocalState() => FormattableString.Invariant($"{x:R},{y:R}");

    public override void RestoreLocalState(string state)
    {
        var parts = state.Split(',');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(parts[1], CultureInfo.InvariantCulture, out var b))
        {
            (x, y) = (a, b);
        }
    }

    public override void CreateGUI(EditorWindowContext ui)
    {
        if (ui.Button("reset", "Center"))
        {
            (x, y) = (500, 80);
        }
        var pad = ui.Canvas("guides", height: 160);
        if (pad.Event.Kind is "down" or "drag")
        {
            drag = (pad.Event.X, pad.Event.Y);
        }
        if (pad.Event.Kind == "up")
        {
            (x, y) = (pad.Event.X, pad.Event.Y);
            drag = null;
        }
        if (ui.Event.Kind == "cancel")
        {
            drag = null;
        }
        var current = drag ?? (x, y);
        var point = ui.Vector("offset", current.Item1, current.Item2);
        if (ui.Event is { Target: "offset", Kind: "change" })
        {
            (x, y) = point;
        }
        pad.Rect(0, 0, pad.Width, pad.Height, 0xff20252e);
        pad.Line(point.X, 0, point.X, pad.Height, 0xff73d8c1);
        pad.Line(0, point.Y, pad.Width, point.Y, 0xff73d8c1);
        pad.Text(ui.Snapshot.TimelineName, 8, 8, 13, 0xffe1e5e7);
    }
}
```

**Guides.axaml**

```xml
<StackPanel xmlns="https://github.com/avaloniaui"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
            xmlns:nv="using:NanoVideo" Margin="10" Spacing="8">
    <StackPanel.Styles>
        <StyleInclude Source="Guides.Styles.axaml"/>
    </StackPanel.Styles>
    <Grid ColumnDefinitions="*,Auto" ColumnSpacing="8">
        <nv:VectorEditor x:Name="offset" Step="0.1"/>
        <Button Grid.Column="1" Classes="local" Command="{Binding reset}"/>
    </Grid>
    <nv:Canvas x:Name="guides"/>
</StackPanel>
```

**Guides.Styles.axaml**

```xml
<Styles xmlns="https://github.com/avaloniaui">
    <Style Selector="Button.local">
        <Setter Property="Padding" Value="10,4"/>
        <Setter Property="Foreground" Value="{DynamicResource WorkbenchText}"/>
    </Style>
    <Style Selector="Button.local:pointerover">
        <Setter Property="Opacity" Value="0.9"/>
    </Style>
</Styles>
```

[EditorWindow](../src/NanoVideo.Scripting/EditorWindow.cs) 每次更新都会收到 [EditorWindowContext](../src/NanoVideo.Scripting/EditorWindowContext.cs)。把字段值存放在实例里，发生输入的那一帧会返回新值。AXAML 通过稳定键关联控件，每次重绘都应声明已命名的交互控件。纯 C# 布局可以省略 `View`。宿主会在布局后追加未指定位置的控件。

| 用途 | API |
| --- | --- |
| 注册 | 使用带公开无参构造函数的公开具体类，指定唯一菜单路径和稳定 ID。省略 `Id` 时使用完整类型名。 |
| 打开或聚焦 | 在输入事件中调用 `ui.GetWindow<T>(assetId)`、`ui.CreateWindow<T>(assetId)` 或 `ui.Open(id, assetId, newInstance)`。通过上下文的 `AssetId` 和 `InstanceId` 获取资源及实例标识。调用 `ui.Close()` 或 `ui.Repaint()` 关闭或重绘。 |
| 查询 | 读取 `Snapshot`、`Selection`、`Snapshot.AssetDatabase` 和播放头位置 `Selection.Time`。重写 `OnSelectionChange` 和 `OnProjectChange` 接收选择及修订变化。用 `Snapshot.Editor.PingObject(id)` 定位资源。 |
| 控件 | `ToolBar`、`Row`、`Column`、`Label`、`Button`、`Number`、`Scalar`、`Text`、`Toggle`、`Vector`、`List`、`ReorderList`、`Tree` 和 `Canvas`。树节点使用斜线分隔路径。向量控件发送 `preview`、`change` 和 `cancel`。 |
| 自绘与交互 | `Rect`、`Outline`、`Ellipse`、`Line`、`Text` 和 `Image` 的 X 坐标范围为 0 到 1000。Y、线宽及字号使用逻辑像素。颜色可传入 ARGB 数值或工作台画刷名称，图像使用工程图片 ID。事件有 `down`、`drag`、`up`、`move`、`wheel`、`key`、`focus`、`blur`、`drop` 和 `cancel`。拖动期间由宿主捕获指针，Escape 或丢失捕获会取消拖动。用 `Delta` 实现缩放，从素材树拖入时读取 `AssetId`。 |
| 修改工程 | 使用当前修订和时间线构造一份 `EditorChangeSet`。拖动中用 `ui.Preview(changes)` 预览，松手调用 `ui.Apply(changes)`，取消时丢弃临时值。单个片段的文字或时序修改只记一次撤销。其他时间线编辑和资源批处理沿用审阅对话框。 |

桌面端校验活动实例、授权代次、选择、源码版本、修订、时间线、锁定状态和工程约束。停止播放后可以修改工程。草稿和已提交内容分开管理。切换布局或停靠时保留运行中的会话。窗口实例标识和布局只在本机保存。实现 `SaveState()` 与 `RestoreState(string)` 可在内存中保存脚本替换或工作进程恢复所需的状态。新版本必须编译、恢复状态并首次绘制成功才能接替旧版本。新版本失败时，旧窗口可以继续使用，并显示诊断。运行中的工作进程自身故障时，点「重试」可从最近一次成功的检查点恢复。切换、关闭工程或撤销信任会结束相应会话。

切换或关闭工程时，桌面会把打开的实例标识、停靠分组和浮窗位置按工程绝对路径保存在本机。移动或复制的工程使用新的工作区。缺少扩展时会暂时跳过相应窗口并保留位置。再次启动脚本前仍会检查授权。

用 `SaveLocalState()` 和 `RestoreLocalState(string)` 保存缩放、选中项等视图偏好。原生窗口使用 `DesktopEditorContext.LocalState`。返回 `null` 即不保存。新实例使用各自的默认值。通过普通菜单重开窗口时，会读取同一窗口类型、同一资源上次关闭时的偏好。偏好以明文保存，勿放入凭据、未提交草稿或工程数据。`SaveState()` 只用于会话内的工作进程恢复。

桌面端将工程工具与运行时依赖一起编译。预览与导出单独编译运行时脚本，排除 `Assets/Editor/`。渲染共用代码应放在该目录以外。编辑器编译错误时仍可使用无关窗口和导出。工程及素材包保留源码和模板，渲染快照排除编辑窗口代码与未提交草稿。

## 在工程窗口复用工作台控件

[骨骼与动作编辑器](rig-editing.zh-CN.md)使用的数值字段和排序手柄也可放入工程 AXAML。脚本只需引用 `NanoVideo.Scripting`。每次绘制使用相同的控件键。

| AXAML 与脚本 | 交互 |
| --- | --- |
| `<nv:ScalarEditor Value="{Binding speed}" Step="0.05" Minimum="0" Maximum="2"/>` 与 `ui.Scalar("speed", speed)` | 设置 `Integer="True"` 可取整。拖动发送 `preview`，松手或输入后确认发送 `change`，按 Escape 发送 `cancel`。在 `change` 时将返回值写回持久状态。`ui.Number` 也可绑定此控件。 |
| `<nv:VectorEditor x:Name="offset" Compact="True"/>` 与 `ui.Vector("offset", x, y)` | 紧凑模式只缩短未聚焦时的显示，聚焦和拖动保留完整精度。 |
| `<nv:ToolBar x:Name="tools"><Button Command="{Binding apply}" Icon="Save"/></nv:ToolBar>` | 用 `ui.ToolBar("tools", () => { ... })` 组织工具，内部声明 `ui.Button("apply", "保存")`。宽度不足会换行。图标按钮从脚本标签取得提示和无障碍名称。 |
| `<nv:ReorderList ItemsSource="{Binding layers}"/>` 与 `ui.ReorderList("layers", names, selected)` | 返回选中索引。拖动手柄或 Alt 配合上、下箭头触发 `reorder`。检查 `ui.Event.Target == "layers"` 后，将 `FromIndex` 指向的元素移除，再插到 `ToIndex` 指定的最终位置。更新脚本数据后再绘制列表。已有的 `ui.List` 可沿用相同绑定。 |
| `<TreeView ItemsSource="{Binding hierarchy}"/>` 与 `ui.Tree("hierarchy", paths, selected)` | 用斜线分隔层级。路径更新时保留同名分支的折叠状态。 |

`canvas.Rect(0, 0, 1000, 24, "WorkbenchAccent")` 使用当前工作台的强调色。线、矩形、轮廓、椭圆和文字均支持 `WorkbenchAccent`、`WorkbenchBackground`、`WorkbenchSurface`、`WorkbenchBorder`、`WorkbenchText`、`WorkbenchMuted`、`WorkbenchSelection`、`WorkbenchMenuPressed`、`WorkbenchOnAccent`、`WorkbenchButton`、`WorkbenchButtonBorder`、`WorkbenchTool`、`WorkbenchHover`、`WorkbenchField` 和 `WorkbenchFieldBorder`。画刷随主题变化自动刷新。自定义 Inspector 继续通过 `PropertyField` 访问工程属性。

### 在列表行中组合控件

在 AXAML 中用 `<ListBox ItemsSource="{Binding layers}"/>` 绑定 `ui.ListRows`，或用 `<nv:ReorderList ItemsSource="{Binding layers}"/>` 绑定 `ui.ReorderRows`。两种方法都返回选中索引，支持 `dropExtensions`。纯文字列表继续使用 `ui.List` 和 `ui.ReorderList`。

为每个 `EditorListRow` 设置稳定、非空且在本列表内唯一的键。桌面端的预编译模板将标题与可选的辅助文字、工作台图标、复选框和按钮组合起来。省略 `Checked` 或 `Action` 即可隐藏对应控件。文字按原样显示，工程脚本不能提供 XAML 行模板。

```csharp
if (ui.Event is { Kind: "rowToggle", Target: "layers", RowKey: "body" })
{
    visible = ui.Event.Number == 1;
}
if (ui.Event is { Kind: "rowAction", Target: "layers", RowKey: "body" })
{
    ui.Snapshot.Editor.PingObject(imageId);
}
selected = ui.ReorderRows("layers",
    [new EditorListRow("body", "Body", "Base layer", "Image", visible, "Locate")],
    selected, dropExtensions: [".png"]);
```

示例中的 `visible`、`selected` 和图片 GUID `imageId` 由窗口维护。点击复选框会通过 `Number` 请求设为 1 或 0，脚本在下次绘制时传回接受的值。`RowKey` 和从 0 开始的 `RowIndex` 在选择、复选框和按钮事件中标识交互行，在 `reorder` 中标识拖动源行，在 `drop` 中标识目标行。空白区域没有行键，行号为 −1。

### 将工程资产引用拖入列表

给 `ui.List` 或 `ui.ReorderList` 传入 `dropExtensions`，即可接收从工程面板拖入的资产。省略参数或传空数组会禁用拖入。扩展名忽略大小写，开头的点可省略。桌面端会高亮可放置的位置。松手后，Worker 收到 `Kind = "drop"` 事件，`Target` 是列表键，`AssetId` 是工程资产 GUID，`ToIndex` 是从 0 开始的行号，空白区域为 `-1`。拖入保留当前选择，具体更新由脚本决定。拖动排序手柄仍发送 `reorder`。

例如，在 AXAML 声明 `<ListBox ItemsSource="{Binding motions}" Height="120"/>`，在窗口中维护 `List<Guid> motions` 和 `int selected`。以下 `CreateGUI` 代码在命中行时替换引用，拖到空白处时追加，只更新窗口自身的引用列表。

```csharp
var assets = ui.Snapshot.AssetDatabase;
if (ui.Event is { Kind: "drop", Target: "motions", AssetId: { } id, ToIndex: var row } &&
    assets.GetAssetInfo(id) is { Missing: false, Extension: ".nvanim" })
{
    if (row == -1)
    {
        motions.Add(id);
    }
    else if ((uint)row < motions.Count)
    {
        motions[row] = id;
    }
}
var names = motions.Select(key => assets.GetAssetInfo(key)?.Name ?? key.ToString());
selected = ui.List("motions", names, selected, dropExtensions: [".nvanim"]);
```

## 绑定自定义 Inspector

将下面文件分别保存为 `Assets/Editor/Fade.cs` 和 `Assets/Editor/Opacity.axaml`。选择片段，在主 Inspector 或固定 Inspector 中检查变换字段。`[CustomEditor]` 也支持 `View`。字段键关联稳定的输入 ID。未指定位置的字段保留默认控件。组件卡片菜单、启用状态、校验、范围、关键帧和历史由宿主管理。可通过卡片菜单切换回标准表单。组件声明见 [Inspector API](inspector-api.zh-CN.md)。

```csharp
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity), View = "Opacity.axaml")]
public sealed class Fade : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        if (ui.Button("fade", "Fade"))
        {
            ui.Set(ui.Property!, .4);
        }
    }
}
```

```xml
<StackPanel xmlns="https://github.com/avaloniaui" xmlns:nv="using:NanoVideo" Spacing="4">
    <nv:PropertyField Key="Opacity"/>
    <Button Command="{Binding fade}"/>
</StackPanel>
```

## 工程标记支持范围

工程 AXAML 采用经过校验的 Avalonia 标记子集，控件由宿主构造。工程界面拒绝 `x:Class`、CLR 类型、任意绑定、事件方法、外部 URI 和可执行标记。相对路径限制在 `Assets/` 内。界面文件拥有元数据，参与依赖跟踪、移动、复制和素材包导出。

- 使用 `UserControl`、`StackPanel`、`Grid`、`DockPanel`、`ScrollViewer`、`Border`、`TextBlock`、`Button`、`TextBox`、`NumericUpDown`、`CheckBox`、`ListBox` 和 `TreeView`。`using:NanoVideo` 命名空间还提供 `ToolBar`、`Canvas`、`InspectorSection`、`InspectorRow`、`ScalarEditor`、`VectorEditor`、`ReorderList`、`WorkbenchIcon`、`PropertyField` 和 `Include`。
- 通过 `x:Name` 或 `Text`、`Value`、`IsChecked`、`ItemsSource`、`Command` 上的简单 `{Binding key}` 关联输入键。布局支持网格行列定义、位置、对齐、尺寸、间距和内边距。
- 用 `StyleInclude` 引入局部样式。在控件类型后追加类名、名称或状态选择器。用 `ResourceInclude` 引入局部纯色画刷，用 `DynamicResource` 引用 `WorkbenchAccent` 等工作台画刷。复用片段可写成 `<nv:Include Source="Part.axaml"/>`。宿主会报告失联引用、循环和无效字段名。成片画面中的文字样式仍使用 `.nvstyle`。

## 安装完整 Avalonia 扩展

在仓库根目录构建[原生扩展示例](../Examples/EditorWindows/Native/Guides.csproj)。

```sh
dotnet build Examples/EditorWindows/Native/Guides.csproj -c Release
```

按下面的步骤安装 `Examples/EditorWindows/Native/bin/Release/net10.0/extension.json`。打开「Guides → Timeline」，切换「Selected clips only」。选择一个片段，在变换 Inspector 中单击「50 %」，查看宿主字段和撤销记录。切换为标准表单可隐藏自定义绘制器。示例无需授权工程脚本。

用匹配版本的 NanoVideo Desktop 和 Avalonia 程序集编译 .NET 10 类库。通过[桌面注册接口](../src/NanoVideo.Desktop/Extensions/DesktopExtensionRegistry.cs)注册窗口、命令、Inspector、字段绘制器和局部样式。可以返回自行编译的 `UserControl`，使用模板与代码后置。窗口通过 [DesktopEditorContext](../src/NanoVideo.Desktop/Extensions/DesktopEditorContext.cs) 访问快照、选择、打开、关闭、历史和编辑服务。控件或扩展关闭时应释放订阅。

```csharp
using Avalonia.Controls;
using NanoVideo.Desktop.Extensions;

namespace Guides;

public sealed class Extension : IDesktopExtension
{
    public void Register(DesktopExtensionRegistry registry)
    {
        registry.RegisterWindow("guides", "Guides/Timeline", context =>
            new TextBlock { Text = context.Snapshot().TimelineName });
    }

    public void Dispose()
    {
    }
}
```

将 `extension.json` 放在程序集旁，Avalonia 版本填写宿主使用的版本，额外的托管 DLL 文件名列入 `Dependencies`。所有文件放在同一目录。

```json
{
  "Id": "sample.guides",
  "Version": "1.0",
  "ApiVersion": 1,
  "AvaloniaVersion": "12.1.6",
  "Assembly": "Guides.dll",
  "EntryType": "Guides.Extension",
  "Dependencies": []
}
```

通过「编辑 → 桌面扩展 → 安装清单」安装。核对标识、版本和 SHA-256 摘要，再选择「授权并启用」。原生扩展拥有桌面进程的完整权限。安装时将清单列出的文件复制到本机设置目录。工程脚本与扩展分别授权。导入工程或素材包、执行 CLI 和导出都不会激活原生插件。文件内容变化后需重新授权。禁用会移除注册并关闭窗口，重启应用后彻底释放残留原生状态。启动前设置 `NANOVIDEO_SKIP_EXTENSIONS=1` 可以在本次启动跳过全部已安装扩展。
