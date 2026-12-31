# 脚本接口与 C# 工作进程

[English](scripting.md) · 简体中文

要新建脚本、接入节点图或在 Rider 中编辑，先看[工作台与 IDE 脚本教程](script-projects.zh-CN.md)。本页介绍脚本端口、逐帧数据、绘图和工作进程。查询和读取工程资源、请求定位或提交文件修改，见[资源数据库 API](asset-database.zh-CN.md)。

工程脚本由 `NanoVideo.Scripting --compile-worker` 进行 Roslyn 分析，再用 .NET 10 SDK 构建宿主生成的 MSBuild 目标。开发构建使用本机选定的 SDK，发布包提供独立的 SDK 供离线编译。编译引用来自运行时程序集、`NanoVideo.Core`、`NanoVideo.Builtins`、`NanoVideo.Scripting` 及显式声明的依赖。编译时跳过包还原、工程目录提供的 MSBuild 文件和自动响应文件。内置编辑器按需创建 Roslyn 语义模型，旧版单节点代码片段继续直接使用 Roslyn API。

## 调用

每个 `ScriptWorkerClient` 首次执行时启动同目录的 `NanoVideo.Scripting --script-worker`。Windows 的文件名带 `.exe`。同一实例串行处理请求。同一版本的工程脚本共用一次程序集生成与加载，各节点每帧创建独立实例。使用完毕后异步释放实例，结束工作进程。

```csharp
await using var worker = new ScriptWorkerClient();
var frame = new FrameContext(30, new FrameRate(60));
var result = await worker.ExecuteAsync(
    "return frame.TimeSeconds + energy;",
    frame, 1.25, TimeSpan.FromSeconds(10), cancellationToken);
```

上述方法体调用返回 `Value = 1.75`。代码是 C# 方法体，`frame` 提供工程帧号与时间，`energy` 是调用方提供的有限数值，省略时为零。返回值可以是有限数值、单个 `DrawCommand` 或其序列。绘图使用工程画布坐标和非预乘 ARGB 颜色。

使用完整工程时，先通过 `ProjectScripts.CompileProject(document.Scripts, document.Resources, readLibrary, runtimeOnly: true, token: cancellationToken, projectDirectory: file.CacheProjectDirectory)` 检查整个工程，确认 `Success` 后使用 `worker.SetProject(build)` 注册编译结果。调用 `ExecuteAsync` 时用命名参数 `scriptId: asset.Id` 选择节点。任一文件改变后，重新编译并更新工作进程的工程版本。工作台生成程序集与调试符号，只有获授权的工作进程加载并执行用户代码。

`readLibrary` 回调从与源码一致且已校验的资产快照读取显式引用的托管 DLL，没有二进制依赖时可传 `null`。要获取编辑器注册项，请把 `runtimeOnly` 设为 `false`。工程在 `Caches/ScriptAssemblies/<key>/` 中按程序集保存 DLL、Portable PDB、诊断与注册信息。复用前用当前用户的本机密钥验证产物，签名缺失或无效时重新编译。没有工程目录的独立编译使用用户缓存。缓存校验通过即可跳过解析和编译。输入变动会使依赖它的程序集失效，彼此独立的程序集可并行构建。授权后，执行进程将同一版本的程序集载入可卸载的上下文。进程隔离不提供安全沙箱。

同一程序集可以缓存多个版本。编译输入变化后，原有构建仍可复用。删除脚本后，成功完成的全量资产扫描可以清理包含该脚本 GUID 且通过本机校验的构建。目前没有按时间或数量自动淘汰的规则。要清空全部编译版本，可关闭工程后删除 `Caches/ScriptAssemblies/`，下次构建会从源码重新编译。

`DebugSymbolsFor(scriptId)` 可定位脚本所属程序集的 PDB。获信任的预览会在用户缓存中保留上次成功的源码、程序集定义和带校验值的托管库。渲染快照只包含运行时程序集需要的编译输入。首次构建需要启动额外进程。缓存命中时直接复用对应的 DLL，无需启动 MSBuild。

## 组件的准备和释放

普通实时组件只需实现 `Evaluate(FrameContext frame, ComponentInputs inputs)`。工作进程每帧创建求值对象，填入该实例的参数和对象引用，再读取输出。反向拖动、跳帧和并行导出都可能改变调用顺序，请根据当前帧计算结果。

构建查找表或打开只读资源较耗时时，可让组件额外实现 [IComponentPreparation](../src/NanoVideo.Core/Scripting/IComponentPreparation.cs)。首次求值前，工作进程调用独立对象的 `Prepare(ComponentPreparationContext context)`。返回值必须实现 `IDisposable`。在 `Evaluate` 中将 `inputs.Resources` 转回自己的类型读取。准备对象的普通字段不会传给求值对象。

资源按编译版本、脚本、挂载对象、组件实例和预合成实例路径隔离。暂停后重新取帧仍可复用同一份资源，预览和离线导出各自准备。请将资源当作只读数据，避免保存上一帧的计算结果。切换版本和工作进程正常关闭时会释放旧资源，超时强制终止或进程崩溃时无法保证调用 `Dispose`。下一次启动将重新准备。

## 运行日志

在 `Evaluate` 中调用 `NanoVideo.Scripting.Debug.Log(message)`、`LogWarning(message)` 或 `LogError(message)`。工作台的「控制台 → 运行记录」显示日志，可按级别筛选并检查来源。自建调用方可通过 `ExecuteAsync` 的 `onLog` 参数接收 `ScriptLog`。

选择挂载组件的片段或轨道，展开检查器中的「当前帧调试」，核对帧号、输入、输出、编译版本和脚本工作进程 PID。这里读取本帧已有的求值结果，展开面板不会触发脚本运行。点击诊断可跳到对应源文件和行列。需要附加调试器时，按 PID 选择进程，点击 `Project.pdb` 复制该版本的符号文件路径。工作进程重启后请重新核对 PID 和版本。

## 错误与恢复

- 调用方先检查 `ScriptResult.Success`。Roslyn 的诊断包含编号、消息和原始源码中从 1 起算的行列。警告不阻止执行。
- 运行异常、无效返回值和进程不可用分别对应 `VM1000`、`VM1001` 和 `VM1002`，行列为零。进程退出后，下次调用会重新启动。
- 超时从请求获得执行权时起算，包含启动、编译与运行。超时抛出 `TimeoutException`，主动取消抛出 `OperationCanceledException`。中断正在执行的请求会结束工作进程，取消排队请求不影响当前帧。

**只执行已获信任的代码。** 工作进程用于隔离异常、超时和意外退出，具有与当前用户相同的系统权限。打开外部工程时应由调用方控制是否允许执行。编译引用清单无法限制文件、网络或进程访问。

## 验证

从仓库根目录运行 `dotnet test Tests/NanoVideo.Scripting.Tests -c Release`。测试覆盖独立进程、帧率与能量输入、绘图、错误定位、意外退出、取消、超时和恢复。

验证自包含包时，从实际桌面发布目录启动工作进程，为标准输入写入一行 UTF-8 JSON，再关闭输入。下面的请求应返回 `Value = 1.75` 和 `Success = true`。

```json
{"Source":"return frame.TimeSeconds + energy;","Frame":{"FrameIndex":30,"FrameRate":{"Numerator":60,"Denominator":1}},"Energy":1.25}
```

## 在工作台编辑

双击「项目」面板内的脚本默认打开外部 IDE。右击文件选择「打开方式 → 内置编辑器」也可留在工作台编辑。选中 C# 计算、C# 绘制或 HLSL 节点后，可在「代码」菜单选择「编辑所选节点」。点击底部诊断可定位到出错位置。输入点号或按 Ctrl / ⌘ + 空格查看代码提示，按 Enter 接受。HLSL 的入口、参数、采样和执行后端见[着色器说明](hlsl.zh-CN.md)。

工作台的 C# 编辑器直接编辑完整源文件。下面的类同时输出数值和图层。

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Scripting;

namespace MyShow;

[NodeMenu("舞台/电平条")]
public sealed class LevelMeter
{
    [Input("level", "强度", 0.5)]
    [Range(0, 1)]
    public double Level { get; set; }

    [Output("value", "结果")]
    public double Value { get; set; }

    [Output("layer", "图层")]
    public DrawCommand[] Layer { get; set; } = [];

    public void Evaluate(FrameContext frame)
    {
        Value = Level * Level;
        Layer = [new DrawCommand(20, 20, (float)(600 * Value), 30, 0xFF73D8C1)];
    }
}
```

- `Input` 和 `Output` 的首个参数是脚本内唯一的端口 ID，第二个参数为显示名称。修改显示名称或 C# 成员名时保留 ID。输入属性需要公开的 `get` 和 `set`。至少声明一个输出，类型可以是 `double`、`Vector2`、`Vector3` 或 `DrawCommand[]`。
- 数值输入使用 `double`，可以指定默认值与 `Range`。序列输入使用 `float[]`，可接频谱或波形。未连接时获得空数组，读取下标前先检查 `Length`。序列不接受数值默认值和 `Range`。
- 端口面板可以增加数值和向量的输入输出、序列输入或图层输出。用「写入代码」更新声明。修改继承的属性时，请在声明它的基类文件里编辑。
- 编辑器会自动保存并编译。Ctrl / ⌘ + Enter 可以立即触发检查。底部诊断显示文件名和行列，当前文件内的错误带有红色波浪线与行末说明。编译失败时保留旧端口及连线，修复后更新所有引用。
- `ScriptWorkerClient.ExecuteAsync` 通过 `inputs` 接收数值字典，通过 `series` 接收 `IReadOnlyDictionary<string, float[]>`。二维、三维向量分别通过 `vectors`、`vectors3` 传入，结果在 `ScriptResult.Vectors`、`ScriptResult.Vectors3` 中。各字典都以端口 ID 为键。未提供的数值使用声明默认值，越界返回 `VM1004`。从 `ScriptResult.Outputs` 和 `ScriptResult.Layers` 按 ID 读取结果。

### 位置加偏移

使用 `NanoVideo.Core.Projects.Vector2`。输入的两个默认值依次对应 X、Y，省略时为零。`Range` 对每个分量分别检查。向量支持加减、逐分量乘除以及标量缩放。需要第三个通道时使用 `NanoVideo.Core.Projects.Vector3`，例如 `[Input("point", "位置和半径", 80, 45, 12)] public Vector3 Point { get; set; }`。把 `Vector3` 输出接到 HLSL 的 `float3` 输入即可使用所有通道。

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

public sealed class MovePoint
{
    [Input("position", "位置")]
    public Vector2 Position { get; set; }

    [Input("offset", "偏移", 12, 4)]
    public Vector2 Offset { get; set; }

    [Output("result", "结果")]
    public Vector2 Result { get; set; }

    public void Evaluate(FrameContext frame)
    {
        Result = Position + Offset;
    }
}
```

把黑板位置接入 `position`。将 `result` 接到图层变换的位置，或接到下面这段 HLSL 的 `offset`。这里使用画布像素，采样坐标减去偏移会让内容向右、向下移动。

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;
float2 offset;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    return inputLayer.Sample(linearSampler, (position.xy - offset) / resolution);
}
```

## FrameContext、播放时钟和画布

预览有声时跟随音频播放位置，无声时使用单调时钟。导出按有理数帧率逐帧推进。两者都把选段内的帧号交给 `VideoRange.Map`。脚本仅使用传入的 `FrameContext` 就可以重现同一帧，跳转时无需从头累加时间。

| 字段 | 含义 |
| --- | --- |
| `frame.TimeSeconds`、`frame.FrameIndex` | 动画时间与帧号。「原片截取」沿用原时间，「独立短版」从零开始。 |
| `frame.TimelineSeconds`、`frame.TimelineProgress` | 自选段起点经过的秒数及其在选段内的进度。 |
| `frame.SourceSeconds`、`frame.SourceProgress` | 完整时间线上的绝对位置及其归一化进度。绝对位置已经包含入点。 |
| `frame.ClipSeconds` | 当前画面片段开始后经过的秒数。片段上的生成图和处理图可用此值让每次出现都重新播放动画。 |
| `frame.ClipSourceSeconds` | 当前片段的源入点加上 `ClipSeconds × Speed`。组和转场没有单一来源，两项片段时间保持默认值。 |
| `frame.Chapter` | 按完整时间线位置选中的章节。它有 `Index`、`Title`、`ElapsedSeconds`、`DurationSeconds` 和 `Progress`。首章序号为 0，没有活动章节时为 −1。 |
| `frame.Anchor.X`、`frame.Anchor.Y` | 实例「焦点来源」所指画面轨或片段的归一化焦点。未绑定或目标不在播放时默认为 (0.5, 0.5)。 |
| `frame.CanvasWidth`、`frame.CanvasHeight` | 当前时间线的画布像素尺寸。 |

例如，选段从第 20 秒开始，当前播放到选段第 2 秒，`TimelineSeconds` 为 2，`SourceSeconds` 为 22。「独立短版」的 `TimeSeconds` 为 2，「原片截取」为 22。第 15 秒开始的章节若仍有效，`Chapter.ElapsedSeconds` 在两种模式下都为 7。需要对齐分轨时，通过音频或 MIDI 输入绑定到轨道，由帧管线处理对应片段的裁剪和变速。

章节从本章标记开始，持续到下一章或完整时间线末尾。点标记与区间可在图中用「标记与区间」节点读取，把它的「活动」或「进度」接到脚本数值输入。画面焦点计入素材填充裁剪、片段及轨道层级的基础变换。以整轨作为来源时，转场前半取 A、后半取 B。可直接用 `Vector2 focus = frame.Anchor;` 取得向量。用 `focus * new Vector2(frame.CanvasWidth, frame.CanvasHeight)` 得到像素位置。旧脚本仍可单独读取浮点分量 `frame.Anchor.X`、`frame.Anchor.Y`。

画布原点在左上角，向右和向下为正。绘制光晕时，用 `DrawCommand.Gradient` 设置 `RadialGradient`。中心对应位置 0，沿宽高两个半轴到达边缘时为 1。颜色与位置数组必须等长，至少两项，位置在 0 到 1 之间严格递增，绘图宽高均须大于零。`Additive = true` 对当前画布使用加法混合，适合叠加光点。默认采用普通透明混合。完整示例见[频谱光晕](script-projects.zh-CN.md)，其他形状见[二维绘图](drawing.zh-CN.md)。

## 读取当前时间线实例

`frame.Blackboard` 是父层输入求值后当前实例的只读快照，包括本时间线的私有和公开变量。父层的值需要通过子层输入传递。`TryGetNumber`、`TryGetColor`、`TryGetVector2`、`TryGetString` 等方法都可按名称或 GUID 读取，变量缺失或类型不匹配时返回 false。要跟随动画，请逐帧读取。修改工程数据请通过[编辑器工具](inspector-api.zh-CN.md)提交变更供审核。

## 可重复求值与光效

`frame.RandomValue(seed, stream)` 对相同帧号和两个整数参数返回同一份随机样本，适合独立粒子或随帧闪烁。使用系统时钟、未指定种子的 `Random` 或可变静态字段时，Roslyn 会就常见用法提示 `VM2004`。它是警告，无法证明任意代码在所有执行顺序下都能重复。

HLSL 节点的输入图层对应 `Texture2D<float4> inputLayer`。转场图还可将画面 B 与转场进度分别接到 `inputLayerB` 和 `progress`，详见[双输入转场与参数表](rendering.zh-CN.md)。下面的滤镜用第一个频带与能量调整色带强度，运动速度由 `motion` 控制。

```hlsl
Texture2D<float4> inputLayer;
Texture2D<float4> spectrum;
SamplerState linearSampler;
float4 tint;
float time;
float energy;
float motion;
float2 resolution;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / resolution;
    float y = 0.5 + 0.3 * sin(time * motion);
    float bass = spectrum.Load(int3(0, 0, 0)).r;
    float amount = saturate((bass + energy) * exp(-30.0 * abs(uv.y - y)));
    return lerp(inputLayer.Sample(linearSampler, uv), float4(tint.rgb, 1.0), amount);
}
```
