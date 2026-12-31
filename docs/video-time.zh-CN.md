# 视频时间与编辑

[English](video-time.md) · 简体中文

[VideoTime](../src/NanoVideo.Core/Projects/VideoTime.cs) 表示有符号的时间点、偏移或时长，内部以双精度秒保留原值，包括不足一帧的部分。换算时传入所属时间轴的帧率或音频采样率。

## 编辑时间字段

检查器默认将 `350.74133333333333` 秒显示为 `00:05:50.741`。在字段菜单中切到「秒」可以查看原始值。切换格式、获得焦点或在未编辑时确认，都保留原有精度。

- 点击某一段选中它。左右键切段，上下键按所选单位步进。给秒段加一，毫秒以后的精度仍然保留。
- 横向拖动分段可以调整时间。时间轴检查器会实时预览，松开时记录一次撤销。按 Esc 取消拖动，按 Enter 确认输入。
- 支持粘贴 `05:50.741`、`00:05:50.741`、`350.741s`、`250ms`、`90f`、`48000smp` 或时间码。显式单位优先。未写单位时，时钟模式按秒解释，总帧模式按帧解释，采样点模式按样本数解释。
- 支持负偏移和超过 24 小时的时间。每个字段仍有自己的范围约束。选段终点留空表示到素材末尾，效果的空时长由宿主推导。

在图编辑器中，节拍偏移、时钟输入、粒子寿命和拖尾时长都使用时间框。节拍和振荡器节点的时钟输入留空时跟随动画时间，填零则固定在起点。频率和归一化相位使用普通数值框。

## 换算与对齐

```csharp
using NanoVideo.Core.Projects;

var rate = new FrameRate(30000, 1001);
var t = VideoTime.FromFrames(30000, rate);
var seconds = t.TotalSeconds;                         // 1001
var samples = t.ToSamples(48000);                     // 48048000
var exact = VideoTime.Parse("350.74133333333333s");
var clock = exact.Format();                          // 00:05:50.741
var frames = exact.TotalFrames(new FrameRate(30));    // 10522.24
var next = exact.CeilingToFrame(new FrameRate(30));
var aligned = exact.SnapToSample(48000, TimeRounding.Floor);
var span = (next - exact).ToTimeSpan();
```

还可以使用 `FromSeconds`、`FromMilliseconds`、`FromMicroseconds`、`FromMinutes`、`FromHours` 和 `FromTimeSpan`。各单位的总量属性及 `TotalSamples`、`TotalFrames` 允许小数。整数帧数和样本数可以按 `Floor` 向下、`Nearest` 就近或 `Ceiling` 向上取整。正好一半时，`Nearest` 向远离零的方向取整。`FrameRate.CountFrames` 统计左闭右开的导出区间覆盖的帧数，`FrameAt` 在选段末尾返回最后一个可显示的帧号。变帧率视频仍按实际 PTS 寻址。

普通帧码使用 `VideoTimeFormat.Timecode`，帧号前用冒号。丢帧时间码使用 `DropFrame`，帧号前用分号，支持等价于 30000/1001 或 60000/1001 的帧率。可通过 `FrameRate.SupportsDropFrame` 判断。遇到丢帧规则跳过的编号或缺少必要帧率时，`TryParse` 返回失败。

## 脚本与兼容性

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("Timing/Delay")]
public sealed class Delay
{
    [Input("offset", "Offset", 0.25)]
    public VideoTime Offset { get; set; }

    [Output("local", "Local time")]
    public VideoTime Local { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Local = frame.ClipSeconds - Offset;
    }
}
```

项目脚本尚未受信任时也能使用内置时间控件。脚本字段、嵌套列表和数据资产保留声明类型。[自定义绘制器](inspector-api.zh-CN.md)调用 `ui.Default()` 可以沿用标准编辑器。数值端口、预设和 worker 参数按秒传递。[组件来源](component-sources.zh-CN.md)提供局部时间与素材时间。原有的 `IStatefulComponent.Advance(..., double deltaSeconds)` 仍然可用，实现 `ITimedStatefulComponent` 可以直接接收 `VideoTime` 步长。

工程仍采用 v1 的 JSON 数值秒表示，原有字段名和空值含义不变。归一化曲线通过 `EvaluatePosition` 求值。角色过渡通过 `FadeDuration` 区分固定秒数和状态时长比例。文字索引、帧号、播放速度继续使用各自的单位。

依赖旧版公开时间成员的预编译扩展需要重新编译。属性从返回 `double` 改为返回 `VideoTime` 后，二进制签名发生了变化。普通标量赋值可以在两种类型之间隐式转换。数值模式匹配、泛型集合和需要指定数值类型的重载请显式使用 `time.TotalSeconds`。例如，用数字常量匹配编辑器选择时间时，写成 `selection.Time.TotalSeconds switch`。
