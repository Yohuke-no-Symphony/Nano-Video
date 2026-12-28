# 时间线合成、二维绘图与 SkSL

预览和导出共用 `FramePipeline.EvaluateAsync`。横条起止点、时值和命中时刻由 C# 按当前帧求值。`GeometryPass.Draw` 按[绘图命令](drawing.md)顺序绘制矩形、线段、椭圆、SVG 路径、文字和图片，命令颜色使用非预乘 ARGB。图层可继续做变换、透明度遮罩和合成，具体连线见[无代码指南](visual-programming.md)。

## 每帧的合成顺序

1. `TimelineEngine.At` 按完整时间线秒数确定活动片段、转场及章节。图片和视频由 `LayerLayout` 在局部框内适配。图片可在解码后缓存非透明像素边界，文字与形状由 `TextPass`、`ShapePass` 绘制。子合成先在透明画布上按其画布和帧率求值，再作为当前片段的内容参与布局。视频按片段源时间及原始显示时间戳选帧，顺播复用解码器，回跳或远距离跳转时重新定位。特效片段由生成图产生画面。
2. 在片段局部空间先应用蒙版，再应用基础变换，然后按时间线展开列表从下到上的顺序运行附属处理图。只有启用且处于局部有效区间的处理图参与。可以在任意两个处理图之间加一层可排序的变换特效。
3. 处于转场区间时，两张处理后的画面分别送到 A 和 B。转场进度为 `(当前时间 − B 的开始时间) / 转场时长`。两段视频在重叠期间分别解码，按自己的采样时间继续播放。旁路转场时进度小于 0.5 显示 A，之后显示 B。
4. 对同轨结果应用轨道变换及处理图。把各轨道的可见内容从下到上叠加。嵌套组先递归合成子画面，再应用组基础变换和处理图。组不透明度只作用于合成后的整体一次。例如两个完全重叠的不透明图层放入 50% 不透明度的组，结果是最上方的图层以 50% 不透明度覆盖组外背景。
5. 最后将结果绘制到画布底色上。导出复用这一顺序。视频、SkSL 或脚本工作进程参与时逐帧求值，避免跨帧共享解码器或执行状态。

「动态背景」是内置绘制节点，支持颜色、运动和音频输入。可在生成图中与频谱、波形和粒子组合。自定义光效可从「素材库 → 脚本 → 新建脚本 → SkSL 光效」添加。`RuntimeEffectPass` 复用已编译的效果，在管线释放时销毁。

## SkSL 参数

着色器只需声明实际使用的参数。入口使用 `half4 main(float2 p)`，返回预乘颜色。`Draw` 在画布的本地坐标内覆盖指定尺寸的矩形，沿用已有变换、裁剪及默认的源叠加混合。

| 声明 | 输入 |
| --- | --- |
| `uniform float time;` | 动画时间 `frame.TimeSeconds`，以秒为单位，遵循选段动画模式 |
| `uniform float clipTime;` | 画面片段局部秒数 `frame.ClipSeconds` |
| `uniform float sourceTime;` | 片段源秒数 `frame.ClipSourceSeconds`，包含源入点与速率 |
| `uniform float chapter;` | 当前章节序号，首章为 0，没有活动章节时为 −1 |
| `uniform float chapterTime;` | 本章已过秒数 |
| `uniform float chapterProgress;` | 本章归一化进度 |
| `uniform float2 anchor;` | 绑定的归一化画面焦点，默认位于中心 |
| `uniform float progress;` | 节点的「转场进度」数值输入，在转场图中连接同名图输入 |
| `uniform float2 resolution;` | 逻辑画布的宽和高 |
| `uniform float energy;` | 节点能量输入乘以增益 |
| `uniform float motion;` | 节点的运动参数 |
| `uniform float4 tint;` | 节点颜色 |
| `uniform float bandCount;` | 数据输入中的样本数，未接数据时为 0 |
| `uniform shader spectrum;` | 单行灰度纹理。第 i 个样本用 `spectrum.eval(float2(i + 0.5, 0.5)).r` 读取。数值限制在 0 至 1 后量化到 8 位，空数据返回黑色 |
| `uniform shader inputLayer;` | 可用 `inputLayer.eval(p)` 采样的图层。未传时为透明黑 |
| `uniform shader inputLayerB;` | 第二路图层，以 `inputLayerB.eval(p)` 采样。未传时为透明黑 |
| `uniform shader score;` | 仅用于直接调用绘制 API 的实验。声明后须显式传入数据纹理，桌面节点没有此输入 |

此外可用 `uniform float2 offset;` 这样的声明公开自定义向量输入。变量名是端口 ID，保留内置的 `anchor`、`resolution` 和其他已有参数名。编译后按有效声明绑定，注释不会生成端口。向量到达着色器时转换为两个单精度分量。自定义标量参数仍会报错。参见[向量脚本示例](scripting.md#位置加偏移)。

拖动数值标签时，桌面端按当前播放位置对临时工程求值，复用兼容的解码器、着色器和脚本进程。预览队列合并尚未执行的移动请求。松手提交一次，取消则恢复原画面。保存与导出读取已提交的工程。

构造函数会报告 SkSL 编译错误和未绑定的参数名。对 `inputLayer` 和 `inputLayerB` 分别检查声明，按需创建各自的离屏表面。工程中的时间、轨道与命中运算保留在几何路径，避免因不同后端对数据纹理的取值范围处理不同而漏画事件。

## 双输入 SkSL 转场

在[转场图](visual-programming.md)里把「画面 A」「画面 B」「转场进度」分别接到 SkSL 节点的「图层」「图层 B」「转场进度」，再将图层输出接到图输出。下面的着色器用平滑曲线混合两张预乘图层。输入 0 时只显示 A，输入 1 时只显示 B。

```glsl
uniform shader inputLayer;
uniform shader inputLayerB;
uniform float progress;

half4 main(float2 p) {
    float t = smoothstep(0.0, 1.0, progress);
    return mix(inputLayer.eval(p), inputLayerB.eval(p), t);
}
```

这里使用切点的进度。两端的片段各有自己的局部时间，转场图没有单一片段时间。若需要在转场开始前就让其中一张图运动，可以在对应片段上设置位置或缩放关键帧。

## 复测

在仓库根目录运行常规 CPU 测试。两项 Metal 测试默认标为跳过。

```sh
dotnet test Tests/NanoVideo.Rendering.Tests -c Release
```

在可用 Metal 的 Mac 上运行以下命令。测试直接创建系统默认 GPU 的命令队列和 Skia Metal 上下文，检查真实渲染后端并从离屏表面读回像素。启用后无法创建 GPU 上下文会导致测试失败。

```sh
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --logger 'console;verbosity=detailed'
```

## 实测结果

使用 SkiaSharp 3.119.4 在 Apple M5 Max 上运行上述离屏测试。

| 数据读取或画面 | CPU | Metal |
| --- | --- | --- |
| `RgbaF32` 原始值 | 全部保留 | 超出正常颜色范围的值未能保留 |
| `Rgba8888` 定点对照 | 全部保留 | 全部保留 |
| 横条与光效 | 位置、颜色及辉光通过 | 位置、颜色及辉光通过 |

数据探针读取 2 × 2 个相邻记录，覆盖换行、负值、带小数的大坐标和非 1 的第四通道。目标画布带 sRGB 色彩空间。原始浮点路径的 GPU 结果作为能力记录，定点对照和几何定位均必须通过。定点对照将每个样本乘 256 后存为小端有符号整数，一枚纹素承载一个样本，仅用于验证这组输入。

`ScoreProbe.Draw` 使用 1920 × 1080 逻辑画布，测试时为 60 fps。在第 2388、2400、2412 帧读取第 808 行，横条左缘分别为 1020、960、900 像素，宽度保持 300 像素。第 2400 帧触线变色。回拖到 2399 帧再前进一帧，左缘从 965 回到 960。测试还对比无光效的几何基准与合成结果，确认光晕在横条外可见。

这些结果覆盖离屏渲染。窗口缩放、实际播放帧率、Windows GPU 和编码后的画面需要单独验收。
