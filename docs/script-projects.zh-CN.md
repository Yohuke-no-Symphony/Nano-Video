# 在工作台和 IDE 之间编辑脚本

[English](script-projects.md) · 简体中文

工作台和 IDE 共用 `Assets/` 及其任意子目录里的源文件。可按镜头、场景或功能组织文件。一个脚本能供多张特效图与子图使用。图文件保存节点与连线，时间线上的每个特效实例分别保存起止时间、参数和采样来源。工作台内置 C# 编译器，使用外部 IDE 构建工程时需要 .NET 10 SDK。

## 先选脚本的用途

| 需求 | 入口 | 示例 |
| --- | --- | --- |
| 给片段、轨道或组增加可调节的功能 | 创建「实时组件」，用 `[AddComponentMenu]` 标出入口。通过「添加组件」或拖入脚本使用 | [Pulse.cs](../templates/NightVoyage/Assets/Pulse.cs) 的 `energy` 接音乐来源，`gain` 为手动幅度，`light` 供属性驱动读取 |
| 在节点图里计算或绘制 | 创建计算或绘制脚本，声明 `[NodeMenu]` 入口和端口，再添加到节点图 | 下文的频谱光晕。运行时使用的材质、贴图和样式还需满足[依赖收集约定](materials-and-styles.zh-CN.md#节点图与脚本) |
| 根据当前工程批量生成可编辑内容 | 创建「编辑工具」，用 `[EditorTool]` 声明入口。通过「代码 → 工程编辑工具」执行 | [Chapters.cs](../templates/NightVoyage/Assets/Chapters.cs) 按 12 个章节生成标题与入场动画 |
| 常驻工具窗口或自定义 Inspector | 在 `Assets/Editor/` 中注册窗口 | [编辑器窗口与工程插件](editor-windows.zh-CN.md) |

组件的 `Evaluate(FrameContext frame, ComponentInputs inputs)` 根据当前帧和声明的输入设置输出。建议始终由输入和时间计算，避免依赖上一次调用，这样反向拖动和离线导出也能得到相同结果。重命名界面标签时保留输入和输出 ID，便于已有实例继续匹配。

编辑工具的 `Plan(EditorSnapshot snapshot, EditorSelection selection)` 返回 [EditorChangeSet](../src/NanoVideo.Core/Scripting/EditorChangeSet.cs)，可新增轨道和片段、替换文字或追加绑定。查询资源、定位文件和单独提交资源修改的示例见[资源数据库 API](asset-database.zh-CN.md)。提交时间线修改时，工作台先显示修改列表和应用后的画面。只有确认且工程与预览仍然匹配时才整体写入时间线，支持一次撤销。播放或此窗口导出期间不能执行工具。取消预览会放弃这批时间线修改。C# 工作进程使用当前用户权限，请先审查脚本，取消无法撤回脚本自行执行的文件或网络操作。

## 自定义组件检查器

工作台通过静态声明生成字段。查看、选择或拖入脚本不会授予运行权限。以下属性可以放进现有的 `[AddComponentMenu]` 类型里。已有的 `[ComponentMenu]` 仍然可用，同一个类只声明一个菜单入口。

```csharp
[Input("offset", "偏移", 24, Group = "布局", Order = 1, Unit = "px"), Range(0, 500)]
public double Offset { get; set; }

[Input("style", "标题样式", Group = "布局", Order = 2, ObjectKind = ComponentObjectKind.TextStyle)]
public Guid Style { get; set; }

[Output("position", "位置", Unit = "px")]
public double Position { get; private set; }
```

`Group` 相同的输入会放进同一折叠区，输出单独分组。`Order` 越小越靠前，相同顺序按声明排列。`Unit` 只改变显示，`Range` 约束输入数值。颜色用 `uint`，二维、三维向量分别用 `NanoVideo.Core.Projects.Vector2` 和 `NanoVideo.Core.Projects.Vector3`。修改显示名、分组或顺序时保留第一个参数中的 ID，以便已有工程继续关联。

组件输入直接声明为 `[Input]` 标记的 `double`、`Vector2` 或 `Vector3` 属性即可添加关键帧。时间线按实例和输入 ID 保存曲线，脚本在 `Evaluate` 中读取当前帧的值。向量的各轴共享关键帧时间。绑定音乐后，链接按钮显示当前来源。要重新编辑曲线，点链接按钮并选择「手动与关键帧」。

目前 C# 组件的标量输入使用 `double`。需要整数时可在求值时按用途取整，例如将 `[Input("count", "数量", 1)] public double Count { get; set; }` 的值用 `(int)Math.Round(Count)` 转为数量。

`Guid` 输入可以通过 [ComponentObjectKind](../src/NanoVideo.Scripting/ComponentObjectKind.cs) 限定引用类型。把工程内的 `.nvstyle` 拖到上例的「标题样式」即可关联，图片和材质会被拒绝。未指定类型时使用 `Any`。检查器和逐帧求值都会校验引用类型。声明出错时从控制台跳转到成员。查看本帧输入、输出和附加调试器的方法见[运行日志](scripting.zh-CN.md#运行日志)。

## 在挂载时检查依赖

- `[DisallowMultipleComponent]` 让同一宿主只能保留一个该类型的实例。标在基类上时，所有派生组件共享一个名额。停用组件仍会占用名额。
- `[RequireComponent(typeof(Title))]` 会在挂载时一并添加所需的同工程组件。`[RequireComponent("TextMotion")]` 要求文字动态组件，在空片段上会同时创建文字内容。已有其他内容、依赖环或重复挂载会使整次操作失败。移除组件前请先解除引用。
- 更换内容会停用失去依赖的组件并保留参数。恢复原内容后，按依赖顺序重新启用各组件。
- `[CustomEditor(typeof(Title), true)]` 在编译时登记检查器类型，第二个参数允许派生类继承这项声明。`ComponentSchema.CustomEditorType` 可供查询。获授权后，独立工作进程执行 `IInspectorEditor.Build`，工作台校验返回的字段布局和按钮修改。布尔值、列表、显隐条件、预设和内置组件绘制器的完整示例见 [Inspector API](inspector-api.zh-CN.md)。

## 恢复跨帧状态

需要加速度、累积值之类的历史量时，可以实现 [IStatefulComponent](../src/NanoVideo.Core/Scripting/IStatefulComponent.cs)。以下脚本将速度积分为可绑定的位置。

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("运动/位移积分")]
[SimulationRate(120)]
public sealed class Integrator : IStatefulComponent
{
    [Input("speed", "速度", 80, Unit = "px/s")]
    public double Speed { get; set; }

    [Output("position", "位置", Unit = "px")]
    public double Position { get; private set; }

    private double distance;

    public void Initialize(FrameContext frame, ComponentInputs inputs) => distance = 0;

    public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
    {
        distance += Speed * deltaSeconds;
    }

    public byte[] CaptureState() => BitConverter.GetBytes(distance);
    public void RestoreState(ReadOnlySpan<byte> state) => distance = BitConverter.ToDouble(state);
    public void Evaluate(FrameContext frame, ComponentInputs inputs) => Position = distance;
}
```

1. 初始化时读取起点输入。之后按 `SimulationRate` 指定的频率执行 `Advance`，每次使用该步结束时间处的曲线和其他输入。省略频率时为每秒 60 步，分数频率可写 `[SimulationRate(24000, 1001)]`。
2. `CaptureState` 应包含下一步必需的全部状态，包括自定义随机数发生器的进度。回拖和工作进程恢复时，可以在新实例上调用 `RestoreState`，之后继续推进。预览和导出的帧率可不同。
3. `Evaluate` 读取最近完成的固定步，按显示帧的时间输出结果。不要在这里更新历史量。多次读取同一时间、反向拖动和分段导出都应得到相同结果。

状态按编译版本、宿主、组件和嵌套实例路径隔离。裁剪片段后仍从原局部起点计算，导出选段时勾选重启动画才重设起点。修改参数或关键帧会重新计算。状态缓存只用于加速，丢失后可从初始状态重放。请避免把模拟状态存在静态字段、外部文件或当前系统时间中。

## 复制脚本和共用辅助类

在项目面板复制完整的 C# 类型时，工作台会给同一批副本加上独立的命名空间，原始文件不变。以绘制脚本使用同一命名空间下的 `Catalog.Title` 为例。

- 只复制绘制脚本时，副本仍读取原来的 `Catalog`。必要时会看到形如 `global::NanoVideo.ProjectScripts.Catalog` 的完整类型名。后续修改辅助类会同时影响原件和副本。
- 要让副本独立使用另一套标题样式，请一起选中绘制脚本、声明 `Catalog` 的辅助文件和样式资源。副本会使用新的辅助类和可识别的样式 ID。可从样式右键「查看引用」核对。

复制时只分析源码，不执行脚本。若源码尚有无法解析的名称，请先清除编译错误。运行时动态选择的素材需要[单独声明](materials-and-styles.zh-CN.md#节点图与脚本)。

## 在内置编辑器中写 C#

在「编辑 → 工程设置 → 常规」中设置新建 C# 脚本的默认命名空间，例如 `MyShow.Scripts`。默认值为 `NanoVideo.ProjectScripts`。工作台同步更新 IDE 工程的 `RootNamespace`，保留已有源文件中的命名空间。新建计算和绘制脚本时，工作台分别从 `ComputeNode` 和 `DrawNode` 开始命名。遇到重名时会追加数字，例如 `ComputeNode2`。

输入 `using System.` 可选择子命名空间。导入命名空间后，可以补全其中的类型和工程内其他文件声明的可见类。按 Ctrl+Space 或 ⌘+Space 可手动触发补全，按 Enter 接受当前项。编辑器根据当前草稿着色，未使用的 `using` 会淡显。引用错误会标在对应名称上，点击底部诊断可跳转到出错的文件和位置。检查与补全在安全模式下也可用。

## 让光晕跟随频谱

1. 在「项目」面板选中任意可写目录，选择「创建 → C# 脚本 → C# 绘制」。右击文件选择「打开方式 → 内置编辑器」，用下面的完整类替换文件内容。
2. 停止输入片刻，工作台会保存源码并编译受影响的程序集。看到「检查通过」后，在「项目」面板选择「创建 → 节点图 → 新建生成图」。右击图画布选择「舞台 → 频谱光晕」，或右击脚本文件并选择「添加到节点图」。
3. 将「音频输入」连接到「双窗频谱」，再将它的序列输出连接到脚本的「频谱」。把「光晕」连到「画面输出」。如果已有背景，用「图层合成」把背景接到底层、光晕接到前景。
4. 将音频拖到时间线，再把生成图拖到独立的视觉轨道。选中特效片段，在属性中把「音频输入」绑定到音频轨道。确认整个工程的代码可信后，选择「代码 → 允许本次运行…」，拖动播放头观察光晕。频谱未连接时会显示小光点。

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Frames;
using NanoVideo.Scripting;

namespace MyShow;

[NodeMenu("舞台/频谱光晕")]
public sealed class Glow
{
    [Input("series", "频谱")]
    public float[] Spectrum { get; set; } = [];

    [Output("layer", "光晕")]
    public DrawCommand[] Layer { get; set; } = [];

    public void Evaluate(FrameContext frame)
    {
        var x = frame.CanvasWidth * frame.Anchor.X;
        var y = frame.CanvasHeight * frame.Anchor.Y;
        var peak = Spectrum.Length == 0 ? 0f : Math.Clamp(Spectrum.Max(), 0f, 1f);
        var radius = Math.Min(frame.CanvasWidth, frame.CanvasHeight) * (0.05f + 0.2f * peak);
        var tint = frame.Chapter.Index == 1 ? 0xFFFFB860u : 0xFF73D8C1u;
        Layer =
        [
            new DrawCommand(x - radius, y - radius, 2 * radius, 2 * radius, 0xFFFFFFFF)
            {
                Shape = ShapeKind.Ellipse,
                Gradient = new RadialGradient([tint, tint & 0x00FFFFFFu], [0f, 1f]),
                Additive = true
            }
        ];
    }
}
```

在图片或视频片段上调节「焦点」的 X 和 Y 分量，给生成图实例选择该视觉轨道作为「焦点来源」。脚本通过 `frame.Anchor` 读取变换后的焦点位置，未绑定时默认在画面中央。章节标记独立于画面切点。上例从第二个章节标记起使用暖色，进入下一章时恢复原色。更多端口、时间和渐变规则见[脚本接口](scripting.zh-CN.md)。

## 组织文件与复用

- `[NodeMenu("舞台/频谱光晕")]` 指定菜单层级。类名、文件名和显示名称可各自命名。每个 C# 文件最多提供一个带标签的节点类。节点类需要公开无参构造、公开实例方法 `void Evaluate(FrameContext frame)` 和至少一个输出。
- 可以在同一工程中定义公共函数、接口、基类、泛型、结构体和枚举。未标记的类只参与编译。要共享计算逻辑，可在 `Assets/Shared/` 新建辅助文件，在多个节点中通过命名空间引用。
- 修改脚本会更新引用它的节点。保留端口 ID 可维持连线。移除脚本之前要先移除全部特效图和子图中对它的引用。
- 右击脚本选择「导出脚本…」可得到独立的 `.cs` 或 `.hlsl` 文件。选择目标目录再用「代码 → 导入脚本…」创建工程内的副本。跨工程交换时还需带上用到的辅助文件。若两个副本声明同名类型，请修改命名空间或类名。
- 工作台只打开 v1 工程。移动当前版本的工程时请一起复制 `.nvproj` 和 `Assets/`，其中包括时间线、图文件、脚本、材质、文字样式、字体及同名的 `.meta`。移交时请一并带上保存变体和输出依赖的 `versions/`。

## 程序集定义与引用

未创建程序集定义的工程继续使用 `NanoVideo.Project`。在「项目」面板选择「创建 → C# 脚本 → 程序集定义」，将当前目录及其子目录归入一个程序集。内层目录的定义优先。在其他目录创建「程序集引用」可将该目录归入同一程序集。每个目录只能有一个 `.asmdef` 或 `.asmref`。可在检查器中选择依赖、仅编辑器及自动引用。点击「应用」保存草稿，点击「还原」恢复已保存的值。

```json
{
  "name": "Show.Effects",
  "references": ["Show.Common"],
  "includePlatforms": [],
  "autoReferenced": true,
  "overrideReferences": true,
  "precompiledReferences": ["Palette.dll"]
}
```

示例假设已有 `Show.Common` 程序集以及放在 `Assets/` 下的托管 `Palette.dll`，不需要时可清空对应数组。工程依赖可用名称或 `GUID:<资产标识>`，检查器会写入稳定的 GUID。`.asmref` 可写为 `{"reference":"Show.Effects"}`。设置 `"includePlatforms":["Editor"]` 后，运行时和导出会排除此程序集。默认程序集自动引用开启 `autoReferenced` 的定义，命名程序集需显式声明依赖。运行时程序集引用仅编辑器程序集、DLL 文件名不明确或存在循环引用时会报错。授权执行前请检查脚本和二进制文件。

IDE 解决方案按程序集生成独立的 SDK 工程和相应的项目引用。内置编译使用源码快照并沿用相同的目录归属规则。可将 IDE 指向随包 SDK，或单独安装兼容的 .NET 10 SDK。平台选择、DLL 自动引用、原生库调用和 Avalonia 工具的用法详见[工程插件库](plugin-libraries.zh-CN.md)。

## 用 Rider 或其他 IDE 编辑

1. 新建或打开工程时，工作台在 `.nvproj` 旁维护同名的 `.sln` 与 `.csproj`。双击脚本默认打开外部 IDE，选择「代码 → 在 IDE 中打开脚本工程」可打开解决方案。在「编辑 → 偏好设置 → 外部工具」中设置编辑器或改用内置编辑器。若外部编辑器无法启动，工作台会提示原因并尝试在内部打开。
2. 直接编辑 `Assets/` 下任意目录中的 `.cs`、`.hlsl` 或 `.hlsli`。默认自动刷新，切回窗口时也会检查。编译成功后更新编辑器和节点端口。获授权的 C# 组件或节点候选版本还须通过当前预览帧的准备和求值，才会替换上次可用版本。内置编辑器有未保存草稿时会暂缓自动刷新。
3. 在「项目」面板移动脚本会保留标识，并调整 HLSL 的相对 `#include` 路径。在外部移动时请连同旁边的 `.meta` 一起移动，并自行更新相对路径。缺少 `.meta` 时，只有新旧路径能唯一匹配源码摘要，才可据此找回脚本标识。
4. 要手动控制刷新，在「编辑 → 偏好设置 → 常规」中将「资产刷新」设为「手动刷新」。按 Ctrl+R（macOS 用 ⌘R）、选择「素材 → 刷新资产」或点击「项目」面板刷新按钮即可读取改动。

`.csproj` 显式列出参与编译的文件，引用 `Caches/IDE/Lib/` 下的 `nv-core.dll`、`nv-builtins.dll` 和 `nv-scripting.dll`。同步清单、IDE 编译产物和中间文件都放在 `Caches/IDE/`。升级时会迁移同步状态，仅当旧引用的哈希与记录相符且没有其他工程可能共用时才清理对应的副本。原有根目录下的 `bin/` 和 `obj/` 保持不变。`.hlsl` 和 `.hlsli` 作为 `None` 项随解决方案打开，由 NanoVideo 的[着色器后端](hlsl.zh-CN.md)处理。手动添加到 IDE 工程的 NuGet 依赖不会自动加载。

工程包含[编辑器 AXAML](editor-windows.zh-CN.md) 时，工作台还会提供本地 Avalonia 和 `nv-editor-markup` 设计时引用。Rider 可直接识别 `nv:PropertyField` 等标签及 `Button.Icon` 等属性，无需再用 NuGet 还原 Avalonia。AXAML 保留为 `None` 项，由工作台校验和加载。脚本构建不使用这些设计时引用。

## 诊断、冲突和信任

| 现象 | 处理方式 |
| --- | --- |
| 编译失败 | 在「控制台」或编辑器底部定位文件和行列。错误草稿已写入源文件。C# 按受影响的程序集及其依赖关系重新编译，HLSL 错误只阻止依赖出错着色器的时间线。已获信任且有可用成功版本时，预览可沿用上次成功版本。导出前请修复影响目标时间线的错误。 |
| 工作台和 IDE 都有修改 | 先把两边的源码分别备份到工程外。手工合并并让编辑器与磁盘内容一致，再刷新资产。保存或撤销检测到外部冲突时会停止写入。 |
| 文件缺失 | 将文件恢复到原路径并刷新。辅助文件缺失也会影响整个工程的编译。 |
| IDE 工程被手改 | 工作台保留改动，并将同步失败的原因写入「控制台 → 运行记录」。源码仍可刷新。选择「代码 → 重新生成 IDE 工程文件」，确认后工作台先为已有的 `.sln` 与 `.csproj` 创建带时间戳的 `.bak` 副本，再重建工程文件。 |

打开陌生工程时选择「安全模式打开」，先检查所有脚本。选择「信任并打开」仅授权本次会话。「信任并在本机记住」会按工程路径记录，信任范围包括日后经 IDE 或 Git 写入的修改。工作进程可使用当前用户的文件和网络权限。导入外部脚本时请再次检查来源。可用「代码 → 停止并撤销授权」清除授权。

## 命令行

日常编辑无需运行命令。要在命令行生成并验证脚本工程，可在保存工程后执行以下命令。第一条同时生成解决方案与工程文件，并打印 `.csproj` 绝对路径。

```sh
nano-video --script-project "工程/画面.nvproj"
dotnet build "工程/画面.sln" -c Release
```

从源码运行时，在仓库根目录执行 `dotnet run --project src/NanoVideo.Desktop -c Release -- --script-project "工程/画面.nvproj"`。命令行导出包含 C# 或自定义 HLSL 的工程时，确认代码可信后再给 `--export` 追加 `--trust-code`。详情见[导出说明](export.zh-CN.md)。
